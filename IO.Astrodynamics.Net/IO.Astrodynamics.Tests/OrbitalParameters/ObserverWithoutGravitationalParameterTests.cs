// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The conversions and the two-body motion of orbital parameters about an observer whose GM is not finite and above 0
/// (#863, decided by S. Guillet, 2026-12-05): a Lagrange point (<c>CelestialItem.Create(391)</c>), a site built from
/// coordinates, and ELARA (507), which SPICE names and <c>gm_de440.tpc</c> gives no <c>BODY507_GM</c>. The rule is SPICE's:
/// <c>oscelt</c> refuses a GM of 0 or below (<c>SPICE(NONPOSITIVEMASS)</c>), and so do <c>prop2b</c> and <c>conics</c>
/// (<c>SPICE(BADGM)</c>), which <see cref="SpiceApi"/> mirrors since #714; the managed conversions now throw the same
/// <see cref="InvalidOperationException"/>, naming the observer, its identifier and its <c>BODYnnn_GM</c>. Before, a state
/// converted to an eccentricity of +Infinity (the error of the eccentricity, a parameter the caller never gave), and
/// elements to a state of zero velocity or a motion that did not move. The conversions that read no GM (Keplerian to
/// equinoctial elements and back) keep their closed forms, and the scalar accessors their IEEE values.
/// </summary>
public class ObserverWithoutGravitationalParameterTests
{
    private readonly ITestOutputHelper _output;

    public ObserverWithoutGravitationalParameterTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static readonly Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly Time Later = Epoch.AddSeconds(60.0);
    private static int _nextId = -863000;
    private static int NextId() => Interlocked.Decrement(ref _nextId);

    public static TheoryData<string> Observers => new() { "L1", "site", "ELARA" };

    private static ILocalizable Observer(string which) => which switch
    {
        "L1" => CelestialItem.Create(391),
        "site" => new Site(863, "S863", new CelestialBody(PlanetsAndMoons.Earth), new Planetodetic(0.1, 0.2, 100.0)),
        _ => new CelestialBody(507)
    };

    private static StateVector State(ILocalizable observer) =>
        new(new Vector3(1e7, 2e6, 3e5), new Vector3(100.0, 2000.0, 300.0), observer, Epoch, Frame.ICRF);

    // A planar state (z = vz = 0): two components of v × h are exactly 0, so 0 / 0 makes its eccentricity vector NaN, not
    // +Infinity, and its anomalies NaN; the check comes before any anomaly, so it gets the observer's error all the same
    private static StateVector PlanarState(ILocalizable observer) =>
        new(new Vector3(1e7, 0.0, 0.0), new Vector3(0.0, 2000.0, 0.0), observer, Epoch, Frame.ICRF);

    public static TheoryData<string, bool> ObserversAndStates => new()
    {
        { "L1", false }, { "site", false }, { "ELARA", false }, { "L1", true }, { "site", true }, { "ELARA", true }
    };

    private static KeplerianElements Elements(ILocalizable observer) =>
        new(1e7, 0.1, 0.5, 0.3, 0.4, 0.5, observer, Epoch, Frame.ICRF);

    // The message of the check: the observer's name, its identifier and its BODYnnn_GM
    private void AssertGravitationalParameterError(ILocalizable observer, string member, Func<object> call)
    {
        var exception = Assert.Throws<InvalidOperationException>(call);
        _output.WriteLine($"{member}: {exception.Message}");
        Assert.Contains($"{observer.Name} ({observer.NaifId})", exception.Message);
        Assert.Contains($"BODY{observer.NaifId}_GM", exception.Message);
        Assert.Contains("a Lagrange point or a site has none", exception.Message);
    }

