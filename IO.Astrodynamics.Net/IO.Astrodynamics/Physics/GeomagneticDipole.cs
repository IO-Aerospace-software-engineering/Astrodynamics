// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The centred dipole of a geomagnetic model at an epoch, its terms of degree 1 (g₁⁰, g₁¹, h₁¹): the axis that the
/// geomagnetic coordinates of <see cref="MagneticField"/> are measured from (#1001).
/// </summary>
/// <remarks>
/// B₀ = √(g₁⁰² + g₁¹² + h₁¹²); the boreal geomagnetic pole, where the axis of the dipole pierces the northern hemisphere,
/// at the colatitude acos(−g₁⁰ / B₀) and the east longitude atan2(−h₁¹, −g₁¹) (80.789° N, 72.763° W for IGRF-14 at
/// 2025.0); the moment 4π a³ B₀ / μ₀, a = 6371.2 km.
/// </remarks>
public sealed record GeomagneticDipole
{
    private const double MagneticConstantOver4Pi = 1e-7; // μ₀ / 4π, T·m/A

    internal GeomagneticDipole(Time epoch, double g10, double g11, double h11)
    {
        Epoch = epoch;
        ReferenceField = System.Math.Sqrt(g10 * g10 + g11 * g11 + h11 * h11);
        NorthPoleLatitude = Constants.HalfPi - System.Math.Acos(-g10 / ReferenceField);
        NorthPoleLongitude = Angles.HalfOpen(System.Math.Atan2(-h11, -g11));
        double r = GeomagneticModel.ReferenceRadius;
        Moment = ReferenceField * r * r * r / MagneticConstantOver4Pi;
    }

    /// <summary>The epoch.</summary>
    public Time Epoch { get; }

    /// <summary>B₀, the field of the dipole at the reference radius on its equator, T.</summary>
    public double ReferenceField { get; }

    /// <summary>The magnetic moment of the dipole, A·m².</summary>
    public double Moment { get; }

    /// <summary>The geocentric latitude of the boreal geomagnetic pole, rad.</summary>
    public double NorthPoleLatitude { get; }

    /// <summary>The east longitude of the boreal geomagnetic pole, rad, in (−π, π].</summary>
    public double NorthPoleLongitude { get; }

    // The axes of the centred dipole coordinates in the Earth's body-fixed frame (Laundal and Richmond, Space Sci. Rev.
    // 206, 2017, §3.1, confirmed by S. Guillet, 2026-12-18): z toward the boreal pole, y = ẑ × z / |ẑ × z|, x = y × z, so that
    // the prime meridian is the half-plane of the geographic south pole
    internal (Vector3 X, Vector3 Y, Vector3 Z) Axes()
    {
        double cosLat = System.Math.Cos(NorthPoleLatitude);
        var z = new Vector3(cosLat * System.Math.Cos(NorthPoleLongitude), cosLat * System.Math.Sin(NorthPoleLongitude),
            System.Math.Sin(NorthPoleLatitude));
        var y = new Vector3(-System.Math.Sin(NorthPoleLongitude), System.Math.Cos(NorthPoleLongitude), 0.0);
        var x = y.Cross(z);
        return (x, y, z);
    }
}
