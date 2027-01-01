// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Maneuver.Lambert;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using IO.Astrodynamics.Physics;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// One coherent system per body: its inertial axes, its time scale and its gravitational parameter go together, a gravity
/// model belongs to one body and is evaluated in its own axes, and a second gravitational parameter of one body is refused.
/// </summary>
public class ReferenceSystemTests
{
    // The published value of EGM2008 and of IERS Conventions (2010), table 1.1, in TT
    private const double EarthTt = 3.986004415e14;

    private static readonly TimeSystem.Time Start = new(2025, 3, 1, 0, 0, 0, TimeScale.TDB);

    public ReferenceSystemTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static CelestialBody Earth(GeopotentialModelParameters model = null, GravitationalParameter? gm = null) =>
        new(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start, model, gravitationalParameter: gm);

    private static CelestialBody Moon(GeopotentialModelParameters model = null, GravitationalParameter? gm = null) =>
        new(PlanetsAndMoons.Moon, Frames.Frame.ICRF, Start, model, gravitationalParameter: gm);

    private static StateVector Leo(ILocalizable earth) =>
        new(new Vector3(6878137.0, 0.0, 0.0), new Vector3(0.0, 4755.0, 5961.0), earth, Start, Frames.Frame.ICRF);

    private static StateVector LowLunar(ILocalizable moon) =>
        new(new Vector3(1837400.0, 0.0, 0.0), new Vector3(0.0, 1414.0, 816.0), moon, Start, Frames.Frame.ICRF);

    private static Spacecraft NewSpacecraft(StateVector state, int id = -6100) => new(id, $"Coherent{-id}", 500.0, state);

