using IO.Astrodynamics.TimeSystem;
using System;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Coordinates;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using IO.Astrodynamics.Surface;
using Xunit;
using Xunit.Abstractions;

namespace IO.Astrodynamics.Tests.OrbitalParameters;

public class InitialOrbitDeterminationTests
{
    private readonly ITestOutputHelper _output;

    public InitialOrbitDeterminationTests(ITestOutputHelper output)
    {
        _output = output;
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void GeosynchronousObject()
    {
        for (int i = 1; i <= 5; i++)
        {
            var timespan = TimeSpan.FromMinutes(i * 2);
            Site site = new Site(80, "MyStation", TestHelpers.EarthAtJ2000, new Planetodetic(0.0, 45.0 * Constants.DEG_RAD, 0.0, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody)));

            var e2 = new TimeSystem.Time(2024, 1, 2, TimeScale.TDB);

            var e1 = e2 - timespan;
            var e3 = e2 + timespan;
            var referenceOrbit = new KeplerianElements(
                semiMajorAxis: 42164000.0, // m
                eccentricity: 0.0,
                inclination: 15.0 * Constants.DEG_RAD,
                ascendingNode: 45.0 * Constants.DEG_RAD,
                argumentOfPeriapsis: 0.0,
                meanAnomaly: 45.0 * Constants.DEG_RAD, // Décalage de 45 degrés
                observer: TestHelpers.EarthAtJ2000,
                frame: Frames.Frame.ICRF,
                epoch: e2
            );
            // The geometric direction from the site to the object at each epoch: RelativeTo with light time would take
            // the site at t - lt seen from the Earth's centre (#489), where the method reads the observer at t
            var obs1 = referenceOrbit.AtEpoch(e1).RelativeTo(site, Aberration.None);
            var obs2 = referenceOrbit.AtEpoch(e2).RelativeTo(site, Aberration.None);
            var obs3 = referenceOrbit.AtEpoch(e3).RelativeTo(site, Aberration.None);
            var orbitalParams =
                InitialOrbitDetermination.CreateFromGaussMethod(obs1.ToEquatorial(), obs2.ToEquatorial(), obs3.ToEquatorial(), site,
                    PlanetsAndMoons.EarthBody, 42000000.0);
            var deltaRange = 100.0 * (orbitalParams.OrbitalParameters.ToStateVector().Position - referenceOrbit.ToStateVector().Position).Magnitude() /
                             referenceOrbit.ToStateVector().Position.Magnitude();
            var deltaVelocity = 100.0 * (orbitalParams.OrbitalParameters.ToStateVector().Velocity - referenceOrbit.ToStateVector().Velocity).Magnitude() /
                                referenceOrbit.ToStateVector().Velocity.Magnitude();
            _output.WriteLine($"MEASURE GeosynchronousObject {i * 2} min: position {deltaRange:E3} %, velocity {deltaVelocity:E3} %");
            Assert.True(deltaRange < 0.02);
            Assert.True(deltaVelocity < 0.02);
        }
    }

