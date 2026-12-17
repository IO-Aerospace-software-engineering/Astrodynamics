// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// Provides Earth Orientation Parameters (EOP) for precise frame transformations.
/// </summary>
/// <remarks>
/// <para>
/// The values returned are those to apply to the rotation (IERS Conventions 2010, Eq. 5.11): the daily values interpolated
/// plus the sub-daily variations, the ocean tides and the libration, which the IERS series leave out and
/// <see cref="IersEarthOrientationParameters"/> adds (#993). A provider that returns daily values alone gives a rotation
/// without them, up to 4.8 cm on the ground.
/// </para>
/// <para>
/// A frame built with a provider other than <see cref="NullEop"/> (<see cref="CirsFrame(IEarthOrientationParameters)"/>,
/// <see cref="TirsFrame(IEarthOrientationParameters)"/>, <see cref="ItrsFrame"/>) takes the IAU 2006/2000A
/// precession-nutation with the celestial pole offsets of <see cref="GetDX"/> and <see cref="GetDY"/>, the IERS
/// conventional rotation; <see cref="NullEop"/>, which means no data, keeps IAU 2006/2000B. A provider that wraps another
/// forwards <see cref="GetDX"/> and <see cref="GetDY"/>: their default, 0, drops the offsets (#993).
/// </para>
/// </remarks>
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
    /// <remarks>Read by <see cref="ItrsFrame"/>, the polar motion of its TIRS → ITRS step (#340).</remarks>
    double GetXp(Time utcEpoch);

    /// <summary>
    /// Returns polar motion y_p in radians at the given UTC epoch.
    /// </summary>
    /// <remarks>Read by <see cref="ItrsFrame"/>, the polar motion of its TIRS → ITRS step (#340).</remarks>
    double GetYp(Time utcEpoch);

    /// <summary>
    /// Returns the celestial pole offset dX in radians at the given UTC epoch: the observed CIP X minus that of the
    /// IAU 2006/2000A model (IERS Conventions 2010, §5.5.4), added to X by the frames built with this provider (#993).
    /// </summary>
    /// <remarks>0 by default: a provider without offsets gives the model's CIP.</remarks>
    double GetDX(Time utcEpoch) => 0.0;

    /// <summary>
    /// Returns the celestial pole offset dY in radians at the given UTC epoch: the observed CIP Y minus that of the
    /// IAU 2006/2000A model (IERS Conventions 2010, §5.5.4), added to Y by the frames built with this provider (#993).
    /// </summary>
    /// <remarks>0 by default: a provider without offsets gives the model's CIP.</remarks>
    double GetDY(Time utcEpoch) => 0.0;
}
