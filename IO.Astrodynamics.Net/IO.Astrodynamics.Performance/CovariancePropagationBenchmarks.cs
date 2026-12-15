// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using IO.Astrodynamics;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Ssa;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Performance;

/// <summary>Variational equations propagated with the state.</summary>
public enum VariationalMode
{
    /// <summary>The state alone.</summary>
    None,

    /// <summary>Φ and Ψ (<see cref="CovariancePropagationMode.StateTransitionOnly"/>).</summary>
    StateTransitionOnly,

    /// <summary>Φ, Ψ and P (<see cref="CovariancePropagationMode.Covariance"/>), with the coefficient of the case as a
    /// consider parameter.</summary>
    Covariance
}

/// <summary>
/// The cost of the covariance propagation (G1 of the specification of phase 2, feature 1): RK7(8) at 1e-11 over one day
/// on R2 (LEO 400 km, EGM2008 10×10, Sun, Moon, NRLMSISE-00 drag) and R4 (GEO, EGM2008 70×70, Sun, Moon, the barycentres
/// of Mercury to Neptune, SRP), the reference cases of the tests (<c>ReferenceCases</c>), without the variational
/// equations, with the state transition matrix only and with the covariance, each with three loads of reads
/// (<see cref="Reads"/>): the propagation alone, its variational equations included in their modes, then the propagation
/// followed by the states of the solution every hour and every minute, <see cref="PropagationSolution.Sample"/>, with
/// their covariance in covariance mode (#955, C14: before 12.0.0 the run computed them as its outputs,
/// <c>OutputStepSeconds</c>). Informative: no threshold.
/// </summary>
/// <remarks>
/// One cold propagation per iteration, the propagator built outside the measurement. The spacecraft of the reference
/// cases: 100 kg, 10 m², Cd 2.2, Cr 1.5; P0 with σ = 100 m and 0.1 m/s on each axis. The two sampled loads are the
/// variants <c>SampleStepSeconds</c> 3600 and 60 of the reports before the propagation alone was added; the website
/// shows the propagation alone (decided by S. Guillet, 2026-12-13).
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SteadyStateJob(RunStrategy.Monitoring, launchCount: 1, iterationCount: 10)]
public class CovariancePropagationBenchmarks
{
    internal static readonly Time Epoch = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    internal const string GeopotentialModel = "Data/SolarSystem/EGM2008_to70_TideFree";
    internal const double EarthEquatorialRadius = 6378137.0;
    internal const double Tolerance = 1e-11;

    private CelestialBody _earth = null!;
    private CelestialItem[] _bodies = null!;
    private StateVector _initialState = null!;
    private bool _drag;
    private bool _srp;
    private CentralBodyPropagator _propagator = null!;

    [Params("R2", "R4")] public string Case { get; set; } = "R2";

    [Params(VariationalMode.None, VariationalMode.StateTransitionOnly, VariationalMode.Covariance)]
    public VariationalMode Mode { get; set; }

    /// <summary>The reads after the propagation.</summary>
    public enum ReadLoad
    {
        /// <summary>None: the propagation alone, its variational equations included in their modes.</summary>
        None,

        /// <summary>The states every hour over the window, <see cref="PropagationSolution.Sample"/>
        /// (<c>SampleStepSeconds</c> 3600 before).</summary>
        Sample3600s,

        /// <summary>The states every minute over the window, <see cref="PropagationSolution.Sample"/>
        /// (<c>SampleStepSeconds</c> 60 before).</summary>
        Sample60s
    }

    /// <summary>The reads of each measurement after its propagation.</summary>
    [Params(ReadLoad.None, ReadLoad.Sample3600s, ReadLoad.Sample60s)]
    public ReadLoad Reads { get; set; }

