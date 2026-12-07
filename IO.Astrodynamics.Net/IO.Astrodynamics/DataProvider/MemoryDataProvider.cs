using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using StateOrientation = IO.Astrodynamics.OrbitalParameters.StateOrientation;
using StateVector = IO.Astrodynamics.OrbitalParameters.StateVector;

namespace IO.Astrodynamics.DataProvider;

/// <summary>
/// A data provider that reads states, orientations and body information stored in memory.
/// </summary>
/// <remarks>
/// Its reads follow the contract of the SPICE provider (#680): a target without stored states or read outside them, and a
/// frame read outside its stored orientations, throw <see cref="InvalidOperationException"/>, the type SPICE throws for the
/// same situations and the type the library's handlers of missing data catch, so a body whose barycentre's data the
/// provider lacks builds without an orbit and with an infinite sphere of influence, as on SPICE; a frame neither added nor
/// known to the provider (ICRF, GCRF, ECLIPJ2000, TEME, CIRS and TIRS, #559, #656) throws <see cref="ArgumentException"/>,
/// from <see cref="FrameTransformationToIcrf"/> and, since #559, from <see cref="GetEphemeris"/> (a body-fixed frame such as
/// IAU_EARTH or ITRF93 included, unless its orientations were added). A NAIF id without body information throws <see cref="ArgumentException"/> naming
/// <c>naifId</c>, as the SPICE provider for an id SPICE does not name or that is not a celestial body's (#672), and so do
/// <c>new CelestialBody(id)</c> and <see cref="CelestialItem.Create"/> of that id (#680, decided by S. Guillet,
/// 2026-11-14: a bad argument gives <see cref="ArgumentException"/>), except <see cref="CelestialItem.Create"/> of a
/// Lagrange point (391 to 395), which reads the point's state at J2000 TDB, not its information: a missing state builds the
/// point without an orbit, as on SPICE, and a read of it at an epoch without its state throws
/// <see cref="InvalidOperationException"/> (#862, decided by S. Guillet, 2026-12-05). A body whose barycentre's information the provider
/// lacks still builds without an orbit, as on SPICE, which names every barycentre. An identifier of 1000000000 and above, a star's, throws the
/// <see cref="ArgumentException"/> of the SPICE provider, naming <c>naifId</c>, before the lookup, and a record of one is
/// not stored (#931). The static objects of
/// <see cref="SolarSystemObjects.Barycenters"/>, <see cref="SolarSystemObjects.PlanetsAndMoons"/> and
/// <see cref="SolarSystemObjects.Stars"/> read the provider at the first read of a member that needs its data: a provider
/// set before their first read and lacking their data makes each such read throw its exception, until the data are added
/// (before 11.0.0 their type initializers threw a <see cref="TypeInitializationException"/> kept for the process).
/// </remarks>
public class MemoryDataProvider : IDataProvider
{
    private Dictionary<string, StoredOrientations> _stateOrientationsToICRF = new Dictionary<string, StoredOrientations>();
    private Dictionary<int, StoredStates> _stateVectors = new Dictionary<int, StoredStates>();
    private Dictionary<int, CelestialBodyInfo> _celestialBodies = new Dictionary<int, CelestialBodyInfo>();

