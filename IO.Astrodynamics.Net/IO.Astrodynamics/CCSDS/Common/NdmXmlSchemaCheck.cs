// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Xml;
using System.Xml.Schema;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The schema validation of an NDM/XML document, shared by the validators of the OMM, the OPM and the CDM: a scan of the
/// document, which refuses what <see cref="UntrustedXml"/> refuses and gives the root and the form, then the validation
/// against the schemas of that form, stopped by <see cref="SchemaIssueLimit"/>.
/// </summary>
internal static class NdmXmlSchemaCheck
{
    /// <param name="open">Opens the document at its start.</param>
    /// <param name="messageName">The element of the message (<c>omm</c>, <c>opm</c>, <c>cdm</c>).</param>
    /// <param name="namespacedRootSet">The schemas of a root in the NDM/XML namespace, from its local name.</param>
    /// <param name="namespacedRootHoldsMessage">Whether an <c>ndm</c> in the namespace must hold a message of the type.</param>
    /// <param name="failure">The start of the message of a failure that is neither of the XML nor of a schema.</param>
    /// <param name="report">Receives the severity, the message and the position of each issue.</param>
    /// <exception cref="XmlRefusedException">See <see cref="UntrustedXmlReader.Read"/>.</exception>
    /// <exception cref="IOException">The file cannot be opened.</exception>
    internal static void Run(Func<TextReader> open, string messageName, Func<string, XmlSchemaSet> namespacedRootSet,
        bool namespacedRootHoldsMessage, string failure, Action<XmlSeverityType, string, string> report)
    {
        // A file that cannot be opened is not an issue of its document
        var first = open();
        try
        {
            var document = NdmXmlOutline.Read(first, messageName);
            bool namespacedRoot = document.RootNamespace == NdmXmlStandardForms.Namespace;
            if (!namespacedRoot)
            {
                // A standard form has a root without a namespace: the SANA schemas of NDM/XML 4.0.0, qualified or unqualified
                var rootError = NdmXmlStandardForms.RootError(document, messageName.ToUpperInvariant(), messageName, "ndm");
                if (rootError != null)
                {
                    report(XmlSeverityType.Error, rootError, $"Line {document.RootLine}");
                    return;
                }
            }

            // An <ndm> that holds no message of the type: a valid NDM, not a document of that type (third round of #668)
            var messageError = !namespacedRoot || namespacedRootHoldsMessage
                ? NdmXmlStandardForms.MessageError(document, messageName)
                : null;
            if (messageError != null)
            {
                report(XmlSeverityType.Error, messageError, $"Line {document.RootLine}");
            }

            // A root in the namespace, the library's former form: the synthetic root, as before
            var schemas = namespacedRoot ? namespacedRootSet(document.RootName) : NdmXmlStandardForms.For(document);
            Validate(open, schemas, report);
        }
        catch (XmlSchemaException ex)
        {
            report(XmlSeverityType.Error, $"Schema error: {ex.Message}", $"Line {ex.LineNumber}");
        }
        catch (XmlException ex) when (ex is not XmlRefusedException)
        {
            report(XmlSeverityType.Error, $"XML parsing error: {ex.Message}", $"Line {ex.LineNumber}");
        }
        catch (Exception ex) when (ex is not XmlRefusedException)
        {
            report(XmlSeverityType.Error, $"{failure}: {ex.Message}", "Schema");
        }
    }

    private static void Validate(Func<TextReader> open, XmlSchemaSet schemas, Action<XmlSeverityType, string, string> report)
    {
        var limit = new SchemaIssueLimit(report);
        var settings = UntrustedXml.Settings();
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = schemas;
        settings.ValidationFlags = XmlSchemaValidationFlags.ProcessIdentityConstraints |
                                   XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, issue) => limit.Add(issue);
        try
        {
            using var reader = new UntrustedXmlReader(open(), settings);
            while (reader.Read())
            {
            }
        }
        catch (SchemaIssueLimit.Stop)
        {
            report(XmlSeverityType.Error,
                $"The schema validation stopped after {limit.Count} issues: the document may hold more.", "Schema");
        }
    }
}
