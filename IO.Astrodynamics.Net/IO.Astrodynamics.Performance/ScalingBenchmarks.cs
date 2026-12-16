// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using BenchmarkDotNet.Attributes;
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
using Tle = IO.Astrodynamics.OrbitalParameters.Tle;

namespace IO.Astrodynamics.Performance;

/// <summary>
/// The base of the scaling benchmarks: a fixed load of <see cref="Requests"/> independent requests, shared by 1, 4 and 16
/// dedicated threads, each thread taking every n-th request. The speed-up of n threads is the inverse of the Ratio of
/// its line, the one thread being the baseline.
/// </summary>
/// <remarks>
/// <para>
/// Every result is compared, bit for bit, with the result of one request run alone before the measurement, and an
/// invocation whose results differ throws: a speed-up holds only for the results of a single thread.
/// </para>
/// <para>
/// The threads are created once, outside the measurement, and released together for each invocation, so that the
/// thread pool's injection delays and the number of processors of the machine do not limit the threads at work: on a
/// machine of fewer than 16 hardware threads, the 16 threads share the processors. Informative: no threshold.
/// </para>
/// </remarks>
public abstract class ScalingBenchmarkBase
{
    /// <summary>The largest number of threads of a measurement, and so the number of workers of the setup.</summary>
    protected const int MaxThreads = 16;

    private ScalingWorkers _workers = null!;
    private long _reference;

    /// <summary>The requests of an invocation, a multiple of <see cref="MaxThreads"/>.</summary>
    protected abstract int Requests { get; }

    /// <summary>Builds what the requests share and what each worker owns, after the kernels are loaded.</summary>
    /// <param name="workers">The number of workers, each of which runs <see cref="Request"/> with its index.</param>
    protected abstract void SetUp(int workers);

    /// <summary>Runs one request of the given worker and returns a value of its result.</summary>
    /// <param name="worker">The index of the worker, from 0 to <see cref="MaxThreads"/> − 1.</param>
    protected abstract double Request(int worker);

    [GlobalSetup]
    public void GlobalSetup()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data"));
        SetUp(MaxThreads);
        _workers = new ScalingWorkers(MaxThreads);
        _reference = BitConverter.DoubleToInt64Bits(Request(0));

        // Two requests on every worker before the warm-up: what a worker builds on its first requests (the state of the
        // library per thread, the extension of the steps of the trajectories it owns) is then built outside the
        // measurement, whatever the threads of the case; without them, the iterations at 16 threads, where a worker runs
        // 1 to 4 requests per invocation, kept falling after three warm-ups (AnalyzeHeldInRtn from 30 to 14 ms)
        Run(MaxThreads, 2 * MaxThreads);
    }

    [GlobalCleanup]
    public void GlobalCleanup() => _workers.Dispose();

    [Benchmark(Baseline = true, Description = "1 thread")]
    public int OneThread() => Run(1, Requests);

    [Benchmark(Description = "4 threads")]
    public int FourThreads() => Run(4, Requests);

    [Benchmark(Description = "16 threads")]
    public int SixteenThreads() => Run(MaxThreads, Requests);

    private int Run(int threads, int requests)
    {
        int mismatches = 0;
        _workers.Run(threads, worker =>
        {
            for (int i = worker; i < requests; i += threads)
            {
                if (BitConverter.DoubleToInt64Bits(Request(worker)) != _reference)
                {
                    Interlocked.Increment(ref mismatches);
                }
            }
        });

        if (mismatches > 0)
        {
            throw new InvalidOperationException(
                $"{mismatches} of {requests} requests on {threads} threads differ from the result of one request alone.");
        }

        return requests;
    }

    // RK7(8) at 1e-11, steps from 1 ms to 300 s, without covariance: the options of RK78Benchmarks
    private protected static PropagationOptions Rk78Options(CelestialItem[] thirdBodies, bool atmosphericDrag) => new()
    {
        Integrator = new RK78IntegratorOptions
        {
            AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11, InitialStep = TimeSpan.FromSeconds(60.0),
            MinStep = TimeSpan.FromMilliseconds(1.0), MaxStep = TimeSpan.FromSeconds(300.0)
        },
        ThirdBodies = thirdBodies,
        AtmosphericDrag = atmosphericDrag,
        CovariancePropagation = CovariancePropagationOptions.None
    };
}

