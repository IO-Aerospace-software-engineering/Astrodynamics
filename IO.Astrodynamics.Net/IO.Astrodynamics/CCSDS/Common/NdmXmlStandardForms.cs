// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Xml;
using System.Xml.Schema;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The schema sets of the two standard forms of an NDM/XML 4.0.0 document (CCSDS 505.0-B-3), whose root has no namespace:
/// the master of the embedded schemas (<c>ndmxml-4.0.0-master-4.0.xsd</c>), which declares the roots <c>ndm</c>,
/// <c>omm</c>, <c>opm</c>, <c>cdm</c>, ... without a namespace, with the message modules as embedded
/// (<c>elementFormDefault="qualified"</c>: the elements below the root in the namespace <c>urn:ccsds:schema:ndmxml</c>) or
/// with their <c>elementFormDefault</c> set to <c>unqualified</c> (every element without a namespace, the form of
/// Space-Track and of the library's OMM and OPM writers). The unqualified set is the one SANA publishes
/// (sanaregistry.org/files/ndmxml_unqualified/), which differs from the qualified one by that attribute alone.
/// </summary>
/// <remarks>
/// Before the third round of #668, the validators declared only a synthetic root in the namespace, which no unqualified root
/// matched: an unqualified document was reported valid with a warning per element, nothing below its root checked.
/// The compiled sets are built once and shared; validation only reads them. Three coefficients of the CDM are read with any
/// sign (<see cref="CcsdsSchemaLoader.GetReadSchemaContent"/>, #1138).
/// </remarks>
internal static class NdmXmlStandardForms
{
    internal const string Namespace = "urn:ccsds:schema:ndmxml";
    private const string MasterSchema = "ndmxml-4.0.0-master-4.0.xsd";
    private const string BaseUri = "file:///ndmxml/";
    private const string Qualified = "elementFormDefault=\"qualified\"";
    private const string Unqualified = "elementFormDefault=\"unqualified\"";

    private static readonly Lazy<XmlSchemaSet> QualifiedSet = new(() => Build(false), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XmlSchemaSet> UnqualifiedSet = new(() => Build(true), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The schema set of a document whose root has no namespace: the qualified set when an element of the document is in the
    /// NDM/XML namespace, the unqualified set otherwise.
    /// </summary>
    internal static XmlSchemaSet For(NdmXmlOutline document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.HoldsNamespace ? QualifiedSet.Value : UnqualifiedSet.Value;
    }

    /// <summary>
    /// The message of the error for a root that is not one of <paramref name="acceptedRoots"/> without a namespace, or
    /// <c>null</c> for an accepted root. The caller handles a root in the NDM/XML namespace before.
    /// </summary>
    internal static string? RootError(NdmXmlOutline document, string messageName, params string[] acceptedRoots)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.RootNamespace.Length == 0 && acceptedRoots.Contains(document.RootName))
        {
            return null;
        }

        return $"The root element '{document.RootName}'" +
               (document.RootNamespace.Length == 0 ? "" : $" in the namespace '{document.RootNamespace}'") +
               $" is not a root of an NDM/XML {messageName} document: NDM/XML 4.0.0 (CCSDS 505.0-B-3) declares " +
               string.Join(" and ", acceptedRoots.Select(r => $"<{r}>")) + " without a namespace.";
    }

    /// <summary>
    /// The message of the error for an <c>ndm</c> root, without a namespace or in the NDM/XML namespace, that holds no
    /// <paramref name="messageName"/> child, or <c>null</c> for any other root or an <c>ndm</c> that holds one.
    /// </summary>
    /// <remarks>
    /// The NDM/XML 4.0.0 master accepts an <c>ndm</c> of any messages, or of none: an empty <c>ndm</c>, or one that holds an
    /// OPM only, is a valid NDM (lxml 6.1.3 on SANA's unqualified set accepts both), but not a document of the message the
    /// validator checks, in which the reader finds no message (its parse exception, "Could not find ... element in
    /// document"). Before the fix of the third round of #668 such a document was reported valid with no issue. The child is
    /// read in either namespace, the schema checking the one of its form.
    /// </remarks>
    internal static string? MessageError(NdmXmlOutline document, string messageName)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.RootName != "ndm" || !IsInForm(document.RootNamespace) || document.HoldsMessage)
        {
            return null;
        }

        var type = messageName.ToUpperInvariant();
        return $"The <ndm> root holds no <{messageName}> message: it is not an NDM/XML {type} document, which is an " +
               $"<{messageName}> root or an <ndm> holding an <{messageName}> (NDM/XML 4.0.0, CCSDS 505.0-B-3).";
    }

    /// <summary>Whether a namespace is one of the two standard forms: none, or that of NDM/XML.</summary>
    internal static bool IsInForm(string namespaceName) => namespaceName.Length == 0 || namespaceName == Namespace;

    private static XmlSchemaSet Build(bool unqualified)
    {
        var resolver = new Resolver(unqualified);
        var schemaSet = new XmlSchemaSet { XmlResolver = resolver };
        var settings = new XmlReaderSettings { XmlResolver = resolver, DtdProcessing = DtdProcessing.Prohibit };
        using (var stream = Open(MasterSchema, unqualified))
        using (var reader = XmlReader.Create(stream, settings, BaseUri + MasterSchema))
        {
            schemaSet.Add(null, reader);
        }

        schemaSet.Compile();
        return schemaSet;
    }

    /// <summary>
    /// The embedded schema, with its single <c>elementFormDefault="qualified"</c> made <c>unqualified</c> for the unqualified
    /// set.
    /// </summary>
    private static Stream Open(string fileName, bool unqualified)
    {
        if (!unqualified)
        {
            return CcsdsSchemaLoader.GetReadSchemaStream(fileName);
        }

        var text = CcsdsSchemaLoader.GetReadSchemaContent(fileName);
        int first = text.IndexOf(Qualified, StringComparison.Ordinal);
        if (first < 0 || text.IndexOf(Qualified, first + 1, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidOperationException(
                $"The embedded schema {fileName} does not hold exactly one {Qualified}: its unqualified form cannot be derived.");
        }

        return new MemoryStream(Encoding.UTF8.GetBytes(text.Replace(Qualified, Unqualified, StringComparison.Ordinal)));
    }

    private sealed class Resolver : XmlResolver
    {
        private readonly bool _unqualified;

        internal Resolver(bool unqualified)
        {
            _unqualified = unqualified;
        }

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var fileName = Path.GetFileName(absoluteUri.LocalPath);
            if (!fileName.StartsWith("ndmxml-", StringComparison.Ordinal) || !fileName.EndsWith(".xsd", StringComparison.Ordinal))
            {
                throw new XmlException($"Only the embedded NDM/XML schemas are resolved, not {absoluteUri}.");
            }

            return Open(fileName, _unqualified);
        }
    }
}
