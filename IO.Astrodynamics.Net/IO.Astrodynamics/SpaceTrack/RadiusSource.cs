// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
namespace IO.Astrodynamics.SpaceTrack;

/// <summary>
/// Who gave the radius of an object written in the comments of a CDM.
/// </summary>
public enum RadiusSource
{
    /// <summary>The operator of the object gave it to the service.</summary>
    Operator,

    /// <summary>The service chose it for its computation.</summary>
    Service
}
