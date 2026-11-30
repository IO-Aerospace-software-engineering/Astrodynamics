// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

#nullable disable

using System.IO;
using Xunit;

namespace IO.Astrodynamics.Tests;

/// <summary>The check of the native library against the P/Invoke declarations of <see cref="SpiceApi"/> (#772).</summary>
public class NativeLibraryCheckTests
{
    [Fact]
    public void TheNativeLibraryExportsEveryDeclaredEntryPoint()
    {
        // The one failure of a run whose native library is missing or stale states the build commands
        Assert.True(NativeLibraryCheck.ProblemMessage == null, NativeLibraryCheck.ProblemMessage);
    }

    [Fact]
    public void TheDeclaredEntryPointsAreThoseOfSpiceApi()
    {
        var entryPoints = NativeLibraryCheck.DeclaredEntryPoints();
        Assert.Contains("GetLastErrorProxy", entryPoints);
        Assert.Contains("KernelNameResolvesThroughProxy", entryPoints);
        Assert.DoesNotContain("LaunchProxy", entryPoints);
    }

    [Fact]
    public void TheDeclaredEntryPointsIncludeThoseOfTheTestAssembly()
    {
        // CspiceDirect, the CSPICE references of IO.Astrodynamics.Tests, opens a DAF (dafopr_c) through the same library
        if (typeof(NativeLibraryCheckTests).Assembly.GetName().Name == "IO.Astrodynamics.Tests")
        {
            Assert.Contains("dafopr_c", NativeLibraryCheck.DeclaredEntryPoints());
        }
    }

    [Fact]
    public void AMissingLibraryIsReportedWithTheBuildCommands()
    {
        var path = Path.Combine(Path.GetTempPath(), "NoSuchDirectory772", NativeLibraryCheck.LibraryFileName);
        var message = NativeLibraryCheck.Inspect(path, ["GetLastErrorProxy"]);
        Assert.Contains(path, message);
        Assert.Contains("is missing", message);
        Assert.Contains(NativeLibraryCheck.BuildCommands, message);
    }

    [Fact]
    public void AFileThatIsNotALibraryIsReportedWithTheBuildCommands()
    {
        var path = Path.GetTempFileName();
        try
        {
            var message = NativeLibraryCheck.Inspect(path, ["GetLastErrorProxy"]);
            Assert.Contains("cannot be loaded", message);
            Assert.Contains(NativeLibraryCheck.BuildCommands, message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void AnEntryPointTheLibraryLacksIsNamed()
    {
        // Without a current library, TheNativeLibraryExportsEveryDeclaredEntryPoint is the one failure
        if (NativeLibraryCheck.ProblemMessage != null)
        {
            return;
        }

        var message = NativeLibraryCheck.Inspect(NativeLibraryCheck.LibraryPath, ["GetLastErrorProxy", "NoSuchProxy772"]);
        Assert.Contains("is older than the P/Invoke declarations of SpiceApi", message);
        Assert.Contains("NoSuchProxy772", message);
        Assert.DoesNotContain("GetLastErrorProxy,", message);
        Assert.Contains(NativeLibraryCheck.BuildCommands, message);
    }
}
