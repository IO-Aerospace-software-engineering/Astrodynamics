// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Xml;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The refusal of a document whatever the checks asked: a document type declaration, or elements nested deeper than
/// <see cref="UntrustedXml.MaximumDepth"/>. A malformed document is a plain <see cref="XmlException"/>.
/// </summary>
internal sealed class XmlRefusedException(string message, Exception? innerException, int lineNumber, int linePosition)
    : XmlException(message, innerException, lineNumber, linePosition);

/// <summary>
/// The reader of a caller's document: that of .NET, whose <see cref="Read"/> refuses what <see cref="UntrustedXml"/> refuses
/// and shortens the message of a malformed document. It closes the document.
/// </summary>
internal sealed class UntrustedXmlReader : XmlReader, IXmlLineInfo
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
    internal UntrustedXmlReader(TextReader document, XmlReaderSettings settings) => _reader = Create(document, settings);

    /// <inheritdoc/>
    /// <exception cref="XmlRefusedException">A document type declaration, or an element deeper than
    /// <see cref="UntrustedXml.MaximumDepth"/>.</exception>
    /// <exception cref="XmlException">A malformed document.</exception>
    public override bool Read()
    {
        bool read;
        try
        {
            read = _reader.Read();
        }
        catch (XmlException ex)
        {
            if (ex.LineNumber == 0 && ex.Message == DtdMessage.Value)
            {
                throw new XmlRefusedException("The document holds a document type declaration (DTD), which is not accepted.", ex, 0, 0);
            }

            if (ex.Message.Length > UntrustedXml.MaximumMessageLength)
            {
                throw Shorten(ex);
            }

            throw;
        }

        if (read && _reader.NodeType == XmlNodeType.Element && _reader.Depth >= UntrustedXml.MaximumDepth)
        {
            throw new XmlRefusedException(
                $"The document nests more than {UntrustedXml.MaximumDepth} elements, which is not accepted.", null, LineNumber, LinePosition);
        }

        return read;
    }

    // The exception with a short message; XmlException appends the position to the message it is given
    private static XmlException Shorten(XmlException ex)
    {
        var message = ex.Message;
        var position = new XmlException("_", null, ex.LineNumber, ex.LinePosition).Message[1..];
        if (position.Length > 0 && message.EndsWith(position, StringComparison.Ordinal))
        {
            message = message[..^position.Length];
        }

        return new XmlException(UntrustedXml.Shorten(message), null, ex.LineNumber, ex.LinePosition);
    }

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
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reader.Dispose();
        }

        base.Dispose(disposing);
    }
}
