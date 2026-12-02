// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.TimeSystem;
using Xunit;
using Xunit.Abstractions;
using Equatorial = IO.Astrodynamics.Coordinates.Equatorial;
using Site = IO.Astrodynamics.Surface.Site;

namespace IO.Astrodynamics.Tests.Occultation;

/// <summary>
/// A <see cref="Star"/> is a direction, read at the epoch, in the managed occultation search and in
/// <see cref="Star.GetEphemeris"/>, whatever the correction (#533).
/// </summary>
/// <remarks>
/// <para>
/// Before, with LT or CN, the star was read at t − lt, its light time from the observer: 65.2 years at 20 pc, so its
/// proper motion over that time moved a lunar occultation by 9.6 s for 0.1″/yr (#533's measurement), and from a site the
/// Earth was read there too, before the start of de440s beyond about 54 pc, which throws since the reads of #454 (11.0.0).
/// </para>
/// <para>
/// <b>The reference</b>, <c>tools/occultation_reference/star_occultation_reference.py</c> (spiceypy, CSPICE N0067): the
/// star at its catalog position moved by its proper motion to t along its straight line (SOFA's <c>iauStarpm</c>, rv = 0,
/// the proper motion in right ascension a true angle; regenerated for #718, and for the parsec of 648000/π au of #733,
/// which moves the last digit of the parallaxes and directions and no edge), minus DSS-13 from the barycenter at t (a catalog
/// position is the direction of the light that reaches the barycenter at its epoch, as SOFA's <c>iauPmsafe</c> reads
/// it, confirmed by S. Guillet, 2026-11-11; the field-of-view search reads a star so since #517, as <c>gfrfov</c> reads
/// a ray); the Moon a sphere of 1737.4 km; the entry and the exit, by bisection to 1e-9 s, the zeros of asin(R/d) − sep
/// without correction, the Moon from <c>spkpos</c>, and with the light time the changes of <c>sincpt</c>'s finding the
/// point where the ray toward the star meets the Moon, with the correction: <c>gfoclt</c>'s test of a point behind an
/// ellipsoid, the Moon at the light time of that point (#828; before, the Moon of <c>spkpos</c> with the correction, at
/// the light time of its center, the edges up to 2.0e-3 s off). The direction of <see cref="Star.GetEphemeris"/>: the
/// star minus DSS-13 at the epoch, rotated by <c>stelab</c> for +S.
/// </para>
/// <para>
/// <b>The case</b> (#533's): the star on the Moon's LT direction from DSS-13 at S = 2026-03-01 12:00 TDB, at 20 pc and at
/// 100 pc from DSS-13, without proper motion and with μα* = 0.1″/yr (catalog epoch S); the search over
/// S ± 3 h, step 60 s, tolerance 1 µs, with each correction of the occultation search (None, LT, CN, XLT and XCN: before
/// #533 the star was read at t − lt or t + lt, its light time from the observer, whatever the sign).
/// </para>
/// </remarks>
public class StarOccultationTests
{
    private static readonly TimeSystem.Time S = TimeSystem.Time.CreateTdb(825638400.0);
    private static readonly Window SearchWindow = new(S.AddSeconds(-3.0 * 3600.0), S.AddSeconds(3.0 * 3600.0));
    private const double Arcsec = System.Math.PI / 180.0 / 3600.0;

    // The worst edge over the 20 cases is 2.86 µs on Linux x64 and Windows x64 (100 pc, 0.1″/yr, LT exit), 2.74 µs on
    // macOS arm64 (20 pc, 0.1″/yr, LT exit), CI run 46894854663, 2026-12-02, against the reference redone with sincpt for
    // #828: 24 ticks of a TDB epoch near 8.3e8 s, within the search's 1 µs tolerance; the bound is twice the worst,
    // rounded up (4.8e-6 s from the 2.38 µs of CI run 43086661602 before #828)
    private const double EdgeLimit = 5.8e-6;