/// <summary>
/// Requests that build their propagator, the case of a service whose requests are independent (#966): the constructor
/// reads the grids of its caches from the data provider, under the shared SPICE lock unless read replicas of CSPICE serve
/// them (<see cref="Configuration.SetSpiceReadReplicas"/>, #989), then the propagation and its reads, managed code.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[ScalingJob]
public class PropagationScalingBenchmarks : ScalingBenchmarkBase
{
    private static readonly Time LeoEpoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);
    private static readonly TimeSpan SampleStep = TimeSpan.FromSeconds(10.0);

    /// <summary>The request.</summary>
    public enum PropagationRequest
    {
        /// <summary>
        /// The constructor of a <see cref="CentralBodyPropagator"/> alone: the LEO of conformance case 001 over one orbit
        /// (EGM2008 10×10, the Moon and the Sun), 64 requests.
        /// </summary>
        LeoConstruction,

        /// <summary>The same LEO built, propagated over one orbit and read every 10 s, 64 requests.</summary>
        LeoOneOrbit,

        /// <summary>
        /// The GEO of <see cref="RK78Benchmarks"/> (EGM2008 10×10, the Moon, the Sun and eight barycentres) built,
        /// propagated over one orbit and read every 10 s, 16 requests.
        /// </summary>
        GeoOneOrbit
    }

    /// <summary>The request.</summary>
    [Params(PropagationRequest.LeoConstruction, PropagationRequest.LeoOneOrbit, PropagationRequest.GeoOneOrbit)]
    public PropagationRequest Scenario { get; set; }

    /// <summary>The read replicas of CSPICE of the process: none, or one per thread of the largest measurement.</summary>
    [Params(0, MaxThreads)]
    public int Replicas { get; set; }

    private StateVector _leoOrbit = null!;
    private Window _leoWindow;
    private StateVector _geoOrbit = null!;
    private Window _geoWindow;
    private CelestialItem[] _geoBodies = null!;

    protected override int Requests => Scenario == PropagationRequest.GeoOneOrbit ? 16 : 64;

    protected override void SetUp(int workers)
    {
        Configuration.Instance.SetSpiceReadReplicas(Replicas);
        var earthLeo = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, LeoEpoch,
            new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10));
        _leoOrbit = new StateVector(
            new Vector3(5442162.5926801835, -4068949.8468206248, -13456.851447751518),
            new Vector3(2858.1975428173836, 3809.7859312745794, 6002.1266931226886), earthLeo, LeoEpoch, Frame.ICRF);
        _leoWindow = new Window(LeoEpoch, _leoOrbit.Period());

        var tle = new Tle("INTELSAT 901",
            "1 26824U 01024A   26040.43262683 -.00000207  00000-0  00000+0 0  9994",
            "2 26824   0.9230  86.6125 0002726 324.4840  12.2632  0.98820941 21659");
        var earthGeo = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, tle.Epoch,
            new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10));
        var osculatingIcrf = tle.ToStateVector().ToFrame(Frame.ICRF).ToStateVector();
        _geoOrbit = new StateVector(osculatingIcrf.Position, osculatingIcrf.Velocity, earthGeo, osculatingIcrf.Epoch,
            Frame.ICRF);
        _geoWindow = new Window(tle.Epoch, _geoOrbit.Period());
        _geoBodies = new CelestialItem[]
        {
            PlanetsAndMoons.MoonBody, Stars.SunBody, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
            Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
            Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter, Barycenters.PlutoBarycenter
        };
    }

    protected override double Request(int worker)
    {
        // One spacecraft per request and an identifier per worker: a propagator claims nothing of the spacecraft, but
        // each request of a service has its own
        switch (Scenario)
        {
            case PropagationRequest.LeoConstruction:
                return BuildLeo(worker).Window.Length.TotalSeconds;
            case PropagationRequest.LeoOneOrbit:
                return BuildLeo(worker).Propagate().Sample(_leoWindow, SampleStep)[^1].Position.X;
            default:
                var spacecraft = new Spacecraft(-100000 - worker, "SCALING_GEO" + worker, 3000.0, _geoOrbit);
                var propagator = new CentralBodyPropagator(_geoWindow, spacecraft, Rk78Options(_geoBodies, false));
                return propagator.Propagate().Sample(_geoWindow, SampleStep)[^1].Position.X;
        }
    }

    private CentralBodyPropagator BuildLeo(int worker)
    {
        var spacecraft = new Spacecraft(-100000 - worker, "SCALING_LEO" + worker, 100.0, _leoOrbit);
        return new CentralBodyPropagator(_leoWindow, spacecraft,
            Rk78Options(new CelestialItem[] { PlanetsAndMoons.MoonBody, Stars.SunBody }, false));
    }
}

