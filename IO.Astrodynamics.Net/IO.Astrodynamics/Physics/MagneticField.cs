// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The magnetic field of a <see cref="GeomagneticModel"/> at a point and an epoch (#1001): the vector, its components
/// north, east and down, its elements and the geomagnetic coordinates of the point. A result of the library.
/// </summary>
/// <remarks>
/// North, east and down are the axes of the geodetic normal of <see cref="Coordinates"/> on its datum, the frame of the
/// IGRF programs for a geodetic input and of every published declination and inclination; at a geographic pole, north is
/// the direction of the meridian of the longitude of <see cref="Coordinates"/>. The vector itself depends on no datum.
/// </remarks>
public sealed record MagneticField
{
    internal MagneticField(Time epoch, Vector3 position, Vector3 vector, Planetodetic coordinates, double north,
        double east, double down, double geomagneticLatitude, double geomagneticLongitude)
    {
        Epoch = epoch;
        Position = position;
        Vector = vector;
        Coordinates = coordinates;
        North = north;
        East = east;
        Down = down;
        GeomagneticLatitude = geomagneticLatitude;
        GeomagneticLongitude = geomagneticLongitude;
    }

    /// <summary>The epoch.</summary>
    public Time Epoch { get; }

    /// <summary>The body-fixed frame of the Earth (its <see cref="IO.Astrodynamics.Body.CelestialBody.Frame"/>) of <see cref="Position"/> and
    /// <see cref="Vector"/>, read from the data provider at each read (the field itself reads none).</summary>
    /// <exception cref="InvalidOperationException">The data provider gives no data of the Earth (SPICE before its kernels are
    /// loaded).</exception>
    public Frame Frame => PlanetsAndMoons.EarthBody.Frame;

    /// <summary>The point, m, in <see cref="Frame"/>.</summary>
    public Vector3 Position { get; }

    /// <summary>The field, T, in <see cref="Frame"/>.</summary>
    public Vector3 Vector { get; }

    /// <summary>The geodetic coordinates of the point on the datum of <see cref="North"/>, <see cref="East"/> and
    /// <see cref="Down"/>, never without a datum.</summary>
    public Planetodetic Coordinates { get; }

    /// <summary>The northward component, X, T.</summary>
    public double North { get; }

    /// <summary>The eastward component, Y, T.</summary>
    public double East { get; }

    /// <summary>The downward component, Z, T.</summary>
    public double Down { get; }

    /// <summary>The total intensity, F, T.</summary>
    public double Magnitude => Vector.Magnitude();

    /// <summary>The horizontal intensity, H = √(X² + Y²), T.</summary>
    public double HorizontalIntensity => System.Math.Sqrt(North * North + East * East);

    /// <summary>The declination, D = atan2(Y, X), rad, positive east of north, in (−π, π].</summary>
    public double Declination => Angles.HalfOpen(System.Math.Atan2(East, North));

    /// <summary>The inclination, I = atan2(Z, H), rad, positive downward, in [−π/2, π/2].</summary>
    public double Inclination => System.Math.Atan2(Down, HorizontalIntensity);

    /// <summary>The geomagnetic latitude of the point, rad: its latitude about the centred dipole of the epoch
    /// (<see cref="GeomagneticModel.GetDipole"/>).</summary>
    public double GeomagneticLatitude { get; }

    /// <summary>The geomagnetic longitude of the point, rad, in (−π, π], from the half-meridian of the dipole that holds
    /// the geographic south pole.</summary>
    public double GeomagneticLongitude { get; }

    /// <summary>The field in a frame at <see cref="Epoch"/>: <see cref="Frame.ICRF"/>, the frame of a spacecraft (the
    /// reading of a magnetometer aligned with it), any frame the data provider knows.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The field, T, in <paramref name="frame"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="frame"/> is null.</exception>
    /// <exception cref="ArgumentException">The data provider knows no frame of the name of <paramref name="frame"/>, as
    /// <see cref="Frame.ToFrame(Frame, Time)"/>.</exception>
    /// <exception cref="InvalidOperationException">The data do not give the orientation of a frame at the epoch, or no data of
    /// the Earth.</exception>
    public Vector3 ToFrame(Frame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        try
        {
            return Vector.Rotate(Frame.ToFrame(frame, Epoch).Rotation);
        }
        catch (ArgumentException e) when (SpiceApi.IsUnknownFrameErrorOfAnotherParameter(e, frame, nameof(frame)))
        {
            throw SpiceApi.UnknownFrameError(e, frame, nameof(frame));
        }
    }
}
