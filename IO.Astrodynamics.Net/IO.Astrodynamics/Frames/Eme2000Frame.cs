// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Frames;

/// <summary>
/// The mean equator and equinox of J2000, the <c>EME2000</c> of the CCSDS messages, which <c>J2000</c> names too: the ICRF turned by the constant frame
/// bias of IAU 2006, 23.147 mas (0.76 m at 6 778 km, 4.73 m at 42 164 km).
/// </summary>
/// <remarks>
/// Internal: the frame of the values a message gives or holds in EME2000, which the library turns to
/// <see cref="Frame.ICRF"/> when it reads them (choice E of the design of #1097, decided by S. Guillet, 2026-12-26). No state
/// the library returns is in it. SPICE has no such frame: its <c>J2000</c> is the ICRF.
/// </remarks>
internal sealed class Eme2000Frame : Frame
{
    /// <summary>The one instance: the frame has no data of its own.</summary>
    internal static readonly Eme2000Frame Instance = new();

    // EME2000 -> ICRF, the transpose of the bias matrix B (GCRS -> mean equator and equinox of J2000)
    private static readonly Quaternion ToIcrf = Iau2006Model.FrameBias().Transpose().ToQuaternion();

    private Eme2000Frame() : base("EME2000")
    {
    }

    /// <inheritdoc />
    /// <remarks>The same rotation at every epoch, with no angular velocity.</remarks>
    public override StateOrientation GetStateOrientationToIcrf(Time epoch) => new(ToIcrf, Vector3.Zero, epoch, this);
}
