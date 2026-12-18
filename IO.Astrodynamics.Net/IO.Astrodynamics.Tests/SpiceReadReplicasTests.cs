// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The rules of the read replicas of CSPICE that hold in the test process without turning them on (#966); the replicas
/// themselves run in a child process, <c>ColdStartTests.ReadReplicas_ReadTheGridsOfTheMainInstance_BitForBit_AndScale</c>,
/// since their number is a setting of the process. The class runs alone (<see cref="SpiceReadReplicasCollection"/>): the
/// version of the kernel set is a counter of the process, which a load or unload by a class running in parallel raises
/// between two of its reads (#1020).
/// </summary>
[Collection(nameof(SpiceReadReplicasCollection))]
public class SpiceReadReplicasTests
{
    // The native entry points that read SPICE, or read nothing of it, and change none of the kernels it holds: a replica
    // loaded at a version of the kernel set stays the main instance's whatever the number of these calls
    private static readonly string[] Reads =
    [
        "GetSpiceVersionProxy", "KernelNameResolvesThroughProxy", "KernelHeldProxy", "GetFrameNameProxy", "GetNaifIdProxy",
        "GetFrameInfoProxy", "FindWindowsOnDistanceConstraintProxy", "FindWindowsOnOccultationConstraintProxy",
        "FindWindowsOnCoordinateConstraintProxy", "FindWindowsOnIlluminationConstraintProxy",
        "FindWindowsInFieldOfViewConstraintProxy", "ReadOrientationProxy", "ReadEphemerisProxy", "GetLastErrorProxy",
        "GetLastErrorShortProxy", "GetLastErrorLongProxy", "GetCelestialBodyInfoProxy", "TransformFrameProxy",
        "TransformFramesProxy", "ReadEphemerisAtGivenEpochProxy", "ConvertTLEToStateVectorProxy", "GetTLEElementsProxy",
        "ConvertStateVectorToConicOrbitalElementProxy", "ConvertEquinoctialElementsToStateVectorProxy",
        "Propagate2BodiesProxy", "ConvertConicElementsToStateVectorProxy", "ConvertConicElementsToStateVectorAtEpochProxy",
        "KernelCountProxy", "KernelEntryProxy", "NativeLibraryPathProxy"
    ];

    public SpiceReadReplicasTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void EveryNativeEntryPoint_IsAReadOrRaisesTheVersionOfTheKernelSet()
    {
        // A new entry point must be classified: one that can change the kernels SPICE holds raises
        // SpiceApi.KernelSetVersion after its call, or a replica would read a kernel set the main instance no longer holds
        var entryPoints = typeof(SpiceApi).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(x => x.GetCustomAttribute<DllImportAttribute>() != null).Select(x => x.Name).ToArray();
        var changing = SpiceApi.KernelSetChangingEntryPoints.ToArray();

        Assert.Empty(entryPoints.Except(Reads).Except(changing));
        Assert.Empty(Reads.Intersect(changing));
        Assert.Empty(changing.Except(entryPoints));
        Assert.Empty(Reads.Except(entryPoints));
    }

    [Fact]
    public void TheVersionOfTheKernelSet_IsRaisedByALoadAndAnUnload_AndNotByARead()
    {
        // A text kernel of this test's own, which defines a variable no other kernel holds
        var kernel = new FileInfo(Path.Combine(Path.GetTempPath(), $"ioa-966-{Guid.NewGuid():N}.tk"));
        File.WriteAllText(kernel.FullName, "KPL/PCK\n\\begindata\nIOA_966_KERNEL_SET_VERSION = 1\n\\begintext\n");
        try
        {
            long before = SpiceApi.KernelSetVersion;
            SpiceApi.Instance.TransformFrame(TimeSystem.Time.J2000Tdb, new Frames.Frame("ITRF93"), Frames.Frame.ICRF);
            Assert.Equal(before, SpiceApi.KernelSetVersion);

            SpiceApi.Instance.LoadKernels(kernel);
            long loaded = SpiceApi.KernelSetVersion;
            SpiceApi.Instance.UnloadKernels(kernel);

            Assert.True(loaded > before);
            Assert.True(SpiceApi.KernelSetVersion > loaded);
        }
        finally
        {
            File.Delete(kernel.FullName);
        }
    }

    [Fact]
    public void TheNativeLibraryPath_IsTheLibraryTheProcessLoaded()
    {
        string path = SpiceApi.NativeLibraryPath();

        Assert.NotNull(path);
        Assert.True(File.Exists(path), path);
        Assert.Contains("IO.Astrodynamics", Path.GetFileName(path));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65)]
    public void TheNumberOfReplicas_OutsideItsRange_Throws(int count)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => Configuration.Instance.SetSpiceReadReplicas(count));

        Assert.Equal("count", exception.ParamName);
        Assert.Equal(0, Configuration.Instance.SpiceReadReplicas);
    }
}

/// <summary>
/// The collection of <see cref="SpiceReadReplicasTests"/>, run alone after the test classes that run in parallel: no other
/// class loads or unloads a kernel between the reads of the version of the kernel set its tests compare (#1020).
/// </summary>
[CollectionDefinition(nameof(SpiceReadReplicasCollection), DisableParallelization = true)]
public class SpiceReadReplicasCollection;
