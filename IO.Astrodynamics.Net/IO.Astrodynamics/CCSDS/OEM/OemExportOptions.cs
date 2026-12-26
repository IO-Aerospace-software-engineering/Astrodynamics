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
    /// The <c>REF_FRAME</c> of the states: <see cref="CcsdsReferenceFrame.ICRF"/>, the default, <see cref="CcsdsReferenceFrame.GCRF"/>
    /// (the same axes), <see cref="CcsdsReferenceFrame.EME2000"/> (23 mas from them) or a name of the ITRF, the Earth's body-fixed
    /// frame of the process, in which the velocities are relative to the turning Earth. Another frame is refused.
    /// </summary>
    public CcsdsReferenceFrame ReferenceFrame { get; init; } = CcsdsReferenceFrame.ICRF;

    /// <summary>Whether the covariance of each state is written when the propagation has propagated it, in RTN; true by
    /// default.</summary>
    public bool IncludeCovariance { get; init; } = true;
}
