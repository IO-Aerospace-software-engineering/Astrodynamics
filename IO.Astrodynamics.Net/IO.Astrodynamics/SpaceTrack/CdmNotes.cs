// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.Ccsds;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// What a CDM of space-track.org, or of NASA, says outside the fields of the standard: the radii it used, the effect of the density
/// of the air, written in its comments, and the quality of its observations.
/// </summary>
/// <remarks>
/// The comments have no standard form: one whose name, unit or value is not one of those the library knows is left in
/// <see cref="CdmObjectNotes.Comments"/> and gives no value.
/// </remarks>
public sealed class CdmNotes
{
    private CdmNotes(Cdm cdm)
    {
        Comments = Array.AsReadOnly(cdm.Header.Comments.Concat(cdm.RelativeMetadataData.Comments).ToArray());
        CombinedHardBodyRadiusMeters = CdmCommentReader.Radius(Comments, "HBR", "Hard Body Radius", "Combined Hard Body Radius");
        Object1 = new CdmObjectNotes(cdm.Segments[0], cdm.RelativeMetadataData.TcaUtc);
        Object2 = new CdmObjectNotes(cdm.Segments[1], cdm.RelativeMetadataData.TcaUtc);
    }

    /// <summary>Reads the notes of a CDM.</summary>
    /// <param name="cdm">The CDM.</param>
    /// <returns>Its notes; the values it does not give are null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cdm"/> is null.</exception>
    public static CdmNotes Read(Cdm cdm)
    {
        ArgumentNullException.ThrowIfNull(cdm);
        return new CdmNotes(cdm);
    }

    /// <summary>The comments of the header and of the relative data, as written: those of the encounter.</summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>The radius of the two objects together in m, <c>HBR</c> among the comments of the encounter; null when it is not given,
    /// or is 0. It is not shared out between the objects.</summary>
    public double? CombinedHardBodyRadiusMeters { get; }

    /// <summary>The notes of the first object.</summary>
    public CdmObjectNotes Object1 { get; }

    /// <summary>The notes of the second object.</summary>
    public CdmObjectNotes Object2 { get; }
}
