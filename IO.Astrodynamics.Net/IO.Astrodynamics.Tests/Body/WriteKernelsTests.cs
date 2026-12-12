// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Spacecraft = IO.Astrodynamics.Body.Spacecraft.Spacecraft;
using StateOrientation = IO.Astrodynamics.OrbitalParameters.StateOrientation;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// <see cref="Spacecraft.WriteKernels"/>, lot L5c of #668 (R14, decisions 79, 80 and 81 of #668, decided by S. Guillet,
/// 2026-11-23, and decision 102, 2026-11-25): the clock, the frame, the instrument frames and kernels, the SPK and the CK
/// of a spacecraft written into one directory, the SPK and the CK over a window at a step (#955, C10), byte for byte the files of the manual sequence of the writers, then loaded
/// each by its own path, and <see cref="SpacecraftKernels.Dispose"/> unloading exactly what the call loaded; the refusals
/// before anything is written, created or loaded (content, names, a target inside a loaded directory, a file SPICE holds,
/// from a load of the library, a meta-kernel or a symbolic link). The references are the manual sequence of the writers
/// (bytes), SPICE's reads of the files through a kernel-backed twin against the managed reads of the spacecraft, and the
/// decided rules.
/// </summary>
public sealed class WriteKernelsTests : IDisposable
{
    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private static readonly TimeSystem.Time Min = new(DateTime.MinValue, TimeScale.TDB);

    // The window of the propagations of Propagated, and the step of their kernels (#955, C10: before, the output step of
    // the propagation, 10 s)
    internal static readonly Window PropagationWindow = new(Start, Start.AddHours(1.0));
    internal static readonly TimeSpan KernelStep = TimeSpan.FromSeconds(10.0);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("write-kernels-");
    private readonly ITestOutputHelper _output;

    public WriteKernelsTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose()
    {
        try
        {
            _root.Delete(true);
        }
        catch (IOException)
        {
            // A file a failed test left loaded on Windows
        }
    }

    // A spacecraft with two instruments and a nadir attitude, an apogee raise and a TRIAD after it, propagated 1 h, the burn about 45 min in
    internal static Spacecraft Propagated(int naifId, string integrator, string name = null, params (string Name, int Id)[] instruments) =>
        Propagated(naifId, integrator, name, spacecraft =>
        {
            spacecraft.AddCircularInstrument("CAM", 0.5, Vector3.VectorZ, Vector3.VectorY, new Vector3(0.3, 0.5, 0.2));
            spacecraft.AddRectangularInstrument("SPEC", 0.3, 0.2, Vector3.VectorZ, Vector3.VectorX, new Vector3(0.0, System.Math.PI / 2.0, 0.0));
            foreach (var (instrumentName, id) in instruments)
            {
                spacecraft.AddCircularInstrument(instrumentName, 0.4, Vector3.VectorZ, Vector3.VectorX, naifId: id);
            }
        });

    // The spacecraft of Propagated with the instruments given, each of its Euler angles and the default id, in their order
    private static Spacecraft PropagatedWith(int naifId, string name, params (string Name, Vector3 Orientation)[] instruments) =>
        Propagated(naifId, "VV", name, spacecraft =>
        {
            foreach (var (instrumentName, orientation) in instruments)
            {
                spacecraft.AddCircularInstrument(instrumentName, 0.5, Vector3.VectorZ, Vector3.VectorY, orientation);
            }
        });