    [Theory]
    [MemberData(nameof(ObserversAndStates))]
    public void TheConversionsAndTheMotionOfAState_Throw(string which, bool planar)
    {
        var observer = Observer(which);
        Assert.Equal(0.0, observer.GM);
        var sv = planar ? PlanarState(observer) : State(observer);

        (string Member, Func<object> Call)[] calls =
        [
            ("ToKeplerianElements()", () => sv.ToKeplerianElements()),
            ("ToKeplerianElements(t)", () => sv.ToKeplerianElements(Later)),
            ("AtEpoch", () => sv.AtEpoch(Later)),
            ("ToStateVector(t)", () => sv.ToStateVector(Later)),
            ("ToStateVector(ν)", () => sv.ToStateVector(1.0)),
            ("ToEquinoctial", () => sv.ToEquinoctial()),
            ("EpochAtMeanAnomaly", () => sv.EpochAtMeanAnomaly(1.0)),
            ("TimeToRadius", () => sv.TimeToRadius(1.1e7)),
            ("Period", () => sv.Period()),
            ("MeanMotion", () => sv.MeanMotion())
        ];
        foreach (var (member, call) in calls)
        {
            AssertGravitationalParameterError(observer, member, call);
        }

        // The scalar accessors keep their IEEE values: CelestialBody.ReadSphereOfInfluence and Spacecraft.SmallestPeriodAbout
        // read the semi-major axis of such a state, which is −μ/(2ξ) = −0; e = |v × h / 0 − r̂|, +Infinity, or NaN where a
        // component of v × h is exactly 0 (0 / 0)
        Assert.Equal(planar ? double.NaN : double.PositiveInfinity, sv.Eccentricity());
        Assert.Equal(0.0, sv.SemiMajorAxis());
        Assert.Equal(double.PositiveInfinity, sv.SemiLatusRectum());

        // At its own instant a state is itself, no motion (#551)
        Assert.Same(sv, sv.ToStateVector(Epoch));
    }

    [Theory]
    [MemberData(nameof(Observers))]
    public void TheStateAndTheMotionOfElements_Throw(string which)
    {
        var observer = Observer(which);
        var ke = Elements(observer);
        var eq = ke.ToEquinoctial();
        var parabola = KeplerianElements.Parabolic(1e7, 0.5, 0.3, 0.4, 0.5, observer, Epoch, Frame.ICRF);
        var band = KeplerianElements.Parabolic(1e7, 0.5, 0.3, 0.4, 0.5, observer, Epoch, Frame.ICRF, 1.0 + 5e-7);

        (string Member, Func<object> Call)[] calls =
        [
            ("ToStateVector()", () => ke.ToStateVector()),
            ("ToStateVector(t)", () => ke.ToStateVector(Later)),
            ("ToStateVector(ν)", () => ke.ToStateVector(1.0)),
            ("AtEpoch", () => ke.AtEpoch(Later)),
            ("ToKeplerianElements(t)", () => ke.ToKeplerianElements(Later)),
            ("EpochAtMeanAnomaly", () => ke.EpochAtMeanAnomaly(1.0)),
            ("TimeToRadius", () => ke.TimeToRadius(1.05e7)),
            ("Period", () => ke.Period()),
            ("MeanMotion", () => ke.MeanMotion()),
            ("equinoctial ToStateVector()", () => eq.ToStateVector()),
            ("equinoctial AtEpoch", () => eq.AtEpoch(Later)),
            ("parabola AtEpoch (Barker)", () => parabola.AtEpoch(Later)),
            ("parabola ToStateVector()", () => parabola.ToStateVector()),
            ("band AtEpoch (universal variables)", () => band.AtEpoch(Later)),
            ("band EpochAtMeanAnomaly", () => band.EpochAtMeanAnomaly(1.0))
        ];
        foreach (var (member, call) in calls)
        {
            AssertGravitationalParameterError(observer, member, call);
        }
    }

