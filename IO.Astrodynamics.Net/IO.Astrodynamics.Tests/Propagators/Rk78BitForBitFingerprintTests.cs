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
/// The fingerprints of RK7(8) runs, bit for bit: a SHA-256 of the bits of the state at every epoch of the former output
/// grid (<see cref="FormerOutputGrid"/>: since PR 3 of #955 a propagation computes no output, and the fingerprint reads the
/// solution where the outputs it was captured from were), every accepted step, every step the integrator computed
/// (accepted, rejected or cut at a contact), every executed maneuver, the nodes of the CK at the former output step, the
/// reads of the solution at epochs off that grid (state, Φ, Ψ, P), and the results of a conjunction analysis.
/// </summary>
/// <remarks>
/// <para>
/// The proof of the changes of the RK7(8) performance work that leave every result unchanged (lot 1 of #956): the hashes
/// were captured on main (7d42418) and held for every commit of that lot. A change that moves results on purpose
/// recaptures them and states it: lot 2 of #956 (the geopotential's (Re/r)^n by a running product applied once per
/// degree, the third body's (1 + q)^(3/2) as (1 + q)·√(1 + q)) moved the outputs of 8 scenarios by 1.2e-7 m at most
/// (degree 70), the GEO, lunar, SSB, maneuver, fixed-step and Velocity-Verlet outputs by 0 m and their steps or
/// velocities in the last bits, the covariance scenario by 3.8e-8 m with 123 steps instead of 116 (Φ in its step
/// control), the conjunction not at all.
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

    // The hashes of lot 2 of #956 on Linux x64 (lot 1 kept those of main 7d42418 on the CI runner and the development
    // container; the covariance scenario holds one hash per machine, its step control meeting a last-place difference of
    // the C runtime's libm). #961 (recaptured, an intended change): every read inside an RK7(8) step is the continuous
    // extension of the step, where it was a shortened step; the steps, their ends, the covariances, the activations and
    // the maneuvers bit for bit, the two scenarios without such a read (Velocity-Verlet, the field at the pole) unchanged,
    // compared value by value with main 9683725 on Linux x64, 2026-12-12: the reads and outputs within 1.6e-7 m at
    // 1e-11 (LEO, SSO, GEO, the Moon, degree 70, drag and SRP), 2.7e-5 m at 1e-9 (LEO; 5.2e-7 m with drag and SRP),
    // 4.6e-5 m in SSB mode (the rounding of the heliocentric state), the attitude rates of the maneuvers within 4.8e-15
    // rad/s, the encounter's miss 4.1e-8 m and Pc 1.5e-15, the options' miss 5.3e-8 m and Pc 9.6e-16. #970 (recaptured,
    // an intended change): Φ, Ψ, Q and P read inside an RK7(8) step are the continuous extension of the variational
    // equations of the step, where they were a shortened step; the runs, the states, the steps and the values at step ends
    // bit for bit, so only the two scenarios that read a covariance inside a step move, compared value by value with main
    // 9a1e4bd on Linux x64, 2026-12-14: covariance-step-control-nrlmsise its reads of Φ by 4.3e-10 relative, of Ψ by
    // 2.3e-11, of P by 3.3e-11 and its output covariances by 2.9e-8 (3.7e-8 m²); the conjunction its covariances at TCA by
    // 4.0e-13 relative, its Pc by 1.0e-14 and its options' Pc by 7.4e-14, the TCAs and the misses unchanged. The
    // covariance scenario holds the hash of the development container and that of the CI runner (run 49337105053).
    // #980 (recaptured, an intended change, design PR #986, D1 (d), decided by S. Guillet, 2026-12-15): a read within a
    // tick before the end of the run, where the end of the UTC window of these scenarios lands, is the instant from the
    // stored end of the last step, where it was the continuous extension of the step; the runs, the steps and every other
    // read bit for bit, so only the reads at the window end move, compared value by value with main ef3ba7e on Linux x64,
    // 2026-12-15: leo-1e-11 one value by 1.5e-11 m, leo-drag-srp-1e-11 three by 5.8e-11 m and 2.8e-14 m/s at most,
    // leo-drag-srp-1e-9 two by 1.5e-11 m, degree-70-polar three by 1.8e-11 m and 1.4e-14 m/s at most (an ulp or two of
    // each), covariance-step-control-nrlmsise 33 terms of its output covariance at the end by 1.3e-10 of the term at
    // most; the other ten scenarios unchanged; the covariance scenario's hash of the CI runner from run 49495055912
    private static readonly Dictionary<string, string[]> Expected = new()
    {
        ["leo-1e-11"] = new[] { "C95492480F5D789694528076310204D7C930E41E4623C791388DB52A8C62E397" },
        ["leo-1e-9"] = new[] { "72531565C648E85F59468B6250F12D826185398D26327314A4685B863C72463E" },
        ["leo-fixed-step"] = new[] { "2B5336B5D65FC7EF80185154B71A676199444D635B2DD3631677FA73E3EB5879" },
        ["sso-1e-11"] = new[] { "9BEF8F9D9D68515748B4C9700C8C44EB2EF294F9BC14765CC978556320DC0360" },
        ["geo-ten-bodies-1e-11"] = new[] { "248374AA811A81F77B086CB1761AE43466B377156805084460D1B7E6C8FD3120" },
        ["leo-drag-srp-1e-11"] = new[] { "980AF53DB28E7CFBFFC7D13C404A80A05E2F4CA1D2C7BC3AA6F634B47BFD0A92" },
        ["leo-drag-srp-1e-9"] = new[] { "F46E19C11CDE6B8DF533B201C0389DDB99AD6736D18133B59E681B45CE61D2E0" },
        ["ssb-near-the-earth-srp"] = new[] { "5873E6A7280DD04A2159E3D54078F84A89EC7283B8FFC9492D0056C6EF2387D1" },
        // #955, C9: the angular velocity of the CK nodes of its two laws, the central difference of the law over ±0.5 s,
        // where the record carried the rate of its interpolation (922 rates of 11354 values); the epochs and the rotations
        // of the nodes, the steps, the outputs and the maneuvers bit for bit (compared line by line with a17d9b1). #955, C10:
        // the CK nodes inside the intervals of the two laws on the grid of the window, uniform in TDB, where the record grid
        // was uniform in TT (455 of 928 node epochs 1 to 30 ticks apart over the 4 h, their rotations the law there, at
        // most 4.2e-8 rad from the former ones); the activations, the states, the steps and the maneuvers bit for bit
        // (compared value by value with 210e9d5)
        ["maneuvers"] = new[] { "B8DC4BD598CCCBF14AE8A657F65E96C98119367167CE7B5A9E728401F4A7B2EA" },
        ["covariance-step-control-nrlmsise"] = new[]
        {
            "0E02D318E88565FBD9705D59949E6A9F99465BD65F73A7D1ADE6EC6B64010992",
            "1BC3B0919090BFCEAF8D76834BE61401C1429EEFF652F4D88B958983C6BE0BB3"
        },
        ["velocity-verlet-drag-srp"] = new[] { "C2D39856C224BA37E58099484AA6CDC54DC7993D371D205CD64E3F63E461121F" },
        ["moon-central-body"] = new[] { "D95FF93A3A67366A06C5E21AF3056FD8CBD5372339E5BC87F27409A7ED5BED60" },
        ["degree-70-polar"] = new[] { "114F9CC05B66B214233ACAE23E7E7EBF261288E00E4B4D09BFA7F802D5C992BC" },
        ["degree-70-field-at-the-pole"] = new[] { "E179E842BAB4425F6D0946C76CE33C6F2AB812C723CC7404747AD329C743500F" },
        // #955 (recaptured, an intended change): the ILocalizable analysis reads the spacecraft's solution instead of its
        // output states, the encounter moved at the rounding level (miss 5.2e-10 m, Pc 3.1e-13 relative; the avoidance
        // option's miss 5.4e-9 m, Pc 4.9e-11 relative; Linux x64, 2026-12-11)
        // #1137 (recaptured, an intended change, decided by S. Guillet, 2027-01-01): the probability is the expected number
        // of collisions, where it was the 2D Pc: the seven probabilities alone move (by 2e-6 to 1e-5 relative), the 954
        // other values bit for bit those of main (94a340f6), compared value by value on Linux x64, 2027-01-01. The hash of
        // the development container (glibc 2.39), then that of the CI runner (Ubuntu 26.04, run 53207477469)
        // #1144 (recaptured, an intended change): the integral of the probability reads its terms in another order; the seven
        // probabilities alone move, by 1.7e-11 relative at most, the 954 other values bit for bit those of main (64daffce),
        // compared value by value on Linux x64, 2027-01-02
        ["conjunction-covariance-nonlinearity-avoidance"] = new[]
        {
            "D5780F17D925588BD7C7F1E5F391DD6D5ABA4A7EF6CEE90E0E6CDDA11AA1F7C8",
            "E46BDD9E2205607B853297FF6D6291309472CFBCDF7E83B06F5FB990BF0A1E74"
        },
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
    public void TheRunIsItsFingerprint_BitForBit(string scenario)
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

    // The settings of a run and the output step of 11.x its fingerprint was captured at: the states and the CK nodes of the
    // fingerprint are read at the epochs of that grid (FormerOutputGrid, AttitudeNodes(window, step)) since PR 3 of #955
    // removed the output states
    private sealed record RunSettings(PropagationOptions Options, TimeSpan OutputStep);

    // RK7(8) at a tolerance, steps from 1 ms to 300 s, or a fixed step of 30 s
    private static RunSettings Options(double tolerance, IReadOnlyList<CelestialItem> thirdBodies,
        TimeSpan outputStep, bool drag = false, bool srp = false, bool fixedStep = false,
        CovariancePropagationOptions covariance = null) => new(new PropagationOptions
    {
        Integrator = fixedStep
            ? new RK78IntegratorOptions { FixedStep = TimeSpan.FromSeconds(30.0) }
            : new RK78IntegratorOptions
            {
                AbsoluteTolerance = tolerance, RelativeTolerance = tolerance, InitialStep = TimeSpan.FromSeconds(60.0),
                MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
            },
        ThirdBodies = thirdBodies,
        AtmosphericDrag = drag,
        SolarRadiationPressure = srp,
        CovariancePropagation = covariance ?? CovariancePropagationOptions.None
    }, outputStep);

    // The four scenarios of RK78Benchmarks
    private static void Leo(BitFingerprint f, double tolerance, bool fixedStep)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, LeoEpoch,
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), new EarthStandardAtmosphere(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
        double v0 = System.Math.Sqrt(TestHelpers.EarthKernelGm.Value / r0);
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
            GeopotentialModelParameters.Egm2008(10).WithoutTides(), new EarthStandardAtmosphere(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(20).WithoutTides(), new Nrlmsise00Model(SpaceWeather.Nominal), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(20).WithoutTides(), new EarthStandardAtmosphere(), gravitationalParameter: TestHelpers.EarthKernelGm);
        double r0 = 6800000.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0), new Vector3(0.0, 0.5 * v0, 0.866 * v0), earth, LeoEpoch,
            Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-1102, "FP_VV", 100.0, orbit, 10000.0, new Clock("FP_VV_CLK", 256),
            sectionalArea: 10.0, dragCoefficient: 2.2, solarRadiationCoefficient: 1.5);
        RunAndRecord(f, new Window(LeoEpoch, LeoEpoch.AddSeconds(6000.0)), spacecraft, new RunSettings(new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(2.0) },
            ThirdBodies = new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody },
            AtmosphericDrag = true, SolarRadiationPressure = true,
            CovariancePropagation = CovariancePropagationOptions.None
        }, TimeSpan.FromSeconds(30.0)));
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
            GeopotentialModelParameters.Egm2008(70).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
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
            GeopotentialModelParameters.Egm2008(70).WithoutTides(), gravitationalParameter: TestHelpers.EarthKernelGm);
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

    // The run, its steps, its states at the former output epochs, its maneuvers, the nodes of its CK at that step and its
    // reads off that grid
    private static void RunAndRecord(BitFingerprint f, Window window, Spacecraft spacecraft, RunSettings settings)
    {
        var propagator = new CentralBodyPropagator(window, spacecraft, settings.Options);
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

        foreach (var state in FormerOutputGrid.States(solution, window, settings.OutputStep))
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
            foreach (var orientation in frame.AttitudeNodes(solution.Window, settings.OutputStep))
            {
                f.Add("attitude.epoch", orientation.Epoch);
                f.Add("attitude.w", orientation.Rotation.W);
                f.Add("attitude.v", orientation.Rotation.VectorPart);
                f.Add("attitude.omega", orientation.Rate);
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
