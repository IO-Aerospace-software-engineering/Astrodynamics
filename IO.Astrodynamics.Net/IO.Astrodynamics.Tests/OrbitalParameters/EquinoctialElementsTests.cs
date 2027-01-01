using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.Math;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

public class EquinoctialElementsTests
{
    private readonly ITestOutputHelper _output;

    public EquinoctialElementsTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>
    /// The text of the elements titles each of them, K included (#1039: <c>K 0.25</c> without its colon before 13.1.0).
    /// </summary>
    [Fact]
    public void ToString_TitlesEveryElement()
    {
        var elements = new EquinoctialElements(7000000.0, 0.5, 0.25, 0.125, 0.0625, 1.5, TestHelpers.EarthWithKernelGm,
            new TimeSystem.Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB), Frames.Frame.ICRF);
        Assert.Equal("Epoch : 2024-06-21T12:00:00.0000000 TDB P : 7000000 F : 0.5 G : 0.25 H : 0.125 K : 0.0625 L0 : 1.5 Frame : J2000",
            elements.ToString());
    }

    /// <summary>
    /// The state of docs/tutorials/orbit-creation.md (#465), at its periapsis on the x axis in the equatorial plane: p = (r v)² / μ
    /// and f = e = p / r − 1, g = h = k = L = 0, with μ the kernel GM of the Earth, 398600435507022.6 m³/s²; the closed form
    /// at 40 digits (mpmath) is p = 7424377.236908115642 m, e = 0.09182018189825230031. The same on Linux x64, Windows x64 and
    /// macOS arm64 (CI run 43084675599, 2026-11-11): P 9.3e-10 m (1.3e-16 relative), F 5.6e-17, G, H, K and L0 exactly 0 (their
    /// closed form is 0 and the state lies on the x axis in the equatorial plane). Bounds: twice the worst, 2.6e-16 relative for
    /// P, 1.2e-16 for F, and exact equality for the components that are 0.
    /// </summary>
    [Fact]
    public void TheStateOfTheTutorialGivesTheClosedForm()
    {
        var earth = TestHelpers.EarthWithKernelGm;
        Assert.Equal(398600435507022.6, earth.GM);
        var sv = new StateVector(new Vector3(6800000.0, 0.0, 0.0), new Vector3(0.0, 8000.0, 0.0), earth, new TimeSystem.Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB),
            Frames.Frame.ICRF);

        var equinoctial = sv.ToEquinoctial();

        _output.WriteLine($"P {equinoctial.P - 7424377.236908115642:E3} m, F {equinoctial.F - 0.09182018189825230031:E3}, G {equinoctial.G:E3}, H {equinoctial.H:E3}, K {equinoctial.K:E3}, L0 {equinoctial.L0:E3}");
        Assert.Equal(7424377.236908115642, equinoctial.P, 7424377.236908115642 * 2.6e-16);
        Assert.Equal(0.09182018189825230031, equinoctial.F, 1.2e-16);
        Assert.Equal(0.0, equinoctial.G);
        Assert.Equal(0.0, equinoctial.H);
        Assert.Equal(0.0, equinoctial.K);
        Assert.Equal(0.0, equinoctial.L0);
    }

    /// <summary>
    /// State S1 of #465 (r = (−4000, 5500, 2500) km, v = (−5.5, −3.0, 4.0) km/s, ICRF) against GMAT R2026a with Earth.Mu the kernel
    /// GM (#465, 2026-10-25): the modified set is P = SemilatusRectum, F = EquinoctialK, G = EquinoctialH, H = EquinoctialQ and
    /// K = EquinoctialP, the names of the tutorial and of docs/reference/keplerian-elements.md; the accessor methods return the
    /// properties. The same on Linux x64, Windows x64 and macOS arm64 (CI run
    /// 43084675599, 2026-11-11): the components at most 1.9e-16 off, P 9.3e-10 m (GMAT prints P to 1e-9 m); the bounds are
    /// twice the worst, 3.9e-16 and 1.9e-9 m.
    /// </summary>
    [Fact]
    public void TheModifiedSetIsTheClassicalSetOfGmatUnderItsNames()
    {
        var earth = TestHelpers.EarthWithKernelGm;
        var sv = new StateVector(new Vector3(-4000000.0, 5500000.0, 2500000.0), new Vector3(-5500.0, -3000.0, 4000.0), earth,
            new TimeSystem.Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB), Frames.Frame.ICRF);

        var equinoctial = sv.ToEquinoctial();

        _output.WriteLine($"P {equinoctial.P - 6674290.249121238:E3} m, F {equinoctial.F - 0.25992015915397076:E3}, G {equinoctial.G - 0.12363511685104268:E3}, " +
                          $"H {equinoctial.H - -0.023979838219125259:E3}, K {equinoctial.K - 0.31440232331742002:E3}");
        Assert.Equal(6674290.249121238, equinoctial.P, 1.9e-9);
        Assert.Equal(0.25992015915397076, equinoctial.F, 3.9e-16);
        Assert.Equal(0.12363511685104268, equinoctial.G, 3.9e-16);
        Assert.Equal(-0.023979838219125259, equinoctial.H, 3.9e-16);
        Assert.Equal(0.31440232331742002, equinoctial.K, 3.9e-16);
        Assert.Equal(equinoctial.F, equinoctial.F);
        Assert.Equal(equinoctial.G, equinoctial.G);
        Assert.Equal(equinoctial.H, equinoctial.H);
        Assert.Equal(equinoctial.K, equinoctial.K);
        Assert.Equal(equinoctial.L0, equinoctial.L0);
    }

    /// <summary>
    /// The singular orbit of the set (#465): near i = 180°, H = tan(i/2) cos Ω and K = tan(i/2) sin Ω grow as 2/δ. The orbit
    /// of #465 (a 7500 km, e 0.05, i = π − δ, Ω 1, ω 0.5, M 2) against the closed form at 50 digits (mpmath) evaluated at
    /// the double i, and the state of the elements against the state of the Keplerian elements. Over Linux x64, Windows x64 and
    /// macOS arm64 (CI run 43084675599, 2026-11-11): H and K at most 2.2e-16 relative, the state 2.3e-9 m and 2.3e-12 m/s, the
    /// worst on macOS arm64 at δ = 1e-6; the bounds are twice the worst, 4.4e-16 relative, 4.7e-9 m and 4.6e-12 m/s.
    /// </summary>
    [Theory]
    [InlineData(1e-3, 1080.604521685880298148829, 1682.941829370605789624414)]
    [InlineData(1e-6, 1080604.611452808770864849, 1682941.969174313611576429)]
    [InlineData(1e-9, 1080604389.990800568946039, 1682941624.26767132032076)]
    public void NearTheRetrogradeEquatorialOrbitHAndKGrowAsTheTangentOfHalfTheInclination(double delta, double expectedH, double expectedK)
    {
        var earth = TestHelpers.EarthWithKernelGm;
        var ke = new KeplerianElements(7500000.0, 0.05, System.Math.PI - delta, 1.0, 0.5, 2.0, earth, new TimeSystem.Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB),
            Frames.Frame.ICRF);

        var equinoctial = ke.ToEquinoctial();
        var expected = ke.ToStateVector();
        var actual = equinoctial.ToStateVector();

        var dr = (actual.Position - expected.Position).Magnitude();
        var dv = (actual.Velocity - expected.Velocity).Magnitude();
        _output.WriteLine($"delta {delta:E0}: H {(equinoctial.H - expectedH) / expectedH:E3}, K {(equinoctial.K - expectedK) / expectedK:E3} relative, " +
                          $"state {dr:E3} m, {dv:E3} m/s");
        Assert.Equal(expectedH, equinoctial.H, System.Math.Abs(expectedH) * 4.4e-16);
        Assert.Equal(expectedK, equinoctial.K, System.Math.Abs(expectedK) * 4.4e-16);
        Assert.True(dr < 4.7e-9, $"position {dr} m");
        Assert.True(dv < 4.6e-12, $"velocity {dv} m/s");
    }

    [Fact]
    public void Create()
    {
        CelestialBody earth = TestHelpers.EarthWithKernelGm;
        var epoch = new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC);
        EquinoctialElements equ = new EquinoctialElements(1.0, 2.0, 3.0, 4.0, 5.0, 6.0, earth, epoch, Frames.Frame.ICRF);
        Assert.Equal(1.0, equ.P);
        Assert.Equal(2.0, equ.F);
        Assert.Equal(3.0, equ.G);
        Assert.Equal(4.0, equ.H);
        Assert.Equal(5.0, equ.K);
        Assert.Equal(6.0, equ.L0);
        Assert.Equal(earth, equ.Observer);
        LabelAssert.Equal(epoch, equ.Epoch);
        Assert.Equal(Frames.Frame.ICRF, equ.Frame);
    }

    [Fact]
    public void ToEquinoctial()
    {
        CelestialBody earth = TestHelpers.EarthWithKernelGm;
        KeplerianElements ke = new KeplerianElements(6800.81178582, 0.00134, 51.71 * IO.Astrodynamics.Constants.Deg2Rad, 32.57 * IO.Astrodynamics.Constants.Deg2Rad,
            105.64 * IO.Astrodynamics.Constants.Deg2Rad, 46.029 * IO.Astrodynamics.Constants.Deg2Rad, earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
            Frames.Frame.ICRF);
        EquinoctialElements equ = ke.ToEquinoctial();
        Assert.Equal(equ.SemiMajorAxis(), ke.SemiMajorAxis(), 6);
        Assert.Equal(equ.Eccentricity(), ke.Eccentricity(), 6);
        Assert.Equal(equ.Inclination(), ke.Inclination(), 6);
        Assert.Equal(equ.AscendingNode() * IO.Astrodynamics.Constants.Rad2Deg, ke.AscendingNode() * IO.Astrodynamics.Constants.Rad2Deg, 12);
        Assert.Equal(equ.ArgumentOfPeriapsis(), ke.ArgumentOfPeriapsis(), 12);
        Assert.Equal(equ.MeanAnomaly(), ke.MeanAnomaly(), 1);
    }

    [Fact]
    public void Equality()
    {
        CelestialBody earth = TestHelpers.EarthWithKernelGm;
        KeplerianElements ke = new KeplerianElements(6800.81178582, 0.00134, 51.71 * IO.Astrodynamics.Constants.Deg2Rad, 32.57 * IO.Astrodynamics.Constants.Deg2Rad,
            105.64 * IO.Astrodynamics.Constants.Deg2Rad, 46.029 * IO.Astrodynamics.Constants.Deg2Rad, earth, new TimeSystem.Time(DateTime.UtcNow, TimeScale.UTC),
            Frames.Frame.ICRF);
        EquinoctialElements equ = ke.ToEquinoctial();
        EquinoctialElements equ2 = equ.ToEquinoctial();
        LabelAssert.Equal(equ, equ2);
        Assert.True(equ == equ2);
        Assert.False(equ != equ2);
        Assert.False(equ == null);
        Assert.True(equ.Equals((object)equ2));
        Assert.True(equ.Equals((object)equ));
        Assert.False(equ.Equals((object)null));
        Assert.False(equ.Equals(null));
        Assert.True(equ.Equals(equ2));
    }
    
    [Fact]
    public void HyperbolicToKeplerian()
    {
        var ke = new KeplerianElements(-6800000.0, 1.2, 0.2, 0.3, 0.4, 0.5, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var ke2 = eq.ToKeplerianElements();
        var eq2 = ke2.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }

    [Fact]
    public void ParabolicToKeplerian()
    {
        var ke = KeplerianElements.Parabolic(6800000.0, 0.2, 0.3, 0.4, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var ke2 = eq.ToKeplerianElements();
        var eq2 = ke2.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }
        
    [Fact]
    public void EllipticToKeplerian()
    {
        var ke = new KeplerianElements(6800000.0, 0.2, 0.2, 0.3, 0.4, 0.5, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var ke2 = eq.ToKeplerianElements();
        var eq2 = ke2.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }
    
    [Fact]
    public void HyperbolicToStateVector()
    {
        var ke = new KeplerianElements(-6800000.0, 1.2, 0.2, 0.3, 0.4, 0.5, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var sv = eq.ToStateVector();
        var eq2 = sv.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }

    [Fact]
    public void ParabolicToStateVector()
    {
        var ke = KeplerianElements.Parabolic(6800000.0, 0.2, 0.3, 0.4, 0.0, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var sv = eq.ToStateVector();
        var eq2 = sv.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }
        
    [Fact]
    public void EllipticToStateVEctor()
    {
        var ke = new KeplerianElements(6800000.0, 0.2, 0.2, 0.3, 0.4, 0.5, TestHelpers.EarthWithKernelGm, TimeSystem.Time.J2000Tdb, Frames.Frame.ICRF);
        var eq = ke.ToEquinoctial();
        var sv = eq.ToStateVector();
        var eq2 = sv.ToEquinoctial();
        Assert.Equal(eq, eq2, TestHelpers.EquinoctialComparer);
    }

    // #686: the apsides of the equinoctial elements of the Keplerian elements of KeplerianElementsTests are the SPICE conic
    // of those Keplerian elements at M = 0 and its opposite; a circular orbit (f = g = 0) has no ω, and its periapsis is at the
    // node (ϖ = Ω, ω = 0, the convention of EquinoctialElements.ArgumentOfPeriapsis), so its reference takes ω = 0, and an
    // equatorial one (h = k = 0) has Ω = 0. The conversion to equinoctial elements and back to Ω, ω, i and a adds its
    // rounding: MEASURE 1.405e-15, 1.405e-15 and 1.420e-15 rad, and 3.664e-15, 4.108e-15 and 3.664e-15 for the radii, on
    // Linux x64, Windows x64 and macOS arm64 (CI run 43745883709, 2026-11-15), twice the worst, rounded up at the second
    // significant digit
    private const double ApsisAngleTolerance = 2.9e-15;
    private const double ApsisLengthTolerance = 8.3e-15;

    [Fact]
    public void PerigeeAndApogeeVectors_AreTheConicAtPeriapsisAndApoapsisOfSpice_AtEveryEccentricity()
    {
        double worstAngle = 0.0, worstLength = 0.0;
        foreach (double e in KeplerianElementsTests.ApsisEccentricities)
        {
            double worstAngleE = 0.0;
            foreach (var ke in KeplerianElementsTests.RandomApsisElements(e, 6870 + System.Array.IndexOf(KeplerianElementsTests.ApsisEccentricities, e), 2000))
            {
                var eq = ke.ToEquinoctial();
                double raan = ke.Inclination() == 0.0 ? 0.0 : ke.AscendingNode();
                double aop = e == 0.0 ? 0.0 : ke.Inclination() == 0.0 ? ke.AscendingNode() + ke.ArgumentOfPeriapsis() : ke.ArgumentOfPeriapsis();
                var spicePerigee = KeplerianElementsTests.SpiceConicPosition(ke.SemiMajorAxis(), ke.Eccentricity(), ke.Inclination(), raan, aop, 0.0);
                var (angle, length) = KeplerianElementsTests.ApsisErrors(eq, spicePerigee, ke.SemiMajorAxis(), ke.Eccentricity());
                worstAngleE = System.Math.Max(worstAngleE, angle);
                worstLength = System.Math.Max(worstLength, length);
                Assert.True(double.IsFinite(eq.PerigeeVelocity()) && double.IsFinite(eq.ApogeeVelocity()));
            }

            _output.WriteLine($"MEASURE #686 equinoctial e = {e:E1}: worst apsis angle against SPICE conics {worstAngleE:E3} rad");
            worstAngle = System.Math.Max(worstAngle, worstAngleE);
        }

        _output.WriteLine($"MEASURE #686 equinoctial: worst apsis angle {worstAngle:E3} rad, apsis radius {worstLength:E3}");
        Assert.True(worstAngle <= ApsisAngleTolerance, $"{worstAngle:E3}");
        Assert.True(worstLength <= ApsisLengthTolerance, $"{worstLength:E3}");
    }
}