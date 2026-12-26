// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The interpolations of an OEM (CCSDS 502.0-B-3, table 5-3, <c>INTERPOLATION</c>), which read a state between two of its lines.
/// </summary>
public enum OemInterpolation
{
    /// <summary>A line between the two states around the epoch, for the position and for the velocity.</summary>
    Linear,

    /// <summary>The polynomial of a degree d through d + 1 positions, and that through the d + 1 velocities.</summary>
    Lagrange,

    /// <summary>The polynomial of a degree d = 2n − 1 through the positions of n states whose rate is their velocities; the
    /// velocity is its rate.</summary>
    Hermite
}
