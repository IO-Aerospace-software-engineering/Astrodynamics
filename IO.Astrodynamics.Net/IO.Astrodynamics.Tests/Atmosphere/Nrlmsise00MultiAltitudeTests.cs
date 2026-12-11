// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Atmosphere;

/// <summary>
/// The multi-altitude call of NRLMSISE-00 (#956): each density the double of a single call at its altitude, the calls in
/// the same order, and at every GLOBE7 or GLOB7S value it serves again, the fields the later calls read those of the
/// calls of single densities.
/// </summary>
public class Nrlmsise00MultiAltitudeTests
{
    // Bases in km across 72.5 km, za (123.435 km), the mixing cutoffs (160 to 450 km) and 300 km
    private static readonly double[] Bases =
        { 60.0, 72.5, 72.51, 90.0, 123.435, 160.0, 200.0, 240.0, 250.0, 300.0, 320.0, 400.0, 450.0, 1000.0 };

    // The step of the drag stencil in LEO (3e-6 |r|, about 20 m), and one that straddles the boundaries
    private static readonly double[] Steps = { 0.02, 6.0 };

    private static readonly double[] LatitudesDegrees = { 0.0, -0.0, 90.0, -90.0, 45.0, -45.0, 67.3 };
    private static readonly double[] LongitudesDegrees = { 0.0, 120.0, -75.5, 179.9 };
    private static readonly (int Doy, double Seconds)[] Epochs = { (79, 43200.0), (172, 3600.5), (355, 86399.9) };

    public static TheoryData<string> Configurations => new()
        { "Ap 4", "Ap 7", "Ap 15", "switch 9 at -1, Ap array", "switch 9 at -1, Ap 4" };

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Densities_AreThoseOfSingleCalls_BitForBit(string configuration)
    {
        // Arrange: one model through the multi-altitude calls, another through the same densities one by one
        var (flags, weather) = Configuration(configuration);
        IMultiAltitudeDensityModel multi = new Nrlmsise00Model(Copy(flags), weather);
        IGeodeticDensityModel single = new Nrlmsise00Model(Copy(flags), weather);
        var epoch = new TimeSystem.Time(2021, 6, 21, 7, 30, 0, TimeScale.UTC);
        int compared = 0;
        foreach (double latitude in LatitudesDegrees)
        {
            foreach (double longitude in LongitudesDegrees)
            {
                foreach (var kilometres in AltitudeSets())
                {
                    double[] altitudes = kilometres.Select(k => k * 1000.0).ToArray();
                    double lat = latitude * IO.Astrodynamics.Constants.Deg2Rad;
                    double lon = longitude * IO.Astrodynamics.Constants.Deg2Rad;
                    var densities = new double[altitudes.Length];

                    // Act
                    multi.GetDensities(altitudes, lat, lon, epoch, densities);

                    // Assert
                    for (int i = 0; i < altitudes.Length; i++)
                    {
                        AssertSameBits(single.GetDensity(altitudes[i], lat, lon, epoch), densities[i]);
                        compared++;
                    }
                }

                epoch = epoch.AddHours(7.3);
            }
        }

        Assert.True(compared > 5000);
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void Densities_AtEveryEpoch_AreThoseOfANewModel_BitForBit(string configuration)
    {
        // Arrange: the doubles do not depend on what the model computed before
        var (flags, weather) = Configuration(configuration);
        IMultiAltitudeDensityModel multi = new Nrlmsise00Model(Copy(flags), weather);
        foreach (var (doy, seconds) in Epochs)
        {
            var epoch = new TimeSystem.Time(2021, 1, 1, 0, 0, 0, TimeScale.UTC).AddDays(doy - 1).AddSeconds(seconds);
            foreach (var kilometres in AltitudeSets().Take(12))
            {
                double[] altitudes = kilometres.Select(k => k * 1000.0).ToArray();
                var densities = new double[altitudes.Length];

                // Act
                multi.GetDensities(altitudes, 0.3, -2.1, epoch, densities);

                // Assert
                for (int i = 0; i < altitudes.Length; i++)
                {
                    IGeodeticDensityModel fresh = new Nrlmsise00Model(Copy(flags), weather);
                    AssertSameBits(fresh.GetDensity(altitudes[i], 0.3, -2.1, epoch), densities[i]);
                }
            }
        }
    }

    [Fact]
    public void GetDensities_RefusesBuffersOfAnotherLength_AndTakesNoAltitude()
    {
        // Arrange
        IMultiAltitudeDensityModel model = new Nrlmsise00Model();
        var epoch = new TimeSystem.Time(2021, 6, 21, 7, 30, 0, TimeScale.UTC);

        // Act and assert
        var exception = Assert.Throws<ArgumentException>(() =>
            model.GetDensities(new[] { 400e3, 300e3 }, 0.1, 0.2, epoch, new double[1]));
        Assert.Equal("densities", exception.ParamName);
        model.GetDensities(ReadOnlySpan<double>.Empty, 0.1, 0.2, epoch, Span<double>.Empty);
    }

    [Fact]
    public void GetDensities_OfMoreAltitudesThanTheStackHolds_AreThoseOfSingleCalls()
    {
        // Arrange: twelve altitudes, beyond the eight converted on the stack
        IMultiAltitudeDensityModel multi = new Nrlmsise00Model();
        IGeodeticDensityModel single = new Nrlmsise00Model();
        var epoch = new TimeSystem.Time(2021, 6, 21, 7, 30, 0, TimeScale.UTC);
        double[] altitudes = Enumerable.Range(0, 12).Select(k => 50e3 + 40e3 * k).ToArray();
        var densities = new double[altitudes.Length];

        // Act
        multi.GetDensities(altitudes, 0.4, 1.1, epoch, densities);

        // Assert
        for (int i = 0; i < altitudes.Length; i++)
        {
            AssertSameBits(single.GetDensity(altitudes[i], 0.4, 1.1, epoch), densities[i]);
        }
    }

    public static TheoryData<string, string> PoisonCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var configuration in new[] { "Ap 4", "Ap 15", "switch 9 at -1, Ap array", "no local time" })
        {
            foreach (var poison in new[] { "none", "legendre", "local time", "dfa", "apdf", "apt", "all" })
            {
                data.Add(configuration, poison);
            }
        }

