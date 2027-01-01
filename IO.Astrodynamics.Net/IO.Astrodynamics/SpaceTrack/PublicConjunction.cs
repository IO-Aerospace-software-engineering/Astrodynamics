// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// An encounter of the public list of space-track.org: its date, its distance and its probability.
/// </summary>
/// <remarks>
/// The list gives neither the position of the two objects nor their uncertainty, so nothing can be computed from it: the whole alert, a
/// <see cref="Ccsds.Cdm"/>, goes to the operator of the satellite.
/// </remarks>
public sealed record PublicConjunction
{
    internal PublicConjunction(Time tca, double missDistanceMeters, PublicConjunctionObject object1, PublicConjunctionObject object2)
    {
        Tca = tca;
        MissDistanceMeters = missDistanceMeters;
        Object1 = object1;
        Object2 = object2;
    }

    /// <summary>The number of the alert, <c>CDM_ID</c>; null when the list does not give it.</summary>
    public string? Id { get; internal init; }

    /// <summary>When the service wrote it, <c>CREATED</c>, in UTC; null when the list does not give it.</summary>
    public Time? CreationDate { get; internal init; }

    /// <summary>The date of the encounter, <c>TCA</c>, in UTC (an instant of a leap second in TAI).</summary>
    public Time Tca { get; }

    /// <summary>The distance at the encounter in m, <c>MIN_RNG</c>.</summary>
    public double MissDistanceMeters { get; }

    /// <summary>The probability of collision, <c>PC</c>; null when the list gives none, or a value that is not from 0 to 1.</summary>
    public double? CollisionProbability { get; internal init; }

    /// <summary>Whether the service calls the encounter urgent, <c>EMERGENCY_REPORTABLE</c>.</summary>
    public bool IsEmergencyReportable { get; internal init; }

    /// <summary>The first object of the list.</summary>
    public PublicConjunctionObject Object1 { get; }

    /// <summary>The second object of the list.</summary>
    public PublicConjunctionObject Object2 { get; }
}
