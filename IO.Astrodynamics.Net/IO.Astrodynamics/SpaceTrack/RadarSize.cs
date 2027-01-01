// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
namespace IO.Astrodynamics.SpaceTrack;

/// <summary>The size of an object seen by radar, as space-track.org classes it (<c>RCS_SIZE</c> of its catalogue).</summary>
public enum RadarSize
{
    /// <summary>A radar cross section under 0.1 m², <c>SMALL</c>.</summary>
    Small,

    /// <summary>A radar cross section from 0.1 m² to 1 m², <c>MEDIUM</c>.</summary>
    Medium,

    /// <summary>A radar cross section over 1 m², <c>LARGE</c>.</summary>
    Large
}
