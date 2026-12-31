// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// What a trajectory sent to space-track.org is, which its file name says (<see cref="SpaceTrackFileNames.ForEphemeris"/>).
/// </summary>
public enum SpaceTrackEphemerisKind
{
    /// <summary><c>operational</c>: where the satellite will go, its maneuvers decided. One file for each satellite.</summary>
    Operational,

    /// <summary><c>special</c>: a maneuver under study, to be sent again as operational once decided.</summary>
    Special
}
