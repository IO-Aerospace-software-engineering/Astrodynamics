// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Frames;
using Xunit;

namespace IO.Astrodynamics.ConformanceRunner.Tests;

/// <summary>
/// The inertial frame of <c>metadata.reference_frame</c>: the names of spec.md section 2.1 only, EME2000 and J2000 no
/// longer mapped to ICRF without a word (#456).
/// </summary>
public class FrameMapperTests
{
    [Fact]
    public void TheInertialFramesOfTheSpec_AreMapped()
    {
        Assert.Same(Frame.ICRF, FrameMapper.Map("ICRF"));
        Assert.Same(Frame.TEME, FrameMapper.Map("TEME"));
        Assert.Same(Frame.ECLIPJ2000, FrameMapper.Map("ECLIPJ2000"));
    }

    [Theory]
    [InlineData("EME2000")] // GMAT R2026a's EarthMJ2000Eq is not EME2000 (spec.md section 2, conformance-tests#13)
    [InlineData("J2000")] // SPICE's name of ICRF, which the suite writes ICRF
    [InlineData("ECLIPTIC_J2000")]
    [InlineData("icrf")]
    [InlineData("ITRF93")]
    [InlineData(null)]
    public void AnotherName_IsAnError(string name)
    {
        var exception = Assert.Throws<ArgumentException>(() => FrameMapper.Map(name));

        Assert.Contains("section 2.1", exception.Message);
    }
}