    private static readonly PropagationOptions Tight = new()
    {
        Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 },
        CovariancePropagation = CovariancePropagationOptions.None
    };

    [Fact]
    public void GravitationalParameter_ConvertsBetweenTheTwoScales()
    {
        // The value of DE440 in TT, computed apart with 40 digits: GM (1 − 6.969290134e-10) / (1 − 1.550519768e-8)
        var tdb = new GravitationalParameter(3.986004355070226e14, TimeScale.TDB);
        var tt = tdb.In(TimeScale.TT);

        Assert.Equal(TimeScale.TT, tt.Scale);
        Assert.Equal(3.98600441409605e14, tt.Value, 3.98600441409605e14 * 1e-15);
        // Within 2.3e-10 of the published value in TT, a hundredth of the difference between the two scales
        Assert.InRange(System.Math.Abs(tt.Value / EarthTt - 1.0), 2.2e-10, 2.4e-10);
        Assert.Equal(tdb.Value, tt.In(TimeScale.TDB).Value, tdb.Value * 2.3e-16);
        Assert.Equal(tt, tt.In(TimeScale.TT));
        Assert.Equal("398600441500000 m³/s² (TT)", new GravitationalParameter(EarthTt, TimeScale.TT).ToString());
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void GravitationalParameter_RefusesAValueThatIsNotOne(double value) =>
        Assert.Equal("value", Assert.Throws<ArgumentOutOfRangeException>(() => new GravitationalParameter(value, TimeScale.TT)).ParamName);

    [Theory]
    [InlineData(TimeScale.UTC)]
    [InlineData(TimeScale.TAI)]
    [InlineData(TimeScale.GPS)]
    public void GravitationalParameter_RefusesAScaleOfNoDynamics(TimeScale scale)
    {
        Assert.Equal("scale", Assert.Throws<ArgumentOutOfRangeException>(() => new GravitationalParameter(1.0, scale)).ParamName);
        Assert.Equal("scale", Assert.Throws<ArgumentOutOfRangeException>(() => new GravitationalParameter(1.0, TimeScale.TT).In(scale)).ParamName);
    }

    [Fact]
    public void GravitationalParameter_WithoutAValue_IsRefusedWhereItIsGiven()
    {
        Assert.Equal("gravitationalParameter", Assert.Throws<ArgumentException>(() => Earth(gm: default(GravitationalParameter))).ParamName);
        Assert.Equal("gravitationalParameter", Assert.Throws<ArgumentException>(() => new GeopotentialModelParameters(
            GeopotentialTestModels.To70Path, 2, PlanetsAndMoons.Moon, new Frames.Frame("MOON_PA"), default, 1.0e6, SolidTide.None)).ParamName);
    }

    [Fact]
    public void EachBody_HasOneSystem()
    {
        var earth = Earth();
        var system = earth.ReferenceSystem;
        Assert.Same(earth, system.Center);
        Assert.Same(system, earth.ReferenceSystem);
        Assert.Equal("GCRF", system.InertialFrameName);
        Assert.Equal(TimeScale.TT, system.TimeScale);
        Assert.Equal(Frames.Frame.ICRF, system.InertialFrame);
        Assert.Equal(earth.GM, system.GravitationalParameter.Value);
        Assert.Contains("GCRF", system.ToString());

        foreach (var body in new[] { Moon(), new CelestialBody(PlanetsAndMoons.Mars), new CelestialBody(Stars.Sun) })
        {
            Assert.Equal("ICRF", body.ReferenceSystem.InertialFrameName);
            Assert.Equal(TimeScale.TDB, body.ReferenceSystem.TimeScale);
            Assert.Equal(new GravitationalParameter(body.GM, TimeScale.TDB), body.ReferenceSystem.GravitationalParameter);
        }
    }

    [Fact]
    public void AGivenGm_IsConvertedToTheScaleOfTheBody()
    {
        var tt = new GravitationalParameter(EarthTt, TimeScale.TT);
        var earth = Earth(gm: tt);
        Assert.Equal(EarthTt, earth.GM);
        Assert.Equal(tt, earth.ReferenceSystem.GravitationalParameter);
        Assert.Equal(earth.GM, Earth(gm: tt.In(TimeScale.TDB)).GM, EarthTt * 2.3e-16);
        // The mass follows, and the one constant of the two values
        Assert.Equal(EarthTt / IO.Astrodynamics.Constants.GravitationalConstant, earth.Mass);

        var moon = Moon(gm: new GravitationalParameter(4.902801056e12, TimeScale.TDB));
        Assert.Equal(4.902801056e12, moon.GM);
        Assert.Equal(TimeScale.TDB, moon.ReferenceSystem.GravitationalParameter.Scale);
    }

    [Fact]
    public void ASolution_GivesTheSystemItWasComputedIn()
    {
        var earth = Earth(gm: new GravitationalParameter(EarthTt, TimeScale.TT));
        var solution = NewSpacecraft(Leo(earth)).Propagate(new Window(Start, TimeSpan.FromMinutes(10.0)), Tight);
        Assert.Same(earth.ReferenceSystem, solution.ReferenceSystem);
        Assert.Equal(EarthTt, solution.ReferenceSystem.GravitationalParameter.Value);
    }

    [Fact]
    public void TheEarth_TakesTheGmOfAGeocentricOrbit_AndTheEphemeridesThatOfTheKernels()
    {
        // IERS TN 36, table 1.1: 3.986004418e14 in TCG, 3.986004415e14 in TT; DE440 in TDB, 2.3e-10 away once converted
        var kernel = SpiceApi.Instance.GetCelestialBodyInfo(399).GM;
        foreach (var earth in new[] { Earth(), new CelestialBody(399), PlanetsAndMoons.EarthBody })
        {
            Assert.Equal(EarthTt, earth.GM);
            Assert.Equal(kernel, earth.EphemerisGM);
            Assert.Equal(new GravitationalParameter(EarthTt, TimeScale.TT), earth.ReferenceSystem.GravitationalParameter);
        }

        Assert.Equal(0.0, new GravitationalParameter(kernel, TimeScale.TDB).In(TimeScale.TT).Value / EarthTt - 1.0, 3e-10);
        Assert.True(System.Math.Abs(kernel / EarthTt - 1.0) > 1.5e-8);
    }

    [Fact]
    public void TheField_HasTheOneGmOfItsBody_WithoutAnOption()
    {
        // EGM2008 is normalized to the GM of a geocentric orbit: the given value changes nothing, bit for bit
        var byDefault = Earth(GeopotentialModelParameters.Egm2008(10));
        var given = Earth(GeopotentialModelParameters.Egm2008(10), new GravitationalParameter(EarthTt, TimeScale.TT));
        Assert.Equal(given.EvaluateGravitationalAcceleration(Leo(given)), byDefault.EvaluateGravitationalAcceleration(Leo(byDefault)));
    }

    [Fact]
    public void AsAThirdBody_TheEarthAttractsWithItsGmInTdb()
    {
        // About the Moon the motion counts TDB seconds: the Earth attracts with the GM of the kernels, whatever its GM for its own
        // orbits, or with the one it was given, in any scale, counted in TDB seconds
        var moon = Moon();
        var state = LowLunar(moon);
        var kernel = new GravitationalParameter(SpiceApi.Instance.GetCelestialBodyInfo(399).GM, TimeScale.TDB);
        var given = Earth(gm: kernel.In(TimeScale.TT));
        Assert.NotEqual(Earth().GM, given.GM);

        var earth = Earth();
        var fromEarth = state.Position - earth.GetEphemeris(Start, moon, Frames.Frame.ICRF, Aberration.None).ToStateVector().Position;
        var moonFromEarth = state.Position - fromEarth;
        Vector3 Pull(double gm) => (fromEarth * (1.0 / System.Math.Pow(fromEarth.Magnitude(), 3.0)) +
                                    moonFromEarth * (1.0 / System.Math.Pow(moonFromEarth.Magnitude(), 3.0))) * -gm;
        var actual = new ThirdBodyPerturbation(earth, moon).Apply(state);
        Assert.Equal(0.0, (actual - Pull(kernel.Value)).Magnitude() / actual.Magnitude(), 1e-12);
        Assert.InRange((actual - Pull(earth.GM)).Magnitude() / actual.Magnitude(), 1.5e-8, 1.51e-8);
        Assert.Equal(0.0, (new ThirdBodyPerturbation(given, moon).Apply(state) - actual).Magnitude() / actual.Magnitude(), 1e-15);
    }

    [Fact]
    public void AModel_IsRefusedOnAnotherBody()
    {
        var egm2008 = GeopotentialModelParameters.Egm2008(4);
        var onTheBody = Assert.Throws<ArgumentException>(() => Moon(egm2008));
        Assert.Equal("geopotentialModelParameters", onTheBody.ParamName);
        Assert.Contains("EARTH", onTheBody.Message);
        Assert.Contains("MOON", onTheBody.Message);

        var spacecraft = NewSpacecraft(LowLunar(Moon()), -6101);
        var inTheOptions = Assert.Throws<ArgumentException>(() =>
            spacecraft.Propagate(new Window(Start, TimeSpan.FromMinutes(1.0)), Tight with { Geopotential = egm2008 }));
        Assert.Equal("options", inTheOptions.ParamName);
        Assert.False(spacecraft.IsPropagated);
    }

    [Fact]
    public void AModel_RefusesAMissingBodyOrFrame()
    {
        var gm = new GravitationalParameter(4.9e12, TimeScale.TDB);
        Assert.Equal("body", Assert.Throws<ArgumentNullException>(() =>
            new GeopotentialModelParameters(GeopotentialTestModels.To70Path, 2, null, new Frames.Frame("MOON_PA"), gm, 1.7e6, SolidTide.None)).ParamName);
        Assert.Equal("frame", Assert.Throws<ArgumentNullException>(() =>
            new GeopotentialModelParameters(GeopotentialTestModels.To70Path, 2, PlanetsAndMoons.Moon, null, gm, 1.7e6, SolidTide.None)).ParamName);
    }

    [Fact]
    public void AModelInAFrameNobodyKnows_IsRefusedBeforeTheRun()
    {
        var model = ModelOfTheMoon("NO_SUCH_AXES");
        var spacecraft = NewSpacecraft(LowLunar(Moon(model)), -6102);
        var exception = Assert.ThrowsAny<ArgumentException>(() => spacecraft.Propagate(new Window(Start, TimeSpan.FromMinutes(1.0)), Tight));
        Assert.Contains("NO_SUCH_AXES", exception.Message);
        Assert.False(spacecraft.IsPropagated);
    }

    // The coefficients of EGM2008 to degree 8 given to the Moon in the axes asked: a field that shows the axes
    private static GeopotentialModelParameters ModelOfTheMoon(string frame, int degree = 8) =>
        new(GeopotentialTestModels.To70Path, degree, PlanetsAndMoons.Moon, new Frames.Frame(frame),
            new GravitationalParameter(4.902801056e12, TimeScale.TDB), 1738000.0, SolidTide.None);

    [Theory]
    [InlineData("MOON_PA")]
    [InlineData("IAU_MOON")]
    public void AModel_IsEvaluatedInItsOwnAxes(string axes)
    {
        // The Moon of the tests is in MOON_ME; the same position read by SPICE in the axes of the model and given to a field
        // that has them, whose state needs no rotation
        var moon = Moon(ModelOfTheMoon(axes));
        Assert.Equal("MOON_ME", moon.Frame.Name);
        var state = LowLunar(moon);
        var rotation = Frames.Frame.ICRF.ToFrame(new Frames.Frame(axes), Start).Rotation;
        var fixedState = new StateVector(state.Position.Rotate(rotation), Vector3.Zero, moon, Start, new Frames.Frame(axes));

        var expected = moon.Field.ComputeGravitationalAcceleration(fixedState).Rotate(rotation.Conjugate());
        var actual = moon.Field.ComputeGravitationalAcceleration(state);
        Assert.Equal(0.0, (actual - expected).Magnitude() / expected.Magnitude(), 1e-14);

        // And it is not the field of the axes of the body, 1e-4 to 1e-8 of it away
        var inTheBodyAxes = Moon(ModelOfTheMoon("MOON_ME"));
        double departure = (actual - inTheBodyAxes.Field.ComputeGravitationalAcceleration(LowLunar(inTheBodyAxes))).Magnitude() / actual.Magnitude();
        Assert.InRange(departure, 1e-8, 1e-4);
    }

    [Fact]
    public void AModelInTheAxesOfItsBody_IsTheBodysField_BitForBit()
    {
        var named = Moon(ModelOfTheMoon("MOON_ME"));
        var instance = Moon(new GeopotentialModelParameters(GeopotentialTestModels.To70Path, 8, PlanetsAndMoons.Moon,
            named.Frame, new GravitationalParameter(4.902801056e12, TimeScale.TDB), 1738000.0, SolidTide.None));
        Assert.Equal(instance.Field.ComputeGravitationalAcceleration(LowLunar(instance)), named.Field.ComputeGravitationalAcceleration(LowLunar(named)));
        Assert.Null(named.ModelDifference(instance));
        Assert.Equal("gravitational field", named.ModelDifference(Moon(ModelOfTheMoon("MOON_PA"))));
    }

    [Fact]
    public void APropagation_ReadsTheAxesOfTheModel_AtEachStep()
    {
        // The orientation kept every 60 s along the run against the field read from SPICE at each point: the acceleration
        // of the trajectory, by the central difference of its velocity, is that of the model in its axes
        var moon = Moon(ModelOfTheMoon("MOON_PA"));
        var window = new Window(Start, TimeSpan.FromHours(3.0));
        var solution = NewSpacecraft(LowLunar(moon), -6103).Propagate(window, Tight);
        var inTheBodyAxes = Moon(ModelOfTheMoon("MOON_ME"));
        foreach (var hours in new[] { 0.6, 1.5, 2.4 })
        {
            var epoch = Start.AddHours(hours);
            const double h = 2.0;
            var derivative = (solution.GetStateVector(epoch.AddSeconds(-2.0 * h)).Velocity - solution.GetStateVector(epoch.AddSeconds(2.0 * h)).Velocity +
                              (solution.GetStateVector(epoch.AddSeconds(h)).Velocity - solution.GetStateVector(epoch.AddSeconds(-h)).Velocity) * 8.0) *
                             (1.0 / (12.0 * h));
            var state = solution.GetStateVector(epoch);
            double own = (derivative - moon.Field.ComputeGravitationalAcceleration(state)).Magnitude() / derivative.Magnitude();
            var other = new StateVector(state.Position, state.Velocity, inTheBodyAxes, epoch, state.Frame);
            double body = (derivative - inTheBodyAxes.Field.ComputeGravitationalAcceleration(other)).Magnitude() / derivative.Magnitude();
            Assert.True(own < body / 100.0, $"{hours} h: {own:E2} in the axes of the model, {body:E2} in those of the body");
        }
    }

    [Fact]
    public void TheSameModel_GivesTheSameOrbit_WhateverPathRunsIt()
    {
        // The body, the options, a batch, and a run with the variational equations: one model, one field
        var window = new Window(Start, TimeSpan.FromHours(2.0));
        var model = ModelOfTheMoon("MOON_PA");
        var expected = NewSpacecraft(LowLunar(Moon(model)), -6104).Propagate(window, Tight).GetStateVector(window.EndDate);
        var byOptions = NewSpacecraft(LowLunar(Moon()), -6105).Propagate(window, Tight with { Geopotential = model }).GetStateVector(window.EndDate);
        Assert.Equal(expected.Position, byOptions.Position);
        Assert.Equal(expected.Velocity, byOptions.Velocity);

        var moon = Moon(model);
        var first = NewSpacecraft(LowLunar(moon), -6106);
        var second = NewSpacecraft(LowLunar(moon), -6107);
        BatchPropagator.Propagate([new PropagationTask(first, window, Tight), new PropagationTask(second, window, Tight)],
            options: null);
        Assert.Equal(expected.Position, first.LastPropagation.GetStateVector(window.EndDate).Position);
        Assert.Equal(expected.Position, second.LastPropagation.GetStateVector(window.EndDate).Position);

        var back = NewSpacecraft(new StateVector(expected.Position, expected.Velocity, moon, expected.Epoch, expected.Frame), -6108)
            .PropagateBackward(Start, Tight).GetStateVector(Start);
        Assert.Equal(0.0, (back.Position - LowLunar(moon).Position).Magnitude(), 1e-3);
    }

    [Fact]
    public void TheTransitionMatrix_IsThatOfTheFieldInItsAxes()
    {
        // Φ against central differences of whole propagations, both through the axes of the model
        var window = new Window(Start, TimeSpan.FromHours(1.0));
        var moon = Moon(ModelOfTheMoon("MOON_PA"));
        var options = Tight with { Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-14, RelativeTolerance = 1e-14 } };
        var phi = NewSpacecraft(LowLunar(moon), -6109).Propagate(window, options with
            { CovariancePropagation = new CovariancePropagationOptions { Mode = CovariancePropagationMode.StateTransitionOnly } })
            .GetStateTransitionMatrix(window.EndDate);

        const double h = 10.0;
        var start = LowLunar(moon);
        StateVector End(double dx, int id) => NewSpacecraft(new StateVector(start.Position + new Vector3(dx, 0.0, 0.0), start.Velocity, moon, Start,
            Frames.Frame.ICRF), id).Propagate(window, options).GetStateVector(window.EndDate);
        var difference = (End(h, -6110).Position - End(-h, -6111).Position) * (0.5 / h);
        var column = new Vector3(phi.Get(0, 0), phi.Get(1, 0), phi.Get(2, 0));
        Assert.Equal(0.0, (column - difference).Magnitude() / column.Magnitude(), 1e-7);
    }

    [Fact]
    public void ATargetOrbit_AboutTheSameBodyWithAnotherGm_IsRefused()
    {
        var earth = Earth();
        var other = Earth(gm: TestHelpers.EarthKernelGm);
        Spacecraft WithAnEngine(StateVector state)
        {
            var spacecraft = NewSpacecraft(state, -6112);
            var tank = spacecraft.AddFuelTank(new FuelTank("tank", 100.0, 100.0));
            spacecraft.AddEngine(new Engine("engine", 300.0, 1.0, tank));
            return spacecraft;
        }

        var target = new KeplerianElements(7000000.0, 0.01, 0.9, 0.1, 0.2, 0.3, other, Start, Frames.Frame.ICRF);
        var exception = Assert.Throws<ArgumentException>(() => WithAnEngine(Leo(earth)).SetManeuvers(new PlaneAlignmentManeuver(target)));
        Assert.Equal("maneuvers", exception.ParamName);
        Assert.Contains("GM", exception.Message);

        // The same body, and another instance of the same GM, are accepted
        WithAnEngine(Leo(other)).SetManeuvers(new PlaneAlignmentManeuver(target));
        WithAnEngine(Leo(Earth(gm: TestHelpers.EarthKernelGm))).SetManeuvers(new PlaneAlignmentManeuver(target));
    }

    [Fact]
    public void Lambert_RefusesAStateAboutItsCentreWithAnotherGm()
    {
        var earth = Earth();
        var other = Earth(gm: TestHelpers.EarthKernelGm);
        var start = Leo(earth);
        StateVector End(CelestialBody body) => new(new Vector3(0.0, 9000000.0, 2000000.0), new Vector3(-6000.0, 0.0, 1000.0), body,
            Start.AddMinutes(40.0), Frames.Frame.ICRF);
        var solver = new LambertSolver();

        Assert.NotNull(solver.Solve(false, start, End(earth), earth, 0));
        Assert.Equal("initialOrbitalParameters", Assert.Throws<ArgumentException>(() => solver.Solve(false, Leo(other), End(earth), earth, 0)).ParamName);
        Assert.Equal("targetObjectOrbitalParameters", Assert.Throws<ArgumentException>(() => solver.Solve(false, start, End(other), earth, 0)).ParamName);
    }

    /// <summary>
    /// No gravitational parameter enters the library as a bare number: the public constructors of the bodies and of the gravity
    /// models take it with its time scale.
    /// </summary>
    [Fact]
    public void NoPublicConstructor_TakesABareGm()
    {
        var offending = typeof(CelestialBody).Assembly.GetExportedTypes()
            .Where(t => typeof(CelestialItem).IsAssignableFrom(t) || t == typeof(GeopotentialModelParameters) || typeof(GravitationalField).IsAssignableFrom(t))
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.Instance).SelectMany(c => c.GetParameters())
                .Where(p => p.ParameterType == typeof(double) && Regex.IsMatch(p.Name!, "^(gm|mu)$|gravitational", RegexOptions.IgnoreCase))
                .Select(p => $"{t.Name}({p.Name})"));
        Assert.Empty(offending);
    }

    /// <summary>
    /// One class chooses a time scale, a gravitational parameter or a name of axes by the centre: the identifier of the Earth is
    /// tested nowhere else for it. The files listed test it for another reason, each written here.
    /// </summary>
    [Fact]
    public void OnlyTheReferenceSystem_TestsWhetherTheCentreIsTheEarth()
    {
        var root = LibraryRoot();
        var others = new Dictionary<string, string>
        {
            ["CelestialBody.cs"] = "its Earth-fixed frame and its datum",
            ["Cdm.cs"] = "an ITRF state is about the Earth",
            ["CdmForceModel.cs"] = "EARTH_TIDES of a CDM is about the Earth",
            ["DefaultAtmosphere.cs"] = "the models of atmosphere that the library knows, body by body",
            ["Omm.cs"] = "a TLE is an orbit of the Earth",
            ["OrbitalParameters.cs"] = "a TLE is an orbit of the Earth",
            ["SolarTimes.cs"] = "the mean solar time is defined for the Earth",
            ["SolidTide.cs"] = "the tables of the IERS Conventions are those of the Earth",
            ["Tle.cs"] = "a TLE is an orbit of the Earth"
        };
        var found = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadLines(f).Any(line => !line.TrimStart().StartsWith("//") &&
                Regex.IsMatch(line, @"(==|!=|\bis|\bis not|NaifId:)\s*(399|(Tle\.)?EarthNaifId|PlanetsAndMoons\.Earth\.NaifId)\b")))
            .Select(f => Path.GetFileName(f)).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(others.Keys.Append("ReferenceSystem.cs").OrderBy(f => f, StringComparer.Ordinal), found);
    }

    private static string LibraryRoot([CallerFilePath] string here = null) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "IO.Astrodynamics"));
}
