// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// The TT seconds between two epochs about the Earth, as the suite counts its elapsed times (spec.md section 3, the
/// time argument of the propagation, #501): <see cref="PropagationTimeArgument.Tt"/>, the tick-exact labels plus the
/// library's TDB − TT series in double.
/// </summary>
/// <remarks>
/// Never <c>(to.ToTT() - from.ToTT()).TotalSeconds</c>: a TDB label goes to TT with its offset TDB − TT rounded to
/// the 100 ns tick, so that its TT is off by up to half a tick (#625; up to a tick when the offset was truncated toward
/// zero, #630). Between two epochs tagged UTC, TAI or TT both expressions are exact in ticks.
/// </remarks>
internal static class TerrestrialSeconds
{
    /// <summary>The TT seconds from <paramref name="from"/> to <paramref name="to"/>, in any time frames.</summary>
    internal static double Between(in Time from, in Time to) => PropagationTimeArgument.Tt.SecondsBetween(from, to);

    /// <summary>
    /// The instant <paramref name="seconds"/> TT seconds after <paramref name="from"/>, built exactly in TT (#633): for a
    /// start tagged UTC, TAI, GPS or TT, its TT, exact in ticks, plus the seconds, a TT time; for a start tagged TDB, the
    /// TDB label the propagation gives TT₀ + <paramref name="seconds"/> (<see cref="PropagationTimeArgument.Tt"/>,
    /// <c>EpochAt</c>: the tick-exact label and the library's TDB − TT series in double), the inverse of
    /// <see cref="Between"/>, never a TT computed from the TDB label, whose offset TDB − TT a <see cref="Time"/> conversion
    /// rounds to the tick.
    /// </summary>
    /// <remarks>
    /// The seconds become the nearest tick, as every label of the propagation (<see cref="Time.AddSeconds"/>, #625). Before
    /// #633 a TDB start went through <c>from.ToTT()</c>, half a tick off at most; every case of the suite starts at whole
    /// UTC seconds, where both forms are the same instant.
    /// </remarks>
    internal static Time After(in Time from, double seconds) =>
        from.Scale == TimeScale.TDB ? PropagationTimeArgument.Tt.EpochAt(from, seconds) : from.ToTT().AddSeconds(seconds);
}