    [Fact]
    public void PlanetObject()
    {
        // Arrange: Mars's barycentre seen from DSS-13 with light time (CSPICE's spkezr), the outer observations 2.5, 5 and
        // 10 days from the middle one. The reference is the geometric state from the Sun at the instant whose light the
        // middle observation carries, e2 - lt (SPICE): the position the method determines, R + rho rho-hat, is the
        // target's there.
        Site site = new Site(13, "DSS-13", TestHelpers.EarthAtJ2000);
        var e2 = new TimeSystem.Time(2023, 3, 1, TimeScale.TDB);
        var target = new Barycenter(4);
        var departures = new[] { 10.0, 5.0, 2.5 }.Select(days =>
        {
            var e1 = e2 - TimeSpan.FromDays(days);
            var e3 = e2 + TimeSpan.FromDays(days);
            var obs1 = target.GetEphemeris(e1, site, Frames.Frame.ICRF, Aberration.LT);
            var obs2 = target.GetEphemeris(e2, site, Frames.Frame.ICRF, Aberration.LT);
            var obs3 = target.GetEphemeris(e3, site, Frames.Frame.ICRF, Aberration.LT);
            double lightTime = obs2.ToStateVector().Position.Magnitude() / IO.Astrodynamics.Constants.SpeedOfLight;
            var reference = target.GetEphemeris(e2 - TimeSpan.FromSeconds(lightTime), TestHelpers.Sun, Frames.Frame.ICRF,
                Aberration.None);

            // Act
            var determined = InitialOrbitDetermination.CreateFromGaussMethod(obs1.ToEquatorial(),
                obs2.ToEquatorial(), obs3.ToEquatorial(), site, Stars.SunBody, 350000000000.58063)
                .OrbitalParameters.ToStateVector();
            double deltaRange = 100.0 * (determined.Position - reference.Position).Magnitude() /
                                reference.Position.Magnitude();
            double deltaVelocity = 100.0 * (determined.Velocity - reference.Velocity).Magnitude() /
                                   reference.Velocity.Magnitude();
            _output.WriteLine($"MEASURE PlanetObject {days} d: position {deltaRange:E3} %, velocity {deltaVelocity:E3} %");
            return (Position: deltaRange, Velocity: deltaVelocity);
        }).ToArray();

        // Assert: the error of the method falls with the spacing. Measured on Linux x64, Windows x64 and macOS arm64 alike
        // (CI run 44225490669): 7.057e-2, 1.071e-2 and 1.559e-3 % in position, 1.469e-1, 3.164e-2 and 7.957e-3 % in
        // velocity at 10, 5 and 2.5 days. The observer read with light time from the Sun (before 11.0.0), about 500 s of the
        // Earth's orbit, gave 5.8e-2 % at 10 days by a cancellation and 3.7 % at 2.5 days. Bounds twice the figures at 2.5
        // days, rounded up
        for (int k = 1; k < departures.Length; k++)
        {
            Assert.True(departures[k - 1].Position / departures[k].Position > 3.5, $"position at step {k}");
            Assert.True(departures[k - 1].Velocity / departures[k].Velocity > 3.5, $"velocity at step {k}");
        }

        Assert.True(departures[^1].Position < 3.2e-3, $"position {departures[^1].Position:E3} %");
        Assert.True(departures[^1].Velocity < 1.6e-2, $"velocity {departures[^1].Velocity:E3} %");
    }

    // The site of the COBE observations (University of Maryland) and the reference orbit of the observations that
    // SPICE builds from it (tools/geodetic_reference/iod_observations.c): the site by georec_c on the ellipsoid of
    // pck00011 and pxform_c from ITRF93 to J2000, the object by prop2b_c from its state at the middle epoch, the
    // geometric direction from one to the other by recrad_c
    private static readonly TimeSystem.Time MiddleEpoch =
        new(2000, 11, 6, 22, 34, 30, 0, 0, TimeSystem.TimeScale.UTC);

    private static readonly Equatorial MiddleObservation =
        Equatorial.FromRightAscensionDeclination(5.5588517883210384, 0.81897935661301124, 893559.82174179261, MiddleEpoch);

    private static Site MarylandSite() => new(99, "Maryland university", TestHelpers.EarthAtJ2000,
        new Planetodetic(-76.95667 * Constants.DEG_RAD, 39.00167 * Constants.DEG_RAD, 53.0, IO.Astrodynamics.Coordinates.ReferenceEllipsoid.Of(IO.Astrodynamics.SolarSystemObjects.PlanetsAndMoons.EarthBody)));

    private static StateVector ReferenceOrbit() => new(new Vector3(3520000.0, -4310000.0, 4645000.0),
        new Vector3(-4026.0, 2616.0, 5468.0), TestHelpers.EarthAtJ2000, MiddleEpoch, Frames.Frame.ICRF);

    // The departures of the determined state from the reference orbit, m and m/s
    private static (double Position, double Velocity) Departure(Equatorial first, Equatorial last)
    {
        var determined = InitialOrbitDetermination.CreateFromGaussMethod(first, MiddleObservation, last,
            MarylandSite(), PlanetsAndMoons.EarthBody, 7_250_000.0).OrbitalParameters.ToStateVector();
        var reference = ReferenceOrbit();
        return ((determined.Position - reference.Position).Magnitude(),
            (determined.Velocity - reference.Velocity).Magnitude());
    }