    // TimeToSphereOfInfluence reaches TimeToRadius only about a body of a finite sphere of influence, which the kernels
    // chain to its barycentre: ELARA's is infinite, and the call keeps its error, an orbit about it never leaving it
    [Fact]
    public void TimeToSphereOfInfluence_AboutABodyWithoutGm_Throws()
    {
        var elara = new CelestialBody(507);
        Assert.False(KernelTextValues.HasGravitationalParameter(507));
        Assert.Throws<InvalidOperationException>(() => State(elara).TimeToSphereOfInfluence());
        Assert.Throws<InvalidOperationException>(() => Elements(elara).TimeToSphereOfInfluence());
    }

    /// <summary>
    /// Keplerian to equinoctial elements and back read no GM (Walker, Ireland and Owens, 1985: P = a (1 − e²),
    /// f = e cos(Ω + ω), g = e sin(Ω + ω), h = tan(i/2) cos Ω, k = tan(i/2) sin Ω, L = Ω + ω + ν; a = P / (1 − f² − g²),
    /// e = √(f² + g²)): about an observer of GM 0 they keep their closed forms, bit for bit, and bit for bit those about the
    /// Earth.
    /// </summary>
    [Theory]
    [MemberData(nameof(Observers))]
    public void KeplerianToEquinoctialAndBack_ReadNoGm(string which)
    {
        var observer = Observer(which);
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        const double a = 1e7, e = 0.1, i = 0.5, o = 0.3, w = 0.4;

        var eq = Elements(observer).ToEquinoctial();
        var reference = Elements(earth).ToEquinoctial();

        Assert.Equal(a * (1.0 - e * e), eq.P);
        Assert.Equal(e * System.Math.Cos(o + w), eq.F);
        Assert.Equal(e * System.Math.Sin(o + w), eq.G);
        Assert.Equal(System.Math.Tan(i / 2.0) * System.Math.Cos(o), eq.H);
        Assert.Equal(System.Math.Tan(i / 2.0) * System.Math.Sin(o), eq.K);
        Assert.Equal(reference.P, eq.P);
        Assert.Equal(reference.F, eq.F);
        Assert.Equal(reference.G, eq.G);
        Assert.Equal(reference.H, eq.H);
        Assert.Equal(reference.K, eq.K);
        Assert.Equal(reference.L0, eq.L0);

        var back = eq.ToKeplerianElements();
        var referenceBack = reference.ToKeplerianElements();
        Assert.Equal(eq.P / (1.0 - eq.F * eq.F - eq.G * eq.G), back.SemiMajorAxis());
        Assert.Equal(System.Math.Sqrt(eq.F * eq.F + eq.G * eq.G), back.Eccentricity());
        Assert.Equal(referenceBack.SemiMajorAxis(), back.SemiMajorAxis());
        Assert.Equal(referenceBack.Eccentricity(), back.Eccentricity());
        Assert.Equal(referenceBack.Inclination(), back.Inclination());
        Assert.Equal(referenceBack.AscendingNode(), back.AscendingNode());
        Assert.Equal(referenceBack.ArgumentOfPeriapsis(), back.ArgumentOfPeriapsis());
        Assert.Equal(referenceBack.MeanAnomaly(), back.MeanAnomaly());
    }

    /// <summary>
    /// An unpropagated spacecraft and a tracked object of a state about a Lagrange point move by the two-body motion of
    /// that state, which needs a GM: their read at another epoch throws the observer's error (before, the eccentricity
    /// error); at the epoch of the state the read is the state.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnpropagatedSpacecraftOrATrackedObjectAboutALagrangePoint_Throw(bool planar)
    {
        var l1 = CelestialItem.Create(391);
        var sv = planar ? PlanarState(l1) : State(l1);
        int id = NextId();
        var spacecraft = new Spacecraft(id, "GM" + -id, 1000.0, sv);
        var tracked = TrackedObject.FromState(sv, "Debris", naifId: NextId());

        AssertGravitationalParameterError(l1, "Spacecraft.GetEphemeris", () => spacecraft.GetEphemeris(Later, l1));
        AssertGravitationalParameterError(l1, "TrackedObject.GetEphemeris", () => tracked.GetEphemeris(Later, l1));
        Assert.Equal(sv.Position, spacecraft.GetEphemeris(Epoch, l1).Position);
    }

