using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.SolarSystemObjects;
using Xunit;

namespace IO.Astrodynamics.Tests.Body;

public class BarycenterTests
{
    public BarycenterTests()
    {
        TestKernels.EnsureSolarSystem();
    }

    [Fact]
    public void Create()
    {
        var earthbc = Barycenters.EarthBarycenter;
        Assert.Equal("EARTH BARYCENTER", earthbc.Name);
        Assert.Equal(3, earthbc.NaifId);
        Assert.Equal(6.0456262922775433E+24, earthbc.Mass);
        Assert.Equal(4.0350323562548006E+14, earthbc.GM);
        Assert.Equal(0, earthbc.InitialOrbitalParameters.Observer.NaifId);
    }
    
    [Fact]
    public void Mass()
    {
        var earthbc = Barycenters.EarthBarycenter;
        Assert.Equal(6.0456262922775433E+24, earthbc.Mass);
    }

    /// <summary>
    /// #818: the natural-body constructors of <see cref="CelestialBody"/> refuse a barycentre (0 to 9), which has no frame
    /// (SPICE gives it an empty frame name), with the rule of #680 for an identifier that is not a body's: an
    /// <see cref="ArgumentException"/> naming <c>naifId</c>, its message pointing to <see cref="Barycenter"/> and
    /// <see cref="CelestialItem.Create"/>. Before the fix they threw <see cref="InvalidOperationException"/> "Celestial
    /// celestialItem frame can't be defined, please check if you have loaded associated kernels", which no kernel fixes.
    /// </summary>
    [Theory]
    [InlineData(0, "SOLAR SYSTEM BARYCENTER")]
    [InlineData(3, "EARTH BARYCENTER")]
    [InlineData(9, "PLUTO BARYCENTER")]
    public void CelestialBody_OfABarycenter_IsAnArgumentError(int naifId, string name)
    {
        var naifObject = new NaifObject(naifId, name);
        Action[] constructions =
        [
            () => _ = new CelestialBody(naifId),
            () => _ = new CelestialBody(naifId, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb),
            () => _ = new CelestialBody(naifObject),
            () => _ = new CelestialBody(naifObject, Frames.Frame.ICRF, TimeSystem.Time.J2000Tdb)
        ];
        foreach (var construction in constructions)
        {
            var exception = Assert.Throws<ArgumentException>(construction);
            Assert.Equal("naifId", exception.ParamName);
            Assert.Contains(name, exception.Message);
            Assert.Contains($"new Barycenter({naifId})", exception.Message);
            Assert.Contains($"CelestialItem.Create({naifId})", exception.Message);
            Assert.DoesNotContain("frame can't be defined", exception.Message);
        }
    }

    /// <summary>
    /// #818: <see cref="CelestialItem.Create"/> of a barycentre is still a <see cref="Barycenter"/>, of SPICE's name
    /// (<c>bodc2n_c</c>: 3 EARTH BARYCENTER), and so is <c>new Barycenter</c>.
    /// </summary>
    [Fact]
    public void Create_OfABarycenter_IsABarycenter()
    {
        var created = Assert.IsType<Barycenter>(CelestialItem.Create(3));
        var built = new Barycenter(3);

        Assert.Equal(3, created.NaifId);
        Assert.Equal("EARTH BARYCENTER", created.Name);
        Assert.Equal(built.Name, created.Name);
        Assert.Equal(built.GM, created.GM);
    }
}