/// <summary>
/// Managed computations on data each worker owns, prepared outside the measurement: no SPICE read in the request, so they
/// show how the managed code scales. The pair and the orbit are those of <see cref="ConjunctionCovarianceBenchmarks"/>
/// and of R2 (<see cref="CovariancePropagationBenchmarks"/>) over 3 h rather than one day, to keep the run short; each
/// worker has its own Earth, with its own NRLMSISE-00 model.
/// </summary>
/// <remarks>
/// A worker owns its pair: the variational equations of a participant are replayed under the lock of its propagator
/// (thread-safety guide, "The lock of a propagator instance"), so that two analyses of one pair serialize.
/// </remarks>
[MarkdownExporterAttribute.GitHub]
[ScalingJob]
public class ComputationScalingBenchmarks : ScalingBenchmarkBase
{
    /// <summary>The request.</summary>
    public enum ComputationRequest
    {
        /// <summary><see cref="ConjunctionAssessment.Analyze(Spacecraft, Spacecraft, Window, ConjunctionAnalysisOptions)"/>
        /// with the covariance held in RTN, 64 requests.</summary>
        AnalyzeHeldInRtn,

        /// <summary>The same analysis with the covariance propagated to the TCA, 2 h after the start, 16 requests.</summary>
        AnalyzePropagated,

        /// <summary>R2 over 3 h in RK7(8) at 1e-11 with the covariance and the drag coefficient as a consider parameter,
        /// the propagator of the worker run again, 16 requests.</summary>
        PropagateCovariance
    }

    /// <summary>The request.</summary>
    [Params(ComputationRequest.AnalyzeHeldInRtn, ComputationRequest.AnalyzePropagated,
        ComputationRequest.PropagateCovariance)]
    public ComputationRequest Scenario { get; set; }

    private Spacecraft[] _protected = null!;
    private Spacecraft[] _secondary = null!;
    private Window _analysisWindow;
    private CentralBodyPropagator[] _propagators = null!;
    private Window _propagationWindow;

    protected override int Requests => Scenario == ComputationRequest.AnalyzeHeldInRtn ? 64 : 16;

