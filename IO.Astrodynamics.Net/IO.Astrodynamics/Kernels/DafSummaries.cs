// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The objects the segments of an SPK or a CK cover, read from the summaries of the DAF (#916, D6 of #850 extended to the
/// binary kernels, decided by S. Guillet, 2026-12-07): the first integer component of each summary, the body of an SPK
/// segment, the instrument (the CK frame id) of a CK segment (DAF Required Reading, "The File Record" and "Summary
/// Records"; SPK and CK Required Reading, "Segment Summaries"). <see cref="Body.Spacecraft.Spacecraft.WriteKernels"/>
/// refuses a directory that holds an SPK or a CK of its ids other than its own.
/// </summary>
/// <remarks>
/// <para>
/// Read in managed code from the file record and the chain of summary records, not through SPICE: no kernel is loaded or
/// opened by CSPICE, whose DAF table holds a limited number of files and which keeps a handle, a lock on Windows and an
/// error state for a file it fails to open; the check stays a read of the directory, as the text kernels are read
/// (<see cref="DirectoryTextKernels"/>), and only the file record and the summary records are read, whatever the size of
/// the data.
/// </para>
/// <para>
/// The binary format of the file record (<c>LTL-IEEE</c> or <c>BIG-IEEE</c>) gives the byte order of the integers and the
/// doubles, so a big-endian DAF, which CSPICE reads on a little-endian machine by its run-time translation, is read too; a
/// blank format (a file older than the format word) is read in the order of the machine, as CSPICE reads it; any other
/// format (<c>VAX-GFLT</c>, <c>VAX-DFLT</c>), which CSPICE does not read, covers nothing. A file whose file record cannot
/// be read (shorter than a record, ND or NI outside a summary record) covers nothing, as a load of the directory would
/// fail on it; a chain of summary records cut short (a record past the end of the file, a count of summaries or a record
/// number that no DAF holds, a record already read) ends the read, the summaries read before it kept: SPICE reads the
/// summaries of a file as it searches its segments, and those it can read cover their objects.
/// </para>
/// </remarks>
internal static class DafSummaries
{
    // The length of a DAF record, of its double precision words, and the doubles of a summary record (NAIF, DAF Required
    // Reading): its control words (next, previous, count) and 125 words of summaries
    private const int RecordBytes = 1024;
    private const int RecordWords = RecordBytes / 8;
    private const int SummaryWords = RecordWords - 3;

    /// <summary>The kind of a DAF from its ID word.</summary>
    internal enum Kind
    {
        /// <summary>Not an SPK or a CK: another DAF (a binary PCK), a DAS, a file of another format.</summary>
        None,

        /// <summary>An SPK (<c>DAF/SPK</c>): the first integer of a summary is the body.</summary>
        Spk,

        /// <summary>A CK (<c>DAF/CK</c>): the first integer of a summary is the instrument, the CK frame id.</summary>
        Ck,

        /// <summary>
        /// A DAF of the oldest ID word (<c>NAIF/DAF</c>), which SPICE loads as an SPK or a CK from its segments
        /// (<c>GETFAT --&gt; ZZCKSPK</c>): the library does not tell which, so it reads it as both.
        /// </summary>
        SpkOrCk
    }

    /// <summary>The kind of a DAF and the first integer of each of its summaries.</summary>
    internal sealed record Coverage(Kind Kind, IReadOnlySet<int> Ids)
    {
        /// <summary>No SPK or CK, or none that can be read.</summary>
        internal static readonly Coverage None = new(Kind.None, new HashSet<int>());

        /// <summary>Whether its segments are of the body <paramref name="body"/>, as an SPK.</summary>
        internal bool CoversBody(int body) => Kind is Kind.Spk or Kind.SpkOrCk && Ids.Contains(body);

        /// <summary>Whether its segments are of the instrument <paramref name="instrument"/>, as a CK.</summary>
        internal bool CoversInstrument(int instrument) => Kind is Kind.Ck or Kind.SpkOrCk && Ids.Contains(instrument);
    }

    /// <summary>
    /// The coverage of the file read by <paramref name="stream"/>, which must be seekable, from its start; nothing for a
    /// file that is not an SPK or a CK, or whose file record cannot be read.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    internal static Coverage Read(Stream stream)
    {
        var record = new byte[RecordBytes];
        stream.Position = 0;
        if (stream.ReadAtLeast(record, RecordBytes, false) < RecordBytes)
        {
            return Coverage.None;
        }

        string idWord = Encoding.ASCII.GetString(record, 0, 8);
        var kind = idWord switch
        {
            "DAF/SPK " => Kind.Spk,
            "DAF/CK  " => Kind.Ck,
            "NAIF/DAF" => Kind.SpkOrCk,
            _ => Kind.None
        };
        if (kind == Kind.None)
        {
            return Coverage.None;
        }

        bool? littleEndian = Encoding.ASCII.GetString(record, 88, 8) switch
        {
            "LTL-IEEE" => true,
            "BIG-IEEE" => false,
            var format when format.Trim(' ', '\0').Length == 0 => BitConverter.IsLittleEndian,
            _ => null
        };
        if (littleEndian is not { } little)
        {
            return Coverage.None;
        }

        int nd = ReadInt(record, 8, little);
        int ni = ReadInt(record, 12, little);
        int forward = ReadInt(record, 76, little);
        // ND doubles and NI integers, two to a double: a summary of 1 to 125 words with at least one integer
        int summarySize = nd + (ni + 1) / 2;
        if (nd < 0 || ni < 1 || nd > SummaryWords || ni > 2 * SummaryWords || summarySize > SummaryWords)
        {
            return Coverage.None;
        }

        long records = stream.Length / RecordBytes;
        var ids = new HashSet<int>();
        var read = new HashSet<long>();
        long next = forward;
        while (next >= 2 && next <= records && read.Add(next))
        {
            stream.Position = (next - 1) * RecordBytes;
            if (stream.ReadAtLeast(record, RecordBytes, false) < RecordBytes)
            {
                break;
            }

            double nextRecord = ReadDouble(record, 0, little);
            double count = ReadDouble(record, 16, little);
            if (!IsWhole(count) || count < 0 || count > SummaryWords / summarySize)
            {
                break;
            }

            for (int i = 0; i < (int)count; i++)
            {
                // The integers follow the ND doubles of the summary, in the byte order of the file
                ids.Add(ReadInt(record, 24 + 8 * (i * summarySize + nd), little));
            }

            if (!IsWhole(nextRecord) || nextRecord < 0 || nextRecord > records)
            {
                break;
            }

            next = (long)nextRecord;
        }

        return new Coverage(kind, ids);
    }

    private static bool IsWhole(double value) => double.IsFinite(value) && System.Math.Floor(value) == value;

    private static int ReadInt(byte[] bytes, int offset, bool littleEndian) => littleEndian
        ? BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4))
        : BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4));

    private static double ReadDouble(byte[] bytes, int offset, bool littleEndian) => littleEndian
        ? BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(offset, 8))
        : BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(offset, 8));
}
