// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// What <see cref="Body.Spacecraft.Spacecraft.ToOpm"/> writes: the name of the frame, and the blocks besides the state (D1 of
/// #668, lot L7: the three bools of <c>ToOpm</c> before 11.0.0), every one by default.
/// </summary>
public sealed record OpmExportOptions
{
    /// <summary>The options of every block, as <c>new()</c>.</summary>
    public static OpmExportOptions Default { get; } = new();

    /// <summary>
    /// The <c>REF_FRAME</c> of the message on the axes of the ICRF: <see cref="CcsdsReferenceFrame.GCRF"/>, for an orbit about the
    /// Earth only, or <see cref="CcsdsReferenceFrame.ICRF"/>, the same axes and the same values. Null, the default, follows the
    /// centre: <c>GCRF</c> about the Earth, <c>ICRF</c> about another body.
    /// </summary>
    /// <remarks>
    /// Ask for <c>ICRF</c> when the tool that reads the message does not know <c>GCRF</c>. An orbit given in another frame
    /// (<c>ECLIPJ2000</c>, ...) is written in its own frame by default, and turned to these axes when one of the two names is
    /// asked, with its covariance and its Keplerian elements; a maneuver keeps the frame its delta-V is in. Any other frame is
    /// refused by <see cref="Body.Spacecraft.Spacecraft.ToOpm"/>.
    /// </remarks>
    public CcsdsReferenceFrame? ReferenceFrame { get; init; }

    /// <summary>Whether the optional Keplerian elements of the state are written; true by default.</summary>
    /// <remarks>None are written for a state in a rotating frame (ITRF93, ...), whose elements are in ICRF, not in the frame
    /// the message names (#1131): ask for these axes by <see cref="ReferenceFrame"/>.</remarks>
    public bool IncludeKeplerianElements { get; init; } = true;

    /// <summary>Whether the spacecraft parameters (mass, areas, drag and radiation coefficients) are written; true by
    /// default.</summary>
    public bool IncludeSpacecraftParameters { get; init; } = true;

    /// <summary>Whether the maneuvers ignited by the epoch are written (all those executed for a spacecraft without
    /// propagated states); true by default.</summary>
    public bool IncludeManeuvers { get; init; } = true;
}
