// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using System.Runtime.Intrinsics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Physics;

/// <summary>
/// The change of the Earth's gravity field by the solid Earth tide and the solid Earth pole tide, as corrections to the
/// normalized coefficients C̄_nm and S̄_nm of degree 2 to 4 (IERS Conventions 2010, IERS Technical Note 36, sections 6.2 and
/// 6.4; to be verified by S. Guillet).
/// </summary>
/// <remarks>
/// <para>
/// Step 1 (equations 6.6 and 6.7): the response of an anelastic Earth to the tidal potential of the Moon and the Sun, with the
/// nominal Love numbers of table 6.3, degree 2 and 3, and the change of degree 4 raised by the degree 2. Step 2 (equations
/// 6.8a and 6.8b): what the Love numbers of degree 2 lack at each tidal frequency, tables 6.5a (48 diurnal terms), 6.5b (21
/// zonal terms) and 6.5c (2 semidiurnal terms). The permanent part of the zonal tide (equations 6.13 and 6.14) is taken out
/// for a zero-tide model, whose C̄_20 already holds it.
/// </para>
/// <para>
/// The pole tide (section 6.4) is the response to the motion of the pole around its secular position
/// (x̄ = 55.0 + 1.677 t, ȳ = 320.5 + 3.460 t, in mas, t in years from 2000, the conventional pole of the 2018 update of the
/// Conventions), for axes that know the pole: an <see cref="ItrsFrame"/> of measured Earth orientation parameters.
/// The ocean tide and the ocean pole tide are not modelled.
/// </para>
/// <para>
/// The sums of step 2 over the tidal terms are written as a rotation by the sidereal time of sums whose periods are those of
/// the Delaunay arguments, 4.7 days and more; those, and the pole, are linear between nodes 3 h apart at fixed epochs, so a
/// value depends on its epoch alone. One instance belongs to one field, and is not thread-safe, as the field.
/// </para>
/// </remarks>
internal sealed class SolidEarthTide
{
    /// <summary>The highest degree the tide changes.</summary>
    internal const int Degree = 4;

    /// <summary>The coefficients of degree 0 to 4 in a flat triangular table.</summary>
    internal const int Size = 15;

    // Table 6.3, anelastic Earth: the real and imaginary parts of k_2m and the k+_2m of the degree 4; the real k_3m
    private const double K20 = 0.30190, K21 = 0.29830, K22 = 0.30102;
    private const double K21Im = -0.00144, K22Im = -0.00130;
    private const double K20Plus = -0.00089, K21Plus = -0.00080, K22Plus = -0.00057;
    private const double K30 = 0.093, K31 = 0.093, K32 = 0.093, K33 = 0.094;

    // Equation 6.14: the permanent part of the zonal tide, A0 H0 k20
    private const double PermanentC20 = 4.4228e-8 * -0.31460 * 0.30190;

    // Section 6.4: the amplitude of the pole tide, per arcsecond, and the phase of the anelastic response
    private const double PoleAmplitude = -1.333e-9;
    private const double PolePhase = 0.0115;

    private const double ArcsecondsPerRadian = 180.0 * 3600.0 / System.Math.PI;

    // The spacing of the nodes, 3 h
    private const double NodeSeconds = 10800.0;
    // The rate of the Greenwich mean sidereal time, in rad/s (Aoki et al., 1982)
    private const double SiderealRate = 1.002737909350795 * 2.0 * System.Math.PI / 86400.0;
    private const double SecondsPerCentury = 36525.0 * 86400.0;

    private static readonly double Sqrt5Half = System.Math.Sqrt(5.0) / 2.0;
    private static readonly double Sqrt15 = System.Math.Sqrt(15.0);
    private static readonly double Sqrt7Half = System.Math.Sqrt(7.0) / 2.0;
    private static readonly double Sqrt42Quarter = System.Math.Sqrt(42.0) / 4.0;
    private static readonly double Sqrt105Half = System.Math.Sqrt(105.0) / 2.0;
    private static readonly double Sqrt70Quarter = System.Math.Sqrt(70.0) / 4.0;

    private readonly double _permanentC20;

