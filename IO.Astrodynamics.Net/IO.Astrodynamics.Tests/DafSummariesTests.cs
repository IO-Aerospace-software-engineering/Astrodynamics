// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using IO.Astrodynamics.Kernels;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests;

/// <summary>
/// The internal <see cref="DafSummaries"/> (#916, D6 of #850 extended to the binary kernels, decided by S. Guillet,
/// 2026-12-07): the objects the segments of an SPK or a CK cover, read from the file record and the chain of summary
/// records of the DAF (DAF Required Reading, "The File Record" and "Summary Records"). The references are SPICE's reads of
/// the same files (each body the reader finds in <c>de440s.bsp</c> read by <c>spkezr_c</c>, a big-endian copy of an SPK
/// read by SPICE as the original), NAIF's description of <c>de440s.bsp</c>, and the layout of the DAF Required Reading
/// for the files the tests corrupt.
/// </summary>
public class DafSummariesTests
{
    private const int RecordBytes = 1024;
    private static readonly TimeSystem.Time Start = new(2024, 3, 1, 12, 0, 0, TimeScale.TDB);
    private readonly ITestOutputHelper _output;

    public DafSummariesTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    private static DafSummaries.Coverage Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, false);
        return DafSummaries.Read(stream);
    }

    // An SPK of the managed writer of 30 arcs of two states each of the body -9460: 25 summaries in record 2 (its names in
    // record 3), 5 in record 4 (names in 5), then the data
    internal static byte[] ThirtySegments(int body = -9460)
    {
        var earth = new IO.Astrodynamics.Body.CelestialBody(PlanetsAndMoons.Earth);
        var arcs = Enumerable.Range(0, 30).Select(i => new[]
        {
            new StateVector(new Vector3(7e6, i, 0.0), new Vector3(0.0, 7.5e3, 0.0), earth, Start.AddSeconds(100.0 * i), Frames.Frame.ICRF),
            new StateVector(new Vector3(7e6, i, 1e3), new Vector3(0.0, 7.5e3, 1.0), earth, Start.AddSeconds(100.0 * i + 50.0), Frames.Frame.ICRF)
        }).ToArray();
        return SpkWriter.BuildType9(body, 1, arcs);
    }

    // The offset of the first integer of summary i of the summary record r (1-based), an SPK's ND = 2 and NI = 6 (5 doubles)
    private static int BodyOffset(int record, int i) => (record - 1) * RecordBytes + 24 + 40 * i + 16;

    /// <summary>
    /// <c>de440s.bsp</c> holds the 14 segments of NAIF's description of the file (the barycentres 1 to 9, the Sun, Mercury,
    /// Venus, the Moon and the Earth), little-endian: the reader finds those 14 bodies, and SPICE reads each from the
    /// solar system barycentre at J2000 TDB.
    /// </summary>
    [Fact]
    public void Read_De440s_GivesTheBodiesSpiceReads()
    {
        using var stream = new FileStream(Path.Combine("Data", "SolarSystem", "de440s.bsp"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var coverage = DafSummaries.Read(stream);

        Assert.Equal(DafSummaries.Kind.Spk, coverage.Kind);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 199, 299, 301, 399 }, coverage.Ids.Order());
        foreach (int body in coverage.Ids)
        {
            var state = SpiceApi.Instance.ReadEphemeris(TimeSystem.Time.J2000Tdb, 0, body, Frames.Frame.ICRF, Aberration.None);
            Assert.True(double.IsFinite(state.Position.Magnitude()));
            Assert.True(coverage.CoversBody(body));
            Assert.False(coverage.CoversInstrument(body));
        }
    }

    /// <summary>
    /// Two summary records chained by their forward pointers: the bodies of both are read, those of the second record
    /// (set to -9461 in the file) included; a file cut before the second summary record keeps the summaries of the first;
    /// a forward pointer back to the first record ends the read; a summary count that no record holds, or a forward
    /// pointer that is not a record number, ends it after what was read.
    /// </summary>
    [Fact]
    public void Read_TheChainOfSummaryRecords_AndItsCuts()
    {
        var bytes = ThirtySegments();
        Assert.Equal(4.0, BinaryPrimitives.ReadDoubleLittleEndian(bytes.AsSpan(RecordBytes)));
        for (int i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(BodyOffset(4, i)), -9461);
        }

        Assert.Equal(new[] { -9461, -9460 }, Read(bytes).Ids.Order());

        // Cut after the first summary record and its names, then inside the second summary record
        Assert.Equal(new[] { -9460 }, Read(bytes[..(3 * RecordBytes)]).Ids);
        Assert.Equal(new[] { -9460 }, Read(bytes[..(3 * RecordBytes + 500)]).Ids);

        // A cycle: the second record points back to the first
        var cycle = (byte[])bytes.Clone();
        BinaryPrimitives.WriteDoubleLittleEndian(cycle.AsSpan(3 * RecordBytes), 2.0);
        Assert.Equal(new[] { -9461, -9460 }, Read(cycle).Ids.Order());
        BinaryPrimitives.WriteDoubleLittleEndian(cycle.AsSpan(RecordBytes), 2.0);
        Assert.Equal(new[] { -9460 }, Read(cycle).Ids);

        // A forward pointer that is no record number, past the end of the file, or a count above the 25 summaries of a record
        foreach (double next in new[] { 4.5, double.NaN, -1.0, 1e9 })
        {
            var cut = (byte[])bytes.Clone();
            BinaryPrimitives.WriteDoubleLittleEndian(cut.AsSpan(RecordBytes), next);
            Assert.Equal(new[] { -9460 }, Read(cut).Ids);
        }

        var count = (byte[])bytes.Clone();
        BinaryPrimitives.WriteDoubleLittleEndian(count.AsSpan(RecordBytes + 16), 26.0);
        Assert.Empty(Read(count).Ids);
        Assert.Equal(DafSummaries.Kind.Spk, Read(count).Kind);
    }

    /// <summary>
    /// A file record that cannot be read covers nothing: a file shorter than a record, an ND or NI that no summary record
    /// holds, a binary format CSPICE does not read (VAX), an ID word of another DAF (a binary PCK) or of a DAS, and a
    /// first summary record past the end of the file (a file truncated after its file record) gives an SPK of no body.
    /// A blank format word (a file older than it) is read in the order of the machine.
    /// </summary>
    [Fact]
    public void Read_AFileRecordThatCannotBeRead_CoversNothing()
    {
        var bytes = ThirtySegments();
        Assert.Equal(DafSummaries.Kind.None, Read(bytes[..1000]).Kind);
        Assert.Equal(DafSummaries.Kind.None, Read([]).Kind);
        Assert.Empty(Read(bytes[..RecordBytes]).Ids);

        foreach (var (nd, ni) in new[] { (-1, 6), (2, 0), (126, 6), (2, 251), (100, 52) })
        {
            var bad = (byte[])bytes.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(8), nd);
            BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(12), ni);
            Assert.Equal(DafSummaries.Kind.None, Read(bad).Kind);
        }

        foreach (var (word, kind) in new[]
                 {
                     ("DAF/PCK ", DafSummaries.Kind.None), ("DAS/DSK ", DafSummaries.Kind.None), ("DAF/CK  ", DafSummaries.Kind.Ck),
                     ("NAIF/DAF", DafSummaries.Kind.SpkOrCk)
                 })
        {
            var other = (byte[])bytes.Clone();
            Encoding.ASCII.GetBytes(word).CopyTo(other, 0);
            Assert.Equal(kind, Read(other).Kind);
            if (kind != DafSummaries.Kind.None)
            {
                Assert.Equal(new[] { -9460 }, Read(other).Ids);
                Assert.Equal(kind != DafSummaries.Kind.Ck, Read(other).CoversBody(-9460));
                Assert.Equal(kind != DafSummaries.Kind.Spk, Read(other).CoversInstrument(-9460));
            }
        }

        var vax = (byte[])bytes.Clone();
        Encoding.ASCII.GetBytes("VAX-GFLT").CopyTo(vax, 88);
        Assert.Equal(DafSummaries.Kind.None, Read(vax).Kind);

        var blank = (byte[])bytes.Clone();
        Encoding.ASCII.GetBytes("        ").CopyTo(blank, 88);
        Assert.Equal(new[] { -9460 }, Read(blank).Ids);
    }

    /// <summary>
    /// The big-endian copy of an SPK (<c>BIG-IEEE</c>, every integer and double of its file record, summary records and
    /// data swapped, as a big-endian machine writes it) covers the same body; SPICE, which translates a big-endian DAF at
    /// run time, reads from it the state it reads from the original, bit for bit.
    /// </summary>
    [Fact]
    public void Read_ABigEndianSpk_CoversTheBodySpiceReadsFromIt()
    {
        var little = ThirtySegments(-9462);
        var big = ToBigEndian(little);
        Assert.Equal("BIG-IEEE", Encoding.ASCII.GetString(big, 88, 8));
        Assert.Equal(DafSummaries.Kind.Spk, Read(big).Kind);
        Assert.Equal(new[] { -9462 }, Read(big).Ids);

        var directory = Directory.CreateTempSubdirectory("daf-big-endian-");
        try
        {
            var bigFile = new FileInfo(Path.Combine(directory.FullName, "big.bsp"));
            var littleFile = new FileInfo(Path.Combine(directory.FullName, "little.bsp"));
            File.WriteAllBytes(bigFile.FullName, big);
            File.WriteAllBytes(littleFile.FullName, little);
            var epoch = Start.AddSeconds(1425.0);
            StateVector fromLittle;
            SpiceApi.Instance.LoadKernels(littleFile);
            try
            {
                fromLittle = SpiceApi.Instance.ReadEphemeris(epoch, 399, -9462, Frames.Frame.ICRF, Aberration.None);
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(littleFile);
            }

            SpiceApi.Instance.LoadKernels(bigFile);
            try
            {
                var fromBig = SpiceApi.Instance.ReadEphemeris(epoch, 399, -9462, Frames.Frame.ICRF, Aberration.None);
                Assert.Equal(fromLittle.Position, fromBig.Position);
                Assert.Equal(fromLittle.Velocity, fromBig.Velocity);
            }
            finally
            {
                SpiceApi.Instance.UnloadKernels(bigFile);
            }
        }
        finally
        {
            directory.Delete(true);
        }
    }

    /// <summary>
    /// The big-endian form of a little-endian DAF without comment records: the integers of the file record, then, along the
    /// chain of summary records, their control words and summaries, the records after each summary record (its names)
    /// left as they are, then every double of the other records (the data).
    /// </summary>
    internal static byte[] ToBigEndian(byte[] little)
    {
        var big = (byte[])little.Clone();
        void SwapInt(int offset) => BinaryPrimitives.WriteInt32BigEndian(big.AsSpan(offset), BinaryPrimitives.ReadInt32LittleEndian(little.AsSpan(offset)));
        void SwapDouble(int offset) => BinaryPrimitives.WriteDoubleBigEndian(big.AsSpan(offset), BinaryPrimitives.ReadDoubleLittleEndian(little.AsSpan(offset)));
        foreach (int offset in new[] { 8, 12, 76, 80, 84 })
        {
            SwapInt(offset);
        }

        Encoding.ASCII.GetBytes("BIG-IEEE").CopyTo(big, 88);
        int nd = BinaryPrimitives.ReadInt32LittleEndian(little.AsSpan(8));
        int ni = BinaryPrimitives.ReadInt32LittleEndian(little.AsSpan(12));
        int size = nd + (ni + 1) / 2;
        var skipped = new HashSet<int> { 1 };
        int record = BinaryPrimitives.ReadInt32LittleEndian(little.AsSpan(76));
        while (record != 0)
        {
            int o = (record - 1) * RecordBytes;
            skipped.Add(record);
            skipped.Add(record + 1);
            int count = (int)BinaryPrimitives.ReadDoubleLittleEndian(little.AsSpan(o + 16));
            int next = (int)BinaryPrimitives.ReadDoubleLittleEndian(little.AsSpan(o));
            for (int w = 0; w < 3; w++)
            {
                SwapDouble(o + 8 * w);
            }

            for (int i = 0; i < count; i++)
            {
                int s = o + 24 + 8 * size * i;
                for (int d = 0; d < nd; d++)
                {
                    SwapDouble(s + 8 * d);
                }

                for (int k = 0; k < ni; k++)
                {
                    SwapInt(s + 8 * nd + 4 * k);
                }
            }

            record = next;
        }

        for (int r = 1; r <= little.Length / RecordBytes; r++)
        {
            if (!skipped.Contains(r))
            {
                for (int w = 0; w < RecordBytes / 8; w++)
                {
                    SwapDouble((r - 1) * RecordBytes + 8 * w);
                }
            }
        }

        return big;
    }

    /// <summary>
    /// The cost of the read of a directory (#916), measured, no threshold: 200 SPKs of 30 segments and 200 text kernels,
    /// read by <see cref="DirectoryTextKernels.ReadKernels"/>, with the summaries of the SPKs, and by
    /// <see cref="DirectoryTextKernels.Read"/>, the text kernels alone (the read of #873), best of five.
    /// </summary>
    [Fact]
    public void ReadKernels_OfADirectoryOfManyKernels_IsMeasured()
    {
        var directory = Directory.CreateTempSubdirectory("daf-many-");
        try
        {
            var spk = ThirtySegments(-9463);
            for (int i = 0; i < 200; i++)
            {
                File.WriteAllBytes(Path.Combine(directory.FullName, $"s{i:D3}.bsp"), spk);
                File.WriteAllText(Path.Combine(directory.FullName, $"t{i:D3}.tf"),
                    $"KPL/FK\n\\begindata\nFRAME_T{i} = {-9000000 - i}\nFRAME_{-9000000 - i}_NAME = 'T{i}'\n\\begintext\n");
            }

            double Best(Func<int> read)
            {
                double best = double.MaxValue;
                for (int run = 0; run < 5; run++)
                {
                    var watch = Stopwatch.StartNew();
                    read();
                    best = System.Math.Min(best, watch.Elapsed.TotalMilliseconds);
                }

                return best;
            }

            var kernels = DirectoryTextKernels.ReadKernels(directory, []);
            Assert.Equal(400, kernels.Count);
            Assert.Equal(200, kernels.Count(x => x.Segments?.CoversBody(-9463) == true));
            double withBinary = Best(() => DirectoryTextKernels.ReadKernels(directory, []).Count);
            double textOnly = Best(() => DirectoryTextKernels.Read(directory, []).Count);
            _output.WriteLine($"MEASURE #916 ReadKernels of 200 SPKs and 200 text kernels: {withBinary:F1} ms; Read of the text kernels alone: {textOnly:F1} ms");
        }
        finally
        {
            directory.Delete(true);
        }
    }
}
