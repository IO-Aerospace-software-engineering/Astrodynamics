// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A block of an OEM (CCSDS 502.0-B-3, 5.2): its metadata, its states and its covariances. No state is interpolated across two
/// blocks: a maneuver separates them.
/// </summary>
public sealed class OemSegment
{
    // Built at the first read: the dates of the states, checked in order
    private readonly Lazy<OemInterpolator> _interpolator;

    /// <summary>Initializes a block.</summary>
    /// <param name="metadata">Its metadata.</param>
    /// <param name="states">Its states, one at least, in the order of the message.</param>
    /// <param name="covariances">Its covariances, or null for none.</param>
    /// <param name="comments">The comments of its data, or null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="metadata"/> or <paramref name="states"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="states"/> is empty, or a date is inside a UTC leap second under another
    /// time system.</exception>
    public OemSegment(OemMetadata metadata, IReadOnlyList<OemStateVector> states, IReadOnlyList<OemCovariance>? covariances = null,
        IReadOnlyList<string>? comments = null)
    {
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        ArgumentNullException.ThrowIfNull(states);
        States = Array.AsReadOnly(states.ToArray());
        Covariances = Array.AsReadOnly(covariances?.ToArray() ?? []);
        Comments = Array.AsReadOnly(comments?.ToArray() ?? []);
        if (States.Count == 0)
        {
            throw new ArgumentException("A block of an OEM holds one state at least.", nameof(states));
        }

        // A date in a leap second is UTC's (#616): no other time system holds it
        if (!CcsdsDates.IsUtcTimeSystem(metadata.TimeSystem) &&
            metadata.Dates.Concat(States.Select(s => s.EpochDate)).Concat(Covariances.Select(c => c.EpochDate)).Any(d => d.LeapSecond != null))
        {
            throw new ArgumentException(
                $"The block holds a date inside a UTC leap second (23:59:60), which TIME_SYSTEM = {metadata.TimeSystem} cannot state: write it under TIME_SYSTEM = UTC.",
                nameof(states));
        }

        _interpolator = new Lazy<OemInterpolator>(() => new OemInterpolator(Metadata, States));
    }

    /// <summary>The metadata of the block.</summary>
    public OemMetadata Metadata { get; }

    /// <summary>The states of the block, as the message gives them (km, km/s).</summary>
    public IReadOnlyList<OemStateVector> States { get; }

    /// <summary>The covariances of the block, as the message gives them (km², km²/s, km²/s²).</summary>
    public IReadOnlyList<OemCovariance> Covariances { get; }

    /// <summary>The comments of the data of the block.</summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>
    /// The span in which <see cref="GetStateVector"/> reads the block: <c>USEABLE_START_TIME</c> to <c>USEABLE_STOP_TIME</c>, or
    /// <c>START_TIME</c> to <c>STOP_TIME</c>, inside its states.
    /// </summary>
    /// <returns>The window, in the time system of the block.</returns>
    /// <exception cref="InvalidOperationException">The <c>TIME_SYSTEM</c> is none of UTC, TAI, TDB, TT and GPS, or the span
    /// holds no state.</exception>
    public Window GetUseableWindow()
    {
        var scale = CcsdsTimeSystemMapping.ToTimeScale(Metadata.TimeSystemEnum, Metadata.TimeSystem);
        var start = (Metadata.UseableStartDate ?? Metadata.StartDate).ToTime(scale);
        var stop = (Metadata.UseableStopDate ?? Metadata.StopDate).ToTime(scale);
        var first = States[0].EpochDate.ToTime(scale);
        var last = States[^1].EpochDate.ToTime(scale);
        start = start > first ? start : first;
        stop = stop < last ? stop : last;
        return start <= stop
            ? new Window(start, stop)
            : throw new InvalidOperationException($"The useable span of the block that starts at {Metadata.StartTime:O} holds none of its states.");
    }