    /// <exception cref="ArgumentException">No orientation of <paramref name="source"/> was ever added, and the provider does not
    /// know it: neither ICRF, GCRF, ECLIPJ2000 (#559), nor TEME, CIRS or TIRS (#656), by name in any case for the last
    /// three.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="epoch"/> is outside the stored orientations of
    /// <paramref name="source"/> (#680; <see cref="ArgumentException"/> before 11.0.0).</exception>
    /// <remarks>
    /// A frame named TEME, CIRS or TIRS, in any case, is <see cref="Frame.TEME"/>, <see cref="Frame.CIRS"/> or
    /// <see cref="Frame.TIRS"/>, the managed frames, which need no stored orientation (#451, the routing of #562, #656), and
    /// so is an instance of <see cref="ItrsFrame"/>, by its type (#340); its
    /// orientation is labelled with <paramref name="source"/>. An orientation added under one of those names is not read
    /// (#656; before 11.0.0 the stored orientations of a frame named CIRS or TIRS were read), and none can be since #744. Any other frame is read from
    /// the orientations added under its name; a frame without any is known by its definition when the library has it (#559):
    /// <see cref="Frame.ICRF"/> and <see cref="Frame.GCRF"/>, the identity, which no orientation can be added under (#744),
    /// and <see cref="Frame.ECLIPJ2000"/>, SPICE's fixed rotation of the J2000 obliquity (84381.448″ about x, the default
    /// frame of the bodies), so that a body built on this provider reads its orbit in it without stored orientations.
    /// </remarks>
    public StateOrientation FrameTransformationToIcrf(in Time epoch, Frame source)
    {
        if (SpiceApi.ManagedOrientationToIcrf(epoch, source) is { } managed)
        {
            return managed;
        }

        if (!_stateOrientationsToICRF.TryGetValue(source.Name, out var stateOrientations))
        {
            return DefinedOrientationToIcrf(epoch, source) ?? throw new ArgumentException(SpiceApi.WithIcrfHint(source.Name,
                $"Frame not found ({source}): no orientation was added to this MemoryDataProvider under the name '{source.Name}', and it does not define it."));
        }

        if (stateOrientations.Entries.TryGetValue(epoch, out var stateOrientation))
        {
            return stateOrientation;
        }

        // A frame is added with its first entry (AddStateOrientationToIcrf): its entries are never empty, and their first and
        // last keys are kept by each add, so the range is checked without enumerating the keys (#922)
        if (stateOrientations.IsOutside(epoch))
        {
            throw new InvalidOperationException($"No state orientation found for the frame ({source}) at this epoch {epoch}");
        }

        // The entries around the epoch, interpolated by the exact SLERP of StateOrientation.Interpolate; the result is not
        // stored, so that a read depends on the entries only, not on the reads before it (#548); the entries in the order of
        // their keys, built at the first read after an add (#922: a list of the keys was built at each read)
        var sorted = stateOrientations.Sorted();
        int next = ~Array.BinarySearch(sorted.Epochs, epoch);
        return sorted.Orientations[next - 1].Interpolate(sorted.Orientations[next], epoch);
    }

    /// <summary>
    /// SPICE's obliquity of the ecliptic at J2000, the angle of its built-in frame ECLIPJ2000 from J2000 about x: 84381.448″
    /// (CSPICE <c>chgirf.c</c>, the IAU 1976 value), in radians.
    /// </summary>
    internal static readonly double EclipticJ2000Obliquity = 84381.448 / 3600.0 * Constants.Deg2Rad;

    // The orientation of a frame the provider knows by definition, labelled with the frame given, or null (#559)
    private static StateOrientation DefinedOrientationToIcrf(in Time date, Frame frame)
    {
        if (HasIcrfAxes(frame))
        {
            return new StateOrientation(Quaternion.Identity, Vector3.Zero, date, frame);
        }

        if (frame == Frame.ECLIPJ2000)
        {
            // ECLIPJ2000 -> J2000 is the rotation by +obliquity about x (J2000 -> ECLIPJ2000 is SPICE's ROTATE(obliquity, 1))
            return new StateOrientation(new Quaternion(Vector3.VectorX, EclipticJ2000Obliquity), Vector3.Zero, date, frame);
        }

        return null;
    }

    // ICRF and GCRF share their axes (#543): a frame of either name, in any case, needs no rotation
    private static bool HasIcrfAxes(Frame frame) => frame == Frame.ICRF || frame == Frame.GCRF;

    // The orientation of a frame to ICRF for a state of this provider: the identity for the ICRF axes (the stored states are
    // ICRF; nothing can be stored under their names, #744), the provider's own orientation otherwise
    private StateOrientation OrientationToIcrfForStates(in Time date, Frame frame) =>
        HasIcrfAxes(frame) ? null : FrameTransformationToIcrf(date, frame);

