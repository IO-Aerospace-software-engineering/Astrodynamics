// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.DataProvider;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Body.Spacecraft;

/// <summary>
/// The frame of a spacecraft. A kernel-backed spacecraft reads its orientation from SPICE (its frame kernel and CK), at
/// each call, without storing it. A propagated spacecraft reads the attitude timeline of its last propagation, each law
/// evaluated on the state of its solution at the epoch read (#955, C9). Any other managed spacecraft reads the attitudes
/// added by hand (<see cref="AddStateOrientationToIcrf"/>), the identity of ICRF without any.
/// </summary>
/// <remarks>
/// <para>
/// The orientation is the rotation from the spacecraft frame to ICRF (<c>vectorIcrf = vectorInSpacecraft.Rotate(q)</c>),
/// labelled with the spacecraft frame, its source. For a propagated spacecraft it is that of the attitude in force at the
/// epoch, from the start of the solution to its end (#539): the identity of ICRF before the first activation, the
/// discrete attitude of an impulse (its front along ΔV) over its interval, and an attitude law evaluated on the state of
/// the solution there, in ICRF, about the centre the run resolved for it, with the body axes of the spacecraft of the run
/// (<see cref="Attitude.ComputeOrientation"/>, which is called after the run, any number of times and from any thread).
/// Its angular velocity is the central difference of the law over ±0.5 s inside the interval of its activation, one-sided
/// at its ends, zero for a discrete attitude. A read outside the solution throws, but within the light time of a corrected
/// read (#527), where the states are stepped beyond the ends. Before 12.0.0 a propagation sampled each law at its output
/// epochs into an attitude record that was interpolated, a residual against the law that grew as the square of the
/// output step (#592: 1.5e-3 to 2.1e-3 rad at 60 s on an inclined LEO, up to π in roll near the singular direction of a
/// single-vector law).
/// </para>
/// <para>
/// The attitudes added by hand are discrete: each holds until the next one, with a zero angular velocity, and two within
/// <see cref="SameEpochTolerance"/> are one epoch, the later added replacing the earlier.
/// </para>
/// <para>
/// <see cref="Spacecraft.WriteOrientation(FileInfo, Window, TimeSpan)"/> writes the attitude as SPICE defines a CK: the C-matrix, ICRF to the
/// spacecraft frame (the conjugate of the rotation, #529 part 1), in J2000, over the window of the call; for a propagated
/// spacecraft at the start of the window, at each activation, at each epoch of the grid of the call inside the interval of
/// a law and <see cref="DiscreteChangeLead"/> before the discrete change that ends it, with the rate of the law; the earlier attitude repeated <see cref="DiscreteChangeLead"/>
/// before each other discrete change, so that the CK's interpolation of its single interval holds a discrete attitude up
/// to its change.
/// </para>
/// </remarks>
public class SpacecraftFrame : Frame
{
    /// <summary>
    /// The lead before a discrete attitude change at which the CK repeats the earlier attitude: 1 µs. The CK's epochs are
    /// the encoded SCLK of the spacecraft's clock, a double counting 65 536 ticks per second from 1957-01-01
    /// (Templates/ClockTemplate.tsc), whose spacing is 2.4e-7 s up to 2^47 ticks (2025-01-19 03:13 TDB) and 4.8e-7 s from
    /// then to the end of its partition (2^48 ticks, 2093): the lead is 2.1 spacings from 2025-01-19 (4.2 before), so the
    /// records stay strictly increasing.
    /// </summary>
    internal const double DiscreteChangeLead = 1.0e-6;

    /// <summary>
    /// Two attitudes closer than this, 2 µs (twice <see cref="DiscreteChangeLead"/>), are one epoch: a chain of
    /// activations each within it of the one before is one activation, the later in the chain in force, and an attitude
    /// added by hand replaces those within it. A record of the CK repeated <see cref="DiscreteChangeLead"/> before an entry
    /// then follows the previous one by at least <see cref="DiscreteChangeLead"/>.
    /// </summary>
    internal const double SameEpochTolerance = 2.0 * DiscreteChangeLead;