    private static Spacecraft Propagated(int naifId, string integrator, string name, Action<Spacecraft> addInstruments)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start);
        var sun = new CelestialBody(Stars.Sun);
        var leo = new KeplerianElements(6778137.0, 0.001, 51.6 * IO.Astrodynamics.Constants.Deg2Rad, 0.4, 1.1, 0.3, earth, Start, Frames.Frame.ICRF).ToStateVector();
        var orbit = new StateVector(leo.Position, leo.Velocity * 0.993, earth, Start, Frames.Frame.ICRF);
        name ??= $"WK{-naifId}";
        var spacecraft = new Spacecraft(naifId, name, 1000.0, orbit, 3000.0, new Clock(name + "_CLK", 65536));
        var tank = spacecraft.AddFuelTank(new FuelTank("ft", 1000.0, 1000.0));
        var engine = spacecraft.AddEngine(new Engine("eng", 300.0, 10.0, tank));
        addInstruments(spacecraft);
        spacecraft.SetManeuvers(new NadirAttitude(Min, TimeSpan.Zero, earth),
            new ApogeeHeightManeuver(7200000.0, engine, Start.AddSeconds(100.0), TimeSpan.Zero, earth),
            new TriadAttitude(Spacecraft.Front, new CelestialAttitudeTarget(earth), Spacecraft.Up, new CelestialAttitudeTarget(sun), Start.AddSeconds(100.0),
                TimeSpan.Zero));
        var window = PropagationWindow;
        IntegratorOptions options = integrator == "RK78"
            ? new RK78IntegratorOptions { AbsoluteTolerance = 1e-12, RelativeTolerance = 1e-12 }
            : new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) };
        spacecraft.Propagate(window, new PropagationOptions { Integrator = options, ThirdBodies = [earth, sun] });
        Assert.Contains(spacecraft.ExecutedManeuvers, x => x is ImpulseManeuver);
        return spacecraft;
    }

    // The manual sequence of the writers, into a directory, with the file names of WriteKernels; nothing left loaded
    private static Dictionary<string, byte[]> ManualSequence(Spacecraft spacecraft, DirectoryInfo directory)
    {
        directory.Create();
        FileInfo File(string name) => new(Path.Combine(directory.FullName, name));
        var clock = File(spacecraft.Name + ".tsc");
        spacecraft.Clock.Write(clock);
        spacecraft.Frame.Write(File(spacecraft.Name + ".tf"));
        foreach (var instrument in spacecraft.Instruments)
        {
            instrument.WriteFrame(File($"{spacecraft.Name}_{instrument.Name}.tf"));
            instrument.WriteKernel(File($"{spacecraft.Name}_{instrument.Name}.ti"));
        }

        spacecraft.WriteEphemeris(File(spacecraft.Name + ".bsp"), PropagationWindow, KernelStep);
        SpiceApi.Instance.LoadKernels(clock);
        try
        {
            spacecraft.WriteOrientation(File(spacecraft.Name + ".bc"), PropagationWindow, KernelStep);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(clock);
        }

        return directory.GetFiles().ToDictionary(x => x.Name, x => System.IO.File.ReadAllBytes(x.FullName));
    }

    // The bytes of a file SPICE may hold: CSPICE opens a binary kernel it loads read-write on Windows, so a read must share
    // writing (FileShare.ReadWrite, as SpiceApi.IsKernelFile and KernelShadowing), or it fails with a sharing violation
    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    internal static string[] Loaded() => SpiceApi.Instance.GetLoadedKernels().Select(x => x.FullName).ToArray();

    [Theory]
    [InlineData("VV")]
    [InlineData("RK78")]
    public void WriteKernels_WritesTheBytesOfTheManualSequence_LoadsEachFile_AndDisposeUnloadsThem(string integrator)
    {
        // Arrange
        var spacecraft = Propagated(integrator == "VV" ? -9301 : -9302, integrator);
        var manual = ManualSequence(spacecraft, new DirectoryInfo(Path.Combine(_root.FullName, "manual")));
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "set"));

        // Act
        var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);
        try
        {
            // Assert: the layout, the files byte for byte those of the writers, and nothing else in the directory (the
            // scratch subdirectory deleted)
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + ".tsc"), kernels.Clock.FullName);
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + ".tf"), kernels.Frame.FullName);
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + ".bsp"), kernels.Ephemeris.FullName);
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + ".bc"), kernels.Orientation.FullName);
            Assert.Equal(spacecraft.Instruments.ToArray(), kernels.Instruments.Select(x => x.Instrument).ToArray());
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + "_CAM.tf"), kernels.Instruments[0].Frame.FullName);
            Assert.Equal(Path.Combine(target.FullName, spacecraft.Name + "_SPEC.ti"), kernels.Instruments[1].Kernel.FullName);
            Assert.Empty(target.GetDirectories());
            var written = target.GetFiles().ToDictionary(x => x.Name, x => ReadShared(x.FullName));
            Assert.Equal(manual.Keys.OrderBy(x => x, StringComparer.Ordinal), written.Keys.OrderBy(x => x, StringComparer.Ordinal));
            foreach (var (name, bytes) in manual)
            {
                Assert.True(bytes.AsSpan().SequenceEqual(written[name]), $"{name} differs from the manual sequence");
            }

            // Each file loaded by its own path, and held by SPICE
            Assert.True(kernels.IsLoaded);
            var loaded = Loaded();
            Assert.All(target.GetFiles(), x => Assert.Contains(x.FullName, loaded));
            Assert.All(target.GetFiles(), x => Assert.True(SpiceApi.Instance.HoldsKernelFile(x)));

            // SPICE reads them: a kernel-backed twin against the managed reads, within spacecraft.md's accuracy table
            // (3.9e-3 m between the stored states and spkezr in 2024; 6.1e-10 rad between the attitude and pxform at the
            // nodes of the CK, where it is the law the managed attitude evaluates, #955 C9)
            var twin = new Spacecraft(spacecraft.NaifId, spacecraft.Name, Start, 1000.0, 3000.0, new Clock(spacecraft.Name + "_CLK", 65536));
            var earth = new CelestialBody(PlanetsAndMoons.Earth);
            foreach (var epoch in new[] { Start.AddSeconds(35.0), Start.AddSeconds(1805.0), Start.AddSeconds(3575.0) })
            {
                var managed = spacecraft.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).ToStateVector();
                var read = twin.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).ToStateVector();
                Assert.True((managed.Position - read.Position).Magnitude() < 3.9e-3, $"{(managed.Position - read.Position).Magnitude()} m at {epoch}");
            }

            // Nodes of a law on the grid, away from the leads before a discrete change
            var nodes = spacecraft.Frame.AttitudeNodes(PropagationWindow, KernelStep).Where(x => x.Continues && !x.IsLead).ToArray();
            foreach (var epoch in new[] { nodes[0].Epoch, nodes[nodes.Length / 2].Epoch, nodes[^1].Epoch })
            {
                var q = spacecraft.GetOrientation(Frames.Frame.ICRF, epoch).Rotation;
                var r = twin.GetOrientation(Frames.Frame.ICRF, epoch).Rotation;
                // By atan2 (AttitudeRecordTests.RotationAngle): an arccosine of the dot product has a floor of 2e-8 rad
                double angle = AttitudeRecordTests.RotationAngle(q, r);
                Assert.True(angle < 6.1e-10, $"{angle} rad at {epoch}");
            }
        }
        finally
        {
            kernels.Dispose();
        }

        // Dispose unloads them, keeps them on disk, and a second Dispose does nothing
        Assert.False(kernels.IsLoaded);
        var after = Loaded();
        Assert.All(target.GetFiles(), x => Assert.DoesNotContain(x.FullName, after));
        Assert.All(target.GetFiles(), x => Assert.False(SpiceApi.Instance.HoldsKernelFile(x)));
        Assert.Equal(4 + 2 * 2, target.GetFiles().Length);
        kernels.Dispose();
    }

    [Fact]
    public void WriteKernels_ATleSampledSpacecraft_IsRefused_ThenWrittenOnceGivenStatesAndAttitudes()
    {
        // Decision 81 of #668 ([46]): by content; a TlePropagator run stores nothing on the spacecraft (#955, C4: before,
        // states and no attitude, #546), whose kernels take the states and attitudes the caller gives
        var tle = new Tle("ISS",
            "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
            "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");
        var spacecraft = new Spacecraft(-9303, "WK9303", 420000.0, tle);
        var start = tle.Epoch.ToTdb();
        var window = new Window(start, start.AddMinutes(10.0));
        var solution = new TlePropagator(window, spacecraft, TimeSpan.FromSeconds(60.0)).Propagate();
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "tle"));

        var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, window, TimeSpan.FromSeconds(60.0)));
        Assert.Contains("AddPropagatedStates", exception.Message);
        Assert.False(target.Exists);

        // The samples given as tables: still no attitude
        spacecraft.AddPropagatedStates(solution.Sample(window, TimeSpan.FromSeconds(60.0)).ToArray());
        exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, window, TimeSpan.FromSeconds(60.0)));
        Assert.Contains("AddStateOrientationToIcrf", exception.Message);
        Assert.False(target.Exists);

        // Attitudes given after the run (its re-arm drops those added before it)
        spacecraft.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, start, spacecraft.Frame));
        spacecraft.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, start.AddMinutes(10.0), spacecraft.Frame));
        using var kernels = spacecraft.WriteKernels(target, window, TimeSpan.FromSeconds(60.0));
        Assert.True(kernels.IsLoaded);
        Assert.Empty(kernels.Instruments);
        Assert.Equal(4, target.GetFiles().Length);
        Assert.Contains(kernels.Orientation.FullName, Loaded());
    }

    // The state of the target and of the registry under the class's root before a refusal, to compare after it (other
    // classes load and unload their kernels meanwhile, so the whole registry is not compared; every file a call could load
    // lies under the root)
    private (bool Exists, string[] Files, string[] Loaded) Snapshot(DirectoryInfo target)
    {
        target.Refresh();
        return (target.Exists,
            target.Exists ? target.GetFileSystemInfos("*", SearchOption.AllDirectories).Select(x => x.FullName).Order(StringComparer.Ordinal).ToArray() : [],
            Loaded().Where(x => x.StartsWith(_root.FullName, StringComparison.Ordinal)).ToArray());
    }

    private void AssertRefusedUnchanged(Spacecraft spacecraft, DirectoryInfo target, string expected) =>
        AssertRefusedUnchanged(spacecraft, target, expected, PropagationWindow);

    private void AssertRefusedUnchanged(Spacecraft spacecraft, DirectoryInfo target, string expected, Window window)
    {
        var before = Snapshot(target);
        SpacecraftKernels written = null;
        InvalidOperationException exception;
        try
        {
            exception = Assert.Throws<InvalidOperationException>(() => written = spacecraft.WriteKernels(target, window, KernelStep));
        }
        finally
        {
            // A call the check let through leaves no set loaded for the next tests, whose unloads would fail on it once the
            // class deletes its directory
            written?.Dispose();
        }

        Assert.Contains(expected, exception.Message);
        var after = Snapshot(target);
        Assert.Equal(before.Exists, after.Exists);
        Assert.Equal(before.Files, after.Files);
        Assert.Equal(before.Loaded, after.Loaded);
    }

    [Fact]
    public void WriteKernels_ByContent_RefusesBeforeAnything()
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth, Frames.Frame.ICRF, Start);
        var orbit = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 7656.2204182967143, 0.0), earth, Start, Frames.Frame.ICRF);
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "content"));

        // No stored state
        var never = new Spacecraft(-9304, "WK9304", 1000.0, orbit);
        AssertRefusedUnchanged(never, target, "no propagated trajectory");

        // States without an attitude record (#546), over the window of their tables
        var tables = new Window(Start, Start.AddSeconds(120.0));
        var states = new Spacecraft(-9306, "WK9306", 1000.0, orbit);
        states.AddPropagatedStates([orbit, orbit.AtEpoch(Start.AddSeconds(60.0)).ToStateVector(), orbit.AtEpoch(Start.AddSeconds(120.0)).ToStateVector()]);
        AssertRefusedUnchanged(states, target, "AddStateOrientationToIcrf", tables);

        // A state alone, whose arc of one state no SPK segment holds (decisions 87 and 89): no window of the kernels lies
        // within it but one of zero length, and the window and the step are checked before the content (#955, C10), so a
        // window beyond it is out of range and a window of zero length an argument of no length, nothing written
        var lone = new Spacecraft(-9305, "WK9305", 1000.0, orbit);
        lone.AddPropagatedStates([orbit]);
        lone.Frame.AddStateOrientationToIcrf(new StateOrientation(Quaternion.Identity, Vector3.Zero, Start, lone.Frame));
        var before = Snapshot(target);
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => lone.WriteKernels(target, tables, KernelStep)).ParamName);
        Assert.Equal("window", Assert.Throws<ArgumentException>(() => lone.WriteKernels(target, new Window(Start, Start), KernelStep)).ParamName);
        var after = Snapshot(target);
        Assert.Equal(before.Exists, after.Exists);
        Assert.Equal(before.Files, after.Files);

        // Null
        Assert.Throws<ArgumentNullException>(() => never.WriteKernels(null, PropagationWindow, KernelStep));
    }

    [Fact]
    public void WriteKernels_ByName_RefusesBeforeAnything()
    {
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "names"));

        // A name SPICE cannot read in a kernel variable (#676)
        AssertRefusedUnchanged(Propagated(-9307, "VV", "WK 9307"), target, "kernel variable");

        // A name that is not a portable file name (#799(a))
        AssertRefusedUnchanged(Propagated(-9308, "VV", "WK:9308"), target, "portable file name");

        // A path SPICE cannot take (#673): ArgumentException naming the directory, nothing created
        var deep = new DirectoryInfo(Path.Combine(_root.FullName, new string('d', 120), new string('e', 120)));
        var spacecraft = Propagated(-9309, "VV");
        var exception = Assert.Throws<ArgumentException>(() => spacecraft.WriteKernels(deep, PropagationWindow, KernelStep));
        Assert.Equal("directory", exception.ParamName);
        Assert.False(deep.Exists);
        Assert.False(deep.Parent!.Exists);
    }

    [Fact]
    public void WriteKernels_IntoOrInsideALoadedDirectory_IsRefused()
    {
        var spacecraft = Propagated(-9310, "VV");
        var loaded = Directory.CreateDirectory(Path.Combine(_root.FullName, "loaded"));
        File.WriteAllText(Path.Combine(loaded.FullName, "user.tk"), "KPL/PCK\n\\begindata\nIOA_WK_USER = 1\n\\begintext\n");
        SpiceApi.Instance.LoadKernels(loaded);
        try
        {
            AssertRefusedUnchanged(spacecraft, loaded, "loaded kernel path");
            AssertRefusedUnchanged(spacecraft, new DirectoryInfo(Path.Combine(loaded.FullName, "sub")), "loaded kernel path");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(loaded);
        }

        // A sibling whose name extends it is another directory
        using var kernels = spacecraft.WriteKernels(new DirectoryInfo(loaded.FullName + "2"), PropagationWindow, KernelStep);
        Assert.True(kernels.IsLoaded);
    }

    [Fact]
    public void WriteKernels_OverAFileSpiceHolds_IsRefused()
    {
        var spacecraft = Propagated(-9311, "VV");
        var target = Directory.CreateDirectory(Path.Combine(_root.FullName, "held"));
        var frame = new FileInfo(Path.Combine(target.FullName, spacecraft.Name + ".tf"));
        spacecraft.Frame.Write(frame);
        var bytes = File.ReadAllBytes(frame.FullName);

        // A load of the library
        SpiceApi.Instance.LoadKernels(frame);
        try
        {
            AssertRefusedUnchanged(spacecraft, target, frame.FullName);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(frame);
        }

        // A meta-kernel's (decision 102: the registry lists the meta-kernel only)
        var metaKernel = new FileInfo(Path.Combine(_root.FullName, "mission.tm"));
        File.WriteAllText(metaKernel.FullName, $"KPL/MK\n\\begindata\nKERNELS_TO_LOAD = ( {MetaKernelString(frame.FullName)} )\n\\begintext\n");
        SpiceApi.Instance.LoadKernels(metaKernel);
        try
        {
            AssertRefusedUnchanged(spacecraft, target, frame.FullName);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(metaKernel);
        }

        Assert.Equal(bytes, File.ReadAllBytes(frame.FullName));

        // Once unloaded, it is replaced
        using var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);
        Assert.Contains(frame.FullName, Loaded());
    }

    [NotOnWindowsFact("A symbolic link needs a privilege on Windows")]
    public void WriteKernels_OverAFileSpiceHoldsThroughASymbolicLink_IsRefused()
    {
        var spacecraft = Propagated(-9312, "VV");
        var target = Directory.CreateDirectory(Path.Combine(_root.FullName, "linked"));
        var clock = new FileInfo(Path.Combine(target.FullName, spacecraft.Name + ".tsc"));
        spacecraft.Clock.Write(clock);
        var link = new FileInfo(Path.Combine(_root.FullName, "clock-link.tsc"));
        link.CreateAsSymbolicLink(clock.FullName);
        SpiceApi.Instance.LoadKernels(link);
        try
        {
            AssertRefusedUnchanged(spacecraft, target, clock.FullName);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(link);
        }
    }

    // A string value of a meta-kernel, in pieces of 60 characters at most, each but the last ended by '+'
    private static string MetaKernelString(string path)
    {
        var value = new StringBuilder();
        for (int i = 0; i < path.Length; i += 60)
        {
            value.Append('\'').Append(path.Substring(i, System.Math.Min(60, path.Length - i))).Append(i + 60 < path.Length ? "+'\n" : "'");
        }

        return value.ToString();
    }

    [Fact]
    public void WriteKernels_TwoSpacecraftIntoOneDirectory_BothLoaded_EachDisposeUnloadsItsOwn()
    {
        var first = Propagated(-9313, "VV");
        var second = Propagated(-9314, "VV");
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "shared"));

        var a = first.WriteKernels(target, PropagationWindow, KernelStep);
        SpacecraftKernels b = null;
        try
        {
            b = second.WriteKernels(target, PropagationWindow, KernelStep);

            // The second call over the first's files, while the first handle lives, is refused (a file SPICE holds)
            AssertRefusedUnchanged(first, target, first.Name + ".tsc");

            a.Dispose();
            var loaded = Loaded();
            Assert.DoesNotContain(a.Clock.FullName, loaded);
            Assert.Contains(b.Clock.FullName, loaded);
            Assert.Contains(b.Orientation.FullName, loaded);
        }
        finally
        {
            a.Dispose();
            b?.Dispose();
        }

        Assert.DoesNotContain(b.Orientation.FullName, Loaded());
    }

    /// <summary>
    /// Names composed across spacecraft (#825, step 8 of #850): the instrument CAM of a spacecraft WK9316 and a spacecraft
    /// WK9316_CAM both define the body WK9316_CAM, with two ids, so that SPICE reads whichever frame kernel it loads last.
    /// While the first set is loaded, the second is refused before anything is written, created or loaded, in another
    /// directory too (the files do not collide there); once the first handle is disposed, it is written.
    /// </summary>
    [Fact]
    public void WriteKernels_OfANameAnotherLoadedSetDefines_IsRefused_UntilThatSetIsUnloaded()
    {
        var first = Propagated(-9316, "VV");
        var second = Propagated(-9317, "VV", "WK9316_CAM");
        var firstTarget = new DirectoryInfo(Path.Combine(_root.FullName, "first"));
        var secondTarget = new DirectoryInfo(Path.Combine(_root.FullName, "second"));

        var a = first.WriteKernels(firstTarget, PropagationWindow, KernelStep);
        try
        {
            AssertRefusedUnchanged(second, secondTarget, "WK9316_CAM");
            SpacecraftKernels written = null;
            InvalidOperationException exception;
            try
            {
                exception = Assert.Throws<InvalidOperationException>(() => written = second.WriteKernels(secondTarget, PropagationWindow, KernelStep));
            }
            finally
            {
                written?.Dispose();
            }

            Assert.Contains("the instrument 'CAM' of the spacecraft 'WK9316'", exception.Message);
            Assert.Contains("the spacecraft 'WK9316_CAM'", exception.Message);
            Assert.False(secondTarget.Exists);

            // The first spacecraft written again elsewhere defines its names with the same ids: written
            using (first.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "first-again")), PropagationWindow, KernelStep))
            {
            }
        }
        finally
        {
            a.Dispose();
        }

        using var b = second.WriteKernels(secondTarget, PropagationWindow, KernelStep);
        Assert.Contains(b.Frame.FullName, Loaded());
    }

    /// <summary>
    /// A loaded set whose instrument frame kernel the user unloaded no longer defines the name: the second set is written
    /// (#825). The names of a set count while SPICE holds the frame kernel of the handle's own load.
    /// </summary>
    [Fact]
    public void WriteKernels_OfANameWhoseKernelTheUserUnloaded_IsWritten()
    {
        var first = Propagated(-9318, "VV");
        var second = Propagated(-9319, "VV", "WK9318_SPEC");
        using var a = first.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "first")), PropagationWindow, KernelStep);
        var spec = a.Instruments.Single(x => x.Instrument.Name == "SPEC");
        SpiceApi.Instance.UnloadKernels(spec.Frame);

        using var b = second.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "second")), PropagationWindow, KernelStep);

        Assert.Contains(b.Frame.FullName, Loaded());
    }

    /// <summary>
    /// A set written into a directory over a frame or instrument kernel of another object (#869, step 8b of #850, D6 of
    /// #850, decided by S. Guillet, 2026-12-01): refused before anything is written, created or loaded, the files of the
    /// directory unchanged, once the first set's handle is disposed (while it lives, the file SPICE holds refuses it,
    /// decision 80 of #668). The spacecraft WK9401_CAM over WK9401_CAM.tf, the frame kernel of the instrument CAM of a
    /// spacecraft WK9401 (#869's case: before, it was replaced, and WK9401_CAM.ti named a frame no file defined); the
    /// instrument CAM of a spacecraft WK9404 over WK9404_CAM.tf, the frame kernel of a spacecraft WK9404_CAM; the
    /// instrument X_Y of a spacecraft WK9405 over WK9405_X_Y.tf, the frame kernel of the instrument Y of a spacecraft
    /// WK9405_X, given the same id, so that the two kernels differ by the frame the TK frame is relative to only. Each is written into
    /// another directory (one spacecraft per directory).
    /// </summary>
    [Theory]
    [InlineData("spacecraft-over-instrument")]
    [InlineData("instrument-over-spacecraft")]
    [InlineData("instrument-over-instrument")]
    public void WriteKernels_OverAnotherObjectsKernelOfItsDirectory_IsRefused_AndWrittenElsewhere(string kind)
    {
        var (first, second, file, expected) = kind switch
        {
            "spacecraft-over-instrument" => (Propagated(-9401, "VV"), Propagated(-9402, "VV", "WK9401_CAM"), "WK9401_CAM.tf",
                "the frame WK9401_CAM relative to WK9401_FRAME"),
            "instrument-over-spacecraft" => (Propagated(-9403, "VV", "WK9404_CAM"), Propagated(-9404, "VV"), "WK9404_CAM.tf",
                "the frame WK9404_CAM_FRAME"),
            _ => (Propagated(-9406, "VV", "WK9405_X", ("Y", -9407999)), Propagated(-9405, "VV", null, ("X_Y", -9407999)), "WK9405_X_Y.tf",
                "the frame WK9405_X_Y relative to WK9405_X_FRAME")
        };
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "shared"));
        first.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var firstFile = File.ReadAllBytes(Path.Combine(target.FullName, file));

        AssertRefusedUnchanged(second, target, file);
        Assert.Equal(firstFile, File.ReadAllBytes(Path.Combine(target.FullName, file)));
        var exception = Assert.Throws<InvalidOperationException>(() => second.WriteKernels(target, PropagationWindow, KernelStep).Dispose());
        Assert.Contains("another object", exception.Message);
        Assert.Contains(expected, exception.Message);

        using var written = second.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "own")), PropagationWindow, KernelStep);
        Assert.Contains(written.Frame.FullName, Loaded());
    }

    /// <summary>
    /// The same spacecraft written again into its directory, its instruments added in another order, so that their ids
    /// are swapped, defines the same objects by name: its files are replaced, every one together (#869). Before the
    /// review of step 8b, the codes were compared and the rewrite refused.
    /// </summary>
    [Fact]
    public void WriteKernels_TheSameSpacecraftWithItsInstrumentsRenumbered_ReplacesItsFiles()
    {
        var first = Propagated(-9409, "VV", null, ("A", -9409100), ("B", -9409101));
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "renumbered"));
        first.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var again = Propagated(-9409, "VV", null, ("B", -9409100), ("A", -9409101));

        using var kernels = again.WriteKernels(target, PropagationWindow, KernelStep);

        var a = kernels.Instruments.Single(x => x.Instrument.Name == "A");
        Assert.Matches(@"FRAME_WK9409_A\s+= -9409101", File.ReadAllText(a.Frame.FullName));
        Assert.Contains(a.Frame.FullName, Loaded());
    }

    /// <summary>
    /// A file of a name the set writes that defines no frame, body or instrument is no object's kernel: replaced (#869).
    /// </summary>
    [Fact]
    public void WriteKernels_OverAFileThatDefinesNoObject_ReplacesIt()
    {
        var spacecraft = Propagated(-9408, "VV");
        var target = Directory.CreateDirectory(Path.Combine(_root.FullName, "plain"));
        File.WriteAllText(Path.Combine(target.FullName, "WK9408.tf"), "Notes, no kernel.\n");
        File.WriteAllText(Path.Combine(target.FullName, "WK9408_CAM.ti"), "KPL/IK\n\\begindata\n\\begintext\n");

        using var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);

        Assert.Contains("FRAME_WK9408_FRAME", File.ReadAllText(kernels.Frame.FullName));
        Assert.Contains(kernels.Frame.FullName, Loaded());
    }

    /// <summary>
    /// Codes composed across the sets of two calls (#870, step 8b of #850): an instrument given the frame id of another
    /// spacecraft (NaifId × 1000), or its NAIF id; a spacecraft whose frame id is the NAIF id of another; two instruments
    /// of two spacecraft given one id. Both sets loaded, SPICE would read the name of the code, and of a frame its class
    /// and centre, from whichever frame kernel it loaded last: the second call is refused while the first set is loaded,
    /// in another directory, before anything is written, created or loaded, and written once the first handle is disposed.
    /// </summary>
    [Theory]
    [InlineData("instrument-frame-id", "frame id -9411000", "the instrument 'X' of the spacecraft 'WK9410'", "the frame of the spacecraft 'WK9411'")]
    [InlineData("instrument-naif-id", "body code -9413", "the instrument 'X' of the spacecraft 'WK9412'", "the spacecraft 'WK9413'")]
    [InlineData("spacecraft-frame-id", "body code -94000", "the frame of the spacecraft 'WK94'", "the spacecraft 'WK94000'")]
    [InlineData("instrument-instrument", "frame id -9419999", "the instrument 'X' of the spacecraft 'WK9418'", "the instrument 'Y' of the spacecraft 'WK9420'")]
    public void WriteKernels_OfACodeAnotherLoadedSetDefines_IsRefused_UntilThatSetIsUnloaded(string kind, string code, string first, string second)
    {
        var (a, b) = kind switch
        {
            "instrument-frame-id" => (Propagated(-9410, "VV", null, ("X", -9411000)), Propagated(-9411, "VV")),
            "instrument-naif-id" => (Propagated(-9412, "VV", null, ("X", -9413)), Propagated(-9413, "VV")),
            "spacecraft-frame-id" => (Propagated(-94, "VV"), Propagated(-94000, "VV")),
            _ => (Propagated(-9418, "VV", null, ("X", -9419999)), Propagated(-9420, "VV", null, ("Y", -9419999)))
        };
        var firstTarget = new DirectoryInfo(Path.Combine(_root.FullName, "first"));
        var secondTarget = new DirectoryInfo(Path.Combine(_root.FullName, "second"));

        var kernels = a.WriteKernels(firstTarget, PropagationWindow, KernelStep);
        try
        {
            AssertRefusedUnchanged(b, secondTarget, code);
            var exception = Assert.Throws<InvalidOperationException>(() => b.WriteKernels(secondTarget, PropagationWindow, KernelStep).Dispose());
            Assert.Contains(first, exception.Message);
            Assert.Contains(second, exception.Message);
            Assert.Contains("give one of them another id", exception.Message);
            Assert.False(secondTarget.Exists);
        }
        finally
        {
            kernels.Dispose();
        }

        using var written = b.WriteKernels(secondTarget, PropagationWindow, KernelStep);
        Assert.Contains(written.Frame.FullName, Loaded());
    }

    /// <summary>
    /// Two sets of distinct names and codes, in two directories, both loaded (#870): written.
    /// </summary>
    [Fact]
    public void WriteKernels_TwoSetsOfDistinctCodes_InTwoDirectories_AreBothWritten()
    {
        var first = Propagated(-9421, "VV", null, ("X", -9421500));
        var second = Propagated(-9422, "VV", null, ("Y", -9422500));
        using var a = first.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "first")), PropagationWindow, KernelStep);
        using var b = second.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "second")), PropagationWindow, KernelStep);
        var loaded = Loaded();
        Assert.Contains(a.Frame.FullName, loaded);
        Assert.Contains(b.Frame.FullName, loaded);
    }

    /// <summary>
    /// #873's case (D6 of #850 extended to the files outside the set, decided by S. Guillet, 2026-12-05): a spacecraft
    /// written with an instrument CAM, its handle disposed, then written into the same directory with a single instrument
    /// SPEC, which takes the default id of CAM. WK9440_CAM.tf and .ti, which the call does not replace, define the frame id
    /// and body code -9440001 as WK9440_CAM, and a later load of the directory would read whichever kernel SPICE loads
    /// last, giving one of the two frames the other's angles: refused before anything is written, created or loaded,
    /// naming the stale file. Once the stale files are removed, written; SPICE, loading the directory, reads the id as
    /// SPEC's frame, and pxform(SPEC frame, spacecraft frame) is eul2m of SPEC's Euler angles (Frames Required Reading,
    /// "Defining a TK Frame Using Euler Angles"), not CAM's.
    /// </summary>
    [Fact]
    public void WriteKernels_BesideTheKernelsOfAnInstrumentWhoseIdItReuses_IsRefused_ThenWrittenOnceTheyAreRemoved()
    {
        var cam = new Vector3(0.3, 0.5, 0.2);
        var spec = new Vector3(-0.7, 1.1, 2.3);
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "stale"));
        PropagatedWith(-9440, "WK9440", ("CAM", cam)).WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var spacecraft = PropagatedWith(-9440, "WK9440", ("SPEC", spec));
        Assert.Equal(-9440001, spacecraft.Instruments.Single().NaifId);
        var staleFrame = Path.Combine(target.FullName, "WK9440_CAM.tf");
        var staleKernel = Path.Combine(target.FullName, "WK9440_CAM.ti");

        AssertRefusedUnchanged(spacecraft, target, "Remove " + staleFrame);
        var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose());
        Assert.Contains("the instrument 'SPEC' of the spacecraft 'WK9440'", exception.Message);
        Assert.Contains("frame id -9440001 (as WK9440_CAM and WK9440_SPEC)", exception.Message);
        Assert.Contains("body code -9440001 (as WK9440_CAM and WK9440_SPEC)", exception.Message);
        Assert.Contains("an instrument the spacecraft no longer has", exception.Message);
        Assert.True(File.Exists(staleKernel));

        File.Delete(staleFrame);
        File.Delete(staleKernel);
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();

        SpiceApi.Instance.LoadKernels(target);
        try
        {
            Assert.Equal("WK9440_SPEC", SpiceApi.KernelFrameNameOf(-9440001));
            var pxform = SpiceApi.Instance.TransformFrame(Start, new Frames.Frame("WK9440_SPEC"), new Frames.Frame("WK9440_FRAME")).Rotation;
            double angle = AttitudeRecordTests.RotationAngle(v => AttitudeRecordTests.EulerToSpacecraft(spec, v), v => v.Rotate(pxform));
            double fromCam = AttitudeRecordTests.RotationAngle(v => AttitudeRecordTests.EulerToSpacecraft(cam, v), v => v.Rotate(pxform));
            _output.WriteLine($"MEASURE #873 pxform(SPEC, spacecraft) - eul2m of SPEC's angles: {angle:E2} rad (of CAM's: {fromCam:E2} rad)");
            // The bound of the same quantity measured on the three platforms for these angles (#524)
            Assert.True(angle <= InstrumentTests.EulerAgainstFrameKernel, $"{angle:E3} rad");
            Assert.True(fromCam > 0.1, $"{fromCam:E3} rad");
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(target);
        }
    }

    /// <summary>
    /// The instrument kernel of an instrument the spacecraft no longer has, alone in the directory (its frame kernel
    /// removed by hand): INS-9441001_FOV_FRAME names WK9441_CAM, while the instrument SPEC of the set, of that id, names
    /// WK9441_SPEC, and a later load of the directory would read the variables of whichever instrument kernel SPICE loads
    /// last (#873): refused on the instrument id, naming the file.
    /// </summary>
    [Fact]
    public void WriteKernels_BesideTheInstrumentKernelAloneOfAnInstrumentWhoseIdItReuses_IsRefused()
    {
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "stale-ti"));
        PropagatedWith(-9441, "WK9441", ("CAM", Vector3.Zero)).WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        File.Delete(Path.Combine(target.FullName, "WK9441_CAM.tf"));
        var spacecraft = PropagatedWith(-9441, "WK9441", ("SPEC", Vector3.Zero));

        AssertRefusedUnchanged(spacecraft, target, "Remove " + Path.Combine(target.FullName, "WK9441_CAM.ti"));
        var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose());
        Assert.Contains("the instrument 'SPEC' of the spacecraft 'WK9441' both define the instrument INS-9441001", exception.Message);
        Assert.Contains("(of field-of-view frame WK9441_CAM and WK9441_SPEC)", exception.Message);
    }

    /// <summary>
    /// A spacecraft renamed with the same NAIF id, written into the directory of its earlier name (#873): WK9442.tf defines
    /// the body code -9442 as WK9442 and the frame id -9442000 as WK9442_FRAME, which the set defines as WK9442B and
    /// WK9442B_FRAME: refused on both, naming the file, the remedy the earlier name.
    /// </summary>
    [Fact]
    public void WriteKernels_RenamedWithTheSameNaifId_IntoTheDirectoryOfItsEarlierName_IsRefused()
    {
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "renamed"));
        PropagatedWith(-9442, "WK9442", ("CAM", Vector3.Zero)).WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var spacecraft = PropagatedWith(-9442, "WK9442B", ("CAM", Vector3.Zero));

        AssertRefusedUnchanged(spacecraft, target, "Remove " + Path.Combine(target.FullName, "WK9442.tf"));
        var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose());
        Assert.Contains("the spacecraft 'WK9442B' both define the body code -9442 (as WK9442 and WK9442B)", exception.Message);
        Assert.Contains("the frame of the spacecraft 'WK9442B' both define the frame id -9442000 (as WK9442_FRAME and WK9442B_FRAME)", exception.Message);
        Assert.Contains("an earlier name of the spacecraft", exception.Message);
    }

    /// <summary>
    /// A spacecraft renumbered under the same name, written into a directory whose subdirectory holds the kernels of its
    /// earlier NAIF id (#873, the direction name to code): old/WK9449.tf defines the body name WK9449 as -9449, which SPICE
    /// reads from it (the reference: <c>bodn2c_c</c> once it is loaded), and the frame name WK9449_FRAME as -9449000, which
    /// the set defines as -9450 and -9450000: refused on both, naming the file.
    /// </summary>
    [Fact]
    public void WriteKernels_RenumberedUnderTheSameName_BesideTheKernelsOfItsEarlierNaifId_IsRefused()
    {
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "renumbered"));
        var old = new DirectoryInfo(Path.Combine(target.FullName, "old"));
        PropagatedWith(-9449, "WK9449").WriteKernels(old, PropagationWindow, KernelStep).Dispose();
        var stale = new FileInfo(Path.Combine(old.FullName, "WK9449.tf"));
        SpiceApi.Instance.LoadKernels(stale);
        try
        {
            Assert.True(SpiceApi.Instance.TryGetNaifId("WK9449", out int code));
            Assert.Equal(-9449, code);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(stale);
        }

        var spacecraft = PropagatedWith(-9450, "WK9449");

        AssertRefusedUnchanged(spacecraft, target, "Remove " + stale.FullName);
        var exception = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose());
        Assert.Contains("body name WK9449 (as -9449 and -9450)", exception.Message);
        Assert.Contains("frame name WK9449_FRAME (as -9449000 and -9450000)", exception.Message);
    }

    /// <summary>
    /// A text kernel without its <c>KPL/</c> header, which SPICE loads as a text kernel all the same (the reference: its
    /// body name is read by <c>bodn2c_c</c> once the file is loaded), defining the NAIF id of the spacecraft under another
    /// name in a subdirectory: refused (#873). A binary kernel (an SPK copied into the directory) is not read as text.
    /// </summary>
    [Fact]
    public void WriteKernels_BesideATextKernelWithoutItsHeaderThatDefinesItsNaifId_IsRefused()
    {
        var spacecraft = PropagatedWith(-9443, "WK9443", ("CAM", Vector3.Zero));
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "no-header"));
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var notes = new FileInfo(Path.Combine(target.CreateSubdirectory("notes").FullName, "notes.txt"));
        File.WriteAllText(notes.FullName, "Notes\n\\begindata\nNAIF_BODY_NAME += 'OTHER9443'\nNAIF_BODY_CODE += -9443\n\\begintext\n");
        SpiceApi.Instance.LoadKernels(notes);
        try
        {
            Assert.True(SpiceApi.Instance.TryGetNaifId("OTHER9443", out int code));
            Assert.Equal(-9443, code);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(notes);
        }

        AssertRefusedUnchanged(spacecraft, target, "body code -9443 (as OTHER9443 and WK9443)");

        // Removed, an SPK of another body copied beside the kernels is not read as text, and covers no id of the set (#916)
        notes.Delete();
        var other = new DirectoryInfo(Path.Combine(_root.FullName, "no-header-other"));
        PropagatedWith(-9454, "WK9454").WriteKernels(other, PropagationWindow, KernelStep).Dispose();
        File.Copy(Path.Combine(other.FullName, "WK9454.bsp"), Path.Combine(target.FullName, "notes", "copy.bsp"));
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
    }

    /// <summary>
    /// No false positive (#873, the rule of #825 and #870: the same name under the same code is one definition): two
    /// spacecraft of disjoint codes in one directory, the first handle disposed, the second written twice; an instrument
    /// removed whose id the set does not reuse, its kernels kept in the directory; a copy of the frame and instrument
    /// kernels of the set in a subdirectory (an archive), the SPK, CK and clock kernel of the other spacecraft of the
    /// directory, of other ids (#916). A copy of the set's SPK, CK or clock kernel is refused
    /// (<see cref="WriteKernels_BesideACopyOfItsSet_IsRefusedOnItsBinaryAndClockKernels"/>).
    /// </summary>
    [Fact]
    public void WriteKernels_BesideKernelsThatDefineNoNameOrCodeOtherwise_IsWritten()
    {
        var shared = new DirectoryInfo(Path.Combine(_root.FullName, "disjoint"));
        Propagated(-9444, "VV").WriteKernels(shared, PropagationWindow, KernelStep).Dispose();
        var second = Propagated(-9445, "VV");
        second.WriteKernels(shared, PropagationWindow, KernelStep).Dispose();
        second.WriteKernels(shared, PropagationWindow, KernelStep).Dispose();

        var removed = new DirectoryInfo(Path.Combine(_root.FullName, "removed"));
        PropagatedWith(-9446, "WK9446", ("A", Vector3.Zero), ("B", Vector3.Zero)).WriteKernels(removed, PropagationWindow, KernelStep).Dispose();
        PropagatedWith(-9446, "WK9446", ("A", Vector3.Zero)).WriteKernels(removed, PropagationWindow, KernelStep).Dispose();
        Assert.True(File.Exists(Path.Combine(removed.FullName, "WK9446_B.tf")));
        Assert.True(File.Exists(Path.Combine(removed.FullName, "WK9446_B.ti")));

        var copied = new DirectoryInfo(Path.Combine(_root.FullName, "copied"));
        var spacecraft = Propagated(-9447, "VV");
        spacecraft.WriteKernels(copied, PropagationWindow, KernelStep).Dispose();
        var archive = copied.CreateSubdirectory("archive");
        foreach (var file in copied.GetFiles().Where(x => x.Extension is ".tf" or ".ti"))
        {
            file.CopyTo(Path.Combine(archive.FullName, file.Name));
        }

        using var kernels = spacecraft.WriteKernels(copied, PropagationWindow, KernelStep);
        Assert.Contains(kernels.Frame.FullName, Loaded());
    }

    /// <summary>
    /// A spacecraft renamed with the same NAIF id, written into the directory of its earlier name, which holds the SPK, the
    /// CK or the clock kernel of that name alone, its frame kernel removed (#916, D6 of #850 extended to the binary kernels
    /// and the clock kernel, decided by S. Guillet, 2026-12-07): SPICE reads from the stale file the states of the NAIF id
    /// (<c>spkezr_c</c>), the attitude of its CK frame id with a clock kernel (<c>ckgp_c</c>), or the clock of the NAIF id
    /// with a CK (<c>sce2c_c</c> of the CK read), so a later load of the directory would read it in place of the set's
    /// where SPICE loads it last: refused before anything is written, created or loaded, naming the file and the id; once
    /// the file is removed, written.
    /// </summary>
    [Theory]
    [InlineData(".bsp")]
    [InlineData(".bc")]
    [InlineData(".tsc")]
    public void WriteKernels_RenamedWithTheSameNaifId_BesideTheSpkCkOrClockOfItsEarlierName_IsRefused(string extension)
    {
        int naifId = extension switch { ".bsp" => -9451, ".bc" => -9452, _ => -9453 };
        string name = $"WK{-naifId}";
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "earlier-name" + extension.TrimStart('.')));
        var reference = new DirectoryInfo(Path.Combine(_root.FullName, "earlier-name-reference" + extension.TrimStart('.')));
        PropagatedWith(naifId, name).WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        reference.Create();
        foreach (var file in target.GetFiles())
        {
            file.CopyTo(Path.Combine(reference.FullName, file.Name));
            if (file.Extension != extension)
            {
                file.Delete();
            }
        }

        var stale = new FileInfo(Path.Combine(target.FullName, name + extension));
        Assert.Equal(new[] { stale.FullName }, target.GetFileSystemInfos().Select(x => x.FullName));

        // SPICE reads the id from the stale file: the SPK alone, or the CK with the clock of the reference copy, or the
        // reference CK with the stale clock
        var read = extension switch
        {
            ".bsp" => new[] { stale },
            ".bc" => new[] { stale, new FileInfo(Path.Combine(reference.FullName, name + ".tsc")) },
            _ => new[] { stale, new FileInfo(Path.Combine(reference.FullName, name + ".bc")) }
        };
        foreach (var file in read)
        {
            SpiceApi.Instance.LoadKernels(file);
        }

        try
        {
            var epoch = Start.AddSeconds(1205.0);
            if (extension == ".bsp")
            {
                var state = SpiceApi.Instance.ReadEphemeris(epoch, 399, naifId, Frames.Frame.ICRF, Aberration.None);
                Assert.True(state.Position.Magnitude() > 6.3e6);
            }
            else
            {
                var record = Assert.Single(SpiceApi.Instance.ReadOrientation(new Window(epoch, epoch), naifId, TimeSpan.FromSeconds(10.0),
                    Frames.Frame.ICRF, TimeSpan.FromSeconds(1.0)));
                Assert.Equal(1.0, record.Rotation.Magnitude(), 12);
            }
        }
        finally
        {
            foreach (var file in read)
            {
                SpiceApi.Instance.UnloadKernels(file);
            }
        }

        var spacecraft = PropagatedWith(naifId, name + "B");
        AssertRefusedUnchanged(spacecraft, target, "Remove " + stale.FullName);
        var message = Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose()).Message;
        Assert.Contains("a load of the directory would read " + stale.FullName, message);
        Assert.Contains(extension switch
        {
            ".bsp" => $"is an SPK of segments of the body {naifId}, the NAIF id of the spacecraft '{name}B' whose SPK is {name}B.bsp",
            ".bc" => $"is a CK of segments of the instrument {naifId * 1000}, the CK frame id of the spacecraft '{name}B' whose CK is {name}B.bc",
            _ => $"and the clock kernel {name}B.tsc of the spacecraft '{name}B' both define the clock of the NAIF id {naifId} (the SCLK variables of {-naifId})"
        }, message);
        Assert.Contains("an earlier name of the spacecraft", message);

        stale.Delete();
        using var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);
        Assert.Contains(kernels.Ephemeris.FullName, Loaded());
    }

    /// <summary>
    /// A copy of the whole set in a subdirectory (an archive, or the scratch subdirectory of a killed process): its frame
    /// and instrument kernels define the names of the set under its codes and are accepted (#873), but its SPK, CK and
    /// clock kernel are of the ids of the set, and a later load of the directory, which loads <c>archive/</c> after the
    /// files of the directory (ordinal order, 'W' before 'a'), would read the archived states and attitudes in place of
    /// those written (#916): refused, the first of them in that order named; then a big-endian copy of the SPK alone
    /// (<c>BIG-IEEE</c>, which SPICE reads, <see cref="DafSummariesTests.Read_ABigEndianSpk_CoversTheBodySpiceReadsFromIt"/>)
    /// under another name; and once it is removed, written, the copy of the frame and instrument kernels kept.
    /// </summary>
    [Fact]
    public void WriteKernels_BesideACopyOfItsSet_IsRefusedOnItsBinaryAndClockKernels()
    {
        var spacecraft = PropagatedWith(-9455, "WK9455", ("CAM", Vector3.Zero));
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "copy-of-set"));
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var archive = target.CreateSubdirectory("archive");
        foreach (var file in target.GetFiles())
        {
            file.CopyTo(Path.Combine(archive.FullName, file.Name));
        }

        AssertRefusedUnchanged(spacecraft, target, "Remove " + Path.Combine(archive.FullName, "WK9455.bc"));
        File.Delete(Path.Combine(archive.FullName, "WK9455.bc"));
        AssertRefusedUnchanged(spacecraft, target, "Remove " + Path.Combine(archive.FullName, "WK9455.bsp"));
        File.Delete(Path.Combine(archive.FullName, "WK9455.bsp"));
        AssertRefusedUnchanged(spacecraft, target, "Remove " + Path.Combine(archive.FullName, "WK9455.tsc"));
        File.Delete(Path.Combine(archive.FullName, "WK9455.tsc"));

        var big = Path.Combine(archive.FullName, "big-endian.dat");
        File.WriteAllBytes(big, DafSummariesTests.ToBigEndian(File.ReadAllBytes(Path.Combine(target.FullName, "WK9455.bsp"))));
        AssertRefusedUnchanged(spacecraft, target, $"{big}, whose segments cover an id of the set: the kernel {big} is an SPK of segments of the body -9455");
        File.Delete(big);

        using var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);
        Assert.Contains(kernels.Frame.FullName, Loaded());
        Assert.True(File.Exists(Path.Combine(archive.FullName, "WK9455_CAM.ti")));
    }

    /// <summary>
    /// A binary kernel SPICE could not load (#916): a file of the ID word of an SPK whose file record is cut short covers
    /// nothing, as SPICE refuses to load it (the reference: its load throws), and the call writes; an SPK of the NAIF id
    /// truncated after its summary record, its data lost, still covers it by its summaries: SPICE loads it, and its read
    /// of the body finds the segment and fails on its data, not on the missing segment of SPKINSUFFDATA (the reference),
    /// so refused.
    /// </summary>
    [Fact]
    public void WriteKernels_BesideACorruptOrTruncatedSpk_CoversWhatItsSummariesHold()
    {
        var spacecraft = PropagatedWith(-9456, "WK9456");
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "corrupt"));
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var spk = File.ReadAllBytes(Path.Combine(target.FullName, "WK9456.bsp"));

        var corrupt = Path.Combine(target.FullName, "corrupt.bsp");
        File.WriteAllBytes(corrupt, spk[..700]);
        Assert.ThrowsAny<InvalidOperationException>(() => SpiceApi.Instance.LoadKernels(new FileInfo(corrupt)));
        Assert.DoesNotContain(corrupt, Loaded());
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();

        var truncated = new FileInfo(Path.Combine(_root.FullName, "truncated.bsp"));
        File.WriteAllBytes(truncated.FullName, spk[..(3 * 1024)]);
        SpiceApi.Instance.LoadKernels(truncated);
        try
        {
            var error = Assert.IsType<IO.Astrodynamics.Exceptions.SpiceException>(Assert.ThrowsAny<InvalidOperationException>(() =>
                SpiceApi.Instance.ReadEphemeris(Start.AddSeconds(1205.0), 399, -9456, Frames.Frame.ICRF, Aberration.None)));
            _output.WriteLine($"MEASURE #916 read of a truncated SPK: {error.ShortMessage}");
            Assert.NotEqual("SPICE(SPKINSUFFDATA)", error.ShortMessage);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(truncated);
        }

        File.Move(truncated.FullName, Path.Combine(target.FullName, "truncated.bsp"));
        AssertRefusedUnchanged(spacecraft, target, $"the kernel {Path.Combine(target.FullName, "truncated.bsp")} is an SPK of segments of the body -9456");
    }

    /// <summary>
    /// The directory is read as a load of it reads it, symbolic links followed (#873): a link to another directory that
    /// holds a frame kernel of the spacecraft's frame id under another name refuses the call, and so does a link to that
    /// file; a link back to the directory, a cycle the walk reads once, does not.
    /// </summary>
    [NotOnWindowsFact("A symbolic link needs a privilege on Windows")]
    public void WriteKernels_ReadsTheDirectoriesItsSymbolicLinksName_AndEndsOnACycle()
    {
        var spacecraft = PropagatedWith(-9448, "WK9448", ("CAM", Vector3.Zero));
        var elsewhere = Directory.CreateDirectory(Path.Combine(_root.FullName, "elsewhere"));
        var other = new FileInfo(Path.Combine(elsewhere.FullName, "other.tf"));
        File.WriteAllText(other.FullName, "KPL/FK\n\\begindata\nFRAME_OTHER9448 = -9448000\nFRAME_-9448000_NAME = 'OTHER9448'\n\\begintext\n");
        var target = Directory.CreateDirectory(Path.Combine(_root.FullName, "with-links"));
        var link = Directory.CreateSymbolicLink(Path.Combine(target.FullName, "linked"), elsewhere.FullName);

        AssertRefusedUnchanged(spacecraft, target, "frame id -9448000 (as OTHER9448 and WK9448_FRAME)");
        Assert.Contains(Path.Combine(link.FullName, "other.tf"), Assert.Throws<InvalidOperationException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose()).Message);

        link.Delete();
        var fileLink = File.CreateSymbolicLink(Path.Combine(target.FullName, "linked.tf"), other.FullName);
        AssertRefusedUnchanged(spacecraft, target, "Remove " + fileLink.FullName);

        fileLink.Delete();
        Directory.CreateSymbolicLink(Path.Combine(target.FullName, "loop"), target.FullName);
        using var kernels = spacecraft.WriteKernels(target, PropagationWindow, KernelStep);
        Assert.Contains(kernels.Frame.FullName, Loaded());
    }

    [Fact]
    public void WriteKernels_AgainAfterDispose_ReplacesTheFiles_AndSpiceReadsTheNewOnes()
    {
        var spacecraft = Propagated(-9315, "VV");
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "again"));
        spacecraft.WriteKernels(target, PropagationWindow, KernelStep).Dispose();
        var before = File.ReadAllBytes(Path.Combine(target.FullName, spacecraft.Name + ".bsp"));

        // Another propagation, over 5 min: SPICE reads its states, not the first file's
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var fiveMinutes = new Window(Start, Start.AddMinutes(5.0));
        spacecraft.Propagate(fiveMinutes, new PropagationOptions
        {
            Integrator = new VVIntegratorOptions { Step = TimeSpan.FromSeconds(10.0) },
            ThirdBodies = [earth, new CelestialBody(Stars.Sun)]
        });

        // The window of the first file now leaves the trajectory (#955, C10): out of range, nothing written
        Assert.Equal("window", Assert.Throws<ArgumentOutOfRangeException>(() => spacecraft.WriteKernels(target, PropagationWindow, KernelStep)).ParamName);
        Assert.True(before.AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(target.FullName, spacecraft.Name + ".bsp"))));
        using var kernels = spacecraft.WriteKernels(target, fiveMinutes, KernelStep);
        Assert.False(before.AsSpan().SequenceEqual(ReadShared(kernels.Ephemeris.FullName)));
        var twin = new Spacecraft(spacecraft.NaifId, spacecraft.Name, Start, 1000.0, 3000.0, new Clock(spacecraft.Name + "_CLK", 65536));
        var epoch = Start.AddSeconds(155.0);
        var managed = spacecraft.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).ToStateVector();
        var read = twin.GetEphemeris(epoch, earth, Frames.Frame.ICRF, Aberration.None).ToStateVector();
        Assert.True((managed.Position - read.Position).Magnitude() < 3.9e-3);
        Assert.ThrowsAny<InvalidOperationException>(() => twin.GetEphemeris(Start.AddSeconds(455.0), earth, Frames.Frame.ICRF, Aberration.None));
    }

    [Fact]
    public void Dispose_AfterAUserLoadOfTheParentDirectory_UnloadsTheHandlesFiles_AndKeepsTheUsersOthers()
    {
        // IC-4 of the lot plan: the user's directory entry takes the handle's files; Dispose unloads them and replaces the
        // entry by its other files, as UnloadKernels of a file inside it does
        var spacecraft = Propagated(-9316, "VV");
        var parent = Directory.CreateDirectory(Path.Combine(_root.FullName, "parent"));
        var user = new FileInfo(Path.Combine(parent.FullName, "user.tk"));
        File.WriteAllText(user.FullName, "KPL/PCK\n\\begindata\nIOA_WK_PARENT = 1\n\\begintext\n");
        var kernels = spacecraft.WriteKernels(new DirectoryInfo(Path.Combine(parent.FullName, "set")), PropagationWindow, KernelStep);
        try
        {
            SpiceApi.Instance.LoadKernels(parent);
            Assert.Contains(parent.FullName, Loaded());
            Assert.DoesNotContain(kernels.Clock.FullName, Loaded());

            kernels.Dispose();

            var loaded = Loaded();
            Assert.DoesNotContain(parent.FullName, loaded);
            Assert.Contains(user.FullName, loaded);
            Assert.False(SpiceApi.Instance.HoldsKernelFile(kernels.Clock));
            Assert.False(SpiceApi.Instance.HoldsKernelFile(kernels.Orientation));
            Assert.True(SpiceApi.Instance.HoldsKernelFile(user));
        }
        finally
        {
            kernels.Dispose();
            SpiceApi.Instance.UnloadKernels(parent);
        }

        Assert.False(SpiceApi.Instance.HoldsKernelFile(user));
    }

    [Fact]
    public void WriteKernels_OfAKernelBackedSpacecraft_IsRefused()
    {
        var spacecraft = Propagated(-9318, "VV");
        using var kernels = spacecraft.WriteKernels(new DirectoryInfo(Path.Combine(_root.FullName, "source")), PropagationWindow, KernelStep);
        var twin = new Spacecraft(spacecraft.NaifId, spacecraft.Name, Start, 1000.0, 3000.0, new Clock(spacecraft.Name + "_CLK", 65536));

        AssertRefusedUnchanged(twin, new DirectoryInfo(Path.Combine(_root.FullName, "twin")), "kernel-backed");
    }
}