    /// <summary>The state at an epoch, interpolated as the metadata say.</summary>
    /// <param name="epoch">The epoch, in any time scale, inside <see cref="GetUseableWindow"/>.</param>
    /// <param name="observer">The centre, or null for the one <c>CENTER_NAME</c> names. It is built at each read: a caller of many
    /// reads gives it.</param>
    /// <returns>The state in SI units, in the frame of the block, in the ICRF for <c>EME2000</c> (or <c>J2000</c>), without a covariance.</returns>
    /// <remarks>
    /// <para>The states around the epoch are taken as <c>INTERPOLATION</c> and <c>INTERPOLATION_DEGREE</c> say, on each side of it
    /// or, near an end of the block, all of its nearest ones; a block with fewer states than the degree wants gives them all. Without
    /// <c>INTERPOLATION</c>, <see cref="OemInterpolation.Hermite"/>, and without a degree, 7. At the date of a state it is that
    /// state.</para>
    /// <para>The interpolation is on the values of the message, in its frame and its time system. No covariance is interpolated:
    /// <see cref="ToStateVectors"/> gives those of the message.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="epoch"/> is outside the useable span of the block.</exception>
    /// <exception cref="ArgumentException"><paramref name="observer"/> is null and the library does not know <c>CENTER_NAME</c>, or
    /// it is another body.</exception>
    /// <exception cref="InvalidOperationException">The time system, the interpolation or its degree (27 at most) is not one of the
    /// library, or the states are not in order.</exception>
    public StateVector GetStateVector(Time epoch, ILocalizable? observer = null)
    {
        if (!Covers(epoch))
        {
            var window = GetUseableWindow();
            throw new ArgumentOutOfRangeException(nameof(epoch), epoch,
                $"The epoch is outside the useable span of the block, [{window.StartDate}, {window.EndDate}].");
        }

        var interpolator = _interpolator.Value;
        var (position, velocity) = interpolator.At(interpolator.Ticks(epoch));
        observer = CcsdsCenterNames.Observer(Metadata.CenterName, observer!, epoch);
        var state = new StateVector(position, velocity, observer, epoch, CcsdsFrameNames.ToFrame(Metadata.ReferenceFrameEnum, Metadata.ReferenceFrame));
        return InLibraryFrame(state, null);
    }

    /// <summary>The states of the block in SI units, each with the covariance of its date when the block gives one.</summary>
    /// <param name="observer">The centre, or null for the one <c>CENTER_NAME</c> names.</param>
    /// <returns>The states in their order, in the frame of the block, in the ICRF for <c>EME2000</c> (or <c>J2000</c>); each covariance turned from
    /// its <c>COV_REF_FRAME</c> into the frame of its state, as <see cref="Opm.ToStateVector"/> does.</returns>
    /// <remarks>A covariance at the date of no state is in <see cref="Covariances"/> only.</remarks>
    /// <exception cref="ArgumentException"><paramref name="observer"/> is null and the library does not know <c>CENTER_NAME</c>, or
    /// it is another body.</exception>
    /// <exception cref="InvalidOperationException">The <c>TIME_SYSTEM</c> is none of UTC, TAI, TDB, TT and GPS, or a covariance
    /// cannot be turned into the frame of its state (<see cref="CovarianceMatrix.ToStateCovariance"/>).</exception>
    public IReadOnlyList<StateVector> ToStateVectors(ILocalizable? observer = null)
    {
        var scale = CcsdsTimeSystemMapping.ToTimeScale(Metadata.TimeSystemEnum, Metadata.TimeSystem);
        var frame = CcsdsFrameNames.ToFrame(Metadata.ReferenceFrameEnum, Metadata.ReferenceFrame);
        observer = CcsdsCenterNames.Observer(Metadata.CenterName, observer!, States[0].EpochDate.ToTime(scale));
        var covariances = new Dictionary<Time, CovarianceMatrix>();
        foreach (var covariance in Covariances)
        {
            covariances.TryAdd(covariance.EpochDate.ToTime(scale), covariance.Matrix);
        }

        var states = new StateVector[States.Count];
        for (int i = 0; i < states.Length; i++)
        {
            var epoch = States[i].EpochDate.ToTime(scale);
            states[i] = InLibraryFrame(new StateVector(States[i].Position, States[i].Velocity, observer, epoch, frame), covariances.GetValueOrDefault(epoch));
        }

        return Array.AsReadOnly(states);
    }

    /// <summary>Whether an epoch is in the useable span of the block, compared on the ticks of its time system.</summary>
    internal bool Covers(Time epoch)
    {
        var scale = CcsdsTimeSystemMapping.ToTimeScale(Metadata.TimeSystemEnum, Metadata.TimeSystem);
        var window = GetUseableWindow();
        long ticks = OemInterpolator.Ticks(epoch, scale);
        return ticks >= OemInterpolator.Ticks(window.StartDate, scale) && ticks <= OemInterpolator.Ticks(window.EndDate, scale);
    }

    /// <inheritdoc />
    public override string ToString() => $"OemSegment[{Metadata.StartTime:O} to {Metadata.StopTime:O}, {States.Count} states]";

    private StateVector InLibraryFrame(StateVector state, CovarianceMatrix? covariance)
    {
        var scale = CcsdsTimeSystemMapping.ToTimeScale(Metadata.TimeSystemEnum, Metadata.TimeSystem);
        return CcsdsStates.InLibraryFrame(state, Metadata.ReferenceFrameEnum, Metadata.ReferenceFrameEpochDate?.ToTime(scale), covariance);
    }
}
