// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The text kernels a load of a directory reads (#873, D6 of #850 extended, decided by S. Guillet, 2026-12-05): the files
/// that <see cref="SpiceApi.LoadKernels(System.IO.FileSystemInfo)"/> of the directory hands to SPICE
/// (<see cref="SpiceApi.KernelFiles"/>: every file of the directory and of its subdirectories, symbolic links followed,
/// that holds at least one byte and is a kernel by <see cref="SpiceApi.IsKernelFile(string)"/>), but the binary kernels,
/// recognised by their ID word (<see cref="SpiceApi.HasBinaryIdWord"/>: <c>DAF/</c>, <c>DAS/</c>, <c>NAIF/DAF</c>,
/// <c>NAIF/DAS</c>) whatever their extension, of which only the first bytes are read by <see cref="Read"/>. Every other
/// file of the walk is read as a text kernel, with its <c>KPL/</c> header or, without it, a <c>\begindata</c> marker, as
/// SPICE reads one. <see cref="ReadKernels"/> reads, in the same walk, the summaries of the SPKs and CKs among the binary
/// kernels (<see cref="DafSummaries"/>, #916).
/// </summary>
/// <remarks>
/// A file that cannot be read (its rights, a lock, a file removed meanwhile) defines nothing: the check that reads them
/// does not throw for a file a load of the directory would reject. A missing directory reads nothing. A NUL byte is read as
/// any other character. A directory reached twice, through a symbolic link or a cycle of them, is read once; the walk of
/// <see cref="SpiceApi.LoadKernels(System.IO.FileSystemInfo)"/> follows a cycle and hands SPICE its files again under
/// longer paths until the system no longer resolves them. A meta-kernel of the tree is read as a text kernel; the files
/// its <c>KERNELS_TO_LOAD</c> names are not followed.
/// </remarks>
internal static class DirectoryTextKernels
{
    // The length of the ID word of a binary kernel, its first 8 bytes
    private const int IdWordLength = 8;

    // The levels of symbolic links resolved for one path, as the ELOOP limit of the system (40 on Linux)
    private const int MaximumLinkLevels = 40;

    /// <summary>
    /// The path and the text of each text kernel of <paramref name="directory"/> and its subdirectories, but the files of
    /// <paramref name="except"/> (compared by the path their links resolve to), in ordinal order of their paths.
    /// </summary>
    internal static IReadOnlyList<(string Path, string Text)> Read(DirectoryInfo directory, IEnumerable<FileInfo> except) =>
        Walk(directory, except, binary: false).Select(x => (x.Path, x.Text)).ToArray();

    /// <summary>
    /// A kernel a load of a directory reads: a text kernel and its text, or an SPK or a CK and what its segments cover
    /// (<see cref="DafSummaries"/>), the other of the two null.
    /// </summary>
    internal sealed record Kernel(string Path, string Text, DafSummaries.Coverage Segments);

    /// <summary>
    /// The text kernels of <see cref="Read"/>, and the SPKs and CKs of <paramref name="directory"/> and its
    /// subdirectories with what their segments cover (#916), but the files of <paramref name="except"/>, in ordinal order
    /// of their paths. A binary kernel that is not an SPK or a CK (a binary PCK, a DAS), or whose file record cannot be
    /// read, is left out.
    /// </summary>
    internal static IReadOnlyList<Kernel> ReadKernels(DirectoryInfo directory, IEnumerable<FileInfo> except) =>
        Walk(directory, except, binary: true);

    private static IReadOnlyList<Kernel> Walk(DirectoryInfo directory, IEnumerable<FileInfo> except, bool binary)
    {
        var excluded = except.Select(x => RealPath(x.FullName)).Where(x => x != null).ToHashSet(PathComparer);
        var files = new SortedDictionary<string, Kernel>(StringComparer.Ordinal);
        var directories = new HashSet<string>(PathComparer);
        Walk(directory.FullName, directories, files, excluded, binary);
        return files.Values.ToArray();
    }

    // The paths of the file system compared as it compares them: case-insensitive on Windows and macOS (by default)
    private static StringComparer PathComparer => OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static void Walk(string directory, HashSet<string> directories, SortedDictionary<string, Kernel> files, HashSet<string> excluded, bool binary)
    {
        string real = RealPath(directory);
        if (real == null || !Directory.Exists(directory) || !directories.Add(real))
        {
            return;
        }

        string[] entries;
        try
        {
            entries = Directory.GetFileSystemEntries(directory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (var entry in entries)
        {
            // A link is followed, as SpiceApi.KernelFiles follows it
            if (Directory.Exists(entry))
            {
                Walk(entry, directories, files, excluded, binary);
            }
            else if (File.Exists(entry))
            {
                string realFile = RealPath(entry);
                if (realFile == null || excluded.Contains(realFile) || files.ContainsKey(entry))
                {
                    continue;
                }

                var kernel = ReadKernel(entry, binary);
                if (kernel != null)
                {
                    files[entry] = kernel;
                }
            }
        }
    }

    // A text kernel and its text; with binary, an SPK or a CK and its coverage; or null: another binary kernel, or any
    // binary kernel without binary, of which only the ID word is read, a file that is not a kernel (no KPL/ and no
    // \begindata, scanned as SpiceApi.LoadKernels scans it), an empty one or one that cannot be read
    private static Kernel ReadKernel(string path, bool binary)
    {
        try
        {
            if (!SpiceApi.HasContent(path))
            {
                return null;
            }

            // Shared for writing: CSPICE opens a binary kernel it loads read-write on Windows
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[IdWordLength];
            int read = stream.ReadAtLeast(head, head.Length, false);
            if (SpiceApi.HasBinaryIdWord(head[..read]))
            {
                var segments = binary ? DafSummaries.Read(stream) : DafSummaries.Coverage.None;
                return segments.Kind == DafSummaries.Kind.None ? null : new Kernel(path, null, segments);
            }

            stream.Position = 0;
            if (!SpiceApi.IsKernelFile(stream))
            {
                return null;
            }

            stream.Position = 0;
            using var reader = new StreamReader(stream, new UTF8Encoding(false), false);
            return new Kernel(path, reader.ReadToEnd(), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The path <paramref name="path"/> with every symbolic link of its components resolved, as <c>realpath(3)</c>, the
    /// components that do not exist kept as they are; null for more levels of links than the system resolves (a cycle).
    /// </summary>
    internal static string RealPath(string path) => RealPath(Path.GetFullPath(path), 0);

    private static string RealPath(string path, int levels)
    {
        string root = Path.GetPathRoot(path) ?? string.Empty;
        string current = root;
        foreach (var part in path[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(current, part);
            FileSystemInfo link;
            try
            {
                var info = new FileInfo(next);
                link = info.LinkTarget == null ? null : info;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                link = null;
            }

            if (link != null)
            {
                if (++levels > MaximumLinkLevels)
                {
                    return null;
                }

                // The target of the link, relative to the directory of the link, its own links resolved in turn
                string target = Path.GetFullPath(link.LinkTarget!, current);
                next = RealPath(target, levels);
                if (next == null)
                {
                    return null;
                }
            }

            current = next;
        }

        return current;
    }
}
