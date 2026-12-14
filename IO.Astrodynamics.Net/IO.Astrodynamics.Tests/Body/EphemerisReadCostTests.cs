// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// #971, the cost of the ephemeris reads, every change bit for bit: the orientation of ICRF to itself without a SPICE call,
/// the IAU 2006/2000B chain without a <see cref="Matrix"/> per factor, and the window read in a managed frame with a
/// light-time correction, whose reads of the frame's centre are batched over the window, against the read of one epoch.
/// </summary>
public class EphemerisReadCostTests
{
    private static readonly TimeSystem.Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.TDB);
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(7.0);
    private static readonly Window ReadWindow = new(Start, Start.AddHours(6.0));

    // The start of the coverage of de440s, 1849-12-26 00:00:00 TDB (spkcov_c)
    private static readonly TimeSystem.Time CoverageStart = new(1849, 12, 26, 0, 0, 0, TimeScale.TDB);

    public EphemerisReadCostTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void IcrfToIcrf_IsSpiceIdentityBitForBit()
    {
        // The orientation of ICRF to itself is no longer read from SPICE: it is SPICE's, rotation and angular velocity
        foreach (var epoch in new[] { Start, Start.AddSeconds(1234.5678), CoverageStart.AddDays(10.0) })
        {
            var spice = SpiceApi.Instance.TransformFrame(epoch, Frames.Frame.ICRF, Frames.Frame.ICRF);
            foreach (var frame in new[] { Frames.Frame.ICRF, new Frames.Frame("J2000") })
            {
                var orientation = frame.GetStateOrientationToIcrf(epoch);
                AssertSameBits(spice.Rotation, orientation.Rotation);
                AssertSameBits(spice.AngularVelocity, orientation.AngularVelocity);
                Assert.Same(frame, orientation.ReferenceFrame);
                Assert.True(epoch.EqualsExact(orientation.Epoch));
            }
        }
    }

    [Fact]
    public void Iau2006Matrices_AreTheMatrixChainBitForBit()
    {
        // The public matrices of the IAU chain, built without a Matrix per factor, against the chain of Matrix products that
        // built them before #971, term for term
        for (int i = 0; i < 200; i++)
        {
            double t = -1.5 + i * 0.0173;
            var (gamb, phib, psib, epsa) = Iau2006Model.FukushimaWilliamsAngles(t);
            var (dpsi, deps) = Iau2006Model.Nutation(t);
            var fw = Matrix.CreateRotationMatrixX(epsa + deps)
                .Multiply(Matrix.CreateRotationMatrixZ(psib + dpsi))
                .Multiply(Matrix.CreateRotationMatrixX(-phib))
                .Multiply(Matrix.CreateRotationMatrixZ(-gamb));
            AssertSameBits(fw, Iau2006Model.FukushimaWilliamsMatrix(gamb, phib, psib + dpsi, epsa + deps));
            AssertSameBits(fw, Iau2006Model.NpbMatrix(t));

            var (x, y) = Iau2006Model.CipXY(t);
            Assert.Equal(BitConverter.DoubleToInt64Bits(fw[2, 0]), BitConverter.DoubleToInt64Bits(x));
            Assert.Equal(BitConverter.DoubleToInt64Bits(fw[2, 1]), BitConverter.DoubleToInt64Bits(y));

            double s = Iau2006Model.CioLocator(t, x, y);
            double r2 = x * x + y * y;
            double e = r2 > 0.0 ? System.Math.Atan2(y, x) : 0.0;
            double d = System.Math.Atan(System.Math.Sqrt(r2 / (1.0 - r2)));
            var pn = Matrix.CreateRotationMatrixZ(e + s)
                .Multiply(Matrix.CreateRotationMatrixY(-d))
                .Multiply(Matrix.CreateRotationMatrixZ(-e));
            AssertSameBits(pn, Iau2006Model.PrecessionNutationMatrix(x, y, s));

            // The orientation of TIRS, ICRF -> CIRS transposed then turned by the ERA, and its quaternion
            double era = 0.37 + i * 0.031;
            var tirs = pn.Transpose().Multiply(Matrix.CreateRotationMatrixZ(era));
            AssertSameBits(tirs.ToQuaternion(), Iau2006Model.PrecessionNutation(x, y, s).Transpose().Multiply(Rotation3.Z(era)).ToQuaternion());
        }
    }

    public static TheoryData<string, int, int, Aberration> ManagedFrameReads()
    {
        var data = new TheoryData<string, int, int, Aberration>();
        foreach (var frame in new[] { "TIRS", "CIRS", "TEME", "tirs" })
        {
            foreach (var aberration in Enum.GetValues<Aberration>())
            {
                // The Earth from the Moon (the centre the target), the Moon from the Sun (a third object), the Moon from the
                // Earth (the centre the observer: rotated at the epoch)
                data.Add(frame, 301, 399, aberration);
                data.Add(frame, 10, 301, aberration);
                data.Add(frame, 399, 301, aberration);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ManagedFrameReads))]
    public void WindowRead_InAManagedFrame_IsTheReadOfEachEpochBitForBit(string frameName, int observerId, int targetId, Aberration aberration)
    {
        // The window read batches the reads of the frame's centre (#971); the read of one epoch reads them one by one, as
        // before: the same doubles
        var frame = new Frames.Frame(frameName);
        var window = SpiceApi.Instance.ReadEphemeris(ReadWindow, observerId, targetId, frame, aberration, Step).ToArray();
        var epochs = ReadWindow.Sample(Step).ToArray();
        Assert.Equal(epochs.Length, window.Length);
        for (int i = 0; i < epochs.Length; i++)
        {
            var single = SpiceApi.Instance.ReadEphemeris(epochs[i], observerId, targetId, frame, aberration);
            AssertSameBits(single.Position, window[i].Position);
            AssertSameBits(single.Velocity, window[i].Velocity);
            Assert.True(epochs[i].EqualsExact(window[i].Epoch));
            Assert.Same(frame, window[i].Frame);
        }
    }

    [Fact]
    public void WindowRead_WhoseCentreBatchFails_ThrowsTheErrorOfTheReadOfOneEpoch()
    {
        // The Moon from itself at the start of the coverage in TIRS with LT: the read and the observer and the centre at the
        // epoch are covered, the Earth at t - lt is not, so the batch of the centre fails and the epochs are read one by one,
        // which throws the error of the read of one epoch, as before #971
        var window = new Window(CoverageStart, CoverageStart.AddMinutes(10.0));
        var single = Assert.Throws<SpiceException>(() =>
            SpiceApi.Instance.ReadEphemeris(CoverageStart, 301, 301, Frames.Frame.TIRS, Aberration.LT));
        var read = Assert.Throws<SpiceException>(() =>
            SpiceApi.Instance.ReadEphemeris(window, 301, 301, Frames.Frame.TIRS, Aberration.LT, TimeSpan.FromMinutes(1.0)).ToArray());
        Assert.Equal(single.Message, read.Message);
        Assert.Equal(single.ShortMessage, read.ShortMessage);

        // Geometric, the same window is read: only the light time of the centre leaves the coverage
        Assert.Equal(11, SpiceApi.Instance.ReadEphemeris(window, 301, 301, Frames.Frame.TIRS, Aberration.None, TimeSpan.FromMinutes(1.0)).Count());
    }

    private static void AssertSameBits(in Matrix expected, in Matrix actual)
    {
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                Assert.Equal(BitConverter.DoubleToInt64Bits(expected[i, j]), BitConverter.DoubleToInt64Bits(actual[i, j]));
            }
        }
    }

    private static void AssertSameBits(in Vector3 expected, in Vector3 actual)
    {
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.X), BitConverter.DoubleToInt64Bits(actual.X));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Y), BitConverter.DoubleToInt64Bits(actual.Y));
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.Z), BitConverter.DoubleToInt64Bits(actual.Z));
    }

    private static void AssertSameBits(in Quaternion expected, in Quaternion actual)
    {
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected.W), BitConverter.DoubleToInt64Bits(actual.W));
        AssertSameBits(expected.VectorPart, actual.VectorPart);
    }
}
