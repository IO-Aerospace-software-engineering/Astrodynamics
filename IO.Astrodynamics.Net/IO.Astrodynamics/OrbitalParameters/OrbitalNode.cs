// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.OrbitalParameters;

/// <summary>
/// A node of an orbit on the equator of its central body (#1000).
/// </summary>
public enum OrbitalNode
{
    /// <summary>The ascending node, where the orbit crosses the equator northward.</summary>
    Ascending,

    /// <summary>The descending node, where the orbit crosses the equator southward.</summary>
    Descending
}