    // The two nodes around the last epoch, and the parameters their pole was read from
    private long _node = long.MinValue;
    private IEarthOrientationParameters _nodeParameters;
    private SlowTerms _before;
    private SlowTerms _after;

    /// <param name="tideSystem">Whether the C̄_20 of the model holds the permanent tide (<see cref="TideSystem.ZeroTide"/>) or not
    /// (<see cref="TideSystem.TideFree"/>).</param>
    internal SolidEarthTide(TideSystem tideSystem)
    {
        _permanentC20 = tideSystem == TideSystem.ZeroTide ? PermanentC20 : 0.0;
    }

    /// <summary>
    /// The coefficients at an epoch, those of the model plus the corrections, written into <paramref name="c"/> and
    /// <paramref name="s"/> at <see cref="GeodesyLegendreRecursion.Index"/> for the degrees 2 to 4; those of degree 0 and 1,
    /// which no tide changes, are not written.
    /// </summary>
    /// <param name="raisers">The Moon and the Sun from the centre of the Earth, in the body-fixed axes of the field.</param>
    /// <param name="moonRatio">The GM of the Moon over that of the model.</param>
    /// <param name="sunRatio">The GM of the Sun over that of the model.</param>
    /// <param name="referenceRadius">The reference radius of the model, in m.</param>
    /// <param name="epoch">The epoch.</param>
    /// <param name="axes">The body-fixed axes of the field, which give the pole where they know it.</param>
    /// <param name="staticC">The C̄_nm of the model, <see cref="Size"/> values or more, as the three others.</param>
    /// <param name="staticS">The S̄_nm of the model.</param>
    /// <param name="c">The C̄_nm at the epoch.</param>
    /// <param name="s">The S̄_nm at the epoch.</param>
    internal void Evaluate(in TideRaiserPositions raisers, double moonRatio, double sunRatio, double referenceRadius,
        in Time epoch, Frame axes, ReadOnlySpan<double> staticC, ReadOnlySpan<double> staticS, Span<double> c, Span<double> s)
    {
        staticC = staticC[..Size];
        staticS = staticS[..Size];
        c = c[..Size];
        s = s[..Size];

        // The corrections of degree 2, changed by the two steps and the pole tide; those of degree 3 and 4 by the first only
        var tide = Nominal(raisers, moonRatio, sunRatio, referenceRadius, staticC, staticS, c, s);
        AddFrequencyDependence(epoch, (axes as ItrsFrame)?.MeasuredParameters, ref tide);

        c[Index(2, 0)] = staticC[Index(2, 0)] + (tide.C20 - _permanentC20);
        s[Index(2, 0)] = staticS[Index(2, 0)];
        c[Index(2, 1)] = staticC[Index(2, 1)] + tide.C21;
        s[Index(2, 1)] = staticS[Index(2, 1)] + tide.S21;
        c[Index(2, 2)] = staticC[Index(2, 2)] + tide.C22;
        s[Index(2, 2)] = staticS[Index(2, 2)] + tide.S22;
    }

    // The corrections of degree 2
    private ref struct Degree2
    {
        internal double C20, C21, S21, C22, S22;
    }

    private static int Index(int n, int m) => GeodesyLegendreRecursion.Index(n, m);

