namespace IersRotationCost;

/// <summary>
/// A copy of the library's internal <c>IO.Astrodynamics.Frames.Rotation3</c> (#971): a 3 × 3 rotation in nine doubles,
/// the arithmetic of <c>Matrix.CreateRotationMatrixX/Y/Z</c> and <c>Matrix.Multiply</c> term for term, so the same
/// doubles as the library. <c>X(a)</c> is SOFA's <c>iauRx(-a)</c> (the library's rotations turn the vector, SOFA's the
/// axes), and so for Y and Z.
/// </summary>
internal readonly struct Rotation3
{
    internal readonly double M00, M01, M02, M10, M11, M12, M20, M21, M22;

    internal Rotation3(double m00, double m01, double m02, double m10, double m11, double m12, double m20, double m21, double m22)
    {
        M00 = m00; M01 = m01; M02 = m02;
        M10 = m10; M11 = m11; M12 = m12;
        M20 = m20; M21 = m21; M22 = m22;
    }

    internal static Rotation3 X(double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new Rotation3(1.0, 0.0, 0.0, 0.0, cos, -sin, 0.0, sin, cos);
    }

    internal static Rotation3 Y(double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new Rotation3(cos, 0.0, sin, 0.0, 1.0, 0.0, -sin, 0.0, cos);
    }

    internal static Rotation3 Z(double angle)
    {
        double cos = Math.Cos(angle);
        double sin = Math.Sin(angle);
        return new Rotation3(cos, -sin, 0.0, sin, cos, 0.0, 0.0, 0.0, 1.0);
    }

    internal Rotation3 Multiply(in Rotation3 b) => new(
        Term(M00, M01, M02, b.M00, b.M10, b.M20), Term(M00, M01, M02, b.M01, b.M11, b.M21), Term(M00, M01, M02, b.M02, b.M12, b.M22),
        Term(M10, M11, M12, b.M00, b.M10, b.M20), Term(M10, M11, M12, b.M01, b.M11, b.M21), Term(M10, M11, M12, b.M02, b.M12, b.M22),
        Term(M20, M21, M22, b.M00, b.M10, b.M20), Term(M20, M21, M22, b.M01, b.M11, b.M21), Term(M20, M21, M22, b.M02, b.M12, b.M22));

    private static double Term(double a0, double a1, double a2, double b0, double b1, double b2)
    {
        double sum = 0.0;
        sum += a0 * b0;
        sum += a1 * b1;
        sum += a2 * b2;
        return sum;
    }

    internal Rotation3 Transpose() => new(M00, M10, M20, M01, M11, M21, M02, M12, M22);

    internal double this[int i, int j] => (i * 3 + j) switch
    {
        0 => M00, 1 => M01, 2 => M02, 3 => M10, 4 => M11, 5 => M12, 6 => M20, 7 => M21, _ => M22
    };

    /// <summary>
    /// The angle of the rotation this · otherᵀ, from the Frobenius norm of the difference: ‖A − B‖ = 2√2 sin(θ/2), which
    /// keeps its digits for the small angles measured here (the trace form loses them below 1e-8 rad).
    /// </summary>
    internal double AngleTo(in Rotation3 other)
    {
        double sum = 0.0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                double d = this[i, j] - other[i, j];
                sum += d * d;
            }
        return 2.0 * Math.Asin(Math.Sqrt(sum) / (2.0 * Math.Sqrt(2.0)));
    }
}
