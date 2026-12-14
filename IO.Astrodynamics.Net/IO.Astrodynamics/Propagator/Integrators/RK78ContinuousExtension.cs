// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Integrators;

/// <summary>
/// The continuous extension of the Prince-Dormand RK8(7)13M step (<see cref="RK78ButcherTableau"/>): P. Stone's
/// interpolant of order 8, which evaluates 8 stages beyond the 13 of the step (#961, D1, decided by S. Guillet,
/// 2026-12-12).
/// </summary>
/// <remarks>
/// <para>
/// Stage 14 is f(t + h, y₁), its row of A the weights b of the step: within a segment it is the acceleration the next
/// accepted step stored at its start, so it is evaluated only for the last step of a segment. Stages 15 to 21 are evaluated
/// at <see cref="C"/>, each on stages 1 and 6 to 12, 14 and the earlier extra stages (<see cref="A"/>).
/// </para>
/// <para>
/// The state at θ ∈ [0, 1] of a step of h seconds from y₀ is the DOPRI form of 8 columns,
/// y₀ + θ(r₁ + θ̄(r₂ + θ(r₃ + θ̄(r₄ + θ(r₅ + θ̄(r₆ + θ(r₇ + θ̄ r₈))))))), θ̄ = 1 − θ, r_m = h Σᵢ D[i][m − 1] kᵢ over the 21
/// stages, for the position (kᵢ the velocities of the stages) and the velocity (kᵢ their accelerations) alike. The first three
/// columns follow from the step: r₁ = y₁ − y₀, r₂ = h f₀ − r₁, r₃ = 2 (y₁ − y₀) − h f₀ − h f₁. It is of order 8, y(1) = y₁,
/// and C¹ at both ends: y′(0) = h f₀ and y′(1) = h f(t + h, y₁), so the extensions of two consecutive steps join in position,
/// velocity and first derivative.
/// </para>
/// <para>
/// Source: P. Stone, Maple worksheets on interpolation for Runge-Kutta schemes, RKinterp8c.mws
/// (http://www.peterstone.name/Maplepgs/RKinterp.html), confirmed by S. Guillet, 2026-12-14; the coefficients as rklib (J. Williams,
/// BSD-3) carries them in <c>src/rklib_variable_dense.f90</c> (<c>rkdp87_dense_extra_stages</c>,
/// <c>rkdp87_dense_coefficients</c>), converted there from Stone's polynomial form to the DOPRI form in high-precision
/// arithmetic, read at 40 digits and written here as the nearest doubles. They meet the 200 order conditions up to order 8
/// with the tableau of <see cref="RK78ButcherTableau"/> (<c>RK78ContinuousExtensionTests</c>; the design of #961, M1).
/// </para>
/// </remarks>
internal static class RK78ContinuousExtension
{
    /// <summary>Stages beyond the 13 of the step: f(t + h, y₁) and the 7 of <see cref="C"/>.</summary>
    internal const int ExtraStages = 8;

    /// <summary>Stages of the extended step, the 13 of the step included.</summary>
    internal const int Stages = RK78ButcherTableau.Stages + ExtraStages;

    /// <summary>The fractions of the step of stages 15 to 21 (stage 14 is at c = 1).</summary>
    internal static readonly double[] C =
    {
        0.3110177634953864, 0.39, 0.075, 0.41, 0.4, 0.3, 0.67
    };

