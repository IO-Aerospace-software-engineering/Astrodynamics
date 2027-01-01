using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Kernels;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using StateOrientation = IO.Astrodynamics.OrbitalParameters.StateOrientation;


namespace IO.Astrodynamics.Body.Spacecraft
{
    public class Spacecraft : CelestialItem, IOrientable<SpacecraftFrame>
    {
        // The tables of states a caller gave (AddPropagatedStates), the trajectory of a spacecraft without a solution (#955)
        private readonly PropagatedEphemeris _tables = new();

        // The trajectory of the solution of the last numerical propagation, null without one (#955)
        private volatile SolutionTrajectory _solutionTrajectory;

        public static readonly Vector3 Front = Vector3.VectorY;
        public static readonly Vector3 Back = Front.Inverse();
        public static readonly Vector3 Right = Vector3.VectorX;
        public static readonly Vector3 Left = Right.Inverse();
        public static readonly Vector3 Up = Vector3.VectorZ;
        public static readonly Vector3 Down = Up.Inverse();

        /// <summary>
        /// Instance-level body front axis. Defaults to +Y (same as static Front).
        /// Override via constructor to support non-standard body frame conventions (e.g., +X forward).
        /// </summary>
        public Vector3 BodyFront { get; }

        /// <summary>
        /// Instance-level body right axis. Defaults to +X (same as static Right).
        /// </summary>
        public Vector3 BodyRight { get; }

        /// <summary>
        /// Instance-level body up axis. Defaults to +Z (same as static Up).
        /// </summary>
        public Vector3 BodyUp { get; }

        public Vector3 BodyBack => BodyFront.Inverse();
        public Vector3 BodyLeft => BodyRight.Inverse();
        public Vector3 BodyDown => BodyUp.Inverse();

        private static readonly IReadOnlyList<Maneuver.Maneuver> NoManeuver = Array.AsReadOnly(Array.Empty<Maneuver.Maneuver>());

        // The maneuvers the last run executed, in execution order: never changed once published, replaced as a whole
        private IReadOnlyList<Maneuver.Maneuver> _executedManeuvers = NoManeuver;

        /// <summary>
        /// The maneuvers the last run executed, attitudes included, in execution order: a new read-only list at each run
        /// (decision 58 of #668, decided by S. Guillet, 2026-11-23). The re-arm of a run swaps in an empty list, and each
        /// maneuver the run executes swaps in a new list that adds it, so a list once read never changes: a list held from
        /// an earlier run keeps its members, a reader on another thread during a run sees the maneuvers executed so far, and
        /// a stopped run leaves those executed up to the stop (C2 of lot L4). It lists the definitions, whose values
        /// (<c>DeltaV</c>, <c>FuelBurned</c>, the windows) are those of their last run, reset by the next one (decision 52):
        /// the stable values of a run are its records, <see cref="PropagationSolution.Maneuvers"/>. Before 11.0.0 it was a
        /// live set that the next run emptied. A run lists an attitude when it schedules it, at its start or at the event of
        /// the impulse before it, and a run that ends without a solution, stopped or thrown, withdraws those whose activation
        /// it did not reach, with their windows and the gate they raised (#794, decision 44 of #668, extended to a thrown run
        /// by step 3 of #850, decided by S. Guillet, 2026-11-30; before, a stopped run listed them); a completed run reaches
        /// every attitude it schedules.
        /// </summary>
        public IReadOnlyList<Maneuver.Maneuver> ExecutedManeuvers => Volatile.Read(ref _executedManeuvers);
        /// <summary>
        /// The maneuver of the chain in standby during a run: the head of the plan before it, the next one to fire as it
        /// runs. Internal since 11.0.0 (decision 45 of #668, decided by S. Guillet, 2026-11-23): it is run state; the plan
        /// is <see cref="Maneuvers"/>, the maneuvers of the last run <see cref="ExecutedManeuvers"/>.
        /// </summary>
        internal Maneuver.Maneuver StandbyManeuver { get; private set; }

        // The plan, in order (SetManeuvers); empty for none
        private IReadOnlyList<Maneuver.Maneuver> _maneuvers = Array.Empty<Maneuver.Maneuver>();

        /// <summary>
        /// The maneuver plan of the spacecraft, in the order of <see cref="SetManeuvers"/>, each linked to the next
        /// (<see cref="Maneuver.Maneuver.NextManeuver"/>): every propagation runs it from its first maneuver. Empty for no
        /// plan. It is the plan as it was set, whatever a run executed (decision 45 of #668, decided by S. Guillet,
        /// 2026-11-23).
        /// </summary>
        public IReadOnlyList<Maneuver.Maneuver> Maneuvers => _maneuvers;

        /// <summary>The first maneuver of the plan, the head of the chain every run starts from; null for no plan.</summary>
        internal Maneuver.Maneuver PlanHead => _maneuvers.Count > 0 ? _maneuvers[0] : null;

        // The claims of the plans of every spacecraft, taken atomically (decision 46 of #668)
        private static readonly object PlanSync = new();

        // The holder of the run guard (#793, decision 43 of #668, step 3 of #850): the propagator, scenario or batch whose run
        // holds the spacecraft, null when none; read and written under PlanSync, the lock of SetManeuvers, so that the start of
        // a run and a change of the plan are ordered
        private object _runHolder;

        /// <summary>
        /// Takes the run guard of the spacecraft for <paramref name="holder"/> (#793, decision 43 of #668, step 3 of #850,
        /// decided by S. Guillet, 2026-11-30): a run on a spacecraft that a run holds, by any path, on any thread, nested in
        /// that run included, throws <see cref="InvalidOperationException"/> before anything changes.
        /// </summary>
        internal void EnterRun(object holder)
        {
            lock (PlanSync)
            {
                if (_runHolder != null)
                {
                    throw RunInProgress();
                }

                _runHolder = holder;
            }
        }

        /// <summary>Returns the run guard <paramref name="holder"/> took; nothing for another holder.</summary>
        internal void ExitRun(object holder)
        {
            lock (PlanSync)
            {
                if (ReferenceEquals(_runHolder, holder))
                {
                    _runHolder = null;
                }
            }
        }

        /// <summary>
        /// Takes the run guards of <paramref name="spacecraft"/>, each distinct instance once, for <paramref name="holder"/>,
        /// all or none (O3 of step 3 of #850): a scenario or a batch takes those of all its spacecraft at its start, so one
        /// busy spacecraft refuses the whole call before anything runs. A null spacecraft is skipped: a batch task of none
        /// fails on its own, as before (the review of step 3 of #850).
        /// </summary>
        internal static void EnterRuns(IEnumerable<Spacecraft> spacecraft, object holder)
        {
            var distinct = spacecraft.Where(each => each != null).Distinct<Spacecraft>(ReferenceEqualityComparer.Instance).ToArray();
            lock (PlanSync)
            {
                foreach (var each in distinct)
                {
                    if (each._runHolder != null)
                    {
                        throw each.RunInProgress();
                    }
                }

                foreach (var each in distinct)
                {
                    each._runHolder = holder;
                }
            }
        }

        /// <summary>Returns the run guards of <paramref name="spacecraft"/> that <paramref name="holder"/> took.</summary>
        internal static void ExitRuns(IEnumerable<Spacecraft> spacecraft, object holder)
        {
            foreach (var each in spacecraft)
            {
                each?.ExitRun(holder);
            }
        }

        private InvalidOperationException RunInProgress() => new(
            $"Spacecraft {Name} ({NaifId}) is in a run already: a spacecraft takes one run at a time (decision 43 of #668). " +
            "Wait for that run to return, or propagate another spacecraft.");
        public Spacecraft Parent { get; private set; }
        public Spacecraft Child { get; private set; }
        public Clock Clock { get; }

        private readonly HashSet<Instrument> _instruments = new();
        public IReadOnlyCollection<Instrument> Instruments => _instruments;

        private readonly HashSet<FuelTank> _fuelTanks = new();
        public IReadOnlyCollection<FuelTank> FuelTanks => _fuelTanks;

        private readonly HashSet<Engine> _engines = new();
        public IReadOnlyCollection<Engine> Engines => _engines;

        private readonly HashSet<Payload> _payloads = new();
        public IReadOnlyCollection<Payload> Payloads => _payloads;
        public double DryOperatingMass => Mass;
        /// <summary>
        /// The maximum operating mass, kg: informational, checked against the dry mass only, never against the fuel and the
        /// payloads (L5-37 of #668); double.MaxValue unless given. <c>MaximumOperatingMass</c> before 11.0.0 (decision 70
        /// of #668, decided by S. Guillet, 2026-11-23).
        /// </summary>
        public double MaxOperatingMass { get; }
        public SpacecraftFrame Frame { get; }

        /// <summary>
        /// The mean area that the air meets, m²: that of the drag, and of the radiation too unless <see cref="SolarRadiationArea"/>
        /// was given.
        /// </summary>
        public double SectionalArea { get; }

        /// <summary>
        /// The mean area that receives the radiation, m²: that of the solar radiation pressure, and of the albedo and the thermal
        /// radiation of a body. <see cref="SectionalArea"/> unless another one was given.
        /// </summary>
        /// <remarks>
        /// A satellite whose panels follow the Sun shows it more area than it shows the air. An OPM gives the two apart,
        /// <c>DRAG_AREA</c> and <c>SOLAR_RAD_AREA</c>, and so does a CDM, <c>AREA_DRG</c> and <c>AREA_SRP</c>.
        /// </remarks>
        public double SolarRadiationArea { get; }

        public double DragCoefficient { get; }

        /// <summary>
        /// Gets the COSPAR international designator (e.g., "1998-067A").
        /// </summary>
        /// <remarks>
        /// This is used for CCSDS OPM OBJECT_ID field.
        /// Format: YYYY-NNNP where YYYY is launch year, NNN is launch number, P is piece.
        /// </remarks>
        public string CosparId { get; }

        /// <summary>
        /// Gets the solar radiation pressure coefficient (Cr).
        /// </summary>
        /// <remarks>
        /// Typically 1.0 (absorbing surface) to 2.0 (reflecting surface); finite and not negative (#800). Default is 1.0.
        /// </remarks>
        public double SolarRadiationCoefficient { get; }

        /// <summary>
        /// Gets the hard-body radius in meters used for conjunction assessment collision probability.
        /// </summary>
        /// <remarks>
        /// Represents the bounding sphere radius for the spacecraft. Combined with the secondary
        /// object's hard-body radius to compute the collision cross-section.
        /// Default is 0.0 (point object).
        /// </remarks>
        public double HardBodyRadius { get; }

        private readonly bool _isFromKernel;
        public override bool IsSpiceBacked => _isFromKernel;

        private bool _isPropagated;

        /// <summary>
        /// Whether a numerical propagation ran on the spacecraft, by any path: <c>Propagate</c>, <c>Scenario.Simulate</c>,
        /// <see cref="BatchPropagator"/> or a <see cref="CentralBodyPropagator"/> built directly (#583: the builder of
        /// 10.x and a propagator built directly left it false before 11.0.0).
        /// </summary>
        public bool IsPropagated => _isPropagated;


        /// <summary>
        /// A spacecraft propagated by the library from <paramref name="initialOrbitalParameters"/>. The NAIF id, the name, the
        /// dry mass and the initial orbit are required; the other values are optional (decisions 70 and 71 of #668, decided by
        /// S. Guillet, 2026-11-23; R10 of the ergonomics review).
        /// </summary>
        /// <param name="naifId">The NAIF id, in [-2147483, -1] (#676): it names the kernels of the spacecraft.</param>
        /// <param name="name">The name of the spacecraft.</param>
        /// <param name="mass">The dry mass, kg: finite and not negative.</param>
        /// <param name="initialOrbitalParameters">The initial orbit, which the propagations start from.</param>
        /// <param name="maxOperatingMass">The maximum operating mass, kg, double.MaxValue by default: informational, finite
        /// and at least <paramref name="mass"/>, checked against the dry mass only (L5-37 of #668), never against the fuel
        /// and the payloads.</param>
        /// <param name="clock">The onboard clock, by default a new clock named Name + "_CLK" at 65536 ticks per second (the
        /// resolution of the CK, <see cref="SpacecraftFrame"/>); not attached to a spacecraft of another NAIF id (#676).
        /// Before 11.0.0 it was required, a null clock throwing <see cref="ArgumentNullException"/>.</param>
        /// <param name="sectionalArea">Mean sectional area, m²: that of the drag, and of the radiation without <paramref name="solarRadiationArea"/></param>
        /// <param name="dragCoefficient">Drag coefficient (Cd), default 2.2 for satellites in free-molecular flow</param>
        /// <param name="cosparId">COSPAR international designator (e.g., "1998-067A")</param>
        /// <param name="solarRadiationCoefficient">Solar radiation pressure coefficient (Cr), default 1.0: typically 1.0 to
        /// 2.0; finite and not negative</param>
        /// <param name="bodyFront">Instance body front axis (default: +Y). Finite and non-zero; must be orthogonal to bodyRight and bodyUp.</param>
        /// <param name="bodyRight">Instance body right axis (default: +X). Finite and non-zero; must be orthogonal to bodyFront and bodyUp.</param>
        /// <param name="bodyUp">Instance body up axis (default: +Z). Finite and non-zero; must be orthogonal to bodyFront and bodyRight.</param>
        /// <param name="hardBodyRadius">Hard-body radius in meters for conjunction assessment, finite and not negative (default 0.0, none): the radius of the spacecraft as a secondary object too (#683)</param>
        /// <param name="solarRadiationArea">Mean area that receives the radiation, m², finite and above 0; null, the default, for <paramref name="sectionalArea"/></param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="naifId"/> is not in [-2147483, -1]
        /// (#676), or, naming it, a value is not finite or out of its range (#800, decision 75 of #668, decided by
        /// S. Guillet, 2026-11-23): <paramref name="mass"/> not negative, <paramref name="maxOperatingMass"/> at least
        /// <paramref name="mass"/>, <paramref name="sectionalArea"/> and <paramref name="solarRadiationArea"/> above 0, <paramref name="dragCoefficient"/>,
        /// <paramref name="solarRadiationCoefficient"/> and <paramref name="hardBodyRadius"/> not negative.</exception>
        /// <exception cref="ArgumentException">Thrown when body axes are not orthogonal or not right-handed, when a body axis
        /// has a magnitude of 0 (the exception names it, #680) or a component that is not finite (the exception names it,
        /// the first of front, right and up; fourth round of #668), or when <paramref name="clock"/> is attached to a spacecraft
        /// of another NAIF id (#676: an SCLK identifies one spacecraft id).</exception>
        public Spacecraft(int naifId, string name, double mass, OrbitalParameters.OrbitalParameters initialOrbitalParameters,
            double maxOperatingMass = double.MaxValue, Clock clock = null, double sectionalArea = 1.0, double dragCoefficient = 2.2,
            string cosparId = null, double solarRadiationCoefficient = 1.0, Vector3? bodyFront = null, Vector3? bodyRight = null,
            Vector3? bodyUp = null, double hardBodyRadius = 0.0, double? solarRadiationArea = null) : base(
            naifId, name, CheckedPhysicalProperties(mass, maxOperatingMass, sectionalArea, dragCoefficient, solarRadiationCoefficient, hardBodyRadius, solarRadiationArea),
            initialOrbitalParameters)
        {
            if (naifId >= 0) throw new ArgumentOutOfRangeException(nameof(naifId));
            CheckFrameIdRange(naifId);
            MaxOperatingMass = maxOperatingMass;
            Clock = clock ?? new Clock(name + "_CLK", DefaultClockResolution);
            Clock.CheckAttachableTo(naifId, name);
            Frame = new SpacecraftFrame(this);
            SectionalArea = sectionalArea;
            SolarRadiationArea = solarRadiationArea ?? sectionalArea;
            DragCoefficient = dragCoefficient;
            CosparId = cosparId;
            SolarRadiationCoefficient = solarRadiationCoefficient;
            HardBodyRadius = hardBodyRadius;

            BodyFront = CheckedBodyAxis(bodyFront, Vector3.VectorY, nameof(bodyFront));
            BodyRight = CheckedBodyAxis(bodyRight, Vector3.VectorX, nameof(bodyRight));
            BodyUp = CheckedBodyAxis(bodyUp, Vector3.VectorZ, nameof(bodyUp));

            if (bodyFront.HasValue || bodyRight.HasValue || bodyUp.HasValue)
            {
                ValidateBodyAxes();
            }

            // After every check, so that a constructor that throws leaves the clock free and lists nothing (#676)
            Clock.AttachSpacecraft(this);
            RegisterWithObserver();
        }

        /// <summary>
        /// The resolution of the default clock of a propagated spacecraft, ticks per second: that of the CK the library
        /// writes (<see cref="SpacecraftFrame"/>), the resolution most explicit clocks took before 11.0.0.
        /// </summary>
        internal const uint DefaultClockResolution = 65536;

        /// <summary>
        /// Creates a kernel-backed spacecraft whose ephemeris and orientation come from loaded SPK/CK kernels.
        /// Its initial orbital parameters are its state at <paramref name="epoch"/> relative to
        /// <paramref name="centerOfMotion"/>, the Earth by default (#620: the Solar System barycentre before 11.0.0); SPICE
        /// chains the segments to that centre. The conjunction analysis takes this centre as the observer of a protected
        /// spacecraft, so its RTN axes are those of the orbit about it.
        /// </summary>
        /// <param name="naifId">NAIF ID, in [-2147483, -1] (#676)</param>
        /// <param name="name">Spacecraft name</param>
        /// <param name="epoch">Epoch for initial state lookup (defaults to J2000 TDB)</param>
        /// <param name="mass">Dry mass in kg</param>
        /// <param name="maxOperatingMass">Maximum operating mass in kg, informational: checked against the dry mass only
        /// (<c>maximumOperatingMass</c> before 11.0.0, decision 71 of #668)</param>
        /// <param name="clock">Onboard clock (defaults to a new clock named Name + "_CLK" at 256 ticks per second, as before
        /// 11.0.0); not attached to a spacecraft of another NAIF id (#676)</param>
        /// <param name="sectionalArea">Mean sectional area in m²: that of the drag, and of the radiation without <paramref name="solarRadiationArea"/></param>
        /// <param name="dragCoefficient">Drag coefficient (Cd) (<c>dragCoeff</c> before 11.0.0)</param>
        /// <param name="cosparId">COSPAR international designator</param>
        /// <param name="solarRadiationCoefficient">Solar radiation pressure coefficient (Cr) (<c>solarRadiationCoeff</c>
        /// before 11.0.0)</param>
        /// <param name="hardBodyRadius">Hard-body radius in meters for conjunction assessment, finite and not negative (default 0.0, none): the radius of the spacecraft as a secondary object too (#683)</param>
        /// <param name="centerOfMotion">The centre of the initial orbital parameters, the Earth when null; the Solar System
        /// barycentre, or any body the loaded kernels chain to, may be given.</param>
        /// <param name="solarRadiationArea">Mean area that receives the radiation, m², finite and above 0; null, the default, for <paramref name="sectionalArea"/></param>
        /// <exception cref="InvalidOperationException">The loaded kernels give no state of the spacecraft relative to
        /// <paramref name="centerOfMotion"/> at <paramref name="epoch"/> (#454).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="naifId"/> is not in [-2147483, -1]
        /// (#676), or, naming it, a value is not finite or out of its range, checked before the kernels are read, as by the
        /// other constructor (#800, decision 75 of #668, decided by S. Guillet, 2026-11-23; before, only the hard-body
        /// radius, #683): <paramref name="mass"/> not negative, <paramref name="maxOperatingMass"/> at least
        /// <paramref name="mass"/>, <paramref name="sectionalArea"/> and <paramref name="solarRadiationArea"/> above 0, <paramref name="dragCoefficient"/>,
        /// <paramref name="solarRadiationCoefficient"/> and <paramref name="hardBodyRadius"/> not negative.</exception>
        /// <exception cref="ArgumentException"><paramref name="clock"/> is attached to a spacecraft of another NAIF id
        /// (#676).</exception>
        /// <remarks>
        /// Its frame (<see cref="Frame"/>) is read from SPICE as the frame the loaded frame kernels define for the id
        /// NaifId × 1000, whatever its name; <see cref="Frame.Name"/> stays <c>Name + "_FRAME"</c>, and is handed to SPICE
        /// when no loaded kernel defines that id (#676).
        /// </remarks>
        public Spacecraft(int naifId, string name,
            Time? epoch = null, double mass = 0.0, double maxOperatingMass = double.MaxValue,
            Clock clock = null, double sectionalArea = 1.0, double dragCoefficient = 2.2,
            string cosparId = null, double solarRadiationCoefficient = 1.0, double hardBodyRadius = 0.0,
            CelestialItem centerOfMotion = null, double? solarRadiationArea = null)
            : base(naifId, name, CheckedPhysicalProperties(mass, maxOperatingMass, sectionalArea, dragCoefficient, solarRadiationCoefficient, hardBodyRadius, solarRadiationArea),
                ReadKernelInitialState(naifId, name, epoch ?? TimeSystem.Time.J2000Tdb, centerOfMotion, clock))
        {
            _isFromKernel = true;
            MaxOperatingMass = maxOperatingMass;
            Clock = clock ?? new Clock(name + "_CLK", 256);
            Frame = new SpacecraftFrame(this);
            SectionalArea = sectionalArea;
            SolarRadiationArea = solarRadiationArea ?? sectionalArea;
            DragCoefficient = dragCoefficient;
            CosparId = cosparId;
            SolarRadiationCoefficient = solarRadiationCoefficient;
            HardBodyRadius = hardBodyRadius;
            BodyFront = Vector3.VectorY;
            BodyRight = Vector3.VectorX;
            BodyUp = Vector3.VectorZ;

            // After every check, so that a constructor that throws leaves the clock free and lists nothing (#676)
            Clock.AttachSpacecraft(this);
            RegisterWithObserver();
        }

