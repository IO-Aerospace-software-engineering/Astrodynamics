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
/// The sub-daily EOP corrections of <see cref="IersSubdailyTerms"/> (#993, choice D) against the IERS routines compiled with
/// gfortran (Data/SubdailyReference/subdaily_reference.json, written by <c>tools/subdaily_eop_reference/subdaily_ref.f90 json
/// 2000 47892 66154</c>): <c>PMUT1_OCEANS</c> + <c>PM_GRAVI</c> of interp.f in x_p, y_p and <c>PMUT1_OCEANS</c> + <c>UTLIBR</c>
/// in UT1, 2000 epochs from 1990 to 2040, both sides given the same MJD of UTC.
/// </summary>
public class IersSubdailyTermsTests
{
    private const string ReferencePath = "Data/SubdailyReference/subdaily_reference.json";
    private const double MicroArcsecond = System.Math.PI / 648000.0 * 1e-6;

    private readonly ITestOutputHelper _output;

    public IersSubdailyTermsTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static List<(double Mjd, double Xp, double Yp, double Ut1)> Reference()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(ReferencePath));
        return document.RootElement.GetProperty("epochs").EnumerateArray()
            .Select(e => (e.GetProperty("mjd").GetDouble(), e.GetProperty("xp").GetDouble(), e.GetProperty("yp").GetDouble(),
                e.GetProperty("ut1").GetDouble()))
            .ToList();
    }

    [Fact]
    public void MatchesTheIersRoutines()
    {
        var reference = Reference();
        Assert.Equal(2000, reference.Count);
        double worstX = 0.0, worstY = 0.0, worstUt1 = 0.0, largestPole = 0.0, largestUt1 = 0.0;
        foreach (var (mjd, xp, yp, ut1) in reference)
        {
            IersSubdailyTerms.Evaluate(mjd, out double x, out double y, out double u);
            worstX = System.Math.Max(worstX, System.Math.Abs(x - xp) / MicroArcsecond);
            worstY = System.Math.Max(worstY, System.Math.Abs(y - yp) / MicroArcsecond);
            worstUt1 = System.Math.Max(worstUt1, System.Math.Abs(u - ut1) * 1e6);
            largestPole = System.Math.Max(largestPole, System.Math.Max(System.Math.Abs(xp), System.Math.Abs(yp)) / MicroArcsecond);
            largestUt1 = System.Math.Max(largestUt1, System.Math.Abs(ut1) * 1e6);
        }

        _output.WriteLine($"x_p {worstX:E3} µas, y_p {worstY:E3} µas, UT1 {worstUt1:E3} µs " +
                          $"(corrections up to {largestPole:F1} µas and {largestUt1:F2} µs)");
        // The reference holds the corrections at their full size, not zeros
        Assert.True(largestPole > 500.0 && largestUt1 > 50.0);
        // The rounding of the merged sums by products against the routines' own loops: measured 1.24e-12 µas (x_p),
        // 9.4e-13 µas (y_p) and 9.5e-14 µs on Linux x64, 2026-12-17 (1.77e-12, 1.19e-12 µas and 1.36e-13 µs on the 100000
        // epochs of the tool's dump), twice each; to be confirmed by the CI logs of Windows and macOS arm64, whose SinCos
        // may differ from glibc's by an ulp
        Assert.True(worstX < 2.5e-12, $"x_p deviates by {worstX:E3} µas");
        Assert.True(worstY < 1.9e-12, $"y_p deviates by {worstY:E3} µas");
        Assert.True(worstUt1 < 1.9e-13, $"UT1 deviates by {worstUt1:E3} µs");
    }

    [Fact]
    public void ConcurrentEvaluationsGiveTheSameDoubles()
    {
        var mjds = Reference().Select(r => r.Mjd).ToArray();
        var expected = new (double, double, double)[mjds.Length];
        for (int i = 0; i < mjds.Length; i++)
        {
            IersSubdailyTerms.Evaluate(mjds[i], out double x, out double y, out double u);
            expected[i] = (x, y, u);
        }

        var actual = new (double, double, double)[mjds.Length];
        Parallel.For(0, mjds.Length * 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k =>
        {
            int i = k % mjds.Length;
            IersSubdailyTerms.Evaluate(mjds[i], out double x, out double y, out double u);
            if (k < mjds.Length)
                actual[i] = (x, y, u);
            else
                Assert.Equal(expected[i], (x, y, u));
        });
        Assert.Equal(expected, actual);
    }
}
