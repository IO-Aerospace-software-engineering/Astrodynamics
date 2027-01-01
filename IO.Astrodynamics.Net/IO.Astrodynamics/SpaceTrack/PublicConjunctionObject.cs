// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using IO.Astrodynamics.Ccsds;

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>One of the two objects of a <see cref="PublicConjunction"/>.</summary>
public sealed record PublicConjunctionObject
{
    internal PublicConjunctionObject(int noradCatalogId)
    {
        NoradCatalogId = noradCatalogId;
    }

    /// <summary>Its catalogue number, <c>SAT_1_ID</c>.</summary>
    public int NoradCatalogId { get; }

    /// <summary>Its name, <c>SAT_1_NAME</c>; null when the list does not give it.</summary>
    public string? Name { get; internal init; }

    /// <summary>What it is, <c>SAT1_OBJECT_TYPE</c>; null when the list does not say it, or with a word the library does not
    /// know.</summary>
    public ObjectType? ObjectType { get; internal init; }

    /// <summary>Its size seen by radar, <c>SAT1_RCS</c>; null when the list does not say it.</summary>
    public RadarSize? RadarSize { get; internal init; }

    /// <summary>The radius in m that the service used, <c>SAT_1_EXCL_VOL</c>; null when it is not given, or is not above 0. The service
    /// gives 5, 3 or 1 m to an object whose size it does not know.</summary>
    public double? ServiceRadiusMeters { get; internal init; }
}
