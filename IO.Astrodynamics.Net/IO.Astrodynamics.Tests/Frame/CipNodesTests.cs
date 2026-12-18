using System;
using System.Linq;
using System.Threading.Tasks;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using TimeSystem_Time = IO.Astrodynamics.TimeSystem.Time;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The CIP X, Y and s of IAU 2006/2000A interpolated from fixed nodes 3 h apart (#1018, <see cref="CipNodes"/>): against the
/// direct series, independent of the reads before, the same from any thread; their cost in <see cref="ItrsCostTests"/>.
/// </summary>
public class CipNodesTests
{
    private readonly ITestOutputHelper _output;

    public CipNodesTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static double[] RandomEpochs(int seed, int count)
    {
        // Julian centuries TT from 1990 to 2040
        var random = new Random(seed);
        return Enumerable.Range(0, count).Select(_ => -0.10 + random.NextDouble() * 0.50).ToArray();
    }

    // Twice the worst over Linux x64, Windows x64 and macOS arm64 (CI run of #1019 at 1b003e9d: 6.939e-18, 3.386e-16 and
    // 5.006e-19 rad, the same on the three within 7 %). The difference is the rounding of
    // the direct series, not the interpolation: X, whose series rounds less, shows the truncation of 8 nodes 3 h apart,
    // about 5e-18 rad, and Y's difference stays the same with nodes 1.5 h or 45 min apart (the design of #1018)
    private const double XBound = 1.4e-17;
    private const double YBound = 6.8e-16;
    private const double SBound = 1.0e-18;

    [Fact]
    public void InterpolatesTheDirectSeries()
    {
        var nodes = new CipNodes();
        double dx = 0.0, dy = 0.0, ds = 0.0;
        foreach (double t in RandomEpochs(1018, 20000))
        {
            var (x, y, s) = nodes.At(t);
            var (xd, yd) = Iau2006Model.CipXY2000A(t);
            double sd = Iau2006Model.CioLocator(t, xd, yd);
            dx = System.Math.Max(dx, System.Math.Abs(x - xd));
            dy = System.Math.Max(dy, System.Math.Abs(y - yd));
            ds = System.Math.Max(ds, System.Math.Abs(s - sd));
        }

        _output.WriteLine($"MEASURE #1018 CIP nodes against the direct series, 20000 epochs 1990-2040: |dX| {dx:E3} |dY| {dy:E3} |ds| {ds:E3} rad");
        Assert.True(dx <= XBound, $"|dX| {dx:E3}");
        Assert.True(dy <= YBound, $"|dY| {dy:E3}");
        Assert.True(ds <= SBound, $"|ds| {ds:E3}");
    }

    [Fact]
    public void DoesNotDependOnTheReadsBefore()
    {
        var epochs = RandomEpochs(7, 2000);
        var fresh = epochs.Select(t => new CipNodes().At(t)).ToArray();

        // Sequential, reversed and a 60 s grid read before: the same doubles
        var sequential = new CipNodes();
        var sorted = epochs.Select((t, i) => (t, i)).OrderBy(p => p.t).ToArray();
        var reversed = new CipNodes();
        var grid = new CipNodes();
        for (int i = 0; i < 1441; i++)
        {
            grid.At(0.2 + i * 60.0 / 3155760000.0);
        }

        foreach (var (t, i) in sorted)
        {
            Assert.Equal(fresh[i], sequential.At(t));
        }

        foreach (var (t, i) in sorted.Reverse())
        {
            Assert.Equal(fresh[i], reversed.At(t));
        }

        for (int i = 0; i < epochs.Length; i++)
        {
            Assert.Equal(fresh[i], grid.At(epochs[i]));
        }
    }

    [Fact]
    public void ReadsFromAnyThread()
    {
        // One instance read by 8 threads, each along its own sequence, so that the window moves under the others
        var epochs = RandomEpochs(11, 4000).Concat(Enumerable.Range(0, 4000).Select(i => 0.25 + i * 600.0 / 3155760000.0)).ToArray();
        var expected = epochs.Select(t => new CipNodes().At(t)).ToArray();
        var shared = new CipNodes();
        var failures = new int[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, thread =>
        {
            for (int pass = 0; pass < 4; pass++)
            {
                for (int j = 0; j < epochs.Length; j++)
                {
                    int i = (j * (thread + 1) + pass * 977) % epochs.Length;
                    if (shared.At(epochs[i]) != expected[i])
                    {
                        failures[thread]++;
                    }
                }
            }
        });

        Assert.All(failures, f => Assert.Equal(0, f));
    }

    [Fact]
    public void GivesTheConventionalRotationOfTheDirectSeries()
    {
        // The ITRS of the IERS parameters every 7 min over 10 days against the same rotation with X, Y and s from the series
        var eop = IersEarthOrientationParameters.Load(IersEarthOrientationParametersTests.RecentExcerpt);
        var itrs = new ItrsFrame(eop);
        double worst = 0.0;
        var start = new TimeSystem_Time(2025, 9, 3, 0, 0, 0, TimeScale.UTC);
        for (int i = 0; i < 2000; i++)
        {
            var epoch = start.AddSeconds(431.0 * i);
            var rotation = itrs.GetStateOrientationToIcrf(epoch).Rotation;
            var values = EarthOrientationValues.Of(eop, epoch.ConvertTo(TimeScale.UTC));
            double t = epoch.ConvertTo(TimeScale.TDB).Centuries();
            var (x, y) = Iau2006Model.CipXY2000A(t);
            double s = Iau2006Model.CioLocator(t, x, y);
            var q = Iau2006Model.PrecessionNutation(x + values.DX, y + values.DY, s);
            double era = Iau2006Model.EarthRotationAngle(TimeSystem_Time.JulianDateJ2000, Ut1.DaysFromJ2000(epoch, values.DeltaUt1));
            var tirs = IO.Astrodynamics.Math.Matrix.FromQuaternion(q.Transpose().Multiply(Rotation3.Z(era)).ToQuaternion());
            double sp = Iau2006Model.TioLocator(t);
            var direct = tirs.Multiply(Iau2006Model.PolarMotionMatrix(values.Xp, values.Yp, sp).Transpose()).ToQuaternion();
            worst = System.Math.Max(worst, Angle(rotation, direct));
        }

        _output.WriteLine($"MEASURE #1018 ITRS from the CIP nodes against the direct series, 2000 epochs: {worst:E3} rad");
        Assert.True(worst <= RotationBound, $"{worst:E3} rad");
    }

    // Twice the worst over the three platforms (MEASURE line above; 1.395e-15 rad, CI run of #1019 at 1b003e9d): the rounding of the quaternion, about 2e-16 rad, above
    // the difference of the CIP
    private const double RotationBound = 2.8e-15;

    private static double Angle(IO.Astrodynamics.Math.Quaternion a, IO.Astrodynamics.Math.Quaternion b)
    {
        var r = IO.Astrodynamics.Math.Matrix.FromQuaternion(a).Multiply(IO.Astrodynamics.Math.Matrix.FromQuaternion(b).Transpose());
        double trace = r[0, 0] + r[1, 1] + r[2, 2];
        var axis = new IO.Astrodynamics.Math.Vector3(r[2, 1] - r[1, 2], r[0, 2] - r[2, 0], r[1, 0] - r[0, 1]);
        return System.Math.Atan2(axis.Magnitude() / 2.0, (trace - 1.0) / 2.0);
    }
}
