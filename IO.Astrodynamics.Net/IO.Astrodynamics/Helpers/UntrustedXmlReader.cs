// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Text;
using System.Xml;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The refusal of a document whatever the checks asked: a document type declaration, elements nested deeper than
/// <see cref="UntrustedXml.MaximumDepth"/>, or an element or an attribute in a namespace whose name is longer than
/// <see cref="UntrustedXml.MaximumNamespaceLength"/>. A malformed document is a plain <see cref="XmlException"/>.
/// </summary>
internal sealed class XmlRefusedException(string message, Exception? innerException, int lineNumber, int linePosition)
    : XmlException(message, innerException, lineNumber, linePosition);

/// <summary>
/// The reader of a caller's document: that of .NET, whose <see cref="Read"/> refuses what <see cref="UntrustedXml"/> refuses
/// and shortens the message of a malformed document. It closes the document.
/// </summary>
internal class UntrustedXmlReader : XmlReader, IXmlLineInfo
{
    // The message of .NET for a document type declaration, which only its text tells from another malformed document
    private static readonly Lazy<string> DtdMessage = new(() =>
    {
        try
        {
            using var reader = Create(new StringReader("<!DOCTYPE a><a/>"), UntrustedXml.Settings());
            reader.MoveToContent();
        }
        catch (XmlException ex)
        {
            return ex.Message;
        }

        throw new InvalidOperationException("The XML reader accepted a document type declaration.");
    });

    private readonly XmlReader _reader;