    // The stored state of the target about the solar system barycentre, in ICRF: a state stored in another frame is rotated
    // to ICRF by the orientation of its frame at the date, r' = R r, v' = R v - (R ω) × r' (OrbitalParameters.ToFrame)
    private StateVector GetEphemerisFromICRF(in Time date, ILocalizable target)
    {
        if (target.NaifId == 0)
        {
            return new StateVector(Vector3.Zero, Vector3.Zero, new Barycenter(0, date), date, Frame.ICRF);
        }

        // A known item without data: the type SPICE throws (#680)
        if (!_stateVectors.TryGetValue(target.NaifId, out var stored) || stored.Entries.Count == 0)
        {
            throw new InvalidOperationException($"No state vectors found for this target ({target.NaifId}) at this date {date}");
        }

        // The first and last keys kept by each add: the range is checked without enumerating the keys (#922)
        var stateVectors = stored.Entries;
        if (stored.IsOutside(date))
        {
            throw new InvalidOperationException($"No state vector found for this target {target.NaifId} at this date {date}");
        }

        // The stored states only: an interpolated read is not stored, so that it does not become a node of the reads after
        // it (#548); the 8 states nearest to the date by their own epochs, of a near-coincident pair the farther one left
        // out, and a balanced stencil where they amplify the errors of the states more than the bound, as the stored states
        // of a spacecraft (#742, #859, #861)
        var state = stateVectors.TryGetValue(date, out var stateVector)
            ? stateVector
            : Lagrange.InterpolateSorted(stored.Sorted(), date, 8, PropagatedEphemeris.StencilSpacingFraction, PropagatedEphemeris.StencilLebesgueBound);
        var orientation = OrientationToIcrfForStates(date, state.Frame);
        if (orientation == null)
        {
            return state;
        }

        var position = state.Position.Rotate(orientation.Rotation);
        var velocity = state.Velocity.Rotate(orientation.Rotation) - orientation.AngularVelocity.Rotate(orientation.Rotation).Cross(position);
        return new StateVector(position, velocity, state.Observer, date, Frame.ICRF);
    }

    /// <summary>
    /// The geometric state of <paramref name="target"/> relative to <paramref name="observer"/> in <paramref name="frame"/>,
    /// from the states stored about the solar system barycentre.
    /// </summary>
    /// <remarks>
    /// The stored states of the two items are taken in ICRF (a state stored in another frame rotated by the provider's
    /// orientation of that frame), subtracted, then rotated into <paramref name="frame"/> by the provider's orientation of it
    /// (<see cref="FrameTransformationToIcrf"/>), as <see cref="OrbitalParameters.OrbitalParameters.ToFrame"/> does: r' = R r,
    /// v' = R v + ω × r', ω the angular velocity of ICRF relative to the frame in its axes. A frame of ICRF's axes (ICRF,
    /// GCRF) is not rotated, so a read in ICRF is the stored numbers subtracted, as before (#559). Before 11.0.0 the
    /// difference was returned in ICRF whatever the frame, labelled with the frame asked: an ECLIPJ2000 read was 5.76e10 m
    /// off in z for the Earth-Moon barycentre.
    /// The provider holds geometric states only: it computes no light time and no stellar aberration (#559, decided by
    /// S. Guillet, 2026-11-17), so any <paramref name="aberration"/> but <see cref="Aberration.None"/> throws; before 11.0.0
    /// the geometric state was returned.
    /// <para>
    /// A stored state is read at the epoch it was added under; between them, the state is the 8-point Lagrange interpolation
    /// of the states of the item nearest to <paramref name="epoch"/> by their own epochs, the rule of the stored states of
    /// a spacecraft (#742): of two states nearer each other than a twentieth of the mean spacing of those 8, the one
    /// farther from the epoch is left out and the next one outwards taken, so that a near-coincident pair does not amplify
    /// the errors of the states (#859, decided by S. Guillet, 2026-12-05: before 11.3.0 every state was kept, the ISS's
    /// SGP4 states every 60 s with one more 11 ticks after the last read 5.1e3 m off). Without such a pair the read is the
    /// former one, bit for bit, for states added under epochs in the order of their own. Of states of one epoch, the one added under the latest epoch is read
    /// (<see cref="AddStateVector"/>). A read strictly between the first and the last state of the item whose stencil
    /// amplifies the errors of the states by more than 32 (the sum of the absolute values of its Lagrange coefficients)
    /// takes a balanced stencil, 4 states on each side of the epoch spaced as their distance to it, as the stored states of
    /// a spacecraft (#861, decided by S. Guillet, 2026-12-05): beside states added at a much shorter step, the 8 nearest lie
    /// on one side of the epoch and were extrapolated (5.1e11 m off SGP4 beside the ISS every 0.1 s amid states every
    /// 60 s, 8.0e-3 m now).
    /// </para>
    /// </remarks>
    /// <exception cref="NotSupportedException"><paramref name="aberration"/> is not <see cref="Aberration.None"/> (#559).</exception>
    /// <exception cref="InvalidOperationException">The target or the observer has no stored state, or none around
    /// <paramref name="epoch"/> (#680; <see cref="ArgumentException"/> before 11.0.0); or <paramref name="frame"/>, or the
    /// frame of a stored state, is read outside its stored orientations.</exception>
    /// <exception cref="ArgumentException"><paramref name="frame"/>, or the frame of a stored state, is neither stored nor
    /// known to the provider (<see cref="FrameTransformationToIcrf"/>).</exception>
    public StateVector GetEphemeris(in Time epoch, ILocalizable target, ILocalizable observer, Frame frame, Aberration aberration)
    {
        if (aberration != Aberration.None)
        {
            throw new NotSupportedException(
                $"The memory data provider holds geometric states only: the aberration {aberration} cannot apply. Read with Aberration.None.");
        }

        if (target.NaifId == observer.NaifId)
        {
            return new StateVector(Vector3.Zero, Vector3.Zero, observer, epoch, frame);
        }

        var targetFromSSB = GetEphemerisFromICRF(epoch, target);
        var observerFromSSB = GetEphemerisFromICRF(epoch, observer);
        var position = targetFromSSB.Position - observerFromSSB.Position;
        var velocity = targetFromSSB.Velocity - observerFromSSB.Velocity;

        var orientation = OrientationToIcrfForStates(epoch, frame);
        if (orientation != null)
        {
            var toFrame = orientation.Rotation.Conjugate();
            position = position.Rotate(toFrame);
            velocity = velocity.Rotate(toFrame) + orientation.AngularVelocity.Cross(position);
        }

        return new StateVector(position, velocity, observer, epoch, frame);
    }

