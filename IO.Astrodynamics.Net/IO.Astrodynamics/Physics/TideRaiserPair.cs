// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// Two bodies that raise a tide, their positions and their GM side by side, one in each lane, so that the tide of the two is
/// computed at once: the Moon and the Sun for the Earth. The bodies of a <see cref="SolidTide"/> are taken two by two; the last
/// one of an odd number is in both lanes, with a GM of 0 in the second.
/// </summary>
internal readonly struct TideRaiserPair
{
    internal TideRaiserPair(Vector128<double> x, Vector128<double> y, Vector128<double> z, Vector128<double> gm)
    {
        X = x;
        Y = y;
        Z = z;
        GM = gm;
    }

    internal TideRaiserPair(in Vector3 first, in Vector3 second, Vector128<double> gm)
        : this(Vector128.Create(first.X, second.X), Vector128.Create(first.Y, second.Y), Vector128.Create(first.Z, second.Z), gm)
    {
    }

    internal Vector128<double> X { get; }
    internal Vector128<double> Y { get; }
    internal Vector128<double> Z { get; }

    /// <summary>Their GM as attracting bodies, in m³/s².</summary>
    internal Vector128<double> GM { get; }

    /// <summary>The number of pairs of <paramref name="raisers"/>.</summary>
    internal static int Count(IReadOnlyList<CelestialItem> raisers) => (raisers.Count + 1) / 2;

    /// <summary>The bodies of the pair <paramref name="index"/> of <paramref name="raisers"/>, and their GM.</summary>
    internal static (CelestialItem First, CelestialItem Second, Vector128<double> GM) Of(IReadOnlyList<CelestialItem> raisers, int index)
    {
        var first = raisers[2 * index];
        return 2 * index + 1 < raisers.Count
            ? (first, raisers[2 * index + 1], Vector128.Create(first.EphemerisGM, raisers[2 * index + 1].EphemerisGM))
            : (first, first, Vector128.Create(first.EphemerisGM, 0.0));
    }

    /// <summary>The two bodies seen from another origin, at <paramref name="origin"/> in the two lanes.</summary>
    internal TideRaiserPair From(in TideRaiserPair origin) => new(X - origin.X, Y - origin.Y, Z - origin.Z, GM);

    /// <summary>The two vectors rotated, the doubles of <see cref="Vector3.Rotate"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal TideRaiserPair Rotate(in Quaternion quaternion)
    {
        double w = quaternion.W;
        double qx = quaternion.VectorPart.X, qy = quaternion.VectorPart.Y, qz = quaternion.VectorPart.Z;

        // q (0, v), then its product by the conjugate of q
        var pw = -(qx * X + qy * Y + qz * Z);
        var px = X * w + (qy * Z - qz * Y);
        var py = Y * w + (qz * X - qx * Z);
        var pz = Z * w + (qx * Y - qy * X);
        qx = -qx;
        qy = -qy;
        qz = -qz;
        return new TideRaiserPair(
            qx * pw + px * w + (py * qz - pz * qy),
            qy * pw + py * w + (pz * qx - px * qz),
            qz * pw + pz * w + (px * qy - py * qx), GM);
    }
}
