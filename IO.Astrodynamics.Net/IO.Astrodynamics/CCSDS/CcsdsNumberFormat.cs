// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// How the numbers of a message are written: <see cref="CcsdsWriteOptions.NumberFormat"/>.
/// </summary>
public enum CcsdsNumberFormat
{
    /// <summary>Each number in its shortest form that reads back to the same value, with an exponent where that form has one; the
    /// text form (KVN) holds 16 digits at most.</summary>
    Exact,

    /// <summary>
    /// The numbers of an OEM as the Spaceflight Safety Handbook of space-track.org asks for them (version 1.7, April 2023, page
    /// 23): the positions in km with 9 decimals (a micrometre), the velocities in km/s with 12 (a nanometre per second), without an
    /// exponent, and the covariances with 8 significant digits, as <c>3.3313494e-04</c>. The dates that are whole
    /// milliseconds are written with three decimals, and the creation date is cut to the millisecond.
    /// </summary>
    FixedDecimals
}
