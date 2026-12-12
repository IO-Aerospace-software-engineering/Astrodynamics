using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.Surface;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Mission
{
    public class Scenario : IEquatable<Scenario>
    {
        public string Name { get; }
        public Window Window { get; }
        public Mission Mission { get; }
        private readonly HashSet<Body.CelestialItem> _celestialBodies = new();
        public IReadOnlyCollection<Body.CelestialItem> CelestialBodies => _celestialBodies;

        private readonly HashSet<Body.Spacecraft.Spacecraft> _spacecrafts = new();
        public IReadOnlyCollection<Body.Spacecraft.Spacecraft> Spacecrafts => _spacecrafts;
        private readonly HashSet<Site> _sites = new();
        public IReadOnlyCollection<Site> Sites => _sites;

        private readonly HashSet<Star> _stars = new();
        public IReadOnlyCollection<Star> Stars => _stars;
        
        public bool IsSimulated { get; private set; }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="name">Scenario name</param>
        /// <param name="mission">Mission</param>
        /// <param name="window">Time window for propagation</param>
        /// <exception cref="ArgumentException"></exception>
        /// <exception cref="ArgumentNullException"></exception>
        public Scenario(string name, Mission mission, in Window window)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException($"'{nameof(name)}' cannot be null or empty.", nameof(name));
            }

            Name = name;
            Mission = mission ?? throw new ArgumentNullException(nameof(mission));
            Window = window;
        }

        /// <summary>
        /// Add celestialItem involved in the simulation
        /// </summary>
        /// <param name="celestialItem"></param>
        /// <remarks>
        /// The scenario holds one body per NAIF identifier: a body of an identifier already added is ignored when its
        /// models (GM, radii, gravitational field, atmospheric model) are those of the body added first, and rejected
        /// otherwise (#674).
        /// </remarks>
        /// <exception cref="ArgumentNullException"></exception>
        /// <exception cref="ArgumentException">A body of the same NAIF identifier with other models was added
        /// before.</exception>
        public void AddCelestialItem(Body.CelestialItem celestialItem)
        {
            if (celestialItem == null) throw new ArgumentNullException(nameof(celestialItem));
            if (_celestialBodies.TryGetValue(celestialItem, out var added))
            {
                var difference = added.ModelDifference(celestialItem);
                if (difference != null)
                {
                    throw new ArgumentException(
                        $"The scenario already holds {added.Name} (NAIF {added.NaifId}), and {celestialItem.Name} has " +
                        $"another {difference}: a scenario takes one model per body. Add one of them.",
                        nameof(celestialItem));
                }

                return;
            }

            _celestialBodies.Add(celestialItem);
        }

        /// <summary>
        /// Add spacecraft to scenario
        /// </summary>
        /// <param name="spacecraft">The spacecraft.</param>
        /// <remarks>
        /// The scenario holds one spacecraft per NAIF identifier (#804, step 10 of #850): the same instance added again is
        /// a no-op, and a different spacecraft of an identifier the scenario holds is refused, since two spacecraft of one
        /// identifier cannot both be simulated and written under it. Before, it was ignored with no exception: neither
        /// simulated nor listed in <see cref="Spacecrafts"/> and the summary.
        /// </remarks>
        /// <exception cref="ArgumentNullException"><paramref name="spacecraft"/> is null.</exception>
        /// <exception cref="ArgumentException">The scenario holds another spacecraft of the NAIF identifier of
        /// <paramref name="spacecraft"/>; the scenario is unchanged.</exception>
        public void AddSpacecraft(Body.Spacecraft.Spacecraft spacecraft)
        {
            if (spacecraft == null) throw new ArgumentNullException(nameof(spacecraft));
            // By identifier whatever the runtime type, which the equality of the set compares too (a subclass of
            // Spacecraft of the same identifier is another spacecraft of it)
            var held = _spacecrafts.FirstOrDefault(item => item.NaifId == spacecraft.NaifId);
            if (held != null)
            {
                if (ReferenceEquals(held, spacecraft))
                {
                    return;
                }

                throw new ArgumentException(
                    $"The scenario already holds the spacecraft {held.Name} of NAIF identifier {held.NaifId}, and " +
                    $"{spacecraft.Name} has the same identifier: a scenario simulates one spacecraft per identifier. Give " +
                    "each spacecraft its own NAIF identifier.", nameof(spacecraft));
            }

            _spacecrafts.Add(spacecraft);
        }

        /// <summary>
        /// Add site to scenario
        /// </summary>
        /// <param name="site"></param>
        /// <exception cref="ArgumentNullException"></exception>
        public void AddSite(Site site)
        {
            if (site == null) throw new ArgumentNullException(nameof(site));
            _sites.Add(site);
        }

        public void AddStar(Star star)
        {
            if (star == null) throw new ArgumentNullException(nameof(star));
            _stars.Add(star);
        }

        /// <summary>
        /// Propagate this scenario with the settings of <paramref name="options"/> (R06 of #668): each spacecraft, in
        /// turn, as <see cref="Body.Spacecraft.Spacecraft.Propagate(Window, PropagationOptions, System.Threading.CancellationToken)"/> does, with the bodies of
        /// the scenario (<see cref="AddCelestialItem"/>) as its third bodies when
        /// <see cref="PropagationOptions.ThirdBodies"/> is null; each star at a step of the window length / 1000, at most
        /// 60 s (#955, C10: at least the output step before 12.0.0), the step of its SPK, its reads its closed form.
        /// </summary>
        /// <remarks>
        /// <see cref="PropagationOptions.ThirdBodies"/> and the bodies of the scenario are one setting (section A of the
        /// re-baseline of #668, decided by S. Guillet, 2026-11-19): given with a scenario that holds no body, the list
        /// applies; given with a scenario that holds bodies, it must hold the same ones, each spacecraft's central body
        /// aside (the list of <see cref="PropagationSolution.Options"/> omits it), with the same models, or the call throws
        /// before anything is propagated. Synchronous and sequential: a spacecraft whose central body has a geopotential
        /// may share it with the others, each propagation building its own field. It replaces the three
        /// <c>SimulateAsync</c> overloads of flags, removed in 11.0.0 (R07 and R28 of #668): the settings of their
        /// integrator, flags and step give each spacecraft their run, bit for bit (the overload without a factory,
        /// <see cref="VVIntegratorOptions"/> with its step).
        /// <para>
        /// Cancellation (R28 of #668): <paramref name="cancellationToken"/> is read once the settings are checked, before
        /// anything changes, so that a token already cancelled changes nothing; then before each star and each
        /// spacecraft, and inside each spacecraft's propagation (see
        /// <see cref="Body.Spacecraft.Spacecraft.Propagate(Window, PropagationOptions, System.Threading.CancellationToken)"/>).
        /// A simulation stopped returns no summary and leaves <see cref="IsSimulated"/> false: the stars and spacecraft
        /// propagated before the stop are complete, the spacecraft it stopped in is left as a stopped propagation leaves it
        /// (C2 of lot L4), the later ones are untouched.
        /// </para>
        /// </remarks>
        /// <param name="options">The settings; null for <see cref="PropagationOptions.Default"/>.</param>
        /// <param name="cancellationToken">The token that stops the simulation; none by default.</param>
        /// <returns>The summary of the simulation.</returns>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled; the exception
        /// carries it.</exception>
        /// <exception cref="InvalidOperationException">There is nothing to simulate; or a run holds one of its spacecraft
        /// (one run at a time per spacecraft, #793, decision 43 of #668: the simulation takes the run guards of all its
        /// spacecraft at its start, after its window check and before its third-body check and its token, all or none,
        /// O3 of step 3 of #850), and nothing runs; or a spacecraft starts its run with a total mass of 0 while
        /// <paramref name="options"/> turn on drag, solar, albedo or thermal radiation pressure, which divide by it,
        /// checked after the third-body check and before the token, and nothing runs (#813, step 10 of #850); or a
        /// propagation throws it (see
        /// <see cref="Body.Spacecraft.Spacecraft.Propagate(Window, PropagationOptions, System.Threading.CancellationToken)"/>).</exception>
        /// <exception cref="ArgumentException">The window of the scenario has zero length, whatever the scenario holds
        /// (stars alone included), checked before anything runs (decisions 7 and 18 of lot L4 of #668); or
        /// <see cref="PropagationOptions.ThirdBodies"/> differs from the bodies of the scenario; or the fixed step of
        /// <see cref="PropagationOptions.Integrator"/>, a fixed-step <see cref="RK78Integrator"/> (#768) or a
        /// <see cref="VVIntegrator"/> (#864), divides the run of a spacecraft into more steps than an array can store, with
        /// the variational equations its run would enable (the covariance it propagates, under Auto when its initial
        /// orbital parameters carry one at the start of the window), naming <c>options</c> as that run's propagator does:
        /// checked spacecraft by spacecraft before its mass check, after the third-body check and before the token, so no
        /// star or spacecraft runs (#923: before, the stars were propagated again first); or the initial orbital parameters
        /// of a spacecraft are in a frame that is not inertial or are mean elements other than a TLE, naming
        /// <c>spacecraft</c> as that run's propagator does, checked spacecraft by spacecraft before its central body, in
        /// the order of that propagator (#946); or a third body of a spacecraft (a body of the scenario, or of <see cref="PropagationOptions.ThirdBodies"/>,
        /// its central body left out) has a GM that is NaN, ±Infinity or negative, naming <c>options</c> as that run's
        /// propagator does: checked spacecraft by spacecraft, a kernel-backed one left out, after its steps and before its
        /// mass, so no star or spacecraft runs and <see cref="IsSimulated"/> is unchanged (#940, decided by S. Guillet, 2026-12-07:
        /// before, NaN and ±Infinity failed inside the run of the spacecraft after its re-arm, the stars propagated, and a
        /// negative GM repelled it); a body of GM 0 is accepted; or the settings of <see cref="PropagationOptions.Integrator"/> contradict each other, the first check of
        /// each run, which the integrator of that check makes before anything runs (#923); or a propagation throws
        /// it; or the central body of a spacecraft (the observer of its initial orbital parameters, the Sun for a star or a
        /// barycentre) has a GM that is not finite and above 0 (a body of the kernels without <c>BODYnnn_GM</c>, a natural
        /// body whose data provider gives NaN, an infinity or a negative GM), naming <c>spacecraft</c> as that run's
        /// propagator does: checked spacecraft by spacecraft, a kernel-backed one left out, after the settings of the
        /// integrator and the frame and the orbit of its initial orbital parameters, as its run's propagator checks them,
        /// and before its steps, its third bodies and its mass, so no star or spacecraft runs and <see cref="IsSimulated"/> is unchanged (#946,
        /// decided by S. Guillet, 2026-12-09: before, unless <see cref="PropagationOptions.ThirdBodies"/> was given, the
        /// stars and the spacecraft before it ran first).</exception>
        public ScenarioSummary Simulate(PropagationOptions options = null, CancellationToken cancellationToken = default)
        {
            options ??= PropagationOptions.Default;
            if (_spacecrafts.Count == 0 && _sites.Count == 0 && _stars.Count == 0)
            {
                throw new InvalidOperationException("There is nothing to simulate");
            }

            // Before any star is propagated, whatever the scenario holds (decisions 7 and 18 of lot L4 of #668)
            Propagator.PropagatorBase.RequireWindowLength(Window);

            // The run guards of all its spacecraft, all or none (O3 of step 3 of #850, decided by S. Guillet, 2026-11-30):
            // after the checks of the scenario's own arguments, before the third-body check, which reads the spacecraft, and
            // the token, as a run takes its guard before its checks and its token; a busy spacecraft refuses the simulation
            // before anything runs, and no plan of its spacecraft changes until it returns
            var held = new object();
            var spacecrafts = _spacecrafts.ToArray();
            Body.Spacecraft.Spacecraft.EnterRuns(spacecrafts, held);
            try
            {
                if (options.ThirdBodies != null && _celestialBodies.Count > 0)
                {
                    foreach (var spacecraft in spacecrafts)
                    {
                        RequireSameThirdBodies(options.ThirdBodies, spacecraft);
                    }
                }

                // A central body whose GM is not finite and above 0 (#946); a fixed step whose segment the run of a spacecraft could not store (#768, #864), refused before anything
                // runs with the exception of that run, which its propagator's constructor throws, before its run checks the
                // mass (#923); then a spacecraft of mass 0 with a force that divides by its mass, refused before anything
                // runs, as its own run refuses it before anything changes (#813, step 10 of #850); spacecraft by spacecraft,
                // in the order of their runs; a kernel-backed spacecraft, which takes no run, left to its own refusal
                // Between them, a third body whose GM is NaN, +-Infinity or negative, the bodies of the scenario or
                // PropagationOptions.ThirdBodies, one setting of options, its central body left out, refused with the
                // exception of the run's propagator, which checks it before the mass of its run (#940)
                var massForces = options.MassDependentForces();
                var thirdBodies = options.ThirdBodies ?? (IReadOnlyCollection<Body.CelestialItem>)_celestialBodies;
                // The settings of the integrator first, as each run's propagator checks them first (#923)
                options.Integrator.Validate();
                foreach (var spacecraft in spacecrafts.Where(item => !item.IsSpiceBacked))
                {
                    // Then, in the order of the run's propagator, the frame and the orbit of the initial orbital
                    // parameters, then a central body whose GM is not finite and above 0, which it refuses before its
                    // steps (#946, decided by S. Guillet, 2026-12-09: before, the stars and the spacecraft before it ran
                    // first when ThirdBodies was null)
                    Propagator.PropagatorBase.ValidateInertialFrame(spacecraft);
                    Propagator.PropagatorBase.ValidateOsculatingInitialOrbit(spacecraft);
                    Propagator.CentralBodyPropagator.RequireCentralBodyGravitationalParameter(spacecraft);
                    Propagator.CentralBodyPropagator.RequireStorableSteps(Window, spacecraft, options);
                    Propagator.PropagatorBase.RequireThirdBodies(thirdBodies,
                        Propagator.CentralBodyPropagator.CentralBodyId(spacecraft), nameof(options));
                    Propagator.PropagatorBase.RequirePositiveMass(spacecraft, spacecraft.GetMassAtRunStart(), massForces);
                }

                // Before anything changes, so that a token already cancelled changes nothing (decision 6 of lot L4 of #668)
                cancellationToken.ThrowIfCancellationRequested();
                IsSimulated = false;
                foreach (var star in _stars)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    star.Propagate(Window, StarStep());
                }

                // The summary of each spacecraft from the records of its solution, in scenario order (decision 59 of #668)
                var summaries = new List<Body.Spacecraft.SpacecraftSummary>(spacecrafts.Length);
                foreach (var spacecraft in spacecrafts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var solution = spacecraft.Propagate(Window, options, _celestialBodies, held, cancellationToken);
                    summaries.Add(new Body.Spacecraft.SpacecraftSummary(spacecraft, solution.Maneuvers));
                }

                IsSimulated = true;
                return new ScenarioSummary(Window, summaries.AsReadOnly());
            }
            finally
            {
                Body.Spacecraft.Spacecraft.ExitRuns(spacecrafts, held);
            }
        }

        // The list of the options and the bodies of the scenario name the same bodies with the same models, the central
        // body of the spacecraft aside (section A of the re-baseline of #668)
        private void RequireSameThirdBodies(IReadOnlyList<Body.CelestialItem> thirdBodies,
            Body.Spacecraft.Spacecraft spacecraft)
        {
            int central = Propagator.CentralBodyPropagator.ResolveCentralBody(spacecraft).NaifId;
            var given = thirdBodies.Where(body => body.NaifId != central).GroupBy(body => body.NaifId)
                .ToDictionary(group => group.Key, group => group.First());
            var held = _celestialBodies.Where(body => body.NaifId != central).ToDictionary(body => body.NaifId);
            bool same = given.Count == held.Count && given.All(pair =>
                held.TryGetValue(pair.Key, out var body) && body.ModelDifference(pair.Value) == null);
            if (!same)
            {
                throw new ArgumentException(
                    $"PropagationOptions.ThirdBodies ({string.Join(", ", given.Values.Select(body => body.Name))}) differs " +
                    $"from the bodies of the scenario ({string.Join(", ", held.Values.Select(body => body.Name))}), the " +
                    $"central body of {spacecraft.Name} aside: they are one setting. Leave ThirdBodies null to take the " +
                    "bodies of the scenario, or give the same bodies.", "options");
            }
        }

        // The step of a star: the window length / 1000, at most 60 s and at least one tick (#955, C10: a star's reads are its
        // closed form, the step reaches its SPK only)
        private TimeSpan StarStep()
        {
            var starStepSize = Window.Length / 1000.0;
            // One tick at least: a window of less than 500 ticks would round the step to zero
            if (starStepSize < TimeSpan.FromTicks(1)) return TimeSpan.FromTicks(1);
            return starStepSize > TimeSpan.FromMinutes(1.0) ? TimeSpan.FromMinutes(1.0) : starStepSize;
        }

        
        #region Operators
        public bool Equals(Scenario other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return Name == other.Name && Mission == other.Mission;
        }

        public override bool Equals(object obj)
        {
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            if (obj.GetType() != this.GetType()) return false;
            return Equals((Scenario)obj);
        }

        public override int GetHashCode()
        {
            return Name.GetHashCode();
        }

        public static bool operator ==(Scenario left, Scenario right)
        {
            return Equals(left, right);
        }

        public static bool operator !=(Scenario left, Scenario right)
        {
            return !Equals(left, right);
        }
        #endregion
    }
}