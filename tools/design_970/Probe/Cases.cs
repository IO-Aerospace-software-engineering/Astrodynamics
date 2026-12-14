// The cases of the probe: R2 and R4 of CovariancePropagationBenchmarks (IO.Astrodynamics.Performance), the cases of the
// issue, built as the benchmark builds them.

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
using IO.Astrodynamics.TimeSystem;

namespace Design970;

internal enum Mode
{
    None,
    StateTransitionOnly,
    Covariance
}

internal sealed class Case
{
    internal static readonly Time Epoch = new(2021, 3, 20, 12, 0, 0, TimeScale.TDB);
    private const double EarthEquatorialRadius = 6378137.0;

    private static string _data;
    private static int _naifId = -1500;

    internal string Name { get; private init; }
    private CelestialBody _earth;
    private CelestialItem[] _bodies;
    private StateVector _initial;
    private bool _drag;
    private bool _srp;

    internal Window Window => new(Epoch, Epoch.AddDays(Days));
    internal double Days { get; init; } = 1.0;
    internal double Tolerance { get; init; } = 1e-11;

    internal static void LoadKernels(string data)
    {
        _data = data;
        SpiceApi.Instance.LoadKernels(new DirectoryInfo(data));
    }

    internal static Case Create(string name, double tolerance = 1e-11)
    {
        var sun = new CelestialBody(Stars.Sun);
        var moon = new CelestialBody(PlanetsAndMoons.Moon, Frame.ICRF, Epoch);
        string model = Path.Combine(_data, "EGM2008_to70_TideFree");
        var c = new Case { Name = name, Tolerance = tolerance };
        switch (name)
        {
            case "R2":
                c._earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                    new GeopotentialModelParameters(model, 10), new Nrlmsise00Model(SpaceWeather.Nominal));
                c._bodies = new CelestialItem[] { c._earth, sun, moon };
                c._initial = State(EarthEquatorialRadius + 400.0e3, 0.0005, 51.6, 20.0, 15.0, 0.0, c._earth);
                c._drag = true;
                break;
            case "R4":
                c._earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                    new GeopotentialModelParameters(model, 70));
                c._bodies = new CelestialItem[]
                {
                    c._earth, sun, moon, Barycenters.MercuryBarycenter, Barycenters.VenusBarycenter,
                    Barycenters.MarsBarycenter, Barycenters.JupiterBarycenter, Barycenters.SaturnBarycenter,
                    Barycenters.UranusBarycenter, Barycenters.NeptuneBarycenter
                };
                c._initial = State(42164137.0, 0.0002, 0.05, 0.0, 30.0, 0.0, c._earth);
                c._srp = true;
                break;
            // Two more of the design of #961 (M2), point mass of the Moon and the Sun, EGM2008 10×10: a LEO without
            // drag and an HEO
            case "LEO":
                c._earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                    new GeopotentialModelParameters(model, 10));
                c._bodies = new CelestialItem[] { c._earth, sun, moon };
                c._initial = State(EarthEquatorialRadius + 700.0e3, 0.001, 51.6, 20.0, 15.0, 0.0, c._earth);
                break;
            case "HEO":
                c._earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Epoch,
                    new GeopotentialModelParameters(model, 10));
                c._bodies = new CelestialItem[] { c._earth, sun, moon };
                c._initial = State(26600.0e3, 0.74, 63.4, 20.0, 270.0, 0.0, c._earth);
                break;
            default:
                throw new ArgumentException(name);
        }

        c._initial = WithCovariance(c._initial);
        return c;
    }

    internal bool Drag => _drag;

    /// <summary>A new spacecraft and its propagation, not run.</summary>
    internal CentralBodyPropagator Propagator(Mode mode, RtnProcessNoise noise = null)
    {
        var spacecraft = new Spacecraft(_naifId--, "PROBE" + (-_naifId), 100.0, _initial, 1000.0,
            new Clock("probe" + (-_naifId), 65536), 10.0, 2.2, null, 1.5);
        var covariancePropagation = mode == Mode.None
            ? CovariancePropagationOptions.None
            : new CovariancePropagationOptions
            {
                Mode = mode == Mode.Covariance
                    ? CovariancePropagationMode.Covariance
                    : CovariancePropagationMode.StateTransitionOnly,
                ConsiderParameters = mode == Mode.Covariance
                    ? _drag ? new ConsiderParameters(dragCoefficientSigma: 0.1)
                    : _srp ? new ConsiderParameters(reflectivityCoefficientSigma: 0.1) : null
                    : null,
                ProcessNoise = noise
            };
        return new CentralBodyPropagator(Window, spacecraft, new PropagationOptions
        {
            Integrator = new RK78IntegratorOptions { AbsoluteTolerance = Tolerance, RelativeTolerance = Tolerance },
            ThirdBodies = _bodies,
            AtmosphericDrag = _drag,
            SolarRadiationPressure = _srp,
            CovariancePropagation = covariancePropagation
        });
    }

    private static StateVector State(double semiMajorAxis, double eccentricity, double inclination, double node,
        double argumentOfPerigee, double meanAnomaly, CelestialBody earth) =>
        new KeplerianElements(semiMajorAxis, eccentricity, inclination * Constants.Deg2Rad, node * Constants.Deg2Rad,
            argumentOfPerigee * Constants.Deg2Rad, meanAnomaly * Constants.Deg2Rad, earth, Epoch, Frame.ICRF)
            .ToStateVector();

    // σ = 100 m and 0.1 m/s on each axis, as the benchmark
    private static StateVector WithCovariance(StateVector state)
    {
        var p0 = new double[6, 6];
        for (int i = 0; i < 3; i++)
        {
            p0[i, i] = 100.0 * 100.0;
            p0[i + 3, i + 3] = 0.1 * 0.1;
        }

        return new StateVector(state.Position, state.Velocity, state.Observer, state.Epoch, state.Frame,
            new Matrix(p0));
    }
}
