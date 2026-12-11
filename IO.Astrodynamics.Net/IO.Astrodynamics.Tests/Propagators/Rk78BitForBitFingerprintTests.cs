// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.Tests.CCSDS.CDM;
using IO.Astrodynamics.Tests.SSA;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Matrix = IO.Astrodynamics.Math.Matrix;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Tests.Propagators;

/// <summary>
/// The fingerprints of RK7(8) runs, bit for bit: a SHA-256 of the bits of every output state, every accepted step, every
/// step the integrator computed (accepted, rejected or cut at a contact), every executed maneuver, the attitude record, the
/// reads of the solution at epochs off the output grid (state, Φ, Ψ, P), and the results of a conjunction analysis.
/// </summary>
/// <remarks>
/// <para>
/// The proof of the changes of the RK7(8) performance work that leave every result unchanged (lot 1 of #956): the hashes
/// were captured on main (7d42418) and hold for every commit of that lot. A change that moves results on purpose (lot 2)
/// recaptures them and states it.
/// </para>
/// <para>
/// With the environment variable <c>IO_ASTRODYNAMICS_FINGERPRINT_DUMP</c> set to a directory, each scenario writes there
/// every value it hashes, as text (the hexadecimal bits beside the value), so that two runs can be compared line by line.
/// The hashes are those of Linux x64, where the CI runs the Validation category: the C runtime's libm differs in the last
/// place between platforms, and between versions of it, so a scenario may hold the hash of main on the CI runner and on
/// another Linux machine.
/// </para>
/// </remarks>
[Trait("Category", "Validation")]
public class Rk78BitForBitFingerprintTests : IClassFixture<CdmPropagatedCovarianceCase>
{
    private static readonly TimeSystem.Time LeoEpoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private static readonly TimeSystem.Time SsoEpoch = new(2025, 6, 1, 10, 30, 0, TimeScale.UTC);
    private const string Egm2008 = "Data/SolarSystem/EGM2008_to70_TideFree";

    // The hashes of main 7d42418 on Linux x64: the CI runner (ubuntu-26.04) and the development container (glibc 2.39),
    // which differ for one scenario only, whose step control meets a last-place difference of the C runtime's libm
    // (one step attempt fewer on the runner)
    private static readonly Dictionary<string, string[]> Expected = new()
    {
        ["leo-1e-11"] = new[] { "50D25EB600722169EF6857C5078F983BCEE7ED25365ADB0BA649CF602963FB07" },
        ["leo-1e-9"] = new[] { "FE8FCBDB3D43BFFF5652F0C01CCDA2606C4FC1291E05DC239495FF68F02289DB" },
        ["leo-fixed-step"] = new[] { "0787C4B8A2122D0BDC18B6C9D9D525EFBBFC7CA7823B76050DCD6C62CD88256C" },
        ["sso-1e-11"] = new[] { "3985970C12E7A0148547D7674AF35E3EC0444B69F53336E16200CA80C5FE3463" },
        ["geo-ten-bodies-1e-11"] = new[] { "BE921EDC1D9D94C61382BD808F10EE4C2EA9C51A4A7763D1449B139B6EB8A382" },
        ["leo-drag-srp-1e-11"] = new[] { "451BD540BD4146FBA5AB3CB62FD98D07528031E600E5EB60BFE02EF5D4A6F892" },
        ["leo-drag-srp-1e-9"] = new[] { "46C2D54145A3B646E0DAEAF4D4F88D17F5DB28FC59284FBA32E5D5AAD2FB2E59" },
        ["ssb-near-the-earth-srp"] = new[] { "D1A323EDAF6DF5C1E3DDE86D10FDE500BBD1229B553569D6C628C9A760DECFF6" },
        ["maneuvers"] = new[] { "C1A8CD482661913EF9F8CEE77934AD3E45E7EDCD14E4EFBBAA2A7CF0D08AC507" },
        ["covariance-step-control-nrlmsise"] = new[]
        {
            "9174FA34FCEB6058DEA5DA957C1C99F46882363B27A0134646AC191A95A93E57",
            "6A8F3480A1804DEDDBA84DD64989518CAA34FB2327318D2ED6E7ED4A1919F4C3"
        },
        ["velocity-verlet-drag-srp"] = new[] { "11B09169F3C0B65B5A342EE030EE1822F7F8E1ED44343764430028D009016AD8" },
        ["moon-central-body"] = new[] { "021B932D21678BD973ACBF4324621DA6CF2B6B765F7AE73A85AE1F120D5D407E" },
        ["degree-70-polar"] = new[] { "129BA9F7C2390AD19250EF19A5A4E2C254236DB89343BB849EDA02290EF77125" },
        ["degree-70-field-at-the-pole"] = new[] { "3D9829611200664A7AB32C1E001E6CE12BF60E2BA337259504A9DCDED813B8B9" },
        ["conjunction-covariance-nonlinearity-avoidance"] = new[] { "6B5AAA4033B734A6DD2173D7D34A35819B153F5648A0D6C8F8CE46086CA58AB0" },
    };