    // Step 1, the Moon in the first lane and the Sun in the second, then their sum. With u the unit vector to a body,
    // P̄_nm(sin Φ) e^(-imλ) is a polynomial of u_z times (u_x - i u_y)^m
    private static Degree2 Nominal(in TideRaiserPositions raisers, double moonRatio, double sunRatio, double referenceRadius,
        ReadOnlySpan<double> staticC, ReadOnlySpan<double> staticS, Span<double> c, Span<double> s)
    {
        var one = Vector128<double>.One;
        var x = raisers.X;
        var y = raisers.Y;
        var z = raisers.Z;
        var r = Vector128.Sqrt(x * x + y * y + z * z);
        x /= r;
        y /= r;
        z /= r;
        var a = Vector128.Create(referenceRadius) / r;
        var cubed = Vector128.Create(moonRatio, sunRatio) * a * a * a;
        var f2 = cubed / 5.0;
        var f3 = cubed * a / 7.0;

        // (u_x - i u_y)^2 and (u_x - i u_y)^3
        var x2 = x * x - y * y;
        var y2 = -2.0 * x * y;
        var x3 = x2 * x + y2 * y;
        var y3 = y2 * x - x2 * y;

        // Degree 3, k_3m real
        var fiveZ2 = 5.0 * z * z;
        c[Index(3, 0)] = staticC[Index(3, 0)] + Vector128.Sum(K30 * f3 * Sqrt7Half * z * (fiveZ2 - 3.0 * one));
        s[Index(3, 0)] = staticS[Index(3, 0)];
        var p = K31 * f3 * Sqrt42Quarter * (fiveZ2 - one);
        c[Index(3, 1)] = staticC[Index(3, 1)] + Vector128.Sum(p * x);
        s[Index(3, 1)] = staticS[Index(3, 1)] + Vector128.Sum(p * y);
        p = K32 * f3 * Sqrt105Half * z;
        c[Index(3, 2)] = staticC[Index(3, 2)] + Vector128.Sum(p * x2);
        s[Index(3, 2)] = staticS[Index(3, 2)] - Vector128.Sum(p * y2);
        p = K33 * f3 * Sqrt70Quarter;
        c[Index(3, 3)] = staticC[Index(3, 3)] + Vector128.Sum(p * x3);
        s[Index(3, 3)] = staticS[Index(3, 3)] - Vector128.Sum(p * y3);

        // Degree 2, re + i im of each order, and the degree 4 it raises: ΔC̄ - i ΔS̄ = k (re + i im), with k_2m and k+_2m
        var re0 = f2 * Sqrt5Half * (3.0 * z * z - one);
        p = f2 * Sqrt15 * z;
        var re1 = p * x;
        var im1 = -p * y;
        p = f2 * Sqrt15 / 2.0;
        var re2 = p * x2;
        var im2 = p * y2;
        c[Index(4, 0)] = staticC[Index(4, 0)] + Vector128.Sum(K20Plus * re0);
        s[Index(4, 0)] = staticS[Index(4, 0)];
        c[Index(4, 1)] = staticC[Index(4, 1)] + Vector128.Sum(K21Plus * re1);
        s[Index(4, 1)] = staticS[Index(4, 1)] - Vector128.Sum(K21Plus * im1);
        c[Index(4, 2)] = staticC[Index(4, 2)] + Vector128.Sum(K22Plus * re2);
        s[Index(4, 2)] = staticS[Index(4, 2)] - Vector128.Sum(K22Plus * im2);
        c[Index(4, 3)] = staticC[Index(4, 3)];
        s[Index(4, 3)] = staticS[Index(4, 3)];
        c[Index(4, 4)] = staticC[Index(4, 4)];
        s[Index(4, 4)] = staticS[Index(4, 4)];
        return new Degree2
        {
            C20 = Vector128.Sum(K20 * re0),
            C21 = Vector128.Sum(K21 * re1 - K21Im * im1),
            S21 = -Vector128.Sum(K21 * im1 + K21Im * re1),
            C22 = Vector128.Sum(K22 * re2 - K22Im * im2),
            S22 = -Vector128.Sum(K22 * im2 + K22Im * re2)
        };
    }

