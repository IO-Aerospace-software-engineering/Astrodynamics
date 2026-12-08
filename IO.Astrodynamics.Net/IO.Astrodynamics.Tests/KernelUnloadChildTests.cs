// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The kernel scenarios of <see cref="KernelRegistryTests"/> that run in the child process
/// <c>IO.Astrodynamics.Tests.KernelUnload</c>: the deleted binary kernels, and the change of the working directory.
/// </summary>
/// <remarks>
/// In the collection of <see cref="ColdStartTests"/>, run alone after the classes that run in parallel: on Windows a child
/// inherits the handles of the test host, the kernel files other classes hold open included, and a class that deleted its
/// kernel while a child ran failed with "being used by another process" (PropagatedArcsTests on windows-latest, run
/// 43731955114 of #703).
/// </remarks>
[Collection(nameof(ColdStartCollection))]
public class KernelUnloadChildTests
{
    // A child that ends takes about 1 s (Linux x64, 3 cores); the limit is 60 times that, for a slow CI machine
    private static readonly TimeSpan ChildTimeout = TimeSpan.FromSeconds(60);
    private readonly ITestOutputHelper _output;

    public KernelUnloadChildTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// The scenarios in which a loaded binary kernel (PCK, SPK, CK) is deleted, each run in the child process
    /// <c>IO.Astrodynamics.Tests.KernelUnload</c>, which loads <c>Data/SolarSystem</c>, plays the scenario and exits 0 when
    /// it held (its scenarios and their measurements in its <c>Program</c>). Before the second round of #668, SPICE failed to
    /// open such a kernel again after the unload of another kernel of its kind, and the deleted kernel stayed open in SPICE
    /// for good, KEEPER's handle for it being 0: once its logical unit was released the PCK searches of every IAU frame failed
    /// to reconnect it (#673, measured with CSPICE N0067; CI of 725ee1a and a993265). The native load and unload, and those
    /// of the native writers, now close and unload every deleted SPK, CK, binary PCK and EK first; the scenarios still run in a child process, so that a
    /// native library without that unload leaves the test process sound.
    /// </summary>
    [NotOnWindowsTheory("A loaded binary kernel cannot be deleted on Windows, where SPICE keeps it open")]
    [InlineData("UnloadKernels_OfAFolderOfTwoPcks_WhoseSecondIsDeleted_RestoresThePrecedence")]
    [InlineData("UnloadKernels_OfAPck_WhenAnotherPckWasDeleted_ClosesIt_AndKeepsThePrecedence")]
    [InlineData("UnloadKernels_OfAMetaKernelOfAPckThenATextKernel_WhenAnotherPckWasDeleted_DoesNotThrow")]
    [InlineData("UnloadKernels_OfAFolderOfTwoPcks_BothDeleted_ClosesThem")]
    [InlineData("UnloadKernels_OfAnSpk_WhenAnotherSpkWasDeleted_ClosesIt")]
    [InlineData("LoadKernels_WhenAPckWasDeletedAndNeverUnloaded_ClosesIt")]
    [InlineData("UnloadKernels_OfACk_WhenAnotherCkWasDeleted_ClosesIt")]
    [InlineData("WriteEphemeris_WhenAnSpkWasDeleted_ClosesIt")]
    [InlineData("WriteOrientation_WhenACkWasDeleted_ClosesIt")]
    [InlineData("LoadKernels_WhenAnSpkOfALoadedFolderWasDeleted_ListsTheFolderUntilItsLastFileIsDropped")]
    [InlineData("SpacecraftWriteEphemeris_ReplacingAFile_WhenAnSpkWasDeleted_NoLongerListsIt")]
    [InlineData("WriteEphemeris_WhenAnSpkHeldUnderARelativeNameWasDeleted_ThrowsAndLeavesNothingPending")]
    [InlineData("WriteOrientation_WhenACkHeldUnderARelativeNameWasDeleted_ThrowsAndLeavesNothingPending")]
    [InlineData("WriteEphemeris_ReplacingAFile_WhenAnSpkHeldUnderARelativeNameWasDeleted_ThrowsAndKeepsTheFile")]
    [InlineData("WriteOrientation_ReplacingAFile_WhenACkHeldUnderARelativeNameWasDeleted_ThrowsAndKeepsTheFile")]
    [InlineData("LoadKernels_WithoutANativeCall_KeepsListingADeletedSpkSpiceStillHolds")]
    [InlineData("LoadKernels_WhenTheTargetOfALinkedSpkWasDeleted_NoLongerListsTheLink")]
    [InlineData("SpacecraftWriteEphemeris_ReplacingALoadedFile_WhenAnSpkHeldUnderARelativeNameWasDeleted_ThrowsAndKeepsTheFile")]
    [InlineData("SpacecraftWriteEphemeris_ReplacingAFileAMetaKernelHolds_WhenAnSpkHeldUnderARelativeNameWasDeleted_ThrowsAndKeepsTheFile")]
    public void DeletedBinaryKernel_InAChildProcess(string scenario) => RunKernelUnloadChild(scenario);