    private readonly CdmPropagatedCovarianceCase _conjunction;
    private readonly ITestOutputHelper _output;

    public Rk78BitForBitFingerprintTests(CdmPropagatedCovarianceCase conjunction, ITestOutputHelper output)
    {
        TestKernels.EnsureSolarSystem();
        _conjunction = conjunction;
        _output = output;
    }

    public static IEnumerable<object[]> Scenarios => Expected.Keys.Select(k => new object[] { k });

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void TheRunIsBitForBitThatOfMain(string scenario)
    {
        // Arrange
        var fingerprint = new BitFingerprint(Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_FINGERPRINT_DUMP") != null);

        // Act
        Run(scenario, fingerprint);

        // Assert
        string hash = fingerprint.Hash();
        _output.WriteLine($"{scenario}: {hash} ({fingerprint.Count} values)");
        fingerprint.WriteDump(scenario);
        Assert.Contains(hash, Expected[scenario]);
    }

    private void Run(string scenario, BitFingerprint f)
    {
        switch (scenario)
        {
            case "leo-1e-11": Leo(f, 1e-11, false); break;
            case "leo-1e-9": Leo(f, 1e-9, false); break;
            case "leo-fixed-step": Leo(f, 1e-11, true); break;
            case "sso-1e-11": Sso(f); break;
            case "geo-ten-bodies-1e-11": Geo(f); break;
            case "leo-drag-srp-1e-11": LeoDragSrp(f, 1e-11); break;
            case "leo-drag-srp-1e-9": LeoDragSrp(f, 1e-9); break;
            case "ssb-near-the-earth-srp": SsbNearTheEarth(f); break;
            case "maneuvers": Maneuvers(f); break;
            case "covariance-step-control-nrlmsise": CovarianceStepControl(f); break;
            case "velocity-verlet-drag-srp": VelocityVerlet(f); break;
            case "moon-central-body": MoonCentralBody(f); break;
            case "degree-70-polar": Degree70Polar(f); break;
            case "degree-70-field-at-the-pole": Degree70FieldAtThePole(f); break;
            case "conjunction-covariance-nonlinearity-avoidance": Conjunction(f); break;
            default: throw new ArgumentOutOfRangeException(nameof(scenario));
        }
    }

    // RK7(8) at a tolerance, steps from 1 ms to 300 s, or a fixed step of 30 s
    private static PropagationOptions Options(double tolerance, IReadOnlyList<CelestialItem> thirdBodies,
        TimeSpan outputStep, bool drag = false, bool srp = false, bool fixedStep = false,
        CovariancePropagationOptions covariance = null) => new()
    {
        Integrator = fixedStep
            ? new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(30.0) }
            : new RK78IntegratorOptions
            {
                AbsoluteTolerance = tolerance, RelativeTolerance = tolerance, InitialStep = TimeSpan.FromSeconds(60.0),
                MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
            },
        OutputStep = outputStep,
        ThirdBodies = thirdBodies,
        AtmosphericDrag = drag,
        SolarRadiationPressure = srp,
        CovariancePropagation = covariance ?? CovariancePropagationOptions.None
    };

