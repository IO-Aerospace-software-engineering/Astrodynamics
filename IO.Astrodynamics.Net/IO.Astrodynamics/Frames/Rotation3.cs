// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// A 3 × 3 rotation matrix held in nine doubles, for the IAU 2006/2000B chain of the managed frames (#971): the
/// arithmetic of <see cref="Matrix.CreateRotationMatrixX"/>, <see cref="Matrix.CreateRotationMatrixY"/>,
/// <see cref="Matrix.CreateRotationMatrixZ"/>, <see cref="Matrix.Multiply(Matrix)"/>, <see cref="Matrix.Transpose"/> and
/// <see cref="Matrix.ToQuaternion"/>, term for term and in the same order, so the same doubles, without the allocation of a
/// <see cref="Matrix"/> per factor (eight factors and their products for each orientation of TIRS before #971).
/// </summary>
internal readonly struct Rotation3
{
    private readonly double _m00, _m01, _m02, _m10, _m11, _m12, _m20, _m21, _m22;

    private Rotation3(double m00, double m01, double m02, double m10, double m11, double m12, double m20, double m21, double m22)
    {
        _m00 = m00;
        _m01 = m01;
        _m02 = m02;
        _m10 = m10;
        _m11 = m11;
        _m12 = m12;
        _m20 = m20;
        _m21 = m21;
        _m22 = m22;
    }

    /// <summary>The term of row 2, column 0.</summary>
    internal double M20 => _m20;

    /// <summary>The term of row 2, column 1.</summary>
    internal double M21 => _m21;

    /// <summary><see cref="Matrix.CreateRotationMatrixX"/>: the same terms, each sine and cosine computed once.</summary>
    internal static Rotation3 X(double angle)
    {
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        return new Rotation3(1.0, 0.0, 0.0, 0.0, cos, -sin, 0.0, sin, cos);
    }

    /// <summary><see cref="Matrix.CreateRotationMatrixY"/>: the same terms, each sine and cosine computed once.</summary>
    internal static Rotation3 Y(double angle)
    {
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        return new Rotation3(cos, 0.0, sin, 0.0, 1.0, 0.0, -sin, 0.0, cos);
    }

    /// <summary><see cref="Matrix.CreateRotationMatrixZ"/>: the same terms, each sine and cosine computed once.</summary>
    internal static Rotation3 Z(double angle)
    {
        double cos = System.Math.Cos(angle);
        double sin = System.Math.Sin(angle);
        return new Rotation3(cos, -sin, 0.0, sin, cos, 0.0, 0.0, 0.0, 1.0);
    }

    /// <summary>
    /// The product this · <paramref name="b"/>, as <see cref="Matrix.Multiply(Matrix)"/> forms it: each term the sum,
    /// from 0.0 and in the order of k, of a[i, k] · b[k, j], the zero terms included.
    /// </summary>
    internal Rotation3 Multiply(in Rotation3 b) => new(
        Term(_m00, _m01, _m02, b._m00, b._m10, b._m20), Term(_m00, _m01, _m02, b._m01, b._m11, b._m21), Term(_m00, _m01, _m02, b._m02, b._m12, b._m22),
        Term(_m10, _m11, _m12, b._m00, b._m10, b._m20), Term(_m10, _m11, _m12, b._m01, b._m11, b._m21), Term(_m10, _m11, _m12, b._m02, b._m12, b._m22),
        Term(_m20, _m21, _m22, b._m00, b._m10, b._m20), Term(_m20, _m21, _m22, b._m01, b._m11, b._m21), Term(_m20, _m21, _m22, b._m02, b._m12, b._m22));

    private static double Term(double a0, double a1, double a2, double b0, double b1, double b2)
    {
        double sum = 0.0;
        sum += a0 * b0;
        sum += a1 * b1;
        sum += a2 * b2;
        return sum;
    }

    /// <summary>The transpose, <see cref="Matrix.Transpose"/>.</summary>
    internal Rotation3 Transpose() => new(_m00, _m10, _m20, _m01, _m11, _m21, _m02, _m12, _m22);

    /// <summary>The quaternion of the rotation, <see cref="Matrix.ToQuaternion"/>.</summary>
    internal Quaternion ToQuaternion() =>
        Matrix.RotationQuaternion(_m00, _m01, _m02, _m10, _m11, _m12, _m20, _m21, _m22);

    /// <summary>The <see cref="Matrix"/> of the same terms.</summary>
    internal Matrix ToMatrix() => Matrix.Wrap(new[,]
    {
        { _m00, _m01, _m02 },
        { _m10, _m11, _m12 },
        { _m20, _m21, _m22 }
    });
}