    /// <exception cref="ArgumentException">No information was added for <paramref name="naifId"/>, the exception's
    /// <see cref="ArgumentException.ParamName"/> <c>naifId</c>: the type and the parameter <see cref="SpiceDataProvider"/>
    /// throws for an identifier SPICE does not name (#672). #680, decided by S. Guillet, 2026-11-14: a bad argument gives
    /// <see cref="ArgumentException"/>; <see cref="System.Collections.Generic.KeyNotFoundException"/> before 11.0.0. Or
    /// <paramref name="naifId"/> is 1000000000 or above, the identifier of a star of the library
    /// (<see cref="CelestialItem.IsStar"/>), refused before the lookup with the exception and the message of
    /// <see cref="SpiceDataProvider"/>, naming <c>naifId</c> (#931, decided by S. Guillet, 2026-12-07: before, the record
    /// held under such an identifier, which <see cref="AddCelestialBodyInfo"/> no longer stores, was returned).</exception>
    public CelestialBodyInfo GetCelestialBodyInfo(int naifId)
    {
        CelestialItem.ThrowIfStarId(naifId);
        if (!_celestialBodies.TryGetValue(naifId, out var info))
        {
            throw new ArgumentException(
                $"No celestial body information for the NAIF id {naifId}: add it with {nameof(AddCelestialBodyInfo)}.",
                nameof(naifId));
        }

        return info;
    }

