// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Physics;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Tests.Body;
using IO.Astrodynamics.Tests.Frame;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Physics;

/// <summary>The tides of the gravity model of the Earth: who has them, and what they change.</summary>
[Collection(nameof(EarthOrientationCollection))]
public class SolidEarthTideTests
{
    private const double Radius = 6378136.3;
    private static readonly TimeSystem.Time Epoch = TimeSystem.Time.Parse("2026-03-05T00:00:00Z", CultureInfo.InvariantCulture);

    public SolidEarthTideTests() => TestKernels.EnsureSolarSystem();

    private static GeopotentialModelParameters OfFile(int degree, TideSystem tides = TideSystem.TideFree) =>
        GeopotentialModelParameters.ForEarth(GeopotentialTestModels.To70Path, degree, tides, GeopotentialTestModels.Egm2008Gm, Radius);

    private static StateVector State(CelestialBody earth) =>
        new(new Vector3(4.1e6, -3.9e6, 3.7e6), new Vector3(5000.0, 5200.0, -300.0), earth, Epoch, Frames.Frame.ICRF);

    private static Vector3 Acceleration(GeopotentialModelParameters model)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, model);
        return earth.EvaluateGravitationalAcceleration(State(earth));
    }

    [Fact]
    public void AModelOfTheEarth_HasTheTides_ThatOfAnotherBodyNone()
    {
        // Arrange
        var egm2008 = GeopotentialModelParameters.Egm2008(10);
        var moon = GeopotentialTestModels.OfMoon(10, 4.9e12, 1738000.0);

        // Act & Assert
        Assert.True(egm2008.HasTides);
        Assert.Equal(TideSystem.TideFree, egm2008.TideSystem);
        Assert.True(OfFile(10, TideSystem.ZeroTide).HasTides);
        Assert.Equal(TideSystem.ZeroTide, OfFile(10, TideSystem.ZeroTide).TideSystem);
        Assert.False(moon.HasTides);
        Assert.Null(moon.TideSystem);
        Assert.Same(moon, moon.WithoutTides());

        // A field of degree 0 or 1 is the point mass
        Assert.False(GeopotentialModelParameters.Egm2008(1).HasTides);
        Assert.Equal(Acceleration(GeopotentialModelParameters.Egm2008(0).WithoutTides()), Acceleration(GeopotentialModelParameters.Egm2008(0)));
    }

    [Fact]
    public void WithoutTides_IsAnotherModel_OfTheSameCoefficients()
    {
        // Arrange
        var model = GeopotentialModelParameters.Egm2008(10);

        // Act
        var still = model.WithoutTides();

        // Assert
        Assert.False(still.HasTides);
        Assert.NotEqual(model, still);
        Assert.Equal(still, GeopotentialModelParameters.Egm2008(10).WithoutTides());
        Assert.Equal(still.GetHashCode(), GeopotentialModelParameters.Egm2008(10).WithoutTides().GetHashCode());
        Assert.Same(still, still.WithoutTides());
        Assert.Contains("without tides", still.Description, StringComparison.Ordinal);
        // 1e-7 to 1e-6 m/s² at 700 km
        Assert.InRange((Acceleration(model) - Acceleration(still)).Magnitude(), 1e-7, 1e-6);
    }

    [Fact]
    public void ForEarth_ChecksItsInputs_AndTheGeneralConstructorLeavesItTheEarth()
    {
        // Arrange
        var gm = GeopotentialTestModels.Egm2008Gm;
        using var stream = File.OpenRead(GeopotentialTestModels.To70Path);

        // Act
        var general = Assert.Throws<ArgumentException>(() =>
            new GeopotentialModelParameters(GeopotentialTestModels.To70Path, 10, PlanetsAndMoons.Earth, Frames.Frame.ITRF93, gm, Radius));
        var generalStream = Assert.Throws<ArgumentException>(() =>
            new GeopotentialModelParameters(stream, 10, PlanetsAndMoons.Earth, Frames.Frame.ITRF93, gm, Radius));

        // Assert
        Assert.Equal("body", general.ParamName);
        Assert.Contains("ForEarth", general.Message, StringComparison.Ordinal);
        Assert.Equal("body", generalStream.ParamName);
        Assert.Equal("tideSystem", Assert.Throws<ArgumentException>(() => OfFile(10, TideSystem.MeanTide)).ParamName);
        Assert.Equal("tideSystem", Assert.Throws<ArgumentOutOfRangeException>(() => OfFile(10, (TideSystem)9)).ParamName);
        Assert.Throws<ArgumentNullException>(() => GeopotentialModelParameters.ForEarth((string)null, 10, TideSystem.TideFree, gm, Radius));
        Assert.Throws<ArgumentNullException>(() => GeopotentialModelParameters.ForEarth((Stream)null, 10, TideSystem.TideFree, gm, Radius));
        Assert.Throws<FileNotFoundException>(() => GeopotentialModelParameters.ForEarth("none", 10, TideSystem.TideFree, gm, Radius));
    }

    [Fact]
    public void ForEarth_OfTheFileOfEgm2008_IsEgm2008_BitForBit()
    {
        // Arrange
        using var stream = File.OpenRead(GeopotentialTestModels.To70Path);
        var ofStream = GeopotentialModelParameters.ForEarth(stream, 10, TideSystem.TideFree, GeopotentialTestModels.Egm2008Gm, Radius);

        // Act
        var expected = Acceleration(GeopotentialModelParameters.Egm2008(10));

        // Assert
        Assert.Equal(expected, Acceleration(OfFile(10)));
        Assert.Equal(expected, Acceleration(ofStream));
    }

    /// <summary>
    /// A zero-tide model is the tide-free one with the permanent tide in C̄20, 4.2e-9 less (IERS Conventions 2010, equation 6.14;
    /// to be verified by S. Guillet): with its tide system said, each gives the same Earth, and with the wrong one the permanent
    /// tide is counted twice.
    /// </summary>
    [Fact]
    public void AZeroTideFile_GivesTheEarthOfTheTideFreeOne_OnceItsTideSystemIsSaid()
    {
        // Arrange: A0 H0 k20 of the Conventions, 4.4228e-8 × −0.31460 × 0.30190, with the anelastic k20 of the computed tide
        const double permanent = 4.4228e-8 * -0.31460 * 0.30190;
        var lines = File.ReadAllLines(GeopotentialTestModels.To70Path);
        int j2 = Array.FindIndex(lines, line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is ["2", "0", ..]);
        var fields = lines[j2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double c20 = double.Parse(fields[2].Replace('D', 'E'), CultureInfo.InvariantCulture);
        fields[2] = (c20 + permanent).ToString("E17", CultureInfo.InvariantCulture).Replace('E', 'D');
        lines[j2] = "  " + string.Join("  ", fields);
        byte[] zeroTide = Encoding.ASCII.GetBytes(string.Join("\n", lines) + "\n");
        GeopotentialModelParameters Zero(TideSystem tides) =>
            GeopotentialModelParameters.ForEarth(new MemoryStream(zeroTide), 10, tides, GeopotentialTestModels.Egm2008Gm, Radius);

        // Act
        var tideFree = Acceleration(GeopotentialModelParameters.Egm2008(10));
        double right = (Acceleration(Zero(TideSystem.ZeroTide)) - tideFree).Magnitude();
        double wrong = (Acceleration(Zero(TideSystem.TideFree)) - tideFree).Magnitude();

        // Assert
        Assert.InRange(right, 0.0, 1e-14);
        Assert.InRange(wrong, 1e-8, 1e-6);
    }

    /// <summary>The tides come from the Moon and the Sun, whether the propagation attracts the spacecraft to them or not.</summary>
    [Fact]
    public void Propagation_WithoutThirdBodies_StillHasTheTides()
    {
        // Arrange
        var window = new Window(Epoch, Epoch.AddHours(6.0));
        PropagationSolution Run(int id, GeopotentialModelParameters model, CelestialItem[] bodies) =>
            new Spacecraft(id, $"TD{-id}", 1000.0, State(new CelestialBody(PlanetsAndMoons.Earth))).Propagate(window,
                new PropagationOptions { Geopotential = model, ThirdBodies = bodies });
        var model = GeopotentialModelParameters.Egm2008(4);
        CelestialItem[] both = [new CelestialBody(PlanetsAndMoons.Moon), new CelestialBody(Stars.Sun)];

        // Act
        double alone = Shift(Run(-873001, model, []), Run(-873002, model.WithoutTides(), []));
        double listed = Shift(Run(-873003, model, both), Run(-873004, model.WithoutTides(), both));

        // Assert
        Assert.InRange(alone, 0.1, 20.0);
        Assert.InRange(alone / listed, 0.98, 1.02);

        double Shift(PropagationSolution a, PropagationSolution b) =>
            (a.GetStateVector(window.EndDate).Position - b.GetStateVector(window.EndDate).Position).Magnitude();
    }

    /// <summary>
    /// The pole tide is that of the pole measured: it comes with the Earth orientation parameters, and its last three hours,
    /// past the last epoch its interpolation reads, keep the pole of the node before.
    /// </summary>
    [Fact]
    public void ThePoleTide_ComesWithTheMeasuredPole_ToTheEndOfItsCoverage()
    {
        // Arrange
        var parameters = EarthOrientation.From2025.Value;
        var itrs = new ItrsFrame(parameters);
        var model = new SolidEarthTide(TideSystem.TideFree);
        var raisers = new TideRaiserPositions(new Vector3(3.8e8, 0.0, 0.0), new Vector3(0.0, 1.5e11, 0.0));
        var zeros = new double[SolidEarthTide.Size];
        double Pole(in TimeSystem.Time epoch, Frames.Frame axes)
        {
            var with = new double[SolidEarthTide.Size];
            var without = new double[SolidEarthTide.Size];
            var sWith = new double[SolidEarthTide.Size];
            var sWithout = new double[SolidEarthTide.Size];
            model.Evaluate(raisers, 0.0123, 332946.0, Radius, epoch, axes, zeros, zeros, with, sWith);
            model.Evaluate(raisers, 0.0123, 332946.0, Radius, epoch, Frames.Frame.ITRF93, zeros, zeros, without, sWithout);
            int index = GeodesyLegendreRecursion.Index(2, 1);
            return double.Hypot(with[index] - without[index], sWith[index] - sWithout[index]);
        }

        var end = parameters.Coverage.EndDate;
        var start = parameters.Coverage.StartDate;

        // Act & Assert
        Assert.NotEqual(0.0, Pole(Epoch, itrs));
        Assert.Equal(0.0, Pole(Epoch, new ItrsFrame(NullEop.Instance)));
        Assert.InRange(Pole(end, itrs) / Pole(end.AddHours(-6.0), itrs), 0.95, 1.05);
        Assert.InRange(Pole(start, itrs) / Pole(start.AddHours(6.0), itrs), 0.95, 1.05);
        var outside = Assert.Throws<InvalidOperationException>(() => Pole(end.AddDays(1.0), itrs));
        Assert.Contains("pole", outside.Message, StringComparison.Ordinal);
    }

    /// <summary>A Moon that the data provider does not give names the tides and the way without them.</summary>
    [Fact]
    public void AMissingMoon_SaysThatTheTidesNeedIt()
    {
        // Arrange: de440s ends in 2150
        var far = new TimeSystem.Time(new DateTime(2200, 1, 1), TimeScale.TDB);

        // Act
        var exception = Assert.Throws<InvalidOperationException>(() => GeopotentialGravitationalField.TideRaiserFromProvider(
            PlanetsAndMoons.MoonBody, PlanetsAndMoons.EarthBody, far, Frames.Frame.ICRF));

        // Assert
        Assert.Contains("WithoutTides", exception.Message, StringComparison.Ordinal);
        Assert.Contains("the Moon", exception.Message, StringComparison.Ordinal);
        Assert.NotNull(exception.InnerException);
    }
}