    private Window _window;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        var sun = new CelestialBody(Stars.Sun);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, Epoch);
        if (Case == "R2")
        {
            _earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                new GeopotentialModelParameters(GeopotentialModel, 10), new Nrlmsise00Model(SpaceWeather.Nominal));
            _bodies = new CelestialItem[] { _earth, sun, moon };
            _initialState = State(EarthEquatorialRadius + 400.0e3, 0.0005, 51.6, 20.0, 15.0, 0.0, _earth);
            _drag = true;
        }
        else
        {
            _earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                new GeopotentialModelParameters(GeopotentialModel, 70));
            _bodies = new CelestialItem[]
            {
                _earth, sun, moon, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
                Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
                Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter
            };
            _initialState = State(42164137.0, 0.0002, 0.05, 0.0, 30.0, 0.0, _earth);
            _srp = true;
        }

        _initialState = WithCovariance(_initialState);
    }

    [IterationSetup]
    public void IterationSetup()
    {
        var spacecraft = NewSpacecraft(-1101, _initialState);
        var covariancePropagation = Mode == VariationalMode.None
            ? CovariancePropagationOptions.None
            : new CovariancePropagationOptions
            {
                Mode = Mode == VariationalMode.Covariance
                    ? CovariancePropagationMode.Covariance
                    : CovariancePropagationMode.StateTransitionOnly,
                ConsiderParameters = Mode == VariationalMode.Covariance
                    ? _drag ? new ConsiderParameters(dragCoefficientSigma: 0.1) : new ConsiderParameters(reflectivityCoefficientSigma: 0.1)
                    : null
            };
        _window = new Window(Epoch, Epoch.AddDays(1.0));
        _propagator = new CentralBodyPropagator(_window, spacecraft, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = Tolerance, RelativeTolerance = Tolerance },
            ThirdBodies = _bodies,
            AtmosphericDrag = _drag,
            SolarRadiationPressure = _srp,
            CovariancePropagation = covariancePropagation
        });
    }

    /// <summary>
    /// One day in RK7(8) at 1e-11, then the reads of <see cref="Reads"/>; the result returned, so that no read is elided
    /// (the solution for the propagation alone).
    /// </summary>
    [Benchmark(Description = "RK7(8) one day")]
    public object Propagate()
    {
        var solution = _propagator.Propagate();
        return Reads switch
        {
            ReadLoad.Sample3600s => solution.Sample(_window, TimeSpan.FromHours(1.0)),
            ReadLoad.Sample60s => solution.Sample(_window, TimeSpan.FromMinutes(1.0)),
            _ => solution
        };
    }

    /// <summary>The propagator of the iteration, built by <see cref="IterationSetup"/>.</summary>
    internal CentralBodyPropagator Propagator => _propagator;

    /// <summary>The window of the propagation, one day.</summary>
    internal Window PropagationWindow => _window;

    /// <summary>The spacecraft of the reference cases: 100 kg, 10 m², Cd 2.2, Cr 1.5.</summary>
    internal static Spacecraft NewSpacecraft(int naifId, StateVector start) =>
        new(naifId, "BENCH" + -naifId, 100.0, start, 1000.0, new Clock("bench" + -naifId, 65536), 10.0, 2.2, null, 1.5);

    internal static StateVector State(double semiMajorAxis, double eccentricity, double inclination, double node,
        double argumentOfPerigee, double meanAnomaly, CelestialBody earth) =>
        new KeplerianElements(semiMajorAxis, eccentricity, inclination * Constants.Deg2Rad, node * Constants.Deg2Rad,
            argumentOfPerigee * Constants.Deg2Rad, meanAnomaly * Constants.Deg2Rad, earth, Epoch, Frame.ICRF).ToStateVector();

    // σ = 100 m and 0.1 m/s on each axis
    internal static StateVector WithCovariance(StateVector state)
    {
        var p0Terms = new double[6, 6];
        for (int i = 0; i < 3; i++)
        {
            p0Terms[i, i] = 100.0 * 100.0;
            p0Terms[i + 3, i + 3] = 0.1 * 0.1;
        }
        var p0 = new Matrix(p0Terms);

        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame, p0);
    }
}

/// <summary>
/// The reads of the state transition matrix after the propagations of <see cref="CovariancePropagationBenchmarks"/> (#970):
/// one day of R2 or R4 in RK7(8) at 1e-11 with Φ only or with the covariance, then
/// <see cref="PropagationSolution.GetStateTransitionMatrix"/> every hour and every minute over the window. The
/// <c>StateTransitionOnly</c> lines of <see cref="CovariancePropagationBenchmarks"/> read the states alone, which carry no
/// Φ; these read Φ. Informative: no threshold.
/// </summary>
/// <remarks>
/// Inside a step, Φ is the continuous extension of the variational equations of the step (#970): its first read extends
/// the step, the later ones read its polynomial. One cold propagation per iteration, as the class it reuses.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SteadyStateJob(RunStrategy.Monitoring, launchCount: 1, iterationCount: 10)]
public class StateTransitionReadBenchmarks
{
    private CovariancePropagationBenchmarks _propagation = null!;

    [Params("R2", "R4")] public string Case { get; set; } = "R2";

