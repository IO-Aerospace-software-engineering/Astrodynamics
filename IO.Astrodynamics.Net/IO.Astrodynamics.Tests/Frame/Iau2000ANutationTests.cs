using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using IO.Astrodynamics.Frames;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// The internal IAU 2000A nutation (<c>Iau2006Model.Nutation2000A</c>) and CIP (<c>Iau2006Model.CipXY2000A</c>) of #993
/// against SOFA on 400 epochs from 1990 to 2040. Reference: Data/SofaReference/nutation2000a_sweep.json, produced by
/// <c>tools/sofa_reference/iers_rotation_ref.c --json</c> (iauNut00a, iauNut06a, and iauBpn2xy of iauPnm06a, the X, Y of
/// iauXys06a), at the TT the library forms, t = tt_days / 36525, the t of SOFA's routines. Each test reports the largest
/// deviation it measured, so that the thresholds can be traced to the CI logs of the three platforms.
/// </summary>
public class Iau2000ANutationTests
{
    private const string SweepPath = "Data/SofaReference/nutation2000a_sweep.json";

    private readonly ITestOutputHelper _output;

    public Iau2000ANutationTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed record SweepEpoch(
        string Utc, double T, double Nut00aDpsi, double Nut00aDeps, double Nut06aDpsi, double Nut06aDeps, double X, double Y);

    private static readonly Lazy<IReadOnlyList<SweepEpoch>> Sweep = new(LoadSweep);

