// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.ConformanceRunner.Tests;

/// <summary>
/// The kernels of a case, loaded last from the suite's <c>data/</c>: on top of the runner's set and unloaded after the
/// case, or read again inside the set that holds them (#456): here the suite's Earth binary PCK, which the fixture ships
/// because it differs from the runner's.
/// </summary>
public sealed class CaseKernelsTests : IDisposable
{
    private const string Kernel = "earth_latest_high_prec.bpc";
    private const string Pointer = SuiteDataFile.LfsPointerHeader + "v1\noid sha256:a3e65d8acf\nsize 5153792\n";
    private static readonly Time Epoch = new(new DateTime(2021, 3, 20, 12, 0, 0), TimeScale.TDB);

    private readonly string _directory;

    public CaseKernelsTests()
    {
        SpiceApi.Instance.LoadKernels(new DirectoryInfo(Lot1Fixture.KernelsPath));
        _directory = Directory.CreateTempSubdirectory("case-kernels-").FullName;
        Directory.CreateDirectory(Path.Combine(_directory, "data"));
        Assert.True(File.Exists(Path.Combine(Lot1Fixture.Root, "data", Kernel)),
            "The fixture ships the suite's Earth binary PCK, which differs from the runner's (design of #458, section 5)");
        File.Copy(Path.Combine(Lot1Fixture.Root, "data", Kernel), Path.Combine(_directory, "data", Kernel));
    }

    public void Dispose()
    {
        Directory.Delete(_directory, true);
    }

    private static StateOrientation Itrf93() => Frame.ICRF.ToFrame(new Frame("ITRF93"), Epoch);

    [Fact]
    public void TheSuiteBpc_MovesItrf93WhileLoaded_AndTheRunnersIsRestoredExactlyAfterDispose()
    {
        // Arrange
        var before = Itrf93();
        var loadedBefore = SpiceApi.Instance.GetLoadedKernels().Count();

        // Act
        StateOrientation inside;
        using (var kernels = new CaseKernels(_directory, new[] { Kernel }))
        {
            inside = Itrf93();
            Assert.Equal(Path.Combine(_directory, "data", Kernel), kernels.Files.Single().FullName);
        }

        var after = Itrf93();

        // Assert: moved by the version spread of the two files (1.82e-10 rad at this epoch), then restored bit for bit
        Assert.NotEqual(before.Rotation, inside.Rotation);
        Assert.Equal(before.Rotation, after.Rotation);
        Assert.Equal(before.AngularVelocity, after.AngularVelocity);
        Assert.Equal(loadedBefore, SpiceApi.Instance.GetLoadedKernels().Count());
    }

    [Fact]
    public void NoKernel_LoadsNothing()
    {
        using var none = new CaseKernels(_directory, Array.Empty<string>());
        using var nullList = new CaseKernels(_directory, null);

        Assert.Empty(none.Files);
        Assert.Empty(nullList.Files);
    }

