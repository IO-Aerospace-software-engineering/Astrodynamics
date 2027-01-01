// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The positions of the Moon and the Sun from the centre of the Earth, in m, side by side: each component holds that of the
/// Moon in its first lane and that of the Sun in its second, so that the tide of the two is computed at once.
/// </summary>
internal readonly struct TideRaiserPositions
{
    internal TideRaiserPositions(Vector128<double> x, Vector128<double> y, Vector128<double> z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    internal TideRaiserPositions(in Vector3 moon, in Vector3 sun)
        : this(Vector128.Create(moon.X, sun.X), Vector128.Create(moon.Y, sun.Y), Vector128.Create(moon.Z, sun.Z))
    {
    }

    internal Vector128<double> X { get; }
    internal Vector128<double> Y { get; }
    internal Vector128<double> Z { get; }

    public static TideRaiserPositions operator -(in TideRaiserPositions left, in TideRaiserPositions right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    /// <summary>The two vectors rotated, the doubles of <see cref="Vector3.Rotate"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal TideRaiserPositions Rotate(in Quaternion quaternion)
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
        return new TideRaiserPositions(
            qx * pw + px * w + (py * qz - pz * qy),
            qy * pw + py * w + (pz * qx - px * qz),
            qz * pw + pz * w + (px * qy - py * qx));
    }
}