    // The angle (Separation) of the direction of Star.GetEphemeris to the reference: at most 1.71e-16 rad on Linux x64 and
    // Windows x64, 2.15e-16 rad on macOS arm64 (CI run 43086661602, 2026-11-11), against 3.0e-5 rad (6.2″) for 0.1″/yr at
    // 20 pc before #533; the bound is twice the worst of the three, rounded up (it was 3.0e-15 rad, twice the move of 8 ulps
    // per component, until those logs)
    private const double DirectionLimit = 4.4e-16;

    // |angle(transmission, geometric) − angle(reception, geometric)|, stlabx the mirror of stelab: 5.06e-17 rad on Linux
    // x64, Windows x64 and macOS arm64 alike (CI run 43086661602, 2026-11-11); the bound is twice it, rounded up (it was
    // 6.0e-15 rad, from 8 ulps per component, until those logs)
    private const double MirrorLimit = 1.1e-16;

    private readonly ITestOutputHelper _output;

    public StarOccultationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    /// <summary>The right ascension, declination and parallax of the star of the reference, at <paramref name="distancePc"/>.</summary>
    private static Star NewStar(double distancePc, double properMotionArcsecPerYear)
    {
        (double ra, double dec, double parallax) = distancePc == 20.0
            ? (2.407051209225294, 0.30736687728991774, 0.049999989188762965)
            : (2.407051126402387, 0.30736690591041477, 0.00999999956755045);
        return new Star(533000 + (int)distancePc, $"STAR533_{distancePc}", 1.989e30, "G2V", 5.0, parallax, Equatorial.FromRightAscensionDeclination(ra, dec, S),
            0.0, properMotionArcsecPerYear * Arcsec, 0.0, 0.0, 0.0, 0.0, S);
    }

    /// <summary>The entry and the exit of the reference, TDB seconds from J2000.</summary>
    private static (double Entry, double Exit) Reference(double distancePc, double properMotion, Aberration aberration) =>
        (distancePc, properMotion, aberration) switch
        {
            (20.0, 0.0, Aberration.None) => (825636696.6894515, 825639975.673676),
            (20.0, 0.0, Aberration.LT) => (825636730.5008178, 825640007.2586033),
            (20.0, 0.0, Aberration.CN) => (825636730.5009794, 825640007.2586274),
            (20.0, 0.0, Aberration.XLT) => (825636662.8907533, 825639944.0483389),
            (20.0, 0.0, Aberration.XCN) => (825636662.8905108, 825639944.0483389),
            (20.0, 0.1, Aberration.None) => (825636696.6894431, 825639975.6736832),
            (20.0, 0.1, Aberration.LT) => (825636730.5008094, 825640007.2586107),
            (20.0, 0.1, Aberration.CN) => (825636730.5009713, 825640007.2586348),
            (20.0, 0.1, Aberration.XLT) => (825636662.8907449, 825639944.048346),
            (20.0, 0.1, Aberration.XCN) => (825636662.8905025, 825639944.048346),
            (100.0, 0.0, Aberration.None) => (825636696.68943, 825639975.6736946),
            (100.0, 0.0, Aberration.LT) => (825636730.5007966, 825640007.2586193),
            (100.0, 0.0, Aberration.CN) => (825636730.5009584, 825640007.2586462),
            (100.0, 0.0, Aberration.XLT) => (825636662.8907313, 825639944.048357),
            (100.0, 0.0, Aberration.XCN) => (825636662.8904889, 825639944.048357),
            (100.0, 0.1, Aberration.None) => (825636696.6894217, 825639975.6737018),
            (100.0, 0.1, Aberration.LT) => (825636730.5007885, 825640007.2586267),
            (100.0, 0.1, Aberration.CN) => (825636730.5009501, 825640007.2586539),
            (100.0, 0.1, Aberration.XLT) => (825636662.890723, 825639944.0483642),
            (100.0, 0.1, Aberration.XCN) => (825636662.8904805, 825639944.0483642),
            _ => throw new ArgumentOutOfRangeException()
        };