    [Fact]
    public void FromTheExactSite_SpiceObservations()
    {
        // Arrange: the epochs of the COBE observations, 181 s before and 180 s after the middle one
        var ut1 = new TimeSystem.Time(2000, 11, 6, 22, 31, 29, 0, 0, TimeSystem.TimeScale.UTC);
        var ut3 = new TimeSystem.Time(2000, 11, 6, 22, 37, 30, 0, 0, TimeSystem.TimeScale.UTC);
        var spiceSites = new[]
        {
            new Vector3(3011128.5143432664, -3945694.6188169341, 3992301.9416880687),
            new Vector3(3062942.1778810532, -3905611.5695034186, 3992299.9926829929),
            new Vector3(3113940.4649475398, -3865075.2252871748, 3992298.0890825163)
        };
        var obs1 = Equatorial.FromRightAscensionDeclination(5.7075255380194969, -0.28566294527432967, 1457727.8257919517, ut1);
        var obs3 = Equatorial.FromRightAscensionDeclination(2.8898779558667966, 1.327008296156168, 1600130.4050160523, ut3);
        var site = MarylandSite();

        // Act
        double siteError = new[] { ut1, MiddleEpoch, ut3 }.Select((epoch, i) => (site
            .GetEphemeris(epoch, TestHelpers.EarthAtJ2000, Frames.Frame.ICRF, Aberration.None)
            .Position - spiceSites[i]).Magnitude()).Max();
        var (position, velocity) = Departure(obs1, obs3);

        // Assert
        _output.WriteLine($"Site against SPICE {siteError:E2} m; determined state against the reference orbit: " +
                          $"position {position:E3} m, velocity {velocity:E3} m/s");
        // Measured 2026-10-20: the site within 2.8e-4 m of SPICE's. The determined state departs from the reference
        // orbit by 9.58e3 m and 77.5 m/s: the error of the method, whose f and g series are cut after their τ² and τ³
        // terms in the polynomial of the range (H. D. Curtis, Orbital Mechanics for Engineering Students, algorithm
        // 5.5, confirmed by S. Guillet, 2026-10-24), of second order in the spacing
        // (FromTheExactSite_TheErrorIsOfSecondOrderInTheSpacing); held to twice that
        Assert.True(siteError < 1e-3, $"site {siteError:E2} m");
        Assert.True(position < 2.0e4, $"position {position:E3} m");
        Assert.True(velocity < 1.6e2, $"velocity {velocity:E3} m/s");
    }

    [Fact]
    public void FromTheExactSite_TheErrorIsOfSecondOrderInTheSpacing()
    {
        // Arrange: the outer observations at 90, 45 and 22.5 s from the middle epoch, by the same program
        var observations = new[]
        {
            (Spacing: 90.0, First: (Dec: 0.13732836580158847, Ra: 5.6561060687200362, Range: 1034350.1034743417),
                Last: (Dec: 1.4122823191623839, Ra: 5.0219114714334889, Range: 1138724.3067752656)),
            (Spacing: 45.0, First: (Dec: 0.45442628206408836, Ra: 5.6182633748413764, Range: 915384.72748733335),
                Last: (Dec: 1.1586312962991618, Ra: 5.4384125042834448, Range: 975439.55641085748)),
            (Spacing: 22.5, First: (Dec: 0.63479073404434205, Ra: 5.5925658479260294, Range: 891133.43961372843),
                Last: (Dec: 0.99654640814984918, Ra: 5.5115073053936658, Range: 922449.84352911904))
        };

        // Act
        var departures = observations.Select(o => Departure(
            Equatorial.FromRightAscensionDeclination(o.First.Ra, o.First.Dec, o.First.Range, MiddleEpoch - TimeSpan.FromSeconds(o.Spacing)),
            Equatorial.FromRightAscensionDeclination(o.Last.Ra, o.Last.Dec, o.Last.Range, MiddleEpoch + TimeSpan.FromSeconds(o.Spacing))))
            .ToArray();

        // Assert: halving the spacing divides the departure by 4, down to 149 m at 22.5 s; a defect of the site, of
        // its frame or of the epochs would not shrink with the spacing
        for (int k = 1; k < departures.Length; k++)
        {
            double positionRatio = departures[k - 1].Position / departures[k].Position;
            double velocityRatio = departures[k - 1].Velocity / departures[k].Velocity;
            _output.WriteLine($"{observations[k - 1].Spacing} s to {observations[k].Spacing} s: position " +
                              $"{departures[k - 1].Position:E3} m to {departures[k].Position:E3} m (ratio " +
                              $"{positionRatio:F4}), velocity ratio {velocityRatio:F4}");
            // Measured 2026-10-20: 4.002 and 4.001 in position, 3.988 and 3.997 in velocity
            Assert.InRange(positionRatio, 3.9, 4.1);
            Assert.InRange(velocityRatio, 3.9, 4.1);
        }
    }
}
