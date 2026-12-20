// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using IO.Astrodynamics.Body;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

/// <summary>
/// The type <see cref="CelestialBody.ToString"/> prints (#746): every body prints one, <c>Site</c> for a site identifier
/// (body × 1000 + site) of a body SPICE names, as #651 classifies it, <c>Unknown</c> for an identifier no category holds;
/// before, both printed an empty type (on a85098d, before #651, a site printed <c>Asteroid</c>).
/// </summary>
public class CelestialBodyTypeTests
{
    public CelestialBodyTypeTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    // A body from custom parameters, of the identifier given: no kernel read
    private sealed class CustomBody(int naifId) : CelestialBody(naifId, "IOA_746_" + naifId, 1.0e20, 1000.0, 1000.0);

    [Theory]
    [InlineData(399013)] // DSS-13, a site of the Earth
    [InlineData(399065)] // DSS-65
    public void ToString_OfASiteOfTheKernels_PrintsSite(int naifId)
    {
        Assert.Equal("Site", ToStringLines.Value(new CelestialBody(naifId).ToString(), "Type :"));
    }

    [Theory]
    [InlineData(399013, "Site", CelestialBodyType.Site)] // a site of the Earth, a body SPICE names
    [InlineData(301005, "Site", CelestialBodyType.Site)] // a site of the Moon
    [InlineData(50, "Unknown", CelestialBodyType.Unknown)] // between the barycentres and the Sun and the planets: no category
    [InlineData(100, "Unknown", CelestialBodyType.Unknown)]
    [InlineData(1000, "Unknown", CelestialBodyType.Unknown)]
    [InlineData(399000, "Asteroid", CelestialBodyType.Asteroid)] // a site number 0 is no site: above 1000, an asteroid as #651 classifies it
    [InlineData(2000433, "Asteroid", CelestialBodyType.Asteroid)] // control: unchanged
    [InlineData(399, "Planet", CelestialBodyType.Planet)] // control
    [InlineData(301, "Moon", CelestialBodyType.Moon)] // control
    [InlineData(3, "Barycenter", CelestialBodyType.Barycenter)] // control
    [InlineData(10, "Star", CelestialBodyType.Star)] // control
    [InlineData(391, "Lagrange point", CelestialBodyType.LagrangePoint)] // control
    public void ToString_OfACustomBody_PrintsTheTypeOfItsIdentifier(int naifId, string type, object bodyType)
    {
        // The word of the text and the internal classification the command-line tool writes are one (#1038)
        var body = new CustomBody(naifId);
        Assert.Equal(type, ToStringLines.Value(body.ToString(), "Type :"));
        Assert.Equal((CelestialBodyType)bodyType, body.BodyType);
    }
}