    protected override void SetUp(int workers)
    {
        var epoch = CovariancePropagationBenchmarks.Epoch;
        _propagationWindow = new Window(epoch, epoch.AddHours(3.0));
        _analysisWindow = new Window(epoch.AddHours(1.0), epoch.AddHours(3.0));
        _protected = new Spacecraft[workers];
        _secondary = new Spacecraft[workers];
        _propagators = new CentralBodyPropagator[workers];
        var options = new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions
            {
                AbsoluteTolerance = CovariancePropagationBenchmarks.Tolerance,
                RelativeTolerance = CovariancePropagationBenchmarks.Tolerance
            },
            AtmosphericDrag = true,
            CovariancePropagation = CovariancePropagationOptions.None
        };
        for (int worker = 0; worker < workers; worker++)
        {
            var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, epoch,
                new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10),
                new Nrlmsise00Model(SpaceWeather.Nominal));
            var bodies = new CelestialItem[]
                { earth, new CelestialBody(Stars.Sun), new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, epoch) };
            if (Scenario == ComputationRequest.PropagateCovariance)
            {
                var start = CovariancePropagationBenchmarks.WithCovariance(CovariancePropagationBenchmarks.State(
                    CovariancePropagationBenchmarks.EarthEquatorialRadius + 400.0e3, 0.0005, 51.6, 20.0, 15.0, 0.0, earth));
                _propagators[worker] = new CentralBodyPropagator(_propagationWindow,
                    CovariancePropagationBenchmarks.NewSpacecraft(-110000 - worker, start), options with
                    {
                        ThirdBodies = bodies,
                        CovariancePropagation = new CovariancePropagationOptions
                        {
                            Mode = CovariancePropagationMode.Covariance,
                            ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.1)
                        }
                    });
                continue;
            }

            var (protectedOrbit, secondaryOrbit) = ConjunctionCovarianceBenchmarks.Pair(earth, epoch, epoch.AddHours(2.0));
            var sigma = new[] { 100.0, 100.0, 100.0, 0.1, 0.1, 0.1 };
            _protected[worker] = CovariancePropagationBenchmarks.NewSpacecraft(-120000 - 2 * worker,
                ConjunctionCovarianceBenchmarks.WithRtnCovariance(protectedOrbit, sigma));
            _secondary[worker] = CovariancePropagationBenchmarks.NewSpacecraft(-120001 - 2 * worker,
                ConjunctionCovarianceBenchmarks.WithRtnCovariance(secondaryOrbit, sigma));
            _protected[worker].Propagate(_propagationWindow, options with { ThirdBodies = bodies });
            _secondary[worker].Propagate(_propagationWindow, options with { ThirdBodies = bodies });
        }
    }

    protected override double Request(int worker)
    {
        switch (Scenario)
        {
            case ComputationRequest.AnalyzeHeldInRtn:
                return ConjunctionAssessment.Analyze(_protected[worker], _secondary[worker], _analysisWindow,
                    new ConjunctionAnalysisOptions { CovariancePropagation = CovariancePropagationOptions.None })
                    .ProbabilityOfCollision ?? double.NaN;
            case ComputationRequest.AnalyzePropagated:
                return ConjunctionAssessment.Analyze(_protected[worker], _secondary[worker], _analysisWindow)
                    .ProbabilityOfCollision ?? double.NaN;
            default:
                return _propagators[worker].Propagate().GetCovariance(_propagationWindow.EndDate)[0, 0];
        }
    }
}

/// <summary>
/// Window reads of <see cref="SpiceApi.ReadEphemeris(Window, int, int, Frame, Aberration, TimeSpan)"/>, the Earth from the
/// Moon at 1000 epochs one minute apart with the light time, as <see cref="ManagedFrameReadBenchmarks"/>: CSPICE is not
/// thread-safe, so every read holds the shared SPICE lock, and the read replicas serve the grids of a propagation only.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[ScalingJob]
public class EphemerisReadScalingBenchmarks : ScalingBenchmarkBase
{
    private static readonly Time Start = new(2025, 8, 25, 12, 0, 0, TimeScale.TDB);
    private static readonly Window Window = new(Start, Start.AddSeconds(60.0 * 999));
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(1.0);

    /// <summary>The request.</summary>
    public enum ReadRequest
    {
        /// <summary>In ICRF, a CSPICE read, 64 requests.</summary>
        IcrfLightTime,

        /// <summary>In TIRS, read in ICRF and rotated by the library at each epoch, 16 requests.</summary>
        TirsLightTime
    }

    /// <summary>The request.</summary>
    [Params(ReadRequest.IcrfLightTime, ReadRequest.TirsLightTime)]
    public ReadRequest Scenario { get; set; }

    private Frame _frame = null!;

    protected override int Requests => Scenario == ReadRequest.IcrfLightTime ? 64 : 16;

    protected override void SetUp(int workers) =>
        _frame = Scenario == ReadRequest.IcrfLightTime ? Frame.ICRF : Frame.TIRS;

    protected override double Request(int worker) =>
        SpiceApi.Instance.ReadEphemeris(Window, 301, 399, _frame, Aberration.LT, Step).Last().Position.X;
}

/// <summary>
/// One orbit of the LEO with NRLMSISE-00 drag of <see cref="RK78Benchmarks"/>, the propagator of the worker run again, 64
/// requests: with one configured <see cref="Nrlmsise00Model"/> shared by every request, whose calls serialize on a lock
/// of the instance, or with the default atmosphere of an Earth built without a model, one NRLMSISE-00 per thread
/// (thread-safety guide). The same nominal space weather, so the same densities.
/// </summary>
[MarkdownExporterAttribute.GitHub]
[ScalingJob]
public class AtmosphereScalingBenchmarks : ScalingBenchmarkBase
{
    private static readonly Time Epoch = new(2025, 8, 25, 11, 55, 44, TimeScale.UTC);

