// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The calculation of a <see cref="SolidTide"/> for one field, as corrections to the normalized coefficients C̄_nm and S̄_nm of
/// the lowest degrees. It may keep what it computed last: one instance belongs to one field, and is not thread-safe.
/// </summary>
/// <param name="degree">The highest degree the tide changes.</param>
internal abstract class TideCalculation(int degree)
{
    /// <summary>The highest degree the tide changes, 2 or more.</summary>
    internal int Degree { get; } = degree;

    /// <summary>
    /// The coefficients at an epoch, those of the model plus the corrections, written into <paramref name="c"/> and
    /// <paramref name="s"/> at <see cref="GeodesyLegendreRecursion.Index"/> for the degrees 2 to <see cref="Degree"/>; those of
    /// degree 0 and 1, which no tide changes, are not written.
    /// </summary>
    /// <param name="raisers">The bodies that raise the tide, from the centre of the body, in the body-fixed axes of the field.</param>
    /// <param name="gravitationalParameter">The GM of the model, in m³/s².</param>
    /// <param name="referenceRadius">The reference radius of the model, in m.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="axes">The body-fixed axes of the field.</param>
    /// <param name="staticC">The C̄_nm of the model, to <see cref="Degree"/> or more, as the three others.</param>
    /// <param name="staticS">The S̄_nm of the model.</param>
    /// <param name="c">The C̄_nm at the epoch.</param>
    /// <param name="s">The S̄_nm at the epoch.</param>
    internal abstract void Evaluate(ReadOnlySpan<TideRaiserPair> raisers, double gravitationalParameter, double referenceRadius,
        in Time epoch, Frame axes, ReadOnlySpan<double> staticC, ReadOnlySpan<double> staticS, Span<double> c, Span<double> s);

    private protected static int Index(int n, int m) => GeodesyLegendreRecursion.Index(n, m);
}