    [Fact]
    public void AMissingFile_IsAnError_AndNothingIsLoaded()
    {
        var loadedBefore = SpiceApi.Instance.GetLoadedKernels().ToArray();

        var exception = Assert.Throws<InvalidOperationException>(() => new CaseKernels(_directory, new[] { Kernel, "missing.bpc" }));

        Assert.Contains("missing.bpc", exception.Message);
        Assert.Equal(loadedBefore.Select(k => k.FullName), SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName));
    }

    [Fact]
    public void AGitLfsPointer_IsAnError_AndNothingIsLoaded()
    {
        File.WriteAllText(Path.Combine(_directory, "data", "pointer.bpc"), Pointer);
        var loadedBefore = SpiceApi.Instance.GetLoadedKernels().ToArray();

        var exception = Assert.Throws<InvalidOperationException>(() => new CaseKernels(_directory, new[] { Kernel, "pointer.bpc" }));

        Assert.Contains("git lfs pull", exception.Message);
        Assert.Equal(loadedBefore.Select(k => k.FullName), SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName));
    }

    [Theory]
    [InlineData("../earth_latest_high_prec.bpc")]
    [InlineData("data/earth_latest_high_prec.bpc")]
    [InlineData(".hidden.bpc")]
    [InlineData("")]
    [InlineData(null)]
    public void ANameThatIsNotAFileNameOfData_IsRejected(string name)
    {
        Assert.Throws<ArgumentException>(() => new CaseKernels(_directory, new[] { name }));
    }

    [Fact]
    public void AKernelInsideASetAlreadyLoaded_IsReadAgainLast_AndStaysInTheSetAfterTheCase()
    {
        // Arrange: data/ loaded as a whole, as the runner loads the suite's data/ in the conformance job (#456). SpiceApi
        // does not load a file it holds again (R01 of #668): the case reads it again, last, inside the set
        var data = new DirectoryInfo(Path.Combine(_directory, "data"));
        var before = Itrf93();
        SpiceApi.Instance.LoadKernels(data);
        try
        {
            var inSet = Itrf93();
            var loadedBefore = SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName).ToArray();

            // Act
            StateOrientation inside;
            using (var kernels = new CaseKernels(_directory, new[] { Kernel }))
            {
                inside = Itrf93();
                Assert.Equal(Path.Combine(data.FullName, Kernel), kernels.Files.Single().FullName);
                Assert.Empty(kernels.LoadedForTheCase);
            }

            // Assert: the suite's orientation while the set holds it, before, during and after the case (the runner's moved
            // by the version spread of the two files); the set listed as before, the kernel still in it
            Assert.NotEqual(before.Rotation, inSet.Rotation);
            Assert.Equal(inSet.Rotation, inside.Rotation);
            Assert.Equal(inSet.Rotation, Itrf93().Rotation);
            Assert.Equal(loadedBefore, SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName));
            Assert.Contains(data.FullName, loadedBefore);
            Assert.DoesNotContain(Path.Combine(data.FullName, Kernel), loadedBefore);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(data);
        }

        Assert.Equal(before.Rotation, Itrf93().Rotation);
    }

    [Fact]
    public void AKernelInsideASetAlreadyLoaded_TakesPrecedenceOverAFileOfTheSameDataLoadedAfterTheSet()
    {
        // Arrange: data/ loaded, then another copy of an Earth orientation file on top of it (the runner's, from
        // Data/SolarSystem, which the class loads first: here loaded again by its own path, after data/)
        var data = new DirectoryInfo(Path.Combine(_directory, "data"));
        var runners = Path.Combine(_directory, "runners.bpc");
        File.Copy(Path.Combine(Lot1Fixture.KernelsPath, Kernel), runners);
        SpiceApi.Instance.LoadKernels(data);
        var suites = Itrf93();
        SpiceApi.Instance.LoadKernels(new FileInfo(runners));
        try
        {
            var runnersOnTop = Itrf93();

            // Act
            StateOrientation inside;
            using (new CaseKernels(_directory, new[] { Kernel }))
            {
                inside = Itrf93();
            }

            // Assert: the declared file is the Earth orientation loaded last (spec.md section 10.1)
            Assert.NotEqual(suites.Rotation, runnersOnTop.Rotation);
            Assert.Equal(suites.Rotation, inside.Rotation);
        }
        finally
        {
            SpiceApi.Instance.UnloadKernels(new FileInfo(runners));
            SpiceApi.Instance.UnloadKernels(data);
        }
    }

    [Fact]
    public void TheLabelOfABinaryKernel_GivesItsInternalName_ReadFromTheFile()
    {
        // The suite's Earth orientation file of the lot-1 fixture, NAIF's file of 2026-10-26 (spec.md section 10.1)
        Assert.Equal("earth_latest_high_prec.bpc (internal name earth_000101_270122_261026.bpc)", CaseKernels.Label(_directory, Kernel));
    }

    [Fact]
    public void TheLabelOfATextKernel_IsItsName()
    {
        File.WriteAllText(Path.Combine(_directory, "data", "gm.tpc"), "KPL/PCK\n\\begindata\nBODY399_GM = ( 398600.4355 )\n");

        Assert.Equal("gm.tpc", CaseKernels.Label(_directory, "gm.tpc"));
        Assert.Null(CaseKernels.DafInternalName(Path.Combine(_directory, "data", "gm.tpc")));
    }

    [Fact]
    public void TheLabelOfAGitLfsPointer_IsAnError()
    {
        File.WriteAllText(Path.Combine(_directory, "data", "pointer.bpc"), Pointer);

        var exception = Assert.Throws<InvalidOperationException>(() => CaseKernels.Label(_directory, "pointer.bpc"));

        Assert.Contains("git lfs pull", exception.Message);
    }

    [Fact]
    public void AKernelSpiceCannotLoad_IsAnError_AndTheKernelsLoadedBeforeItAreUnloaded()
    {
        // Arrange: a binary PCK cut after its ID word, shorter than its file record: the native layer refuses it before SPICE
        // reads it, nothing of it held (#941: SPICE's error before 11.3.1, after a load that could close the logical unit of
        // another loaded kernel)
        File.WriteAllBytes(Path.Combine(_directory, "data", "cut.bpc"), "DAF/PCK "u8.ToArray().Concat(new byte[100]).ToArray());
        var before = Itrf93();
        var loadedBefore = SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName).ToArray();

        // Act
        var exception = Assert.IsType<InvalidOperationException>(Construct(new[] { Kernel, "cut.bpc" }));

        // Assert: the suite's bpc, loaded first, is unloaded, and the runner's orientation restored bit for bit
        Assert.Contains("cut.bpc", exception.Message);
        Assert.Contains("fewer than its file record of 1024 bytes", exception.Message);
        Assert.Equal(loadedBefore, SpiceApi.Instance.GetLoadedKernels().Select(k => k.FullName));
        Assert.Equal(before.Rotation, Itrf93().Rotation);
    }

    // The exception of the constructor, and the kernels of a constructor that did not throw unloaded, so that no case kernel
    // stays loaded for the next tests of the process
    private Exception Construct(string[] kernels)
    {
        CaseKernels created = null;
        var exception = Record.Exception(() => created = new CaseKernels(_directory, kernels));
        created?.Dispose();
        return exception;
    }
}
