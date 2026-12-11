// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// An atmospheric model that gives the densities of several altitudes at one geodetic latitude, longitude and epoch in
/// one call, for the derivative of the density in altitude of the drag partials (#956).
/// </summary>
internal interface IMultiAltitudeDensityModel : IGeodeticDensityModel
{
    /// <summary>
    /// The density at each altitude: the double of <see cref="IGeodeticDensityModel.GetDensity"/> at that altitude, the
    /// densities computed in the order of the altitudes.
    /// </summary>
    /// <param name="altitudes">Altitudes, in m.</param>
    /// <param name="geodeticLatitude">Geodetic latitude, in rad.</param>
    /// <param name="geodeticLongitude">Geodetic longitude, in rad.</param>
    /// <param name="epoch">Epoch.</param>
    /// <param name="densities">The densities, in kg/m³, as many as the altitudes.</param>
    /// <exception cref="ArgumentException"><paramref name="densities"/> does not hold as many values as
    /// <paramref name="altitudes"/>.</exception>
    void GetDensities(ReadOnlySpan<double> altitudes, double geodeticLatitude, double geodeticLongitude, in Time epoch,
        Span<double> densities);
}
