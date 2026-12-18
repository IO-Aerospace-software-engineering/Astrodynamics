// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.TimeSystem;

/// <summary>
/// The Sun a local solar time is measured against (#1000).
/// </summary>
public enum SolarTimeKind
{
    /// <summary>
    /// The apparent Sun seen from the centre of the body (light time and stellar aberration, LT+S) in its body-fixed
    /// frame, as CSPICE <c>et2lst_c</c>: every body but the Sun.
    /// </summary>
    True,

    /// <summary>
    /// The mean Sun of UT1 (the IAU 1982 GMST relation, Aoki et al. 1982), which differs from the true one by the equation
    /// of time, up to about 16 min: the Earth only.
    /// </summary>
    Mean
}
