// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using System.Reflection;
using IO.Astrodynamics.OrbitalParameters;
using Xunit;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

/// <summary>
/// The shape of the TLE fit (decision 113 of #668, decided by S. Guillet, 2026-11-26): <c>ToTle(name, noradId, cosparId,
/// options = null)</c> in the order of <see cref="Tle.Create"/>, its other fields and its settings in the D1 record
/// <see cref="TleFitOptions"/>, whose defaults are those of the record <c>TLE.Configuration</c> it replaces (revolution
/// number 0, unclassified, B* 0.0001, ṅ/2 and n̈/6 0, element set 999, 15 iterations), and whose unread <c>Tolerance</c> is
/// removed (#833).
/// </summary>
public class TleFitOptionsTests
{
    private static readonly string[] IssLines =
    [
        "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
        "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703"
    ];

    public TleFitOptionsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void ToTle_TakesTheIdentifiersInTheOrderOfCreate_ThenOptionalOptions()
    {
        var method = typeof(Astrodynamics.OrbitalParameters.OrbitalParameters).GetMethod("ToTle");
        Assert.NotNull(method);
        var parameters = method.GetParameters();
        Assert.Equal(["name", "noradId", "cosparId", "options"], parameters.Select(p => p.Name));
        Assert.Equal([typeof(string), typeof(int), typeof(string), typeof(TleFitOptions)],
            parameters.Select(p => p.ParameterType));
        Assert.True(parameters[3].IsOptional);
        Assert.Null(parameters[3].DefaultValue);
    }

    [Fact]
    public void TleFitOptions_IsASealedRecord_WithoutTolerance_AndAnIntMaxIterations()
    {
        var type = typeof(TleFitOptions);
        Assert.True(type.IsSealed);
        Assert.NotNull(type.GetMethod("<Clone>$"));
        Assert.Null(type.GetProperty("Tolerance"));
        Assert.Equal(typeof(int), type.GetProperty(nameof(TleFitOptions.MaxIterations))!.PropertyType);
        Assert.Null(typeof(Tle).Assembly.GetType("IO.Astrodynamics.OrbitalParameters.Configuration"));
    }

    [Fact]
    public void Default_EqualsNew_WithTheDefaultsOfTheFormerConfiguration()
    {
        var options = TleFitOptions.Default;
        Assert.Equal(new TleFitOptions(), options);
        Assert.Equal(0, options.RevolutionNumberAtEpoch);
        Assert.Equal(TleClassification.Unclassified, options.Classification);
        Assert.Equal(0.0001, options.BStar);
        Assert.Equal(0.0, options.MeanMotionDot);
        Assert.Equal(0.0, options.MeanMotionDDot);
        Assert.Equal(Tle.DefaultElementSetNumber, options.ElementSetNumber);
        Assert.Equal(15, options.MaxIterations);
    }

    [Fact]
    public void ToTle_WithoutOptions_IsTheFitOfTheFormerDefaults_BitForBit()
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var former = new TleFitOptions
        {
            RevolutionNumberAtEpoch = 0, Classification = TleClassification.Unclassified, BStar = 0.0001, MeanMotionDot = 0.0,
            MeanMotionDDot = 0.0, ElementSetNumber = 999, MaxIterations = 15
        };

        var withoutOptions = state.ToTle("ISS", 25544, "98067A");
        var withNull = state.ToTle("ISS", 25544, "98067A", null);
        var withFormer = state.ToTle("ISS", 25544, "98067A", former);

