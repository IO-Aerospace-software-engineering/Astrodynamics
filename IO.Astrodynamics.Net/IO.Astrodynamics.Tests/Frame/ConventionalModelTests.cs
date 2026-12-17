using System;
using System.Threading.Tasks;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The model of a frame of the IAU chain follows its data (#993, choice B of the design): without Earth orientation
/// parameters (<see cref="NullEop"/>, null, the parameterless constructors, <see cref="Frames.Frame.CIRS"/>,
/// <see cref="Frames.Frame.TIRS"/>) IAU 2006/2000B as before, bit for bit; with any other provider the IERS conventional
/// IAU 2006/2000A with its celestial pole offsets, which <see cref="ItrsFrameTests"/> checks against SOFA.
/// </summary>
public class ConventionalModelTests
{
    private readonly ITestOutputHelper _output;

    public ConventionalModelTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static readonly TimeSystem_Time Epoch = new(2025, 9, 3, 17, 42, 11, TimeScale.UTC);

    private static IersEarthOrientationParameters Recent => IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);

    // The angle of the rotation a · bᵀ, from its skew-symmetric part and its trace
    private static double Angle(Quaternion a, Quaternion b)
    {
        var r = Matrix.FromQuaternion(a).Multiply(Matrix.FromQuaternion(b).Transpose());
        double trace = r[0, 0] + r[1, 1] + r[2, 2];
        var axis = new Vector3(r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]);
        return System.Math.Atan2(axis.Magnitude() / 2.0, (trace - 1.0) / 2.0);
    }

    [Fact]
    public void WithoutDataTheFramesKeepIau2000BBitForBit()
    {
        // Every way of building a frame without data gives the orientation of the static frames, which the model tests of
        // IAU 2006/2000B (CirsFrameTests, TirsFrameTests, Iau2006SofaSweepTests) check
        var cirs = Frames.Frame.CIRS.GetStateOrientationToIcrf(Epoch);
        Assert.Equal(cirs, new CirsFrame().GetStateOrientationToIcrf(Epoch));
        Assert.Equal(cirs, new CirsFrame(null).GetStateOrientationToIcrf(Epoch));
        Assert.Equal(cirs, new CirsFrame(NullEop.Instance).GetStateOrientationToIcrf(Epoch));
        var tirs = Frames.Frame.TIRS.GetStateOrientationToIcrf(Epoch);
        Assert.Equal(tirs, new TirsFrame().GetStateOrientationToIcrf(Epoch));
        Assert.Equal(tirs, new TirsFrame(null).GetStateOrientationToIcrf(Epoch));
        Assert.Equal(tirs, new TirsFrame(NullEop.Instance).GetStateOrientationToIcrf(Epoch));
    }

    [Fact]
    public void WithDataTheModelMovesByIau2000AAndTheOffsets()
    {
        var eop = Recent;
        double cirs = Angle(new CirsFrame(eop).GetStateOrientationToIcrf(Epoch).Rotation, Frames.Frame.CIRS.GetStateOrientationToIcrf(Epoch).Rotation);
        _output.WriteLine($"CIRS of the IERS conventional rotation against IAU 2006/2000B: {cirs:E3} rad, {cirs * 6378137.0:F4} m");
        // IAU 2000A against 2000B (up to 4.7e-9 rad, 29.8 mm, design of #993, M1) and the offsets (below 0.7 mas in this
        // file, 3.4e-9 rad): not zero, and within their sum
        Assert.InRange(cirs, 1e-10, 8.1e-9);
    }

    [Fact]
    public void AProviderOfTheUserTakesTheConventionalModelWithItsOffsets()
    {
        // A provider that gives the values of the IERS reader is the reader's frame, bit for bit; one that drops the offsets
        // (no GetDX, GetDY: their default 0) is the conventional model without them
        var eop = Recent;
        var forwarding = new Forwarding(eop, forwardOffsets: true);
        var dropping = new Forwarding(eop, forwardOffsets: false);
        var reference = new TirsFrame(eop).GetStateOrientationToIcrf(Epoch);
        Assert.Equal(reference.Rotation, new TirsFrame(forwarding).GetStateOrientationToIcrf(Epoch).Rotation);
        var itrs = new ItrsFrame(eop).GetStateOrientationToIcrf(Epoch);
        var itrsForwarding = new ItrsFrame(forwarding).GetStateOrientationToIcrf(Epoch);
        Assert.Equal(itrs.Rotation, itrsForwarding.Rotation);
        Assert.Equal(itrs.AngularVelocity, itrsForwarding.AngularVelocity);
        Assert.Equal(new CirsFrame(eop).GetStateOrientationToIcrf(Epoch).Rotation, new CirsFrame(forwarding).GetStateOrientationToIcrf(Epoch).Rotation);

        double offsets = System.Math.Sqrt(System.Math.Pow(eop.GetDX(Epoch), 2) + System.Math.Pow(eop.GetDY(Epoch), 2));
        double dropped = Angle(reference.Rotation, new TirsFrame(dropping).GetStateOrientationToIcrf(Epoch).Rotation);
        // The angle of the offsets themselves, to the rounding of the quaternions (1e-15 rad)
        Assert.Equal(offsets, dropped, 1e-14);
    }

    [Fact]
    public void TheRateOfTheConventionalCirsIsThatOfItsModel()
    {
        // The rate of CIRS is the central difference of its model over ±100 s, the offsets (1e-14 rad/s) left out: 2000A and
        // 2000B differ by the rate of the short nutation terms they differ by, below 1e-12 rad/s
        var conventional = new CirsFrame(Recent).GetStateOrientationToIcrf(Epoch).AngularVelocity;
        var iau2000B = Frames.Frame.CIRS.GetStateOrientationToIcrf(Epoch).AngularVelocity;
        double difference = (conventional - iau2000B).Magnitude();
        _output.WriteLine($"CIRS rate, 2000A against 2000B: {difference:E3} rad/s, of {iau2000B.Magnitude():E3}");
        // The short nutation terms 2000B leaves out and the rounding of the central difference: measured 6.8e-15 rad/s on
        // Linux x64, Windows x64 and macOS arm64 alike (CI run 50045887092, 2026-12-17), twice it
        Assert.True(difference < 1.4e-14, $"{difference:E3} rad/s");
        Assert.True(conventional.Magnitude() > 1e-12);
    }

    [Fact]
    public void AnEpochOutsideTheParametersThrowsForCirs()
    {
        var cirs = new CirsFrame(Recent);
        Assert.Throws<InvalidOperationException>(() => cirs.GetStateOrientationToIcrf(new TimeSystem_Time(2024, 6, 1, TimeScale.UTC)));
    }

    [Fact]
    public void ConcurrentReadsGiveTheSameOrientations()
    {
        var eop = Recent;
        var epochs = new TimeSystem_Time[200];
        for (int i = 0; i < epochs.Length; i++)
        {
            epochs[i] = new TimeSystem_Time(2025, 2, 1, TimeScale.UTC).AddHours(i * 31.7);
        }

        // One frame per epoch on each side: a frame keeps the orientation of its last epoch only (#541)
        var sequential = new Quaternion[epochs.Length];
        for (int i = 0; i < epochs.Length; i++)
        {
            sequential[i] = new ItrsFrame(eop).GetStateOrientationToIcrf(epochs[i]).Rotation;
        }

        var parallel = new Quaternion[epochs.Length];
        Parallel.For(0, epochs.Length, i => parallel[i] = new ItrsFrame(eop).GetStateOrientationToIcrf(epochs[i]).Rotation);
        Assert.Equal(sequential, parallel);
    }

    [Fact]
    public void TirsReadsNoPoleOfAProviderOfItsOwn()
    {
        // TIRS applies no polar motion: from a provider other than the IERS reader it reads UT1 and the offsets alone, so a
        // provider without a pole (its getters throwing) serves it, as before #993
        var eop = Recent;
        var tirs = new TirsFrame(new Ut1AndOffsetsOnly(eop)).GetStateOrientationToIcrf(Epoch);
        Assert.Equal(new TirsFrame(eop).GetStateOrientationToIcrf(Epoch).Rotation, tirs.Rotation);
        Assert.Throws<NotSupportedException>(() => new ItrsFrame(new Ut1AndOffsetsOnly(eop)).GetStateOrientationToIcrf(Epoch));
    }

    private sealed class Ut1AndOffsetsOnly(IEarthOrientationParameters inner) : IEarthOrientationParameters
    {
        public double GetDeltaUT1(TimeSystem_Time utcEpoch) => inner.GetDeltaUT1(utcEpoch);
        public double GetXp(TimeSystem_Time utcEpoch) => throw new NotSupportedException();
        public double GetYp(TimeSystem_Time utcEpoch) => throw new NotSupportedException();
        public double GetDX(TimeSystem_Time utcEpoch) => inner.GetDX(utcEpoch);
        public double GetDY(TimeSystem_Time utcEpoch) => inner.GetDY(utcEpoch);
    }

    private sealed class Forwarding(IEarthOrientationParameters inner, bool forwardOffsets) : IEarthOrientationParameters
    {
        public double GetDeltaUT1(TimeSystem_Time utcEpoch) => inner.GetDeltaUT1(utcEpoch);
        public double GetXp(TimeSystem_Time utcEpoch) => inner.GetXp(utcEpoch);
        public double GetYp(TimeSystem_Time utcEpoch) => inner.GetYp(utcEpoch);
        public double GetDX(TimeSystem_Time utcEpoch) => forwardOffsets ? inner.GetDX(utcEpoch) : 0.0;
        public double GetDY(TimeSystem_Time utcEpoch) => forwardOffsets ? inner.GetDY(utcEpoch) : 0.0;
    }
}
