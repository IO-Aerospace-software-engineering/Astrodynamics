// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The elastic tide of degree 2 of a body by its Love number k₂ (<see cref="SolidTide.FromLoveNumber"/>): equation 6.6 of the
/// IERS Conventions 2010 with one real number for the three orders, the permanent part included.
/// </summary>
/// <param name="loveNumber">The Love number k₂.</param>
internal sealed class LoveNumberTideCalculation(double loveNumber) : TideCalculation(2)
{
    private static readonly double Sqrt5Half = System.Math.Sqrt(5.0) / 2.0;
    private static readonly double Sqrt15 = System.Math.Sqrt(15.0);

    internal override void Evaluate(ReadOnlySpan<TideRaiserPair> raisers, double gravitationalParameter, double referenceRadius,
        in Time epoch, Frame axes, ReadOnlySpan<double> staticC, ReadOnlySpan<double> staticS, Span<double> c, Span<double> s)
    {
        double c20 = 0.0, c21 = 0.0, s21 = 0.0, c22 = 0.0, s22 = 0.0;
        foreach (ref readonly var pair in raisers)
        {
            // With u the unit vector to a body, P̄_2m(sin Φ) (cos mλ, sin mλ) is a polynomial of u
            var r = Vector128.Sqrt(pair.X * pair.X + pair.Y * pair.Y + pair.Z * pair.Z);
            var x = pair.X / r;
            var y = pair.Y / r;
            var z = pair.Z / r;
            var a = Vector128.Create(referenceRadius) / r;
            var f = pair.GM / gravitationalParameter * a * a * a * (loveNumber / 5.0);
            c20 += Vector128.Sum(f * (3.0 * z * z - Vector128<double>.One));
            c21 += Vector128.Sum(f * z * x);
            s21 += Vector128.Sum(f * z * y);
            c22 += Vector128.Sum(f * (x * x - y * y));
            s22 += Vector128.Sum(f * x * y);
        }

        c[Index(2, 0)] = staticC[Index(2, 0)] + Sqrt5Half * c20;
        s[Index(2, 0)] = staticS[Index(2, 0)];
        c[Index(2, 1)] = staticC[Index(2, 1)] + Sqrt15 * c21;
        s[Index(2, 1)] = staticS[Index(2, 1)] + Sqrt15 * s21;
        c[Index(2, 2)] = staticC[Index(2, 2)] + Sqrt15 / 2.0 * c22;
        s[Index(2, 2)] = staticS[Index(2, 2)] + Sqrt15 * s22;
    }
}
