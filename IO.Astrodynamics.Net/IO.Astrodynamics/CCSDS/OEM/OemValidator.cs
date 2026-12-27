// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml;
using System.Xml.Schema;
using IO.Astrodynamics.Helpers;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Validates an OEM against the NDM/XML 4.0.0 schema (<see cref="ValidateSchema(string)"/>), then its content against the rules of CCSDS
/// 502.0-B-3, 5.2, that no schema holds: what makes it unreadable is an error, what a reader can live with a warning.
/// </summary>
internal sealed class OemValidator
{
    private const string InvalidRange = "OEM001";
    private const string InvalidValue = "OEM002";
    private const string InconsistentData = "OEM003";
    private const string SchemaValidation = "OEM004";

    private const string SchemaResourcePrefix = "IO.Astrodynamics.CCSDS.Schema.";
    private static readonly string[] SchemaFiles = ["ndmxml-4.0.0-common-4.0.xsd", "ndmxml-4.0.0-oem-3.0.xsd"];

    // The root element of a document in the namespace, which the schema of the message declares in the master only
    private const string RootElement = """
        <xsd:schema xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns:ndm="urn:ccsds:schema:ndmxml"
                    targetNamespace="urn:ccsds:schema:ndmxml" elementFormDefault="qualified">
            <xsd:element name="oem" type="ndm:oemType"/>
        </xsd:schema>
        """;

    private static readonly Lazy<XmlSchemaSet> Schemas = new(LoadSchemas, LazyThreadSafetyMode.PublicationOnly);

    /// <summary>The diagonal of a covariance in <see cref="CovarianceMatrix.ToLowerTriangularArray"/>.</summary>
    private static readonly int[] Variances = [0, 2, 5, 9, 14, 20];

    /// <summary>Validates a file in the NDM/XML form against the schema.</summary>
    internal OemValidationResult ValidateSchema(string filePath) => File.Exists(filePath)
        ? ValidateSchema(UntrustedXml.File(filePath))
        : OemValidationResult.Failure(SchemaValidation, $"File not found: {filePath}", "File");

    /// <summary>Validates a text in the NDM/XML form against the schema.</summary>
    internal OemValidationResult ValidateSchemaFromXml(string xml) => ValidateSchema(UntrustedXml.Text(xml));

    private static OemValidationResult ValidateSchema(Func<TextReader> open)
    {
        var result = new OemValidationResult();
        NdmXmlSchemaCheck.Run(open, "oem", _ => Schemas.Value, false, "Validation error", (severity, message, path) =>
            result.AddIssue(new OemValidationError(
                severity == XmlSeverityType.Error ? OemValidationSeverity.Error : OemValidationSeverity.Warning, SchemaValidation, message, path)));
        return result;
    }

    private static XmlSchemaSet LoadSchemas()
    {
        var schemas = new XmlSchemaSet();
        foreach (var file in SchemaFiles)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(SchemaResourcePrefix + file) ??
                               throw new InvalidOperationException($"Embedded resource not found: {file}");
            using var reader = XmlReader.Create(stream);
            schemas.Add(NdmXmlStandardForms.Namespace, reader);
        }

        using (var reader = XmlReader.Create(new StringReader(RootElement)))
        {
            schemas.Add(NdmXmlStandardForms.Namespace, reader);
        }