    [Params(VariationalMode.StateTransitionOnly, VariationalMode.Covariance)]
    public VariationalMode Mode { get; set; } = VariationalMode.StateTransitionOnly;

    /// <summary>The step of the reads of Φ, in seconds: every hour and every minute.</summary>
    [Params(3600, 60)] public int ReadStepSeconds { get; set; } = 3600;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _propagation = new CovariancePropagationBenchmarks
            { Case = Case, Mode = Mode, Reads = CovariancePropagationBenchmarks.ReadLoad.None };
        _propagation.GlobalSetup();
    }

    [IterationSetup]
    public void IterationSetup() => _propagation.IterationSetup();

    /// <summary>One day in RK7(8) at 1e-11, then Φ at each epoch of the grid; the matrices returned, so that no read is
    /// elided.</summary>
    [Benchmark(Description = "RK7(8) one day, then Φ on a grid")]
    public object PropagateThenReadPhi()
    {
        var solution = _propagation.Propagator.Propagate();
        var matrices = new List<Matrix>();
        foreach (var epoch in _propagation.PropagationWindow.Sample(TimeSpan.FromSeconds(ReadStepSeconds), includeEnd: true))
        {
            matrices.Add(solution.GetStateTransitionMatrix(epoch));
        }

        return matrices;
    }
}