    private readonly IDataProvider _dataProvider;

    // The attitudes added by hand, discrete, in epoch order: rotations to ICRF labelled with the spacecraft frame
    private readonly List<StateOrientation> _record = new();

    // No region of this lock calls SPICE or reads a solution: a leaf of the lock order
    private readonly object _recordLock = new();

    public Spacecraft Spacecraft { get; }

    /// <summary>
    /// A node of the CK of the attitude: its epoch, its rotation to ICRF and the angular velocity of the spacecraft relative
    /// to ICRF in ICRF, whether it continues the law of the node before it (the CK interpolates between them), and whether
    /// it is the node of that law <see cref="DiscreteChangeLead"/> before the discrete change that follows it.
    /// </summary>
    internal readonly record struct AttitudeNode(Time Epoch, Quaternion Rotation, Vector3 Rate, bool Continues, bool IsLead);

    /// <summary>
    /// The frame of <paramref name="spacecraft"/>, named <c>Name + "_FRAME"</c>, of id NaifId × 1000, computed in checked
    /// arithmetic: the spacecraft constructors keep it an int (a NAIF id in [-2147483, -1], #676).
    /// </summary>
    /// <remarks>
    /// Internal since 11.0.0 (#799(d), decision 78 of #668, decided by S. Guillet, 2026-11-23): a spacecraft builds its
    /// frame, <see cref="Spacecraft.Frame"/>; a frame built apart from it held an empty attitude record, which no
    /// propagation filled.
    /// </remarks>
    /// <exception cref="OverflowException">NaifId × 1000 is not an int.</exception>
    internal SpacecraftFrame(Spacecraft spacecraft) : base(spacecraft.Name + "_FRAME", checked(spacecraft.NaifId * 1000))
    {
        Spacecraft = spacecraft;
        _dataProvider = Configuration.Instance.DataProvider;
    }

    private protected override bool ReadsOrientationCache => false;

    // The attitude timeline of the last propagation of the spacecraft, null without one
    private AttitudeTimeline Timeline => Spacecraft.LastPropagation?.Attitude;

    /// <summary>
    /// The rotation from the spacecraft frame to ICRF at <paramref name="epoch"/>, with the angular velocity of ICRF relative
    /// to the spacecraft, in the spacecraft frame (<see cref="Frame.GetStateOrientationToIcrf"/>): for a kernel-backed
    /// spacecraft its CK; for a propagated one the attitude timeline of its last propagation, a law evaluated on the state
    /// of its solution at the epoch (<see cref="SpacecraftFrame"/>'s remarks); otherwise the attitude added by hand in force
    /// at the epoch (the first before the first), with a zero angular velocity, the identity of ICRF without any.
    /// </summary>
    /// <exception cref="InvalidOperationException">The spacecraft is propagated and the epoch lies outside its solution
    /// (#955, C9: before 12.0.0 the first or the last sample of the record was held).</exception>
    public override StateOrientation GetStateOrientationToIcrf(Time epoch) => OrientationToIcrfWithin(epoch, 0.0);

    /// <summary>
    /// <see cref="GetStateOrientationToIcrf"/>, an epoch up to <paramref name="margin"/> seconds outside the solution of a
    /// propagated spacecraft read there: the light time of a read at t ∓ lt of the frame's centre (#739, #527).
    /// </summary>
    internal override StateOrientation OrientationToIcrfWithin(in Time epoch, double margin)
    {
        // Kernel-backed spacecraft: SPICE at each call (requires FK+CK kernels loaded), nothing stored
        if (Spacecraft.IsSpiceBacked)
            return ReadFromProvider(_dataProvider, epoch);

        var (rotation, rate) = Orientation(epoch, margin, true);
        // The rate of the spacecraft relative to ICRF in ICRF, in the convention of the frames: that of ICRF relative to
        // the spacecraft, in the spacecraft frame, the source of the rotation and its label
        return new StateOrientation(rotation, rate.Inverse().Rotate(rotation.Conjugate()), epoch, this);
    }