    /// <summary>The atmosphere of the Earth.</summary>
    public enum AtmosphereRequest
    {
        /// <summary>One <see cref="Nrlmsise00Model"/> at nominal space weather shared by every request.</summary>
        SharedModel,

        /// <summary>An Earth without a model: the default NRLMSISE-00 at nominal space weather, one per thread.</summary>
        ModelPerThread
    }

    /// <summary>The atmosphere of the Earth.</summary>
    [Params(AtmosphereRequest.SharedModel, AtmosphereRequest.ModelPerThread)]
    public AtmosphereRequest Scenario { get; set; }

    private CentralBodyPropagator[] _propagators = null!;
    private Window _window;

    protected override int Requests => 64;

    protected override void SetUp(int workers)
    {
        var earth = Scenario == AtmosphereRequest.SharedModel
            ? new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10),
                new Nrlmsise00Model(SpaceWeather.Nominal))
            : new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                new GeopotentialModelParameters(CovariancePropagationBenchmarks.GeopotentialModel, 10));
        double r0 = 6778137.0;
        double v0 = System.Math.Sqrt(earth.GM / r0);
        var orbit = new StateVector(new Vector3(r0, 0.0, 0.0),
            new Vector3(0.0, v0 * System.Math.Cos(0.9), v0 * System.Math.Sin(0.9)), earth, Epoch, Frame.ICRF);
        _window = new Window(Epoch, orbit.Period());
        _propagators = new CentralBodyPropagator[workers];
        for (int worker = 0; worker < workers; worker++)
        {
            var spacecraft = new Spacecraft(-130000 - worker, "SCALING_DRAG" + worker, 100.0, orbit, 10000.0,
                sectionalArea: 10.0, dragCoefficient: 2.2);
            _propagators[worker] = new CentralBodyPropagator(_window, spacecraft,
                Rk78Options(new CelestialItem[] { earth, PlanetsAndMoons.MoonBody, Stars.SunBody }, true));
        }
    }

    protected override double Request(int worker) =>
        _propagators[worker].Propagate().GetStateVector(_window.EndDate).Position.X;
}

/// <summary>
/// The dedicated threads of a scaling benchmark: created once, released together for each run, the caller waiting for
/// the last one.
/// </summary>
internal sealed class ScalingWorkers : IDisposable
{
    private readonly Thread[] _threads;
    private readonly SemaphoreSlim[] _start;
    private readonly ConcurrentQueue<Exception> _errors = new();
    private CountdownEvent _done = new(0);
    private Action<int>? _body;
    private volatile bool _stopping;

    internal ScalingWorkers(int count)
    {
        _threads = new Thread[count];
        _start = new SemaphoreSlim[count];
        for (int i = 0; i < count; i++)
        {
            int worker = i;
            _start[i] = new SemaphoreSlim(0);
            _threads[i] = new Thread(() => Work(worker)) { IsBackground = true, Name = "scaling-" + worker };
            _threads[i].Start();
        }
    }

    /// <summary>Runs the body on the workers 0 to <paramref name="threads"/> − 1, each with its index.</summary>
    internal void Run(int threads, Action<int> body)
    {
        _body = body;
        _done = new CountdownEvent(threads);
        for (int i = 0; i < threads; i++)
        {
            _start[i].Release();
        }

        _done.Wait();
        _done.Dispose();
        if (!_errors.IsEmpty)
        {
            var errors = _errors.ToArray();
            _errors.Clear();
            throw new AggregateException(errors);
        }
    }

    private void Work(int worker)
    {
        while (true)
        {
            _start[worker].Wait();
            if (_stopping)
            {
                return;
            }

            try
            {
                _body!(worker);
            }
            catch (Exception e)
            {
                _errors.Enqueue(e);
            }
            finally
            {
                _done.Signal();
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        foreach (var start in _start)
        {
            start.Release();
        }

        foreach (var thread in _threads)
        {
            thread.Join();
        }

        foreach (var start in _start)
        {
            start.Dispose();
        }
    }
}