    [Theory]
    [InlineData(20.0, 0.0, Aberration.None)]
    [InlineData(20.0, 0.0, Aberration.LT)]
    [InlineData(20.0, 0.0, Aberration.CN)]
    [InlineData(20.0, 0.0, Aberration.XLT)]
    [InlineData(20.0, 0.0, Aberration.XCN)]
    [InlineData(20.0, 0.1, Aberration.None)]
    [InlineData(20.0, 0.1, Aberration.LT)]
    [InlineData(20.0, 0.1, Aberration.CN)]
    [InlineData(20.0, 0.1, Aberration.XLT)]
    [InlineData(20.0, 0.1, Aberration.XCN)]
    [InlineData(100.0, 0.0, Aberration.None)]
    [InlineData(100.0, 0.0, Aberration.LT)]
    [InlineData(100.0, 0.0, Aberration.CN)]
    [InlineData(100.0, 0.0, Aberration.XLT)]
    [InlineData(100.0, 0.0, Aberration.XCN)]
    [InlineData(100.0, 0.1, Aberration.None)]
    [InlineData(100.0, 0.1, Aberration.LT)]
    [InlineData(100.0, 0.1, Aberration.CN)]
    [InlineData(100.0, 0.1, Aberration.XLT)]
    [InlineData(100.0, 0.1, Aberration.XCN)]
    public void LunarOccultationFromASite(double distancePc, double properMotion, Aberration aberration)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var moon = new CelestialBody(PlanetsAndMoons.Moon);
        var dss13 = new Site(13, "DSS-13", earth);
        var star = NewStar(distancePc, properMotion);

        var windows = dss13.FindOccultationWindows(SearchWindow, star, moon, new OccultationSearchOptions { Step = TimeSpan.FromSeconds(60.0), Aberration = aberration, TargetShape = ShapeType.Point, FrontShape = ShapeType.Ellipsoid }).ToArray();

