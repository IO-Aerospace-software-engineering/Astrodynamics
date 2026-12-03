using System;
using IO.Astrodynamics.Frames;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// The inertial frame a case declares in <c>metadata.reference_frame</c>, by the names of spec.md section 2.1: ICRF (the
/// library's <see cref="Frame.ICRF"/>, SPICE's J2000), TEME and ECLIPJ2000.
/// </summary>
/// <remarks>
/// No golden depends on EME2000, which GMAT R2026a does not realise as the IAU frame (spec.md section 2): a case that
/// declares it, or SPICE's J2000, is an ERROR rather than a computation in ICRF that the report would not state (#456:
/// EME2000 and J2000 were mapped to ICRF without a word).
/// </remarks>
public static class FrameMapper
{
    /// <exception cref="ArgumentException">The name is not a frame of spec.md section 2.1 the runner maps.</exception>
    public static Frame Map(string frameName)
    {
        return frameName switch
        {
            "ICRF" => Frame.ICRF,
            "TEME" => Frame.TEME,
            "ECLIPJ2000" => Frame.ECLIPJ2000,
            _ => throw new ArgumentException(
                $"The reference frame '{frameName}' is not an inertial frame of spec.md section 2.1 (ICRF, TEME, ECLIPJ2000).")
        };
    }
}
