using System;
using System.IO;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// The standard output of the tool (#1043): <see cref="Console.Out"/>, except on Linux and macOS when the output is a pipe,
/// where it is a buffered writer over the file descriptor 1 that reports a reader that closed it (<c>| head</c>) by
/// <see cref="CliOutputClosedException"/>. <see cref="Console.Out"/> ignores that error (EPIPE), so that a command that
/// writes its rows as it reads them would read and drop every row after the reader left.
/// </summary>
internal static class CliStandardOutput
{
    /// <summary>The writer of the standard output of the process.</summary>
    internal static TextWriter Open()
    {
        if (OperatingSystem.IsWindows() || !Console.IsOutputRedirected)
        {
            return Console.Out;
        }

        FileStream stream;
        try
        {
            stream = new FileStream(new SafeFileHandle(1, ownsHandle: false), FileAccess.Write, bufferSize: 0);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return Console.Out;
        }

        // A file keeps Console.Out: a FileStream writes a seekable file at its own offset, which the standard error
        // redirected to the same file (2>&1) would not follow
        if (stream.CanSeek)
        {
            stream.Dispose();
            return Console.Out;
        }

        return Writer(stream);
    }

    /// <summary>The characters a pipe's writer holds before it writes them, a write to the pipe each.</summary>
    private const int BufferSize = 65536;

    /// <summary>
    /// A writer over <paramref name="stream"/>, as <see cref="Console.Out"/> writes, UTF-8 without a byte order mark and
    /// synchronized, but buffered: the command flushes it when it ends (<see cref="CliContext.Execute"/>), and so does
    /// <see cref="Program.Run"/> (a write to a pipe per line took about 10 % of the time of a day of rows at 1 s, measured
    /// for #1043). A write <paramref name="stream"/> fails with an <see cref="IOException"/> throws
    /// <see cref="CliOutputClosedException"/>, and every write after it is dropped.
    /// </summary>
    internal static TextWriter Writer(Stream stream) =>
        TextWriter.Synchronized(new StreamWriter(new ReaderClosedStream(stream), new UTF8Encoding(false), BufferSize));

    /// <summary>A stream that writes to another and reports its first failed write as a closed output.</summary>
    private sealed class ReaderClosedStream(Stream inner) : Stream
    {
        private bool _closed;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_closed)
            {
                return;
            }

            try
            {
                inner.Write(buffer);
            }
            catch (IOException e)
            {
                _closed = true;
                throw new CliOutputClosedException(e);
            }
        }

        public override void Flush()
        {
            if (_closed)
            {
                return;
            }

            try
            {
                inner.Flush();
            }
            catch (IOException e)
            {
                _closed = true;
                throw new CliOutputClosedException(e);
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