        var (entry, exit) = Reference(distancePc, properMotion, aberration);
        Assert.Single(windows);
        double entryError = windows[0].StartDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - entry;
        double exitError = windows[0].EndDate.ToTdb().TimeSpanFromJ2000().TotalSeconds - exit;
        _output.WriteLine($"MEASURE {distancePc} pc {properMotion}\"/yr {aberration}: entry {entryError:E3} s, exit {exitError:E3} s");
        Assert.True(System.Math.Abs(entryError) <= EdgeLimit, $"entry {entryError:E3} s");
        Assert.True(System.Math.Abs(exitError) <= EdgeLimit, $"exit {exitError:E3} s");
    }

    /// <summary>
    /// The angle between two directions, atan2(|a × b|, a · b), which resolves an angle near zero to the rounding of its
    /// components (about 1e-16 rad); <see cref="Vector3.Angle"/>, the acos of the dot product, gives 0 or at least
    /// acos(1 − 2⁻⁵³) = 1.49e-8 rad there, so it cannot measure a direction against its reference.
    /// </summary>
    private static double Separation(in Vector3 a, in Vector3 b) => System.Math.Atan2(a.Cross(b).Magnitude(), a.Dot(b));

    /// <summary>The direction of the star at S + 1 h from DSS-13, without and with the stellar aberration.</summary>
    private static Vector3 ReferenceDirection(double distancePc, double properMotion, bool stellar) =>
        (distancePc, properMotion, stellar) switch
        {
            (20.0, 0.0, false) => new Vector3(-0.7073567018437553, 0.638834869864437, 0.30255000479592187),
            (20.0, 0.0, true) => new Vector3(-0.707420754895095, 0.6387754684054151, 0.30252566255955277),
            (20.0, 0.1, false) => new Vector3(-0.7073567018808242, 0.6388348698233924, 0.3025500047959219),
            (20.0, 0.1, true) => new Vector3(-0.7074207549321619, 0.6387754683643655, 0.3025256625595513),
            (100.0, 0.0, false) => new Vector3(-0.7073567019335424, 0.6388348697811485, 0.30255000476186555),
            (100.0, 0.0, true) => new Vector3(-0.7074207549848778, 0.6387754683221154, 0.30252566252549146),
            (100.0, 0.1, false) => new Vector3(-0.7073567019706111, 0.6388348697401036, 0.30255000476186555),
            (100.0, 0.1, true) => new Vector3(-0.7074207550219447, 0.6387754682810659, 0.30252566252549007),
            _ => throw new ArgumentOutOfRangeException()
        };

    [Theory]
    [InlineData(20.0, 0.1, Aberration.None)]
    [InlineData(20.0, 0.1, Aberration.LT)]
    [InlineData(20.0, 0.1, Aberration.CN)]
    [InlineData(20.0, 0.1, Aberration.XLT)]
    [InlineData(20.0, 0.1, Aberration.LtS)]
    [InlineData(20.0, 0.1, Aberration.CnS)]
    [InlineData(100.0, 0.1, Aberration.LT)]
    [InlineData(100.0, 0.1, Aberration.CnS)]
    [InlineData(100.0, 0.0, Aberration.XCN)]
    [InlineData(100.0, 0.0, Aberration.XltS)]
    public void GetEphemeris_IsTheDirectionAtTheEpoch(double distancePc, double properMotion, Aberration aberration)
    {
        var earth = new CelestialBody(PlanetsAndMoons.Earth);
        var dss13 = new Site(13, "DSS-13", earth);
        var star = NewStar(distancePc, properMotion);
        TimeSystem.Time epoch = S.AddSeconds(3600.0);

        var position = star.GetEphemeris(epoch, dss13, Frames.Frame.ICRF, aberration).Position;
        bool stellar = aberration is Aberration.LtS or Aberration.CnS or Aberration.XltS or Aberration.XcnS;
        var expected = ReferenceDirection(distancePc, properMotion, stellar && aberration is Aberration.LtS or Aberration.CnS);
        if (aberration is Aberration.XltS or Aberration.XcnS)
        {
            // Transmission: stlabx, the stellar aberration of the opposite velocity, the mirror of stelab about the
            // geometric direction to first order; checked against the geometric direction and the reception one
            var geometric = ReferenceDirection(distancePc, properMotion, false);
            var reception = ReferenceDirection(distancePc, properMotion, true);
            double toGeometric = Separation(position, geometric);
            double toReception = Separation(reception, geometric);
            _output.WriteLine($"MEASURE transmission {aberration}: {toGeometric:E3} rad from the geometric direction, reception {toReception:E3}");
            _output.WriteLine($"MEASURE transmission {aberration}: mirror difference {toGeometric - toReception:E3} rad");
            Assert.True(System.Math.Abs(toGeometric - toReception) <= MirrorLimit, $"{toGeometric:E3} against {toReception:E3}");
            Assert.True(Separation(position, reception) > 1.9 * toReception);
            return;
        }

        double angle = Separation(position, expected);
        _output.WriteLine($"MEASURE direction {distancePc} pc {properMotion}\"/yr {aberration}: {angle:E3} rad");
        Assert.True(angle <= DirectionLimit, $"{angle:E3} rad");
        // The distance is that of the star from DSS-13 at the epoch, the stellar aberration a rotation
        double distance = (star.GetEquatorialCoordinates(epoch).ToCartesian()
                           - dss13.GetGeometricStateRelativeTo(epoch, Barycenters.SolarSystemBarycenter).Position).Magnitude();
        Assert.True(System.Math.Abs(position.Magnitude() / distance - 1.0) <= 1e-14);
    }
}
