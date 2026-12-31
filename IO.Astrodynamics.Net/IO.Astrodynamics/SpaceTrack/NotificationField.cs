// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// A field of a maneuver notification that <see cref="ManeuverNotification"/> and <see cref="NotifiedManeuver"/> have no property
/// for, such as a coordinate of an optional state: kept as it was read, and written back as it is.
/// </summary>
/// <param name="Keyword">The keyword.</param>
/// <param name="Value">The text after the equals sign, its unit included.</param>
public sealed record NotificationField(string Keyword, string Value);