/// <summary>
/// <see cref="SpacecraftKernels.Dispose"/> after the directory of the set is deleted, its files still loaded (#673), in
/// <see cref="ColdStartCollection"/>, which runs alone (#925): CSPICE keeps a limited number of DAFs open and reconnects
/// the others as it reads them, so an SPK read of another class while the deleted SPK is loaded failed with
/// "Attempt to reconnect logical unit to file ... failed".
/// </summary>
[Collection(nameof(ColdStartCollection))]
public sealed class WriteKernelsDeletedDirectoryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("write-kernels-deleted-");

    public WriteKernelsDeletedDirectoryTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    public void Dispose()
    {
        try
        {
            _root.Delete(true);
        }
        catch (IOException)
        {
            // A file a failed test left loaded on Windows
        }
    }

    [Fact]
    public void Dispose_AfterTheDirectoryIsDeleted_UnloadsEverything()
    {
        // #673: the unloads of one pass repair each other's failures on the deleted text kernels
        var spacecraft = WriteKernelsTests.Propagated(-9317, "VV");
        var target = new DirectoryInfo(Path.Combine(_root.FullName, "deleted"));
        var kernels = spacecraft.WriteKernels(target, WriteKernelsTests.PropagationWindow, WriteKernelsTests.KernelStep);
        var files = kernels.Files.ToArray();
        try
        {
            target.Delete(true);
        }
        catch (IOException)
        {
            // Windows keeps a loaded DAF open: the case is the Linux and macOS one
            kernels.Dispose();
            return;
        }

        kernels.Dispose();
        Assert.False(kernels.IsLoaded);
        var loaded = WriteKernelsTests.Loaded();
        Assert.All(files, x => Assert.DoesNotContain(x.FullName, loaded));
        Assert.All(files, x => Assert.False(SpiceApi.Instance.HoldsKernelFile(x)));
    }
}
