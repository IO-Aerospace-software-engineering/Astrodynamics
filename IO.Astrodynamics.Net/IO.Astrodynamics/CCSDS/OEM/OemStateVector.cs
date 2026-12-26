// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// A line of the ephemeris of an OEM (CCSDS 502.0-B-3, 5.2.4): a date, a position, a velocity and, when the message gives it, an
/// acceleration, in the units of the message (km, km/s, km/s²), its <c>TIME_SYSTEM</c> and its <c>REF_FRAME</c>.
/// </summary>
/// <remarks><see cref="OemSegment.ToStateVectors"/> gives the states in SI units.</remarks>
public sealed class OemStateVector
{
    // The factor of the conversion of km, km/s and km/s² to m, m/s and m/s²
    internal const double KilometersToMeters = 1000.0;

    /// <summary>Initializes a line of an ephemeris.</summary>
    /// <param name="epoch">The date, the clock reading in the <c>TIME_SYSTEM</c> of the block.</param>
    /// <param name="x">The X position, km.</param>
    /// <param name="y">The Y position, km.</param>
    /// <param name="z">The Z position, km.</param>
    /// <param name="xDot">The X velocity, km/s.</param>
    /// <param name="yDot">The Y velocity, km/s.</param>
    /// <param name="zDot">The Z velocity, km/s.</param>
    /// <param name="acceleration">The acceleration, km/s², or null.</param>
    /// <exception cref="ArgumentOutOfRangeException">A component is not finite, in km or in m.</exception>
    public OemStateVector(DateTime epoch, double x, double y, double z, double xDot, double yDot, double zDot, Vector3? acceleration = null)
        : this(CcsdsDate.FromReading(epoch), x, y, z, xDot, yDot, zDot, acceleration)
    {
    }

    internal OemStateVector(CcsdsDate epoch, double x, double y, double z, double xDot, double yDot, double zDot, Vector3? acceleration)
    {
        EpochDate = epoch;
        X = CcsdsValues.RequireFiniteInSiUnits(x, KilometersToMeters, "km", nameof(x));
        Y = CcsdsValues.RequireFiniteInSiUnits(y, KilometersToMeters, "km", nameof(y));
        Z = CcsdsValues.RequireFiniteInSiUnits(z, KilometersToMeters, "km", nameof(z));
        XDot = CcsdsValues.RequireFiniteInSiUnits(xDot, KilometersToMeters, "km/s", nameof(xDot));
        YDot = CcsdsValues.RequireFiniteInSiUnits(yDot, KilometersToMeters, "km/s", nameof(yDot));
        ZDot = CcsdsValues.RequireFiniteInSiUnits(zDot, KilometersToMeters, "km/s", nameof(zDot));
        if (acceleration is { } a)
        {
            CcsdsValues.RequireFiniteInSiUnits(a.X, KilometersToMeters, "km/s²", nameof(acceleration));
            CcsdsValues.RequireFiniteInSiUnits(a.Y, KilometersToMeters, "km/s²", nameof(acceleration));
            CcsdsValues.RequireFiniteInSiUnits(a.Z, KilometersToMeters, "km/s²", nameof(acceleration));
        }

        Acceleration = acceleration;
    }

    /// <summary>The date, the clock reading in the <c>TIME_SYSTEM</c> of the block; inside a leap second, the second before
    /// (23:59:59.f), whose instant the conversions and the writers keep.</summary>
    public DateTime Epoch => EpochDate.Reading;

    /// <summary>The date with its instant inside a leap second.</summary>
    internal CcsdsDate EpochDate { get; }

    /// <summary>The X position, km.</summary>
    public double X { get; }

    /// <summary>The Y position, km.</summary>
    public double Y { get; }

    /// <summary>The Z position, km.</summary>
    public double Z { get; }

    /// <summary>The X velocity, km/s.</summary>
    public double XDot { get; }

    /// <summary>The Y velocity, km/s.</summary>
    public double YDot { get; }

    /// <summary>The Z velocity, km/s.</summary>
    public double ZDot { get; }

    /// <summary>The acceleration (<c>X_DDOT</c>, <c>Y_DDOT</c>, <c>Z_DDOT</c>), km/s²; null when the line gives none. No
    /// interpolation reads it.</summary>
    public Vector3? Acceleration { get; }

    /// <summary>The position, m.</summary>
    internal Vector3 Position => new(X * KilometersToMeters, Y * KilometersToMeters, Z * KilometersToMeters);

    /// <summary>The velocity, m/s.</summary>
    internal Vector3 Velocity => new(XDot * KilometersToMeters, YDot * KilometersToMeters, ZDot * KilometersToMeters);

    /// <inheritdoc />
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"OemStateVector[Epoch={Epoch:O}, Pos=({X:F3},{Y:F3},{Z:F3}) km, Vel=({XDot:F6},{YDot:F6},{ZDot:F6}) km/s]");
}
