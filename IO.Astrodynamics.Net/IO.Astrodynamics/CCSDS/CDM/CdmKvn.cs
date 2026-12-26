// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The text form (KVN) of the CDM (CCSDS 508.0-B-1 Cor. 2, section 3 and tables 3-1 to 3-4): its keywords in their order,
/// those of the NDM/XML 4.0.0 schema of the CDM with the units it gives them, checked against it by the tests.
/// </summary>
internal static class CdmKvn
{
    private const string Header = "header";
    private const string Relative = "body/relativeMetadataData";
    private const string RelativeState = "body/relativeMetadataData/relativeStateVector";
    private const string Metadata = "body/segment/metadata";
    private const string OrbitDetermination = "body/segment/data/odParameters";
    private const string Additional = "body/segment/data/additionalParameters";
    private const string State = "body/segment/data/stateVector";
    private const string Covariance = "body/segment/data/covarianceMatrix";

    /// <summary>The keywords after <c>CCSDS_CDM_VERS</c>, in the order of the standard, those of an object from <c>OBJECT</c> on
    /// once per object.</summary>
    internal static IReadOnlyList<KvnKeyword> Keywords { get; } =
    [
        new("CREATION_DATE", Header),
        new("ORIGINATOR", Header),
        new("MESSAGE_FOR", Header),
        new("MESSAGE_ID", Header),
        new("TCA", Relative),
        new("MISS_DISTANCE", Relative, true, "m"),
        new("RELATIVE_SPEED", Relative, true, "m/s"),
        new("RELATIVE_POSITION_R", RelativeState, true, "m"),
        new("RELATIVE_POSITION_T", RelativeState, true, "m"),
        new("RELATIVE_POSITION_N", RelativeState, true, "m"),
        new("RELATIVE_VELOCITY_R", RelativeState, true, "m/s"),
        new("RELATIVE_VELOCITY_T", RelativeState, true, "m/s"),
        new("RELATIVE_VELOCITY_N", RelativeState, true, "m/s"),
        new("START_SCREEN_PERIOD", Relative),
        new("STOP_SCREEN_PERIOD", Relative),
        new("SCREEN_VOLUME_FRAME", Relative),
        new("SCREEN_VOLUME_SHAPE", Relative),
        new("SCREEN_VOLUME_X", Relative, true, "m"),
        new("SCREEN_VOLUME_Y", Relative, true, "m"),
        new("SCREEN_VOLUME_Z", Relative, true, "m"),
        new("SCREEN_ENTRY_TIME", Relative),
        new("SCREEN_EXIT_TIME", Relative),
        new("COLLISION_PROBABILITY", Relative, true),
        new("COLLISION_PROBABILITY_METHOD", Relative),
        new("OBJECT", Metadata, Opens: "segment"),
        new("OBJECT_DESIGNATOR", Metadata),
        new("CATALOG_NAME", Metadata),
        new("OBJECT_NAME", Metadata),
        new("INTERNATIONAL_DESIGNATOR", Metadata),
        new("OBJECT_TYPE", Metadata),
        new("OPERATOR_CONTACT_POSITION", Metadata),
        new("OPERATOR_ORGANIZATION", Metadata),
        new("OPERATOR_PHONE", Metadata),
        new("OPERATOR_EMAIL", Metadata),
        new("EPHEMERIS_NAME", Metadata),
        new("COVARIANCE_METHOD", Metadata),
        new("MANEUVERABLE", Metadata),
        new("ORBIT_CENTER", Metadata),
        new("REF_FRAME", Metadata),
        new("GRAVITY_MODEL", Metadata),
        new("ATMOSPHERIC_MODEL", Metadata),
        new("N_BODY_PERTURBATIONS", Metadata),
        new("SOLAR_RAD_PRESSURE", Metadata),
        new("EARTH_TIDES", Metadata),
        new("INTRACK_THRUST", Metadata),
        new("TIME_LASTOB_START", OrbitDetermination),
        new("TIME_LASTOB_END", OrbitDetermination),
        new("RECOMMENDED_OD_SPAN", OrbitDetermination, true, "d"),
        new("ACTUAL_OD_SPAN", OrbitDetermination, true, "d"),
        new("OBS_AVAILABLE", OrbitDetermination),
        new("OBS_USED", OrbitDetermination),
        new("TRACKS_AVAILABLE", OrbitDetermination),
        new("TRACKS_USED", OrbitDetermination),
        new("RESIDUALS_ACCEPTED", OrbitDetermination, true, "%"),
        new("WEIGHTED_RMS", OrbitDetermination, true),
        new("AREA_PC", Additional, true, "m**2"),
        new("AREA_DRG", Additional, true, "m**2"),
        new("AREA_SRP", Additional, true, "m**2"),
        new("MASS", Additional, true, "kg"),
        new("CD_AREA_OVER_MASS", Additional, true, "m**2/kg"),
        new("CR_AREA_OVER_MASS", Additional, true, "m**2/kg"),
        new("THRUST_ACCELERATION", Additional, true, "m/s**2"),
        new("SEDR", Additional, true, "W/kg"),
        new("X", State, true, "km"),
        new("Y", State, true, "km"),
        new("Z", State, true, "km"),
        new("X_DOT", State, true, "km/s"),
        new("Y_DOT", State, true, "km/s"),
        new("Z_DOT", State, true, "km/s"),
        new("CR_R", Covariance, true, "m**2"),
        new("CT_R", Covariance, true, "m**2"),
        new("CT_T", Covariance, true, "m**2"),
        new("CN_R", Covariance, true, "m**2"),
        new("CN_T", Covariance, true, "m**2"),
        new("CN_N", Covariance, true, "m**2"),
        new("CRDOT_R", Covariance, true, "m**2/s"),
        new("CRDOT_T", Covariance, true, "m**2/s"),
        new("CRDOT_N", Covariance, true, "m**2/s"),
        new("CRDOT_RDOT", Covariance, true, "m**2/s**2"),
        new("CTDOT_R", Covariance, true, "m**2/s"),
        new("CTDOT_T", Covariance, true, "m**2/s"),
        new("CTDOT_N", Covariance, true, "m**2/s"),
        new("CTDOT_RDOT", Covariance, true, "m**2/s**2"),
        new("CTDOT_TDOT", Covariance, true, "m**2/s**2"),
        new("CNDOT_R", Covariance, true, "m**2/s"),
        new("CNDOT_T", Covariance, true, "m**2/s"),
        new("CNDOT_N", Covariance, true, "m**2/s"),
        new("CNDOT_RDOT", Covariance, true, "m**2/s**2"),
        new("CNDOT_TDOT", Covariance, true, "m**2/s**2"),
        new("CNDOT_NDOT", Covariance, true, "m**2/s**2"),
        new("CDRG_R", Covariance, true, "m**3/kg"),
        new("CDRG_T", Covariance, true, "m**3/kg"),
        new("CDRG_N", Covariance, true, "m**3/kg"),
        new("CDRG_RDOT", Covariance, true, "m**3/(kg*s)"),
        new("CDRG_TDOT", Covariance, true, "m**3/(kg*s)"),
        new("CDRG_NDOT", Covariance, true, "m**3/(kg*s)"),
        new("CDRG_DRG", Covariance, true, "m**4/kg**2"),
        new("CSRP_R", Covariance, true, "m**3/kg"),
        new("CSRP_T", Covariance, true, "m**3/kg"),
        new("CSRP_N", Covariance, true, "m**3/kg"),
        new("CSRP_RDOT", Covariance, true, "m**3/(kg*s)"),
        new("CSRP_TDOT", Covariance, true, "m**3/(kg*s)"),
        new("CSRP_NDOT", Covariance, true, "m**3/(kg*s)"),
        new("CSRP_DRG", Covariance, true, "m**4/kg**2"),
        new("CSRP_SRP", Covariance, true, "m**4/kg**2"),
        new("CTHR_R", Covariance, true, "m**2/s**2"),
        new("CTHR_T", Covariance, true, "m**2/s**2"),
        new("CTHR_N", Covariance, true, "m**2/s**2"),
        new("CTHR_RDOT", Covariance, true, "m**2/s**3"),
        new("CTHR_TDOT", Covariance, true, "m**2/s**3"),
        new("CTHR_NDOT", Covariance, true, "m**2/s**3"),
        new("CTHR_DRG", Covariance, true, "m**3/(kg*s**2)"),
        new("CTHR_SRP", Covariance, true, "m**3/(kg*s**2)"),
        new("CTHR_THR", Covariance, true, "m**2/s**4")
    ];

    private static readonly KvnTable Table = new("cdm", Keywords);

    /// <summary>The XML form of a CDM in the text form, or of several ones one after the other.</summary>
    internal static string ToXml(TextReader document) => Table.ToXml(document);

    /// <summary>The text form of a CDM, from the elements of its XML form.</summary>
    /// <exception cref="System.InvalidOperationException">The text form cannot hold a value of the message.</exception>
    internal static string Write(XElement message)
    {
        var writer = new KvnWriter(Table.Width);
        writer.Assignment(new KvnKeyword(Cdm.FormatId, ""), Cdm.Version);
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
            else if (Table.Find(name) is { } keyword)
            {
                writer.Assignment(keyword, element.Value);
            }
            else
            {
                Write(writer, element);
            }
        }
    }
}
