// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// Checks, once per test process, that the native library of the output directory (<c>resources/</c>) exists and exports
/// every entry point the P/Invoke declarations of <see cref="SpiceApi"/> name (#772).
/// </summary>
/// <remarks>
/// The native libraries are not committed: <c>build-native</c> builds them in CI and CD, and a contributor builds the one
/// of their platform before the first test run (CONTRIBUTING.md, "Building the native library"). Without it, or with a
/// library older than <see cref="SpiceApi"/>, the tests would fail with <see cref="DllNotFoundException"/> or
/// <see cref="EntryPointNotFoundException"/> wherever they first reach SPICE. The check runs once per test process:
/// <c>NativeLibraryCheckTests</c> states its message, which names the build commands, in each test project that compiles
/// this file (IO.Astrodynamics.Tests, IO.Astrodynamics.CLI.Tests, IO.Astrodynamics.ConformanceRunner.Tests), and
/// <see cref="EnsureCurrent"/> throws it in every test class that loads the shared kernels through
/// <see cref="TestKernels.EnsureSolarSystem"/>; the other tests that reach SPICE still fail with the runtime's
/// exception.
/// </remarks>
internal static class NativeLibraryCheck
{
    /// <summary>The commands that build the native library and copy it where the tests load it, from the repository root.</summary>
    internal static readonly string BuildCommands =
        "From the repository root: cmake -B build -DCMAKE_BUILD_TYPE=Release, then cmake --build build --config Release --target IO.Astrodynamics, " +
        "then copy build/IO.Astrodynamics/libIO.Astrodynamics.so (Linux), build/IO.Astrodynamics/Release/IO.Astrodynamics.dll (Windows) " +
        "or build/IO.Astrodynamics/libIO.Astrodynamics.dylib (macOS, after the SOFA library: see CONTRIBUTING.md) " +
        "into IO.Astrodynamics.Net/IO.Astrodynamics/resources/ and build the tests again.";

    // Computed once: null when the library is current, the message otherwise
    private static readonly Lazy<string> Problem = new(() => Inspect(LibraryPath, DeclaredEntryPoints()));

    /// <summary>The native library <see cref="SpiceApi"/> loads, in the <c>resources/</c> of the output directory.</summary>
    internal static string LibraryPath => Path.Combine(AppContext.BaseDirectory, "resources", LibraryFileName);

    /// <summary>The file name of the native library on this platform.</summary>
    internal static string LibraryFileName =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "IO.Astrodynamics.dll"
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "libIO.Astrodynamics.dylib"
        : "libIO.Astrodynamics.so";

    /// <summary>Null when the native library is current, otherwise why it is not and how to build it.</summary>
    internal static string ProblemMessage => Problem.Value;

    /// <summary>Throws <see cref="InvalidOperationException"/> naming the build commands when the native library is missing or stale.</summary>
    internal static void EnsureCurrent()
    {
        if (Problem.Value != null)
        {
            throw new InvalidOperationException(Problem.Value);
        }
    }

    /// <summary>
    /// The entry points of the native library that the P/Invoke declarations of <see cref="SpiceApi"/> name, and those of
    /// the test assembly that compiles this file (the CSPICE references of IO.Astrodynamics.Tests, <c>CspiceDirect</c>).
    /// </summary>
    internal static IReadOnlyList<string> DeclaredEntryPoints() =>
        typeof(SpiceApi).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Concat(typeof(NativeLibraryCheck).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)))
            .Select(m => (Method: m, Import: m.GetCustomAttribute<DllImportAttribute>()))
            .Where(p => p.Import != null && p.Import.Value == "IO.Astrodynamics")
            .Select(p => p.Import.EntryPoint ?? p.Method.Name)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(e => e, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Null when <paramref name="libraryPath"/> loads and exports every entry point, otherwise the message.</summary>
    internal static string Inspect(string libraryPath, IEnumerable<string> entryPoints)
    {
        if (!File.Exists(libraryPath))
        {
            return $"The native library {libraryPath} is missing: the native libraries are not committed (#772). {BuildCommands}";
        }

        if (!NativeLibrary.TryLoad(libraryPath, out var handle))
        {
            return $"The native library {libraryPath} cannot be loaded on this platform. {BuildCommands}";
        }

        try
        {
            var missing = entryPoints.Where(e => !NativeLibrary.TryGetExport(handle, e, out _)).ToArray();
            return missing.Length == 0
                ? null
                : $"The native library {libraryPath} is older than the P/Invoke declarations of SpiceApi: it does not export " +
                  $"{string.Join(", ", missing)}. Build it again. {BuildCommands}";
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }
}
