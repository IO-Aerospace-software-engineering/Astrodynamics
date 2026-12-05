// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;

namespace IO.Astrodynamics.Propagator.Integrators;

/// <summary>
/// Prototype of the design of #904 (not for merge): the error norms of RK7(8) selected at run time, and counters of the
/// component that drives each accepted step. Defaults S0 and Y0 are the norms of main, bit for bit.
/// </summary>
/// <remarks>
/// <para>State norms (the error estimate e of a step from y0 to y1):</para>
/// <list type="bullet">
/// <item>S0: Hairer's per-component norm, |e_i| / (atol + rtol max(|y0_i|, |y1_i|)), infinity norm (main).</item>
/// <item>S1: the vector magnitude, |e_r| / (atol + rtol max(|r0|, |r1|)) and the same for v, Euclidean |e_r|.</item>
/// <item>S2: S1 with r and v relative to the dominant body (the largest point-mass acceleration at the segment
/// start among the central body and the third bodies of the ephemeris cache); S1 when it is the central body.</item>
/// <item>S3: S0 with each component relative to the dominant body; S0 when it is the central body.</item>
/// <item>S5: S0 when the central body dominates (bit for bit main), S2 otherwise.</item>
/// <item>S4: the change over the step, |e_r| / (atol + rtol |r1 − r0|), the same for v (the form of GMAT's
/// RSSStep).</item>
/// </list>
/// <para>Y norms (the embedded error of Y, each column scaled by its column scale):</para>
/// <list type="bullet">
/// <item>Y0: Hairer's per-entry norm on the scaled entries (main).</item>
/// <item>Y1: Y0 with the column scales |r0 − d0| and |v0 − dv0| relative to the dominant body (C2 (b) of #389).</item>
/// <item>Y2: each entry against atol + rtol times the largest scaled entry of its 3×3 block (a parameter column: its
/// three entries) over Y0 and Y1.</item>
/// <item>Y3: each 3-vector of a column (position rows, velocity rows), Euclidean error against atol + rtol times its
/// largest Euclidean norm over Y0 and Y1.</item>
/// </list>
/// </remarks>
internal static class ErrorNormPrototype
{
    /// <summary>The state norm, "S0" to "S4".</summary>
    internal static string State = Environment.GetEnvironmentVariable("P904_STATE") ?? "S5";

    /// <summary>The norm of Y, "Y0" to "Y3".</summary>
    internal static string Y = Environment.GetEnvironmentVariable("P904_Y") ?? "Y2";

    /// <summary>Accepted steps by the state component that drove the error (x, y, z, vx, vy, vz; for S1, S2, S4 the
    /// position vector counts as x and the velocity vector as vx).</summary>
    internal static readonly long[] StateDrivers = new long[6];

    /// <summary>Accepted steps whose error was driven by Y rather than by the state, by entry (row × n + column), up
    /// to 8 columns.</summary>
    internal static readonly long[] YDrivers = new long[48];

    /// <summary>Accepted steps.</summary>
    internal static long Accepted;

    /// <summary>The dominant body chosen at the last segment start, 0 for the central body.</summary>
    internal static int LastDominant;

    internal static bool UsesDominantBody => State is "S2" or "S3" or "S5" || Y == "Y1";

    internal static void Reset()
    {
        Array.Clear(StateDrivers);
        Array.Clear(YDrivers);
        Accepted = 0;
        LastDominant = 0;
    }
}