    /// <summary>
    /// Store the information of celestial bodies, each under its <see cref="CelestialBodyInfo.NaifId"/>, replacing the
    /// information stored under that identifier.
    /// </summary>
    /// <param name="celestialBodyInfos">The records (<see cref="CelestialBodyInfo"/> since 11.0.0, the interop struct
    /// <c>IO.Astrodynamics.DTO.CelestialBody</c> before).</param>
    /// <exception cref="ArgumentNullException">The array or one of its records is null; nothing is stored.</exception>
    /// <exception cref="ArgumentException">A record's <see cref="CelestialBodyInfo.NaifId"/> is 1000000000 or above, the
    /// identifier of a star of the library (<see cref="CelestialItem.IsStar"/>), which <see cref="GetCelestialBodyInfo"/>
    /// refuses, so that the provider holds no record it would refuse to give (#931, decided by S. Guillet, 2026-12-07:
    /// before, it was stored and returned); <c>celestialBodyInfos</c>, nothing stored.</exception>
    public void AddCelestialBodyInfo(params CelestialBodyInfo[] celestialBodyInfos)
    {
        ArgumentNullException.ThrowIfNull(celestialBodyInfos);
        if (Array.IndexOf(celestialBodyInfos, null) >= 0)
        {
            throw new ArgumentNullException(nameof(celestialBodyInfos), "A record of the array is null.");
        }

        if (Array.Find(celestialBodyInfos, info => info.NaifId >= CelestialItem.FirstStarNaifId) is { } star)
        {
            throw new ArgumentException(
                $"The record {star.Name} has the NAIF identifier {star.NaifId}, that of a star of the library (1000000000 plus its catalog number), not of a natural body the data provider describes: {nameof(GetCelestialBodyInfo)} refuses it, so nothing is stored. Build a star with new Star(...) from its catalog.",
                nameof(celestialBodyInfos));
        }

        foreach (var body in celestialBodyInfos)
        {
            _celestialBodies[body.NaifId] = body;
        }
    }

    // The name of the ITRS, which a frame built by name does not route to an ItrsFrame (no Earth orientation parameters)
    private static bool IsItrsName(Frame frame) => string.Equals(frame.Name, "ITRS", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Store the orientation of <paramref name="frame"/> to ICRF at <paramref name="epoch"/>, read by
    /// <see cref="FrameTransformationToIcrf"/> and by the ephemeris reads in that frame.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="frame"/> is a frame the provider defines and never reads from
    /// stored entries, by name in any case: ICRF (J2000) and GCRF, the identity (the stored states are ICRF, #559; GCRF
    /// shares its axes, #543), and the managed TEME, CIRS and TIRS (#656) (#744, decided by S. Guillet, 2026-11-18; before
    /// 11.0.0 an orientation stored under ICRF or GCRF was returned by <see cref="FrameTransformationToIcrf"/> while the
    /// ephemeris reads took the identity, and one stored under TEME, CIRS or TIRS was never read), and ITRS, the name of
    /// <see cref="ItrsFrame"/>, which computes its own orientation (#340: an orientation stored under that name would be read
    /// by <c>new Frame("ITRS")</c> while an equal <see cref="ItrsFrame"/> computes its own). Nothing is stored.</exception>
    /// <remarks>
    /// An orientation added under an epoch equal to a stored one (the same instant, #512) replaces it. Each add keeps the first
    /// and last epochs of the frame's entries, which bound the reads, and the first read between the entries after the adds
    /// lists them once in the order of their epochs, so a read enumerates no entry (#922: each read listed every epoch). Reads
    /// may run concurrently; an add must not overlap a read or another add.
    /// </remarks>
    public void AddStateOrientationToIcrf(Frame frame, Time epoch, StateOrientation stateOrientation)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (HasIcrfAxes(frame) || SpiceApi.ManagedFrame(frame) != null || IsItrsName(frame))
        {
            throw new ArgumentException(
                $"The provider defines the frame {frame.Name} and never reads its stored orientations: ICRF and GCRF are the identity, TEME, CIRS, TIRS and ITRS the managed frames.",
                nameof(frame));
        }

        if (!_stateOrientationsToICRF.TryGetValue(frame.Name, out var stored))
        {
            stored = new StoredOrientations();
            _stateOrientationsToICRF[frame.Name] = stored;
        }

        stored.Add(epoch, stateOrientation);
    }

