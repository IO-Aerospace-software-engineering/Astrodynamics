// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Schema;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

internal sealed class CdmValidator
{
    private const string SchemaValidationCode = "CDM001";
    private const string ContentValidationCode = "CDM002";
    private const string CcsdsNamespace = "urn:ccsds:schema:ndmxml";

    public CdmValidationResult ValidateSchema(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path cannot be null or empty.", nameof(filePath));
        }

        if (!File.Exists(filePath))
        {
            return CdmValidationResult.Failure(SchemaValidationCode, $"File not found: {filePath}", "File");
        }

        return ValidateSchema(UntrustedXml.File(filePath));
    }

    public CdmValidationResult ValidateSchemaFromXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            throw new ArgumentException("XML content cannot be null or empty.", nameof(xml));
        }

        return ValidateSchema(UntrustedXml.Text(xml));
    }

    /// <summary>
    /// Validates CDM XML content from a stream against the CCSDS XSD schema.
    /// </summary>
    /// <remarks>
    /// A root without a namespace, <c>ndm</c> or <c>cdm</c>, is validated against the NDM/XML 4.0.0 schemas of its form
    /// (CCSDS 505.0-B-3), as SANA publishes them: the unqualified set when no element is in the NDM/XML namespace, the
    /// qualified set otherwise (the elements below the root in the namespace); any other root without a namespace, or in
    /// another namespace, is a CDM001 error, and so is an <c>ndm</c>, without a namespace or in it, that holds no <c>cdm</c>
    /// child (empty, or of other messages only), which the NDM schema accepts but in which the reader finds no CDM (valid
    /// before the fix of the third round of #668). A root in the NDM/XML namespace, the form <see cref="CdmWriter"/> wrote before 11.0.0
    /// (#615), which the SANA master rejects, is otherwise validated as before, against the CDM schema with that root declared
    /// in the namespace, so that the files written then still validate. Before the third
    /// round of #668 a standard form matched no declaration and was reported valid, with a warning per element and nothing
    /// below its root checked (#614). A document type declaration and elements nested deeper than
    /// <see cref="UntrustedXml.MaximumDepth"/> are no validation error: they throw <see cref="XmlRefusedException"/>.
    /// </remarks>
    public CdmValidationResult ValidateSchema(Stream xmlStream)
    {
        if (xmlStream == null)
        {
            throw new ArgumentNullException(nameof(xmlStream));
        }

        return ValidateSchema(UntrustedXml.Buffered(xmlStream));
    }

    private static CdmValidationResult ValidateSchema(Func<TextReader> open)
    {
        var result = new CdmValidationResult();
        NdmXmlSchemaCheck.Run(open, "cdm", CreateSchemaSet, true, "Schema validation failed", (severity, message, path) =>
            result.AddIssue(new CdmValidationError(
                severity == XmlSeverityType.Error ? CdmValidationSeverity.Error : CdmValidationSeverity.Warning,
                SchemaValidationCode, message, path)));
        return result;
    }

    /// <summary>The content check of a message read: a negative coefficient of a force is a warning (#1138).</summary>
    public CdmValidationResult Validate(Cdm cdm) => Validate(cdm, CdmValidationSeverity.Warning);

    /// <summary>The content check before a write: a negative coefficient of a force, which the NDM/XML schema refuses, is an
    /// error.</summary>
    public CdmValidationResult ValidateForWriting(Cdm cdm) => Validate(cdm, CdmValidationSeverity.Error);

    private static CdmValidationResult Validate(Cdm cdm, CdmValidationSeverity negativeCoefficient)
    {
        if (cdm == null)
        {
            throw new ArgumentNullException(nameof(cdm));
        }

        var result = new CdmValidationResult();
        foreach (var (keyword, value, path) in NegativeCoefficients(cdm))
        {
            result.AddIssue(new CdmValidationError(negativeCoefficient, ContentValidationCode,
                string.Create(CultureInfo.InvariantCulture,
                    $"{keyword} is {value}, below 0: a value of the orbit determination that describes no force, which the NDM/XML schema refuses."),
                path));
        }

        if (string.IsNullOrWhiteSpace(cdm.Header.Originator))
        {
            result.AddError(ContentValidationCode, "Header originator is required.", "Header.Originator");
        }

        if (string.IsNullOrWhiteSpace(cdm.Header.MessageId))
        {
            result.AddError(ContentValidationCode, "Header message ID is required.", "Header.MessageId");
        }

        if (cdm.RelativeMetadataData.TcaUtc == default)
        {
            result.AddError(ContentValidationCode, "TCA is required.", "RelativeMetadataData.TcaUtc");
        }

        // NaN, in no range, is an error, and so is an infinite distance (#708: the check "< 0" reported NaN valid)
        if (!CcsdsValues.IsNullOrFiniteNonNegative(cdm.RelativeMetadataData.MissDistanceMeters))
        {
            result.AddError(ContentValidationCode, $"Miss distance must be non-negative and finite, got {cdm.RelativeMetadataData.MissDistanceMeters}.",
                "RelativeMetadataData.MissDistanceMeters");
        }

        if (cdm.Segments.Count != 2)
        {
            result.AddError(ContentValidationCode, "CDM must contain exactly two segments.", "Segments");
            return result;
        }

        ValidateSegment(cdm.Segments[0], CdmObjectRole.Object1, result, "Segments[0]");
        ValidateSegment(cdm.Segments[1], CdmObjectRole.Object2, result, "Segments[1]");

        return result;
    }

    private static void ValidateSegment(CdmSegment segment, CdmObjectRole expectedRole, CdmValidationResult result, string path)
    {
        if (segment.Metadata == null)
        {
            result.AddError(ContentValidationCode, "Segment metadata is required.", $"{path}.Metadata");
            return;
        }

        if (segment.Data == null)
        {
            result.AddError(ContentValidationCode, "Segment data is required.", $"{path}.Data");
            return;
        }

        if (segment.Metadata.Object != expectedRole)
        {
            result.AddError(ContentValidationCode, $"Segment role must be {expectedRole.ToSchemaValue()}.", $"{path}.Metadata.Object");
        }

        RequireValue(segment.Metadata.ObjectDesignator, $"{path}.Metadata.ObjectDesignator", result);
        RequireValue(segment.Metadata.CatalogName, $"{path}.Metadata.CatalogName", result);
        RequireValue(segment.Metadata.ObjectName, $"{path}.Metadata.ObjectName", result);
        RequireValue(segment.Metadata.InternationalDesignator, $"{path}.Metadata.InternationalDesignator", result);
        RequireValue(segment.Metadata.EphemerisName, $"{path}.Metadata.EphemerisName", result);

        if (!segment.Metadata.CovarianceMethod.HasValue)
        {
            result.AddError(ContentValidationCode, "Covariance method is required.", $"{path}.Metadata.CovarianceMethod");
        }

        if (!segment.Metadata.Maneuverable.HasValue)
        {
            result.AddError(ContentValidationCode, "Maneuverable flag is required.", $"{path}.Metadata.Maneuverable");
        }

        if (!segment.Metadata.ReferenceFrame.HasValue)
        {
            result.AddError(ContentValidationCode, "Reference frame is required.", $"{path}.Metadata.ReferenceFrame");
        }

        if (segment.Data.StateVector == null)
        {
            result.AddError(ContentValidationCode, "State vector is required.", $"{path}.Data.StateVector");
        }

        // A covariance holds a 6×6 matrix, its init accessor refusing another size (#730)
        if (segment.Data.CovarianceMatrix == null)
        {
            result.AddError(ContentValidationCode, "Covariance matrix is required.", $"{path}.Data.CovarianceMatrix");
        }
    }

    // The coefficients of the forces of an object, which its orbit determination fits: a fit gives one below 0 where the
    // tracking is short or the real force small, as real messages show (#1138). Such a value describes no force; it is
    // kept as read, and the schema of a message written refuses it.
    private static IEnumerable<(string Keyword, double Value, string Path)> NegativeCoefficients(Cdm cdm)
    {
        for (int i = 0; i < cdm.Segments.Count; i++)
        {
            if (cdm.Segments[i].Data?.AdditionalParameters is not { } parameters)
            {
                continue;
            }

            (string Keyword, double? Value, string Name)[] coefficients =
            [
                ("CD_AREA_OVER_MASS", parameters.CdAreaOverMass, nameof(CdmAdditionalParameters.CdAreaOverMass)),
                ("CR_AREA_OVER_MASS", parameters.CrAreaOverMass, nameof(CdmAdditionalParameters.CrAreaOverMass)),
                ("SEDR", parameters.SedrWattsPerKilogram, nameof(CdmAdditionalParameters.SedrWattsPerKilogram))
            ];
            foreach (var (keyword, value, name) in coefficients)
            {
                if (value < 0.0)
                {
                    yield return (keyword, value.Value, $"Segments[{i}].Data.AdditionalParameters.{name}");
                }
            }
        }
    }

    private static void RequireValue(string? value, string path, CdmValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            result.AddError(ContentValidationCode, "Value is required.", path);
        }
    }

    private static void AddSyntheticRootSchema(XmlSchemaSet schemaSet, string elementName, string typeName)
    {
        var rootSchema = $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<xsd:schema xmlns:xsd=""http://www.w3.org/2001/XMLSchema""
            xmlns:ndm=""urn:ccsds:schema:ndmxml""
            targetNamespace=""urn:ccsds:schema:ndmxml""
            elementFormDefault=""qualified"">
    <xsd:element name=""{elementName}"" type=""ndm:{typeName}""/>
</xsd:schema>";

        using var stringReader = new StringReader(rootSchema);
        using var rootReader = XmlReader.Create(stringReader);
        schemaSet.Add(CcsdsNamespace, rootReader);
    }

    private static XmlSchemaSet CreateSchemaSet(string? rootLocalName)
    {
        var schemaSet = new XmlSchemaSet
        {
            XmlResolver = new EmbeddedSchemaResolver()
        };

        if (string.Equals(rootLocalName, "ndm", StringComparison.OrdinalIgnoreCase))
        {
            using var ndmStream = CcsdsSchemaLoader.GetReadSchemaStream("ndmxml-4.0.0-ndm-4.0.xsd");
            using var ndmReader = XmlReader.Create(ndmStream);
            schemaSet.Add(CcsdsNamespace, ndmReader);
            AddSyntheticRootSchema(schemaSet, "ndm", "ndmType");
        }
        else
        {
            using var cdmStream = CcsdsSchemaLoader.GetReadSchemaStream(CcsdsSchemaLoader.SchemaFiles.Cdm);
            using var cdmReader = XmlReader.Create(cdmStream);
            schemaSet.Add(CcsdsNamespace, cdmReader);
            AddSyntheticRootSchema(schemaSet, "cdm", "cdmType");
        }

        schemaSet.Compile();
        return schemaSet;
    }

    private sealed class EmbeddedSchemaResolver : XmlUrlResolver
    {
        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            var fileName = Path.GetFileName(absoluteUri.LocalPath);
            if (!string.IsNullOrWhiteSpace(fileName) &&
                fileName.StartsWith("ndmxml-", StringComparison.OrdinalIgnoreCase) &&
                fileName.EndsWith(".xsd", StringComparison.OrdinalIgnoreCase))
            {
                return CcsdsSchemaLoader.GetReadSchemaStream(fileName);
            }

            return base.GetEntity(absoluteUri, role, ofObjectToReturn ?? typeof(Stream))
                   ?? throw new InvalidOperationException($"Could not resolve schema resource '{absoluteUri}'.");
        }
    }
}
