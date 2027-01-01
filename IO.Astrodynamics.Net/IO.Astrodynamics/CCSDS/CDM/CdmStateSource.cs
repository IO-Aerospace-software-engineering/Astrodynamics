// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The message received that the state of an object of an encounter comes from, which the CDM of the encounter then names: whoever
/// reads it sees that the state is not one of the operator of the object, and how well the object was measured.
/// </summary>
/// <remarks>
/// The CDM says it in the comments of the object, and copies <see cref="OdParameters"/> under a comment that says so: they are the
/// measurements of the message, and nothing computes them again (<see cref="CdmExportOptions.ProtectedStateSource"/>,
/// <see cref="CdmExportOptions.SecondaryStateSource"/>).
/// </remarks>
public sealed record CdmStateSource
{
    private static readonly CdmOdParameters Nothing = new();

    private readonly CcsdsDate? _creationDate;

    /// <summary>Initializes a source.</summary>
    /// <param name="originator">Who wrote the message, <c>ORIGINATOR</c>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="originator"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="originator"/> is blank.</exception>
    public CdmStateSource(string originator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originator);
        Originator = originator.Trim();
    }

    /// <summary>Takes the source of an object from a CDM received.</summary>
    /// <param name="cdm">The CDM.</param>
    /// <param name="role">The object of the CDM.</param>
    /// <returns>Its originator, its date and the measurements of the object, without their comments.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="cdm"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="role"/> is neither of the two objects.</exception>
    /// <exception cref="ArgumentException">The CDM has no originator.</exception>
    public static CdmStateSource From(Cdm cdm, CdmObjectRole role)
    {
        ArgumentNullException.ThrowIfNull(cdm);
        if (role is not (CdmObjectRole.Object1 or CdmObjectRole.Object2))
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "The role is Object1 or Object2.");
        }

        if (string.IsNullOrWhiteSpace(cdm.Header.Originator))
        {
            throw new ArgumentException("The CDM has no originator.", nameof(cdm));
        }

        return new CdmStateSource(cdm.Header.Originator)
        {
            CreationDate = cdm.Header.CreationDateDate,
            OdParameters = cdm.Segments[(int)role].Data?.OdParameters is { } measured ? measured with { Comments = Nothing.Comments } : null
        };
    }

    /// <summary>Who wrote the message.</summary>
    public string Originator { get; }

    /// <summary>When it was written, <c>CREATION_DATE</c>, an unspecified kind taken as UTC; null when it is not known.</summary>
    public DateTime? CreationDateUtc
    {
        get => _creationDate?.Reading;
        init => _creationDate = CcsdsDate.FromReading(value);
    }

    /// <summary>The date of the message with the instant of a leap second (#616).</summary>
    internal CcsdsDate? CreationDate
    {
        init => _creationDate = value;
    }

    /// <summary>What the message says of the measurements of the object; null when it says nothing of them.</summary>
    public CdmOdParameters? OdParameters { get; init; }

    private string At => _creationDate is { } date ? $", {date.Format(CcsdsDates.ToUtc)}Z" : "";

    /// <summary>The comments of the object that say where its state comes from.</summary>
    internal IEnumerable<string> Comments => [$"State taken from the message received{At}", $"Originator of the message received: {Originator}"];

    /// <summary>The measurements as the CDM writes them, null without any.</summary>
    internal CdmOdParameters? Copied => OdParameters is { } measured && measured with { Comments = Nothing.Comments } != Nothing
        ? measured with { Comments = [$"Tracking data copied from the message received{At}", .. measured.Comments] }
        : null;
}