    private static IReadOnlyList<SweepEpoch> LoadSweep()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(SweepPath));
        var epochs = new List<SweepEpoch>();
        foreach (var e in document.RootElement.EnumerateArray())
        {
            // The t of SOFA: ((2451545.0 - DJ00) + days) / DJC, that is days / 36525
            double t = e.GetProperty("tt_days").GetDouble() / 36525.0;
            epochs.Add(new SweepEpoch(e.GetProperty("utc").GetString(), t, e.GetProperty("nut00a_dpsi").GetDouble(),
                e.GetProperty("nut00a_deps").GetDouble(), e.GetProperty("nut06a_dpsi").GetDouble(),
                e.GetProperty("nut06a_deps").GetDouble(), e.GetProperty("xys06a_x").GetDouble(),
                e.GetProperty("xys06a_y").GetDouble()));
        }

        return epochs;
    }

    [Fact]
    public void SweepCoversNineteenNinetyToTwentyForty()
    {
        Assert.Equal(400, Sweep.Value.Count);
        Assert.StartsWith("1990-", Sweep.Value[0].Utc);
        Assert.StartsWith("2039-", Sweep.Value[^1].Utc);
    }

    [Fact]
    public void Nutation2000AWithoutP03MatchesSofaNut00a()
    {
        double worstDpsi = 0.0, worstDeps = 0.0;
        foreach (var epoch in Sweep.Value)
        {
            var (dpsi, deps) = Iau2000ANutation.Nut00a(epoch.T);
            worstDpsi = System.Math.Max(worstDpsi, System.Math.Abs(dpsi - epoch.Nut00aDpsi));
            worstDeps = System.Math.Max(worstDeps, System.Math.Abs(deps - epoch.Nut00aDeps));
        }

        _output.WriteLine($"iauNut00a: max |dpsi - SOFA| = {worstDpsi:E3} rad, max |deps - SOFA| = {worstDeps:E3} rad");
        Assert.True(worstDpsi <= NutationTolerance, $"dpsi deviates by {worstDpsi:E3} rad");
        Assert.True(worstDeps <= NutationTolerance, $"deps deviates by {worstDeps:E3} rad");
    }

    [Fact]
    public void Nutation2000AMatchesSofaNut06a()
    {
        double worstDpsi = 0.0, worstDeps = 0.0;
        foreach (var epoch in Sweep.Value)
        {
            var (dpsi, deps) = Iau2006Model.Nutation2000A(epoch.T);
            worstDpsi = System.Math.Max(worstDpsi, System.Math.Abs(dpsi - epoch.Nut06aDpsi));
            worstDeps = System.Math.Max(worstDeps, System.Math.Abs(deps - epoch.Nut06aDeps));
        }

        _output.WriteLine($"iauNut06a: max |dpsi - SOFA| = {worstDpsi:E3} rad, max |deps - SOFA| = {worstDeps:E3} rad");
        Assert.True(worstDpsi <= NutationTolerance, $"dpsi deviates by {worstDpsi:E3} rad");
        Assert.True(worstDeps <= NutationTolerance, $"deps deviates by {worstDeps:E3} rad");
    }

    [Fact]
    public void CipXY2000AMatchesSofaXys06a()
    {
        double worstX = 0.0, worstY = 0.0;
        foreach (var epoch in Sweep.Value)
        {
            var (x, y) = Iau2006Model.CipXY2000A(epoch.T);
            worstX = System.Math.Max(worstX, System.Math.Abs(x - epoch.X));
            worstY = System.Math.Max(worstY, System.Math.Abs(y - epoch.Y));
        }

        _output.WriteLine($"iauXys06a: max |X - SOFA| = {worstX:E3} rad, max |Y - SOFA| = {worstY:E3} rad");
        Assert.True(worstX <= CipXTolerance, $"CIP X deviates by {worstX:E3} rad");
        Assert.True(worstY <= CipYTolerance, $"CIP Y deviates by {worstY:E3} rad");
    }

    [Fact]
    public void Model2000BIsNot2000A()
    {
        // The public members stay IAU 2000B: at 2025 their CIP differs from 2000A by the truncation of 2000B (below
        // 1 mas, 4.8e-9 rad), far above the rounding of either.
        double t = 0.25;
        var (xb, yb) = Iau2006Model.CipXY(t);
        var (xa, ya) = Iau2006Model.CipXY2000A(t);
        double gap = System.Math.Max(System.Math.Abs(xb - xa), System.Math.Abs(yb - ya));
        Assert.InRange(gap, 1e-11, 4.8e-9);
    }

    [Fact]
    public void ParallelEvaluationGivesTheSequentialDoubles()
    {
        var ts = Enumerable.Range(0, 2000).Select(i => -0.1 + i * 0.5 / 2000.0).ToArray();
        var sequential = ts.Select(t => (Iau2006Model.Nutation2000A(t), Iau2006Model.CipXY2000A(t))).ToArray();
        var parallel = new ((double, double), (double, double))[ts.Length];
        Parallel.For(0, ts.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => parallel[i] = (Iau2006Model.Nutation2000A(ts[i]), Iau2006Model.CipXY2000A(ts[i])));

        for (int i = 0; i < ts.Length; i++)
        {
            Assert.Equal(sequential[i].Item1.Item1, parallel[i].Item1.Item1);
            Assert.Equal(sequential[i].Item1.Item2, parallel[i].Item1.Item2);
            Assert.Equal(sequential[i].Item2.Item1, parallel[i].Item2.Item1);
            Assert.Equal(sequential[i].Item2.Item2, parallel[i].Item2.Item2);
        }
    }

    [Fact]
    public void Nutation2000AAllocatesNothing()
    {
        double sink = 0.0;
        for (int i = 0; i < 100; i++) sink += Iau2006Model.Nutation2000A(i * 1e-3).dpsi;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) sink += Iau2006Model.Nutation2000A(i * 1e-3).dpsi;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(double.IsFinite(sink));
        Assert.Equal(0, allocated);
    }

    // Thresholds: twice the worst measured over the 400 epochs on Linux x64, 2026-12-17, the same on Windows x64 and
    // macOS arm64 (CI run 50045887092, 2026-12-17, whose logs print the worst of each test):
    // - dpsi, deps against iauNut00a and iauNut06a: measured 2.71e-20 rad (dpsi) and 1.36e-20 rad (deps), the evaluation
    //   by table against SOFA's term-by-term sum (no reduction of the arguments, the angle-addition recurrence).
    private const double NutationTolerance = 5.5e-20;

    // - CIP X against iauXys06a: measured 8.67e-19 rad.
    private const double CipXTolerance = 1.8e-18;

    // - CIP Y against iauXys06a: measured 1.43e-16 rad, the rounding of the products of the Fukushima-Williams rotations
    //   (terms of order 1), the same as the design's prototype measured (1.4e-16 rad).
    private const double CipYTolerance = 2.9e-16;
}
