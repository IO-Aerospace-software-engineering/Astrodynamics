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
    /// The instant <paramref name="seconds"/> TT seconds after <paramref name="from"/> (#633): for a start tagged UTC,
    /// TAI, GPS or TT, its TT, exact in ticks, plus the seconds, a TT time; for a start tagged TDB, the TDB label the
    /// propagation gives TT₀ + <paramref name="seconds"/> (<see cref="PropagationTimeArgument.Tt"/>, <c>EpochAt</c>), the
    /// label of its outputs and of its attitude record, so that a sample reads the record at its own label, never a TT
    /// computed from the TDB label by a <see cref="Time"/> conversion, which rounds the offset TDB − TT to the tick.
    /// </summary>
    /// <remarks>
    /// Either form is a tick, within half a tick of TT₀ + <paramref name="seconds"/>: the label the propagation gives is
    /// not nearer that instant than the former <c>from.ToTT().AddSeconds(seconds)</c> (4.99e-8 s against 1.19e-8 s at
    /// worst over the 721 offsets of the test), it is the label the propagation reads. Every case of the suite starts at
    /// whole UTC seconds, where both forms are the same instant.
    /// </remarks>
    internal static Time After(in Time from, double seconds) =>
        from.Scale == TimeScale.TDB ? PropagationTimeArgument.Tt.EpochAt(from, seconds) : from.ToTT().AddSeconds(seconds);
}
