// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
namespace IO.Astrodynamics.Frames;

/// <summary>
/// The precession-nutation matrix Q(t) of the CIO-based chain, GCRS → CIRS, by the model of the frame (#993): IAU 2006/2000B
/// for a frame without Earth orientation parameters (<see cref="NullEop"/>), as before; the IERS conventional IAU 2006/2000A
/// with the celestial pole offsets dX, dY for a frame built with any other provider.
/// </summary>
internal static class IauChain
{
    /// <summary>
    /// Whether a frame of the chain built with this provider takes the IERS conventional rotation (IAU 2006/2000A and the
    /// celestial pole offsets): every provider but <see cref="NullEop"/>, which means no data.
    /// </summary>
    internal static bool IsConventional(IEarthOrientationParameters eop) => eop is not NullEop;

    /// <summary>Q(t) of IAU 2006/2000B, the model of a frame without Earth orientation parameters, bit for bit as before.</summary>
    /// <param name="t">Julian centuries TT since J2000.0.</param>
    internal static Rotation3 Iau2000B(double t)
    {
        var (x, y) = Iau2006Model.CipXY(t);
        double s = Iau2006Model.CioLocator(t, x, y);
        return Iau2006Model.PrecessionNutation(x, y, s);
    }

    /// <summary>
    /// Q(t) of IAU 2006/2000A with the celestial pole offsets added to the CIP X, Y (IERS Conventions 2010, §5.5.4), the CIO
    /// locator s from the model's X, Y, as SOFA's <c>iauC2ixys</c> is used with offsets (s from X + dX, Y + dY differs by
    /// about 1e-12 rad); X, Y and s interpolated from the nodes of the frame (<see cref="CipNodes"/>, #1018).
    /// </summary>
    /// <param name="nodes">The CIP nodes of the frame.</param>
    /// <param name="t">Julian centuries TT since J2000.0.</param>
    /// <param name="dx">dX (rad).</param>
    /// <param name="dy">dY (rad).</param>
    internal static Rotation3 Conventional(CipNodes nodes, double t, double dx, double dy) => Conventional(nodes, t, dx, dy, out _);

    /// <summary>
    /// <see cref="Conventional(CipNodes, double, double, double)"/>, and the Q(t) of the model without the offsets from the
    /// same CIP (<see cref="CirsFrame"/>'s rate at the epoch).
    /// </summary>
    internal static Rotation3 Conventional(CipNodes nodes, double t, double dx, double dy, out Rotation3 model)
    {
        var (x, y, s) = nodes.At(t);
        model = Iau2006Model.PrecessionNutation(x, y, s);
        return Iau2006Model.PrecessionNutation(x + dx, y + dy, s);
    }

    /// <summary>Q(t) of IAU 2006/2000A without offsets, interpolated from the nodes (<see cref="CirsFrame"/>'s rate).</summary>
    internal static Rotation3 Model(CipNodes nodes, double t)
    {
        var (x, y, s) = nodes.At(t);
        return Iau2006Model.PrecessionNutation(x, y, s);
    }
}
