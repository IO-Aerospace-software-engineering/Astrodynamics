// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Math;
using Xunit;

namespace IO.Astrodynamics.Tests.Math;

/// <summary>
/// <see cref="SpecialFunctions.NormalizeAngle"/> against the double nearest x mod 2π, at 60 digits (#471): before, the
/// remainder and the turn added were those of the double 2π, 2.449e-16 below 2π, so an angle given negative came back
/// 2.449e-16 low (every result below 4 rad) and one reduced by k turns k × 2.449e-16 high.
/// </summary>
/// <remarks>
/// The references come from <c>tools/normalize_angle/normalize_angle_reference.py</c> (mpmath 1.4.1): x − 2π⌊x / 2π⌋ at
/// 60 digits rounded once, a remainder that rounds to fl(2π) written 0 and both zeros +0.0, the rule of the issue's
/// choice 4. Each is compared bit for bit, the sign of zero included, but a remainder below 1e-10 rad after k turns,
/// within the 1.4e-26 k rad of 2π that <c>Constants.TwoPiHigh</c> and <c>Constants.TwoPiLow</c> leave out.
/// </remarks>
public class NormalizeAngleReferenceTests
{
    [Theory]
        [InlineData(-6.247330366734246, 0.03585494044534012)]
        [InlineData(-6.159009534042694, 0.12417577313689268)]
        [InlineData(-4.417322485471356, 1.8658628217082305)]
        [InlineData(-4.877117797563423, 1.406067509616164)]
        [InlineData(-5.209020049100863, 1.0741652580787238)]
        [InlineData(-4.931478152002635, 1.3517071551769517)]
        [InlineData(-4.7729676188249766, 1.51021768835461)]
        [InlineData(-5.0026469824423145, 1.280538324737272)]
        [InlineData(-2.433466192466092, 3.8497191147134946)]
        [InlineData(-3.3420713592237306, 2.941113947955856)]
        [InlineData(-3.569191724060852, 2.7139935831187345)]
        [InlineData(-4.163098793973342, 2.1200865132062447)]
        [InlineData(-2.833713409743159, 3.449471897436428)]
        [InlineData(-3.682074276197324, 2.6011110309822625)]
        [InlineData(-3.912428180892613, 2.3707571262869735)]
        [InlineData(-4.12510849032323, 2.1580768168563567)]
        [InlineData(-0.9269237310413209, 5.356261576138266)]
        [InlineData(-0.49759284868676873, 5.785592458492817)]
        [InlineData(-0.8224648462609909, 5.460720460918596)]
        [InlineData(-0.49279522919936747, 5.790390077980219)]
        [InlineData(-0.07785976780386092, 6.205325539375726)]
        [InlineData(-0.9583422977038608, 5.3248430094757255)]
        [InlineData(-0.4089993660123637, 5.874185941167223)]
        [InlineData(-1.3465568253234352, 4.936628481856151)]
        [InlineData(-1e-17, 0.0)]
        [InlineData(-4.4e-16, 0.0)]
        [InlineData(-6.8e-16, 0.0)]
        [InlineData(-6.283185307179586, 2.4492935982947064e-16)]
        [InlineData(-0.0, 0.0)]
        [InlineData(6.283185307179586, 0.0)]
        [InlineData(3.141592653589793, 3.141592653589793)]
        [InlineData(-3.141592653589793, 3.1415926535897936)]
        [InlineData(1e-300, 1e-300)]
        [InlineData(7.0, 0.7168146928204135)]
        [InlineData(1000.0, 0.9735361584457501)]
        [InlineData(1000000.0, 5.925621140093852)]
        [InlineData(-1000.0, 5.309649148733836)]
        [InlineData(-1000000.0, 0.357564167085735)]
        [InlineData(13176795.633322284, 0.9999999994863459)]
        [InlineData(-13176795.633322284, 5.28318530769324)]
        [InlineData(6.283185307179587, 6.432490598706546e-16)]
        [InlineData(6.283185307179585, 6.283185307179585)]
        [InlineData(6.283185307179591, 4.195962738671156e-15)]
        [InlineData(18.84955592153876, 6.283185307179585)]
        [InlineData(18.849555921538762, 2.817925599312089e-15)]
        [InlineData(-18.84955592153876, 7.347880794884119e-16)]
        [InlineData(-18.849555921538755, 4.287501758288913e-15)]
        [InlineData(6283.185307179586, 6.283185307178944)]
    public void NormalizeAngle_IsTheNearestDoubleOfTheRemainder(double angle, double expected)
    {
        double actual = SpecialFunctions.NormalizeAngle(angle);
        if (System.Math.Abs(expected) >= 1e-10 || expected == 0.0)
        {
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(actual));
        }
        else
        {
            // A remainder below 1e-10 rad after k turns carries the 1.4e-26 k rad of 2π that the two doubles leave
            double turns = System.Math.Abs(System.Math.Floor(angle / IO.Astrodynamics.Constants.TwoPi));
            Assert.InRange(actual - expected, -1.5e-26 * turns, 1.5e-26 * turns);
        }
    }

    [Theory]
    [InlineData(-1e-17)]
    [InlineData(-4.4e-16)]
    [InlineData(-6.283185307179586)]
    [InlineData(6.283185307179586)]
    [InlineData(-0.0)]
    [InlineData(1000.0)]
    [InlineData(-1000.0)]
    public void NormalizeAngle_IsIdempotent_AndBelow360Degrees(double angle)
    {
        double once = SpecialFunctions.NormalizeAngle(angle);
        Assert.Equal(BitConverter.DoubleToInt64Bits(once), BitConverter.DoubleToInt64Bits(SpecialFunctions.NormalizeAngle(once)));
        Assert.InRange(once, 0.0, IO.Astrodynamics.Constants.TwoPi);
        Assert.True(once < IO.Astrodynamics.Constants.TwoPi);
        Assert.True(once * IO.Astrodynamics.Constants.Rad2Deg < 360.0);
    }

    // Beyond 2^22 turns (2.6e7 rad) k TwoPiHigh rounds: the remainder is within the spacing of the angle of the double
    // nearest x mod 2π (#471; the references of tools/normalize_angle/normalize_angle_reference.py)
    [Theory]
    [InlineData(1e9, 0.5773954235013852)]
    [InlineData(-9.5e9, 3.9395214375062206)]
    [InlineData(1e15, 2.1096981170701126)]
    public void NormalizeAngle_BeyondTwoToThe22Turns_IsWithinTheSpacingOfTheAngle(double angle, double expected)
    {
        double actual = SpecialFunctions.NormalizeAngle(angle);
        double spacing = System.Math.BitIncrement(System.Math.Abs(angle)) - System.Math.Abs(angle);
        Assert.True(System.Math.Abs(actual - expected) <= spacing, $"{actual:R} against {expected:R}");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NormalizeAngle_NotFinite_IsNaN(double angle)
    {
        Assert.True(double.IsNaN(SpecialFunctions.NormalizeAngle(angle)));
    }
}