/// <summary>
/// The cost of the covariance propagated to TCA in <see cref="ConjunctionAssessment.Analyze(Spacecraft, ILocalizable, Window, ConjunctionAnalysisOptions)"/>:
/// two participants on a sun-synchronous orbit at 700 km in the force model of R2 (EGM2008 10×10, Sun, Moon,
/// NRLMSISE-00 drag) crossing 23 h after the start, each
/// propagated once over one day in RK7(8) at 1e-11 without the variational equations, with an RTN covariance at the start;
/// the analysis over 2 h around the crossing, with the covariance propagated to TCA (the default: the replay of the
/// variational equations along the steps of both participants) and held in RTN, and with the non-linearity index; and
/// <see cref="ConjunctionAssessment.EvaluateAvoidance"/> on the TCA found in a 12 h screening window, its options
/// propagated with the covariance from their burns. The geometry of the former <c>ConjunctionCovarianceCostTests</c>,
/// which timed them in the tests until #948. Informative: no threshold.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SteadyStateJob(RunStrategy.Monitoring, launchCount: 1, iterationCount: 10)]
public class ConjunctionCovarianceBenchmarks
{
    private Spacecraft _protected = null!;
    private Spacecraft _secondary = null!;
    private PropagationSolution _protectedTrajectory = null!;
    private PropagationSolution _secondaryTrajectory = null!;
    private Window _window;
    private EncounterCase _screened = null!;
    private TimeSpan[] _leadTimes = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        var epoch = CovariancePropagationBenchmarks.Epoch;
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
            new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var bodies = new CelestialItem[]
            { earth, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, epoch) };
        var tca = epoch.AddHours(23.0);
        var (protectedOrbit, secondaryOrbit) = Pair(earth, epoch, tca);
        var sigma = new[] { 100.0, 100.0, 100.0, 0.1, 0.1, 0.1 };
        var protectedCraft = CovariancePropagationBenchmarks.NewSpacecraft(-1201, WithRtnCovariance(protectedOrbit, sigma));
        _secondary = CovariancePropagationBenchmarks.NewSpacecraft(-1202, WithRtnCovariance(secondaryOrbit, sigma));
        var propagation = new Window(epoch, epoch.AddDays(1.0));
        var solutions = new PropagationSolution[2];
        foreach (var (craft, index) in new[] { (protectedCraft, 0), (_secondary, 1) })
        {
            solutions[index] = craft.Propagate(propagation, new PropagationOptions
            {
                Integrator = new RK78IntegratorOptions
                {
                    AbsoluteTolerance = CovariancePropagationBenchmarks.Tolerance,
                    RelativeTolerance = CovariancePropagationBenchmarks.Tolerance
                },
                ThirdBodies = bodies,
                AtmosphericDrag = true,
                CovariancePropagation = CovariancePropagationOptions.None
            });
        }

        _protected = protectedCraft;
        _protectedTrajectory = solutions[0];
        _secondaryTrajectory = solutions[1];
        _window = new Window(epoch.AddHours(22.0), epoch.AddHours(24.0));

        // The avoidance burns must lie in the screening window: three lead times from the TCA found in it, up to 6 h,
        // those below 10 min left out (the 36 options of the figures published). The pair meets more than once in the
        // window: the TCA found is the best one, 12.3 h after the start, so the lead times reach 0.32 h only
        var screening = new Window(epoch.AddHours(12.0), epoch.AddHours(24.0));
        _screened = ConjunctionAssessment.Analyze(_protected, _secondary, screening,
            new ConjunctionAnalysisOptions { ComputeNonlinearityIndex = false });
        double lead = System.Math.Min(6.0 * 3600.0, (_screened.EncounterState.Epoch - screening.StartDate).TotalSeconds - 60.0);
        _leadTimes = new[] { lead / 3.0, 2.0 * lead / 3.0, lead }.Select(TimeSpan.FromSeconds)
            .Where(leadTime => leadTime >= TimeSpan.FromMinutes(10.0)).ToArray();
    }

    [Benchmark(Baseline = true, Description = "Analyze, covariance held in RTN")]
    public EncounterCase HeldInRtn() => ConjunctionAssessment.Analyze(_protected, _secondary, _window,
        new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None });

    [Benchmark(Description = "Analyze, covariance propagated to TCA")]
    public EncounterCase Propagated() => ConjunctionAssessment.Analyze(_protected, _secondary, _window);

    [Benchmark(Description = "Analyze, covariance propagated to TCA, non-linearity index")]
    public EncounterCase WithNonlinearityIndex() => ConjunctionAssessment.Analyze(_protected, _secondary, _window,
        new ConjunctionAnalysisOptions { ComputeNonlinearityIndex = true });

    [Benchmark(Description = "EvaluateAvoidance, options propagated with the covariance")]
    public AvoidanceStudy Avoidance() => ConjunctionAssessment.EvaluateAvoidance(_screened,
        new AvoidanceSearchOptions { LeadTimes = _leadTimes, MaxReturnedOptions = 54 });

    [Benchmark(Description = "AnalyzeAll, covariance propagated to TCA")]
    public IReadOnlyList<EncounterCase> AnalyzeAll() => ConjunctionAssessment.AnalyzeAll(_protected, _secondary, _window);

    // The overloads of the two propagations: the polynomial search on their stored steps (#447)
    [Benchmark(Description = "Analyze on the two propagations, covariance propagated to TCA")]
    public EncounterCase PropagatedOnTrajectories() => ConjunctionAssessment.Analyze(_protected,
        _protectedTrajectory, _secondary, _secondaryTrajectory, _window);

    [Benchmark(Description = "AnalyzeAll on the two propagations, covariance propagated to TCA")]
    public IReadOnlyList<EncounterCase> AnalyzeAllOnTrajectories() => ConjunctionAssessment.AnalyzeAll(_protected,
        _protectedTrajectory, _secondary, _secondaryTrajectory, _window);

    // The protected object, a LEO at 700 km inclined by 98.2°, and a secondary object passing, in the two-body problem,
    // 200 m from it at tca (120 m radial, 160 m normal) with its velocity turned by 70° about the radial direction: the
    // pair of ConjunctionCovarianceCase in the tests
    internal static (StateVector Protected, StateVector Secondary) Pair(CelestialBody earth, Time start, Time tca)
    {
        var protectedOrbit = new KeplerianElements(7078137.0, 0.001, 98.2 * Constants.Deg2Rad, 0.4, 1.1, 0.3, earth,
            start, Frame.ICRF).ToStateVector();
        var protectedAtTca = protectedOrbit.ToStateVector(tca);
        var radial = protectedAtTca.Position.Normalize();
        var normal = protectedAtTca.Position.Cross(protectedAtTca.Velocity).Normalize();
        var position = protectedAtTca.Position + radial * 120.0 + normal * 160.0;
        double angle = 70.0 * Constants.Deg2Rad;
        var v = protectedAtTca.Velocity;
        var velocity = v * System.Math.Cos(angle) + radial.Cross(v) * System.Math.Sin(angle) +
                       radial * radial.Dot(v) * (1.0 - System.Math.Cos(angle));
        return (protectedOrbit, new StateVector(position, velocity, earth, tca, Frame.ICRF).ToStateVector(start));
    }

    internal static StateVector WithRtnCovariance(StateVector state, double[] sigma)
    {
        var rtnTerms = new double[6, 6];
        for (int i = 0; i < 6; i++)
        {
            rtnTerms[i, i] = sigma[i] * sigma[i];
        }

        rtnTerms[1, 3] = -0.9 * sigma[1] * sigma[3];
        rtnTerms[3, 1] = -0.9 * sigma[1] * sigma[3];
        var rtn = new Matrix(rtnTerms);
        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame,
            state.RotateCovarianceFromRtn(rtn));
    }
}

