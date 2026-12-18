// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Body;

/// <summary>
/// The point of a body's surface below an observer, as CSPICE's <c>subpnt_c</c> defines it (#996): the two methods of
/// its ellipsoid. In <c>IO.Astrodynamics.Body</c>, an implicit using, beside the members that take it.
/// </summary>
public enum SubPointMethod
{
    /// <summary>
    /// <c>NEAR POINT/ELLIPSOID</c>: the point of the body's ellipsoid nearest the observer, below it along the normal;
    /// its geodetic longitude and latitude are those of the observer on the body's ellipsoid, the point a ground track
    /// draws on a map.
    /// </summary>
    NearPoint,

    /// <summary>
    /// <c>INTERCEPT/ELLIPSOID</c>: the point of the body's ellipsoid on the line from the observer to the body's centre;
    /// its planetocentric longitude and latitude are those of the observer.
    /// </summary>
    Intercept
}