    // The rotation alone, without the rate of a law (#955, C9: computed only where a velocity is rotated, and for the CK)
    private protected override Quaternion RotationToIcrf(in Time date) =>
        Spacecraft.IsSpiceBacked ? base.RotationToIcrf(date) : Orientation(date, 0.0, false).Rotation;

    // The orientation of a managed spacecraft: the timeline of its solution, or the attitudes added by hand
    private (Quaternion Rotation, Vector3 Rate) Orientation(in Time epoch, double margin, bool withRate)
    {
        if (Timeline is { } timeline)
        {
            return timeline.OrientationWithin(epoch, margin, withRate) ??
                   throw Spacecraft.OutsideTrajectory(Spacecraft.Trajectory, epoch, margin);
        }

        lock (_recordLock)
        {
            if (_record.Count == 0)
            {
                return (Quaternion.Identity, Vector3.Zero);
            }

            // The entry at the epoch, or the one before it, the first before the first
            int index = Find(epoch);
            int held = index >= 0 ? index : System.Math.Max(~index - 1, 0);
            return (_record[held].Rotation, Vector3.Zero);
        }
    }

    // The index of the entry at the date, or the complement of the index of the first entry after it
    private int Find(in Time date)
    {
        int lo = 0, hi = _record.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int c = _record[mid].Epoch.CompareTo(date);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1;
            else hi = mid - 1;
        }

