// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// An impulsive maneuver at the start of a segment: its epoch, its ΔV and the covariance of its execution error, in the
/// frame of the propagation.
/// </summary>
/// <param name="Epoch">Epoch of the maneuver.</param>
/// <param name="DeltaV">The ΔV, in m/s.</param>
/// <param name="ExecutionCovariance">The covariance of the execution error of the ΔV, 3×3 row-major, in m²/s²
/// (<see cref="IO.Astrodynamics.Maneuver.ManeuverExecutionError"/>); null when the maneuver has none.</param>
internal readonly record struct ManeuverRecord(Time Epoch, Vector3 DeltaV, double[] ExecutionCovariance = null);

/// <summary>
/// The variational data of one propagation segment: Y = [Φ | Ψ] and Q at the end of each accepted step, relative to the
/// segment start, and the cumulative values at the segment start.
/// </summary>
/// <remarks>
/// <para>
/// The values relative to the segment start begin at Y = [I | 0] and Q = 0, so the values at the start of step k are
/// those at the end of step k − 1, or the identity for k = 0. The cumulative values, from the start of the propagation,
/// are Φ = Φ_seg Φ_entry, Ψ = Φ_seg Ψ_entry + Ψ_seg and Q = Φ_seg Q_entry Φ_segᵀ + Q_seg
/// (<see cref="VariationalEquations.Compose"/>).
/// </para>
/// <para>
/// Q is stored at each step only with process noise. The cumulative Q at the segment start is carried whenever the
/// propagation carries a covariance (<see cref="VariationalEquations.CarriedCovarianceLength"/>), with or without noise: it
/// holds the execution error of the maneuvers before the segment, and without noise Q_seg = 0.
/// </para>
/// <para>
/// The values are stored in flat arrays that grow by doubling, like the list of accepted steps of the segment. The stage
/// Jacobians of each step, which the continuous extension of the variational equations reads (#970), are kept in blocks
/// of <see cref="JacobianBlockSteps"/> steps.
/// </para>
/// </remarks>
internal sealed class VariationalSegmentData
{
    private double[] _y;
    private double[] _q;

    // The stage Jacobians of each accepted step, kept by the run for the extension of the step (#970, D2): blocks of
    // JacobianBlockSteps steps, each below the large object heap, so that no array of them limits the steps a segment
    // holds (the rules of #768 and #923 are those of Y and Q)
    private readonly System.Collections.Generic.List<double[]> _jacobianBlocks = new();

    /// <summary>The steps of a block of stage Jacobians.</summary>
    internal const int JacobianBlockSteps = 16;

    // The extension of the variational equations of each step (#970), allocated at the first extension in the segment,
    // each slot written once
    private VariationalStepExtension[] _extensions;

