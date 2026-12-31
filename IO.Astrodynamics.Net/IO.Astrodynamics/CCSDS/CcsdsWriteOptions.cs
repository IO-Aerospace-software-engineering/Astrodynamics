// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// How <c>Save</c>, <c>ToXml</c> and <c>ToKvn</c> of the CCSDS messages (<see cref="Oem"/>, <see cref="Omm"/>, <see cref="Opm"/>,
/// <see cref="Cdm"/>) write a message (R22 of #668, D1's options of the CCSDS write, decided by S. Guillet, 2026-11-19).
/// </summary>
public sealed record CcsdsWriteOptions
{
    /// <summary>The options of the default output, as <c>new()</c>.</summary>
    public static CcsdsWriteOptions Default { get; } = new();

    /// <summary>
    /// Whether the message is validated for content, as its <c>Validate()</c> does, before it is written; true by default.
    /// An error throws the validation exception of the message type and writes nothing. Before 11.0.0 <c>ToXml</c> and the
    /// CDM writers did not validate.
    /// </summary>
    public bool ValidateContent { get; init; } = true;

    /// <summary>
    /// The form <c>Save</c> writes, <see cref="CcsdsFormat.Xml"/> by default; <c>ToXml</c> and <c>ToKvn</c> do not read it. The
    /// <see cref="Omm"/>, which has no text form in this library, throws <see cref="System.ArgumentException"/> for
    /// <see cref="CcsdsFormat.Kvn"/>.
    /// </summary>
    public CcsdsFormat Format { get; init; } = CcsdsFormat.Xml;

    /// <summary>
    /// How the numbers are written, in both forms, <see cref="CcsdsNumberFormat.Exact"/> by default. A message other than the
    /// <see cref="Oem"/> throws <see cref="System.ArgumentException"/> for <see cref="CcsdsNumberFormat.FixedDecimals"/>.
    /// </summary>
    public CcsdsNumberFormat NumberFormat { get; init; } = CcsdsNumberFormat.Exact;

    /// <summary>Whether the XML form is wrapped in an <c>&lt;ndm&gt;</c> container; true by default.</summary>
    public bool WrapInNdmContainer { get; init; } = true;

    /// <summary>Whether the XML is indented; true by default.</summary>
    public bool Indent { get; init; } = true;
}
