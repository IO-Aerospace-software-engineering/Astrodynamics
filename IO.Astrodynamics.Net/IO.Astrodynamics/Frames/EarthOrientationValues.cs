// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The Earth orientation parameters of one epoch, read once by the frames of the IAU chain (#993): x_p, y_p, dX, dY in
/// radians and UT1 − UTC in seconds, as the getters of <see cref="IEarthOrientationParameters"/> give them.
/// </summary>
internal readonly record struct EarthOrientationValues(double Xp, double Yp, double DeltaUt1, double DX, double DY)
{
    /// <summary>
    /// The values of a provider at a UTC epoch: <see cref="IersEarthOrientationParameters"/> in one read (its sub-daily
    /// terms evaluated once), any other provider through its getters.
    /// </summary>
    internal static EarthOrientationValues Of(IEarthOrientationParameters eop, Time utcEpoch) =>
        eop is IersEarthOrientationParameters iers
            ? iers.Read(utcEpoch)
            : new EarthOrientationValues(eop.GetXp(utcEpoch), eop.GetYp(utcEpoch), eop.GetDeltaUT1(utcEpoch), eop.GetDX(utcEpoch),
                eop.GetDY(utcEpoch));

    /// <summary>
    /// UT1 − UTC and the celestial pole offsets of a provider at a UTC epoch, what <see cref="TirsFrame"/> reads:
    /// <see cref="IersEarthOrientationParameters"/> in one read, any other provider through those three getters alone, its
    /// pole not read (x_p, y_p 0 in the result).
    /// </summary>
    internal static EarthOrientationValues Ut1AndOffsetsOf(IEarthOrientationParameters eop, Time utcEpoch) =>
        eop is IersEarthOrientationParameters iers
            ? iers.Read(utcEpoch)
            : new EarthOrientationValues(0.0, 0.0, eop.GetDeltaUT1(utcEpoch), eop.GetDX(utcEpoch), eop.GetDY(utcEpoch));

    /// <summary>
    /// The celestial pole offsets of a provider at a UTC epoch, what <see cref="CirsFrame"/> reads:
    /// <see cref="IersEarthOrientationParameters"/> in one read, any other provider through <c>GetDX</c> and <c>GetDY</c>
    /// alone.
    /// </summary>
    internal static (double DX, double DY) OffsetsOf(IEarthOrientationParameters eop, Time utcEpoch)
    {
        if (eop is IersEarthOrientationParameters iers)
        {
            var values = iers.Read(utcEpoch);
            return (values.DX, values.DY);
        }

        return (eop.GetDX(utcEpoch), eop.GetDY(utcEpoch));
    }
}
