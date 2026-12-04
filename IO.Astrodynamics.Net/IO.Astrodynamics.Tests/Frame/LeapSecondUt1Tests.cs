// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;
using Xunit;

namespace IO.Astrodynamics.Tests.Frame;

/// <summary>
/// UT1 of <see cref="TirsFrame"/> and <see cref="TemeFrame"/> across the leap second 2016-12-31T23:59:60 UTC (#830, LS1),
/// against IAU SOFA (release 2023-10-11, <c>tools/sofa_reference/leap_ut1_ref.c</c>): UT1 by <c>iauUtcut1</c> (UT1 = TAI +
/// (UT1 − UTC) − (TAI − UTC of the UTC day)) and ERA by <c>iauEra00</c>, for UT1 − UTC of none (<see cref="NullEop"/>) and
/// of the leap second's step (−0.6 s on 2016-12-31, +0.4 s from 2017-01-01). Before #830, UT1 inside the leap second was
/// the UTC label of the second before, one second of Earth rotation early (465 m at the equator).
/// </summary>
public class LeapSecondUt1Tests
{
    // TAI seconds after 2017-01-01T00:00:00 TAI, UT1 − UTC (s), UT1 seconds after 2016-12-31T23:59:59 UT1, ERA (rad)
    private static readonly double[][] Sofa =
    [
        [35.00, 0.0, 0.000000000, 1.75607948850546336e+00],
        [35.50, 0.0, 0.500000000, 1.75611594908117752e+00],
        [36.00, 0.0, 1.000000000, 1.75615240965693431e+00],
        [36.25, 0.0, 1.250000000, 1.75617063994478428e+00],
        [36.50, 0.0, 1.500000000, 1.75618887023267689e+00],
        [36.75, 0.0, 1.750000000, 1.75620710052052686e+00],
        [37.00, 0.0, 1.000000000, 1.75615240965693431e+00],
        [37.50, 0.0, 1.500000000, 1.75618887023267689e+00],
        [38.00, 0.0, 2.000000000, 1.75622533080839105e+00],
        [35.00, -0.6, -0.600000000, 1.75603573581459216e+00],
        [35.50, -0.6, -0.100000000, 1.75607219639030632e+00],
        [36.00, -0.6, 0.400000000, 1.75610865696604890e+00],
        [36.25, -0.6, 0.650000000, 1.75612688725391308e+00],
        [36.50, -0.6, 0.900000000, 1.75614511754176306e+00],
        [36.75, -0.6, 1.150000000, 1.75616334782962724e+00],
        [37.00, 0.4, 1.400000000, 1.75618157811751985e+00],
        [37.50, 0.4, 1.900000000, 1.75621803869323401e+00],
        [38.00, 0.4, 2.400000000, 1.75625449926897659e+00],
    ];

    public static TheoryData<int> Rows()
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Sofa.Length; i++) data.Add(i);
        return data;
    }

    /// <summary>UT1 − UTC of a leap second: −0.6 s on the UTC day 2016-12-31, +0.4 s from 2017-01-01.</summary>
    private sealed class LeapSecondStep : IEarthOrientationParameters
    {
        public double GetDeltaUT1(TimeSystem.Time utcEpoch) => utcEpoch.DateTime.Year == 2016 ? -0.6 : 0.4;
        public double GetXp(TimeSystem.Time utcEpoch) => 0.0;
        public double GetYp(TimeSystem.Time utcEpoch) => 0.0;
    }

    private static TimeSystem.Time Tai(double seconds) => TimeSystem.Time.Parse("2017-01-01T00:00:00 TAI").AddSeconds(seconds);

    private static IEarthOrientationParameters Eop(double deltaUt1) => deltaUt1 == 0.0 ? NullEop.Instance : new LeapSecondStep();

    [Theory]
    [MemberData(nameof(Rows))]
    public void Ut1_Sofa(int row)
    {
        var (tai, deltaUt1, ut1Seconds) = (Sofa[row][0], Sofa[row][1], Sofa[row][2]);
        double origin = new TimeSystem.Time(2016, 12, 31, 23, 59, 59, TimeScale.UTC).DaysFromJ2000();
        // The instant in TAI and in TDB (its TDB label 50 ns at most away)
        foreach (var date in new[] { Tai(tai), Tai(tai).ToTdb() })
        {
            double seconds = (Ut1.DaysFromJ2000(date, Eop(deltaUt1)) - origin) * 86400.0;
            // Days from J2000 of about 6209 in double: 1.1e-7 s of resolution, the TDB label 5e-8 s
            Assert.Equal(ut1Seconds, seconds, 3e-7);
        }
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Tirs_EarthRotationAngle_Sofa(int row)
    {
        // The rotation of TIRS from TAI 35 s to the row's instant is Rz of the ERA difference: Q(t) moves by about 1e-13 rad
        // in 3 s
        var (tai, deltaUt1, era) = (Sofa[row][0], Sofa[row][1], Sofa[row][3]);
        int first = deltaUt1 == 0.0 ? 0 : 9;
        var frame = new TirsFrame(Eop(deltaUt1));
        var reference = frame.GetStateOrientationToIcrf(Tai(Sofa[first][0])).Rotation;
        var at = frame.GetStateOrientationToIcrf(Tai(tai)).Rotation;
        var relative = reference.Conjugate() * at;
        double angle = 2.0 * System.Math.Atan2(relative.VectorPart.Z, relative.W);
        // The UT1 days from J2000 in double (about 6209 days, one ulp 7.9e-8 s, 5.7e-12 rad of ERA) at each of the two
        // epochs: 1.2e-11 rad; the defect was one second of rotation, 7.29e-5 rad (measured on Linux: 3e-12 rad at most)
        Assert.Equal(era - Sofa[first][3], angle, 1.2e-11);
    }

    [Fact]
    public void Teme_AcrossTheLeapSecond_ContinuousAtThePrecessionRate()
    {
        // TEME -> ICRF is Q^T Rz(ERA - GMST82): UT1 moves it only at the precession rate (about 7.7e-12 rad per second of
        // UT1), Q(t) by a few 1e-12 rad/s; across the leap second its rotation moves continuously, 0.25 s apart
        var frame = new TemeFrame();
        double worst = 0.0;
        for (double tai = 35.0; tai < 38.0; tai += 0.25)
        {
            var a = frame.GetStateOrientationToIcrf(Tai(tai)).Rotation;
            var b = new TemeFrame().GetStateOrientationToIcrf(Tai(tai + 0.25)).Rotation;
            var d = a.Conjugate() * b;
            worst = System.Math.Max(worst, 2.0 * System.Math.Atan2(d.VectorPart.Magnitude(), System.Math.Abs(d.W)));
        }

        // A quarter of a second of both rates, about 3e-12 rad, and the rounding of the rotations (about 1e-15 rad each)
        Assert.True(worst < 1e-11, $"{worst:E3} rad");
    }
}
