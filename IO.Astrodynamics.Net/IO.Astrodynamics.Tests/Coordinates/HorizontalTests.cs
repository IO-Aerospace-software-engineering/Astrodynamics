using IO.Astrodynamics.Coordinates;

namespace IO.Astrodynamics.Tests.Coordinates;

using System;
using Xunit;

public class HorizontalTests
{
    [Fact]
    public void Constructor_ShouldInitializePropertiesCorrectly()
    {
        // Arrange
        double azimuth = 45.0;
        double elevation = 30.0;
        double range = 1000.0;
        TimeSystem.Time epoch = TimeSystem.Time.J2000Utc;

        // Act
        var horizontal = new Horizontal(azimuth, elevation, range, epoch);

        // Assert
        Assert.Equal(azimuth, horizontal.Azimuth);
        Assert.Equal(elevation, horizontal.Elevation);
        Assert.Equal(range, horizontal.Range);
        Assert.Equal(epoch, horizontal.Epoch);
    }

    [Fact]
    public void Equals_ShouldReturnTrue_WhenPropertiesAreEqual()
    {
        // Arrange
        double azimuth = 45.0;
        double elevation = 30.0;
        double range = 1000.0;
        TimeSystem.Time epoch = TimeSystem.Time.J2000Utc;

        var horizontal1 = new Horizontal(azimuth, elevation, range, epoch);
        var horizontal2 = new Horizontal(azimuth, elevation, range, epoch);

        // Act & Assert
        Assert.True(horizontal1.Equals(horizontal2));
    }

    [Fact]
    public void Equals_ShouldReturnFalse_WhenPropertiesDiffer()
    {
        // Arrange
        double azimuth1 = 45.0;
        double elevation1 = 30.0;
        double range1 = 1000.0;
        TimeSystem.Time epoch1 = TimeSystem.Time.J2000Utc;

        double azimuth2 = 50.0;
        double elevation2 = 35.0;
        double range2 = 1100.0;
        TimeSystem.Time epoch2 = TimeSystem.Time.J2000Utc.AddHours(1);

        var horizontal1 = new Horizontal(azimuth1, elevation1, range1, epoch1);
        var horizontal2 = new Horizontal(azimuth2, elevation2, range2, epoch2);

        // Act & Assert
        Assert.False(horizontal1.Equals(horizontal2));
    }

    [Fact]
    public void GetHashCode_ShouldReturnSameHashCode_WhenPropertiesAreEqual()
    {
        // Arrange
        double azimuth = 45.0;
        double elevation = 30.0;
        double range = 1000.0;
        TimeSystem.Time epoch = TimeSystem.Time.J2000Utc;

        var horizontal1 = new Horizontal(azimuth, elevation, range, epoch);
        var horizontal2 = new Horizontal(azimuth, elevation, range, epoch);

        // Act
        var hashCode1 = horizontal1.GetHashCode();
        var hashCode2 = horizontal2.GetHashCode();

        // Assert
        Assert.Equal(hashCode1, hashCode2);
    }

    [Fact]
    public void ToString_ShouldReturnExpectedFormat()
    {
        // Arrange
        double azimuth = 45.0;
        double elevation = 30.0;
        double range = 1000.0;
        TimeSystem.Time epoch = TimeSystem.Time.J2000Utc;

        var horizontal = new Horizontal(azimuth, elevation, range, epoch);

        // Act
        var result = horizontal.ToString();

        // Assert
        // The range rate since #997, NaN from the constructor of four parameters
        var expected = $"Horizontal {{ Azimuth = {azimuth}, Elevation = {elevation}, Range = {range}, RangeRate = {double.NaN}, Epoch = {epoch} }}";
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Deconstruct_ShouldReturnCorrectValues()
    {
        // Arrange
        double azimuth = 45.0;
        double elevation = 30.0;
        double range = 1000.0;
        TimeSystem.Time epoch = TimeSystem.Time.J2000Utc;

        var horizontal = new Horizontal(azimuth, elevation, range, epoch);

        // Act
        var (deconstructedAzimuth, deconstructedElevation, deconstructedRange, deconstructedEpoch) = horizontal;

        // Assert
        Assert.Equal(azimuth, deconstructedAzimuth);
        Assert.Equal(elevation, deconstructedElevation);
        Assert.Equal(range, deconstructedRange);
        Assert.Equal(epoch, deconstructedEpoch);
    }

    [Fact]
    public void RangeRate()
    {
        var epoch = TimeSystem.Time.J2000Utc;
        var given = new Horizontal(azimuth: 1.0, elevation: 0.5, range: 2e6, rangeRate: -3.5e3, epoch: epoch);
        Assert.Equal(-3.5e3, given.RangeRate);
        Assert.Equal(1.0, given.Azimuth);
        Assert.Equal(0.5, given.Elevation);
        Assert.Equal(2e6, given.Range);
        LabelAssert.Equal(epoch, given.Epoch);

        // Not given: NaN from the constructor of four parameters, which equals itself; 0 for default and an initializer
        var notGiven = new Horizontal(1.0, 0.5, 2e6, epoch);
        Assert.True(double.IsNaN(notGiven.RangeRate));
        Assert.Equal(notGiven, new Horizontal(1.0, 0.5, 2e6, epoch));
        Assert.Equal(notGiven.GetHashCode(), new Horizontal(1.0, 0.5, 2e6, epoch).GetHashCode());
        Assert.NotEqual(notGiven, given);
        Assert.Equal(0.0, default(Horizontal).RangeRate);
        Assert.Equal(0.0, new Horizontal { Azimuth = 1.0 }.RangeRate);

        // with keeps the range rate it does not set
        Assert.Equal(-3.5e3, (given with { Range = 1e6 }).RangeRate);
        Assert.Equal(7.0, (given with { RangeRate = 7.0 }).RangeRate);

        var (azimuth, elevation, range, rangeRate, deconstructedEpoch) = given;
        Assert.Equal(1.0, azimuth);
        Assert.Equal(0.5, elevation);
        Assert.Equal(2e6, range);
        Assert.Equal(-3.5e3, rangeRate);
        LabelAssert.Equal(epoch, deconstructedEpoch);
        var (_, _, _, fourthOfFour) = given;
        LabelAssert.Equal(epoch, fourthOfFour);
    }
}