        schemas.Compile();
        return schemas;
    }

    /// <summary>Validates the content of a message.</summary>
    internal OemValidationResult Validate(Oem oem)
    {
        ArgumentNullException.ThrowIfNull(oem);
        var result = new OemValidationResult();
        var first = oem.Segments[0].Metadata;
        for (int i = 0; i < oem.Segments.Count; i++)
        {
            var segment = oem.Segments[i];
            var path = $"Segments[{i}]";
            ValidateMetadata(segment.Metadata, first, path, result);

            // The dates are compared in the time system of the block; one the library does not convert is compared as it reads
            var scale = segment.Metadata.TimeSystemEnum is { } timeSystem
                ? CcsdsTimeSystemMapping.ToTimeScale(timeSystem, segment.Metadata.TimeSystem)
                : TimeScale.TAI;
            ValidateSpan(segment.Metadata, scale, path, result);
            ValidateStates(segment, scale, path, result);
            ValidateCovariances(segment, scale, path, result);
            if (i > 0 && Before(Start(segment.Metadata), Stop(oem.Segments[i - 1].Metadata), scale))
            {
                result.AddWarning(InconsistentData, "The useable span of the block begins before the end of that of the block before it.", path);
            }
        }

        return result;
    }

    private static CcsdsDate Start(OemMetadata metadata) => metadata.UseableStartDate ?? metadata.StartDate;

    private static CcsdsDate Stop(OemMetadata metadata) => metadata.UseableStopDate ?? metadata.StopDate;

    private static long Ticks(CcsdsDate date, TimeScale scale) => OemInterpolator.Ticks(date.ToTime(scale), scale);

    private static bool Before(CcsdsDate date, CcsdsDate other, TimeScale scale) => Ticks(date, scale) < Ticks(other, scale);

    private static void ValidateMetadata(OemMetadata metadata, OemMetadata first, string path, OemValidationResult result)
    {
        if (!Same(metadata.ObjectId, first.ObjectId))
        {
            result.AddError(InconsistentData, $"OBJECT_ID '{metadata.ObjectId}' is not that of the first block, '{first.ObjectId}': an OEM holds one object (CCSDS 502.0-B-3, 5.1.3).", $"{path}.Metadata.ObjectId");
        }

        if (!Same(metadata.TimeSystem, first.TimeSystem))
        {
            result.AddError(InconsistentData, $"TIME_SYSTEM '{metadata.TimeSystem}' is not that of the first block, '{first.TimeSystem}': an OEM has one (CCSDS 502.0-B-3, 5.2.4.5).", $"{path}.Metadata.TimeSystem");
        }

        if (metadata.ReferenceFrameEnum == null)
        {
            result.AddWarning(InvalidValue, $"Reference frame '{metadata.ReferenceFrame}' is not a standard CCSDS frame.", $"{path}.Metadata.ReferenceFrame");
        }
        else if (CcsdsFrameNames.IsJ2000(metadata.ReferenceFrame))
        {
            result.AddWarning(InvalidValue, CcsdsFrameNames.J2000Warning, $"{path}.Metadata.ReferenceFrame");
        }

        if (metadata.TimeSystemEnum == null)
        {
            result.AddWarning(InvalidValue, $"Time system '{metadata.TimeSystem}' is not a standard CCSDS time system.", $"{path}.Metadata.TimeSystem");
        }

        if (metadata.Interpolation != null && metadata.InterpolationEnum == null)
        {
            result.AddWarning(InvalidValue, $"INTERPOLATION '{metadata.Interpolation}' is not one of LINEAR, LAGRANGE and HERMITE.", $"{path}.Metadata.Interpolation");
        }

        if (metadata.Interpolation == null != (metadata.InterpolationDegree == null))
        {
            result.AddWarning(InconsistentData, "INTERPOLATION and INTERPOLATION_DEGREE are given together (CCSDS 502.0-B-3, table 5-3).", $"{path}.Metadata.InterpolationDegree");
        }
    }

    private static bool Same(string value, string other) => value.Trim().Equals(other.Trim(), StringComparison.OrdinalIgnoreCase);

    private static void ValidateSpan(OemMetadata metadata, TimeScale scale, string path, OemValidationResult result)
    {
        if (Before(metadata.StopDate, metadata.StartDate, scale))
        {
            result.AddError(InvalidRange, "STOP_TIME is before START_TIME.", $"{path}.Metadata.StopTime");
        }

        if (Before(Stop(metadata), Start(metadata), scale))
        {
            result.AddError(InvalidRange, "The useable span ends before it begins.", $"{path}.Metadata.UseableStopTime");
        }

        if (Before(Start(metadata), metadata.StartDate, scale) || Before(metadata.StopDate, Stop(metadata), scale))
        {
            result.AddWarning(InconsistentData, "The useable span is not inside START_TIME to STOP_TIME.", $"{path}.Metadata.UseableStartTime");
        }
    }

    private static void ValidateStates(OemSegment segment, TimeScale scale, string path, OemValidationResult result)
    {
        for (int i = 1; i < segment.States.Count; i++)
        {
            if (!Before(segment.States[i - 1].EpochDate, segment.States[i].EpochDate, scale))
            {
                // One is enough to refuse the message
                result.AddError(InconsistentData, $"The state of {segment.States[i].Epoch:O} is not after the one before it.", $"{path}.States[{i}]");
                break;
            }
        }

        var metadata = segment.Metadata;
        if (Before(segment.States[0].EpochDate, metadata.StartDate, scale) || Before(metadata.StopDate, segment.States[^1].EpochDate, scale))
        {
            result.AddWarning(InconsistentData, "States are outside START_TIME to STOP_TIME.", $"{path}.States");
        }

        if (Before(Start(metadata), segment.States[0].EpochDate, scale) || Before(segment.States[^1].EpochDate, Stop(metadata), scale))
        {
            result.AddWarning(InconsistentData, "The states do not cover the useable span: its ends cannot be interpolated.", $"{path}.States");
        }

        if (metadata.InterpolationEnum is { } method && metadata.InterpolationDegree is { } degree &&
            segment.States.Count < OemInterpolator.NodesOf(method, degree))
        {
            result.AddWarning(InconsistentData, $"The block holds {segment.States.Count} states, too few for INTERPOLATION {metadata.Interpolation} of degree {degree} (CCSDS 502.0-B-3, 5.2.4.7).", $"{path}.States");
        }
    }

    private static void ValidateCovariances(OemSegment segment, TimeScale scale, string path, OemValidationResult result)
    {
        bool outside = false, ordered = true;
        for (int i = 0; i < segment.Covariances.Count; i++)
        {
            var covariance = segment.Covariances[i];
            var terms = covariance.Matrix.ToLowerTriangularArray();
            foreach (int variance in Variances.Where(v => terms[v] < 0.0))
            {
                result.AddError(InvalidRange, $"The variance {CovarianceMatrix.TermKeywords[variance].Keyword} of {covariance.Epoch:O} is negative.", $"{path}.Covariances[{i}]");
            }

            outside |= Before(covariance.EpochDate, segment.Metadata.StartDate, scale) || Before(segment.Metadata.StopDate, covariance.EpochDate, scale);
            ordered &= i == 0 || !Before(covariance.EpochDate, segment.Covariances[i - 1].EpochDate, scale);
        }

        if (outside)
        {
            result.AddWarning(InconsistentData, "Covariances are outside START_TIME to STOP_TIME.", $"{path}.Covariances");
        }

        if (!ordered)
        {
            result.AddWarning(InconsistentData, "The covariances are not in increasing order of date (CCSDS 502.0-B-3, 5.2.5.7).", $"{path}.Covariances");
        }
    }
}