/// <summary>
/// The cost of <see cref="ConjunctionAssessment.EvaluateAvoidance"/> without a propagated covariance (#402): the protected
/// participant of R2 (LEO 400 km, EGM2008 10×10, Sun, Moon, NRLMSISE-00 drag) with an initial covariance held in RTN,
/// propagated over 8 h in RK7(8) at 1e-11 or by Velocity-Verlet at 1 s, the secondary a two-body orbit 200 m from it at
/// the TCA, 6 h after the start; the default grid (lead times 1 h, 3 h and 6 h, the burn of the last outside the window;
/// 0.05, 0.10 and 0.25 m/s; six directions), each option propagated with the force model of the participant from its
/// burn. The geometry of the former <c>ConjunctionCovarianceCostTests</c>, which timed it in the tests until #948.
/// Informative: no threshold.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[MemoryDiagnoser]
[SteadyStateJob(RunStrategy.Monitoring, launchCount: 1, iterationCount: 10)]
public class AvoidanceWithoutPropagatedCovarianceBenchmarks
{
    private EncounterCase _encounter = null!;

    [Params("RK7(8)", "Velocity-Verlet")] public string Integrator { get; set; } = "RK7(8)";

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        var epoch = CovariancePropagationBenchmarks.Epoch;
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
            new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10),
            new Nrlmsise00Model(SpaceWeather.Nominal));
        var bodies = new CelestialItem[]
            { earth, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, epoch) };
        var start = CovariancePropagationBenchmarks.State(CovariancePropagationBenchmarks.EarthEquatorialRadius + 400.0e3,
            0.0005, 51.6, 20.0, 15.0, 0.0, earth);
        var tca = epoch.AddHours(6.0);
        bool rk78 = Integrator == "RK7(8)";
        var protectedCraft = CovariancePropagationBenchmarks.NewSpacecraft(rk78 ? -1211 : -1212,
            ConjunctionCovarianceBenchmarks.WithRtnCovariance(start, new[] { 50.0, 200.0, 30.0, 0.2, 0.05, 0.03 }));
        protectedCraft.Propagate(new Window(epoch, epoch.AddHours(8.0)), new PropagationOptions
        {
            Integrator = rk78
                ? new RK78IntegratorOptions
                {
                    AbsoluteTolerance = CovariancePropagationBenchmarks.Tolerance,
                    RelativeTolerance = CovariancePropagationBenchmarks.Tolerance
                }
                : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(1.0) },
            ThirdBodies = bodies,
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        });
        var secondaryCraft = CovariancePropagationBenchmarks.NewSpacecraft(rk78 ? -1213 : -1214,
            SecondaryNear(protectedCraft.GetEphemeris(tca, earth, Frame.ICRF, Aberration.None)));
        _encounter = ConjunctionAssessment.Analyze(protectedCraft, secondaryCraft, new Window(epoch, epoch.AddHours(7.0)),
            new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None });
    }

    [Benchmark(Description = "EvaluateAvoidance without a propagated covariance, default grid")]
    public AvoidanceStudy Avoidance() =>
        ConjunctionAssessment.EvaluateAvoidance(_encounter, new AvoidanceSearchOptions { MaxReturnedOptions = 54 });

    // The secondary 200 m from the protected object at the TCA (120 m radial, 160 m normal), its velocity turned by 70°
    // about the radial direction, with its own covariance in RTN: AvoidanceFallbackCase.SecondaryNear of the tests
    private static StateVector SecondaryNear(StateVector protectedAtTca)
    {
        var radial = protectedAtTca.Position.Normalize();
        var normal = protectedAtTca.Position.Cross(protectedAtTca.Velocity).Normalize();
        double angle = 70.0 * Constants.Deg2Rad;
        var v = protectedAtTca.Velocity;
        var velocity = v * System.Math.Cos(angle) + radial.Cross(v) * System.Math.Sin(angle) +
                       radial * radial.Dot(v) * (1.0 - System.Math.Cos(angle));
        return ConjunctionCovarianceBenchmarks.WithRtnCovariance(
            new StateVector(protectedAtTca.Position + radial * 120.0 + normal * 160.0, velocity, protectedAtTca.Observer,
                protectedAtTca.Epoch, protectedAtTca.Frame), new[] { 80.0, 300.0, 60.0, 0.3, 0.08, 0.05 });
    }
}
