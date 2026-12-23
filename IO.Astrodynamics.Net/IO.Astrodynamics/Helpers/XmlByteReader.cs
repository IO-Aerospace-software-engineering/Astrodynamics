// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Xml;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The characters of an XML document given as bytes, decoded as the reader of .NET decodes them: the encoding of the byte
/// order mark, of the first character or of the XML declaration, UTF-8 without any, an invalid byte an
/// <see cref="XmlException"/> at its line and position, once the characters before it are read.
/// </summary>
internal sealed class XmlByteReader : TextReader
{
    private const int BufferSize = 16384;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly Decoder _decoder;
    private readonly byte[] _bytes = new byte[BufferSize];
    private readonly char[] _chars;
    private ReadOnlyMemory<byte> _head;
    private int _position;
    private int _count;
    private bool _end;
    private bool _started;

    // The line and column of the next character to decode, for the error of an invalid byte
    private int _line = 1;
    private int _column = 1;
    private bool _afterCarriageReturn;
    private XmlException? _error;

    /// <param name="stream">The document, read from its current position.</param>
    /// <param name="leaveOpen">Whether the stream stays open when this reader is disposed.</param>
    /// <exception cref="XmlException">The XML declaration is malformed, or names an encoding the bytes are not in or .NET
    /// does not know.</exception>
    internal XmlByteReader(Stream stream, bool leaveOpen = false)
    {
        _stream = stream;
        _leaveOpen = leaveOpen;
        try
        {
            var encoding = ReadEncoding();
            _decoder = encoding.GetDecoder();
            _chars = new char[encoding.GetMaxCharCount(BufferSize)];
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public override int Read(char[] buffer, int index, int count) => Read(buffer.AsSpan(index, count));

    /// <inheritdoc/>
    public override int Read(Span<char> buffer)
    {
        int total = 0;
        while (total < buffer.Length && (_position < _count || Fill()))
        {
            int length = System.Math.Min(_count - _position, buffer.Length - total);
            _chars.AsSpan(_position, length).CopyTo(buffer[total..]);
            _position += length;
            total += length;
        }

        return total == 0 && _error != null && buffer.Length > 0 ? throw _error : total;
    }

    /// <inheritdoc/>
    public override int Read()
    {
        Span<char> one = stackalloc char[1];
        return Read(one) == 0 ? -1 : one[0];
    }

    /// <inheritdoc/>
    public override int Peek() => _position < _count || Fill() ? _chars[_position] : -1;

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && !_leaveOpen)
        {
            _stream.Dispose();
        }

        base.Dispose(disposing);
    }

    // Decodes the next bytes; false at the end of the document, where the reader of .NET drops an unfinished character, or at
    // an invalid byte
    private bool Fill()
    {
        _position = _count = 0;
        while (_count == 0 && !_end && _error == null)
        {
            var bytes = NextBytes();
            _end = bytes.IsEmpty;
            try
            {
                _count = _decoder.GetChars(bytes, _chars, false);
            }
            catch (DecoderFallbackException ex)
            {
                _count = DecodeUntilInvalid(bytes);
                Advance(_chars.AsSpan(0, _count));
                _error = new XmlException("Invalid character in the given encoding.", ex, _line, _column);
                break;
            }

            Advance(_chars.AsSpan(0, _count));
        }

        if (!_started && _count > 0)
        {
            _started = true;
            if (_chars[0] == '\uFEFF')
            {
                _position = 1;
                _column--;
            }
        }

        return _position < _count || (_count > 0 && Fill());
    }

    private ReadOnlySpan<byte> NextBytes()
    {
        if (_head.IsEmpty)
        {
            return _bytes.AsSpan(0, _stream.Read(_bytes));
        }

        var head = _head[..System.Math.Min(_head.Length, BufferSize)];
        _head = _head[head.Length..];
        return head.Span;
    }