        return ~lo;
    }

    // The index of the first entry after the date (strict), or at or after it
    private int LowerBound(in Time date, bool strict)
    {
        int lo = 0, hi = _record.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            int c = _record[mid].Epoch.CompareTo(date);
            if (c < 0 || (strict && c == 0)) lo = mid + 1;
            else hi = mid;
        }

        return lo;
    }

    /// <summary>
    /// Adds an orientation to the attitudes added by hand to a managed spacecraft without a solution, as a discrete attitude: held until the next
    /// entry. It replaces the entries at the same epoch, within 2 µs.
    /// </summary>
    /// <param name="stateOrientation">The rotation from the spacecraft frame to ICRF, labelled with the spacecraft frame,
    /// its source, as <see cref="Frame.GetStateOrientationToIcrf"/> returns it. Its angular velocity is not kept: the reads
    /// give a zero one (<see cref="GetStateOrientationToIcrf"/>).</param>
    /// <remarks>A record by hand is for a spacecraft without a propagation solution (#955, C5, decided by S. Guillet,
    /// 2026-12-11): the attitude of a propagated spacecraft is that of the attitude timeline of its run.</remarks>
    /// <exception cref="ArgumentException">The orientation is labelled with another frame.</exception>
    /// <exception cref="InvalidOperationException">The spacecraft holds the solution of a numerical propagation.</exception>
    public bool AddStateOrientationToIcrf(StateOrientation stateOrientation)
    {
        if (stateOrientation == null) throw new ArgumentNullException(nameof(stateOrientation));
        RequireNoSolution();
        if (stateOrientation.ReferenceFrame != this)
            throw new ArgumentException(
                $"The orientation of {Spacecraft.Name} to ICRF is labelled with its frame, {Name}, the source of the rotation, not {stateOrientation.ReferenceFrame?.Name}.",
                nameof(stateOrientation));
        var entry = stateOrientation with { AngularVelocity = Vector3.Zero };
        lock (_recordLock)
        {
            // The entries within SameEpochTolerance of its epoch replaced, it goes where the first of them was
            int first = LowerBound(entry.Epoch.AddSeconds(-SameEpochTolerance), strict: true);
            int end = System.Math.Max(first, LowerBound(entry.Epoch.AddSeconds(SameEpochTolerance), strict: false));
            _record.RemoveRange(first, end - first);
            _record.Insert(first, entry);
            return true;
        }
    }

    /// <summary>
    /// Whether the library holds an attitude of a managed spacecraft: that of its last propagation, or attitudes added by
    /// hand (<see cref="AddStateOrientationToIcrf"/>); false for a spacecraft never propagated without any, built from a
    /// TLE or propagated by the TLE propagator, whose orientation reads give the identity of ICRF, whose field-of-view
    /// searches throw, and whose frame an ephemeris read reaches SPICE by name (<see cref="SpiceApi.ManagedReadFrame"/>);
    /// always true for a kernel-backed spacecraft, which reads its CK (#682).
    /// </summary>
    internal bool HasAttitude
    {
        get
        {
            if (Spacecraft.IsSpiceBacked || Timeline != null)
                return true;
            lock (_recordLock)
            {
                return _record.Count > 0;
            }
        }
    }

    /// <summary>Empties the attitudes added by hand to a managed spacecraft without a propagation solution: its reads give
    /// the identity of ICRF again (#955, C5). A propagation drops them, and reads the attitude timeline of its run.</summary>
    /// <exception cref="InvalidOperationException">The spacecraft holds the solution of a numerical propagation, whose
    /// attitude is that of its run.</exception>
    public void ClearStateOrientations()
    {
        RequireNoSolution();
        ClearRecord();
    }

    /// <summary>Empties the attitudes added by hand: the re-arm of a run.</summary>
    internal void ClearRecord()
    {
        lock (_recordLock)
        {
            _record.Clear();
        }
    }

    // The record by hand of a spacecraft without a solution (#955, C5): a propagated spacecraft's attitude is its run's
    private void RequireNoSolution()
    {
        if (Spacecraft.LastPropagation != null)
        {
            throw new InvalidOperationException(
                $"{Spacecraft.Name} holds the solution of its last propagation, whose attitude timeline gives its attitude: " +
                "its attitude cannot be changed by hand. Set the attitude by the maneuver plan of the propagation, or " +
                "record it on a spacecraft that was not propagated.");
        }
    }

    /// <summary>
    /// Writes the frame kernel of the spacecraft frame, whose kernel variable <c>FRAME_&lt;NAME&gt;_FRAME</c> holds the
    /// upper-cased name of the spacecraft. The names are upper-cased and the ids written in the invariant culture, whatever
    /// the culture of the thread (#798, #821, decisions 101 and 104 of #668, decided by S. Guillet, 2026-11-25: before, a
    /// culture whose minus sign is not '-', such as sv-SE, fi-FI or he-IL, wrote a kernel SPICE could not load, and tr-TR or
    /// az wrote "İ" for an "i"). Synchronous since 11.0.0, <c>WriteAsync</c> before (decision 78 of #668, decided by S. Guillet, 2026-11-23).
    /// A file it replaces is unloaded first, under every name SPICE holds it by (a meta-kernel's included), and the new file is left unloaded, as the SPK and CK writers do (#799(c), decision 103 of #668, decided by S. Guillet, 2026-11-25).
    /// </summary>
    /// <param name="outputFile">The frame kernel to write.</param>
    /// <exception cref="InvalidOperationException">The name of the spacecraft makes a kernel variable name SPICE cannot read:
    /// a blank, a tab or another whitespace or control character, a quote, a parenthesis, a comma or '=', or more than 32
    /// bytes in UTF-8, so 20 ASCII characters at most for the name (Kernel Required Reading, "Variable Name Rules", #676);
    /// nothing is written.</exception>
    /// <exception cref="Exceptions.SpiceException">The file it replaces is loaded and its unload fails (SPICE's error): the
    /// file is kept as it was and nothing is written (#799(c), decision 103 of #668).</exception>
    public void Write(FileInfo outputFile)
    {
        CheckKernelName();
        using var stream = this.GetType().Assembly.GetManifestResourceStream("IO.Astrodynamics.Templates.FrameTemplate.tf");
        using StreamReader sr = new StreamReader(stream ?? throw new InvalidOperationException());
        var templateData = sr.ReadToEnd();
        var data = templateData.Replace("{framename}", Name.ToUpperInvariant()).Replace("{frameid}", Id!.Value.ToString(CultureInfo.InvariantCulture)).Replace("{spacecraftid}", Spacecraft.NaifId.ToString(CultureInfo.InvariantCulture))
            .Replace("{spacecraftname}", Spacecraft.Name.ToUpperInvariant());
        SpiceApi.Instance.WriteTextKernel(outputFile, data);
    }

    /// <summary>
    /// Checks the kernel variable <c>FRAME_&lt;NAME&gt;_FRAME</c> of the frame kernel (#676), as <see cref="Write"/> writes it:
    /// the writer and the up-front checks of <see cref="Spacecraft.WriteKernels"/> share it.
    /// </summary>
    /// <exception cref="InvalidOperationException">SPICE cannot read the variable.</exception>
    internal void CheckKernelName() =>
        Kernels.TextKernelNames.Check("FRAME_" + Name.ToUpperInvariant(), $"the spacecraft '{Spacecraft.Name}'");

    /// <summary>
    /// The records of the CK of the attitudes added by hand (<see cref="Spacecraft.WriteOrientation(FileInfo)"/>), as the
    /// C-matrix (ICRF to the spacecraft frame) in J2000 with the angular velocity of the spacecraft relative to J2000 in
    /// J2000 (the convention of <c>ckw03_c</c>), zero, the earlier attitude repeated <see cref="DiscreteChangeLead"/> before
    /// each change.
    /// </summary>
    internal StateOrientation[] CkRecords()
    {
        if (Spacecraft.IsSpiceBacked)
            throw new InvalidOperationException("Cannot write the orientation of a kernel-backed spacecraft.");
        var nodes = AttitudeNodes();
        if (nodes.Count == 0)
            throw new InvalidOperationException(NoAttitude());
        return CkRecordsOf(nodes);
    }

    /// <summary>
    /// The records of the CK of the attitude over <paramref name="window"/> at <paramref name="step"/>
    /// (<see cref="Spacecraft.WriteOrientation(FileInfo, Window, TimeSpan)"/>, #955 C10): the nodes of
    /// <see cref="AttitudeNodes(in Window, TimeSpan)"/> as <see cref="CkRecords()"/> writes them, the window and the step
    /// checked first (<see cref="Spacecraft.CheckKernelGrid"/>).
    /// </summary>
    internal StateOrientation[] CkRecords(in Window window, TimeSpan step)
    {
        if (Spacecraft.IsSpiceBacked)
            throw new InvalidOperationException("Cannot write the orientation of a kernel-backed spacecraft.");
        Spacecraft.CheckKernelGrid(window, step, trajectoryRequired: false);
        if (!HasAttitude)
            throw new InvalidOperationException(NoAttitude());
        return CkRecordsOf(AttitudeNodes(window, step));
    }

    private string NoAttitude() =>
        $"Spacecraft {Spacecraft.Name} has no attitude to write: it has not been propagated numerically, and a TlePropagator run records no attitude; propagate it, or give it attitudes with SpacecraftFrame.AddStateOrientationToIcrf.";

    /// <summary>
    /// The attitudes added by hand to a managed spacecraft without a solution, discrete, in epoch order, the nodes of
    /// <see cref="CkRecords()"/>; empty for a propagated spacecraft, whose CK is written over a window at a step
    /// (<see cref="AttitudeNodes(in Window, TimeSpan)"/>).
    /// </summary>
    internal IReadOnlyList<AttitudeNode> AttitudeNodes()
    {
        if (Timeline != null)
            return Array.Empty<AttitudeNode>();

        lock (_recordLock)
        {
            return _record.Select(entry => new AttitudeNode(entry.Epoch, entry.Rotation, Vector3.Zero, false, false)).ToArray();
        }
    }

    /// <summary>
    /// The nodes of the CK of the attitude over <paramref name="window"/> at <paramref name="step"/>, in epoch order (#955,
    /// C10): those of the attitude timeline of the last propagation (<see cref="AttitudeTimeline.CkNodes"/>), or the
    /// attitudes added by hand, discrete: the one in force at the start of the window (the first before the first), each
    /// one inside it, and the one in force at its end, attitudes within <see cref="SameEpochTolerance"/> of an end of the
    /// window one epoch with that end.
    /// </summary>
    internal IReadOnlyList<AttitudeNode> AttitudeNodes(in Window window, TimeSpan step)
    {
        if (Timeline is { } timeline)
            return timeline.CkNodes(window, step);

        lock (_recordLock)
        {
            var nodes = new List<AttitudeNode>();
            if (_record.Count == 0)
                return nodes;

            var start = window.StartDate;
            var end = window.EndDate;
            nodes.Add(new AttitudeNode(start, InForce(start.AddSeconds(SameEpochTolerance)).Rotation, Vector3.Zero, false, false));
            foreach (var entry in _record)
            {
                if ((entry.Epoch - start).TotalSeconds >= SameEpochTolerance && (end - entry.Epoch).TotalSeconds >= SameEpochTolerance)
                    nodes.Add(new AttitudeNode(entry.Epoch, entry.Rotation, Vector3.Zero, false, false));
            }

            nodes.Add(new AttitudeNode(end, InForce(end).Rotation, Vector3.Zero, false, false));
            return nodes;
        }
    }

    // The attitude added by hand in force at an epoch, the first before the first; under the record lock, the record not
    // empty
    private StateOrientation InForce(in Time epoch)
    {
        // The first entry after the epoch; the one before it is in force
        int index = LowerBound(epoch, strict: true);
        return _record[System.Math.Max(0, index - 1)];
    }

    // The records of the CK of nodes: each node, the earlier node repeated DiscreteChangeLead before a discrete change of
    // rotation that it does not lead (a node that does not continue the law of the one before)
    private static StateOrientation[] CkRecordsOf(IReadOnlyList<AttitudeNode> nodes)
    {
        var records = new List<StateOrientation>(nodes.Count + 8);
        for (int i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (i > 0 && !nodes[i - 1].IsLead && !node.Continues && nodes[i - 1].Rotation != node.Rotation)
            {
                records.Add(new StateOrientation(nodes[i - 1].Rotation.Conjugate(), Vector3.Zero,
                    node.Epoch.AddSeconds(-DiscreteChangeLead), ICRF));
            }

            records.Add(new StateOrientation(node.Rotation.Conjugate(), node.Rate, node.Epoch, ICRF));
        }

        return records.ToArray();
    }

    /// <summary>
    /// Writes the attitude of a managed spacecraft as a type-3 CK (<see cref="CkRecords()"/>). The spacecraft clock
    /// kernel must be loaded. Internal since 11.0.0 (#799(d), decision 78 of #668, decided by S. Guillet, 2026-11-23): its
    /// one caller is <see cref="Spacecraft.WriteOrientation(FileInfo)"/>; public, it labelled the attitude of one spacecraft with the
    /// id of another.
    /// </summary>
    internal void WriteOrientation(FileInfo outputFile, Spacecraft spacecraft)
    {
        SpiceApi.Instance.WriteOrientation(outputFile, spacecraft.NaifId, CkRecords());
    }

    /// <summary>
    /// Writes the attitude of a managed spacecraft over a window at a step as a type-3 CK
    /// (<see cref="CkRecords(in Window, TimeSpan)"/>), for <see cref="Spacecraft.WriteOrientation(FileInfo, Window, TimeSpan)"/>.
    /// </summary>
    internal void WriteOrientation(FileInfo outputFile, Spacecraft spacecraft, in Window window, TimeSpan step)
    {
        SpiceApi.Instance.WriteOrientation(outputFile, spacecraft.NaifId, CkRecords(window, step));
    }
}
