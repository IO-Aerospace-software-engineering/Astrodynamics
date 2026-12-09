// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// #914: a <see cref="LagrangePoint"/> reports the centre and the barycentre of motion of the identifier rules of every
/// <see cref="CelestialItem"/> (<c>FindCenterOfMotionId</c>, <c>FindBarycenterOfMotionId</c>; the native record of
/// <c>GetCelestialBodyInfoProxy</c> too since #928, <see cref="LagrangePointRecordTests"/>): L1 (391) and L2 (392) about the Earth
/// barycentre, 3 and 3; L3 (393), L4 (394) and L5 (395) about the Sun, 10, and the solar system barycentre, 0. Before the
/// fix every point reported 10 and 3 (measured on 8755c05: L1 10 and 3, L4 10 and 3), whatever its identifier.
/// </summary>
/// <remarks>
/// <c>Data/SolarSystem</c> holds the SPKs of L1, L2, L4 and L5 (<c>L*_de431.bsp</c>) and none of L3, which is built by
/// <see cref="CelestialItem.Create"/> without an orbit (#862); the public constructors read the state of the point.
/// </remarks>
public class LagrangePointMotionIdsTests
{
    public LagrangePointMotionIdsTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    private static readonly TimeSystem.Time Epoch = new(2024, 3, 1, 12, 0, 0, TimeSystem.TimeScale.TDB);

    /// <summary>The points of an SPK of <c>Data/SolarSystem</c>, with the centre and the barycentre of the identifier rules.</summary>
    public static TheoryData<int, int, int> PointsWithSpk => new()
    {
        { 391, 3, 3 },
        { 392, 3, 3 },
        { 394, 10, 0 },
        { 395, 10, 0 }
    };

    /// <summary>Every point, L3 included, with the centre and the barycentre of the identifier rules.</summary>
    public static TheoryData<int, int, int> AllPoints => new()
    {
        { 391, 3, 3 },
        { 392, 3, 3 },
        { 393, 10, 0 },
        { 394, 10, 0 },
        { 395, 10, 0 }
    };

    private static NaifObject Point(int naifId) => new(naifId, $"L{naifId - 390}");

    [Theory]
    [MemberData(nameof(PointsWithSpk))]
    public void Constructors_GiveTheIdsOfTheIdentifierRules(int naifId, int centre, int barycentre)
    {
        // Act
        var atJ2000 = new LagrangePoint(Point(naifId));
        var atEpoch = new LagrangePoint(Point(naifId), Epoch);

        // Assert
        foreach (var point in new[] { atJ2000, atEpoch })
        {
            Assert.Equal(centre, point.CenterOfMotionId);
            Assert.Equal(barycentre, point.BarycenterOfMotionId);
            // The orbit of the point stays about the Earth barycentre, whatever its centre of motion
            Assert.Equal(3, point.InitialOrbitalParameters.Observer.NaifId);
        }
    }

    [Theory]
    [MemberData(nameof(AllPoints))]
    public void Create_GivesTheIdsOfTheIdentifierRules(int naifId, int centre, int barycentre)
    {
        // Act: L3 without an orbit (no SPK of 393 in Data/SolarSystem, #862)
        var point = Assert.IsType<LagrangePoint>(CelestialItem.Create(naifId));

        // Assert
        Assert.Equal(centre, point.CenterOfMotionId);
        Assert.Equal(barycentre, point.BarycenterOfMotionId);
        Assert.Equal(naifId == 393, point.InitialOrbitalParameters == null);
    }

    [Theory]
    [MemberData(nameof(PointsWithSpk))]
    public void ObserverOfAReadByIdentifiers_GivesTheIdsOfTheIdentifierRules(int naifId, int centre, int barycentre)
    {
        // Act: the point as observer of SpiceApi.ReadEphemeris by identifiers, built by CelestialItem.Create
        var read = SpiceApi.Instance.ReadEphemeris(Epoch, naifId, 399, Frames.Frame.ICRF, Aberration.None);

        // Assert
        var observer = Assert.IsType<LagrangePoint>(read.Observer);
        Assert.Equal(centre, observer.CenterOfMotionId);
        Assert.Equal(barycentre, observer.BarycenterOfMotionId);
    }

    /// <summary>
    /// An item built from custom parameters about a point (#747) is about the point and the point's barycentre: 3 for L1
    /// and L2, 0 for L4 and L5 (3 for every point before the fix).
    /// </summary>
    [Theory]
    [InlineData(391, 3)]
    [InlineData(392, 3)]
    [InlineData(394, 0)]
    [InlineData(395, 0)]
    public void SpacecraftAboutAPoint_IsAboutThePointAndItsBarycentre(int naifId, int barycentre)
    {
        // Arrange
        var point = new LagrangePoint(Point(naifId), Epoch);
        var orbit = new StateVector(new Vector3(1.0e8, 0.0, 0.0), new Vector3(0.0, 10.0, 0.0), point, Epoch, Frames.Frame.ICRF);

        // Act
        var spacecraft = new Spacecraft(-914, "S914", 100.0, orbit, 1000.0, new Clock("S914", 65536));

        // Assert
        Assert.Equal(naifId, spacecraft.CenterOfMotionId);
        Assert.Equal(barycentre, spacecraft.BarycenterOfMotionId);
    }

    /// <summary>A custom body about a point, and a spacecraft moved onto a point by a new initial orbit (#747's paths).</summary>
    [Theory]
    [InlineData(391, 3)]
    [InlineData(392, 3)]
    [InlineData(394, 0)]
    [InlineData(395, 0)]
    public void CustomBodyAndNewOrbitAboutAPoint_AreAboutThePointAndItsBarycentre(int naifId, int barycentre)
    {
        // Arrange
        var point = new LagrangePoint(Point(naifId), Epoch);
        var orbit = new StateVector(new Vector3(1.0e8, 0.0, 0.0), new Vector3(0.0, 10.0, 0.0), point, Epoch, Frames.Frame.ICRF);
        var aboutEarth = new StateVector(new Vector3(7.0e6, 0.0, 0.0), new Vector3(0.0, 7500.0, 0.0), PlanetsAndMoons.EarthBody,
            Epoch, Frames.Frame.ICRF);
        var spacecraft = new Spacecraft(-914, "S914", 100.0, aboutEarth, 1000.0, new Clock("S914", 65536));

        // Act
        var body = new CustomBody(2914001, orbit);
        spacecraft.SetInitialOrbitalParameters(orbit);

        // Assert
        Assert.Equal(naifId, body.CenterOfMotionId);
        Assert.Equal(barycentre, body.BarycenterOfMotionId);
        Assert.Equal(naifId, spacecraft.CenterOfMotionId);
        Assert.Equal(barycentre, spacecraft.BarycenterOfMotionId);
    }

    // A body from custom parameters on the orbit given
    private sealed class CustomBody(int naifId, IO.Astrodynamics.OrbitalParameters.OrbitalParameters orbit)
        : CelestialBody(naifId, "IOA_914_" + naifId, 1.0e20, 1000.0, 1000.0, orbit);
}