    /// <summary>
    /// The rows of A of stages 15 to 21: <c>A[s - 15][j - 1]</c> the coefficient of stage s on stage j, over the 21 stages
    /// (zero on stages 2 to 5, 13 and from s on).
    /// </summary>
    internal static readonly double[][] A =
    {
        // Stage 15
        new[]
        {
            0.04435331117999705, 0.0, 0.0, 0.0,
            0.0, 0.04364686831550275, 0.22146129090962013, 0.02408257402439058,
            -0.031803131381183, 0.008864429685322726, 0.0009993963109955243, 0.012008059994602286,
            0.0, -0.012595035543861663, 0.0, 0.0,
            0.0, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 16
        new[]
        {
            0.04460675166606287, 0.0, 0.0, 0.0,
            0.0, -0.010017179522769428, 0.2180133337532844, 0.13164355150766796,
            -0.10540774971877716, 0.03481381867357951, -0.0007424646830363418, 0.008834418216,
            0.0, -0.008750783908552131, 0.07700630401654032, 0.0,
            0.0, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 17
        new[]
        {
            0.039930206956539066, 0.0, 0.0, 0.0,
            0.0, 0.3107501798295948, 0.08046434929536454, -0.61575264230166,
            0.3903010728140841, -0.14220854115094056, 0.011780224817534673, 0.026896801493058075,
            0.0, -0.031690982798409234, -0.31451012605823003, 0.31903945710306464,
            0.0, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 18
        new[]
        {
            0.014505570475436647, 0.0, 0.0, 0.0,
            0.0, 0.03144536140911055, 0.037157832486576906, -0.02359517157110258,
            0.03920705621082224, -0.010986221654584792, -0.0008096822446841332, -0.0021632697016132573,
            0.0, 0.0026545216164602196, 0.2511562219208545, -0.06498542101960181,
            0.1364132020723255, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 19
        new[]
        {
            0.014463366184715927, 0.0, 0.0, 0.0,
            0.0, 0.031047511939223258, 0.036619088053982195, -0.023394789584668278,
            0.03879150732565195, -0.010908593973825246, -0.0008025266815048055, -0.0021352319456286973,
            0.0, 0.002622796236389625, 0.25344422748036266, -0.076435110004781,
            0.1366877549700824, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 20
        new[]
        {
            0.014548209279902127, 0.0, 0.0, 0.0,
            0.0, 0.03295833574477986, 0.03908142787627776, -0.02453625117065832,
            0.04093420165107695, -0.011393391166973682, -0.0008425286304615995, -0.002268675533978018,
            0.0, 0.0027782586367627324, 0.20011383815886763, -0.12713532379850168,
            0.13576189895290622, 0.0, 0.0, 0.0,
            0.0
        },
        // Stage 21
        new[]
        {
            0.06617091212153454, 0.0, 0.0, 0.0,
            0.0, 0.179928244057691, 0.36249500453189515, 0.07936089314877401,
            0.04850720370946593, 0.0711840038900111, 0.002113188147405873, -0.01383686274944341,
            0.0, 0.012582261009188475, -0.1802109810437444, 0.14335847395475979,
            -0.10165234077753807, 0.0, 0.0, 0.0,
            0.0
        },
    };

    /// <summary>
    /// The weights of the DOPRI form: <c>D[i - 1][m - 1]</c> the coefficient of stage i in column m (zero for stages 2 to 5);
    /// D[i][0] = bᵢ.
    /// </summary>
    internal static readonly double[][] D =
    {
        new[] { 0.041747491141530244, 0.9582525088584698, -0.9165050177169395, -10.675105472417018, 5.691786028593493, 43.91912066338726, -10.179135793795925, -63.12660810334738 },
        new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
        new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
        new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
        new[] { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 },
        new[] { -0.05545232861123931, 0.05545232861123931, -0.11090465722247862, 0.3449518777036079, 4.338661596866256, -6.463813607794334, -11.767369728721981, 16.181830167331743 },
        new[] { 0.2393128072011801, -0.2393128072011801, 0.4786256144023602, -1.4886913547186316, -18.724142200072947, 27.895553143514395, 50.78384179134132, -69.83510521525696 },
        new[] { 0.703510669403443, -0.703510669403443, 1.407021338806886, -4.376323456073096, -55.04358068937323, 82.00488513293557, 149.28985603127762, -205.29507882352496 },
        new[] { -0.7597596138144609, 0.7597596138144609, -1.5195192276289218, 4.726230835607267, 59.44457053222149, -88.56155644708328, -161.2262731721192, 221.70937355823318 },
        new[] { 0.6605630309222863, -0.6605630309222863, 1.3211260618445726, -4.109159408898925, -51.68330215065515, 76.99868364438589, 140.1760685016981, -192.76230681205024 },
        new[] { 0.15818748251012332, -0.15818748251012332, 0.31637496502024665, -0.9840356660876781, -12.376792330638358, 18.439160764556604, 33.568483772836125, -46.16150557936629 },
        new[] { -0.2381095387528628, 0.2381095387528628, -0.4762190775057256, 1.4812061918585018, 18.629996927220024, -27.755293876413273, -50.52849985947183, 69.48397324002676 },
        new[] { 0.25, -0.25, 0.5, -1.5551730934600085, -19.560321926620038, 29.14130826277069, 53.05173841850585, -72.95379009589483 },
        new[] { 0.0, 0.0, -1.0, 1.248095493190467, 8.96275986462856, -11.240052308346433, -19.510654770789166, 24.201088372450542 },
        new[] { 0.0, 0.0, 0.0, -115.23812078485449, -0.008161678854828193, 704.3462141070518, 10.248401587757034, -1226.3011655564526 },
        new[] { 0.0, 0.0, 0.0, 107.22274164686388, 0.0075939938736915786, -655.3554642403782, -9.535574758190636, 1141.005876876367 },
        new[] { 0.0, 0.0, 0.0, 17.745214990888602, 0.0012567954508379189, -108.46042014762511, -1.5781243936391418, 188.83488968900758 },
        new[] { 0.0, 0.0, 0.0, -249.91537329235084, -208.5560865731488, 3393.4770352097225, 1656.538945060444, -10766.176119682365 },
        new[] { 0.0, 0.0, 0.0, 191.29335703853977, 221.32585577526663, -3216.3231900996625, -1676.0479589693239, 10749.788320068612 },
        new[] { 0.0, 0.0, 0.0, 60.984244396808606, 12.765992865627755, -184.86962094099965, -21.60892130174864, -8.453163096986788 },
        new[] { 0.0, 0.0, 0.0, 3.2959400573999846, 34.783913169614614, -77.192549260022, -131.67482241605944, 239.85949099321564 },
    };

    /// <summary>
    /// The state at <paramref name="theta"/> ∈ [0, 1] of <paramref name="step"/>, from its extension
    /// <paramref name="extension"/>: the polynomial of degree 8 in θ, its first three columns from the step.
    /// </summary>
    internal static (Vector3 Position, Vector3 Velocity) Evaluate(in AcceptedStep step, RK78StepExtension extension,
        double theta)
    {
        double h = step.StepSizeSeconds;
        double rest = 1.0 - theta;
        var r1Position = step.EndPosition - step.StartPosition;
        var r1Velocity = step.EndVelocity - step.StartVelocity;
        var r2Position = step.StartVelocity * h - r1Position;
        var r2Velocity = step.StartAcceleration * h - r1Velocity;

        var position = extension.R7Position + extension.R8Position * rest;
        var velocity = extension.R7Velocity + extension.R8Velocity * rest;
        position = extension.R6Position + position * theta;
        velocity = extension.R6Velocity + velocity * theta;
        position = extension.R5Position + position * rest;
        velocity = extension.R5Velocity + velocity * rest;
        position = extension.R4Position + position * theta;
        velocity = extension.R4Velocity + velocity * theta;
        position = extension.R3Position + position * rest;
        velocity = extension.R3Velocity + velocity * rest;
        position = r2Position + position * theta;
        velocity = r2Velocity + velocity * theta;
        position = r1Position + position * rest;
        velocity = r1Velocity + velocity * rest;
        return (step.StartPosition + position * theta, step.StartVelocity + velocity * theta);
    }
}

/// <summary>
/// The extension of one accepted step (<see cref="RK78ContinuousExtension"/>): the columns r₃ to r₈ of its DOPRI form, in
/// position and velocity, r₁ and r₂ following from the step. Immutable, computed once at the first read inside the step and
/// published to its segment (#961, D2 and D3).
/// </summary>
internal sealed class RK78StepExtension
{
    internal RK78StepExtension(in Vector3 r3Position, in Vector3 r4Position, in Vector3 r5Position,
        in Vector3 r6Position, in Vector3 r7Position, in Vector3 r8Position, in Vector3 r3Velocity,
        in Vector3 r4Velocity, in Vector3 r5Velocity, in Vector3 r6Velocity, in Vector3 r7Velocity,
        in Vector3 r8Velocity)
    {
        R3Position = r3Position;
        R4Position = r4Position;
        R5Position = r5Position;
        R6Position = r6Position;
        R7Position = r7Position;
        R8Position = r8Position;
        R3Velocity = r3Velocity;
        R4Velocity = r4Velocity;
        R5Velocity = r5Velocity;
        R6Velocity = r6Velocity;
        R7Velocity = r7Velocity;
        R8Velocity = r8Velocity;
    }

    internal Vector3 R3Position { get; }
    internal Vector3 R4Position { get; }
    internal Vector3 R5Position { get; }
    internal Vector3 R6Position { get; }
    internal Vector3 R7Position { get; }
    internal Vector3 R8Position { get; }
    internal Vector3 R3Velocity { get; }
    internal Vector3 R4Velocity { get; }
    internal Vector3 R5Velocity { get; }
    internal Vector3 R6Velocity { get; }
    internal Vector3 R7Velocity { get; }
    internal Vector3 R8Velocity { get; }
}
