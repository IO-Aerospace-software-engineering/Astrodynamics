// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// What <see cref="Body.Spacecraft.Spacecraft.ToOem"/> writes: who sends the message, the frame of its states and their covariances.
/// </summary>
public sealed record OemExportOptions
{
    /// <summary>The options of the default message, as <c>new()</c>.</summary>
    public static OemExportOptions Default { get; } = new();

    /// <summary>The <c>ORIGINATOR</c> of the message, the country or operator that sends it;
    /// <c>IO.Astrodynamics</c> by default.</summary>
    public string Originator { get; init; } = "IO.Astrodynamics";

    /// <summary>
    /// The <c>REF_FRAME</c> of the states. Null, the default, follows the centre: <see cref="CcsdsReferenceFrame.GCRF"/> about the
    /// Earth, <see cref="CcsdsReferenceFrame.ICRF"/>, the same axes, about another body. A frame given is written as given:
    /// one of these two, <see cref="CcsdsReferenceFrame.EME2000"/> (23 mas from them) or a name of the ITRF, the Earth's body-fixed
    /// frame of the process, in which the velocities are relative to the turning Earth. Another frame is refused, and so are
    /// <c>GCRF</c> and the ITRF about another body than the Earth.
    /// </summary>
    public CcsdsReferenceFrame? ReferenceFrame { get; init; }

    /// <summary>Whether the covariance of each state is written when the propagation has propagated it, in RTN; true by
    /// default.</summary>
    public bool IncludeCovariance { get; init; } = true;

    /// <summary>
    /// Whether the dates of the message are whole milliseconds, each state computed at the date written; false by default, where
    /// they are those of the step to 100 ns. The window then starts at the first whole millisecond inside it and ends at the
    /// last one, and a maneuver between two of them ends a block at the one before it and starts the next block at the one after
    /// it, instead of the same date for both: a block that holds fewer than two of them is left out.
    /// <see cref="CcsdsNumberFormat.FixedDecimals"/> then writes the dates with three decimals.
    /// </summary>
    public bool MillisecondDates { get; init; }
}