    // The characters before the invalid byte, one byte at a time, as the reader of .NET
    private int DecodeUntilInvalid(ReadOnlySpan<byte> bytes)
    {
        int count = 0;
        try
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                count += _decoder.GetChars(bytes.Slice(i, 1), _chars.AsSpan(count), false);
            }
        }
        catch (DecoderFallbackException)
        {
            // The invalid byte
        }

        return count;
    }

    // The lines end with \n, \r or \r\n
    private void Advance(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return;
        }

        int last = text.LastIndexOfAny('\n', '\r');
        if (last < 0)
        {
            _column += text.Length;
        }
        else
        {
            _line += text.Count('\n') + text.Count('\r') - text.Count("\r\n");
            if (_afterCarriageReturn && text[0] == '\n')
            {
                _line--;
            }

            _column = text.Length - last;
        }

        _afterCarriageReturn = text[^1] == '\r';
    }

    // The encoding the reader of .NET takes, asked of it on the XML declaration, or on an element in the encoding of the
    // first bytes when the document has none
    private Encoding ReadEncoding()
    {
        var head = new byte[64];
        head = head[.._stream.ReadAtLeast(head, head.Length, false)];
        var (width, low, hasMark) = Unit(head);
        var recorder = new Recorder(head, _stream);
        Stream sample = recorder;
        if (!StartsWithDeclaration(head.AsSpan(hasMark ? width == 1 ? 3 : width : 0), width, low))
        {
            var element = new MemoryStream();
            element.Write(head, 0, hasMark ? width == 1 ? 3 : width : 0);
            foreach (char c in "<a/>")
            {
                for (int i = 0; i < width; i++)
                {
                    element.WriteByte(i == low ? (byte)c : (byte)0);
                }
            }

            element.Position = 0;
            sample = element;
        }

        using var reader = new XmlTextReader(sample) { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        reader.Read();
        _head = recorder.Bytes;
        var encoding = reader.Encoding ?? Encoding.UTF8;

        // The encodings of XML refuse an invalid byte, those of a declaration replace it if .NET does
        return encoding.WebName switch
        {
            "utf-8" => new UTF8Encoding(false, true),
            "utf-16" => new UnicodeEncoding(false, false, true),
            "utf-16BE" => new UnicodeEncoding(true, false, true),
            _ => encoding
        };
    }

    // The bytes of a character, the index of the one that holds an ASCII character, and whether the document starts with a
    // byte order mark: the first bytes the reader of .NET knows
    private static (int Width, int Low, bool HasMark) Unit(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 4)
        {
            switch (BinaryPrimitives.ReadUInt32BigEndian(head))
            {
                case 0x0000FEFF: return (4, 3, true);
                case 0x0000FFFE: return (4, 2, true);
                case 0xFEFF0000: return (4, 1, true);
                case 0xFFFE0000: return (4, 0, true);
                case 0x0000003C: return (4, 3, false);
                case 0x00003C00: return (4, 2, false);
                case 0x003C0000: return (4, 1, false);
                case 0x3C000000: return (4, 0, false);
            }
        }

        if (head.Length >= 2)
        {
            switch (BinaryPrimitives.ReadUInt16BigEndian(head))
            {
                case 0xFEFF: return (2, 1, true);
                case 0xFFFE: return (2, 0, true);
                case 0x003C: return (2, 1, false);
                case 0x3C00: return (2, 0, false);
            }
        }

        return (1, 0, head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]));
    }

    private static bool StartsWithDeclaration(ReadOnlySpan<byte> head, int width, int low)
    {
        const string declaration = "<?xml";
        if (head.Length < (declaration.Length + 1) * width)
        {
            return false;
        }

        for (int i = 0; i < declaration.Length; i++)
        {
            if (head[i * width + low] != declaration[i])
            {
                return false;
            }
        }

        return head[declaration.Length * width + low] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r';
    }

    /// <summary>The document from its start, the bytes read from it kept to be read again.</summary>
    private sealed class Recorder(byte[] head, Stream stream) : Stream
    {
        private readonly MemoryStream _bytes = new();
        private int _headPosition;

        /// <summary>The bytes read so far, the head at least.</summary>
        internal ReadOnlyMemory<byte> Bytes
        {
            get
            {
                _bytes.Write(head, _headPosition, head.Length - _headPosition);
                _headPosition = head.Length;
                return _bytes.GetBuffer().AsMemory(0, (int)_bytes.Length);
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = System.Math.Min(count, head.Length - _headPosition);
            if (read > 0)
            {
                Array.Copy(head, _headPosition, buffer, offset, read);
                _headPosition += read;
            }
            else
            {
                read = stream.Read(buffer, offset, count);
            }

            _bytes.Write(buffer, offset, read);
            return read;
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