    // Step 2 and the pole tide
    private void AddFrequencyDependence(in Time epoch, IEarthOrientationParameters parameters, ref Degree2 tide)
    {
        double seconds = epoch.ConvertTo(TimeScale.TDB).TimeSpanFromJ2000().TotalSeconds;
        double position = seconds / NodeSeconds;
        long node = (long)System.Math.Floor(position);
        if (node != _node || !ReferenceEquals(parameters, _nodeParameters))
        {
            bool next = node == _node + 1 && ReferenceEquals(parameters, _nodeParameters);
            _before = next ? _after : SlowTerms.At(node, parameters);
            _after = SlowTerms.At(node + 1, parameters);
            _node = node;
            _nodeParameters = parameters;
        }

        double w = position - node;
        double zonal = _before.Zonal + w * (_after.Zonal - _before.Zonal);
        double diurnalRe = _before.DiurnalRe + w * (_after.DiurnalRe - _before.DiurnalRe);
        double diurnalIm = _before.DiurnalIm + w * (_after.DiurnalIm - _before.DiurnalIm);
        double semiRe = _before.SemidiurnalRe + w * (_after.SemidiurnalRe - _before.SemidiurnalRe);
        double semiIm = _before.SemidiurnalIm + w * (_after.SemidiurnalIm - _before.SemidiurnalIm);

        // θ_g + π, from the node at the rate of the sidereal time
        var (sin, cos) = System.Math.SinCos(_before.SiderealAngle + SiderealRate * NodeSeconds * w);

        tide.C20 += zonal;

        // ΔC̄21 - i ΔS̄21 = -i e^(i(θ_g + π)) D
        double re = cos * diurnalRe - sin * diurnalIm;
        double im = cos * diurnalIm + sin * diurnalRe;
        tide.C21 += im;
        tide.S21 += re;

        // ΔC̄22 - i ΔS̄22 = e^(2i(θ_g + π)) E
        double cos2 = cos * cos - sin * sin, sin2 = 2.0 * sin * cos;
        tide.C22 += cos2 * semiRe - sin2 * semiIm;
        tide.S22 -= cos2 * semiIm + sin2 * semiRe;

        if (parameters != null)
        {
            // A node the parameters do not reach, within 3 h of their ends: the pole of the other one
            double m1Before = double.IsNaN(_before.M1) ? _after.M1 : _before.M1, m2Before = double.IsNaN(_before.M2) ? _after.M2 : _before.M2;
            double m1After = double.IsNaN(_after.M1) ? _before.M1 : _after.M1, m2After = double.IsNaN(_after.M2) ? _before.M2 : _after.M2;
            if (double.IsNaN(m1Before))
            {
                throw new InvalidOperationException(
                    $"The Earth orientation parameters do not give the pole at {epoch}, which the solid Earth pole tide needs.");
            }

            double m1 = m1Before + w * (m1After - m1Before), m2 = m2Before + w * (m2After - m2Before);
            tide.C21 += PoleAmplitude * (m1 + PolePhase * m2);
            tide.S21 += PoleAmplitude * (m2 - PolePhase * m1);
        }
    }

    // At a node: the sums over the tidal terms without the sidereal time, θ_g + π, and m1 and m2, the pole from its secular
    // position in arcseconds, NaN where the parameters do not reach the node
    private readonly record struct SlowTerms(double Zonal, double DiurnalRe, double DiurnalIm, double SemidiurnalRe,
        double SemidiurnalIm, double SiderealAngle, double M1, double M2)
    {
        internal static SlowTerms At(long node, IEarthOrientationParameters parameters)
        {
            double t = node * NodeSeconds / SecondsPerCentury;
            Span<double> arguments = stackalloc double[5];
            arguments[0] = Iau2006FundamentalArguments.MoonMeanAnomaly(t);
            arguments[1] = Iau2006FundamentalArguments.SunMeanAnomaly(t);
            arguments[2] = Iau2006FundamentalArguments.MoonMeanArgumentOfLatitude(t);
            arguments[3] = Iau2006FundamentalArguments.MeanElongation(t);
            arguments[4] = Iau2006FundamentalArguments.MoonAscendingNodeLongitude(t);

            var (zonal, _) = Sum(ZonalTerms, arguments);
            var (diurnalRe, diurnalIm) = Sum(DiurnalTerms, arguments);
            var (semiRe, semiIm) = Sum(SemidiurnalTerms, arguments);

            // UT1 taken as UTC, at most 0.9 s, 7e-5 rad on corrections of 5e-10
            var epoch = Time.J2000Tdb.AddSeconds(node * NodeSeconds);
            double angle = TemeFrame.Gmst82(Time.JulianDateJ2000, Ut1.DaysFromJ2000(epoch, 0.0)) + System.Math.PI;
            var (m1, m2) = Pole(epoch.ConvertTo(TimeScale.UTC), 100.0 * t, parameters);
            return new SlowTerms(zonal, diurnalRe, diurnalIm, semiRe, semiIm, angle, m1, m2);
        }

        // Σ (A + i B) e^(-i N · F), in 1e-12
        private static (double Re, double Im) Sum(TidalTerm[] terms, ReadOnlySpan<double> f)
        {
            double re = 0.0, im = 0.0;
            foreach (var term in terms)
            {
                var (sin, cos) = System.Math.SinCos(term.L * f[0] + term.Lp * f[1] + term.F * f[2] + term.D * f[3] + term.Om * f[4]);
                re += term.InPhase * cos + term.OutOfPhase * sin;
                im += term.OutOfPhase * cos - term.InPhase * sin;
            }

            return (re * 1e-12, im * 1e-12);
        }

        // Equation 6.22 with the secular pole of the 2018 update
        private static (double M1, double M2) Pole(in Time utc, double years, IEarthOrientationParameters parameters)
        {
            if (parameters == null)
            {
                return (0.0, 0.0);
            }

            EarthOrientationValues pole;
            try
            {
                pole = EarthOrientationValues.Of(parameters, utc);
            }
            catch (InvalidOperationException)
            {
                return (double.NaN, double.NaN);
            }

            return (pole.Xp * ArcsecondsPerRadian - (55.0 + 1.677 * years) * 1e-3,
                -(pole.Yp * ArcsecondsPerRadian - (320.5 + 3.460 * years) * 1e-3));
        }
    }