        /// <summary>
        /// The smallest NAIF id of a spacecraft: its frame id, NaifId × 1000 (<see cref="SpacecraftFrame"/>), is an int
        /// down to -2147483000 (#676).
        /// </summary>
        internal const int MinimumNaifId = -2147483;

        // A NAIF id below MinimumNaifId has no frame id in an int: before #676 NaifId × 1000 wrapped around, a positive id
        // from -2147484 to -4294967
        private static void CheckFrameIdRange(int naifId)
        {
            if (naifId < MinimumNaifId)
            {
                throw new ArgumentOutOfRangeException(nameof(naifId), naifId,
                    $"A spacecraft NAIF id is in [{MinimumNaifId}, -1]: its frame id, NaifId × 1000, must be an int.");
            }
        }

        // The physical properties of both constructors, finite and in their ranges (#800, decision 75 of #668, decided by
        // S. Guillet, 2026-11-23): a NaN passed the comparisons (ThrowIfNegative rejected double.NaN through its sign bit
        // only), an infinity passed them, and the kernel-backed constructor checked none. A base-call argument, so that it
        // runs before the base's own check of the mass and before the kernel-backed constructor reads the kernels. Returns
        // the mass
        private static double CheckedPhysicalProperties(double mass, double maxOperatingMass, double sectionalArea,
            double dragCoefficient, double solarRadiationCoefficient, double hardBodyRadius, double? solarRadiationArea)
        {
            if (!double.IsFinite(mass) || mass < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(mass), mass, "The dry mass must be finite and not negative.");
            }

            if (!double.IsFinite(maxOperatingMass) || maxOperatingMass < mass)
            {
                throw new ArgumentOutOfRangeException(nameof(maxOperatingMass), maxOperatingMass,
                    $"The maximum operating mass must be finite and at least the dry mass, {mass} kg.");
            }

            if (!double.IsFinite(sectionalArea) || sectionalArea <= 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(sectionalArea), sectionalArea, "The sectional area must be finite and above 0.");
            }

            if (solarRadiationArea is { } radiationArea && (!double.IsFinite(radiationArea) || radiationArea <= 0.0))
            {
                throw new ArgumentOutOfRangeException(nameof(solarRadiationArea), radiationArea, "The solar radiation area must be finite and above 0.");
            }