    /// <summary>
    /// The calls of the kernel writers that ended the process with a C++ exception across P/Invoke (#706, exit code 134 on
    /// c533a6e): fewer than three states, states in several frames, a centre that is not a celestial body, a site whose
    /// window gives two states. Each now throws an <see cref="ArgumentException"/> before the native call and the child goes
    /// on. Run in a child process so that a library without the check ends the child, not the test host. Then the writers
    /// that replace a file loaded through <see cref="SpiceApi.LoadKernels"/>, which left it loaded, its replaced data read
    /// (the native writers) or its path listed (the managed one), and now unload it first, as
    /// <see cref="SpiceApi.UnloadKernels"/> does (#706).
    /// </summary>
    [Theory]
    [InlineData("WriteEphemeris_OfOneState_ThrowsArgumentException")]
    [InlineData("WriteEphemeris_OfTwoStates_ThrowsArgumentException")]
    [InlineData("WriteEphemeris_InTwoFrames_ThrowsArgumentException")]
    [InlineData("WriteEphemeris_AboutASpacecraft_ThrowsArgumentException")]
    [InlineData("SiteWriteEphemeris_OverAWindowOfTwoStates_ThrowsArgumentException")]
    [InlineData("WriteEphemeris_ReplacingAFileOfALoadedFolder_UnloadsIt")]
    [InlineData("WriteOrientation_ReplacingALoadedFile_UnloadsIt")]
    [InlineData("SpacecraftWriteEphemeris_ReplacingALoadedFile_UnloadsIt")]
    public void KernelWriter_InAChildProcess(string scenario) => RunKernelUnloadChild(scenario);

    /// <summary>
    /// The element conversions about a centre the native layer cannot read as a celestial body (#711): a spacecraft whose GM
    /// a text kernel gives, and a body no longer named, threw SDKException across P/Invoke and ended the process (exit code
    /// 134 on 46e6975); each now throws an <see cref="ArgumentException"/> naming the elements before the native call. Then
    /// the orientation reads SPICE cannot answer (#712): with no CK loaded and without a clock, the read threw "No orientation
    /// found" and left SPICE's error pending, so that the next native call threw it; it now throws SPICE's message and leaves
    /// nothing pending.
    /// </summary>
    [Theory]
    [InlineData("ConvertConicElementsToStateVector_AboutASpacecraftWithAGm_ThrowsArgumentException")]
    [InlineData("ConvertEquinoctialElementsToStateVector_AboutASpacecraftWithAGm_ThrowsArgumentException")]
    [InlineData("ConvertConicElementsToStateVector_AboutABodyNoLongerNamed_ThrowsArgumentException")]
    [InlineData("ReadOrientation_WithNoCkLoaded_ThrowsSpicesMessage_AndLeavesNothingPending")]
    [InlineData("ReadOrientation_WithoutAClock_ThrowsSpicesMessage")]
    public void NativeProxy_InAChildProcess(string scenario) => RunKernelUnloadChild(scenario);

    /// <summary>
    /// A loop of symbolic links given to the writers and to <see cref="SpiceApi.LoadKernels"/>: the native layer's
    /// <c>std::filesystem</c> calls threw <c>filesystem_error</c> (ELOOP) across P/Invoke, which ended the process (#706, exit
    /// code 134 on c533a6e). Each now throws an <see cref="InvalidOperationException"/> with that message.
    /// </summary>
    [NotOnWindowsTheory("Creating a symbolic link needs a privilege on Windows")]
    [InlineData("WritersAndLoadKernels_OfASymbolicLinkLoop_ThrowInvalidOperationException")]
    public void SymbolicLinkLoop_InAChildProcess(string scenario) => RunKernelUnloadChild(scenario);

    /// <summary>
    /// A meta-kernel that names its SPK relative to the working directory of its load, then a change of the working directory:
    /// the next load keeps the SPK, which still exists, readable (review of the second round of #668). Run in the child process
    /// on every platform: it changes the working directory of its process.
    /// </summary>
    [Fact]
    public void LoadKernels_AfterTheWorkingDirectoryChanged_KeepsAnSpkAMetaKernelNamesRelatively_InAChildProcess() =>
        RunKernelUnloadChild("LoadKernels_AfterTheWorkingDirectoryChanged_KeepsAnSpkAMetaKernelNamesRelatively");

    /// <summary>
    /// The load of a file that begins with the ID word of a binary kernel but is shorter than its file record (the first 700
    /// bytes of an SPK, the file of the #916 test of <see cref="Body.WriteKernelsTests"/>) is refused before CSPICE reads it,
    /// and every loaded kernel still reads (#941, decided by S. Guillet, 2026-12-08): CSPICE's load of such a file opened and
    /// closed a Fortran unit it never set, which closed the unit of another loaded kernel when the stack held it (L4's in the
    /// CI run of 2026-12-08), after which every read of that kernel failed with SPICE(DAFFRNOTFOUND) for the life of the
    /// process. Run in the child process, so that a native library without the refusal cannot break the kernels of the test
    /// process.
    /// </summary>
    [Fact]
    public void LoadKernels_OfABinaryKernelShorterThanItsFileRecord_IsRefused_AndEveryKernelStillReads_InAChildProcess() =>
        RunKernelUnloadChild("LoadKernels_OfABinaryKernelShorterThanItsFileRecord_IsRefused_AndEveryKernelStillReads");

    // Runs a scenario in the child, whose MEASURE lines are written to the test output
    private void RunKernelUnloadChild(string scenario)
    {
        string child = ChildProcess.AssemblyPath("KernelUnload", "IO.Astrodynamics.Tests.KernelUnload.dll");
        Assert.True(File.Exists(child), $"The child process {child} is missing: the build of the test project copies it.");

        var result = ChildProcess.Run(child, ChildTimeout, Path.Combine(AppContext.BaseDirectory, "Data", "SolarSystem"), scenario);

        Assert.True(result.HasValue, $"The child ({scenario}) did not end within {ChildTimeout.TotalSeconds} s.");
        foreach (var line in result.Value.Output.Split('\n').Where(x => x.StartsWith("MEASURE", StringComparison.Ordinal)))
        {
            _output.WriteLine(line.TrimEnd('\r'));
        }

        Assert.True(result.Value.ExitCode == 0,
            $"The child ({scenario}) exited {result.Value.ExitCode}. Output: {result.Value.Output} Error: {result.Value.Error}");
    }
}
