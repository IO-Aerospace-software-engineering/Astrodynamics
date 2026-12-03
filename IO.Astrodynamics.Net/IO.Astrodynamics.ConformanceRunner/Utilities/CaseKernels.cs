using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// The kernels a case declares (<c>inputs.kernels</c>, spec.md sections 2.1 and 10), each loaded last for the case, so
/// that it takes precedence over any data of the runner's set: a file of the suite's <c>data/</c> outside the runner's
/// set is loaded on top of it for the case alone and unloaded by <see cref="Dispose"/>; a file the runner's set already
/// holds (the conformance job gives the runner the suite's <c>data/</c>, #456) is read again by SPICE, last, and stays in
/// the set.
/// </summary>
/// <remarks>
/// <para>
/// A kernel loaded last takes precedence in SPICE, so the case computes with the orientation data its golden was made
/// with: the Earth orientation it loaded last is the declared file (spec.md section 10.1). Unloading a file loaded for
/// the case restores the runner's set exactly; a file of the set read again keeps its data, only its place in SPICE's
/// order changes. The SPICE pool is process-global: this is safe because the runner runs its cases one after the other.
/// </para>
/// <para>
/// Before #456 a declared file inside the runner's set was an error, since SpiceApi does not load a file it holds
/// again (R01 of #668): the conformance job gave the runner the library's test kernels, whose Earth orientation file is
/// not the suite's.
/// </para>
/// </remarks>
public sealed class CaseKernels : IDisposable
{
    // The ID word of a DAF, the format of the binary kernels: its internal file name is at bytes 16 to 75 of its file record
    private const string DafIdWord = "DAF/";
    private const int InternalNameOffset = 16;
    private const int InternalNameLength = 60;

    private readonly List<FileInfo> _files = new();
    private readonly List<FileInfo> _loaded = new();

    /// <summary>
    /// Loads <c>&lt;suite&gt;/data/&lt;name&gt;</c> for each name, in their order, last.
    /// </summary>
    /// <param name="suitePath">Root of the conformance suite.</param>
    /// <param name="kernels">File names of <c>data/</c>; none for a case that needs no kernel.</param>
    /// <exception cref="ArgumentException">A name is not a file name of <c>data/</c>.</exception>
    /// <exception cref="InvalidOperationException">A file is missing, is a Git LFS pointer, or could not be loaded on
    /// its own; nothing stays loaded for the case.</exception>
    public CaseKernels(string suitePath, IEnumerable<string> kernels)
    {
        var files = (kernels ?? Enumerable.Empty<string>()).Select(name => DataFile(suitePath, name)).ToList();

        // Every file is checked before any is loaded
        foreach (var file in files)
        {
            SuiteDataFile.EnsureContent(file.FullName);
        }

        try
        {
            foreach (var file in files)
            {
                if (HeldByLoadedSet(file))
                {
                    // A file SPICE holds through a loaded entry (the runner's set): read again, last, in its entry, which
                    // keeps it after the case
                    SpiceApi.Instance.ReloadKernels(file);
                }
                else
                {
                    SpiceApi.Instance.LoadKernels(file);
                    _loaded.Add(file);
                }

                _files.Add(file);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The files of the case, in their order, each loaded last when it was reached.</summary>
    public IReadOnlyList<FileInfo> Files => _files;

    /// <summary>The files loaded for the case alone, which <see cref="Dispose"/> unloads.</summary>
    public IReadOnlyList<FileInfo> LoadedForTheCase => _loaded;

    /// <summary>
    /// Unloads the files loaded for the case alone, the last loaded first; the files of the runner's set stay loaded.
    /// </summary>
    public void Dispose()
    {
        for (int i = _loaded.Count - 1; i >= 0; i--)
        {
            SpiceApi.Instance.UnloadKernels(_loaded[i]);
        }

        _loaded.Clear();
        _files.Clear();
    }

    /// <summary>
    /// The name of a declared file for the log, with the internal name of a binary kernel read from the file (its DAF
    /// internal file name without its directory, spec.md section 10.1):
    /// <c>earth_latest_high_prec.bpc (internal name earth_000101_270122_261026.bpc)</c>; the name alone for a text kernel.
    /// </summary>
    /// <param name="suitePath">Root of the conformance suite.</param>
    /// <param name="name">A file name of <c>data/</c>.</param>
    /// <exception cref="ArgumentException">The name is not a file name of <c>data/</c>.</exception>
    /// <exception cref="InvalidOperationException">The file is missing or is a Git LFS pointer.</exception>
    public static string Label(string suitePath, string name)
    {
        var file = DataFile(suitePath, name);
        SuiteDataFile.EnsureContent(file.FullName);
        var internalName = DafInternalName(file.FullName);
        return internalName == null ? name : $"{name} (internal name {internalName})";
    }

    /// <summary>
    /// The DAF internal file name of a binary kernel, without its directory; null for a file that is not a DAF.
    /// </summary>
    internal static string DafInternalName(string path)
    {
        var record = new byte[InternalNameOffset + InternalNameLength];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            read = stream.ReadAtLeast(record, record.Length, throwOnEndOfStream: false);
        }

        if (read < record.Length || Encoding.ASCII.GetString(record, 0, DafIdWord.Length) != DafIdWord)
        {
            return null;
        }

        var internalName = Encoding.ASCII.GetString(record, InternalNameOffset, InternalNameLength).TrimEnd(' ', '\0');
        return internalName.Split('/', '\\').Last();
    }

    // Whether SPICE holds the file through an entry of the kernels loaded (the file itself, or a directory that holds it)
    private static bool HeldByLoadedSet(FileInfo file)
    {
        return SpiceApi.Instance.GetLoadedKernels().Any(entry => SpiceApi.IsSameOrInside(file.FullName, entry.FullName));
    }

    private static FileInfo DataFile(string suitePath, string name)
    {
        if (string.IsNullOrEmpty(name) || name != Path.GetFileName(name) || name.StartsWith('.'))
        {
            throw new ArgumentException($"The kernel '{name}' is not a file name of the suite's data/.", nameof(name));
        }

        return new FileInfo(Path.Combine(suitePath, "data", name));
    }
}