    // Initial elements about a Lagrange point have no state without a GM: the two-body read throws at every epoch, their own
    // included (the motion reads the mean motion even over no time, and the state of the elements its velocity)
    [Fact]
    public void AnUnpropagatedSpacecraftOfElementsAboutALagrangePoint_ThrowsAtItsOwnEpoch()
    {
        var l1 = CelestialItem.Create(391);
        int id = NextId();
        var spacecraft = new Spacecraft(id, "GM" + -id, 1000.0, Elements(l1), cosparId: "2024-863B");

        AssertGravitationalParameterError(l1, "GetEphemeris at its epoch", () => spacecraft.GetEphemeris(Epoch, l1));
        AssertGravitationalParameterError(l1, "GetEphemeris later", () => spacecraft.GetEphemeris(Later, l1));
        AssertGravitationalParameterError(l1, "ToOpm without the elements",
            () => spacecraft.ToOpm(options: new Ccsds.OpmExportOptions { IncludeKeplerianElements = false }));
    }

    // Spacecraft.ToOpm of an unpropagated spacecraft about a Lagrange point: its Keplerian elements have no GM to read, and
    // its state at another epoch no motion; at the epoch of its state, without the elements, the state is written
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToOpm_OfAnUnpropagatedSpacecraftAboutALagrangePoint_ThrowsForTheElements(bool planar)
    {
        var l1 = CelestialItem.Create(391);
        var sv = planar ? PlanarState(l1) : State(l1);
        int id = NextId();
        var spacecraft = new Spacecraft(id, "GM" + -id, 1000.0, sv, cosparId: "2024-863A");

        AssertGravitationalParameterError(l1, "ToOpm", () => spacecraft.ToOpm());
        AssertGravitationalParameterError(l1, "ToOpm at another epoch",
            () => spacecraft.ToOpm(epoch: Later, options: new Ccsds.OpmExportOptions { IncludeKeplerianElements = false }));
        var opm = spacecraft.ToOpm(options: new Ccsds.OpmExportOptions { IncludeKeplerianElements = false });
        Assert.False(opm.HasKeplerianElements);
    }

