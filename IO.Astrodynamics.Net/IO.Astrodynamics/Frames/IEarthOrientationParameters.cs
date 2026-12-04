// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// Provides Earth Orientation Parameters (EOP) for precise frame transformations.
/// </summary>
public interface IEarthOrientationParameters
{
    /// <summary>
    /// Returns UT1-UTC in seconds at the given UTC epoch.
    /// </summary>
    /// <remarks>
    /// For an instant inside a UTC leap second, which no UTC label holds, the epoch given is the label of the second before
    /// (23:59:59.f of the day of the leap second), and UT1 is that label plus one second plus the value returned, as IAU SOFA
    /// <c>iauUtcut1</c> takes UT1 − UTC of the UTC day (#830): return the value of that day there, not one interpolated
    /// toward the next day, whose UT1 − UTC is one second more.
    /// </remarks>
    double GetDeltaUT1(Time utcEpoch);

    /// <summary>
    /// Returns polar motion x_p in radians at the given UTC epoch.
    /// </summary>
    /// <remarks>Not used by the library frames yet: the IAU chain stops at TIRS, there is no ITRS frame.</remarks>
    double GetXp(Time utcEpoch);

    /// <summary>
    /// Returns polar motion y_p in radians at the given UTC epoch.
    /// </summary>
    /// <remarks>Not used by the library frames yet: the IAU chain stops at TIRS, there is no ITRS frame.</remarks>
    double GetYp(Time utcEpoch);
}
