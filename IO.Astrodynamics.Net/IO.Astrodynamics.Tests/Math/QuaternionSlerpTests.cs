// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Math;

/// <summary>
/// The public <see cref="Quaternion.Slerp"/> is the SLERP of Shoemake (1985), q0 (q0⁻¹ q1)^t, the rotation by t θ about
/// the axis of q1 q0⁻¹ composed with q0, at every angle (#736): below a half angle of 0.01414 rad (a rotation of 1.62°, the
/// float threshold 1 − 1e-4 of its dot product) it took a normalised Lerp, up to 9.06e-8 rad off at 1.62°.
/// </summary>
public class QuaternionSlerpTests
{
    private readonly ITestOutputHelper _output;

    public QuaternionSlerpTests(ITestOutputHelper output)
    {
        _output = output;
    }

    // The rotation R(u, α) about the unit axis u by α, written from its definition (cos α/2, sin α/2 u)
    private static Quaternion Rotation(Vector3 unitAxis, double angle) =>
        new(System.Math.Cos(angle / 2.0), unitAxis * System.Math.Sin(angle / 2.0));

    // The angle of the rotation that takes b to a, 2 atan2(|vec(a b*)|, |w(a b*)|), in [0, π], whatever the signs of the
    // quaternions
    private static double AngleBetween(Quaternion a, Quaternion b)
    {
        var d = a * b.Conjugate();
        return 2.0 * System.Math.Atan2(d.VectorPart.Magnitude(), System.Math.Abs(d.W));
    }

    private static readonly Vector3 StartAxis = new Vector3(1.0, 2.0, 3.0).Normalize();
    private static readonly Vector3 DeltaAxis = new Vector3(-2.0, 1.0, 0.5).Normalize();

    // The worst angle between the SLERP and the closed form over t = 0.01 to 0.99 and the five rotations of #736: 4.126e-16
    // rad at 179° on Linux x64 and Windows x64, 3.478e-16 on macOS arm64 (CI run 46857335461, 2026-12-02); twice the worst,
    // rounded up at the second significant digit
    private const double ClosedFormTolerance = 8.3e-16;

    [Fact]
    public void Slerp_IsTheClosedForm_AtEveryAngle()
    {
        var q0 = Rotation(StartAxis, 0.7);
        double worst = 0.0;
        foreach (double degrees in new[] { 0.01, 1.0, 1.62, 1.7, 179.0 })
        {
            double theta = degrees * IO.Astrodynamics.Constants.Deg2Rad;
            var q1 = Rotation(DeltaAxis, theta) * q0;
            double worstOfAngle = 0.0;
            for (int i = 1; i <= 99; i++)
            {
                double t = i / 100.0;
                var expected = Rotation(DeltaAxis, t * theta) * q0;
                double error = AngleBetween(q0.Slerp(q1, t), expected);
                worstOfAngle = System.Math.Max(worstOfAngle, error);
            }

            _output.WriteLine($"MEASURE Slerp against the closed form at {degrees}°: {worstOfAngle:E3} rad");
            worst = System.Math.Max(worst, worstOfAngle);
        }

        // Before #736: 2.1e-14 at 0.01°, 2.1e-8 at 1°, 9.06e-8 at 1.62° (the normalised Lerp)
        Assert.True(worst <= ClosedFormTolerance, $"{worst:E3} rad");
    }

    [Fact]
    public void Slerp_ThroughEitherHemisphere_IsTheShorterRotation()
    {
        // q1 and −q1 are one rotation: the SLERP to either is the same rotation, the shorter path, at any angle
        var q0 = Rotation(StartAxis, 0.7);
        foreach (double degrees in new[] { 0.01, 1.0, 179.0 })
        {
            var q1 = Rotation(DeltaAxis, degrees * IO.Astrodynamics.Constants.Deg2Rad) * q0;
            var expected = Rotation(DeltaAxis, 0.3 * degrees * IO.Astrodynamics.Constants.Deg2Rad) * q0;
            Assert.True(AngleBetween(q0.Slerp(q1 * -1.0, 0.3), expected) <= ClosedFormTolerance);
        }
    }