            if (!double.IsFinite(dragCoefficient) || dragCoefficient < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(dragCoefficient), dragCoefficient, "The drag coefficient must be finite and not negative.");
            }

            if (!double.IsFinite(solarRadiationCoefficient) || solarRadiationCoefficient < 0.0)
            {
                throw new ArgumentOutOfRangeException(nameof(solarRadiationCoefficient), solarRadiationCoefficient,
                    "The solar radiation pressure coefficient must be finite and not negative.");
            }

            ThrowIfInvalidHardBodyRadius(hardBodyRadius, nameof(hardBodyRadius));
            return mass;
        }

        // A hard-body radius is finite and not negative, 0 for none (#683: the conjunction analysis reads the radius of a
        // secondary): the rule of the constructors and of the radius options of the conjunction analysis
        internal static void ThrowIfInvalidHardBodyRadius(double hardBodyRadius, string paramName)
        {
            if (!double.IsFinite(hardBodyRadius) || hardBodyRadius < 0.0)
            {
                throw new ArgumentOutOfRangeException(paramName, hardBodyRadius,
                    "The hard-body radius must be finite and not negative.");
            }
        }

        // The unit vector of a given body axis, or the default; an axis of magnitude 0 has no direction (#680: zero axes were
        // accepted when the dot products of ValidateBodyAxes all vanished), nor has an axis with a component that is not
        // finite (fourth round of #668: it was normalized to NaN components, which every comparison of ValidateBodyAxes let
        // through)
        private static Vector3 CheckedBodyAxis(Vector3? axis, Vector3 defaultAxis, string paramName)
        {
            if (!axis.HasValue)
            {
                return defaultAxis;
            }

            Vector3.ThrowIfNoDirection(axis.Value, "A body axis", paramName);
            return axis.Value.NormalizeOrZero();
        }

        private void ValidateBodyAxes()
        {
            const double tolerance = 1e-10;

            // Check orthogonality
            if (System.Math.Abs(BodyFront.Dot(BodyRight)) > tolerance)
                throw new ArgumentException("Body axes must be orthogonal: BodyFront and BodyRight are not perpendicular.");
            if (System.Math.Abs(BodyFront.Dot(BodyUp)) > tolerance)
                throw new ArgumentException("Body axes must be orthogonal: BodyFront and BodyUp are not perpendicular.");
            if (System.Math.Abs(BodyRight.Dot(BodyUp)) > tolerance)
                throw new ArgumentException("Body axes must be orthogonal: BodyRight and BodyUp are not perpendicular.");

            // Check right-handedness: Right x Front should equal Up
            var cross = BodyRight.Cross(BodyFront);
            if ((cross - BodyUp).Magnitude() > tolerance)
                throw new ArgumentException("Body axes must form a right-handed coordinate system: BodyRight x BodyFront must equal BodyUp.");
        }

        /// <summary>
        /// Adds a circular instrument to the spacecraft and returns it (decision 72 of #668, decided by S. Guillet,
        /// 2026-11-23; before 11.0.0 the method returned nothing and took the id and the model first).
        /// </summary>
        /// <param name="name">The name of the instrument, unique on the spacecraft on its invariant upper-cased form</param>
        /// <param name="fieldOfView">The half-angle of the circle, rad: finite and positive</param>
        /// <param name="boresight">The boresight, in the instrument frame: finite components, a non-zero magnitude</param>
        /// <param name="refVector">The reference vector, in the instrument frame: finite components, a non-zero magnitude,
        /// not parallel to the boresight</param>
        /// <param name="orientation">The Euler angles (x, y, z) in radians about the axes 1, 2, 3 of the frame kernel, finite:
        /// <see cref="Instrument.Orientation"/>; zero by default, the instrument frame the spacecraft frame</param>
        /// <param name="naifId">The NAIF id of the instrument; by default the smallest free NaifId × 1000 − n, n in
        /// [1, 999] (NAIF IDs Required Reading, "Instruments"). Required on a kernel-backed spacecraft</param>
        /// <param name="model">The model of the instrument, informational; null by default</param>
        /// <returns>The instrument added.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="naifId"/> is null on a kernel-backed spacecraft
        /// (decision 73 of #668): <c>gftfov</c> reads the instrument kernel loaded under the id, and a default id could
        /// read another instrument of the mission's kernel.</exception>
        /// <exception cref="InvalidOperationException"><paramref name="naifId"/> is null and no id NaifId × 1000 − n,
        /// n in [1, 999], is free (or an int): pass <paramref name="naifId"/>.</exception>
        /// <exception cref="ArgumentException">Naming the parameter: <paramref name="naifId"/> is the id of another
        /// instrument of the spacecraft, or, on a managed spacecraft, its NAIF id, whose body code both frame kernels would
        /// map (#870, step 8b of #850); <paramref name="name"/> has the invariant upper-cased form of the name of another
        /// of its instruments (decision 74 of #668: both kernels would assign FRAME_&lt;SPACECRAFT&gt;_&lt;INSTRUMENT&gt;,
        /// and write the same file on a case-insensitive file system), is FRAME in any case, whose frame
        /// &lt;SPACECRAFT&gt;_FRAME is the spacecraft's own (#812, step 8 of #850; a kernel-backed spacecraft excepted, whose
        /// frame kernel the library does not write), or is empty; the field of view is not a finite
        /// positive number, the boresight or the reference vector has a component that is not finite or a magnitude of 0,
        /// or the reference vector is parallel to the boresight: the fields CSPICE's <c>getfov</c> rejects (#707); or an
        /// Euler angle of <paramref name="orientation"/> is not finite (#715).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="naifId"/> is not negative, or is the id of the
        /// spacecraft frame, NaifId × 1000, which the instrument frame kernel would define relative to itself
        /// (#676).</exception>
        public CircularInstrument AddCircularInstrument(string name, double fieldOfView, in Vector3 boresight, in Vector3 refVector,
            in Vector3 orientation = default, int? naifId = null, string model = null)
        {
            int id = InstrumentIdToAdd(naifId, name);
            return AddInstrument(new CircularInstrument(this, id, name, model, fieldOfView, boresight, refVector, orientation));
        }

        /// <summary>
        /// Adds a rectangular instrument to the spacecraft and returns it (decision 72 of #668, decided by S. Guillet,
        /// 2026-11-23; before 11.0.0 the method returned nothing and took the id and the model first).
        /// </summary>
        /// <param name="name">The name of the instrument, unique on the spacecraft on its invariant upper-cased form</param>
        /// <param name="fieldOfView">The half-angle in the plane of the boresight and the reference vector
        /// (<c>FOV_REF_ANGLE</c>), rad: finite and positive</param>
        /// <param name="crossAngle">The half-angle across that plane (<c>FOV_CROSS_ANGLE</c>), rad: finite and positive</param>
        /// <param name="boresight">The boresight, in the instrument frame: finite components, a non-zero magnitude</param>
        /// <param name="refVector">The reference vector, in the instrument frame: finite components, a non-zero magnitude,
        /// not parallel to the boresight</param>
        /// <param name="orientation">The Euler angles (x, y, z) in radians about the axes 1, 2, 3 of the frame kernel, finite:
        /// <see cref="Instrument.Orientation"/>; zero by default, the instrument frame the spacecraft frame</param>
        /// <param name="naifId">The NAIF id of the instrument; by default the smallest free NaifId × 1000 − n, n in
        /// [1, 999] (NAIF IDs Required Reading, "Instruments"). Required on a kernel-backed spacecraft</param>
        /// <param name="model">The model of the instrument, informational; null by default</param>
        /// <returns>The instrument added.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="naifId"/> is null on a kernel-backed spacecraft
        /// (decision 73 of #668): <c>gftfov</c> reads the instrument kernel loaded under the id, and a default id could
        /// read another instrument of the mission's kernel.</exception>
        /// <exception cref="InvalidOperationException"><paramref name="naifId"/> is null and no id NaifId × 1000 − n,
        /// n in [1, 999], is free (or an int): pass <paramref name="naifId"/>.</exception>
        /// <exception cref="ArgumentException">Naming the parameter: <paramref name="naifId"/> is the id of another
        /// instrument of the spacecraft, or, on a managed spacecraft, its NAIF id, whose body code both frame kernels would
        /// map (#870, step 8b of #850); <paramref name="name"/> has the invariant upper-cased form of the name of another
        /// of its instruments (decision 74 of #668: both kernels would assign FRAME_&lt;SPACECRAFT&gt;_&lt;INSTRUMENT&gt;,
        /// and write the same file on a case-insensitive file system), is FRAME in any case, whose frame
        /// &lt;SPACECRAFT&gt;_FRAME is the spacecraft's own (#812, step 8 of #850; a kernel-backed spacecraft excepted, whose
        /// frame kernel the library does not write), or is empty; the field of view is not a finite
        /// positive number, the boresight or the reference vector has a component that is not finite or a magnitude of 0,
        /// or the reference vector is parallel to the boresight: the fields CSPICE's <c>getfov</c> rejects (#707); or an
        /// Euler angle of <paramref name="orientation"/> is not finite (#715).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="naifId"/> is not negative, or is the id of the
        /// spacecraft frame, NaifId × 1000, which the instrument frame kernel would define relative to itself (#676); or
        /// <paramref name="crossAngle"/> is not a finite positive number: SPICE cannot read a NaN or an infinity in the
        /// kernel (#707), and a cross angle of 0 or −0 is a field of no width (#715).</exception>
        public RectangularInstrument AddRectangularInstrument(string name, double fieldOfView, double crossAngle, in Vector3 boresight,
            in Vector3 refVector, in Vector3 orientation = default, int? naifId = null, string model = null)
        {
            int id = InstrumentIdToAdd(naifId, name);
            return AddInstrument(new RectangularInstrument(this, id, name, model, fieldOfView, crossAngle, boresight, refVector, orientation));
        }

        /// <summary>
        /// Adds a elliptical instrument to the spacecraft and returns it (decision 72 of #668, decided by S. Guillet,
        /// 2026-11-23; before 11.0.0 the method returned nothing and took the id and the model first).
        /// </summary>
        /// <param name="name">The name of the instrument, unique on the spacecraft on its invariant upper-cased form</param>
        /// <param name="fieldOfView">The half-angle in the plane of the boresight and the reference vector
        /// (<c>FOV_REF_ANGLE</c>), rad: finite and positive</param>
        /// <param name="crossAngle">The half-angle across that plane (<c>FOV_CROSS_ANGLE</c>), rad: finite and positive</param>
        /// <param name="boresight">The boresight, in the instrument frame: finite components, a non-zero magnitude</param>
        /// <param name="refVector">The reference vector, in the instrument frame: finite components, a non-zero magnitude,
        /// not parallel to the boresight</param>
        /// <param name="orientation">The Euler angles (x, y, z) in radians about the axes 1, 2, 3 of the frame kernel, finite:
        /// <see cref="Instrument.Orientation"/>; zero by default, the instrument frame the spacecraft frame</param>
        /// <param name="naifId">The NAIF id of the instrument; by default the smallest free NaifId × 1000 − n, n in
        /// [1, 999] (NAIF IDs Required Reading, "Instruments"). Required on a kernel-backed spacecraft</param>
        /// <param name="model">The model of the instrument, informational; null by default</param>
        /// <returns>The instrument added.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="naifId"/> is null on a kernel-backed spacecraft
        /// (decision 73 of #668): <c>gftfov</c> reads the instrument kernel loaded under the id, and a default id could
        /// read another instrument of the mission's kernel.</exception>
        /// <exception cref="InvalidOperationException"><paramref name="naifId"/> is null and no id NaifId × 1000 − n,
        /// n in [1, 999], is free (or an int): pass <paramref name="naifId"/>.</exception>
        /// <exception cref="ArgumentException">Naming the parameter: <paramref name="naifId"/> is the id of another
        /// instrument of the spacecraft, or, on a managed spacecraft, its NAIF id, whose body code both frame kernels would
        /// map (#870, step 8b of #850); <paramref name="name"/> has the invariant upper-cased form of the name of another
        /// of its instruments (decision 74 of #668: both kernels would assign FRAME_&lt;SPACECRAFT&gt;_&lt;INSTRUMENT&gt;,
        /// and write the same file on a case-insensitive file system), is FRAME in any case, whose frame
        /// &lt;SPACECRAFT&gt;_FRAME is the spacecraft's own (#812, step 8 of #850; a kernel-backed spacecraft excepted, whose
        /// frame kernel the library does not write), or is empty; the field of view is not a finite
        /// positive number, the boresight or the reference vector has a component that is not finite or a magnitude of 0,
        /// or the reference vector is parallel to the boresight: the fields CSPICE's <c>getfov</c> rejects (#707); or an
        /// Euler angle of <paramref name="orientation"/> is not finite (#715).</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="naifId"/> is not negative, or is the id of the
        /// spacecraft frame, NaifId × 1000, which the instrument frame kernel would define relative to itself (#676); or
        /// <paramref name="crossAngle"/> is not a finite positive number: SPICE cannot read a NaN or an infinity in the
        /// kernel (#707), and a cross angle of 0 or −0 is a field of no width (#715).</exception>
        public EllipticalInstrument AddEllipticalInstrument(string name, double fieldOfView, double crossAngle, in Vector3 boresight,
            in Vector3 refVector, in Vector3 orientation = default, int? naifId = null, string model = null)
        {
            int id = InstrumentIdToAdd(naifId, name);
            return AddInstrument(new EllipticalInstrument(this, id, name, model, fieldOfView, crossAngle, boresight, refVector, orientation));
        }

        // The checks of Add*Instrument, before the instrument is built, in the order of lot L5b (decisions 72 to 74 of
        // #668, decided by S. Guillet, 2026-11-23): a kernel-backed spacecraft requires the id, then the id (given, or the
        // smallest free NaifId × 1000 − n), then a duplicate id, then a name of the invariant upper-cased form of another's, then a name
        // whose frame the spacecraft's own frame kernel defines (#812).
        // The value checks stay in the constructor of Instrument. Returns the id of the instrument to build
        private int InstrumentIdToAdd(int? naifId, string name)
        {
            if (naifId == null && IsSpiceBacked)
            {
                throw new ArgumentNullException(nameof(naifId),
                    $"An instrument of the kernel-backed spacecraft {Name} ({NaifId}) takes its NAIF id: the field-of-view search (gftfov) reads the instrument kernel loaded under it, and a default id could read another instrument of the mission's kernel.");
            }

            int id = naifId ?? DefaultInstrumentId();
            if (_instruments.Any(x => x.NaifId == id))
            {
                throw new ArgumentException(
                    $"The NAIF id {id} is the id of the instrument {_instruments.First(x => x.NaifId == id).Name} of {Name} ({NaifId}): an instrument id names one instrument.",
                    nameof(naifId));
            }

            // Two names of one upper-cased form write the same kernel variable FRAME_<SPACECRAFT>_<INSTRUMENT> and the same
            // file on a case-insensitive file system (decision 74 of #668); the writers upper-case invariantly too (#798)
            string upper = string.IsNullOrEmpty(name) ? null : name.ToUpperInvariant();
            var sameName = upper == null ? null : _instruments.FirstOrDefault(x => x.Name.ToUpperInvariant() == upper);
            if (sameName != null)
            {
                throw new ArgumentException(
                    $"The instrument name {name} has the upper-cased form of the name of the instrument {sameName.Name} ({sameName.NaifId}) of {Name}: both frame kernels would assign FRAME_{Name.ToUpperInvariant()}_{upper}, and both kernels would be the same file on a case-insensitive file system. Give the instrument another name.",
                    nameof(name));
            }

            // The instrument's frame <SPACECRAFT>_<INSTRUMENT> must be no name the spacecraft's own frame kernel defines: an
            // instrument named FRAME would define the spacecraft's frame <SPACECRAFT>_FRAME again under its own id, and SPICE
            // read whichever kernel it loads last (#812, step 8 of #850)
            var conflict = upper == null
                ? null
                : Kernels.KernelSetNames.FindConflict(Kernels.KernelSetNames.OfSpacecraft(this)
                    .Concat(Kernels.KernelSetNames.OfInstrument(this, name, id, new object())));
            if (conflict != null && conflict.Value.First.Name == conflict.Value.Second.Name)
            {
                throw new ArgumentException(
                    $"The instrument name {name} cannot be given on {Name}: {Kernels.KernelSetNames.Describe(conflict.Value.First, conflict.Value.Second)}. Give the instrument another name.",
                    nameof(name));
            }

            // Nor a code it defines: an instrument given the NAIF id of its spacecraft would map the body code of the
            // spacecraft to the instrument's name too, and SPICE name the spacecraft from whichever kernel it loads last
            // (#870, step 8b of #850; the spacecraft's frame id keeps the ArgumentOutOfRangeException of the constructor of the
            // instrument, #676)
            if (conflict != null && id != Frame.Id)
            {
                throw new ArgumentException(
                    $"The instrument id {id} cannot be given on {Name}: {Kernels.KernelSetNames.Describe(conflict.Value.First, conflict.Value.Second)}. Give the instrument another id.",
                    nameof(naifId));
            }

            return id;
        }

        // The smallest free NaifId × 1000 − n, n in [1, 999], that is an int (NAIF IDs Required Reading, "Instruments";
        // n ≤ 648 at -2147483), computed in long (decision 72 of #668)
        private int DefaultInstrumentId()
        {
            long frameId = (long)NaifId * 1000L;
            for (int n = 1; n <= 999; n++)
            {
                long candidate = frameId - n;
                if (candidate < int.MinValue)
                {
                    break;
                }

                if (_instruments.All(x => x.NaifId != candidate))
                {
                    return (int)candidate;
                }
            }

            throw new InvalidOperationException(
                $"No NAIF id NaifId × 1000 − n, n in [1, 999], is free on {Name} ({NaifId}): pass the instrument's naifId.");
        }

        private T AddInstrument<T>(T instrument) where T : Instrument
        {
            // The id was checked free before the instrument was built
            _instruments.Add(instrument);
            return instrument;
        }

        /// <summary>
        /// Adds an engine to the spacecraft and returns it (decision 76 of #668, decided by S. Guillet, 2026-11-23: it
        /// returned nothing before 11.0.0).
        /// </summary>
        /// <param name="engine">The engine, on a tank added to the spacecraft</param>
        /// <returns><paramref name="engine"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="engine"/> is null.</exception>
        /// <exception cref="ArgumentException">Naming <paramref name="engine"/>: its fuel tank is not one of the tanks added
        /// to the spacecraft (#676, #586; an unknown tank threw <see cref="InvalidOperationException"/> before 11.0.0), the
        /// engine is already added, or another engine of the spacecraft has its name, compared ordinally (decision 76 of
        /// #668).</exception>
        public Engine AddEngine(Engine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            if (!HoldsFuelTank(engine.FuelTank))
            {
                // ArgumentException, the call receiving the faulty engine (#676, decided by S. Guillet, 2026-11-14)
                throw new ArgumentException(
                    $"Unknown fuel tank, you must add fuel tank to spacecraft before add engine: the fuel tank {engine.FuelTank.Name}{SerialOf(engine.FuelTank.SerialNumber)} of the engine {engine.Name} is not a tank of {Name}.",
                    nameof(engine));
            }

            if (HoldsEngine(engine))
            {
                throw new ArgumentException($"The engine {engine.Name} is already added to {Name}.", nameof(engine));
            }

            if (_engines.Any(x => x.Name == engine.Name))
            {
                throw new ArgumentException(
                    $"{Name} already holds an engine named {engine.Name}: the engines of a spacecraft have one name each (decision 76 of #668).",
                    nameof(engine));
            }

            _engines.Add(engine);
            return engine;
        }

        /// <summary>
        /// Adds a fuel tank to the spacecraft and returns it (decision 76 of #668, decided by S. Guillet, 2026-11-23: it
        /// returned nothing before 11.0.0).
        /// </summary>
        /// <param name="fuelTank">The tank, held by no other spacecraft</param>
        /// <returns><paramref name="fuelTank"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="fuelTank"/> is null.</exception>
        /// <exception cref="ArgumentException">Naming <paramref name="fuelTank"/>: the tank is already added, another tank of
        /// the spacecraft has its name, compared ordinally (decision 76 of #668; checked before the tank is attached, so a
        /// refused tank stays free for another spacecraft), or the tank is held by another spacecraft: a tank belongs to one
        /// spacecraft (#676, #586; before, it moved to this one without an error).</exception>
        public FuelTank AddFuelTank(FuelTank fuelTank)
        {
            if (fuelTank == null) throw new ArgumentNullException(nameof(fuelTank));
            if (HoldsFuelTank(fuelTank))
            {
                throw new ArgumentException($"The fuel tank {fuelTank.Name} is already added to {Name}.", nameof(fuelTank));
            }

            // Before the attach, which is never released: a tank refused after it would be held by no list (IC-16 of lot L5b)
            if (_fuelTanks.Any(x => x.Name == fuelTank.Name))
            {
                throw new ArgumentException(
                    $"{Name} already holds a fuel tank named {fuelTank.Name}: the tanks of a spacecraft have one name each (decision 76 of #668).",
                    nameof(fuelTank));
            }

            // Attached atomically, so that one spacecraft takes a tank added to several at once (#676)
            var holder = fuelTank.AttachSpacecraft(this);
            if (!ReferenceEquals(holder, this))
            {
                throw new ArgumentException(
                    $"The fuel tank {fuelTank.Name}{SerialOf(fuelTank.SerialNumber)} belongs to the spacecraft {holder.Name} ({holder.NaifId}): a tank belongs to one spacecraft.",
                    nameof(fuelTank));
            }

            _fuelTanks.Add(fuelTank);
            return fuelTank;
        }

        // " (serial number s)" for a component given a serial number, nothing otherwise (decision 76 of #668: optional)
        private static string SerialOf(string serialNumber) =>
            string.IsNullOrEmpty(serialNumber) ? string.Empty : $" (serial number {serialNumber})";

        // Whether the tank is one of the tanks of the spacecraft: FuelTank compares by reference since 11.0.0 (decision 76 of
        // #668; by value before, so the check compared references, #676)
        private bool HoldsFuelTank(FuelTank fuelTank) => _fuelTanks.Contains(fuelTank);

        // Whether the engine is one of the engines of the spacecraft: Engine compares by reference since 11.0.0 (decisions 76
        // and 92 of #668)
        private bool HoldsEngine(Engine engine) => _engines.Contains(engine);

        /// <summary>
        /// Checks, before a propagation, that each impulse of the chain given an engine draws on an engine of this spacecraft: an engine of
        /// <see cref="Engines"/>, added with <see cref="AddEngine"/>, compared by reference (decision 92 of #668, decided by
        /// S. Guillet, 2026-11-23: before, the tank alone was checked, so an engine built on the spacecraft's tank and never
        /// added ran), whose fuel tank is one of the tank instances of the spacecraft and is held by this instance (#676,
        /// #586). Without the tank check, an impulse on a tank of no spacecraft threw a <see cref="NullReferenceException"/>
        /// during the run, one on another spacecraft's tank burnt that spacecraft's fuel, and an attitude took the body axes
        /// of the other spacecraft, or the static ones. And that each is in the plan of this spacecraft
        /// (<see cref="SetManeuvers"/>): the run's re-check of the claim (decision 46 of #668, decided by S. Guillet,
        /// 2026-11-23). Then it resolves, writing nothing, the engine and the centre the run gives each maneuver of the plan
        /// (decisions 61, 63 and 64 of #668, decided by S. Guillet, 2026-11-23): see <see cref="ResolveManeuver"/>.
        /// </summary>
        /// <returns>The maneuvers of the plan, from its head, each with the engine (null for an attitude) and the centre
        /// (null for the central body of the run) the run writes on it right after its re-arm.</returns>
        /// <exception cref="InvalidOperationException">A maneuver draws on an engine that is not one of this spacecraft's
        /// engines or on a tank that is not this spacecraft's, or points an instrument of another spacecraft (#797, decision 66
        /// of #668, decided by S. Guillet, 2026-11-23), or is not in its plan, or its engine or its centre cannot be inferred
        /// (decision 64), or it is an impulse given a centre whose GM is not finite and above 0 (#863, decided by S. Guillet,
        /// 2026-12-05); nothing changes.</exception>
        internal IReadOnlyList<(Maneuver.Maneuver Maneuver, Engine Engine, CelestialItem Center)> CheckManeuverEngines()
        {
            foreach (var maneuver in Maneuver.Maneuver.Chain(PlanHead).Concat(Maneuver.Maneuver.Chain(StandbyManeuver)))
            {
                if (EngineError(maneuver) is { } engineError)
                {
                    throw new InvalidOperationException(engineError);
                }

                if (InstrumentError(maneuver) is { } instrumentError)
                {
                    throw new InvalidOperationException(instrumentError);
                }

                if (!ReferenceEquals(maneuver.PlanOwner, this))
                {
                    throw new InvalidOperationException(
                        $"The {maneuver.GetType().Name} in the maneuver chain of {Name} ({NaifId}) is not in its plan: a plan is linked " +
                        "by SetManeuvers only. Set the plan with SetManeuvers.");
                }
            }

            var resolved = new List<(Maneuver.Maneuver, Engine, CelestialItem)>();
            foreach (var maneuver in Maneuver.Maneuver.Chain(PlanHead))
            {
                var (engine, center) = ResolveManeuver(maneuver);
                resolved.Add((maneuver, engine, center));
            }

            return resolved;
        }

        /// <summary>
        /// The engine and the centre a run gives <paramref name="maneuver"/>, resolved from the values it was given,
        /// never from those a run wrote (IC-1 of lot L5b of #668), writing nothing (decisions 61, 63 and 64 of #668, decided
        /// by S. Guillet, 2026-11-23): for an impulse, the engine it was given, else the only engine of
        /// <see cref="Engines"/> (decision 92); for every maneuver, the centre it was given, else the observer of the
        /// initial orbit of this spacecraft when it is a celestial body other than a star, else, for a law that does not
        /// read its centre (all its targets library <see cref="Maneuver.CelestialAttitudeTarget"/>s), null, the central body of the
        /// run (decision 99 of #668, decided by S. Guillet, 2026-11-24).
        /// </summary>
        /// <exception cref="InvalidOperationException">An impulse given no engine on a spacecraft of no engine or of
        /// several, or a law that reads its centre given none where it cannot be inferred (SSB mode: the observer is a
        /// star or a barycentre), or an impulse whose inferred centre breaks its rule (an apogee below the equatorial radius
        /// of the centre, decision 68 of #668), or an impulse given a centre whose GM is not finite and above 0 (#863, decided
        /// by S. Guillet, 2026-12-05: before, it ran with a NaN or zero delta-V).</exception>
        internal (Engine Engine, CelestialItem Center) ResolveManeuver(Maneuver.Maneuver maneuver)
        {
            Engine engine = null;
            if (maneuver is Maneuver.ImpulseManeuver impulse)
            {
                engine = impulse.GivenEngine;
                if (engine == null)
                {
                    if (_engines.Count != 1)
                    {
                        string held = _engines.Count == 0
                            ? "holds no engine"
                            : $"holds {_engines.Count} engines ({string.Join(", ", _engines.Select(x => x.Name))})";
                        throw new InvalidOperationException(
                            $"The {maneuver.GetType().Name} of {Name} ({NaifId}) was given no engine, and {Name} {held}: the engine is inferred only " +
                            $"when the spacecraft holds one (decisions 61 and 64 of #668). Pass engine: to the constructor of the maneuver, an engine of {Name}.");
                    }

                    engine = _engines.First();
                }
            }

            var center = maneuver.GivenCenter ?? InferredCenter;
            if (center == null && maneuver.ReadsCenter)
            {
                string observer = InitialOrbitalParameters?.Observer is INaifObject named ? named.Name : "none";
                throw new InvalidOperationException(
                    $"The {maneuver.GetType().Name} of {Name} ({NaifId}) was given no maneuverCenter, and the centre cannot be inferred: the observer " +
                    $"of the initial orbit of {Name}, {observer}, is not a celestial body other than a star (SSB mode), and the law reads its centre " +
                    "(an impulse, an orbital direction, a user target or a user attitude; decisions 61, 64 and 99 of #668). Give maneuverCenter to the " +
                    "constructor of the maneuver.");
            }

            // The GM of the centre given to an impulse, which computes its delta-V from the orbit about it (#863, decided by
            // S. Guillet, 2026-12-05: before, a centre of GM 0 ran with a NaN or zero delta-V); an inferred centre is the
            // observer of the initial orbit, the central body of the run, whose GM the propagation checks
            if (maneuver.GivenCenter is { } givenCenter && maneuver is Maneuver.ImpulseManeuver &&
                !OrbitalParameters.OrbitalParameters.IsGravitationalParameter(givenCenter.GM))
            {
                throw new InvalidOperationException(
                    $"The {maneuver.GetType().Name} of {Name} ({NaifId}) was given the maneuverCenter {givenCenter.Name} ({givenCenter.NaifId}), whose GM, " +
                    $"{givenCenter.GM} m^3/s^2, is not finite and above 0, where an impulse computes its delta-V from the orbit about its centre: " +
                    $"a Lagrange point has none, and for a body read from the kernels the kernel pool holds no BODY{givenCenter.NaifId}_GM. " +
                    "Give a maneuverCenter with a GM, or load a GM kernel such as gm_de440.tpc.");
            }

            // The rule of the centre of an impulse (the apogee of an ApogeeHeightManeuver above the surface, decision 68 of
            // #668): checked by the constructor for a given centre, here for an inferred one, with the exception of the
            // chain checks (L5-27 as amended)
            if (maneuver.GivenCenter == null && center != null && maneuver is Maneuver.ImpulseManeuver checkedImpulse &&
                checkedImpulse.CenterError(center) is { } centerError)
            {
                throw new InvalidOperationException(
                    $"The {maneuver.GetType().Name} of {Name} ({NaifId}) cannot take the centre the run infers, {(center as INaifObject)?.Name}: {centerError}");
            }

            return (engine, center);
        }

        // The centre a maneuver given none takes: the observer of the initial orbit as given when it is a celestial body
        // other than a star (decision 61 of #668, L5-05 as amended: a star or a barycentre is the SSB mode, whose run is
        // about the Sun, and a state read from an SSB-mode solution is about the Sun, so it infers the Sun); null otherwise
        private CelestialItem InferredCenter =>
            InitialOrbitalParameters?.Observer is CelestialBody body and not Star ? body : null;

        // Why a maneuver cannot run on this spacecraft: its engine's tank is not one of this spacecraft's (#676, #586), or
        // the engine is not one of its engines, by reference (decision 92 of #668); null otherwise. An impulse only (an
        // attitude has no engine since lot L5b, decision 48 of #668), on the engine it was given (IC-1 of lot L5b): an
        // inferred engine is one of Engines, whose tanks AddEngine checks
        private string EngineError(Maneuver.Maneuver maneuver)
        {
            if (maneuver is not Maneuver.ImpulseManeuver { GivenEngine: { } engine })
            {
                return null;
            }

            var tank = engine.FuelTank;
            if (ReferenceEquals(tank.Spacecraft, this) && HoldsFuelTank(tank))
            {
                if (HoldsEngine(engine))
                {
                    return null;
                }

                string notOneOf = $"The {maneuver.GetType().Name} of {Name} ({NaifId}) draws on the engine {engine.Name}{SerialOf(engine.SerialNumber)}, which is not one of the engines of {Name}: " +
                                  $"an engine of a plan is an engine instance added with AddEngine. ";
                // An engine of the name of an added one cannot be added (AddEngine refuses a second engine of a name): the
                // advice is the instance of Engines (second review of lot L5a; a twin by value before decision 76 of #668)
                return _engines.Any(x => x.Name == engine.Name)
                    ? notOneOf + $"An engine of the same name is one of the engines of {Name}: build the maneuver on that engine instance (Engines of {Name})."
                    : notOneOf + $"Add the engine to {Name} with AddEngine before the plan, or build the maneuver on an engine of {Name}.";
            }

            string holder = tank.Spacecraft == null
                ? "is on no spacecraft"
                : $"belongs to the spacecraft {tank.Spacecraft.Name} ({tank.Spacecraft.NaifId})";
            return $"The {maneuver.GetType().Name} of {Name} ({NaifId}) draws on the engine {engine.Name}{SerialOf(engine.SerialNumber)}, whose fuel tank {tank.Name}{SerialOf(tank.SerialNumber)} {holder}, not on the spacecraft propagated: " +
                   $"add the tank to {Name} with AddFuelTank and the engine with AddEngine, or build the maneuver on an engine of {Name}.";
        }

        // Why an attitude cannot run on this spacecraft: it points an instrument of another spacecraft (#797, decision 66 of
        // #668, decided by S. Guillet, 2026-11-23), compared by reference (an instrument equal by NAIF id is another
        // spacecraft's twin); null otherwise. Before, the run pointed that instrument's boresight, whose orientation is in
        // the frame of its own spacecraft (0.577 rad off in the probe of L5-26)
        private string InstrumentError(Maneuver.Maneuver maneuver)
        {
            foreach (var instrument in maneuver.PointedInstruments)
            {
                if (!ReferenceEquals(instrument.Spacecraft, this))
                {
                    return $"The {maneuver.GetType().Name} of {Name} ({NaifId}) points the instrument {instrument.Name} ({instrument.NaifId}) of the spacecraft {instrument.Spacecraft.Name} ({instrument.Spacecraft.NaifId}), not an instrument of the spacecraft propagated: " +
                           $"an attitude points the instruments of its own spacecraft. Build the attitude on an instrument of {Name} (Instruments of {Name}).";
                }
            }

            return null;
        }

        /// <summary>
        /// Adds a payload to the spacecraft and returns it (decision 76 of #668, decided by S. Guillet, 2026-11-23: it
        /// returned nothing before 11.0.0).
        /// </summary>
        /// <param name="payload">The payload</param>
        /// <returns><paramref name="payload"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="payload"/> is null.</exception>
        /// <exception cref="ArgumentException">Naming <paramref name="payload"/>: the payload is already added, or another
        /// payload of the spacecraft has its name, compared ordinally. The rule of every component, for uniformity: a payload
        /// name reaches no file (decision 76 of #668).</exception>
        public Payload AddPayload(Payload payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (_payloads.Contains(payload))
            {
                throw new ArgumentException($"The payload {payload.Name} is already added to {Name}.", nameof(payload));
            }

            if (_payloads.Any(x => x.Name == payload.Name))
            {
                throw new ArgumentException(
                    $"{Name} already holds a payload named {payload.Name}: the payloads of a spacecraft have one name each (decision 76 of #668).",
                    nameof(payload));
            }

            _payloads.Add(payload);
            return payload;
        }

        /// <summary>
        /// Set child spacecraft
        /// </summary>
        /// <param name="spacecraft"></param>
        public void SetChild(Spacecraft spacecraft)
        {
            Child = spacecraft;

            if (spacecraft != null)
            {
                spacecraft.Parent = this;
            }
        }

        /// <summary>
        /// Set parent spacecraft
        /// </summary>
        /// <param name="spacecraft"></param>
        public void SetParent(Spacecraft spacecraft)
        {
            Parent = spacecraft;
            if (spacecraft != null)
            {
                spacecraft.Child = this;
            }
        }

        /// <summary>
        /// Get Dry operating mass + fuel+ payloads + children
        /// </summary>
        /// <returns></returns>
        public double GetTotalMass()
        {
            return DryOperatingMass + FuelTanks.Sum(x => x.Quantity) + Payloads.Sum(x => x.Mass) +
                   (Child != null ? Child.GetTotalMass() : 0.0);
        }

        // The total mass once fuel kg are burnt from tank, computed without burning them, bit for bit the GetTotalMass of the
        // spacecraft after FuelTank.Burn (the same sum, the tank's quantity less the fuel): the mass an impulse computes its
        // burn duration from before it burns anything (#807)
        internal double GetTotalMassAfterBurn(FuelTank tank, double fuel)
        {
            return DryOperatingMass + FuelTanks.Sum(x => ReferenceEquals(x, tank) ? x.Quantity - fuel : x.Quantity) +
                   Payloads.Sum(x => x.Mass) + (Child != null ? Child.GetTotalMass() : 0.0);
        }

        // The mass of the spacecraft without the fuel of its own tanks, kg: dry, payloads and child, a sum, never a
        // difference of masses, which can round an ulp below the dry mass (#801 part 2)
        internal double GetNonFuelMass()
        {
            return DryOperatingMass + Payloads.Sum(x => x.Mass) + (Child != null ? Child.GetTotalMass() : 0.0);
        }

        // The mass a run of the spacecraft starts with, kg: the re-arm refuels its own tanks (ResetPropagation), not those
        // of its child, so the dry mass, the initial quantities of its tanks, its payloads and its child, summed in the
        // order of GetTotalMass, which it equals bit for bit once the tanks are refuelled (#795)
        internal double GetMassAtRunStart()
        {
            return DryOperatingMass + FuelTanks.Sum(x => x.InitialQuantity) + Payloads.Sum(x => x.Mass) +
                   (Child != null ? Child.GetTotalMass() : 0.0);
        }

        // A spacecraft of the physical model of this one for a run that executes no plan, the runs of a Monte Carlo
        // campaign (#795) and the avoidance trials of the conjunction analysis: the given mass as its dry mass, without
        // tanks, engines, payloads, instruments, child or plan, the areas, body axes, hard-body radius and COSPAR id of
        // this one and the coefficients given; its maximum operating mass, informational, raised to the mass when below it
        internal Spacecraft CloneAsMassModel(int naifId, string name, StateVector initialState, double mass, Clock clock,
            double dragCoefficient, double reflectivityCoefficient)
        {
            return new Spacecraft(
                naifId,
                name,
                mass,
                initialState,
                System.Math.Max(MaxOperatingMass, mass),
                clock,
                SectionalArea,
                dragCoefficient,
                CosparId,
                reflectivityCoefficient,
                BodyFront,
                BodyRight,
                BodyUp,
                HardBodyRadius,
                SolarRadiationArea);
        }

        /// <summary>
        /// The specific impulse of the engines of the spacecraft fired together, s: the sum of the thrusts of every engine of
        /// <see cref="Engines"/> over g0 and over their fuel flows (<see cref="GetTotalFuelFlow"/>), whatever their tanks
        /// hold (decision 60 of #668 with L5-20 as amended, decided by S. Guillet, 2026-11-23; #801 part 1), so an engine on
        /// an empty tank counts: engines of 300 s at 10 kg/s and 200 s at 30 kg/s give 225 s whatever the second tank holds.
        /// Before lot L5b it counted only the engines whose tank held fuel at the start of a run (an initial quantity above
        /// 0), which left out the engine of a tank of NaN quantity (300 s in that case), a quantity the tanks refuse since
        /// #800. NaN (0 / 0) for a spacecraft without an engine.
        /// </summary>
        public double GetTotalIsp()
        {
            return (Engines.Sum(x => x.Thrust) / Constants.StandardGravity) / GetTotalFuelFlow();
        }

        /// <summary>
        /// The sum of the fuel flows of every engine of the spacecraft, kg/s, whatever their tanks hold (decision 60 of
        /// #668, #801 part 1; before lot L5b, the engines whose tank held fuel at the start of a run); 0 without an engine.
        /// </summary>
        public double GetTotalFuelFlow()
        {
            return Engines.Sum(x => x.FuelFlow);
        }

        /// <summary>
        /// The fuel of the spacecraft's own tanks at the start of a run, kg: the sum of their initial quantities, the child
        /// spacecraft's tanks aside (decision 60 of #668, decided by S. Guillet, 2026-11-23; <c>GetTotalFuel</c> before
        /// 11.0.0, the same value).
        /// </summary>
        public double GetInitialFuel()
        {
            return FuelTanks.Sum(x => x.InitialQuantity);
        }

        /// <summary>
        /// The fuel left in the spacecraft's own tanks, kg: the sum of their quantities, what the last run left (the initial
        /// fuel before any run and after the re-arm of the next), the child spacecraft's tanks aside (decision 60 of #668).
        /// </summary>
        public double GetRemainingFuel()
        {
            return FuelTanks.Sum(x => x.Quantity);
        }

        /// <summary>
        /// Sets the maneuver plan of the spacecraft: <paramref name="maneuvers"/> in order, each linked to the next and the
        /// last to none (<see cref="Maneuver.Maneuver.NextManeuver"/>), read back by <see cref="Maneuvers"/>; no maneuver
        /// clears the plan, so the next propagation fires nothing. It is the one way to link a plan (decision 45 of #668,
        /// decided by S. Guillet, 2026-11-23: before 11.0.0 <c>SetStandbyManeuver</c> set the head of a chain that
        /// <c>Maneuver.SetNextManeuver</c> linked). Every later propagation runs the plan from its first maneuver, whatever
        /// an earlier one executed; nothing is added to <see cref="ExecutedManeuvers"/>, which lists the maneuvers of the
        /// last propagation (#584).
        /// </summary>
        /// <param name="maneuvers">The maneuvers of the plan, in order; none to clear it.</param>
        /// <remarks>
        /// <para>
        /// The plan claims each of its maneuvers for this spacecraft (decision 46 of #668, decided by S. Guillet,
        /// 2026-11-23): a maneuver is in one plan at a time, and the claim is released, its link cleared, when this
        /// spacecraft sets another plan without it, after which another spacecraft may take it. A maneuver keeps the
        /// minimum epoch of its constructor: a later one is a new maneuver in a new plan (decision 47; before 11.0.0
        /// <c>SetStandbyManeuver(maneuver, minimumEpoch)</c> raised it).
        /// </para>
        /// <para>
        /// The checks run here, where the call receives the maneuvers, and again for what changed since (another initial
        /// orbit, whose frame the targets no longer share): a propagator built after the change throws
        /// <see cref="ArgumentException"/> (<c>spacecraft</c>), the case of <see cref="Propagate(Window, PropagationOptions, CancellationToken)"/>, a scenario and a batch,
        /// which build theirs (decision 94 of #668, decided by S. Guillet, 2026-11-23); a propagator built before it throws
        /// <see cref="InvalidOperationException"/> at its <c>Propagate</c>, through the initial-orbit guard (#783) or the
        /// re-check of the chain. So the tanks of the engines are added (<see cref="AddFuelTank"/>, and the engines with
        /// <see cref="AddEngine"/>) and the initial orbit set before the plan.
        /// </para>
        /// <para>
        /// The plan of a spacecraft is not changed during a run on it (decision 96 of #668, decided by S. Guillet,
        /// 2026-11-24): a run reads the plan as it goes (its head at the re-arm, each next maneuver when the previous one
        /// ends), so a call from another thread, or from code the run calls (a force, a custom integrator), mixes the two
        /// plans; in the second review of L5a a call that set the plan [m1, m2] again during a run of [m1, m2] left
        /// <see cref="ExecutedManeuvers"/> reading m1, m1. Set the plan before the run, or after it has returned: this
        /// method throws <see cref="InvalidOperationException"/> while a run holds the spacecraft, through the run guard of
        /// #793 (step 3 of #850), a scenario or a batch holding the guards of all their spacecraft until they return.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="maneuvers"/> is null.</exception>
        /// <exception cref="InvalidOperationException">A run holds the spacecraft (decision 96 of #668, #793): the plan is
        /// left as it was.</exception>
        /// <exception cref="ArgumentException">Naming <c>maneuvers</c>: a maneuver is null; or appears twice, which would
        /// make the chain a cycle (a repeated burn is a new maneuver, #585); or is in the plan of another spacecraft; or
        /// draws on an engine that is not one of this spacecraft's <see cref="Engines"/>, added with <see cref="AddEngine"/>
        /// and compared by reference (decision 92 of #668), or whose fuel tank is not one of this spacecraft's (#676); or, for an
        /// attitude, points an instrument of another spacecraft, compared by reference (#797, decision 66 of #668, decided by
        /// S. Guillet, 2026-11-23: the run pointed that instrument's boresight); or, for
        /// an impulse, has its target
        /// orbit in another frame than the one the spacecraft is propagated in (GCRF and ICRF counting as one, #685). Nothing
        /// changes.</exception>
        public void SetManeuvers(params Maneuver.Maneuver[] maneuvers)
        {
            ArgumentNullException.ThrowIfNull(maneuvers);
            var plan = (Maneuver.Maneuver[])maneuvers.Clone();
            var listed = new HashSet<Maneuver.Maneuver>(ReferenceEqualityComparer.Instance);
            lock (PlanSync)
            {
                // Not during a run on the spacecraft, which reads the plan as it goes (decision 96 of #668, the run guard of
                // #793, step 3 of #850)
                if (_runHolder != null)
                {
                    throw new InvalidOperationException(
                        $"The plan of {Name} ({NaifId}) cannot change during a run on it (decision 96 of #668): set it before " +
                        "the run, or once the run has returned.");
                }

                for (int i = 0; i < plan.Length; i++)
                {
                    var maneuver = plan[i] ?? throw new ArgumentException($"The maneuver at index {i} of the plan of {Name} is null.", nameof(maneuvers));
                    if (!listed.Add(maneuver))
                    {
                        throw new ArgumentException(
                            $"The {maneuver.GetType().Name} at index {i} of the plan of {Name} appears in it twice, which would make the maneuver chain a cycle: " +
                            "a maneuver appears in a plan once; a repeated burn is a new maneuver.", nameof(maneuvers));
                    }

                    if (maneuver.PlanOwner != null && !ReferenceEquals(maneuver.PlanOwner, this))
                    {
                        throw new ArgumentException(
                            $"The {maneuver.GetType().Name} at index {i} of the plan of {Name} is in the plan of the spacecraft {maneuver.PlanOwner.Name} ({maneuver.PlanOwner.NaifId}): " +
                            "a maneuver is in one plan at a time. Build a new maneuver for this plan, or set the other spacecraft's plan without it first.",
                            nameof(maneuvers));
                    }

                    if (EngineError(maneuver) is { } engineError)
                    {
                        throw new ArgumentException(engineError, nameof(maneuvers));
                    }

                    if (InstrumentError(maneuver) is { } instrumentError)
                    {
                        throw new ArgumentException(instrumentError, nameof(maneuvers));
                    }
                }

                if (InitialOrbitalParameters != null &&
                    PropagatorBase.TargetOrbitFrameError(this, plan, PropagatorBase.PropagationFrame(InitialOrbitalParameters)) is { } frameError)
                {
                    throw new ArgumentException(frameError, nameof(maneuvers));
                }

                // The claims of the former plan are released for the maneuvers this one does not hold
                foreach (var former in _maneuvers)
                {
                    if (!listed.Contains(former))
                    {
                        former.PlanOwner = null;
                        former.NextManeuver = null;
                    }
                }

                for (int i = 0; i < plan.Length; i++)
                {
                    plan[i].PlanOwner = this;
                    plan[i].LastPlanSpacecraft = this;
                    plan[i].NextManeuver = i + 1 < plan.Length ? plan[i + 1] : null;
                }

                _maneuvers = Array.AsReadOnly(plan);
                StandbyManeuver = PlanHead;
            }
        }

        /// <summary>
        /// Put the next maneuver of the chain in standby during a propagation, gated at <paramref name="gate"/>, the end of
        /// the window of the maneuver that precedes it, for this propagation only: the gate is raised on
        /// <see cref="Maneuver.Maneuver.PropagationGate"/>, which the next <c>Propagate</c> clears, never on the minimum epoch
        /// the maneuver was given (#573). The maneuver in standby until then is added to <see cref="ExecutedManeuvers"/>.
        /// The library's advances of a chain go through it, never through <see cref="SetManeuvers"/>, which sets the plan
        /// (#584).
        /// </summary>
        /// <param name="maneuver">The next maneuver of the chain; null at its end.</param>
        /// <param name="gate">The end of the window of the maneuver before it; null for none.</param>
        internal void ChainStandbyManeuver(Maneuver.Maneuver maneuver, Time? gate)
        {
            if (gate.HasValue)
            {
                maneuver?.RaisePropagationGate(gate.Value);
            }

            var preceding = StandbyManeuver;
            if (StandbyManeuver != null)
            {
                // A new list that adds it, swapped in: a list once read never changes (decision 58 of #668)
                var executed = Volatile.Read(ref _executedManeuvers);
                var next = new Maneuver.Maneuver[executed.Count + 1];
                for (int i = 0; i < executed.Count; i++)
                {
                    next[i] = executed[i];
                }

                next[^1] = StandbyManeuver;
                Volatile.Write(ref _executedManeuvers, Array.AsReadOnly(next));
            }

            StandbyManeuver = maneuver;

            // A maneuver at a date inside the window of the attitude just scheduled is refused once that attitude is recorded,
            // so that the run withdraws it if it did not reach its activation (#794); an impulse has checked it before its burn
            if (gate.HasValue)
            {
                maneuver?.CheckPropagationGate(gate.Value, preceding);
            }
        }

        /// <summary>
        /// Set the initial orbital parameter. The spacecraft is then about its observer: <see cref="CelestialItem.CenterOfMotionId"/>
        /// and <see cref="CelestialItem.BarycenterOfMotionId"/> become those of the new orbit, as the constructor gives them
        /// (#747).
        /// </summary>
        /// <param name="orbitalParameters"></param>
        /// <exception cref="ArgumentNullException"></exception>
        public void SetInitialOrbitalParameters(OrbitalParameters.OrbitalParameters orbitalParameters)
        {
            if (orbitalParameters == null) throw new ArgumentNullException(nameof(orbitalParameters));
            (InitialOrbitalParameters?.Observer as CelestialBody)?.RemoveSatellite(this);

            InitialOrbitalParameters = orbitalParameters;
            SetCustomCenterOfMotion(orbitalParameters);
            (InitialOrbitalParameters?.Observer as CelestialBody)?.AddSatellite(this);
        }


        /// <summary>
        /// The orientation of the spacecraft relative to <paramref name="referenceFrame"/>:
        /// <c>referenceFrame.ToFrame(Frame, epoch)</c>, the rotation from <paramref name="referenceFrame"/> to the spacecraft
        /// frame (the C-matrix of a CK), labelled with <paramref name="referenceFrame"/>, its source, with the angular
        /// velocity of the spacecraft relative to <paramref name="referenceFrame"/>, expressed in it.
        /// </summary>
        /// <param name="referenceFrame">The frame the orientation is relative to.</param>
        /// <param name="epoch">The epoch.</param>
        /// <returns>The rotation <paramref name="referenceFrame"/> to the spacecraft frame.</returns>
        public StateOrientation GetOrientation(Frame referenceFrame, in Time epoch)
        {
            return referenceFrame.ToFrame(Frame, epoch);
        }

        /// <summary>
        /// Writes the attitudes added by hand (<see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>) as a type-3 CK
        /// (<see cref="SpacecraftFrame"/>'s remarks): the C-matrix, J2000 to the spacecraft frame, at each attitude, each
        /// held to the next with a zero angular velocity, the earlier attitude repeated 1 µs before each change. A
        /// propagated spacecraft is written over a window at a step, <see cref="WriteOrientation(FileInfo, Window, TimeSpan)"/>
        /// (#955, C10). The spacecraft's clock kernel must be loaded.
        /// </summary>
        /// <param name="outputFile">The CK to write.</param>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed; it holds the solution of a
        /// propagation; or it has no attitude added by hand: the message names
        /// <see cref="SpacecraftFrame.AddStateOrientationToIcrf"/> (#546, decision 81 of #668, decided by S. Guillet,
        /// 2026-11-23).</exception>
        public void WriteOrientation(FileInfo outputFile)
        {
            RequireTablesWriter("WriteOrientation(FileInfo, Window, TimeSpan)");
            Frame.WriteOrientation(outputFile, this);
        }

        /// <summary>
        /// Writes the attitude of the spacecraft over <paramref name="window"/> as a type-3 CK, sampled every
        /// <paramref name="step"/> (#955, C10, decided by S. Guillet, 2026-12-11; <see cref="SpacecraftFrame"/>'s remarks):
        /// the C-matrix, J2000 to the spacecraft frame, with the angular velocity of the spacecraft relative to J2000 in
        /// J2000. For a propagated spacecraft, the attitude timeline of its last propagation: the attitude in force at the
        /// start of the window, each activation inside it, the exact law at each epoch of
        /// <c>window.Sample(step, includeEnd: true)</c> inside the interval of a law, more than 2 µs from its ends, and
        /// 1 µs before the discrete change that ends it, each with the rate of the law (the central difference over
        /// ±0.5 s, #955 C9), the last rotation held at the end; the earlier attitude repeated 1 µs before each other
        /// discrete change. For a spacecraft given attitudes by hand, the attitude in force at the start of the window,
        /// each attitude inside it and the attitude held at its end. The CK interpolates the law between its nodes, so the
        /// step sets the accuracy of the file alone (5.9e-5 rad at 10 s for an LVLH law in LEO). The spacecraft's clock
        /// kernel must be loaded.
        /// </summary>
        /// <param name="outputFile">The CK to write.</param>
        /// <param name="window">The window of the file, within the trajectory of the spacecraft when it has one.</param>
        /// <param name="step">The step of its grid, positive.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or negative, or gives more epochs
        /// than an array holds (naming <c>step</c>); <paramref name="window"/> leaves the trajectory (naming
        /// <c>window</c>).</exception>
        /// <exception cref="ArgumentException"><paramref name="window"/> is shorter than 2 µs.</exception>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed, or has no attitude: never
        /// propagated numerically, or sampled by a <see cref="Propagator.TlePropagator"/>, which stores nothing on it, and
        /// given none by hand (#546, decision 81 of #668).</exception>
        public void WriteOrientation(FileInfo outputFile, Window window, TimeSpan step)
        {
            Frame.WriteOrientation(outputFile, this, window, step);
        }

        /// <summary>
        /// Writes the kernels of the spacecraft into one directory and loads them, each file by its own path (R14 of #668;
        /// decisions 79, 80 and 81 of #668, decided by S. Guillet, 2026-11-23): its clock kernel <c>&lt;name&gt;.tsc</c>
        /// (<see cref="Spacecraft.Clock"/>), its frame kernel <c>&lt;name&gt;.tf</c> (<see cref="SpacecraftFrame.Write"/>), the
        /// frame and instrument kernels of each instrument <c>&lt;name&gt;_&lt;instrument&gt;.tf</c> and <c>.ti</c>
        /// (<see cref="Instrument.WriteFrame"/>, <see cref="Instrument.WriteKernel"/>, not to be confused with this method),
        /// the SPK <c>&lt;name&gt;.bsp</c> (<see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/>) and the CK <c>&lt;name&gt;.bc</c>
        /// (<see cref="WriteOrientation(FileInfo, Window, TimeSpan)"/>), the SPK and the CK over <paramref name="window"/> at
        /// <paramref name="step"/>, each byte for byte what its writer writes, the names as the spacecraft and the
        /// instruments hold them. <see cref="SpacecraftKernels.Dispose"/> unloads exactly what the call loaded.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Every check runs before anything is written, created or loaded: the window and the step, the content (a
        /// trajectory, an arc an SPK can write, an attitude), the names (the kernel variables SPICE reads, #676, and the portable file-name rule,
        /// #799(a)), the length of each path SPICE takes (#673), then, under the lock of SPICE, the load scope: the directory
        /// must not be, or lie inside, a loaded directory of <see cref="SpiceApi.GetLoadedKernels"/>, which would take the
        /// files written in it, and SPICE must hold none of the files it writes, from a load of the library, a meta-kernel's
        /// or a live <see cref="SpacecraftKernels"/> (decisions 80 and 102 of #668): unload them first, or Dispose the
        /// handle; and no body or frame name its frame kernels define may be defined under another id by a set of another
        /// call while SPICE holds, from that call's load, the frame kernel that defines it (#825, step 8 of #850: the instrument B of a
        /// spacecraft A and a spacecraft A_B both define the body A_B, which SPICE would read from whichever frame kernel it
        /// loaded last). Two spacecraft are written into one directory with the first handle alive; one spacecraft per
        /// directory is the simplest layout, since the files of a spacecraft and of an instrument of another can share a
        /// name: a frame or instrument kernel of the directory that the call would replace must define what the call writes
        /// in its place, by name, read from its assignments (internal <see cref="Kernels.TextKernelDefinitions"/>: each
        /// frame and the frame a TK frame is relative to, each body, each instrument's field-of-view frame), so the same
        /// spacecraft written again replaces its own files, its ids changed or not, and the kernel of another object is refused (#869, step 8b of #850, D6 of #850, decided
        /// by S. Guillet, 2026-12-01: a spacecraft A_B written over A_B.tf, the frame kernel of the instrument B of a
        /// spacecraft A, left A_B.ti naming a frame no file of the directory defined). A file that defines no frame, body
        /// or instrument is replaced. The codes of its frame kernels follow the rule of the names: a body code or a frame
        /// id that a loaded set of another call defines under another name is refused (#870: an instrument given the frame
        /// id or the NAIF id of another spacecraft, a spacecraft whose frame id is the NAIF id of another). The other files
        /// of the directory follow the same rule, those a later <see cref="SpiceApi.LoadKernels(System.IO.FileSystemInfo)"/> of the directory would
        /// read (#873, D6 of #850 extended to the files outside the set, decided by S. Guillet, 2026-12-05): every kernel
        /// file of the directory and of its subdirectories, symbolic links followed, but the files the call writes and the
        /// binary kernels (recognised by their ID word, of which only the first bytes are read), read as a text kernel
        /// with its <c>KPL/</c> header or, without it, a <c>\begindata</c> marker, must not define a body or frame name of the set under another code, a body code or frame id of the set under
        /// another name, or an instrument id of the set (<c>INS&lt;id&gt;_…</c>) with another field-of-view frame: the
        /// kernels of an instrument the spacecraft no longer has, whose id an instrument of the set took (a later load of
        /// the directory gives one of them the other's angles, whichever SPICE loads last), or of an earlier name of the
        /// spacecraft under its NAIF id. The rule compares names and codes only: the same name under the same code is
        /// allowed whatever else the file holds, so the frame and instrument kernels of a copy of the set in a subdirectory
        /// are accepted even when its instrument angles or fields of view differ from those written, and a later load of
        /// the directory reads whichever copy SPICE loads last; an instrument removed is refused only when the set reuses
        /// its id, and the kernels of one whose id the set does not reuse stay. Nor may another file of the directory,
        /// whatever its name, be a clock kernel of the spacecraft's NAIF id (a text kernel that assigns the SCLK variables
        /// of its clock, <c>SCLK_DATA_TYPE_&lt;n&gt;</c>, <c>SCLK01_…_&lt;n&gt;</c>, n = −NaifId), an SPK of segments of its
        /// NAIF id or a CK of segments of its CK frame id (NaifId × 1000), read from the summaries of the DAF, little- or
        /// big-endian (internal <see cref="Kernels.DafSummaries"/>; a DAF of the oldest ID word, <c>NAIF/DAF</c>, read as
        /// both): the stale SPK, CK or clock kernel of an earlier name of the spacecraft, or a copy of the set's, which a
        /// later load of the directory would read in place of the set's where SPICE loads it last (#916, D6 of #850 extended
        /// to the binary kernels and the clock kernel, decided by S. Guillet, 2026-12-07). A file that cannot be read
        /// defines nothing, and so does a binary kernel whose file record cannot be read, while a chain of summary records
        /// cut short keeps the summaries read before the cut; a meta-kernel's <c>KERNELS_TO_LOAD</c> is not followed.
        /// Nothing is deleted: remove the file the message names, or write into another directory.
        /// </para>
        /// <para>
        /// The files are written into a new subdirectory of the directory, the clock kernel loaded only while the CK is
        /// written (its epochs are clock ticks), then moved into the directory, replacing files of the same names, and loaded
        /// in the order the CK needs, the clock and the frames first. A failure before the move leaves the directory as it
        /// was (one the call created is removed); a failure during the move can leave a mix of the old and the new files; a
        /// failed load unloads what the call loaded and throws, the files staying on disk. The subdirectory is deleted in
        /// every case, but a process killed meanwhile leaves it, and a later load of the directory loads its files. They
        /// follow the rule of any other file of the directory (#873, #916): its clock kernel, SPK and CK, of the ids of the
        /// set, stop a later call with their path named, and so do its frame and instrument kernels when they define a
        /// name or a code of the set otherwise (an instrument removed whose id the set reuses, an earlier name of the
        /// spacecraft). Remove a subdirectory left so by hand.
        /// </para>
        /// <para>
        /// A spacecraft sampled by a <see cref="Propagator.TlePropagator"/> holds nothing (#955, C4): it is written once
        /// given the states of that solution (<see cref="PropagationSolution.Sample"/>) by <see cref="AddPropagatedStates"/>
        /// and attitudes by <see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>, after the run, whose re-arm drops those
        /// added before it (decision 81 of #668: refused by content, not by provenance); its tables are read at the grid of
        /// the call. The centre of the SPK is not checked (decision 79: the managed SPK writer writes any centre, #655). The
        /// SPK is that of <see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/> and the CK that of
        /// <see cref="WriteOrientation(FileInfo, Window, TimeSpan)"/>. The call is not made during a run on the
        /// spacecraft (decisions 43 and 96 of #668: one run at a time per spacecraft).
        /// </para>
        /// </remarks>
        /// <param name="directory">The directory of the kernels, created when it does not exist.</param>
        /// <param name="window">The window of the SPK and the CK, within the trajectory (#955, C10, decided by S. Guillet,
        /// 2026-12-11: before 12.0.0 they covered the propagation at its output step,
        /// <c>WriteKernels(DirectoryInfo)</c>).</param>
        /// <param name="step">The step of their grid, positive, the one setting of their accuracy
        /// (<see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/>).</param>
        /// <returns>The written files, loaded until the handle is disposed.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="directory"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or negative, or gives more epochs
        /// than an array holds (naming <c>step</c>); <paramref name="window"/> leaves the trajectory (naming
        /// <c>window</c>). Nothing is written, created or loaded.</exception>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed; it stores no state, or no arc an SPK
        /// can write (an arc of one state, decision 87 of #668); it has no attitude (#546); a name makes a kernel variable SPICE cannot read or is
        /// not a portable file name; the directory is, or lies inside, a loaded directory; SPICE holds a file the call
        /// would write; a loaded set of another call defines one of its body or frame names under another id (#825), or
        /// one of its body codes or frame ids under another name (#870); or a frame or instrument kernel of the directory
        /// that a file of the call would replace defines another object (#869); or another text kernel of the directory or
        /// of its subdirectories defines one of its body or frame names under another code, one of its codes under another
        /// name, or one of its instrument ids with another field-of-view frame (#873); or another file of the directory or
        /// of its subdirectories is a clock kernel of its NAIF id, an SPK of segments of its NAIF id or a CK of segments of
        /// its CK frame id (#916). Nothing is written, created or loaded.</exception>
        /// <exception cref="ArgumentException">A file, or a file of the subdirectory the call writes in first, would have
        /// a full path longer than the 255 characters (UTF-8 bytes) of a kernel name SPICE takes (parameter
        /// <c>directory</c>, #673); or <paramref name="window"/> is shorter than 2 µs (parameter <c>window</c>); nothing
        /// is written, created or loaded.</exception>
        /// <exception cref="Exceptions.SpiceException">SPICE failed to write the CK or to load a file.</exception>
        public SpacecraftKernels WriteKernels(DirectoryInfo directory, Window window, TimeSpan step)
        {
            ArgumentNullException.ThrowIfNull(directory);
            if (_isFromKernel)
                throw new InvalidOperationException(
                    $"Cannot write the kernels of the kernel-backed spacecraft {Name}: its kernels are those SPICE reads.");

            // The content, as its writers would refuse it, but as the state of the spacecraft (decision 81)
            var ephemeris = EphemerisKernelBytes(window, step, asState: true);
            var orientation = Frame.CkRecords(window, step);

            // The names: the portable rule first, since a name that leaves its directory makes every path meaningless
            Kernels.PortableFileNames.Check(Name, $"the spacecraft '{Name}'");
            foreach (var instrument in Instruments)
            {
                Kernels.PortableFileNames.Check(instrument.Name, $"the instrument '{instrument.Name}' of the spacecraft '{Name}'");
            }

            Frame.CheckKernelName();
            foreach (var instrument in Instruments)
            {
                instrument.CheckKernelNames();
            }

            // The names its frame kernels define, checked against the loaded sets under the lock (#825)
            var names = Kernels.KernelSetNames.Of(this).ToArray();

            // The paths SPICE takes, in the directory and in the subdirectory the files are written in first
            var target = new DirectoryInfo(directory.FullName);
            string scratchName = Path.GetRandomFileName();
            var files = KernelSetFiles(target);
            var scratchFiles = KernelSetFiles(new DirectoryInfo(Path.Combine(target.FullName, scratchName)));
            foreach (var file in files.Files.Concat(scratchFiles.Files))
            {
                Kernels.KernelPath.EnsureLoadable(file.FullName, nameof(directory));
            }

            lock (SpiceApi.SyncRoot)
            {
                SpiceApi.Instance.ThrowIfKernelSetTargetHeld(target, files.Files, $"the spacecraft '{Name}'");
                SpacecraftKernels.ThrowIfDefinedByLoadedSets(names, $"the spacecraft '{Name}'");
                ThrowIfReplacingAnotherObjectsKernel(files);
                ThrowIfDirectoryDefinesItsCodes(target, files, names);
                bool created = !Directory.Exists(target.FullName);
                Directory.CreateDirectory(target.FullName);
                while (Directory.Exists(Path.Combine(target.FullName, scratchName)) || File.Exists(Path.Combine(target.FullName, scratchName)))
                {
                    // A name of the same length, so the paths checked above stay within SPICE's
                    scratchName = Path.GetRandomFileName();
                    scratchFiles = KernelSetFiles(new DirectoryInfo(Path.Combine(target.FullName, scratchName)));
                }

                var scratch = Directory.CreateDirectory(Path.Combine(target.FullName, scratchName));
                bool moving = false;
                try
                {
                    WriteKernelSet(scratchFiles, ephemeris, orientation);
                    moving = true;
                    foreach (var (from, to) in scratchFiles.Files.Zip(files.Files))
                    {
                        File.Move(from.FullName, to.FullName, overwrite: true);
                    }
                }
                finally
                {
                    scratch.Refresh();
                    if (scratch.Exists)
                    {
                        scratch.Delete(true);
                    }

                    if (!moving && created && !Directory.EnumerateFileSystemEntries(target.FullName).Any())
                    {
                        Directory.Delete(target.FullName);
                    }
                }

                var loaded = SpiceApi.Instance.LoadKernelFilesScoped(files.Files);
                var kernels = new SpacecraftKernels(files.Clock, files.Frame, files.Ephemeris, files.Orientation, files.Instruments, loaded);
                kernels.RegisterNames(names);
                return kernels;
            }
        }

        // A frame or instrument kernel of the directory that the call would replace must define, by name, what the call
        // writes there: the same object written again, its ids changed or not (every file of the set is replaced together). Another object's kernel (the instrument B of a spacecraft A in A_B.tf, which a
        // spacecraft A_B would replace with its own frame kernel, leaving A_B.ti naming a frame no file defines) is refused
        // before anything is written, created or loaded (#869, step 8b of #850, D6 of #850, decided by S. Guillet,
        // 2026-12-01). A file that defines no frame, body or instrument is no object's kernel and is replaced
        private void ThrowIfReplacingAnotherObjectsKernel(SpacecraftKernels files)
        {
            IReadOnlySet<string> Of(params string[] definitions) => definitions.ToHashSet(StringComparer.Ordinal);
            string spacecraftFrame = Frame.Name;
            var written = new List<(FileInfo File, string Kind, IReadOnlySet<string> Definitions)>
            {
                (files.Frame, "frame kernel of the spacecraft",
                    Of(Kernels.TextKernelDefinitions.Body(Name), Kernels.TextKernelDefinitions.Body(spacecraftFrame), Kernels.TextKernelDefinitions.Frame(spacecraftFrame)))
            };
            foreach (var instrument in files.Instruments)
            {
                string frame = Name.ToUpperInvariant() + "_" + instrument.Instrument.Name.ToUpperInvariant();
                written.Add((instrument.Frame, $"frame kernel of its instrument '{instrument.Instrument.Name}'",
                    Of(Kernels.TextKernelDefinitions.Frame(frame), Kernels.TextKernelDefinitions.Body(frame),
                        Kernels.TextKernelDefinitions.RelativeFrame(frame, spacecraftFrame))));
                written.Add((instrument.Kernel, $"instrument kernel of its instrument '{instrument.Instrument.Name}'",
                    Of(Kernels.TextKernelDefinitions.Instrument(frame))));
            }

            foreach (var (file, kind, definitions) in written)
            {
                if (!System.IO.File.Exists(file.FullName))
                {
                    continue;
                }

                var existing = Kernels.TextKernelDefinitions.Read(System.IO.File.ReadAllText(file.FullName));
                if (existing.Count > 0 && !existing.SetEquals(definitions))
                {
                    throw new InvalidOperationException(
                        $"The kernels of the spacecraft '{Name}' cannot be written into {file.DirectoryName}: {file.Name} there is the kernel of another object, which defines {Kernels.TextKernelDefinitions.Describe(existing)}, and the {kind} would replace it with {Kernels.TextKernelDefinitions.Describe(definitions)}. Write the spacecraft into another directory (one spacecraft per directory), or remove {file.FullName} first.");
                }
            }
        }

        // The other text kernels of the directory, those a load of it reads (its subdirectories and links included; binary
        // kernels skipped by their ID word), must not define a name of the set under another code, nor a code of
        // the set under another name, nor an instrument id of the set with another field-of-view frame: a later
        // LoadKernels of the directory would read whichever kernel SPICE loads last, the stale frame kernel of an
        // instrument the spacecraft no longer has giving its angles to the instrument of its id, or the kernels of an
        // earlier name of the spacecraft its NAIF id and frame id (#873, D6 of #850 extended to the files outside the set,
        // decided by S. Guillet, 2026-12-05). The rule of #825 and #870 (KernelSetNames.Conflict): the same name under the
        // same code is allowed whatever else the file holds (a copy of the set, its angles the same or not). Nor must another
        // kernel of the directory be a clock kernel of its NAIF id (the SCLK variables of -NaifId), an SPK of segments of
        // its NAIF id or a CK of segments of its CK frame id (NaifId × 1000), whatever its name, a copy of the set's
        // included: a later load would read the clock SPICE loads last, and the segments of the file it loads last where
        // both cover an epoch, so the stale SPK, CK or clock of an earlier name of the spacecraft, or of an earlier write
        // (#916, D6 of #850 extended to the binary kernels and the clock kernel, decided by S. Guillet, 2026-12-07; read
        // from their summaries, DafSummaries), checked after the rule of #873, which keeps the file it names. Refused before
        // anything is written, created or loaded; nothing is deleted
        private void ThrowIfDirectoryDefinesItsCodes(DirectoryInfo target, SpacecraftKernels files, IReadOnlyList<Kernels.KernelSetNames.Definition> names)
        {
            var kernels = Kernels.DirectoryTextKernels.ReadKernels(target, files.Files);
            if (kernels.Count == 0)
            {
                return;
            }

            // The names and codes of the text kernels first (#873), so a directory that rule refuses names the same file
            var instruments = files.Instruments.ToDictionary(x => x.Instrument.NaifId,
                x => (Frame: Name.ToUpperInvariant() + "_" + x.Instrument.Name.ToUpperInvariant(), x.Instrument));
            var texts = kernels.Where(x => x.Text != null).Select(x => (x.Path, Owner: $"the kernel {x.Path}", Codes: Kernels.TextKernelDefinitions.ReadCodes(x.Text))).ToArray();
            foreach (var (file, owner, codes) in texts)
            {
                var conflicts = new List<string>();
                var defined = codes.Bodies.Select(x => new Kernels.KernelSetNames.Definition(Kernels.KernelSetNames.Space.Body, x.Name, x.Code, owner, file))
                    .Concat(codes.Frames.Select(x => new Kernels.KernelSetNames.Definition(Kernels.KernelSetNames.Space.Frame, x.Name, x.Id, owner, file)));
                foreach (var definition in defined)
                {
                    foreach (var name in names.Where(x => Kernels.KernelSetNames.Conflict(x, definition)))
                    {
                        conflicts.Add(Kernels.KernelSetNames.Describe(definition, name));
                    }
                }

                foreach (var (id, fieldOfViewFrame) in codes.Instruments)
                {
                    if (instruments.TryGetValue(id, out var instrument) && fieldOfViewFrame != instrument.Frame)
                    {
                        conflicts.Add($"{owner} and the instrument '{instrument.Instrument.Name}' of the spacecraft '{Name}' both define the instrument INS{id} " +
                                      $"(of field-of-view frame {fieldOfViewFrame ?? "none"} and {instrument.Frame}), and SPICE reads whichever instrument kernel it loads last");
                    }
                }

                if (conflicts.Count > 0)
                {
                    ThrowStaleKernel(target, file, "which defines what the set defines otherwise", conflicts);
                }
            }

            // Then the clock kernels, SPKs and CKs of its ids (#916), in the order of their paths
            var clocks = texts.Where(x => x.Codes.Clocks.Contains(NaifId)).ToDictionary(x => x.Path, x => x.Owner);
            int ckFrameId = NaifId * 1000;
            foreach (var (file, _, segments) in kernels)
            {
                if (clocks.TryGetValue(file, out var owner))
                {
                    ThrowStaleKernel(target, file, "which defines what the set defines",
                    [
                        $"{owner} and the clock kernel {files.Clock.Name} of the spacecraft '{Name}' both define the clock of the NAIF id {NaifId} " +
                        $"(the SCLK variables of {-NaifId}), and SPICE reads the clock of whichever kernel it loads last"
                    ]);
                }

                if (segments == null)
                {
                    continue;
                }

                owner = $"the kernel {file}";
                string kind = segments.Kind switch
                {
                    Kernels.DafSummaries.Kind.Spk => "an SPK",
                    Kernels.DafSummaries.Kind.Ck => "a CK",
                    _ => "a DAF of the oldest ID word (NAIF/DAF), which SPICE loads as an SPK or a CK,"
                };
                var conflicts = new List<string>();
                if (segments.CoversBody(NaifId))
                {
                    conflicts.Add($"{owner} is {kind} of segments of the body {NaifId}, the NAIF id of the spacecraft '{Name}' whose SPK is {files.Ephemeris.Name}, " +
                                  "and SPICE reads, where both cover an epoch, the segments of the file it loads last");
                }

                if (segments.CoversInstrument(ckFrameId))
                {
                    conflicts.Add($"{owner} is {kind} of segments of the instrument {ckFrameId}, the CK frame id of the spacecraft '{Name}' whose CK is {files.Orientation.Name}, " +
                                  "and SPICE reads, where both cover an epoch, the segments of the file it loads last");
                }

                if (conflicts.Count > 0)
                {
                    ThrowStaleKernel(target, file, "whose segments cover an id of the set", conflicts);
                }
            }
        }

        private void ThrowStaleKernel(DirectoryInfo target, string path, string what, List<string> conflicts) =>
            throw new InvalidOperationException(
                $"The kernels of the spacecraft '{Name}' cannot be written into {target.FullName}: a load of the directory would read {path}, {what}: {string.Join("; ", conflicts.Distinct())}. Remove {path} (a kernel of an earlier write, such as the kernel of an instrument the spacecraft no longer has, of an earlier name of the spacecraft, or a copy of its SPK, CK or clock kernel), or write the spacecraft into another directory.");

        // The files of WriteKernels in a directory; a handle never loaded, the paths only
        private SpacecraftKernels KernelSetFiles(DirectoryInfo directory)
        {
            FileInfo File(string name) => new(Path.Combine(directory.FullName, name));
            return new SpacecraftKernels(File(Name + ".tsc"), File(Name + ".tf"), File(Name + ".bsp"), File(Name + ".bc"),
                Instruments.Select(x => new InstrumentKernelFiles(x, File($"{Name}_{x.Name}.tf"), File($"{Name}_{x.Name}.ti"))).ToArray(), []);
        }

        /// <summary>
        /// Writes the kernels of the spacecraft into the files given, from its SPK bytes and CK records computed and checked
        /// before (<see cref="EphemerisKernelBytes(in Window, TimeSpan, bool)"/>, <see cref="SpacecraftFrame.CkRecords(in Window, TimeSpan)"/>): the clock, the frame, each
        /// instrument's frame and instrument kernels, the CK with the clock kernel loaded meanwhile (its epochs are clock
        /// ticks; the frame kernel changes none of its bytes), then the SPK. The sequence of <see cref="WriteKernels"/> and
        /// of the Cosmographia export, each file byte for byte what its writer writes.
        /// </summary>
        internal void WriteKernelSet(SpacecraftKernels files, byte[] ephemeris, IReadOnlyList<StateOrientation> orientation)
        {
            Clock.Write(files.Clock);
            Frame.Write(files.Frame);
            foreach (var instrument in files.Instruments)
            {
                instrument.Instrument.WriteFrame(instrument.Frame);
                instrument.Instrument.WriteKernel(instrument.Kernel);
            }

            SpiceApi.Instance.LoadKernels(files.Clock);
            try
            {
                SpiceApi.Instance.WriteOrientation(files.Orientation, NaifId, orientation);
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(files.Clock);
            }

            SpiceApi.Instance.WriteEphemerisBytes(files.Ephemeris, ephemeris);
        }

        /// <summary>
        /// The bytes of the SPK of the tables (<see cref="WriteEphemeris(FileInfo)"/>), built and checked before any file is
        /// written: <see cref="InvalidOperationException"/> for a kernel-backed spacecraft or one without a trajectory; for an
        /// arc an SPK cannot hold (an arc of one state), <see cref="ArgumentException"/> as the writer's argument (decision
        /// 87 of #668).
        /// </summary>
        internal byte[] EphemerisKernelBytes(bool asState)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot write ephemeris for a kernel-backed spacecraft.");
            return SpkBytes(PropagatedArcs, asState);
        }

        /// <summary>
        /// The bytes of the SPK of the trajectory over <paramref name="window"/> at <paramref name="step"/>
        /// (<see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/>), built and checked before any file is written
        /// (<see cref="CheckKernelGrid"/>); an arc an SPK cannot hold <see cref="ArgumentException"/> as the writer's
        /// argument (the export) or, with <paramref name="asState"/>, <see cref="InvalidOperationException"/>, the state of
        /// the spacecraft (<see cref="WriteKernels"/>, decision 81 of #668).
        /// </summary>
        internal byte[] EphemerisKernelBytes(in Window window, TimeSpan step, bool asState)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot write ephemeris for a kernel-backed spacecraft.");
            CheckKernelGrid(window, step, trajectoryRequired: true);
            return SpkBytes(KernelArcs(window, step), asState);
        }

        private byte[] SpkBytes(IReadOnlyList<StateVector[]> arcs, bool asState)
        {
            if (arcs.Count == 0)
                throw new InvalidOperationException(
                    $"Spacecraft {Name} has no propagated trajectory to write: propagate it, or give it states with {nameof(AddPropagatedStates)}.");
            try
            {
                return Kernels.SpkWriter.BuildType9(NaifId, 1, SpkSegments(arcs));
            }
            catch (ArgumentException e) when (asState)
            {
                throw new InvalidOperationException(
                    $"Spacecraft {Name} has no arc an SPK can write: {e.Message} An arc of one state, a state given alone to {nameof(AddPropagatedStates)}, cannot be a segment (decision 87 of #668).",
                    e);
            }
        }

        /// <summary>
        /// Propagate the spacecraft over <paramref name="window"/> with the settings of <paramref name="options"/> (R06 of
        /// #668): by default RK7(8) at 1e-9, the central body of the initial orbit alone with its models, and the covariance
        /// of the initial orbital parameters propagated when it can be (Auto). The spacecraft then reads the solution at the
        /// epoch asked (#955); <see cref="PropagationSolution.Sample"/> gives a grid of its states.
        /// </summary>
        /// <remarks>
        /// A spacecraft whose initial orbit is a TLE or a TEME state starts from its SGP4 (or given) state at the window
        /// start, rotated once to ICRF (#675); its Earth is a point mass, which <see cref="PropagationOptions.Geopotential"/>
        /// fills (R12 of #668: a body without a model counts as not given). The propagation replaces the trajectory of the
        /// spacecraft once the settings are checked, so that a rejected input leaves the previous propagation as it was
        /// (#583). The resolved settings are on <see cref="PropagationSolution.Options"/>.
        /// <para>
        /// An initial orbit given at another date than the start of the window is first moved to it by two-body motion, without
        /// the forces of the options: 230 km to 310 km off after one day in LEO, 4 km in GEO. Give the state at the start of
        /// the window, or set <see cref="PropagationOptions.CarryInitialState"/> (13.8.0): the state is then carried from its own
        /// date with every force, and a date inside the window gives its past and its future in one solution;
        /// <see cref="PropagateBackward"/> gives the past alone.
        /// </para>
        /// </remarks>
        /// <param name="window">The propagation window.</param>
        /// <param name="options">The settings; null for <see cref="PropagationOptions.Default"/>.</param>
        /// <param name="cancellationToken">Stops the run (R28 of #668): read before the spacecraft is re-armed, so that a
        /// token already cancelled changes nothing, then at each accepted step of the integrator, never after the last
        /// segment; see <see cref="PropagatorBase.Propagate"/> for the spacecraft a stopped run leaves. Synchronous:
        /// a caller that wants a task runs this method in one (<c>Task.Run</c>); <c>PropagateAsync</c>, which took no
        /// token, is removed in 11.0.0.</param>
        /// <returns>The solution.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the exception
        /// carries it.</exception>
        /// <exception cref="InvalidOperationException">The spacecraft comes from a kernel; a run holds it, through another
        /// propagator, a scenario, a batch or nested in that run (one run at a time per spacecraft, #793, decision 43 of
        /// #668), and nothing changes; drag is asked about a central body without an atmosphere; the covariance cannot
        /// be propagated (see <see cref="PropagationOptions.CovariancePropagation"/>); or the spacecraft starts its run
        /// with a total mass of 0 while drag, solar, albedo or thermal radiation pressure, which divide by it, take part,
        /// and nothing changes (#813).</exception>
        /// <exception cref="ArgumentException">The settings contradict each other or the inputs (see
        /// <see cref="CentralBodyPropagator(in Window, Spacecraft, PropagationOptions)"/>), or the target orbit of an
        /// impulse of the maneuver chain is not in the frame the spacecraft is propagated in (#685); or, with
        /// <see cref="PropagationOptions.CarryInitialState"/>, a part of the run goes back in time and the options hold a
        /// process noise.</exception>
        /// <exception cref="NotSupportedException">The covariance propagation is asked for under Velocity-Verlet, or, with
        /// <see cref="PropagationOptions.CarryInitialState"/>, a part of the run goes back in time under an integrator other
        /// than RK7(8).</exception>
        public PropagationSolution Propagate(Window window, PropagationOptions options = null,
            CancellationToken cancellationToken = default)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot propagate a kernel-backed spacecraft.");
            var propagator = new CentralBodyPropagator(window, this, options);
            return propagator.Propagate(cancellationToken);
        }

        /// <summary>
        /// Carries the state of the spacecraft, its initial orbital parameters, back in time from its epoch to
        /// <paramref name="start"/>, with its covariance: the state a run forwards needs when the state known is later, as that
        /// of a conjunction data message, given at the closest approach.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The solution covers [<paramref name="start"/>, epoch of the state] and reads in the order of time, as any other
        /// (<see cref="PropagationSolution.GetStateVector"/>, <see cref="PropagationSolution.Sample"/>,
        /// <see cref="PropagationSolution.GetCovariance"/>); at the epoch of the state it gives that state, to the bit.
        /// As for a run forwards, a TLE or a TEME state is carried in ICRF, and a state about the solar system barycentre about
        /// the Sun. <see cref="PropagationSolution.GetStateTransitionMatrix"/> and
        /// <see cref="PropagationSolution.GetParameterSensitivity"/> count from the epoch of the state, where the first is the
        /// identity.
        /// </para>
        /// <para>
        /// The spacecraft does not change: its trajectory, attitude, tanks and plan stay, and its kernels, its messages and the
        /// conjunction analysis keep reading its runs forwards. Build the spacecraft of the run forwards from the state found:
        /// <c>back.GetStateVector(start)</c>, which carries its covariance when it was propagated. A run with
        /// <see cref="PropagationOptions.CarryInitialState"/> does both in one call, the way back kept as its past, and takes
        /// a plan of maneuvers.
        /// </para>
        /// <para>
        /// The way back supposes that the spacecraft made no maneuver between <paramref name="start"/> and the epoch of its
        /// state: nothing in the state tells it. The mass is constant, that of a start of run, the tanks full.
        /// </para>
        /// <para>
        /// A way back followed by a way forwards comes near the first state to the error of the integrator in both
        /// directions: about 100 m after 7 days in LEO at the default tolerance of 1e-9, under 1 m at 1e-11, the tolerance to
        /// take for such a round trip. Consider parameters
        /// (<see cref="CovariancePropagationOptions.ConsiderParameters"/>) are accounted for in the covariance at
        /// <paramref name="start"/>; going forwards again with the same ones counts their uncertainty twice.
        /// </para>
        /// </remarks>
        /// <param name="start">The date to go back to, before the epoch of the state.</param>
        /// <param name="options">The settings, those of <see cref="Propagate(Window, PropagationOptions, CancellationToken)"/>:
        /// RK7(8) and no process noise; null for <see cref="PropagationOptions.Default"/>.</param>
        /// <param name="cancellationToken">Stops the run, at each accepted step of the integrator; nothing changes on the
        /// spacecraft.</param>
        /// <returns>The solution, from <paramref name="start"/> to the epoch of the state.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the exception
        /// carries it.</exception>
        /// <exception cref="InvalidOperationException">The spacecraft comes from a kernel; it has a plan of maneuvers, attitudes
        /// included; a run holds it (one run at a time per spacecraft, #793); drag is asked about a central body without an
        /// atmosphere; the covariance cannot be propagated; or the mass is 0 while a force divides by it.</exception>
        /// <exception cref="ArgumentException"><paramref name="start"/> is not before the epoch of the state, naming it; the
        /// options hold a process noise, contradict each other or the inputs, naming <paramref name="options"/>; or the state is
        /// one a run forwards refuses (mean elements other than a TLE, a frame that is not inertial, a central body without a
        /// GM).</exception>
        /// <exception cref="NotSupportedException">The integrator of the options is not RK7(8).</exception>
        public PropagationSolution PropagateBackward(Time start, PropagationOptions options = null,
            CancellationToken cancellationToken = default)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot propagate a kernel-backed spacecraft.");
            var run = new object();
            EnterRun(run);
            try
            {
                return CentralBodyPropagator.PropagateBackward(this, start, options, cancellationToken);
            }
            finally
            {
                ExitRun(run);
            }
        }

        /// <summary>
        /// The propagation of a scenario (<see cref="Mission.Scenario.Simulate(PropagationOptions, CancellationToken)"/>):
        /// the scenario's bodies when <see cref="PropagationOptions.ThirdBodies"/> is null (null for none); its run guard
        /// held by <paramref name="heldRun"/>, the scenario, which took the guards of all its spacecraft at its start (O3 of
        /// step 3 of #850).
        /// </summary>
        internal PropagationSolution Propagate(Window window, PropagationOptions options,
            IEnumerable<CelestialItem> scenarioBodies, object heldRun, CancellationToken cancellationToken)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot propagate a kernel-backed spacecraft.");
            var propagator = new CentralBodyPropagator(window, this, options, scenarioBodies) { HeldRun = heldRun };
            return propagator.Propagate(cancellationToken);
        }

        /// <summary>
        /// The propagation of a task of a batch (<see cref="BatchPropagator"/>): its run guard held by
        /// <paramref name="heldRun"/>, the batch, and its ephemeris and orientation caches those of
        /// <paramref name="caches"/>, shared by the tasks of the batch that build them from the same inputs (#956).
        /// </summary>
        internal PropagationSolution Propagate(Window window, PropagationOptions options, PropagationCacheScope caches,
            object heldRun, CancellationToken cancellationToken)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot propagate a kernel-backed spacecraft.");
            var propagator = new CentralBodyPropagator(window, this, options, caches) { HeldRun = heldRun };
            return propagator.Propagate(cancellationToken);
        }

        /// <summary>
        /// Computes the geometric state relative to a reference body: the trajectory of the spacecraft
        /// (<see cref="Trajectory"/>), relative to its central body, chained through the data provider to
        /// <paramref name="referenceBody"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A spacecraft propagated numerically reads the solution of its last propagation at <paramref name="epoch"/>, exact
        /// to the integrator, whatever its integrator (#955, decided by S. Guillet, 2026-12-11: before 12.0.0 it interpolated
        /// the output states of the run, one every <c>PropagationOptions.OutputStep</c>, which set the accuracy of every
        /// read, #954); a spacecraft given states by <see cref="AddPropagatedStates"/> interpolates them; a TLE spacecraft
        /// without either reads SGP4, and any other the two-body motion of its initial orbit.
        /// </para>
        /// <para>
        /// A spacecraft that holds a trajectory is read within it only: an epoch before its start or after its end throws, as
        /// a read past the coverage of SPICE (#527, decided by S. Guillet, 2026-11-17). The epoch a light-time correction
        /// reads, the observation epoch shifted by the light time, may lie up to that light time outside it (see
        /// <see cref="CelestialItem.GetEphemeris(in IO.Astrodynamics.TimeSystem.Window, IO.Astrodynamics.Body.ILocalizable, IO.Astrodynamics.Frames.Frame, in System.TimeSpan, IO.Astrodynamics.Aberration)"/>),
        /// the dynamics of the propagation stepped beyond its ends there (#955, C7), the observation epoch itself being read
        /// within it.
        /// </para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">The spacecraft holds a trajectory and <paramref name="epoch"/> lies
        /// outside it, as a read past the coverage of SPICE, or in a gap between the windows given to
        /// <see cref="AddPropagatedStates"/> (#792), or beside an arc of one state; or a force of its propagation reads a
        /// propagated spacecraft while its solution is evaluated (#955, C8).</exception>
        public override StateVector GetGeometricStateRelativeTo(in Time epoch, CelestialItem referenceBody)
        {
            return GetGeometricStateRelativeTo(epoch, referenceBody, 0.0);
        }

        /// <summary>
        /// The geometric state relative to <paramref name="referenceBody"/>, the trajectory read up to
        /// <paramref name="margin"/> seconds outside it: the light time of a corrected read (#527).
        /// </summary>
        internal StateVector GetGeometricStateRelativeTo(in Time epoch, CelestialItem referenceBody, double margin)
        {
            // Kernel-backed: delegate to base which uses SPICE directly
            if (_isFromKernel)
                return base.GetGeometricStateRelativeTo(epoch, referenceBody);

            // No trajectory: SGP4 for a TLE (#675), the two-body orbit otherwise, in ICRF as every reader assumes (#535)
            var trajectory = Trajectory;
            if (trajectory == null)
                return InitialOrbitalParameters.ToStateVector(epoch)
                    .ToFrame(Frames.Frame.ICRF)
                    .RelativeTo(referenceBody, Aberration.None).ToStateVector();

            // The trajectory at the epoch, within it (#527), never in a gap between added windows (#792)
            var state = trajectory.StateWithin(epoch, margin) ?? throw OutsideTrajectory(trajectory, epoch, margin);
            var cb = trajectory.CentralBody;
            if (cb.NaifId == referenceBody.NaifId)
                return new StateVector(state.Position, state.Velocity, referenceBody, epoch, Frames.Frame.ICRF);

            // Chain: spacecraft_CB + SPICE(CB, referenceBody)
            var cbFromRef = cb.GetGeometricStateRelativeTo(epoch, referenceBody);
            return new StateVector(
                cbFromRef.Position + state.Position,
                cbFromRef.Velocity + state.Velocity,
                referenceBody, epoch, Frames.Frame.ICRF);
        }

        /// <summary>
        /// Spacecraft ephemeris using reference-body approach.
        /// Short-circuits when observer IS the central body with no aberration.
        /// </summary>
        public override StateVector GetEphemeris(in Time epoch, ILocalizable observer, Frame frame, Aberration aberration = Aberration.None)
        {
            // Kernel-backed: use SPICE directly when observer is also SPICE-backed
            if (_isFromKernel && observer.IsSpiceBacked)
                return _dataProvider.GetEphemeris(epoch, this, observer, frame, aberration);

            if (_isFromKernel)
            {
                // Non-SPICE observer: reference-body approach, but GetGeometricStateRelativeTo delegates to SPICE
                return ApparentStateFromReferenceBody(this, epoch, observer, frame, aberration, GetReferenceBodyFor(observer));
            }

            // Determine reference body
            var trajectory = Trajectory;
            CelestialItem cb = trajectory?.CentralBody
                ?? InitialOrbitalParameters?.Observer as CelestialItem ?? Barycenters.SolarSystemBarycenter;

            // Short-circuit: observer IS the CB, no aberration, a trajectory, the epoch within it (#527: outside, or in a gap
            // between added windows (#792), the reference-body path throws)
            if (aberration == Aberration.None && trajectory != null
                                              && cb.NaifId == observer.NaifId && cb.NaifId != 0
                                              && trajectory.StateWithin(epoch, 0.0) is { } read)
            {
                return read.ToFrame(frame);
            }

            // Reference-body approach, a non-inertial frame at the epoch of its centre (#593)
            return ApparentStateFromReferenceBody(this, epoch, observer, frame, aberration, cb);
        }

        /// <summary>
        /// Writes the states given by <see cref="AddPropagatedStates"/> as an SPK, the tables as they are (#955, C10): a
        /// propagated spacecraft is written over a window at a step,
        /// <see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/>, whose arcs at impulses (#540) this pipeline writes too.
        /// One segment of type 9 (Lagrange, unequal steps) per window of the tables, of degree min(7, N - 1) for a window of
        /// N states, in time order. The states are relative to the central body, its NAIF identifier the
        /// center of the segments, so SPICE chains the ephemerides; they are stored in ICRF whatever the frame of the initial
        /// state, so the SPK is in J2000 (#535). The file is written by the library's managed writer
        /// (<see cref="Kernels.SpkWriter"/>), in SSB mode and about any central body alike: an existing file is unloaded and
        /// replaced, and the new one is left unloaded, as the native writer did. A file <see cref="SpiceApi.LoadKernels(FileSystemInfo)"/>
        /// loaded is unloaded as <see cref="SpiceApi.UnloadKernels(FileSystemInfo)"/> does, so that <see cref="SpiceApi.GetLoadedKernels"/>
        /// no longer lists it (#706).
        /// </summary>
        /// <remarks>
        /// The SPK holds positions and velocities only: the covariance of the propagation, when it carried one
        /// (<see cref="CovariancePropagationMode.Covariance"/>), is not written. It is read from the
        /// <see cref="PropagationSolution"/> (<see cref="PropagationSolution.GetCovariance"/>).
        /// Before 11.0.0 the native writer wrote one segment of degree 15 across every impulse, of type 8 for equal steps.
        /// A state nearer the last state written than a twentieth (0.05) of the mean spacing of its 8-state index window
        /// (the stored arc's indices i - 4 to i + 3, shifted to stay inside it, the window SPICE's type-9 read takes around
        /// it on the stored arc, not on the written one), or of the same TDB second of the file as the last state written,
        /// is left out of the SPK, the first and the last state of each arc kept (the last in place of the last state
        /// written when they are near), so that the segment covers the stored states (#858, decided by S. Guillet,
        /// 2026-12-05): SPICE chooses its 8 states by index and cannot leave out the farther state of a near pair at each
        /// read as <c>GetEphemeris</c> does (#742), and read kilometres off states a few ticks apart (6.8 km for the ISS's
        /// SGP4 states every 60 s with one 11 ticks after the last), and states 1 or 2 ticks apart that round to one double
        /// of the file threw <see cref="ArgumentException"/>. A pair left out reads within the error of the stored states,
        /// not bit for bit: at a stored epoch left out SPICE interpolates the others. A pair at or just beyond a twentieth
        /// is written, and both reads amplify its error, SPICE's up to about 4 times the managed read's (5.6e-3 m against
        /// 1.5e-3 m for the ISS at 60 s with a state 2.6 s after the one at +1800 s); a dense cluster may leave a pair
        /// below a twentieth of the window of the written states (8.0e-3 m for four states 0.6 s apart after the one at
        /// +1800 s, 7.1 m before). An arc of mixed steps may lose states at the edges of its dense part, where the 8
        /// states mix both steps. The states given stay as given.
        /// An arc one of whose SPICE windows (the 8 states the type-9 read takes by index around an epoch) would amplify
        /// the errors of its states by more than <see cref="PropagatedEphemeris.StencilLebesgueBound"/>, the bound of the
        /// managed read (#861), is written as one segment per run of comparable steps, each covering its run and holding
        /// beyond it the states of its neighbours its windows read, thinned to its step (#915, decided by S. Guillet,
        /// 2026-12-07, <see cref="SpkSegmentation"/>): beside a dense window SPICE read the states of one side, 2.85e3 m
        /// off SGP4 for the ISS's states every 60 s with a window every 0.1 s, and 9.1e-3 m since. A grid of one step, as
        /// the output grids of 11.x, stays within the bound (8.49 at most): one segment per arc.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed, or it stores no state: nothing is
        /// written (decision 81 of #668, decided by S. Guillet, 2026-11-23; #799(e): before 11.0.0,
        /// <see cref="ArgumentException"/>).</exception>
        /// <exception cref="ArgumentNullException"><paramref name="outputFile"/> is null.</exception>
        /// <exception cref="ArgumentException">An arc holds a single state: a state given alone to
        /// <see cref="AddPropagatedStates"/> apart from every window (decision 87 of #668).</exception>
        /// <exception cref="InvalidOperationException">The spacecraft holds the solution of a propagation, which is written
        /// over a window at a step, <see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/> (#955, C10).</exception>
        /// <exception cref="InvalidOperationException">SPICE failed to unload the file it replaces (the reopening of the other
        /// loaded SPKs, on a deleted one SPICE holds under a relative name): the message is SPICE's, and the file is left on
        /// disk as it was, nothing written (#706: before, the failure was ignored and the file replaced).</exception>
        public override void WriteEphemeris(FileInfo outputFile)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot write ephemeris for a kernel-backed spacecraft.");
            ArgumentNullException.ThrowIfNull(outputFile);
            RequireTablesWriter("WriteEphemeris(FileInfo, Window, TimeSpan)");
            SpiceApi.Instance.WriteEphemerisBytes(outputFile, EphemerisKernelBytes(asState: false));
        }

        /// <summary>
        /// Writes the trajectory of the spacecraft over <paramref name="window"/> as an SPK, sampled every
        /// <paramref name="step"/> (#955, C10, decided by S. Guillet, 2026-12-11): the solution of its last propagation, or
        /// the states given by <see cref="AddPropagatedStates"/>, read at the epochs of
        /// <c>window.Sample(step, includeEnd: true)</c>, in the scale of the start of the window, the end appended however
        /// close; at each impulse of the window the state before it and the state after it (the arcs of #540, the #579
        /// group of impulses within 2 µs one epoch), so the step need not fall on the maneuvers; an arc of the solution of
        /// which the file would hold fewer than 8 states, a window of a few steps included, takes 16 states of the solution
        /// evenly spaced in place of the grid (#1088, #1090); then the pipeline of
        /// <see cref="WriteEphemeris(FileInfo)"/>: the nodes of #858, one type-9 segment of degree min(7, N - 1) per arc or
        /// per run of comparable steps (#915, #933), the managed writer, in J2000 about the central body.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The step is the one setting that fixes the accuracy of the file, of the file alone: every read of the spacecraft
        /// takes the solution, exact to the integrator. The error of the file against the solution grows as the eighth
        /// power of the step above a floor of 0.4 to 1.3 mm, the resolution of the epochs of the file, double seconds from
        /// J2000 (1.2e-7 s at 8e8 s, 0.9 mm at 7.6 km/s); measured on a day, read by SPICE every 7.3 s: in LEO 1.2 mm up to
        /// 60 s, 3.0 cm at 120 s, 20 m at 300 s, 3.9 km at 600 s; in GEO 0.5 mm up to 600 s; on a HEO of e = 0.74 1.3 mm up to
        /// 30 s, 4.1 cm at 60 s, 6.5 m at 120 s (<c>docs/reference/spacecraft.md#the-step-of-the-kernels</c>). No step is
        /// chosen by default. Before 12.0.0 the SPK was written at the output states of the propagation
        /// (<c>PropagationOptions.OutputStep</c>, removed), so the files differ: the grid is in the scale of the window, not
        /// in the time argument, and its end is appended however close.
        /// </para>
        /// <para>
        /// The SPK holds positions and velocities only, not the covariance of the propagation
        /// (<see cref="PropagationSolution.GetCovariance"/>). An impulse at the end of the window opens an arc of one state,
        /// the state after it, which the SPK leaves out (decision 90 of #668), so SPICE reads the state before it there.
        /// </para>
        /// </remarks>
        /// <param name="outputFile">The SPK to write.</param>
        /// <param name="window">The window of the file, within the trajectory.</param>
        /// <param name="step">The step of its grid, positive.</param>
        /// <exception cref="ArgumentNullException"><paramref name="outputFile"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is zero or negative, or gives more epochs
        /// than an array holds (naming <c>step</c>); <paramref name="window"/> leaves the solution, one tick allowed at each
        /// end, or meets a gap between the windows of the tables (naming <c>window</c>, the rule of the reads of a
        /// solution, decision 81 of #668).</exception>
        /// <exception cref="ArgumentException"><paramref name="window"/> is shorter than 2 µs: a segment holds two epochs at
        /// least, which the CK keeps 2 µs apart.</exception>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed, or has no trajectory: neither a
        /// solution nor tables. Or SPICE failed to unload the file it replaces, which is kept.</exception>
        public void WriteEphemeris(FileInfo outputFile, Window window, TimeSpan step)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot write ephemeris for a kernel-backed spacecraft.");
            ArgumentNullException.ThrowIfNull(outputFile);
            SpiceApi.Instance.WriteEphemerisBytes(outputFile, EphemerisKernelBytes(window, step, asState: false));
        }

        // The overloads without a window write what the caller gave (tables, attitudes added by hand); a solution is
        // written over a window at a step (#955, C10)
        private void RequireTablesWriter(string overload)
        {
            if (_solutionTrajectory != null)
            {
                throw new InvalidOperationException(
                    $"{Name} holds the solution of its last propagation, which has no grid of its own: write it over a window at a step, {overload} (#955).");
            }
        }

        /// <summary>
        /// Checks a window and a step of the kernels of the spacecraft (#955, C10), before anything is computed or written:
        /// the step, the trajectory (when <paramref name="trajectoryRequired"/>), the length and the coverage of the
        /// window.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="step">The step.</param>
        /// <param name="trajectoryRequired">Whether a spacecraft without a trajectory is refused.</param>
        /// <param name="written">What is written, for the messages.</param>
        internal void CheckKernelGrid(in Window window, TimeSpan step, bool trajectoryRequired, string written = "kernels")
        {
            if (step <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(step), step, $"The step of the {written} must be positive.");
            }

            if ((double)window.Length.Ticks / step.Ticks + 2.0 > Array.MaxLength)
            {
                throw new ArgumentOutOfRangeException(nameof(step), step,
                    "The step gives more epochs over the window than an array holds. Take a longer step.");
            }

            var trajectory = WrittenTrajectory;
            if (trajectory == null && trajectoryRequired)
            {
                throw new InvalidOperationException(
                    $"Spacecraft {Name} has no propagated trajectory to write: propagate it, or give it states with {nameof(AddPropagatedStates)}.");
            }

            if (window.Length.TotalSeconds < SpacecraftFrame.SameEpochTolerance)
            {
                throw new ArgumentException(
                    $"The window of the {written} of {Name} is shorter than {SpacecraftFrame.SameEpochTolerance.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} s: two epochs at least are written, that far apart.",
                    nameof(window));
            }

            if (trajectory != null && !trajectory.CoversKernelWindow(window))
            {
                throw new ArgumentOutOfRangeException(nameof(window), window,
                    $"The window [{window.StartDate.ToTdb()}, {window.EndDate.ToTdb()}] leaves the propagated trajectory of {Name}, {trajectory.DescribeCoverage()}.");
            }
        }

        // The segments an SPK holds: an impulse at the end of a propagation opens an arc of one state at the epoch where the
        // arc before it ends (#575), which no segment can hold (type 9 needs two epochs at least): it is not written, whether
        // it is the last arc or a window added after a gap follows it (decision 90 of #668), and SPICE reads the state before
        // the impulse there; an arc of one state apart from the others is passed on, and refused (decision 87). Each arc
        // written holds its SpkNodes (#858), as one segment, or as the segments of its runs where SPICE's 8-state window
        // would amplify the errors of its states by more than the bound of the stored states' read (#915, SpkSegmentation)
        private static IReadOnlyList<SpkSegment> SpkSegments(IReadOnlyList<StateVector[]> arcs)
        {
            var written = new List<SpkSegment>(arcs.Count);
            int arc = 0;
            for (int i = 0; i < arcs.Count; i++)
            {
                if (i > 0 && arcs[i].Length == 1 && arcs[i][0].Epoch == arcs[i - 1][^1].Epoch) continue;
                // The writer's refusal, before anything is written, as before #915
                if (arcs[i].Length < 2) throw new ArgumentException($"Arc {arc} holds fewer than two states.", nameof(arcs));
                written.AddRange(SpkSegmentation.Split(SpkNodes(arcs[i]), PropagatedEphemeris.StencilLebesgueBound));
                arc++;
            }

            return written;
        }

        /// <summary>
        /// The states of an arc its SPK segment holds (#858, decided by S. Guillet, 2026-12-05): the stored states, in one
        /// pass in epoch order, but a state nearer the last state kept than <see cref="PropagatedEphemeris.StencilSpacingFraction"/>
        /// of the mean spacing of its 8-state index window on the stored arc (the indices i - 4 to i + 3 of the arc,
        /// shifted to stay inside it, as <c>spkr09</c> takes them, but on the arc given, not on the arc written, so that a
        /// dense cluster may leave a pair nearer than that fraction of the window SPICE reads), and a state whose epoch is the TDB second of
        /// the file of the last state kept (<see cref="Kernels.SpkWriter.Seconds"/>), which no segment can hold; the first
        /// and the last state are never left out, the last taking the place of the last state kept when it is near it, so
        /// that the segment covers the stored states. Two nodes δ apart make Lagrange basis polynomials of the order of h/δ,
        /// which amplify the error of each state: SPICE, which chooses its 8 nodes by index and cannot leave one out per
        /// read as the managed read does (#742), read kilometres off them. An arc of two states, and an arc without such a
        /// state (every arc of a propagation), is returned as it is, the same instance, so that its file is unchanged.
        /// </summary>
        internal static StateVector[] SpkNodes(StateVector[] arc)
        {
            int n = arc.Length;
            if (n <= 2) return arc;
            List<StateVector> kept = null;
            int keptCount = 1;
            var last = arc[0];
            double lastSeconds = Kernels.SpkWriter.Seconds(last);
            for (int i = 1; i < n; i++)
            {
                int lo = System.Math.Max(0, System.Math.Min(i - 4, n - 8));
                int hi = System.Math.Min(n - 1, lo + 7);
                double minimum = PropagatedEphemeris.StencilSpacingFraction * Lagrange.Gap(arc[lo], arc[hi]) / (hi - lo);
                double seconds = Kernels.SpkWriter.Seconds(arc[i]);
                if (Lagrange.Gap(last, arc[i]) >= minimum && seconds > lastSeconds)
                {
                    kept?.Add(arc[i]);
                    keptCount++;
                    last = arc[i];
                    lastSeconds = seconds;
                    continue;
                }

                // Left out: the states kept so far are arc[0 .. i - 1] when none was left out before
                kept ??= new List<StateVector>(arc[..i]);
                if (i == n - 1)
                {
                    // The end of the arc replaces the last state kept, never the first: a last state of the first state's
                    // second, the arc's states all of one second, gives an arc the writer leaves out as before
                    if (keptCount > 1) kept[^1] = arc[i];
                    else kept.Add(arc[i]);
                }
            }

            return kept == null ? arc : kept.ToArray();
        }

        /// <summary>
        /// The trajectory the spacecraft reads (#955, C2): the solution of its last numerical propagation, or the tables
        /// <see cref="AddPropagatedStates"/> gave it, never both; null for a kernel-backed spacecraft, for one without either
        /// (the two-body orbit), and for a TLE spacecraft without a solution, which reads SGP4 at every epoch, its tables
        /// serving its SPK only (C4: before 12.0.0 the short-circuit of <c>GetEphemeris</c> from the Earth interpolated them
        /// where every other read took SGP4).
        /// </summary>
        internal IPropagatedTrajectory Trajectory =>
            _solutionTrajectory ?? (InitialOrbitalParameters is Tle ? null : WrittenTrajectory);

        // The trajectory the SPK of the spacecraft writes: the solution, or the tables, a TLE spacecraft's included (they
        // give its kernels the states the caller chose, its reads staying SGP4, C4)
        private IPropagatedTrajectory WrittenTrajectory =>
            _isFromKernel ? null : (IPropagatedTrajectory)_solutionTrajectory ?? (_tables.Count > 0 ? _tables : null);

        /// <summary>
        /// The states the SPK of a spacecraft of tables writes, in epoch order: the states added by
        /// <see cref="AddPropagatedStates"/>; empty for a spacecraft that holds a solution. For the tests.
        /// </summary>
        internal StateVector[] PropagatedStates => PropagatedArcs.SelectMany(arc => arc).ToArray();

        /// <summary>The arcs of the tables, the windows given to <see cref="AddPropagatedStates"/>, which
        /// <see cref="WriteEphemeris(FileInfo)"/> writes; empty for a spacecraft that holds a solution.</summary>
        internal IReadOnlyList<StateVector[]> PropagatedArcs =>
            _solutionTrajectory == null && !_isFromKernel && _tables.Count > 0 ? _tables.KernelArcs() : Array.Empty<StateVector[]>();

        /// <summary>
        /// The arcs the SPK of the spacecraft writes over <paramref name="window"/> at <paramref name="step"/>
        /// (<see cref="WriteEphemeris(FileInfo, Window, TimeSpan)"/>): the trajectory at the grid, split at each impulse of
        /// the window (#540, #955 C10); the window checked by the caller.
        /// </summary>
        internal IReadOnlyList<StateVector[]> KernelArcs(in Window window, TimeSpan step) =>
            WrittenTrajectory?.KernelArcs(window, step) ?? Array.Empty<StateVector[]>();

        /// <summary>
        /// The smallest period of the orbit the library computes for this spacecraft about <paramref name="center"/> over a
        /// window, which infers and guards the step of the library's occultation search (decision 106 of #668, decided by
        /// S. Guillet, 2026-11-25): for a trajectory about that body, the osculating period at the window start and at each
        /// discontinuity of the trajectory inside it (an impulse of a propagation, the start of a window of the tables), an
        /// open orbit not counted; for a TLE without a trajectory, about the Earth, the period of its mean motion; null
        /// otherwise (a kernel-backed spacecraft, another centre, no closed orbit).
        /// </summary>
        internal TimeSpan? SmallestPeriodAbout(INaifObject center, in Window window)
        {
            var trajectory = Trajectory;
            if (trajectory != null)
            {
                var body = trajectory.CentralBody;
                if (body.NaifId != center.NaifId) return null;
                var start = window.StartDate;
                var end = window.EndDate;
                TimeSpan? smallest = null;
                foreach (var epoch in trajectory.Discontinuities.Where(e => e > start && e < end).Prepend(start))
                {
                    var state = GetGeometricStateRelativeTo(epoch, body);
                    double a = state.SemiMajorAxis();
                    if (!(double.IsFinite(a) && a > 0.0)) continue;
                    var period = state.Period();
                    if (smallest is null || period < smallest) smallest = period;
                }

                return smallest;
            }

            if (!_isFromKernel && InitialOrbitalParameters is Tle tle && tle.Observer.NaifId == center.NaifId)
            {
                return Time.SecondsToSpan(Constants.TwoPi / tle.MeanMeanMotion);
            }

            return null;
        }

        /// <summary>
        /// The coverage of the trajectory the spacecraft reads (<see cref="Trajectory"/>), from its first epoch to its last,
        /// the gaps between the windows given to <see cref="AddPropagatedStates"/> included (#792); null without a
        /// trajectory: a kernel-backed spacecraft, a TLE without a solution or tables (SGP4), or another spacecraft without
        /// them (the two-body orbit). A store of one state is read at its epoch only, its window of zero length (decision 89
        /// of #668).
        /// </summary>
        internal Window? TrajectoryCoverage => Trajectory?.Coverage;

        // The exception of a read outside the trajectory, widened by margin seconds (#527), or in a gap between tables (#792);
        // the attitude of a propagated spacecraft too, whose coverage is that of its solution (#955, C9)
        internal InvalidOperationException OutsideTrajectory(IPropagatedTrajectory trajectory, in Time epoch, double margin)
        {
            return new InvalidOperationException(
                $"The epoch {epoch.ToTdb()} lies outside the propagated trajectory of {Name}, {trajectory.DescribeCoverage()}" +
                (margin > 0.0 ? $" widened by the light time, {margin:R} s" : "") +
                ": it would be extrapolated. Read the spacecraft within its propagation window, or propagate it over the epochs read.");
        }

        // The initial state of a kernel-backed spacecraft relative to its centre of motion, the Earth by default (#620); the
        // identifier and the clock checked before the read (#676)
        private static StateVector ReadKernelInitialState(int naifId, string name, in Time epoch, CelestialItem centerOfMotion, Clock clock)
        {
            if (naifId >= 0) throw new ArgumentOutOfRangeException(nameof(naifId), "Kernel-backed spacecraft NAIF ID must be negative.");
            CheckFrameIdRange(naifId);
            clock?.CheckAttachableTo(naifId, name);
            return SpiceApi.Instance.ReadEphemerisRaw(epoch, centerOfMotion ?? new CelestialBody(PlanetsAndMoons.Earth), naifId,
                Frames.Frame.ICRF, Aberration.None);
        }

        /// <summary>
        /// Throws when a window leaves the trajectory the spacecraft reads, which would be extrapolated (#527), or meets a gap
        /// between the windows given to <see cref="AddPropagatedStates"/> (decision 86 of #668, #792, decided by S. Guillet,
        /// 2026-11-23): the window must lie within the solution, or within one window of the tables; nothing to check without
        /// a trajectory.
        /// </summary>
        /// <param name="window">The window read.</param>
        /// <param name="description">What the window is, for the message.</param>
        /// <exception cref="InvalidOperationException">The window leaves the trajectory or meets a gap in it: the state of the
        /// spacecraft (decisions 81 and 86 of #668: the field-of-view search since lot L6, the conjunction analysis since lot
        /// L7, which threw <see cref="ArgumentException"/> before).</exception>
        internal void CheckTrajectoryCovers(in Window window, string description)
        {
            var trajectory = Trajectory;
            if (trajectory == null || trajectory.Covers(window))
            {
                return;
            }

            throw new InvalidOperationException(
                $"The {description} [{window.StartDate.ToTdb()}, {window.EndDate.ToTdb()}] leaves the propagated trajectory of {Name}, {trajectory.DescribeCoverage()}: it would be extrapolated.");
        }

        /// <summary>
        /// The solution of the last numerical propagation, which the spacecraft reads (<see cref="Trajectory"/>), whatever
        /// its integrator (#955, C3: before 12.0.0 the solution of a Velocity-Verlet run was not kept); null before any
        /// propagation, after a reset and after a run that ended without one. The conjunction analysis reads the covariance at
        /// the TCA from an RK7(8) one, or replays its variational equations (step 10, E2). It keeps the accepted steps, the
        /// forces of the propagation and their ephemeris cache alive until the next propagation (with
        /// <see cref="LastForceModel"/> 0.61 MB for one day in LEO with EGM2008 10×10, the Moon, the Sun and drag, RK7(8) at
        /// 1e-9 as at 1e-11, its array of 1456 steps, 0.222 MB, reserved from the 60 s initial step for up to 1456 steps, and
        /// 1.10 MB with an initial covariance propagated in the run; measured by the protocol of #790,
        /// <c>DefaultIntegratorFiguresTests.LastPropagation_Memory</c>, no threshold, 0.614 MB and 1.104 MB on Linux x64,
        /// Windows x64 and macOS arm64 alike in CI run 48975625243, 0.579 MB and 1.069 MB in CI run 46639683266, before
        /// #955 removed the output states; a Velocity-Verlet solution holds 160 B per step, 13.8 MB for a day at its default
        /// step of 1 s).
        /// </summary>
        internal PropagationSolution LastPropagation => _solutionTrajectory?.Solution;

        /// <summary>
        /// The force model of the last propagation by RK7(8) or Velocity-Verlet (forces with their ephemeris cache,
        /// integrator settings, orientation cache, mass and coefficients of each segment), without its steps, for the
        /// avoidance options of the conjunction assessment (#402); null after another integrator or none. About 0.38 MB for
        /// one day in LEO with EGM2008 10×10, NRLMSISE-00, the Moon and the Sun, kept until the next propagation (0.40 MB
        /// with a covariance propagated; 0.381 MB and 0.395 MB on Linux x64, Windows x64 and macOS arm64 by the protocol of
        /// #790 in CI run 48975625243, 0.336 MB and 0.350 MB in CI run 46639683266,
        /// <c>DefaultIntegratorFiguresTests.LastPropagation_Memory</c>).
        /// </summary>
        internal PropagationForceModel LastForceModel => _solutionTrajectory?.Solution.ForceModel;

        /// <summary>
        /// Publishes the solution of a numerical propagation, at the end of its run (#955): the spacecraft reads it, keeps its
        /// force model and is <see cref="IsPropagated"/>.
        /// </summary>
        /// <exception cref="Exceptions.MissedManeuverException">A <see cref="Maneuver.DeltaVManeuver"/> whose date is inside the window is
        /// still in standby: the maneuver before it in the plan was not executed.</exception>
        internal void PublishPropagation(PropagationSolution solution)
        {
            // A burn at a date the run went past is not lost in silence: it waited for a maneuver that never fired
            foreach (var maneuver in Maneuver.Maneuver.Chain(StandbyManeuver))
            {
                maneuver.CheckNotMissed(solution.Window.EndDate, StandbyManeuver);
            }

            _solutionTrajectory = new SolutionTrajectory(solution);
            _isPropagated = true;
        }

        /// <summary>
        /// Adds the states of one window to the tables of a spacecraft without a solution: the ephemeris of a spacecraft the
        /// caller gives (#955, C5, decided by S. Guillet, 2026-12-11), one window per call (decisions 42, 83 to 87, 89 and 91
        /// of #668, #792, decided by S. Guillet, 2026-11-23). When the hull of their epochs, closed, meets no window of the
        /// tables (touching counts as meeting), they make a new window, inserted in time order; otherwise the windows it
        /// meets are merged, so a call over the gap between two windows joins them, replacing a state at the same epoch. A
        /// gap inside the states of one call is not detected: give each window its own call. A read in a gap between two
        /// windows throws as a read outside them (<see cref="GetGeometricStateRelativeTo(in IO.Astrodynamics.TimeSystem.Time, IO.Astrodynamics.Body.CelestialItem)"/>),
        /// the light time of a corrected read allowed outside each window, and a window argument that meets a gap is refused;
        /// a window of one state reads at its exact epoch only, and <see cref="WriteEphemeris(FileInfo)"/> refuses it. An epoch in a gap
        /// within the light time of two windows is read by the nearer, the later one on a tie. They are kept in ICRF, the
        /// frame of the readers (#535), and read by Lagrange interpolation (#742, #861). A numerical propagation replaces
        /// them by its solution (the re-arm), and a <see cref="TlePropagator"/> run drops them (decision 38 of #668). A TLE
        /// spacecraft reads SGP4 whatever its tables, which serve its SPK only (#955, C4).
        /// </summary>
        /// <param name="stateVectors">The states, relative to one central body.</param>
        /// <exception cref="InvalidOperationException">The spacecraft is kernel-backed, or holds the solution of a numerical
        /// propagation, which is its trajectory (#955, C5: before 12.0.0 the states were merged with the output states of the
        /// run, decision 90 of #668).</exception>
        public void AddPropagatedStates(params StateVector[] stateVectors)
        {
            if (_isFromKernel) throw new InvalidOperationException("Cannot add states to a kernel-backed spacecraft.");
            ArgumentNullException.ThrowIfNull(stateVectors);
            if (_solutionTrajectory != null)
            {
                throw new InvalidOperationException(
                    $"{Name} holds the solution of its last propagation, which is its trajectory: states cannot be added to " +
                    "it. Read the solution (GetEphemeris, PropagationSolution.Sample), or give the states to a spacecraft that " +
                    "was not propagated.");
            }

            _tables.Add(stateVectors.Select(sv => sv.Frame == Frames.Frame.ICRF ? sv : sv.ToFrame(Frames.Frame.ICRF).ToStateVector()).ToArray());
        }

        internal override OrbitalParameters.OrbitalParameters GetGeometricStateFromICRF(in Time date)
        {
            return GetGeometricStateRelativeTo(date, Barycenters.SolarSystemBarycenter);
        }

        /// <summary>
        /// The trajectory of this spacecraft over a window as an Orbit Ephemeris Message (OEM, CCSDS 502.0-B-3): the states of its
        /// last propagation at a step, one block between two maneuvers.
        /// </summary>
        /// <param name="window">The window, in the propagated trajectory.</param>
        /// <param name="step">The time between two states. The message is interpolated by its reader: the step sets how well it
        /// gives the trajectory back between two states, and the reference page gives the error of several steps.</param>
        /// <param name="options">The sender, the frame and the covariances, by default those of
        /// <see cref="OemExportOptions.Default"/>.</param>
        /// <returns>The message, which <see cref="Oem.ToKvn"/>, <see cref="Oem.ToXml"/> and <see cref="Oem.Save(string, CcsdsWriteOptions)"/>
        /// write.</returns>
        /// <remarks>
        /// <para>The states are at the start of the window, then every <paramref name="step"/>, in elapsed time, and at its end,
        /// each at the date written, a UTC date of 100 ns. <c>INTERPOLATION</c> is <c>HERMITE</c> of degree 7.</para>
        /// <para>A maneuver ends a block with the state before it and starts the next one, at the same date, with the state after
        /// it, whatever the step; a state nearer the maneuver than a tenth of the step is left out, and a block of fewer than 8
        /// states takes 16, evenly spaced. Maneuvers within 2 µs are one date. After a maneuver at the end of the window there is
        /// no block: the message ends with the state before it.</para>
        /// <para>With a covariance propagated (<see cref="PropagationOptions.CovariancePropagation"/>), each state has its own, in the
        /// axes <c>RTN</c> of its inertial motion, their velocity terms without the rotation of the axes; before a maneuver it is
        /// without the execution error of the maneuver, after it with it.</para>
        /// <para>The name is <see cref="CelestialItem.Name"/>, the designator <see cref="CosparId"/> or <c>UNKNOWN</c>. The states of
        /// <see cref="AddPropagatedStates"/> are written as those of a propagation, a block for each of their windows, without a
        /// covariance.</para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">The spacecraft has no trajectory: neither a propagation nor states given by
        /// <see cref="AddPropagatedStates"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="step"/> is not positive or gives too many states, or
        /// <paramref name="window"/> leaves the trajectory.</exception>
        /// <exception cref="ArgumentException"><paramref name="window"/> is shorter than 2 µs, or the frame of
        /// <paramref name="options"/> is none of those an OEM is written in, or is <c>GCRF</c> or the ITRF for a trajectory about
        /// another body than the Earth.</exception>
        public Oem ToOem(Window window, TimeSpan step, OemExportOptions options = null)
        {
            options ??= OemExportOptions.Default;
            OemExporter.CheckFrame(options.ReferenceFrame);
            CheckKernelGrid(window, step, trajectoryRequired: true, written: "OEM");
            return new OemExporter(this, _solutionTrajectory?.Solution, options).Export(window, step);
        }

        /// <summary>
        /// Creates a CCSDS OPM (Orbit Parameter Message) of this spacecraft at <paramref name="epoch"/>: its state, its mass
        /// and its maneuvers at that instant (#658, decided by S. Guillet, 2026-11-17). A spacecraft that holds propagated
        /// states (by <c>Propagate</c>, <c>Scenario.Simulate</c>, a propagator built directly or
        /// <see cref="AddPropagatedStates"/>) writes the state read from them, <see cref="GetEphemeris"/> relative to the
        /// observer and in the frame of its initial orbital parameters (ICRF for TEME) without aberration, with the mass and the impulses
        /// ignited by then; one without them, the motion of its initial orbital parameters (two-body for
        /// osculating elements, SGP4 for a TLE, also when <see cref="TlePropagator"/> sampled it) with its mass now and the
        /// maneuvers of its last propagation, none for a spacecraft never propagated, as before 11.0.0.
        /// </summary>
        /// <param name="originator">The message originator. If null, uses "IO.Astrodynamics".</param>
        /// <param name="epoch">The epoch of the state. If null, the epoch of the initial orbital parameters.</param>
        /// <param name="options">The name of the frame, that of the centre by default (below), and the blocks written besides the
        /// state, every one by default (<see cref="OpmExportOptions.Default"/>):
        /// the Keplerian elements, the spacecraft parameters (mass, drag, SRP) and the maneuvers ignited by the epoch (all
        /// those executed for a spacecraft without a propagated trajectory); the three bools of this method before 11.0.0 (D1 of
        /// #668, lot L7).</param>
        /// <returns>A new OPM instance representing this spacecraft's state.</returns>
        /// <exception cref="InvalidOperationException">CosparId is not set; or the spacecraft holds a propagated trajectory
        /// (its solution, or the states given to it) and the epoch, given or by default, lies outside it (#527).</exception>
        /// <exception cref="ArgumentException"><see cref="OpmExportOptions.ReferenceFrame"/> is neither <c>ICRF</c> nor <c>GCRF</c>,
        /// or is <c>GCRF</c> for an orbit about another body than the Earth.</exception>
        /// <remarks>
        /// <para>
        /// The mass of a propagated spacecraft at the epoch is its mass after the propagation plus the fuel of the impulses
        /// ignited after the epoch; an impulse counts from its ignition, the start of its thrust window, the
        /// <c>MAN_EPOCH_IGNITION</c> written (#658, decided by S. Guillet, 2026-11-17: "the mass and the maneuvers ignited by
        /// then"). The propagated state receives the delta-V of an impulse at its event, the centroid of the acceleration of
        /// the burn, about half of the burn after the ignition (<see cref="Maneuver.Maneuver.ThrustWindow"/>, #335): at an
        /// epoch between the two (2.6 s for a 5.2 s burn) the state written is the state before the impulse, with the burn
        /// listed and its fuel spent. Before 11.0.0 the state
        /// was the motion of the initial orbit whatever the propagation, with the mass and every maneuver after the
        /// propagation: 1 212 km and 1 137 m/s off the propagated state one burn later.
        /// </para>
        /// <para>
        /// The state is written in the frame of the initial orbital parameters, and <c>REF_FRAME</c> carries the CCSDS name
        /// of that frame (#339). The axes of the ICRF (<see cref="Frame.ICRF"/> or <see cref="Frame.GCRF"/>) are named by the centre
        /// of the orbit: <c>GCRF</c> about the Earth, <c>ICRF</c> about any other body (before 13.5.0 <c>ICRF</c> for
        /// <see cref="Frame.ICRF"/> whatever the centre), or by <see cref="OpmExportOptions.ReferenceFrame"/>, the values being the
        /// same. Another frame keeps its own name. The state of a TLE or of an initial orbit in TEME is turned to these axes, its
        /// Keplerian elements and its covariance too: CCSDS 502.0-B-3 keeps TEME for the OMM (3.2.3.3 and
        /// 4.2.4.9; #1057, decided by S. Guillet, 2026-12-23; <c>TEME</c> before 13.1.0); so is an orbit in another frame
        /// (<c>ECLIPJ2000</c>, ...) when <see cref="OpmExportOptions.ReferenceFrame"/> is given.
        /// </para>
        /// <para>
        /// The delta-V components of each maneuver are exported unchanged, in the inertial frame of the propagation that
        /// executed it, and its <c>MAN_REF_FRAME</c> carries the CCSDS name of that frame, the axes of the ICRF under the name
        /// they have in <c>REF_FRAME</c>: a message never holds both names. That frame is the one of the state, the ICRF for a
        /// TLE or an osculating TEME initial orbit (#675, #841), but for a state turned from another frame at the caller's
        /// request.
        /// </para>
        /// <para>
        /// If you need maneuvers in an orbital frame (RSW, RTN, TNW), you must perform the frame transformation
        /// yourself before or after the OPM export. The OPM standard supports both inertial and orbital frames
        /// for maneuver representation via the MAN_REF_FRAME field.
        /// </para>
        /// <para>
        /// The covariance of the initial state (<see cref="StateVector.Covariance"/>, m², m²/s, m²/s²) is exported, in km²,
        /// km²/s, km²/s², at the instant of the initial epoch (the default) (#551). At any other epoch the OPM carries no
        /// covariance: moving it there would take the state transition matrix of the motion, which this export does not
        /// compute (<see cref="StateVector.ToStateVector(Time)"/>).
        /// </para>
        /// </remarks>
        public Opm ToOpm(string originator = null, Time? epoch = null, OpmExportOptions options = null)
        {
            options ??= OpmExportOptions.Default;
            if (options.ReferenceFrame is { } asked)
            {
                if (asked is not (CcsdsReferenceFrame.ICRF or CcsdsReferenceFrame.GCRF))
                {
                    throw new ArgumentException($"The ReferenceFrame of an OPM is ICRF or GCRF, the two names of its axes, not {asked}.", nameof(options));
                }

                CcsdsFrameNames.CheckCenter(asked, InitialOrbitalParameters.Observer, Name);
            }

            bool includeKeplerianElements = options.IncludeKeplerianElements;
            bool includeSpacecraftParameters = options.IncludeSpacecraftParameters;
            bool includeManeuvers = options.IncludeManeuvers;
            if (string.IsNullOrWhiteSpace(CosparId))
            {
                throw new InvalidOperationException("CosparId must be set to create an OPM. Use the spacecraft constructor's cosparId parameter.");
            }

            // The state at the epoch (or the initial epoch): the propagated trajectory when the spacecraft holds one (#658;
            // its solution since #955), relative to the observer and in the frame of the initial orbital parameters, within
            // it (#527); the motion of the initial orbit otherwise, SGP4 for a TLE. In ICRF for an orbit in TEME, which the
            // standard keeps for the OMM (#1057), and for any orbit when the caller asks for these axes
            var targetEpoch = epoch ?? InitialOrbitalParameters.Epoch;
            var initialState = CcsdsFrameNames.ToOpmFrame(InitialOrbitalParameters.ToStateVector(targetEpoch), options.ReferenceFrame.HasValue);
            bool propagated = Trajectory != null;
            var stateVector = initialState;
            if (propagated)
            {
                var read = GetEphemeris(targetEpoch, InitialOrbitalParameters.Observer, initialState.Frame, Aberration.None);
                stateVector = new StateVector(read.Position, read.Velocity, InitialOrbitalParameters.Observer, targetEpoch, initialState.Frame,
                    initialState.Covariance);
            }

            // The impulses of the last propagation ignited by the epoch (#658, decided by S. Guillet, 2026-11-17), whose
            // fuel the mass has spent; all of them for a spacecraft without a propagated trajectory, as before
            static bool IgnitedBy(Maneuver.Maneuver m, Time t) => m is Maneuver.ImpulseManeuver { ThrustWindow: { } thrust } && thrust.StartDate <= t;
            bool ExecutedBy(Maneuver.Maneuver m) => !propagated || IgnitedBy(m, targetEpoch);
            double laterFuel = propagated
                ? ExecutedManeuvers.OfType<Maneuver.ImpulseManeuver>().Where(m => m.ThrustWindow.HasValue && !IgnitedBy(m, targetEpoch)).Sum(m => m.FuelBurned)
                : 0.0;

            // Create header
            var header = originator != null
                ? CcsdsHeader.Create(originator)
                : CcsdsHeader.Create("IO.Astrodynamics");

            // Create metadata. The axes of the ICRF have one name in the whole message, that of the centre or the one asked
            var icrfAxes = options.ReferenceFrame ?? CcsdsFrameNames.IcrfAxes(stateVector.Observer);
            var metadata = new OpmMetadata(
                objectName: Name,
                objectId: CosparId,
                centerName: stateVector.Observer.Name,
                referenceFrame: CcsdsFrameNames.ToCcsdsName(stateVector.Frame, icrfAxes),
                timeSystem: "UTC");

            // Create state vector DTO (converts m to km, m/s to km/s)
            var opmStateVector = OpmStateVector.FromStateVector(stateVector);

            // Create optional Keplerian elements: none for a state in a rotating frame, whose elements are in ICRF, not in the
            // REF_FRAME of the message (#1131)
            OpmKeplerianElements keplerianElements = null;
            if (includeKeplerianElements && ReferenceEquals(stateVector.OnInertialAxes(), stateVector))
            {
                // km, degrees (each angle in [0, 360), angleRange of NDM/XML 4.0.0, #708) and km³/s², with the true anomaly
                keplerianElements = OpmKeplerianElements.FromKeplerianElements(stateVector.ToKeplerianElements());
            }

            // Convert covariance from framework units (m²) to CCSDS units (km²)
            CovarianceMatrix covariance = null;
            if (stateVector.Covariance.HasValue)
            {
                covariance = CovarianceMatrix.FromMatrixWithUnitConversion(stateVector.Covariance.Value);
            }

            // Convert executed maneuvers if requested
            IReadOnlyList<OpmManeuverParameters> maneuvers = null;
            if (includeManeuvers && ExecutedManeuvers.Count > 0)
            {
                var maneuverList = new List<OpmManeuverParameters>();
                foreach (var maneuver in ExecutedManeuvers.Where(ExecutedBy).OrderBy(m => m.ThrustWindow?.StartDate))
                {
                    if (maneuver is Maneuver.ImpulseManeuver impulseManeuver && impulseManeuver.ThrustWindow.HasValue)
                    {
                        // MAN_REF_FRAME names the frame of the delta-V, the propagation's: the axes of the ICRF for a TLE or
                        // an osculating TEME spacecraft (#841, #763), as its state (#1057)
                        maneuverList.Add(impulseManeuver.ToOpmManeuverParameters(impulseManeuver.DeltaVFrameName(icrfAxes)));
                    }
                }

                if (maneuverList.Count > 0)
                {
                    maneuvers = maneuverList;
                }
            }

            // Build OPM data with all optional components
            var data = new OpmData(
                stateVector: opmStateVector,
                keplerianElements: keplerianElements,
                mass: includeSpacecraftParameters ? GetTotalMass() + laterFuel : null,
                solarRadiationPressureArea: includeSpacecraftParameters ? SolarRadiationArea : null,
                solarRadiationCoefficient: includeSpacecraftParameters ? SolarRadiationCoefficient : null,
                dragArea: includeSpacecraftParameters ? SectionalArea : null,
                dragCoefficient: includeSpacecraftParameters ? DragCoefficient : null,
                covariance: covariance,
                maneuvers: maneuvers);

            return new Opm(header, metadata, data);
        }

        /// <summary>
        /// Withdraws <paramref name="withdrawn"/>, attitudes a run scheduled and never reached, from
        /// <see cref="ExecutedManeuvers"/> (a new list swapped in, decision 58 of #668) and puts <paramref name="standby"/>,
        /// the earliest of them, back in standby: a run that ends without a solution counts an attitude as executed only once
        /// it has reached its activation (#794, decision 44 of #668, extended to a thrown run by step 3 of #850).
        /// </summary>
        internal void WithdrawUnreachedAttitudes(IReadOnlyCollection<Maneuver.Maneuver> withdrawn, Maneuver.Maneuver standby)
        {
            var removed = new HashSet<Maneuver.Maneuver>(withdrawn, ReferenceEqualityComparer.Instance);
            var kept = Volatile.Read(ref _executedManeuvers).Where(maneuver => !removed.Contains(maneuver)).ToArray();
            Volatile.Write(ref _executedManeuvers, Array.AsReadOnly(kept));
            StandbyManeuver = standby;
        }

        /// <summary>
        /// Re-arms the spacecraft for a propagation (#583): the solution, the force model, the states given and the attitude
        /// record are dropped, whatever filled them and whatever <see cref="IsPropagated"/> says (decision 38 of #668,
        /// decided by S. Guillet, 2026-11-23: before 11.0.0 they were dropped only after a numerical propagation, so a first
        /// run kept the attitudes added by hand), <see cref="ExecutedManeuvers"/> cleared, the tanks refuelled, and
        /// the chain from the first maneuver of <see cref="Maneuvers"/> reset (its windows, the gates and every other value
        /// of the last propagation, decision 52 of #668) and put back
        /// in standby. <see cref="PropagatorBase.Propagate"/> calls it once its checks pass, on every path: before 11.0.0
        /// only <c>Spacecraft.Propagate</c> did, so a second run through the builder of 10.x or a
        /// <see cref="CentralBodyPropagator"/> built directly fired no burn and started with the fuel left by the first.
        /// <see cref="TlePropagator"/> calls it too, once every sample is computed, and stores nothing (#955, C4).
        /// </summary>
        internal void ResetPropagation()
        {
            DropTrajectoryAndAttitudes();

            // A new list for the run, empty until it executes a maneuver (decision 58 of #668)
            Volatile.Write(ref _executedManeuvers, NoManeuver);
            foreach (var fuelTank in FuelTanks)
            {
                fuelTank.Refuel();
            }

            Maneuver.Maneuver.ResetChain(PlanHead);
            StandbyManeuver = PlanHead;
        }

        /// <summary>
        /// Drops the trajectory (the solution, the states given) and the attitudes added by hand, whatever filled them (a propagation, <see cref="AddPropagatedStates"/>,
        /// <see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>), and marks the spacecraft not propagated: the re-arm of
        /// every run (decision 38 of #668), and a run stopped after the re-arm (C2 of lot L4 of #668), so that a TLE
        /// spacecraft reads SGP4 again and any other its initial orbit.
        /// </summary>
        internal void DropTrajectoryAndAttitudes()
        {
            _isPropagated = false;
            _solutionTrajectory = null;
            _tables.Clear();
            Frame.ClearRecord();
        }
    }
}