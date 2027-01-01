// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The gravitational parameter GM of a body with the time scale of its seconds. A GM is in m³/s², so its number depends on
/// the second that counts it: the Earth's is 3.986004415e14 in TT, the scale of a geocentric orbit, and 3.986004355e14 in
/// TDB, the scale of the planetary ephemerides, for one and the same attraction.
/// </summary>
/// <remarks>
/// <para>
/// The two numbers differ by 1.5e-8, about 20 m a day along a low Earth orbit. A bare number does not say which one it is, so
/// the library takes none: a body and a gravity model are given a <see cref="GravitationalParameter"/>, and the body converts
/// it to the scale of its <see cref="ReferenceSystem"/>.
/// </para>
/// <para>
/// The ratio is that of IERS Conventions (2010), G. Petit and B. Luzum (eds.), IERS Technical Note 36, table 1.1 and
/// chapter 10: GM_TT = GM_TCG (1 − L_G), GM_TDB = GM_TCB (1 − L_B) and GM_TCB = GM_TCG, hence
/// GM_TT = GM_TDB (1 − L_G) / (1 − L_B), with L_G = 6.969290134e-10 and L_B = 1.550519768e-8, two defining constants.
/// </para>
/// </remarks>
public readonly record struct GravitationalParameter
{
    // The two defining constants, IAU 2000 resolution B1.9 (L_G) and IAU 2006 resolution B3 (L_B)
    private const double LG = 6.969290134e-10;
    private const double LB = 1.550519768e-8;

    private const double TtOverTdb = (1.0 - LG) / (1.0 - LB);

    /// <summary>A gravitational parameter and the time scale of its seconds.</summary>
    /// <param name="value">The value, in m³/s², finite and above 0.</param>
    /// <param name="scale">The scale of its seconds: <see cref="TimeScale.TT"/> or <see cref="TimeScale.TDB"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is not finite and above 0, or
    /// <paramref name="scale"/> is another scale than TT and TDB.</exception>
    public GravitationalParameter(double value, TimeScale scale)
    {
        if (!OrbitalParameters.OrbitalParameters.IsGravitationalParameter(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "A gravitational parameter must be finite and above 0 (m³/s²).");
        }

        Value = value;
        Scale = RequireDynamical(scale);
    }

    /// <summary>The value, in m³/s², counted in the seconds of <see cref="Scale"/>.</summary>
    public double Value { get; }

    /// <summary>The time scale of the seconds of <see cref="Value"/>: TT or TDB.</summary>
    public TimeScale Scale { get; }

    /// <summary>The same attraction counted in the seconds of <paramref name="scale"/>; itself when it is in that scale.</summary>
    /// <param name="scale"><see cref="TimeScale.TT"/> or <see cref="TimeScale.TDB"/>.</param>
    /// <returns>The gravitational parameter in <paramref name="scale"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> is another scale than TT and TDB.</exception>
    public GravitationalParameter In(TimeScale scale)
    {
        if (RequireDynamical(scale) == Scale)
        {
            return this;
        }

        return new GravitationalParameter(scale == TimeScale.TT ? Value * TtOverTdb : Value / TtOverTdb, scale);
    }

    /// <summary>The value in the shortest form that reads back to it and its scale: <c>398600441500000 m³/s² (TT)</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Value:R} m³/s² ({Scale})");

    /// <summary>
    /// This gravitational parameter, refused when it is the default of the type, which has no value.
    /// </summary>
    /// <param name="paramName">The name of the argument it was given as.</param>
    /// <exception cref="ArgumentException">It is <c>default</c>.</exception>
    internal GravitationalParameter Required(string paramName) => Value > 0.0
        ? this
        : throw new ArgumentException("The gravitational parameter has no value: build it with new GravitationalParameter(value, scale).", paramName);

    private static TimeScale RequireDynamical(TimeScale scale) => scale is TimeScale.TT or TimeScale.TDB
        ? scale
        : throw new ArgumentOutOfRangeException(nameof(scale), scale,
            "The seconds of a gravitational parameter are those of TT (a geocentric orbit) or of TDB (the planetary ephemerides).");
}