        return data;
    }

    /// <summary>
    /// White box: before every GLOBE7 or GLOB7S value the multi-altitude call serves again, the fields those calls write
    /// or read are overwritten with other values, and so are they before the same call of the single densities, which
    /// computes it. A value served again must leave the instance as the computation leaves it, and a GLOB7S value must not
    /// be served from other fields: the fields seen at every later call, and the densities, are then those of the single
    /// calls, whatever the coefficients of the model (the shipped ones give equal fields for some calls).
    /// </summary>
    [Theory]
    [MemberData(nameof(PoisonCases))]
    public void ServedValues_LeaveTheFieldsOfTheComputation(string configuration, string poison)
    {
        var (flags, weather) = Configuration(configuration);
        int served = 0;
        foreach (double latitude in new[] { 0.0, -0.0, 90.0, 33.3 })
        {
            foreach (var kilometres in AltitudeSets().Where((_, k) => k % 3 == 0))
            {
                var input = new NrlmsiseModelInput(172, 3600.5, 0.0, latitude, -75.5, 3600.5 / 3600.0 - 75.5 / 15.0 + 24.0,
                    weather.F107A, weather.F107, weather.Ap, weather.ApArray);

                // Arrange: the multi-altitude call, poisoned before each value it serves again
                var multi = new Nrlmsise00();
                var multiTrace = new List<long[]>();
                var poisoned = new HashSet<int>();
                int ordinal = 0;
                multi.SharedCallObserver = held =>
                {
                    multiTrace.Add(Fields(multi));
                    if (held)
                    {
                        poisoned.Add(ordinal);
                        Poison(multi, poison);
                    }

                    ordinal++;
                };
                var multiFlags = Copy(flags);
                var densities = new double[kilometres.Length];

                // Act
                multi.CalculateMassDensities(input, kilometres, multiFlags, densities);
                multiTrace.Add(Fields(multi));

                // Arrange: the single densities, poisoned before the same calls
                var single = new Nrlmsise00();
                var singleTrace = new List<long[]>();
                int singleOrdinal = 0;
                single.SharedCallObserver = held =>
                {
                    Assert.False(held);
                    singleTrace.Add(Fields(single));
                    if (poisoned.Contains(singleOrdinal))
                    {
                        Poison(single, poison);
                    }

                    singleOrdinal++;
                };
                var singleFlags = Copy(flags);
                var expected = kilometres.Select(k => single.CalculateMassDensity(input.WithAlt(k), singleFlags)).ToArray();
                singleTrace.Add(Fields(single));

                // Assert
                Assert.Equal(singleTrace.Count, multiTrace.Count);
                for (int k = 0; k < singleTrace.Count; k++)
                {
                    Assert.Equal(singleTrace[k], multiTrace[k]);
                }

                for (int i = 0; i < kilometres.Length; i++)
                {
                    AssertSameBits(expected[i], densities[i]);
                }

                served += poisoned.Count;
            }
        }

        // Every set of altitudes above 72.5 km serves values again
        Assert.True(served > 500, $"{served} values served again");
    }

    [Fact]
    public void NothingIsHeldOnceTheCallReturns()
    {
        // Arrange
        var model = new Nrlmsise00();
        var flags = NrlmsiseFlags.CreateStandard();
        var input = new NrlmsiseModelInput(172, 3600.5, 0.0, 10.0, 20.0, 2.33, 150.0, 150.0, 4.0, ApArray.Default);
        model.CalculateMassDensities(input, new[] { 400.0, 399.98, 300.0 }, flags, new double[3]);
        bool anyHeld = false;
        model.SharedCallObserver = held => anyHeld |= held;

        // Act: a single density, then the first altitude of a new multi-altitude call
        model.CalculateMassDensity(input.WithAlt(400.0), flags);
        model.CalculateMassDensities(input, new[] { 400.0 }, flags, new double[1]);

        // Assert
        Assert.False(anyHeld);
    }

    private static IEnumerable<double[]> AltitudeSets()
    {
        foreach (double step in Steps)
        {
            foreach (double h in Bases)
            {
                // The order of the drag stencil: the origin, then h + 2d, h + d, h − d, h − 2d
                yield return new[] { h, h + 2.0 * step, h + step, h - step, h - 2.0 * step };
            }
        }

        double[] all = Bases.Concat(Bases.Select(b => b + 0.013)).ToArray();
        yield return all.OrderByDescending(a => a).ToArray();
        var random = new Random(956);
        yield return all.OrderBy(_ => random.Next()).ToArray();
        yield return new[] { 450.0, 50.0, 450.0, 72.4, 300.0, 300.0, 10.0, 123.435 };
    }

    private static (NrlmsiseFlags Flags, SpaceWeather Weather) Configuration(string configuration)
    {
        var flags = NrlmsiseFlags.CreateStandard();
        var array = new ApArray { A = new[] { 15.0, 7.0, 22.0, 39.0, 12.0, 9.0, 5.0 } };
        switch (configuration)
        {
            case "Ap 4":
                return (flags, SpaceWeather.Nominal);
            case "Ap 7":
                return (flags, SpaceWeather.Moderate);
            case "Ap 15":
                return (flags, SpaceWeather.SolarMaximum);
            case "switch 9 at -1, Ap array":
                flags.Switches[9] = -1;
                return (flags, new SpaceWeather { F107 = 180.0, F107A = 160.0, Ap = 15.0, ApArray = array });
            case "switch 9 at -1, Ap 4":
                flags.Switches[9] = -1;
                return (flags, SpaceWeather.Nominal);
            default:
                flags.Switches[7] = 0;
                flags.Switches[8] = 0;
                flags.Switches[14] = 0;
                return (flags, SpaceWeather.Moderate);
        }
    }

    private static NrlmsiseFlags Copy(NrlmsiseFlags flags)
    {
        var copy = new NrlmsiseFlags();
        flags.Switches.CopyTo(copy.Switches, 0);
        return copy;
    }

    private static readonly string[] LocalTimeFields = { "_stloc", "_ctloc", "_s2tloc", "_c2tloc", "_s3tloc", "_c3tloc" };

    private static object Field(Nrlmsise00 model, string name) =>
        typeof(Nrlmsise00).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(model);

    private static void SetField(Nrlmsise00 model, string name, object value) =>
        typeof(Nrlmsise00).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(model, value);

    // The bits of every field GLOBE7 writes and GLOB7S reads, with the keys of the Legendre table and local-time terms
    private static long[] Fields(Nrlmsise00 model)
    {
        var bits = new List<long>();
        var plg = (double[,])Field(model, "_plg");
        foreach (double value in plg)
        {
            bits.Add(BitConverter.DoubleToInt64Bits(value));
        }

        foreach (var name in LocalTimeFields.Concat(new[] { "_dfa", "_apdf" }))
        {
            bits.Add(BitConverter.DoubleToInt64Bits((double)Field(model, name)));
        }

        foreach (double value in (double[])Field(model, "_apt"))
        {
            bits.Add(BitConverter.DoubleToInt64Bits(value));
        }

        bits.Add((bool)Field(model, "_plgValid") ? 1 : 0);
        bits.Add((long)Field(model, "_plgLatitudeBits"));
        bits.Add((bool)Field(model, "_localTimeValid") ? 1 : 0);
        bits.Add((long)Field(model, "_localTimeBits"));
        return bits.ToArray();
    }

    // Values no computation of the call leaves: a missing write leaves them, and they change a GLOB7S that reads them
    private static void Poison(Nrlmsise00 model, string poison)
    {
        bool all = poison == "all";
        if (all || poison == "legendre")
        {
            var plg = (double[,])Field(model, "_plg");
            for (int i = 0; i < plg.GetLength(0); i++)
            {
                for (int j = 0; j < plg.GetLength(1); j++)
                {
                    plg[i, j] = 0.125 + 0.01 * (9 * i + j);
                }
            }

            SetField(model, "_plgValid", false);
        }

        if (all || poison == "local time")
        {
            for (int k = 0; k < LocalTimeFields.Length; k++)
            {
                SetField(model, LocalTimeFields[k], 0.3 + 0.05 * k);
            }

            SetField(model, "_localTimeValid", false);
        }

        if (all || poison == "dfa")
        {
            SetField(model, "_dfa", 17.25);
        }

        if (all || poison == "apdf")
        {
            SetField(model, "_apdf", 3.125);
        }

        if (all || poison == "apt")
        {
            ((double[])Field(model, "_apt"))[0] = 2.5;
        }
    }

    private static void AssertSameBits(double expected, double actual)
    {
        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }
}