        Assert.Equal(withFormer.Line1, withoutOptions.Line1);
        Assert.Equal(withFormer.Line2, withoutOptions.Line2);
        Assert.Equal(withFormer.Line1, withNull.Line1);
        Assert.Equal(withFormer.Line2, withNull.Line2);
    }

    [Fact]
    public void ToTle_WritesTheFieldsOfItsOptions()
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var options = new TleFitOptions
        {
            RevolutionNumberAtEpoch = 25703, Classification = TleClassification.Secret, BStar = 0.0001027,
            MeanMotionDot = 0.00016717, ElementSetNumber = 905
        };

        var tle = state.ToTle("ISS (ZARYA)", 25544, "98067A", options);

        Assert.Equal("ISS (ZARYA)", tle.Name);
        Assert.Equal(25544, tle.NoradCatalogId);
        Assert.Equal('S', tle.Line1[7]);
        Assert.Equal(" .00016717", tle.Line1.Substring(33, 10));
        Assert.Equal(" 10270-3", tle.Line1.Substring(53, 8));
        Assert.Equal(" 905", tle.Line1.Substring(64, 4));
        Assert.Equal("25703", tle.Line2.Substring(63, 5));
    }

    // #765: the fit of ToTle called Tle.CreateInternal at each iteration and caught every exception, so an identifier its
    // TLE field cannot hold came back as the fit's InvalidOperationException "failed after 15 iterations" (measured with
    // "ABC" in #755). The identifiers are checked before the fit with the exceptions of Tle.Create; a fit of zero
    // iterations, which throws InvalidOperationException "no iteration produced a TLE" (#912; "failed after 0 iterations"
    // before), shows that no iteration ran.
    private static readonly TleFitOptions NoIteration = new() { MaxIterations = 0 };

    [Theory]
    [InlineData("ABC")]
    [InlineData("A")]
    [InlineData("98067")]
    [InlineData("98067ABCD")]
    [InlineData("98067a")]
    public void ToTle_DesignatorOutsideItsSyntax_ThrowsArgumentExceptionBeforeTheFit(string cosparId)
    {
        // Columns 10-17 of line 1 hold YYNNN and one to three letters, or blanks (Spacetrack Report No. 3), the rule of
        // Tle.Create for the same values
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var exception = Assert.Throws<ArgumentException>(() => state.ToTle("ISS", 25544, cosparId, NoIteration));
        Assert.Equal("cosparId", exception.ParamName);
        var fromCreate = Assert.Throws<ArgumentException>(() =>
            Tle.Create(new Tle("ISS", IssLines[0], IssLines[1]).ToMeanKeplerianElements(), "ISS", 25544, cosparId, 0));
        Assert.Equal(fromCreate.Message, exception.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(340000)]
    [InlineData(int.MaxValue)]
    public void ToTle_NoradIdOutsideItsField_ThrowsArgumentOutOfRangeExceptionBeforeTheFit(int noradId)
    {
        // The five columns of the catalog number hold 0 to 99999, then Alpha-5 up to Z9999 = 339999
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => state.ToTle("ISS", noradId, "98067A", NoIteration));
        Assert.Equal("noradId", exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(339999)]
    public void ToTle_NoradIdAtTheEdgesOfItsField_IsWritten(int noradId)
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        Assert.Equal(noradId, state.ToTle("ISS", noradId, "98067A").NoradCatalogId);
    }

    [Fact]
    public void ToTle_NullName_ThrowsArgumentNullExceptionBeforeTheFit()
    {
        var state = new Tle("ISS", IssLines[0], IssLines[1]).ToOsculating();
        var exception = Assert.Throws<ArgumentNullException>(() => state.ToTle(null, 25544, "98067A", NoIteration));
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void ToTle_MeanElementsWithABadDesignator_ThrowsForTheDesignator()
    {
        // The fields are checked before the fit, and so before the fit refuses mean elements (their state)
        var meanElements = new Tle("ISS", IssLines[0], IssLines[1]).ToMeanKeplerianElements();
        var exception = Assert.Throws<ArgumentException>(() => meanElements.ToTle("ISS", 25544, "ABC"));
        Assert.Equal("cosparId", exception.ParamName);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100000)]
    public void RevolutionNumberAtEpoch_OutsideItsField_ThrowsAtInit(int value)
    {
        // Columns 64-68 of line 2: five digits, 0 to 99999
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { RevolutionNumberAtEpoch = value });
        Assert.Equal(nameof(TleFitOptions.RevolutionNumberAtEpoch), exception.ParamName);
        exception = Assert.Throws<ArgumentOutOfRangeException>(() => TleFitOptions.Default with { RevolutionNumberAtEpoch = value });
        Assert.Equal(nameof(TleFitOptions.RevolutionNumberAtEpoch), exception.ParamName);
        Assert.Equal(0, new TleFitOptions { RevolutionNumberAtEpoch = 0 }.RevolutionNumberAtEpoch);
        Assert.Equal(99999, new TleFitOptions { RevolutionNumberAtEpoch = 99999 }.RevolutionNumberAtEpoch);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10000)]
    public void ElementSetNumber_OutsideItsField_ThrowsAtInit(int value)
    {
        // Columns 65-68 of line 1: four digits, 0 to 9999
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { ElementSetNumber = value });
        Assert.Equal(nameof(TleFitOptions.ElementSetNumber), exception.ParamName);
        exception = Assert.Throws<ArgumentOutOfRangeException>(() => TleFitOptions.Default with { ElementSetNumber = value });
        Assert.Equal(nameof(TleFitOptions.ElementSetNumber), exception.ParamName);
        Assert.Equal(0, new TleFitOptions { ElementSetNumber = 0 }.ElementSetNumber);
        Assert.Equal(9999, new TleFitOptions { ElementSetNumber = 9999 }.ElementSetNumber);
    }

    [Fact]
    public void MaxIterations_Negative_Throws()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => new TleFitOptions { MaxIterations = -1 });
        Assert.Equal(nameof(TleFitOptions.MaxIterations), exception.ParamName);
        Assert.Equal(0, new TleFitOptions { MaxIterations = 0 }.MaxIterations);
    }
}
