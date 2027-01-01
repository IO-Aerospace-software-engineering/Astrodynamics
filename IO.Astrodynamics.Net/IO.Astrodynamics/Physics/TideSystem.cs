// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The treatment of the permanent tide in a geoid (#998, the ISG keyword <c>tide system</c>) and in the C̄_20 of a gravity model
/// of the Earth (<see cref="Body.GeopotentialModelParameters.ForEarth(string, int, TideSystem, Body.GravitationalParameter, double)"/>,
/// the ICGEM keyword <c>tide_system</c>).
/// </summary>
/// <remarks>
/// The three geoids differ by a function of the latitude: zero tide − tide free = k (9.9 − 29.6 sin² φ) cm and mean
/// tide − tide free = (1 + k) (9.9 − 29.6 sin² φ) cm, k = 0.3 (Ekman, 1989, confirmed by S. Guillet, 2026-12-18). EGM2008
/// and NGA's grid are tide free, as ITRF and GNSS coordinates conventionally are. A gravity model is tide free or zero tide: its
/// C̄_20 differs by −4.2e-9.
/// </remarks>
public enum TideSystem
{
    /// <summary>The permanent tide and its deformation removed (ISG <c>tide-free</c>).</summary>
    TideFree,

    /// <summary>The permanent deformation kept, the tide potential removed (ISG <c>zero-tide</c>).</summary>
    ZeroTide,

    /// <summary>The permanent tide and its deformation kept (ISG <c>mean-tide</c>).</summary>
    MeanTide
}