    // The four scenarios of RK78Benchmarks
    private static void Leo(BitFingerprint f, double tolerance, bool fixedStep)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 10));
        var orbit = new StateVector(new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), earth, LeoEpoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1001, "FP_LEO", 100.0, orbit, 10000.0, new Clock("FP_LEO_CLK", 256));
        var window = new Window(LeoEpoch, orbit.Period());
        RunAndRecord(f, window, spacecraft, Options(tolerance,
            new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(10.0),
            fixedStep: fixedStep));
    }

    private static void Sso(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, SsoEpoch,
            new GeopotentialModelParameters(Egm2008, 10));
        var elements = new KeplerianElements(7078137.0, 0.001, 98.186 * System.Math.PI / 180.0,
            75.0 * System.Math.PI / 180.0, 90.0 * System.Math.PI / 180.0, 0.0, earth, SsoEpoch, Frames.Frame.ICRF);
        var orbit = elements.ToStateVector();
        var spacecraft = new Spacecraft(-1002, "FP_SSO", 100.0, orbit, 1000.0, new Clock("FP_SSO_CLK", 256));
        RunAndRecord(f, new Window(SsoEpoch, elements.Period()), spacecraft, Options(1e-11,
            new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(10.0)));
    }

    private static void Geo(BitFingerprint f)
    {
        var tle = new Tle("INTELSAT 901",
            "1 26824U 01024A   26040.43262683 -.00000207  00000-0  00000+0 0  9994",
            "2 26824   0.9230  86.6125 0002726 324.4840  12.2632  0.98820941 21659");
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, tle.Epoch,
            new GeopotentialModelParameters(Egm2008, 10));
        var icrf = tle.ToStateVector().ToFrame(Frames.Frame.ICRF).ToStateVector();
        var orbit = new StateVector(icrf.Position, icrf.Velocity, earth, icrf.Epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1003, "FP_GEO", 3000.0, orbit, 5000.0, new Clock("FP_GEO_CLK", 256),
            sectionalArea: 50.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(tle.Epoch, orbit.Period()), spacecraft, Options(1e-11,
            new CelestialItem[]
            {
                PlanetsAndMoons.MoonBody, Stars.SunBody, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
                Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
                Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter, Barycenters.PlutoBarycenter
            }, TimeSpan.FromSeconds(60.0)));
    }

    private static void LeoDragSrp(BitFingerprint f, double tolerance)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 10), new EarthStandardAtmosphere());
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, v0, 0.0), earth, LeoEpoch,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1004, "FP_LEO_FULL", 100.0, orbit, 10000.0, new Clock("FP_LEO_FULL_CLK", 256),
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(LeoEpoch, orbit.Period()), spacecraft, Options(tolerance,
            new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(10.0),
            drag: true, srp: true));
    }

    // SSB mode about the Earth (the TDB time argument), with SRP and its shadow contacts
    private static void SsbNearTheEarth(BitFingerprint f)
    {
        var ssb = Barycenters.SolarSystemBarycenter;
        var earthState = PlanetsAndMoons.EarthBody.GetEphemeris(LeoEpoch, ssb, Frames.Frame.ICRF, Aberration.None);
        double r0 = 7000000.0;
        double v0 = System.Math.Sqrt(PlanetsAndMoons.EarthBody.GM / r0);
        var orbit = new StateVector(earthState.Position + new Vector3(r0, 0.0, 0.0),
            earthState.Velocity + new Vector3(0.0, v0, 0.0), ssb, LeoEpoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1103, "FP_SSB", 100.0, orbit, 10000.0, new Clock("FP_SSB_CLK", 256),
            sectionalArea: 10.0, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddSeconds(6000.0)), spacecraft, Options(1e-11,
            new CelestialItem[]
                { Stars.SunBody, PlanetsAndMoons.EarthBody, PlanetsAndMoons.MoonBody, Barycenters.JupiterBarycenter },
            TimeSpan.FromSeconds(30.0), srp: true));
    }

    // Impulses and attitudes in one run: the event bisection, the restart after an impulse, the gates, the attitude
    // timeline and the stored states across an impulse
    private static void Maneuvers(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 10), new EarthStandardAtmosphere());
        var orbit = new KeplerianElements(6778137.0, 0.002, 0.9, 0.3, 1.1, 0.2, earth, LeoEpoch, Frames.Frame.ICRF)
            .ToStateVector();
        var spacecraft = new Spacecraft(-1201, "FP_MAN", 1000.0, orbit, 3000.0, new Clock("FP_MAN_CLK", 65536),
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        var tank = new FuelTank("ft", 1000.0, 1000.0);
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("eng", 300.0, 10.0, tank);
        spacecraft.AddEngine(engine);
        var minimum = new TimeSystem.Time(DateTime.MinValue, TimeScale.TDB);
        spacecraft.SetManeuvers(
            new ProgradeAttitude(LeoEpoch.AddSeconds(600.0), TimeSpan.FromSeconds(300.0), earth),
            new ApogeeHeightManeuver(7178137.0, engine, minimum, TimeSpan.FromSeconds(120.0), earth),
            new NadirAttitude(minimum, TimeSpan.FromSeconds(200.0), earth),
            new PerigeeHeightManeuver(6978137.0, engine, minimum, TimeSpan.Zero, earth));
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddHours(4.0)), spacecraft, Options(1e-11,
            new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(30.0),
            drag: true, srp: true));
    }

    // Φ, Ψ and P in the step control, NRLMSISE-00 drag, SRP, degree 20, a near-polar orbit
    private static void CovarianceStepControl(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 20), new Nrlmsise00Model(SpaceWeather.Nominal));
        double r0 = 6750000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var covariance = Matrix.Diagonal(100.0, 100.0, 100.0, 0.01, 0.01, 0.01);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, 0.01 * v0, v0), earth, LeoEpoch,
            Frames.Frame.ICRF, covariance);
        var spacecraft = new Spacecraft(-1101, "FP_COV", 100.0, orbit, 10000.0, new Clock("FP_COV_CLK", 256),
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddSeconds(6000.0)), spacecraft, Options(1e-11,
            new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(30.0),
            drag: true, srp: true,
            covariance: new CovariancePropagationOptions
            {
                Mode = CovariancePropagationMode.Covariance, IncludeInStepControl = true,
                ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.2, reflectivityCoefficientSigma: 0.1)
            }));
    }

    private static void VelocityVerlet(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 20), new EarthStandardAtmosphere());
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, 0.5 * v0, 0.866 * v0), earth, LeoEpoch,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1102, "FP_VV", 100.0, orbit, 10000.0, new Clock("FP_VV_CLK", 256),
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddSeconds(6000.0)), spacecraft, new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(2.0) },
            OutputStep = TimeSpan.FromSeconds(30.0),
            ThirdBodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody },
            AtmosphericDrag = true, SolarRadiationPressure = true,
            CovariancePropagation = CovariancePropagationOptions.None
        });
    }

    // A low lunar orbit: the Moon the central body, the Earth and the Sun third bodies, SRP shadowed by the Moon
    private static void MoonCentralBody(BitFingerprint f)
    {
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frames.Frame.ICRF, LeoEpoch);
        var orbit = new KeplerianElements(1937400.0, 0.01, 1.2, 0.4, 0.7, 0.1, moon, LeoEpoch, Frames.Frame.ICRF)
            .ToStateVector();
        var spacecraft = new Spacecraft(-1301, "FP_MOON", 500.0, orbit, 1000.0, new Clock("FP_MOON_CLK", 256),
            sectionalArea: 4.0, solarRadiationCoefficient: 1.3);
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddHours(4.0)), spacecraft, Options(1e-11,
            new CelestialItem[] { moon, PlanetsAndMoons.EarthBody, Stars.SunBody }, TimeSpan.FromSeconds(60.0),
            srp: true));
    }

    // Degree 70 on a polar orbit: the Legendre recursion near the pole at every pass
    private static void Degree70Polar(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 70));
        var elements = new KeplerianElements(7000000.0, 0.001, System.Math.PI / 2.0, 0.2, 0.0, 0.0, earth, LeoEpoch,
            Frames.Frame.ICRF);
        var orbit = elements.ToStateVector();
        var spacecraft = new Spacecraft(-1401, "FP_D70", 100.0, orbit, 1000.0, new Clock("FP_D70_CLK", 256));
        RunAndRecord(f, new Window(LeoEpoch, elements.Period()), spacecraft, Options(1e-11,
            new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, TimeSpan.FromSeconds(60.0)));
    }

    // The field of degree 70 at and near the pole (the near-pole branch of the Legendre recursion), on the axis, at the
    // equator and at generic latitudes, in the body-fixed frame
    private static void Degree70FieldAtThePole(BitFingerprint f)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(Egm2008, 70));
        var fixedFrame = earth.Frame;
        const double radius = 7000000.0;
        double[] latitudes =
        {
            System.Math.PI / 2.0, -System.Math.PI / 2.0, System.Math.PI / 2.0 - 1e-16, System.Math.PI / 2.0 - 1e-15,
            System.Math.PI / 2.0 - 5e-16, -System.Math.PI / 2.0 + 2e-15, 1.2, -0.3, 0.0, 1e-9
        };
        foreach (double latitude in latitudes)
        {
            foreach (double longitude in new[] { 0.0, 1.0, -2.5 })
            {
                var position = new Vector3(radius * System.Math.Cos(latitude) * System.Math.Cos(longitude),
                    radius * System.Math.Cos(latitude) * System.Math.Sin(longitude), radius * System.Math.Sin(latitude));
                f.Add("field", earth.EvaluateGravitationalAcceleration(new StateVector(position, Vector3.Zero, earth,
                    LeoEpoch, fixedFrame)));
            }
        }

        f.Add("axis", earth.EvaluateGravitationalAcceleration(new StateVector(new Vector3(0.0, 0.0, radius),
            Vector3.Zero, earth, LeoEpoch, fixedFrame)));

        // In an inertial frame: the rotations of the field
        f.Add("inertial", earth.EvaluateGravitationalAcceleration(new StateVector(new Vector3(3e6, -4e6, 5e6),
            Vector3.Zero, earth, LeoEpoch, Frames.Frame.ICRF)));
    }

    // The conjunction analysis with the covariance propagated by the replay of the variational equations, the
    // non-linearity index and the avoidance options, NRLMSISE-00 drag and SRP (the case of CdmPropagatedCovarianceTests)
    private void Conjunction(BitFingerprint f)
    {
        var protectedCraft = ConjunctionCovarianceCase.NewSpacecraft(-6501, _conjunction.PointMassProtectedStart);
        var secondaryCraft = ConjunctionCovarianceCase.NewSpacecraft(-6502, _conjunction.PointMassSecondaryStart);
        _conjunction.Propagate(protectedCraft, pointMass: true);
        _conjunction.Propagate(secondaryCraft, pointMass: true);
        var encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft,
            CdmPropagatedCovarianceCase.AnalysisWindow,
            new ConjunctionAnalysisOptions
                { CovariancePropagation = CdmPropagatedCovarianceCase.Options, ComputeNonlinearityIndex = true });
        Add(f, "encounter", encounter);

        var study = ConjunctionAssessment.EvaluateAvoidance(encounter, new AvoidanceSearchOptions
        {
            LeadTimes = new[] { TimeSpan.FromMinutes(20.0) },
            DeltaVMagnitudesMetersPerSecond = new[] { 0.1 },
            MaxReturnedOptions = 6,
            PcThreshold = 1e-9
        });
        f.Add("options", study.Options.Count);
        f.Add("skipped", study.Skipped.Count);
        foreach (var option in study.Options)
        {
            f.Add("burn", option.BurnEpoch);
            f.Add("dv", option.DeltaVInertial);
            f.Add("fuel", option.FuelCostEstimateKilograms);
            f.Add("score", option.RankingScore);
            Add(f, "option", option.PostManeuverEncounter);
        }
    }

    private static void Add(BitFingerprint f, string label, EncounterCase encounter)
    {
        var state = encounter.EncounterState;
        f.Add(label + ".tca", state.Epoch);
        f.Add(label + ".miss", state.MissDistanceMeters);
        f.Add(label + ".protected", encounter.ProtectedState);
        f.Add(label + ".secondary", encounter.SecondaryState);
        f.Add(label + ".combined", state.CombinedCovarianceRtn);
        f.Add(label + ".pc", encounter.CollisionRisk.ProbabilityOfCollision ?? double.NaN);
        f.Add(label + ".nli", state.ProtectedCovariance.NonlinearityIndex ?? double.NaN);
        f.Add(label + ".nli2", state.SecondaryCovariance.NonlinearityIndex ?? double.NaN);
        f.Add(label + ".flags", (long)state.QualityFlags);
    }

    // The run, its steps, its outputs, its maneuvers, its attitude record and its reads off the output grid
    private static void RunAndRecord(BitFingerprint f, Window window, Spacecraft spacecraft, PropagationOptions options)
    {
        var propagator = new CentralBodyPropagator(window, spacecraft, options);
        if (propagator.Integrator is RK78Integrator rk78)
        {
            rk78.StepAttemptObserver = (baseEpoch, t, h, err) =>
            {
                f.Add("attempt.base", baseEpoch);
                f.Add("attempt.t", t);
                f.Add("attempt.h", h);
                f.Add("attempt.err", err);
            };
        }

        var solution = propagator.Propagate();

        foreach (var segment in solution.Segments)
        {
            f.Add("segment", segment.BaseEpoch);
            foreach (var step in segment.Steps)
            {
                f.Add("step.t", step.CumulativeTime);
                f.Add("step.h", step.StepSizeSeconds);
                f.Add("step.r0", step.StartPosition);
                f.Add("step.v0", step.StartVelocity);
                f.Add("step.r1", step.EndPosition);
                f.Add("step.v1", step.EndVelocity);
                f.Add("step.a0", step.StartAcceleration);
                f.Add("step.a1", step.EndAcceleration);
            }
        }

        foreach (var state in solution.StateVectors)
        {
            f.Add("output", state);
        }

        foreach (var maneuver in solution.Maneuvers)
        {
            f.Add("maneuver.epoch", maneuver.Epoch);
            f.Add("maneuver.dv", maneuver.DeltaV);
            f.Add("maneuver.fuel", maneuver.FuelBurned);
            f.Add("maneuver.mass", maneuver.MassAfter);
            f.Add("maneuver.thrust", maneuver.ThrustWindow.StartDate);
            f.Add("maneuver.thrust", maneuver.ThrustWindow.EndDate);
        }

        if (spacecraft.Frame is SpacecraftFrame frame)
        {
            foreach (var orientation in frame.GetStateOrientationsToIcrf())
            {
                f.Add("attitude.epoch", orientation.Epoch);
                f.Add("attitude.w", orientation.Rotation.W);
                f.Add("attitude.v", orientation.Rotation.VectorPart);
                f.Add("attitude.omega", orientation.AngularVelocity);
            }
        }

        // The reads off the output grid: several per step, a step boundary, and the variational values
        bool variational = solution.CovariancePropagation.Mode != CovariancePropagationMode.None;
        var start = solution.Window.StartDate;
        double length = solution.Window.Length.TotalSeconds;
        for (int i = 1; i < 40; i++)
        {
            var epoch = start.AddSeconds(length * i / 40.0 + 0.37);
            if (epoch > solution.Window.EndDate) break;
            f.Add("read", solution.GetStateVector(epoch));
            if (variational)
            {
                f.Add("read.phi", solution.GetStateTransitionMatrix(epoch));
                f.Add("read.psi", solution.GetParameterSensitivity(epoch));
                f.Add("read.p", solution.GetCovariance(epoch));
            }
        }

        var boundary = solution.Segments[0].Steps[^1];
        f.Add("read.boundary", solution.GetStateVector(
            solution.Segments[0].BaseEpoch.AddSeconds(boundary.CumulativeTime + boundary.StepSizeSeconds / 2.0)));
    }

    /// <summary>A SHA-256 of the bits of the values added, in order, and their text when dumped.</summary>
    private sealed class BitFingerprint
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private readonly StringBuilder _dump;
        private readonly byte[] _buffer = new byte[8];

        internal BitFingerprint(bool dump)
        {
            _dump = dump ? new StringBuilder() : null;
        }

        internal long Count { get; private set; }

        internal void Add(string label, long value)
        {
            BitConverter.TryWriteBytes(_buffer, value);
            _hash.AppendData(_buffer);
            Count++;
            _dump?.Append(label).Append(' ').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        internal void Add(string label, double value)
        {
            long bits = BitConverter.DoubleToInt64Bits(value);
            BitConverter.TryWriteBytes(_buffer, bits);
            _hash.AppendData(_buffer);
            Count++;
            _dump?.Append(label).Append(' ').Append(bits.ToString("X16", CultureInfo.InvariantCulture)).Append(' ')
                .Append(value.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        }

        internal void Add(string label, in TimeSystem.Time time)
        {
            Add(label + ".ticks", time.DateTime.Ticks);
            Add(label + ".scale", (long)time.Scale);
        }

        internal void Add(string label, in Vector3 vector)
        {
            Add(label + ".x", vector.X);
            Add(label + ".y", vector.Y);
            Add(label + ".z", vector.Z);
        }

        internal void Add(string label, Matrix matrix)
        {
            for (int i = 0; i < matrix.Rows; i++)
            {
                for (int j = 0; j < matrix.Columns; j++)
                {
                    Add(label, matrix[i, j]);
                }
            }
        }

        internal void Add(string label, StateVector state)
        {
            Add(label + ".epoch", state.Epoch);
            Add(label + ".r", state.Position);
            Add(label + ".v", state.Velocity);
            if (state.Covariance is { } covariance)
            {
                Add(label + ".cov", covariance);
            }
        }

        internal string Hash() => Convert.ToHexString(_hash.GetCurrentHash());

        internal void WriteDump(string scenario)
        {
            var directory = Environment.GetEnvironmentVariable("IO_ASTRODYNAMICS_FINGERPRINT_DUMP");
            if (_dump == null || string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, scenario + ".txt"), _dump.ToString());
        }
    }
}
