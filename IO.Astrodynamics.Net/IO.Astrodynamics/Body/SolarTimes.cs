// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body;

/// <summary>
/// The local solar time of #1000 (design PR #1009, approved by S. Guillet, 2026-12-17): the true solar time of CSPICE
/// <c>et2lst_c</c> (the apparent Sun, LT+S, seen from the centre of the body in its body-fixed frame; M1 of the design),
/// the mean solar time of the Earth by UT1 plus the longitude, and the mean local time of a node by the mean Sun of
/// Aoki et al. (1982) in the mean equator and equinox of date (M3), each a time of day in [0, 24 h).
/// </summary>
internal static class SolarTimes
{
    private const double SecondsPerDay = 86400.0;

    /// <summary>
    /// The provider of UT1 − UTC of the mean solar time at a longitude: the Earth orientation parameters of the process
    /// (<see cref="Configuration.EarthOrientationParameters"/>, #994), none (UT1 = UTC, within 0.9 s) when they are not set.
    /// </summary>
    internal static IEarthOrientationParameters EarthOrientation =>
        Configuration.Instance.EarthOrientationParameters ?? NullEop.Instance;

    /// <summary>The time of day of an hour angle: (angle mod 2π) · 86400 s / 2π, the nearest tick, 24 h read as 0.</summary>
    internal static TimeSpan TimeOfDay(double hourAngle)
    {
        double seconds = SpecialFunctions.NormalizeAngle(hourAngle) * SecondsPerDay / Constants.TwoPi;
        var span = Time.SecondsToSpan(seconds);
        return span.Ticks >= TimeSpan.TicksPerDay ? TimeSpan.Zero : span;
    }

    /// <summary>The time of day 12 h from <paramref name="timeOfDay"/>, modulo 24 h, exact in ticks.</summary>
    internal static TimeSpan Opposite(TimeSpan timeOfDay)
    {
        long ticks = timeOfDay.Ticks + TimeSpan.TicksPerDay / 2;
        return new TimeSpan(ticks >= TimeSpan.TicksPerDay ? ticks - TimeSpan.TicksPerDay : ticks);
    }

    /// <summary>The hour angle of a time of day: the inverse of <see cref="TimeOfDay"/>, in [0, 2π).</summary>
    internal static double HourAngle(TimeSpan timeOfDay) => timeOfDay.Ticks / (double)TimeSpan.TicksPerDay * Constants.TwoPi;

    /// <summary>
    /// The planetocentric longitude of the Sun in the body-fixed frame of <paramref name="body"/>, seen from its centre
    /// with LT+S, the Sun of <c>et2lst_c</c>.
    /// </summary>
    internal static double SunLongitude(CelestialBody body, in Time epoch)
    {
        var sun = Stars.SunBody.GetEphemeris(epoch, body, body.Frame, Aberration.LtS).Position;
        return System.Math.Atan2(sun.Y, sun.X);
    }

    /// <summary>The local true solar time at the planetocentric east longitude: (λ − λ☉ + π), as <c>et2lst_c</c>.</summary>
    internal static TimeSpan True(CelestialBody body, double longitude, in Time epoch)
    {
        return TimeOfDay(longitude - SunLongitude(body, epoch) + Constants.PI);
    }

    /// <summary>
    /// The local mean solar time of the Earth at the east longitude of its body-fixed frame: UT1 from midnight plus the
    /// longitude, mean solar time at Greenwich being UT1.
    /// </summary>
    internal static TimeSpan MeanAtLongitude(double longitude, in Time epoch)
    {
        // UT1 from midnight as Ut1.DaysFromJ2000 reads it (iauUtcut1), from the exact ticks of the UTC calendar: the label of
        // the second before plus one second inside a leap second, plus UT1 − UTC read at that label
        var utc = epoch.ConvertTo(TimeScale.UTC);
        double seconds = utc.DateTime.TimeOfDay.Ticks / (double)TimeSpan.TicksPerSecond
                         + (TimeScaleConversions.IsInLeapSecond(epoch) ? 1.0 : 0.0)
                         + EarthOrientation.GetDeltaUT1(utc);
        return TimeOfDay(seconds / SecondsPerDay * Constants.TwoPi + longitude);
    }

