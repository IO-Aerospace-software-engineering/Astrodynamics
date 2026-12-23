// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Schema;

namespace IO.Astrodynamics.Helpers;

/// <summary>
/// A document whose schema validation by .NET threw for an <c>xsi:nil</c> that is not a boolean, after which it cannot go on
/// (#1060): each such value is reported as an error and given to the validation as <c>false</c>.
/// </summary>
/// <remarks>
/// .NET reads the value of every <c>xsi:nil</c> but converts that of a nillable element only, and does not tell which: the
/// others are reported too (an element that is not nillable, not declared, or in a content the schema skips), in an archive
/// that is invalid already.
/// The validating reader takes the namespaces in scope from this one. Over a reader that does not resolve them it keeps its
/// own list, whose scopes .NET shifts after an empty element that takes a default or fixed value.
/// </remarks>
/// <param name="document">The document, at its start.</param>
/// <param name="limit">Receives the errors, in the words of .NET for an <c>xsi:type</c>.</param>
internal sealed class InvalidNilXmlReader(TextReader document, SchemaIssueLimit limit)
    : UntrustedXmlReader(document, UntrustedXml.Settings()), IXmlNamespaceResolver
{
    private bool _reported;

    /// <inheritdoc/>
    public override bool Read()
    {
        _reported = false;
        return base.Read();
    }

    /// <inheritdoc/>
    /// <exception cref="SchemaIssueLimit.Stop">The error of the value reaches the limit.</exception>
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
                if (!_reported)
                {
                    _reported = true;
                    limit.Add(XmlSeverityType.Error, $"The attribute 'nil' has an invalid value '{value}' according to its schema type " +
                                                     $"'Boolean' - {ex.Message}", LineNumber, LinePosition);
                }

                return "false";
            }
        }
    }

    /// <inheritdoc/>
    public IDictionary<string, string> GetNamespacesInScope(XmlNamespaceScope scope) => Namespaces.GetNamespacesInScope(scope);

    /// <inheritdoc/>
    public string? LookupPrefix(string namespaceName) => Namespaces.LookupPrefix(namespaceName);
}
