// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The local solar time of #1000 with the Earth orientation parameters of the process set (#994,
/// <see cref="Configuration.SetEarthOrientationParameters"/>): the mean kind reads UT1 − UTC from them, and the true kind
/// the ITRS they make the body-fixed frame of the Earth. The setting is the process's, so the class runs alone
/// (<see cref="ProcessEarthOrientationCollection"/>) and clears it after each test. The references are those of
/// <see cref="LocalSolarTimeTests"/> (<c>lst_ref table</c>) at the epochs the IERS file of the tests covers (2025-01 to
/// 2027-12): the mean of UT1 = UTC plus the UT1 − UTC of the parameters, the true of ITRF93.
/// </summary>
[Collection(nameof(ProcessEarthOrientationCollection))]
public class EarthOrientationLocalSolarTimeTests
{
    // Twice the worst value over Linux, Windows and macOS arm64 of the MEASURE lines (CI logs)
    private const double MeanThresholdSeconds = 2e-7; // the ticks of the UTC given and of the result
    // The ITRS against ITRF93 where both hold observed UT1 (2.1e-4 s measured, 2025-03-09): earth_latest_high_prec.bpc was
    // created 2026-02-12, so its UT1 at 2026-04-30 is a prediction, 2.2e-2 s from the IERS value there (flag I), not compared
    private const double TrueThresholdSeconds = 4.2e-4;
    private static readonly TimeSystem.Time PckCreation = new(2026, 2, 12, TimeScale.UTC);

    private readonly ITestOutputHelper _output;

    public EarthOrientationLocalSolarTimeTests(ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _output = output;
    }

    [Fact]
    public void WithEarthOrientationParameters_TheMeanReadsTheirUt1()
    {
        var eop = IersEarthOrientationParameters.Load(Frame.IersEarthOrientationParametersTests.RecentExcerpt);
        var rows = LocalSolarTimeTests.Table()
            .Where(r => r.Body == "EARTH")
            .Select(r => (Row: r, Utc: TimeSystem.Time.Create(r.Utc, TimeScale.UTC).AddSeconds(r.Fraction)))
            .Where(x => x.Utc >= new TimeSystem.Time(2025, 1, 2, TimeScale.UTC))
            .ToArray();
        Assert.Equal(14, rows.Length);

        var earth = TestHelpers.Earth;
        var unset = rows.Select(x => earth.LocalSolarTime(x.Row.Longitude, x.Utc, SolarTimeKind.Mean)).ToArray();
        double worstMean = 0.0, worstTrue = 0.0, worstUt1 = 0.0;
        try
        {
            Configuration.Instance.SetEarthOrientationParameters(eop);
            Assert.IsType<ItrsFrame>(earth.Frame);
            foreach (var (row, utc) in rows)
            {
                double deltaUt1 = eop.GetDeltaUT1(utc);
                worstUt1 = System.Math.Max(worstUt1, System.Math.Abs(deltaUt1));
                var mean = earth.LocalSolarTime(row.Longitude, utc, SolarTimeKind.Mean);
                LocalSolarTimeTests.AssertTimeOfDay(mean);
                worstMean = System.Math.Max(worstMean, System.Math.Abs(LocalSolarTimeTests.DayDifference(mean, row.Mean + deltaUt1)));
                var truth = earth.LocalSolarTime(row.Longitude, TimeSystem.Time.Create(row.Et, TimeScale.TDB));
                double trueDifference = LocalSolarTimeTests.DayDifference(truth, row.True);
                if (utc < PckCreation)
                {
                    worstTrue = System.Math.Max(worstTrue, System.Math.Abs(trueDifference));
                }

                _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"MEASURE with EOP at {utc}: true in the ITRS against ITRF93 {trueDifference:E3} s, UT1 − UTC {deltaUt1:F6} s"));
            }
        }
        finally
        {
            Configuration.Instance.SetEarthOrientationParameters(null);
        }

        _output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"MEASURE with EOP, {rows.Length} points: mean {worstMean:E3} s (|UT1 − UTC| up to {worstUt1:F3} s), true in the ITRS against ITRF93 before the creation of the PCK {worstTrue:E3} s"));
        Assert.True(worstUt1 > 0.01, "the parameters move UT1 from UTC at these epochs");
        Assert.True(worstMean <= MeanThresholdSeconds, $"{worstMean:E3} s");
        Assert.True(worstTrue <= TrueThresholdSeconds, $"{worstTrue:E3} s");

        // Cleared, the mean is UT1 = UTC again, bit for bit
        Assert.Equal(unset, rows.Select(x => earth.LocalSolarTime(x.Row.Longitude, x.Utc, SolarTimeKind.Mean)).ToArray());
    }
}

[CollectionDefinition(nameof(ProcessEarthOrientationCollection), DisableParallelization = true)]
public class ProcessEarthOrientationCollection;
