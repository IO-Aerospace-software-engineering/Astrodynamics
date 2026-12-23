// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Xml;
using System.Xml.Schema;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// The document that a schema validation of .NET reads: an <c>xsi:nil</c> that is not a boolean is given as <c>false</c>,
/// and its error kept in <see cref="InvalidNil"/> (#1060). The validation throws a <see cref="FormatException"/> for that
/// value, after which it cannot go on, where it reports any other one.
/// </summary>
/// <param name="document">The document, at its start.</param>
internal sealed class SchemaValidatedXmlReader(TextReader document) : UntrustedXmlReader(document, UntrustedXml.Settings())
{
    /// <summary>The error of the <c>xsi:nil</c> of the current element, in the words of .NET for an <c>xsi:type</c>; null for
    /// a boolean or none. It counts only where the schema declares the element nillable: .NET reports the attribute itself
    /// on another element, and does not read it on one that no schema declares.</summary>
    internal string? InvalidNil { get; private set; }

    /// <inheritdoc/>
    public override bool Read()
    {
        InvalidNil = null;
        return base.Read();
    }

    /// <inheritdoc/>
    public override string Value
    {
        get
        {
            var value = base.Value;
            if (NodeType != XmlNodeType.Attribute || LocalName != "nil" || NamespaceURI != XmlSchema.InstanceNamespace)
            {
                return value;
            }

            try
            {
                XmlConvert.ToBoolean(value);
                return value;
            }
            catch (FormatException ex)
            {
                InvalidNil = $"The attribute 'nil' has an invalid value '{value}' according to its schema type 'Boolean' - {ex.Message}";
                return "false";
            }
        }
    }
}