    /// <summary>
    /// The right ascension of the fictitious mean Sun of Aoki et al. (1982), the IAU 1982 GMST relation, in the mean
    /// equinox of date: 18h41m50.54841s + 8640184.812866 s T + 0.093104 s T² − 6.2e-6 s T³, T the Julian centuries
    /// of UT1 from J2000, taken as UTC (0.9 s of UT1 − UTC move it by 2.5 ms). Confirmed by S. Guillet, 2026-12-18.
    /// </summary>
    internal static double MeanSunRightAscension(in Time epoch)
    {
        double t = epoch.ConvertTo(TimeScale.UTC).Centuries();
        double seconds = 67310.54841 + (8640184.812866 + (0.093104 - 6.2e-6 * t) * t) * t;
        return SpecialFunctions.NormalizeAngle(seconds / SecondsPerDay * Constants.TwoPi);
    }

    /// <summary>
    /// The rotation of ICRF to the mean equator and equinox of date: the IAU 2006 bias-precession matrix of
    /// <see cref="Iau2006Model.FukushimaWilliamsAngles"/>, SOFA <c>iauPmat06</c>, at the TT centuries of the epoch.
    /// </summary>
    internal static Matrix IcrfToMeanOfDate(in Time epoch)
    {
        var (gamb, phib, psib, epsa) = Iau2006Model.FukushimaWilliamsAngles(epoch.ConvertTo(TimeScale.TT).Centuries());
        return Iau2006Model.FukushimaWilliamsMatrix(gamb, phib, psib, epsa);
    }

    /// <summary>
    /// The mean local time of the ascending node of the plane of <paramref name="angularMomentumIcrf"/>: the node of the
    /// plane on the mean equator of date, 12 h + (α_node − α_m).
    /// </summary>
    internal static TimeSpan MeanOfNode(in Vector3 angularMomentumIcrf, in Time epoch)
    {
        var h = IcrfToMeanOfDate(epoch) * angularMomentumIcrf;
        var node = RequireNode(h);
        return TimeOfDay(System.Math.Atan2(node.Y, node.X) - MeanSunRightAscension(epoch) + Constants.PI);
    }

    /// <summary>
    /// The true local time of the ascending node of the plane of <paramref name="angularMomentumIcrf"/>: the node on the
    /// equator of the body-fixed frame, the true solar time at its longitude.
    /// </summary>
    internal static TimeSpan TrueOfNode(CelestialBody body, in Vector3 angularMomentumIcrf, in Time epoch)
    {
        var h = angularMomentumIcrf.Rotate(Frame.ICRF.ToFrame(body.Frame, epoch).Rotation);
        var node = RequireNode(h);
        return True(body, System.Math.Atan2(node.Y, node.X), epoch);
    }

    /// <summary>
    /// The direction of the ascending node, ẑ × h, of the plane of the angular momentum <paramref name="h"/> given in the
    /// frame of the equator; a plane within 1e-12 rad of the equator, whose node the rounding of the rotations decides,
    /// holds none.
    /// </summary>
    private static Vector3 RequireNode(in Vector3 h)
    {
        var node = Vector3.VectorZ.Cross(h);
        if (!(System.Math.Sqrt(node.X * node.X + node.Y * node.Y) > NodeSineThreshold * h.Magnitude()))
        {
            throw new InvalidOperationException(
                "The orbit plane holds no node: it lies within 1e-12 rad of the equator of the body (its angular momentum along the pole).");
        }

        return node;
    }

    // The sine of the inclination below which a plane holds no node (the rounding of the rotations is about 1e-16)
    private const double NodeSineThreshold = 1e-12;

    /// <summary>
    /// The body of a local solar time: a celestial body other than the Sun, and the Earth for the mean kind.
    /// </summary>
    internal static void Check(CelestialBody body, SolarTimeKind kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "The kind of solar time is not a member of SolarTimeKind.");
        }

        if (body.NaifId == Stars.Sun.NaifId)
        {
            throw new InvalidOperationException("The Sun has no local solar time.");
        }

        if (kind == SolarTimeKind.Mean && body.NaifId != PlanetsAndMoons.Earth.NaifId)
        {
            throw new ArgumentException(
                $"The mean solar time is that of the Earth's mean Sun (UT1); {body.Name} ({body.NaifId}) has the true solar time only.",
                nameof(kind));
        }
    }
}