    [Fact]
    public void Slerp_AtItsEnds_AndOfEqualRotations_IsTheRotation()
    {
        var q0 = Rotation(StartAxis, 0.7);
        var q1 = Rotation(DeltaAxis, 1e-3) * q0;
        Assert.True(AngleBetween(q0.Slerp(q1, 0.0), q0) <= ClosedFormTolerance);
        Assert.True(AngleBetween(q0.Slerp(q1, 1.0), q1) <= ClosedFormTolerance);
        Assert.True(AngleBetween(q0.Slerp(q1, -2.0), q0) <= ClosedFormTolerance);
        Assert.True(AngleBetween(q0.Slerp(q1, 3.0), q1) <= ClosedFormTolerance);
        Assert.True(AngleBetween(q0.Slerp(q0, 0.4), q0) <= ClosedFormTolerance);
        Assert.True(AngleBetween(q0.Slerp(q0 * -1.0, 0.4), q0) <= ClosedFormTolerance);
    }

    /// <summary>
    /// The former SLERP of the public method above its threshold (the form of Shoemake by the sines of the angles), copied
    /// from its source before #736: above the threshold the result is unchanged, bit for bit.
    /// </summary>
    private static Quaternion FormerSlerp(Quaternion from, Quaternion q, double t)
    {
        from = from.Normalize();
        q = q.Normalize();
        t = System.Math.Clamp(t, 0.0, 1.0);
        double dot = from.W * q.W + from.VectorPart.X * q.VectorPart.X + from.VectorPart.Y * q.VectorPart.Y + from.VectorPart.Z * q.VectorPart.Z;
        if (dot < 0.0f)
        {
            q = new Quaternion(-q.W, -q.VectorPart.X, -q.VectorPart.Y, -q.VectorPart.Z);
            dot = -dot;
        }

        Assert.False(dot > 1.0f - 0.0001f);
        double theta0 = System.Math.Acos(dot);
        double theta = theta0 * t;
        double sinTheta0 = System.Math.Sin(theta0);
        double sinTheta = System.Math.Sin(theta);
        double s1 = System.Math.Cos(theta) - dot * sinTheta / sinTheta0;
        double s2 = sinTheta / sinTheta0;
        return new Quaternion((s1 * from.W) + (s2 * q.W),
            (s1 * from.VectorPart.X) + (s2 * q.VectorPart.X),
            (s1 * from.VectorPart.Y) + (s2 * q.VectorPart.Y),
            (s1 * from.VectorPart.Z) + (s2 * q.VectorPart.Z));
    }

    [Fact]
    public void Slerp_AboveTheFormerThreshold_IsUnchanged_BitForBit()
    {
        var q0 = Rotation(StartAxis, 0.7);
        foreach (double degrees in new[] { 1.63, 1.7, 10.0, 90.0, 179.0, 270.0, 358.0 })
        {
            var q1 = Rotation(DeltaAxis, degrees * IO.Astrodynamics.Constants.Deg2Rad) * q0;
            for (int i = 0; i <= 100; i++)
            {
                double t = i / 100.0;
                Assert.Equal(FormerSlerp(q0, q1, t), q0.Slerp(q1, t));
                Assert.Equal(FormerSlerp(q0 * 2.0, q1 * -0.5, t), (q0 * 2.0).Slerp(q1 * -0.5, t));
            }
        }
    }

    // ---- #956: SlerpByAxisAngle, the composition of its two halves, bit for bit its former body ----

    // The body of Quaternion.SlerpByAxisAngle before #956, kept as the reference
    private static (Quaternion Rotation, Vector3 Axis, double Angle) FormerSlerpByAxisAngle(in Quaternion q0, in Quaternion q1,
        double fraction)
    {
        var delta = (q1 * q0.Conjugate()).NormalizeOrZero();
        if (delta.W < 0.0)
        {
            delta = delta * -1.0;
        }

        double sinHalf = delta.VectorPart.Magnitude();
        if (sinHalf == 0.0)
        {
            return (q0, Vector3.Zero, 0.0);
        }

        double angle = 2.0 * System.Math.Atan2(sinHalf, delta.W);
        var axis = delta.VectorPart / sinHalf;
        return ((Quaternion.FromAxisAngle(axis, angle * fraction) * q0).NormalizeOrZero(), axis, angle);
    }