    /// <summary>
    /// Store the state of the object <paramref name="naifId"/> about the solar system barycentre under
    /// <paramref name="epoch"/>, replacing the state stored under an equal epoch (the same instant, #512).
    /// </summary>
    /// <remarks>
    /// A read at a stored epoch returns the state stored under it; a read between them interpolates the states by their own
    /// <see cref="OrbitalParameters.OrbitalParameters.Epoch"/> (<see cref="GetEphemeris"/>). Of states whose own epochs are
    /// the same instant, stored under different epochs, the reads between the entries interpolate the one stored under the
    /// latest epoch (#859, decided by S. Guillet, 2026-12-05). Reads may run concurrently; an add must not overlap a read
    /// or another add. Each add keeps the first and last epochs the states were added under, which bound the reads, and the
    /// first read after the adds sorts the states once, so a read enumerates no entry (#922: each read enumerated every
    /// epoch to find the last).
    /// </remarks>
    /// <param name="naifId">The NAIF identifier of the object.</param>
    /// <param name="epoch">The epoch the state is stored under, normally its own.</param>
    /// <param name="stateVector">The state, about the solar system barycentre.</param>
    public void AddStateVector(int naifId, Time epoch, StateVector stateVector)
    {
        if (!_stateVectors.TryGetValue(naifId, out var stored))
        {
            stored = new StoredStates();
            _stateVectors[naifId] = stored;
        }

        stored.Add(epoch, stateVector);
    }

    // The entries of one object or frame, by the epoch they were added under: their first and last keys, kept by each add,
    // bound the reads (#922: LINQ's Last() of a SortedDictionary enumerated every key at each read), and what the reads
    // between the entries need, built at the first read after an add (n adds cost one build, not n) and published as an
    // immutable value, so that concurrent reads need no lock: each may build it, the builds are equal and the first one
    // published is kept. An add, as the entries' SortedDictionary and the bounds, is not concurrent with a read (#859)
    private abstract class StoredEntries<TValue, TSorted> where TSorted : class
    {
        internal SortedDictionary<Time, TValue> Entries { get; } = new();

        private Time _first;

        private Time _last;

        private TSorted _sorted;

        // An epoch outside the keys, compared as the keys of the entries are, by instant (#512): the bounds are the least and
        // the greatest key, an epoch equal to a key as an instant keeping the bound already held, as the entries keep the
        // key they hold (the comparison of the reads does not depend on which of two labels of one instant is held)
        internal bool IsOutside(in Time epoch) => epoch < _first || epoch > _last;

        internal void Add(in Time epoch, TValue value)
        {
            if (Entries.Count == 0)
            {
                _first = epoch;
                _last = epoch;
            }
            else if (epoch < _first)
            {
                _first = epoch;
            }
            else if (epoch > _last)
            {
                _last = epoch;
            }

            Entries[epoch] = value;
            Volatile.Write(ref _sorted, null);
        }

        internal TSorted Sorted()
        {
            var sorted = Volatile.Read(ref _sorted);
            if (sorted != null)
            {
                return sorted;
            }

            sorted = Build(Entries);
            return Interlocked.CompareExchange(ref _sorted, sorted, null) ?? sorted;
        }

        protected abstract TSorted Build(SortedDictionary<Time, TValue> entries);
    }

    // The states of one object, the interpolation reading them sorted by their own epochs
    private sealed class StoredStates : StoredEntries<StateVector, StateVector[]>
    {
        // The states in strictly increasing order of their own epochs, as Lagrange.InterpolateSorted requires: a stable sort
        // of the entries, which are in the order of their keys, so of states of one epoch (one instant, #512) the last is
        // the one stored under the latest key, which is kept (#859, decided by S. Guillet, 2026-12-05)
        protected override StateVector[] Build(SortedDictionary<Time, StateVector> entries)
        {
            var states = new List<StateVector>(entries.Count);
            foreach (var state in entries.Values.OrderBy(x => x.Epoch))
            {
                if (states.Count > 0 && states[^1].Epoch == state.Epoch)
                {
                    states[^1] = state;
                }
                else
                {
                    states.Add(state);
                }
            }

            return states.ToArray();
        }
    }

    // The orientations of one frame, the interpolation reading them in the order of their keys
    private sealed class StoredOrientations : StoredEntries<StateOrientation, SortedOrientations>
    {
        protected override SortedOrientations Build(SortedDictionary<Time, StateOrientation> entries)
        {
            var epochs = new Time[entries.Count];
            var orientations = new StateOrientation[entries.Count];
            entries.Keys.CopyTo(epochs, 0);
            entries.Values.CopyTo(orientations, 0);
            return new SortedOrientations(epochs, orientations);
        }
    }

    // The keys of a frame's entries in increasing order, and the orientation of each
    private sealed record SortedOrientations(Time[] Epochs, StateOrientation[] Orientations);
}
