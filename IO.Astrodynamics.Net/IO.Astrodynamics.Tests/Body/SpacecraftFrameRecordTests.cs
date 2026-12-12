using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;

namespace IO.Astrodynamics.Tests.Body;

// Inside IO.Astrodynamics.Tests the namespaces Frame and Time shadow the library types
using Frame = IO.Astrodynamics.Frames.Frame;
using Time = IO.Astrodynamics.TimeSystem.Time;

/// <summary>
/// The attitudes added by hand to a managed spacecraft without a propagation solution (<see cref="SpacecraftFrame.AddStateOrientationToIcrf"/>,
/// #523, #534, #955 C5): discrete, each held until the next with a zero angular velocity, two within 2 µs one epoch, and
/// their CK. The attitude of a propagated spacecraft is that of the timeline of its run (<c>ExactAttitudeTests</c>), which
/// replaced the sampled record of #523 to #537 (#955, C9).
/// </summary>
public class SpacecraftFrameRecordTests
{
    private static readonly Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly Vector3 Axis = new Vector3(1.0, 2.0, 3.0).Normalize();
    private const double Omega = 1.1e-3;
    private const double Phase = 0.4;

    public SpacecraftFrameRecordTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static Spacecraft Create(int naifId)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, Start);
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, Start, Frame.ICRF);
        return new Spacecraft(naifId, $"REC{-naifId}", 1000.0, orbit, 3000.0, new Clock($"REC{-naifId}_CLK", 65536));
    }

    // The rotation about the axis at the angle of the law at t seconds from the start
    private static Quaternion At(double t) => new(Axis, Phase + Omega * t);

    private static StateOrientation Sample(double t, Frame frame) => new(At(t), Vector3.Zero, Start.AddSeconds(t), frame);

    [Fact]
    public void EmptyRecord_IsTheIdentityOfIcrf_AndCannotBeWritten()
    {
        var spacecraft = Create(-8501);
        var orientation = spacecraft.Frame.GetStateOrientationToIcrf(Start);
        Assert.Equal(Quaternion.Identity, orientation.Rotation);
        Assert.Equal(Vector3.Zero, orientation.AngularVelocity);
        Assert.Equal(spacecraft.Frame, orientation.ReferenceFrame);
        Assert.Empty(spacecraft.Frame.AttitudeNodes());
        Assert.False(spacecraft.Frame.HasAttitude);
        // A spacecraft never propagated has no attitude to write (§5 of the design of #537)
        Assert.Throws<InvalidOperationException>(() => spacecraft.WriteOrientation(new FileInfo("Data/User/AttitudeRecord537/never.bc")));
    }

    [Fact]
    public void AddStateOrientationToICRF_IsADiscreteAttitude_ReplacingWithin2Microseconds()
    {
        var spacecraft = Create(-8502);
        var frame = spacecraft.Frame;
        Assert.Throws<ArgumentNullException>(() => frame.AddStateOrientationToIcrf(null));
        // Labelled with the spacecraft frame, the source of the rotation (choice 9 of #537)
        Assert.Throws<ArgumentException>(() => frame.AddStateOrientationToIcrf(Sample(0.0, Frame.ICRF)));

        Assert.True(frame.AddStateOrientationToIcrf(Sample(0.0, frame)));
        Assert.True(frame.AddStateOrientationToIcrf(Sample(10.0, frame)));
        Assert.True(frame.HasAttitude);
        // Within 2 µs of the entry at 10 s: replaces it, at its own epoch
        var replacing = new StateOrientation(At(50.0), Vector3.Zero, Start.AddSeconds(10.0 + 1e-6), frame);
        Assert.True(frame.AddStateOrientationToIcrf(replacing));
        var record = frame.AttitudeNodes().ToArray();
        Assert.Equal(2, record.Length);
        LabelAssert.Equal(replacing.Epoch, record[1].Epoch);
        Assert.Equal(replacing.Rotation, record[1].Rotation);
        // Exactly 2 µs apart: two epochs
        Assert.True(frame.AddStateOrientationToIcrf(new StateOrientation(At(60.0), Vector3.Zero, Start.AddSeconds(10.0 + 3e-6), frame)));
        Assert.Equal(3, frame.AttitudeNodes().Count);
        LabelAssert.Equal(Start.AddSeconds(10.0 + 3e-6), frame.AttitudeNodes()[^1].Epoch);

        // Discrete entries: the earlier one holds until the next, without angular velocity, whatever rate it was given
        Assert.True(frame.AddStateOrientationToIcrf(new StateOrientation(At(70.0), new Vector3(1.0, 2.0, 3.0), Start.AddSeconds(70.0), frame)));
        Assert.All(frame.AttitudeNodes(), node => Assert.Equal(Vector3.Zero, node.Rate));
        var between = frame.GetStateOrientationToIcrf(Start.AddSeconds(4.0));
        Assert.Equal(At(0.0), between.Rotation);
        Assert.Equal(Vector3.Zero, between.AngularVelocity);
        Assert.Equal(frame, between.ReferenceFrame);
        // At an entry, before and after the record: that entry, the first, the last
        Assert.Equal(At(0.0), frame.GetStateOrientationToIcrf(Start).Rotation);
        Assert.Equal(At(0.0), frame.GetStateOrientationToIcrf(Start.AddSeconds(-100.0)).Rotation);
        Assert.Equal(At(70.0), frame.GetStateOrientationToIcrf(Start.AddSeconds(1000.0)).Rotation);
        Assert.Equal(Vector3.Zero, frame.GetStateOrientationToIcrf(Start.AddSeconds(1000.0)).AngularVelocity);
        // The rotation alone, as the instruments read it, is the same
        Assert.Equal(At(0.0), frame.GetRotationToICRF(Start.AddSeconds(4.0)));

        frame.ClearStateOrientations();
        Assert.Empty(frame.AttitudeNodes());
        Assert.False(frame.HasAttitude);
    }

    /// <summary>
    /// The CK of attitudes added by hand: the C-matrix of each, with a zero rate, and the earlier repeated 1 µs before each
    /// change of rotation, so that the CK holds it up to the change; none before an equal rotation.
    /// </summary>
    [Fact]
    public void TheCkOfAttitudesAddedByHand_HoldsEachUpToTheNext()
    {
        var frame = Create(-8503).Frame;
        frame.AddStateOrientationToIcrf(Sample(0.0, frame));
        frame.AddStateOrientationToIcrf(Sample(10.0, frame));
        frame.AddStateOrientationToIcrf(new StateOrientation(At(10.0), Vector3.Zero, Start.AddSeconds(20.0), frame));
        var records = frame.CkRecords();
        LabelAssert.Equal(new[] { Start, Start.AddSeconds(10.0 - 1e-6), Start.AddSeconds(10.0), Start.AddSeconds(20.0) },
            records.Select(x => x.Epoch));
        Assert.All(records, x => Assert.Equal(Frame.ICRF, x.ReferenceFrame));
        Assert.All(records, x => Assert.Equal(Vector3.Zero, x.AngularVelocity));
        Assert.Equal(At(0.0).Conjugate(), records[0].Rotation);
        Assert.Equal(At(0.0).Conjugate(), records[1].Rotation);
        Assert.Equal(At(10.0).Conjugate(), records[2].Rotation);
        Assert.Equal(At(10.0).Conjugate(), records[3].Rotation);
    }
}