    // The pairs of quaternions of the test: random rotations (seeded) at every scale of their relative angle, both
    // hemispheres, non-unit inputs, equal rotations (q and q, q and −q, q and 2q), vector parts down to the subnormal range,
    // a zero quaternion and quaternions that are not finite
    private static System.Collections.Generic.IEnumerable<(Quaternion Q0, Quaternion Q1)> SplitPairs()
    {
        var random = new Random(956);
        Quaternion RandomQuaternion() => new(random.NextDouble() * 2.0 - 1.0, random.NextDouble() * 2.0 - 1.0,
            random.NextDouble() * 2.0 - 1.0, random.NextDouble() * 2.0 - 1.0);

        for (int i = 0; i < 200; i++)
        {
            var q0 = RandomQuaternion().Normalize();
            var axis = new Vector3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalize();
            double angle = System.Math.Pow(10.0, -random.Next(0, 17)) * random.NextDouble() * System.Math.PI * 2.0;
            var q1 = Rotation(axis, angle) * q0;
            yield return (q0, q1);
            yield return (q0, q1 * -1.0);
            yield return (q0 * 3.0, q1 * 0.25);
            yield return (q0, RandomQuaternion());
            yield return (q0, q0);
            yield return (q0, q0 * -1.0);
            yield return (q0, q0 * 2.0);
        }

        var identity = Quaternion.Identity;
        foreach (double tiny in new[] { 1e-100, 1e-160, 1e-300, double.Epsilon, 2.0 * double.Epsilon, -double.Epsilon })
        {
            yield return (identity, new Quaternion(1.0, tiny, 0.0, 0.0));
            yield return (identity, new Quaternion(1.0, 0.0, tiny, tiny));
            yield return (new Quaternion(tiny, 0.0, 0.0, 0.0), new Quaternion(0.0, tiny, 0.0, 0.0));
        }

        yield return (identity, new Quaternion(-0.0, 0.0, 0.0, 0.0));
        yield return (new Quaternion(0.0, 0.0, 0.0, 0.0), identity);
        yield return (identity, new Quaternion(0.0, 0.0, 0.0, 0.0));
        yield return (identity, new Quaternion(1.0, double.NaN, 0.0, 0.0));
        yield return (new Quaternion(double.NaN, 0.0, 0.0, 0.0), identity);
        yield return (identity, new Quaternion(double.PositiveInfinity, 0.0, 0.0, 0.0));
        yield return (identity, new Quaternion(1.0, double.NegativeInfinity, 1.0, 0.0));
    }

    private static readonly double[] SplitFractions = { 0.0, 1.0, 0.5, 1.0 / 3.0, 0.999, 1e-9, -0.25, 1.5 };

    [Fact]
    public void SlerpByAxisAngle_TheCompositionOfItsHalves_IsItsFormerBody_BitForBit()
    {
        int pairs = 0;
        foreach (var (q0, q1) in SplitPairs())
        {
            pairs++;
            var (axis, angle) = Quaternion.RelativeAxisAngle(q0, q1);
            foreach (double fraction in SplitFractions)
            {
                var expected = FormerSlerpByAxisAngle(q0, q1, fraction);
                var actual = Quaternion.SlerpByAxisAngle(q0, q1, fraction);
                AssertBits(expected.Rotation, actual.Rotation);
                AssertBits(expected.Axis, actual.Axis);
                AssertBits(expected.Angle, actual.Angle);

                // The halves: the axis and the angle once, the rest per fraction
                AssertBits(expected.Axis, axis);
                AssertBits(expected.Angle, angle);
                AssertBits(expected.Rotation, Quaternion.SlerpAboutAxis(q0, axis, angle, fraction));
            }
        }

        Assert.True(pairs > 1400);
    }

    [Fact]
    public void RelativeAxisAngle_OfEqualRotations_IsTheZeroAxis_AndSlerpAboutAxisGivesQ0()
    {
        var q0 = Rotation(StartAxis, 0.7) * 3.0;
        foreach (var q1 in new[] { q0, q0 * -1.0, q0 * 0.5 })
        {
            var (axis, angle) = Quaternion.RelativeAxisAngle(q0, q1);
            AssertBits(Vector3.Zero, axis);
            AssertBits(0.0, angle);
            AssertBits(q0, Quaternion.SlerpAboutAxis(q0, axis, angle, 0.3));
        }
    }

    // A finite or infinite value bit for bit; a NaN only as a NaN: IEEE 754 leaves the sign and payload of a NaN result
    // unspecified (the default NaN is negative on x64, positive on arm64, and the operand order the JIT emits decides which
    // payload propagates), #1017
    private static void AssertBits(double expected, double actual)
    {
        if (double.IsNaN(expected))
        {
            Assert.True(double.IsNaN(actual), $"Expected NaN, got {actual:R}");
            return;
        }

        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }

    private static void AssertBits(Vector3 expected, Vector3 actual)
    {
        AssertBits(expected.X, actual.X);
        AssertBits(expected.Y, actual.Y);
        AssertBits(expected.Z, actual.Z);
    }

    private static void AssertBits(Quaternion expected, Quaternion actual)
    {
        AssertBits(expected.W, actual.W);
        AssertBits(expected.VectorPart, actual.VectorPart);
    }
}
