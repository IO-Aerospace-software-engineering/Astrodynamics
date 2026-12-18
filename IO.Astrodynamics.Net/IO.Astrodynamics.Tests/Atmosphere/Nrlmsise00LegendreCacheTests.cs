// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Atmosphere;
using Xunit;

namespace IO.Astrodynamics.Tests.Atmosphere;

/// <summary>
/// GLOBE7 computes its Legendre table and its local-time terms again only for another latitude or local time, compared
/// by their bits (#956): one instance through a sequence that repeats and changes them gives, call by call, the values of
/// a new instance, bit for bit.
/// </summary>
public class Nrlmsise00LegendreCacheTests
{
    // Latitudes in rad: the equator with both signs of zero, the poles, mid latitudes, and NaN
    private static readonly double[] Latitudes =
        { 0.0, -0.0, 0.0, IO.Astrodynamics.Constants.HalfPi, -IO.Astrodynamics.Constants.HalfPi, 0.7, -0.7, 0.7, double.NaN, 0.7 };

    // Local times in hours, both signs of zero included
    private static readonly double[] LocalTimes = { 0.0, -0.0, 13.25, 13.25, 23.999, 6.0 };

    // Across 72.5 km, za (123.435 km) and 300 km, and the cutoffs of the mixing
    private static readonly double[] Altitudes = { 400e3, 50e3, 200e3, 72.5e3, 123.435e3, 300e3, 1000e3 };

    public static TheoryData<string> Configurations => new() { "standard", "AP array", "no local time" };

    [Theory]
    [MemberData(nameof(Configurations))]
    public void ReusedInstance_GivesTheValuesOfANewInstance_BitForBit(string configuration)
    {
        // Arrange: one instance through the whole sequence, a new one for each call
        var model = new Nrlmsise00();
        foreach (var (input, flags) in Sequence(configuration))
        {
            // Act
            var reused = model.Calculate(input, flags);
            var fresh = new Nrlmsise00().Calculate(input, Copy(flags));

            // Assert
            AssertSameOutput(fresh, reused);
        }
    }

    [Fact]
    public void LocalTimeTermsKeptWhileSwitchedOff_AreThoseOfTheirLocalTime()
    {
        // Arrange: the local-time terms computed at 13.25 h, then calls without them at other local times, then a call
        // with them at 13.25 h again, which reuses them, and at 6 h, which computes them
        var model = new Nrlmsise00();
        var on = NrlmsiseFlags.CreateStandard();
        var off = NrlmsiseFlags.CreateStandard();
        off.Switches[7] = 0;
        off.Switches[8] = 0;
        off.Switches[14] = 0;
        var calls = new[] { (13.25, on), (6.0, off), (23.0, off), (13.25, on), (6.0, on), (6.0, off), (13.25, on) };

        foreach (var (localTime, flags) in calls)
        {
            var input = Input(0.7, localTime, 250e3);

            // Act
            var reused = model.Calculate(input, flags);
            var fresh = new Nrlmsise00().Calculate(input, Copy(flags));

            // Assert
            AssertSameOutput(fresh, reused);
        }
    }

    [Fact]
    public void NegativeZeroLatitude_AfterPositiveZero_IsComputedForItsOwnBits()
    {
        // Arrange: the table of +0 held when −0 is asked; Equals would take one for the other
        var model = new Nrlmsise00();
        var flags = NrlmsiseFlags.CreateStandard();
        model.Calculate(Input(0.0, 10.0, 400e3), flags);

        // Act
        var reused = model.Calculate(Input(-0.0, 10.0, 400e3), flags);
        var fresh = new Nrlmsise00().Calculate(Input(-0.0, 10.0, 400e3), NrlmsiseFlags.CreateStandard());

        // Assert
        AssertSameOutput(fresh, reused);
    }

    private static IEnumerable<(NrlmsiseInput Input, NrlmsiseFlags Flags)> Sequence(string configuration)
    {
        var flags = Flags(configuration);
        int k = 0;
        foreach (double latitude in Latitudes)
        {
            foreach (double localTime in LocalTimes)
            {
                yield return (Input(latitude, localTime, Altitudes[k++ % Altitudes.Length], configuration), flags);
            }
        }
    }

    private static NrlmsiseFlags Flags(string configuration)
    {
        var flags = NrlmsiseFlags.CreateStandard();
        switch (configuration)
        {
            case "AP array":
                flags.Switches[9] = -1;
                break;
            case "no local time":
                flags.Switches[7] = 0;
                flags.Switches[8] = 0;
                flags.Switches[14] = 0;
                break;
        }

        return flags;
    }

    private static NrlmsiseFlags Copy(NrlmsiseFlags flags)
    {
        var copy = new NrlmsiseFlags();
        flags.Switches.CopyTo(copy.Switches, 0);
        return copy;
    }

    private static NrlmsiseInput Input(double latitude, double localTime, double altitude,
        string configuration = "standard")
    {
        return new NrlmsiseInput
        {
            Doy = 172, Sec = 29000.0, Alt = altitude, GLat = latitude, GLong = -1.2, Lst = localTime,
            F107A = 160.0, F107 = 180.0, Ap = configuration == "AP array" ? 15.0 : 7.0,
            ApA = new ApArray { A = new[] { 15.0, 7.0, 22.0, 39.0, 12.0, 9.0, 5.0 } }
        };
    }

    private static void AssertSameOutput(NrlmsiseOutput expected, NrlmsiseOutput actual)
    {
        for (int i = 0; i < 9; i++)
        {
            AssertSameBits(expected.D[i], actual.D[i]);
        }

        AssertSameBits(expected.T[0], actual.T[0]);
        AssertSameBits(expected.T[1], actual.T[1]);
    }

    // A finite or infinite value bit for bit; a NaN (the NaN latitude) only as a NaN: IEEE 754 leaves the sign and payload of
    // a NaN result unspecified (the default NaN is negative on x64, positive on arm64, and the operand order the JIT emits,
    // which may differ between tiers of one method, decides which payload propagates), #1017
    private static void AssertSameBits(double expected, double actual)
    {
        if (double.IsNaN(expected))
        {
            Assert.True(double.IsNaN(actual), $"Expected NaN, got {actual:R}");
            return;
        }

        Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
    }
}
