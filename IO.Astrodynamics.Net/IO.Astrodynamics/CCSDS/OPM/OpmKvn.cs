// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The text form (KVN) of the OPM (CCSDS 502.0-B-3, section 3 and tables 3-1 to 3-3): its keywords in their order, those of the
/// NDM/XML form, with the block of that form and the unit of each. The user-defined parameters, whose keyword is
/// <c>USER_DEFINED_</c> and their name, are last, as the standard and the XML form have them.
/// </summary>
/// <remarks>
/// The maneuver notifications that space-track.org takes borrow these keywords in another layout, read and written by
/// <see cref="SpaceTrack.ManeuverNotification"/>: this reader stays that of the standard, and says so of such a file.
/// </remarks>
internal static class OpmKvn
{
    private const string Header = "header";
    private const string Metadata = "body/segment/metadata";
    private const string State = "body/segment/data/stateVector";
    private const string Keplerian = "body/segment/data/keplerianElements";
    private const string Spacecraft = "body/segment/data/spacecraftParameters";
    private const string Covariance = "body/segment/data/covarianceMatrix";
    private const string Maneuver = "body/segment/data/maneuverParameters";
    private const string UserDefined = "body/segment/data/userDefinedParameters";
    private const string DotSuffix = "_DOT";

    /// <summary>The element of a user-defined parameter, the start of its keyword in the text form.</summary>
    internal const string UserDefinedElement = "USER_DEFINED";

    /// <summary>The attribute of <see cref="UserDefinedElement"/> that names the parameter.</summary>
    internal const string UserDefinedName = "parameter";

    // The keywords of the versions 1.0 and 2.0 are among those of 3.0, whose schema then checks them
    private static readonly string[] SupportedVersions = ["1.0", "2.0", Opm.Version];

    /// <summary>The keywords after <c>CCSDS_OPM_VERS</c>, in the order of the standard, those of a maneuver from
    /// <c>MAN_EPOCH_IGNITION</c> on once per maneuver, the user-defined ones left out.</summary>
    internal static IReadOnlyList<KvnKeyword> Keywords { get; } =
    [
        new("CLASSIFICATION", Header),
        new("CREATION_DATE", Header),
        new("ORIGINATOR", Header),
        new("MESSAGE_ID", Header),

        new("OBJECT_NAME", Metadata),
        new("OBJECT_ID", Metadata),
        new("CENTER_NAME", Metadata),
        new("REF_FRAME", Metadata),
        new("REF_FRAME_EPOCH", Metadata),
        new("TIME_SYSTEM", Metadata),

        new("EPOCH", State),
        new("X", State, true, "km"),
        new("Y", State, true, "km"),
        new("Z", State, true, "km"),
        new("X_DOT", State, true, "km/s"),
        new("Y_DOT", State, true, "km/s"),
        new("Z_DOT", State, true, "km/s"),

        new("SEMI_MAJOR_AXIS", Keplerian, true, "km"),
        new("ECCENTRICITY", Keplerian, true),
        new("INCLINATION", Keplerian, true, "deg"),
        new("RA_OF_ASC_NODE", Keplerian, true, "deg"),
        new("ARG_OF_PERICENTER", Keplerian, true, "deg"),
        new("TRUE_ANOMALY", Keplerian, true, "deg"),
        new("MEAN_ANOMALY", Keplerian, true, "deg"),
        new("GM", Keplerian, true, "km**3/s**2"),

        new("MASS", Spacecraft, true, "kg"),
        new("SOLAR_RAD_AREA", Spacecraft, true, "m**2"),
        new("SOLAR_RAD_COEFF", Spacecraft, true),
        new("DRAG_AREA", Spacecraft, true, "m**2"),
        new("DRAG_COEFF", Spacecraft, true),

        new("COV_REF_FRAME", Covariance),
        .. CovarianceMatrix.TermKeywords.Select(term => new KvnKeyword(term.Keyword, Covariance, true, UnitOf(term.Keyword))),

        new("MAN_EPOCH_IGNITION", Maneuver, Opens: "maneuverParameters"),
        new("MAN_DURATION", Maneuver, true, "s"),
        new("MAN_DELTA_MASS", Maneuver, true, "kg"),
        new("MAN_REF_FRAME", Maneuver),
        new("MAN_DV_1", Maneuver, true, "km/s"),
        new("MAN_DV_2", Maneuver, true, "km/s"),
        new("MAN_DV_3", Maneuver, true, "km/s")
    ];

    private static readonly KvnTable Table = new("opm", Keywords, SupportedVersions, UserDefined);

    // CX_X in km**2, CX_DOT_X in km**2/s, CX_DOT_X_DOT in km**2/s**2: a second for each rate
    private static string UnitOf(string term) => term.Split(DotSuffix).Length switch
    {
        1 => "km**2",
        2 => "km**2/s",
        _ => "km**2/s**2"
    };

    /// <summary>The XML form of an OPM in the text form, or of several ones one after the other.</summary>
    /// <exception cref="KvnException">A line of the document is not one of an OPM.</exception>
    internal static string ToXml(TextReader document)
    {
        var text = document.ReadToEnd();
        try
        {
            return Table.ToXml(new StringReader(text));
        }
        catch (KvnException ex) when (SpaceTrack.ManeuverNotification.IsNotification(text))
        {
            throw new KvnException(ex.Line,
                $"{ex.Reason} The document is a maneuver notification in the layout of space-track.org, not an OPM of the standard: {nameof(SpaceTrack.ManeuverNotification)} reads it.");
        }
    }

    /// <summary>The text form of an OPM, from the elements of its XML form.</summary>
    /// <exception cref="InvalidOperationException">The text form cannot hold a value of the message.</exception>
    internal static string Write(XElement message)
    {
        var writer = new KvnWriter(Table.Width);
        writer.Assignment(new KvnKeyword(Opm.FormatId, ""), Opm.Version);
        Write(writer, message);
        return writer.ToString();
    }

    private static void Write(KvnWriter writer, XElement block)
    {
        foreach (var element in block.Elements())
        {
            var name = element.Name.LocalName;
            if (name == "COMMENT")
            {
                writer.Comment(element.Value);
            }
            else if (name == UserDefinedElement)
            {
                writer.Assignment(new KvnKeyword(UserDefinedKeyword(element.Attribute(UserDefinedName)!.Value), UserDefined), element.Value);
            }
            else if (Table.Find(name) is { } keyword)
            {
                writer.Assignment(keyword, element.Value);
            }
            else
            {
                // A blank line before each block, as the examples of the standard; the header is under the version, and the
                // elements body, segment and data hold blocks only
                if (name != Header && !element.Elements().All(child => child.HasElements))
                {
                    writer.Blank();
                }

                Write(writer, element);
            }
        }
    }

    private static string UserDefinedKeyword(string name)
    {
        if (name.Length == 0 || name.Any(c => char.IsWhiteSpace(c) || c == '=' || char.IsLower(c)))
        {
            throw new InvalidOperationException(
                $"The text form (KVN) cannot hold the user-defined parameter '{name}': its name is part of a keyword, in uppercase and without blank (CCSDS 502.0-B-3, 7.4.4).");
        }

        return $"{UserDefinedElement}_{name}";
    }
}