    // A tidal term: the multipliers of the Delaunay arguments l, l', F, D, Ω, and the amplitudes in phase and out of phase of
    // the correction, in 1e-12
    private readonly record struct TidalTerm(int L, int Lp, int F, int D, int Om, double InPhase, double OutOfPhase);

    // Table 6.5a, by Doodson number
    private static readonly TidalTerm[] DiurnalTerms =
    {
        new( 2,  0,  2,  0,  2,   -0.1,   0.0), // 125,755 2Q₁
        new( 0,  0,  2,  2,  2,   -0.1,   0.0), // 127,555 σ₁
        new( 1,  0,  2,  0,  1,   -0.1,   0.0), // 135,645
        new( 1,  0,  2,  0,  2,   -0.7,   0.1), // 135,655 Q₁
        new(-1,  0,  2,  2,  2,   -0.1,   0.0), // 137,455 ρ₁
        new( 0,  0,  2,  0,  1,   -1.3,   0.1), // 145,545
        new( 0,  0,  2,  0,  2,   -6.8,   0.6), // 145,555 O₁
        new( 0,  0,  0,  2,  0,    0.1,   0.0), // 147,555 τ₁
        new( 1,  0,  2, -2,  2,    0.1,   0.0), // 153,655 Nτ₁
        new(-1,  0,  2,  0,  1,    0.1,   0.0), // 155,445
        new(-1,  0,  2,  0,  2,    0.4,   0.0), // 155,455 Lk₁
        new( 1,  0,  0,  0,  0,    1.3,  -0.1), // 155,655 No₁
        new( 1,  0,  0,  0,  1,    0.3,   0.0), // 155,665
        new(-1,  0,  0,  2,  0,    0.3,   0.0), // 157,455 χ₁
        new(-1,  0,  0,  2,  1,    0.1,   0.0), // 157,465
        new( 0,  1,  2, -2,  2,   -1.9,   0.1), // 162,556 π₁
        new( 0,  0,  2, -2,  1,    0.5,   0.0), // 163,545
        new( 0,  0,  2, -2,  2,  -43.4,   2.9), // 163,555 P₁
        new( 0, -1,  2, -2,  2,    0.6,   0.0), // 164,554
        new( 0,  1,  0,  0,  0,    1.6,  -0.1), // 164,556 S₁
        new(-2,  0,  2,  0,  1,    0.1,   0.0), // 165,345
        new( 0,  0,  0,  0, -2,    0.1,   0.0), // 165,535
        new( 0,  0,  0,  0, -1,   -8.8,   0.5), // 165,545
        new( 0,  0,  0,  0,  0,  470.9, -30.2), // 165,555 K₁
        new( 0,  0,  0,  0,  1,   68.1,  -4.6), // 165,565
        new( 0,  0,  0,  0,  2,   -1.6,   0.1), // 165,575
        new(-1,  0,  0,  1,  0,    0.1,   0.0), // 166,455
        new( 0, -1,  0,  0, -1,   -0.1,   0.0), // 166,544
        new( 0, -1,  0,  0,  0,  -20.6,  -0.3), // 166,554 ψ₁
        new( 0,  1, -2,  2, -2,    0.3,   0.0), // 166,556
        new( 0, -1,  0,  0,  1,   -0.3,   0.0), // 166,564
        new(-2,  0,  0,  2,  0,   -0.2,   0.0), // 167,355
        new(-2,  0,  0,  2,  1,   -0.1,   0.0), // 167,365
        new( 0,  0, -2,  2, -2,   -5.0,   0.3), // 167,555 φ₁
        new( 0,  0, -2,  2, -1,    0.2,   0.0), // 167,565
        new( 0, -1, -2,  2, -2,   -0.2,   0.0), // 168,554
        new( 1,  0,  0, -2,  0,   -0.5,   0.0), // 173,655 θ₁
        new( 1,  0,  0, -2,  1,   -0.1,   0.0), // 173,665
        new(-1,  0,  0,  0, -1,    0.1,   0.0), // 175,445
        new(-1,  0,  0,  0,  0,   -2.1,   0.1), // 175,455 J₁
        new(-1,  0,  0,  0,  1,   -0.4,   0.0), // 175,465
        new( 0,  0,  0, -2,  0,   -0.2,   0.0), // 183,555 So₁
        new(-2,  0,  0,  0,  0,   -0.1,   0.0), // 185,355
        new( 0,  0, -2,  0, -2,   -0.6,   0.0), // 185,555 Oo₁
        new( 0,  0, -2,  0, -1,   -0.4,   0.0), // 185,565
        new( 0,  0, -2,  0,  0,   -0.1,   0.0), // 185,575
        new(-1,  0, -2,  0, -2,   -0.1,   0.0), // 195,455 ν₁
        new(-1,  0, -2,  0, -1,   -0.1,   0.0), // 195,465
    };