    /// <summary>
    /// An impulse given a centre without a GM is refused by the maneuver checks of the propagation, when the propagator is
    /// built and again by <c>Propagate</c>, before the re-arm, so that the spacecraft keeps the run before (#863, decided by
    /// S. Guillet, 2026-12-05: before, the run executed it with a NaN or zero delta-V).
    /// </summary>
    [Fact]
    public void AnImpulseGivenACentreWithoutGm_IsRefusedBeforeTheReArm()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch);
        var elara = new CelestialBody(507);
        Assert.Equal(0.0, elara.GM);
        int id = NextId();
        var spacecraft = new Spacecraft(id, "GM" + -id, 1000.0, new KeplerianElements(7000e3, 0.01, 0.5, 0.0, 0.0, 0.0, earth, Epoch, Frame.ICRF));
        var tank = spacecraft.AddFuelTank(new FuelTank("tank", 1000.0, 1000.0));
        spacecraft.AddEngine(new Engine("engine", 300.0, 10.0, tank));
        var window = new Window(Epoch, Epoch.AddHours(2.0));
        var options = new PropagationOptions
        {
            OutputStep = TimeSpan.FromSeconds(60.0), ThirdBodies = [earth], CovariancePropagation = CovariancePropagationOptions.None
        };

        // A first run with a valid plan, which the refused run must leave as it was
        var valid = new ApogeeHeightManeuver(8000e3, null, Epoch, TimeSpan.Zero, earth);
        spacecraft.SetManeuvers(valid);
        var propagator = new CentralBodyPropagator(window, spacecraft, options);
        propagator.Propagate();
        var executed = spacecraft.ExecutedManeuvers;
        double fuel = spacecraft.GetRemainingFuel();
        var stored = spacecraft.GetEphemeris(Epoch.AddHours(1.0), earth);
        Assert.Single(executed);

        var aboutElara = new ApogeeHeightManeuver(8000e3, null, Epoch, TimeSpan.Zero, elara);
        spacecraft.SetManeuvers(aboutElara);

        var errors = new List<InvalidOperationException>
        {
            Assert.Throws<InvalidOperationException>(() => propagator.Propagate()),
            Assert.Throws<InvalidOperationException>(() => new CentralBodyPropagator(window, spacecraft, options)),
            Assert.Throws<InvalidOperationException>(() => spacecraft.Propagate(window, options))
        };
        foreach (var error in errors)
        {
            _output.WriteLine(error.Message);
            Assert.Contains(nameof(ApogeeHeightManeuver), error.Message);
            Assert.Contains($"{elara.Name} (507)", error.Message);
            Assert.Contains("BODY507_GM", error.Message);
        }

        Assert.True(spacecraft.IsPropagated);
        Assert.Same(executed, spacecraft.ExecutedManeuvers);
        Assert.Equal(fuel, spacecraft.GetRemainingFuel());
        var read = spacecraft.GetEphemeris(Epoch.AddHours(1.0), earth);
        Assert.Equal(stored.Position, read.Position);
        Assert.Equal(stored.Velocity, read.Velocity);
        Assert.DoesNotContain(aboutElara, spacecraft.ExecutedManeuvers);
    }

    /// <summary>
    /// The preview of an impulse takes the state about its centre, as the run does: a centre without a GM, the one given
    /// or else the observer of the state, throws the observer's error (#863; before, a NaN delta-V for the apogee height,
    /// an unrelated open-orbit error for the perigee height). About the Earth the preview is unchanged.
    /// </summary>
    [Fact]
    public void ComputeDeltaV_AboutACentreWithoutGm_Throws()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch);
        var l1 = CelestialItem.Create(391);
        var leo = new KeplerianElements(7000e3, 0.01, 0.5, 0.0, 0.0, 0.0, earth, Epoch, Frame.ICRF).ToStateVector();

        AssertGravitationalParameterError(l1, "ApogeeHeightManeuver given L1",
            () => new ApogeeHeightManeuver(1e8, maneuverCenter: l1).ComputeDeltaV(leo));
        AssertGravitationalParameterError(l1, "ApogeeHeightManeuver of a state about L1",
            () => new ApogeeHeightManeuver(1e8).ComputeDeltaV(State(l1)));
        AssertGravitationalParameterError(l1, "PerigeeHeightManeuver of a state about L1",
            () => new PerigeeHeightManeuver(1e7).ComputeDeltaV(State(l1)));

        var deltaV = new ApogeeHeightManeuver(8000e3, maneuverCenter: earth).ComputeDeltaV(leo);
        Assert.True(double.IsFinite(deltaV.Magnitude()) && deltaV.Magnitude() > 0.0);
    }

    // An attitude computes its orientation from the state about its centre and reads no GM of it: given L1 as its centre,
    // it is not refused by the maneuver checks (C4 covers the impulses, whose delta-V the defect gave as NaN or zero)
    [Fact]
    public void AnAttitudeGivenACentreWithoutGm_IsAccepted()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch);
        int id = NextId();
        var spacecraft = new Spacecraft(id, "GM" + -id, 1000.0, new KeplerianElements(7000e3, 0.01, 0.5, 0.0, 0.0, 0.0, earth, Epoch, Frame.ICRF));
        spacecraft.SetManeuvers(new ProgradeAttitude(Epoch, TimeSpan.Zero, CelestialItem.Create(391)));
        var options = new PropagationOptions { CovariancePropagation = CovariancePropagationOptions.None };
        _ = new CentralBodyPropagator(new Window(Epoch, Epoch.AddMinutes(10.0)), spacecraft, options);
    }
}
