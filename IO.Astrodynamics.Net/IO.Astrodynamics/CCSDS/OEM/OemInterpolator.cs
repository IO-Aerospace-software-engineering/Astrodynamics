// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The states of a block of an OEM at any date of it, interpolated as its metadata say, in the frame and the time system of the
/// block: the states around the date, as many as the degree wants, centred on its interval and shifted inside the block.
/// </summary>
internal sealed class OemInterpolator
{
    /// <summary>The degree without <c>INTERPOLATION_DEGREE</c>, and the greatest without <c>INTERPOLATION</c>.</summary>
    internal const int DefaultDegree = 7;

    /// <summary>The greatest degree interpolated, that of the SPK types 9 and 13 of SPICE: beyond it a polynomial through evenly
    /// spaced states amplifies their rounding.</summary>
    internal const int MaximumDegree = 27;

    private readonly IReadOnlyList<OemStateVector> _states;
    private readonly long[] _ticks;
    private readonly TimeScale _scale;
    private readonly OemInterpolation _method;
    private readonly int _nodes;

    /// <param name="metadata">The metadata of the block.</param>
    /// <param name="states">Its states.</param>
    /// <exception cref="InvalidOperationException">The time system, the interpolation or its degree is not one of the library, or
    /// the dates of the states are not in increasing order.</exception>
    internal OemInterpolator(OemMetadata metadata, IReadOnlyList<OemStateVector> states)
    {
        _states = states;
        _scale = CcsdsTimeSystemMapping.ToTimeScale(metadata.TimeSystemEnum, metadata.TimeSystem);
        _method = metadata.Interpolation == null
            ? OemInterpolation.Hermite
            : metadata.InterpolationEnum ?? throw new InvalidOperationException(
                $"INTERPOLATION '{metadata.Interpolation}' is not one of LINEAR, LAGRANGE and HERMITE: the states of the block are read by {nameof(OemSegment.ToStateVectors)}.");
        int degree = metadata.InterpolationDegree ?? DefaultDegree;
        if (degree > MaximumDegree && _method != OemInterpolation.Linear)
        {
            throw new InvalidOperationException($"INTERPOLATION_DEGREE {degree} is above {MaximumDegree}, the greatest this library interpolates.");
        }

        _nodes = System.Math.Min(states.Count, NodesOf(_method, degree));
        _ticks = states.Select(state => Ticks(state.EpochDate.ToTime(_scale))).ToArray();
        for (int i = 1; i < _ticks.Length; i++)
        {
            if (_ticks[i] <= _ticks[i - 1])
            {
                throw new InvalidOperationException($"The states of the block are not in increasing order of date at {states[i].Epoch:O}: none is interpolated.");
            }
        }
    }

    /// <summary>The number of states an interpolation takes for a degree.</summary>
    internal static int NodesOf(OemInterpolation method, int degree) => method switch
    {
        OemInterpolation.Linear => 2,
        OemInterpolation.Lagrange => degree + 1,
        _ => degree / 2 + 1 // 2n - 1 at least the degree, which is odd by its nature
    };

    /// <summary>A date in ticks of the calendar in which the seconds between two dates are counted: that of the time system, TAI for
    /// UTC, whose calendar skips the leap seconds.</summary>
    internal long Ticks(Time time) => Ticks(time, _scale);

    /// <inheritdoc cref="Ticks(Time)"/>
    internal static long Ticks(Time time, TimeScale scale) => time.ConvertTo(scale == TimeScale.UTC ? TimeScale.TAI : scale).DateTime.Ticks;

    /// <summary>The first and the last date of the states, in ticks.</summary>
    internal (long First, long Last) Span => (_ticks[0], _ticks[^1]);

    /// <summary>The position (m) and the velocity (m/s) at a date between the first and the last state.</summary>
    internal (Vector3 Position, Vector3 Velocity) At(long ticks)
    {
        int i = Array.BinarySearch(_ticks, ticks);
        if (i >= 0)
        {
            return (_states[i].Position, _states[i].Velocity);
        }

        // The interval of the date, then its states: as many on each side, or around the nearest state for an odd number
        i = ~i - 1;
        int first = _nodes % 2 == 0
            ? i - _nodes / 2 + 1
            : (ticks - _ticks[i] <= _ticks[i + 1] - ticks ? i : i + 1) - _nodes / 2;
        first = System.Math.Clamp(first, 0, _states.Count - _nodes);

        // The seconds and the positions from the state before the date, so that no digit is lost to their size
        var origin = _states[i].Position;
        double Seconds(long t) => (t - _ticks[i]) / (double)TimeSpan.TicksPerSecond;
        double at = Seconds(ticks);
        if (_method == OemInterpolation.Hermite)
        {
            var times = new double[2 * _nodes];
            var values = new Vector3[2 * _nodes];
            var rates = new Vector3[2 * _nodes];
            for (int n = 0; n < 2 * _nodes; n++)
            {
                var state = _states[first + n / 2];
                times[n] = Seconds(_ticks[first + n / 2]);
                values[n] = state.Position - origin;
                rates[n] = state.Velocity;
            }

            var (offset, velocity) = Newton(times, values, rates, at);
            return (origin + offset, velocity);
        }

        var nodes = Enumerable.Range(first, _nodes).ToArray();
        var seconds = nodes.Select(n => Seconds(_ticks[n])).ToArray();
        return (origin + Newton(seconds, nodes.Select(n => _states[n].Position - origin).ToArray(), null, at).Value,
            Newton(seconds, nodes.Select(n => _states[n].Velocity).ToArray(), null, at).Value);
    }

    // The polynomial through the values at the times, and its rate, by Newton's divided differences; a time given twice takes the
    // rate there too, the difference of two equal times
    private static (Vector3 Value, Vector3 Rate) Newton(double[] times, Vector3[] values, Vector3[]? rates, double at)
    {
        var differences = values;
        int n = times.Length;
        for (int order = 1; order < n; order++)
        {
            for (int i = n - 1; i >= order; i--)
            {
                double span = times[i] - times[i - order];
                differences[i] = span == 0.0 ? rates![i] : (differences[i] - differences[i - 1]) / span;
            }
        }

        var value = differences[n - 1];
        var rate = Vector3.Zero;
        for (int i = n - 2; i >= 0; i--)
        {
            double t = at - times[i];
            rate = rate * t + value;
            value = value * t + differences[i];
        }

        return (value, rate);
    }
}