    // Table 6.5b
    private static readonly TidalTerm[] ZonalTerms =
    {
        new( 0,  0,  0,  0,  1,   16.6,  -6.7), // 55,565
        new( 0,  0,  0,  0,  2,   -0.1,   0.1), // 55,575
        new( 0, -1,  0,  0,  0,   -1.2,   0.8), // 56,554 Sa
        new( 0,  0, -2,  2, -2,   -5.5,   4.3), // 57,555 Ssa
        new( 0,  0, -2,  2, -1,    0.1,  -0.1), // 57,565
        new( 0, -1, -2,  2, -2,   -0.3,   0.2), // 58,554
        new( 1,  0,  0, -2,  0,   -0.3,   0.7), // 63,655 Msm
        new(-1,  0,  0,  0, -1,    0.1,  -0.2), // 65,445
        new(-1,  0,  0,  0,  0,   -1.2,   3.7), // 65,455 Mm
        new(-1,  0,  0,  0,  1,    0.1,  -0.2), // 65,465
        new( 1,  0, -2,  0, -2,    0.1,  -0.2), // 65,655
        new( 0,  0,  0, -2,  0,    0.0,   0.6), // 73,555 Msf
        new(-2,  0,  0,  0,  0,    0.0,   0.3), // 75,355
        new( 0,  0, -2,  0, -2,    0.6,   6.3), // 75,555 Mf
        new( 0,  0, -2,  0, -1,    0.2,   2.6), // 75,565
        new( 0,  0, -2,  0,  0,    0.0,   0.2), // 75,575
        new( 1,  0, -2, -2, -2,    0.1,   0.2), // 83,655 Mstm
        new(-1,  0, -2,  0, -2,    0.4,   1.1), // 85,455 Mtm
        new(-1,  0, -2,  0, -1,    0.2,   0.5), // 85,465
        new( 0,  0, -2, -2, -2,    0.1,   0.2), // 93,555 Msqm
        new(-2,  0, -2,  0, -2,    0.1,   0.1), // 95,355 Mqm
    };

    // Table 6.5c
    private static readonly TidalTerm[] SemidiurnalTerms =
    {
        new( 1,  0,  2,  0,  2,   -0.3,   0.0), // 245,655 N₂
        new( 0,  0,  2,  0,  2,   -1.2,   0.0), // 255,555 M₂
    };
}