    /// <param name="document">The document, at its start.</param>
    /// <param name="settings">Those of <see cref="UntrustedXml.Settings"/>, with a schema or not.</param>
    internal UntrustedXmlReader(TextReader document, XmlReaderSettings settings)
    {
        // The reader of .NET reads the start of the document when it is created
        try
        {
            _reader = Create(document, settings);
        }
        catch (XmlException ex) when (ex.Message.Length > UntrustedXml.MaximumMessageLength)
        {
            document.Dispose();
            throw Shorten(ex);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    /// <exception cref="XmlRefusedException">A document type declaration, an element deeper than
    /// <see cref="UntrustedXml.MaximumDepth"/>, or a namespace longer than <see cref="UntrustedXml.MaximumNamespaceLength"/>.</exception>
    /// <exception cref="XmlException">A malformed document.</exception>
    public override bool Read()
    {
        try
        {
            if (!_reader.Read())
            {
                return false;
            }
        }
        catch (XmlException ex) when (ex.LineNumber == 0 && ex.Message == DtdMessage.Value)
        {
            throw new XmlRefusedException("The document holds a document type declaration (DTD), which is not accepted.", ex, 0, 0);
        }
        catch (XmlException ex) when (ex.Message.Length > UntrustedXml.MaximumMessageLength)
        {
            throw Shorten(ex);
        }

        CheckElement();
        return true;
    }

    // The validation and the tree hash the name of a namespace each time an element or an attribute changes of namespace, so
    // a long name costs its length times their number
    private void CheckElement()
    {
        if (_reader.NodeType != XmlNodeType.Element)
        {
            return;
        }

        if (_reader.Depth >= UntrustedXml.MaximumDepth)
        {
            throw Refused($"nests more than {UntrustedXml.MaximumDepth} elements");
        }

        bool tooLong = _reader.NamespaceURI.Length > UntrustedXml.MaximumNamespaceLength;
        if (_reader.AttributeCount > 0)
        {
            while (!tooLong && _reader.MoveToNextAttribute())
            {
                tooLong = _reader.NamespaceURI.Length > UntrustedXml.MaximumNamespaceLength;
            }

            _reader.MoveToElement();
        }

        if (tooLong)
        {
            throw Refused($"uses a namespace whose name is longer than {UntrustedXml.MaximumNamespaceLength} characters");
        }
    }

    private XmlRefusedException Refused(string reason) =>
        new($"The document {reason}, which is not accepted.", null, LineNumber, LinePosition);

    /// <summary>The text from the current node, as the method of the base class, which concatenates the nodes one by one, at the
    /// square of their number.</summary>
    public override string ReadString()
    {
        if (ReadState != ReadState.Interactive)
        {
            return "";
        }

        MoveToElement();
        if (NodeType == XmlNodeType.Element)
        {
            if (IsEmptyElement)
            {
                return "";
            }

            Read();
        }

        var text = new StringBuilder();
        while (NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
        {
            text.Append(Value);
            if (!Read())
            {
                break;
            }
        }

        return text.ToString();
    }

    // The exception with a short message; XmlException appends the position to the message it is given
    internal static XmlException Shorten(XmlException ex)
    {
        var message = ex.Message;
        var position = new XmlException("_", null, ex.LineNumber, ex.LinePosition).Message[1..];
        if (position.Length > 0 && message.EndsWith(position, StringComparison.Ordinal))
        {
            message = message[..^position.Length];
        }

        return new XmlException(UntrustedXml.Shorten(message), null, ex.LineNumber, ex.LinePosition);
    }

    /// <summary>The namespaces in scope, which every text reader of .NET resolves.</summary>
    protected IXmlNamespaceResolver Namespaces => (IXmlNamespaceResolver)_reader;

    /// <inheritdoc/>
    public int LineNumber => ((IXmlLineInfo)_reader).LineNumber;

    /// <inheritdoc/>
    public int LinePosition => ((IXmlLineInfo)_reader).LinePosition;

    /// <inheritdoc/>
    public bool HasLineInfo() => true;

    /// <inheritdoc/>
    public override XmlReaderSettings? Settings => _reader.Settings;

    /// <inheritdoc/>
    public override XmlNodeType NodeType => _reader.NodeType;

    /// <inheritdoc/>
    public override string Name => _reader.Name;

    /// <inheritdoc/>
    public override string LocalName => _reader.LocalName;

    /// <inheritdoc/>
    public override string NamespaceURI => _reader.NamespaceURI;

    /// <inheritdoc/>
    public override string Prefix => _reader.Prefix;

    /// <inheritdoc/>
    public override string Value => _reader.Value;

    /// <inheritdoc/>
    public override int Depth => _reader.Depth;

    /// <inheritdoc/>
    public override string BaseURI => _reader.BaseURI;

    /// <inheritdoc/>
    public override bool IsEmptyElement => _reader.IsEmptyElement;

    /// <inheritdoc/>
    public override int AttributeCount => _reader.AttributeCount;

    /// <inheritdoc/>
    public override bool EOF => _reader.EOF;

    /// <inheritdoc/>
    public override ReadState ReadState => _reader.ReadState;

    /// <inheritdoc/>
    public override XmlNameTable NameTable => _reader.NameTable;

    /// <inheritdoc/>
    public override string? GetAttribute(string name) => _reader.GetAttribute(name);

    /// <inheritdoc/>
    public override string? GetAttribute(string name, string? namespaceURI) => _reader.GetAttribute(name, namespaceURI);

    /// <inheritdoc/>
    public override string GetAttribute(int i) => _reader.GetAttribute(i);

    /// <inheritdoc/>
    public override string? LookupNamespace(string prefix) => _reader.LookupNamespace(prefix);

    /// <inheritdoc/>
    public override bool MoveToAttribute(string name) => _reader.MoveToAttribute(name);

    /// <inheritdoc/>
    public override bool MoveToAttribute(string name, string? ns) => _reader.MoveToAttribute(name, ns);

    /// <inheritdoc/>
    public override bool MoveToFirstAttribute() => _reader.MoveToFirstAttribute();

    /// <inheritdoc/>
    public override bool MoveToNextAttribute() => _reader.MoveToNextAttribute();

    /// <inheritdoc/>
    public override bool MoveToElement() => _reader.MoveToElement();

    /// <inheritdoc/>
    public override bool ReadAttributeValue() => _reader.ReadAttributeValue();

    /// <inheritdoc/>
    public override void ResolveEntity() => _reader.ResolveEntity();

    /// <inheritdoc/>
    public override XmlSpace XmlSpace => _reader.XmlSpace;

    /// <inheritdoc/>
    public override string XmlLang => _reader.XmlLang;

    /// <inheritdoc/>
    public override bool CanReadBinaryContent => _reader.CanReadBinaryContent;

    /// <inheritdoc/>
    public override int ReadContentAsBase64(byte[] buffer, int index, int count) =>
        Advance(_reader.ReadContentAsBase64, buffer, index, count);

    /// <inheritdoc/>
    public override int ReadElementContentAsBase64(byte[] buffer, int index, int count) =>
        Advance(_reader.ReadElementContentAsBase64, buffer, index, count);

    /// <inheritdoc/>
    public override int ReadContentAsBinHex(byte[] buffer, int index, int count) =>
        Advance(_reader.ReadContentAsBinHex, buffer, index, count);

    /// <inheritdoc/>
    public override int ReadElementContentAsBinHex(byte[] buffer, int index, int count) =>
        Advance(_reader.ReadElementContentAsBinHex, buffer, index, count);

    // A read of binary content ends on the node after it, which Read has not checked
    private int Advance(Func<byte[], int, int, int> read, byte[] buffer, int index, int count)
    {
        try
        {
            int length = read(buffer, index, count);
            CheckElement();
            return length;
        }
        catch (XmlException ex) when (ex.Message.Length > UntrustedXml.MaximumMessageLength)
        {
            throw Shorten(ex);
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reader.Dispose();
        }

        base.Dispose(disposing);
    }
}