    /// <summary>
    /// Create the data of a segment.
    /// </summary>
    /// <param name="yLength">Number of elements of Y.</param>
    /// <param name="hasCovariance">Whether Q is stored at each step: with process noise.</param>
    /// <param name="estimatedStepCount">Initial capacity, in steps.</param>
    /// <param name="entryY">Cumulative Y at the segment start.</param>
    /// <param name="entryQ">Cumulative Q at the segment start: 21 values when Q is stored or carried, empty when there
    /// is none.</param>
    /// <param name="entryManeuver">The maneuver that starts the segment, if any.</param>
    /// <param name="stageJacobianLength">The doubles of the stage Jacobians of one step
    /// (<see cref="VariationalEquations.StageJacobianLength"/>) the segment keeps (#970), or 0.</param>
    internal VariationalSegmentData(int yLength, bool hasCovariance, int estimatedStepCount,
        ReadOnlySpan<double> entryY, ReadOnlySpan<double> entryQ, ManeuverRecord? entryManeuver,
        int stageJacobianLength = 0)
    {
        if (entryY.Length != yLength)
        {
            throw new ArgumentException($"entryY must hold {yLength} values; it holds {entryY.Length}.",
                nameof(entryY));
        }

        int covarianceLength = hasCovariance ? VariationalEquations.CovarianceLength : 0;
        if ((hasCovariance || entryQ.Length != 0) && entryQ.Length != VariationalEquations.CovarianceLength)
        {
            throw new ArgumentException(
                $"entryQ must hold {VariationalEquations.CovarianceLength} values, or none without Q; it holds " +
                $"{entryQ.Length}.", nameof(entryQ));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(stageJacobianLength);
        YLength = yLength;
        CovarianceLength = covarianceLength;
        StageJacobianLength = stageJacobianLength;
        EntryY = entryY.ToArray();
        EntryQ = entryQ.ToArray();
        EntryManeuver = entryManeuver;
        int capacity = System.Math.Max(estimatedStepCount, 1);
        _y = new double[ArrayLength(capacity, yLength)];
        _q = new double[ArrayLength(capacity, covarianceLength)];
    }

    // The length of an array of steps × values per step, computed in long (#768: the int product wrapped to a negative
    // size, an OverflowException); beyond the largest array .NET allocates, an InvalidOperationException naming the steps
    internal static int ArrayLength(long steps, int valuesPerStep)
    {
        long length = steps * valuesPerStep;
        if (length > Array.MaxLength)
        {
            throw new InvalidOperationException(
                $"The variational data of {steps} steps of {valuesPerStep} values exceed the largest array .NET " +
                $"allocates ({Array.MaxLength} elements): the segment takes too many steps.");
        }

        return (int)length;
    }

    /// <summary>Number of elements of Y.</summary>
    internal int YLength { get; }

    /// <summary>Number of elements of Q stored at each step: 21 with process noise, 0 without.</summary>
    internal int CovarianceLength { get; }

    /// <summary>The doubles of the stage Jacobians kept per step, 0 when the segment keeps none.</summary>
    internal int StageJacobianLength { get; }

    /// <summary>Cumulative Y, from the start of the propagation, at the segment start.</summary>
    internal double[] EntryY { get; }

    /// <summary>Cumulative Q at the segment start, the execution error of the maneuver that starts it included; empty
    /// when the propagation carries no Q.</summary>
    internal double[] EntryQ { get; }

    /// <summary>The maneuver that starts the segment, null for the first segment.</summary>
    internal ManeuverRecord? EntryManeuver { get; }

    /// <summary>The capacity of the arrays, in steps (#768).</summary>
    internal int StepCapacity => _y.Length / YLength;

    /// <summary>Number of accepted steps stored.</summary>
    internal int StepCount { get; private set; }

    /// <summary>
    /// Append Y and Q at the end of the next accepted step, relative to the segment start, and the stage Jacobians of the
    /// step when the segment keeps them (<paramref name="stageJacobians"/>, <see cref="StageJacobianLength"/> values).
    /// </summary>
    /// <exception cref="ArgumentException">The segment keeps stage Jacobians and <paramref name="stageJacobians"/> does not
    /// hold <see cref="StageJacobianLength"/> values.</exception>
    internal void Append(ReadOnlySpan<double> y, ReadOnlySpan<double> q, ReadOnlySpan<double> stageJacobians = default)
    {
        if (stageJacobians.Length != StageJacobianLength)
        {
            throw new ArgumentException(
                $"The stage Jacobians of a step hold {StageJacobianLength} values; got {stageJacobians.Length}.",
                nameof(stageJacobians));
        }

        if (StageJacobianLength > 0)
        {
            int block = StepCount / JacobianBlockSteps;
            if (block == _jacobianBlocks.Count)
            {
                _jacobianBlocks.Add(new double[JacobianBlockSteps * StageJacobianLength]);
            }

            stageJacobians.CopyTo(_jacobianBlocks[block]
                .AsSpan(StepCount % JacobianBlockSteps * StageJacobianLength, StageJacobianLength));
        }

        if ((long)(StepCount + 1) * YLength > _y.Length)
        {
            // Doubled, in long, up to the largest array .NET allocates (#768)
            long capacity = System.Math.Min(2L * StepCount, Array.MaxLength / YLength);
            if (capacity <= StepCount)
            {
                ArrayLength(StepCount + 1L, YLength);
            }

            Array.Resize(ref _y, ArrayLength(capacity, YLength));
            Array.Resize(ref _q, ArrayLength(capacity, CovarianceLength));
        }

        y.CopyTo(_y.AsSpan(StepCount * YLength, YLength));
        q.Slice(0, CovarianceLength).CopyTo(_q.AsSpan(StepCount * CovarianceLength, CovarianceLength));
        StepCount++;
    }

    /// <summary>Y at the end of accepted step <paramref name="step"/>, relative to the segment start.</summary>
    internal ReadOnlySpan<double> StepEndY(int step)
    {
        ValidateStep(step);
        return _y.AsSpan(step * YLength, YLength);
    }

    /// <summary>
    /// The stage Jacobians of accepted step <paramref name="step"/> (<see cref="VariationalEquations.CopyStageJacobians"/>),
    /// empty when the segment keeps none.
    /// </summary>
    internal ReadOnlySpan<double> StageJacobians(int step)
    {
        ValidateStep(step);
        return StageJacobianLength == 0
            ? ReadOnlySpan<double>.Empty
            : _jacobianBlocks[step / JacobianBlockSteps].AsSpan(step % JacobianBlockSteps * StageJacobianLength,
                StageJacobianLength);
    }

    /// <summary>Q at the end of accepted step <paramref name="step"/>, relative to the segment start.</summary>
    internal ReadOnlySpan<double> StepEndQ(int step)
    {
        ValidateStep(step);
        return _q.AsSpan(step * CovarianceLength, CovarianceLength);
    }

    /// <summary>
    /// The extension of the variational equations of step <paramref name="step"/>, or null when it was not computed yet
    /// (#970): a read without a lock of a slot written once, after the extension is computed in full.
    /// </summary>
    internal VariationalStepExtension ExtensionAt(int step)
    {
        var extensions = System.Threading.Volatile.Read(ref _extensions);
        return extensions == null ? null : System.Threading.Volatile.Read(ref extensions[step]);
    }

    /// <summary>
    /// Publish the extension of step <paramref name="step"/>; under the lock of the dynamics of the solution, which
    /// serializes the writers. The data of a published solution take no more steps.
    /// </summary>
    internal void PublishExtension(int step, VariationalStepExtension extension)
    {
        var extensions = _extensions;
        if (extensions == null)
        {
            extensions = new VariationalStepExtension[StepCount];
            System.Threading.Volatile.Write(ref _extensions, extensions);
        }

        System.Threading.Volatile.Write(ref extensions[step], extension);
    }

    private void ValidateStep(int step)
    {
        if (step < 0 || step >= StepCount)
        {
            throw new ArgumentOutOfRangeException(nameof(step), step, $"The segment holds {StepCount} steps.");
        }
    }
}
