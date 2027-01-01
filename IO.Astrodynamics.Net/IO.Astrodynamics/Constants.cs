namespace IO.Astrodynamics;

public static class Constants
{
    /// <summary>
    /// Gravitational constant m3/kg/s2 (<c>G</c> before 11.0.0, R27 of #668).
    /// </summary>
    public const double GravitationalConstant = 6.67430e-11;

    public const double AU = 149597870700.0;
    public const double Deg2Rad = System.Math.PI / 180.0;
    public const double Rad2Deg = 180.0 / System.Math.PI;
    /// <summary>
    /// 2π (<c>_2PI</c> before 11.0.0, R24 of #668): the double nearest 2π, 2.449e-16 below it.
    /// </summary>
    public const double TwoPi = 2.0 * System.Math.PI;

    // 2π in two doubles (W. J. Cody, W. Waite, Software Manual for the Elementary Functions, Prentice-Hall, 1980,
    // confirmed by S. Guillet, 2026-10-31; four times pio2_1 and pio2_1t of fdlibm's e_rem_pio2.c, Sun Microsystems,
    // 1993, confirmed by S. Guillet, 2026-10-31): TwoPiHigh, 2π truncated to 33 bits (31 significant), so k TwoPiHigh is
    // exact for |k| < 2^22; TwoPiLow = fl(2π − TwoPiHigh); 2π − TwoPiHigh − TwoPiLow = 1.4e-26 (mpmath at 80 digits, #453).
    // The Kepler solver (#453) and the reduction of an angle to [0, 2π) (SpecialFunctions.NormalizeAngle, #471) take them
    internal const double TwoPiHigh = 6.2831853069365025;
    internal const double TwoPiLow = 2.430840202602477e-10;
    /// <summary>
    /// π/2 (<c>PI2</c> before 11.0.0, R24 of #668).
    /// </summary>
    public const double HalfPi = 0.5 * System.Math.PI;
    public const double PI = System.Math.PI;
    /// <summary>
    /// Standard gravity g0 in m/s2 (<c>g0</c> before 11.0.0, R27 of #668).
    /// </summary>
    public const double StandardGravity = 9.80665;
    public const double AngularTolerance = 0.00174533;
    public const double CivilTwilight = 6.0 * Deg2Rad;
    public const double NauticalTwilight = 12.0 * Deg2Rad;
    public const double AstronomicalTwilight = 18.0 * Deg2Rad;

    /// <summary>
    /// The parsec in meters: 648000/π astronomical units (IAU 2015 Resolution B2) of 149597870700 m (IAU 2012 Resolution
    /// B2), 30856775814913672.789 m, the nearest double. Before 11.0.0 it was 3.085677581e16 m, 1.59e-10 relative too small
    /// (#733).
    /// </summary>
    public const double Parsec2Meters = 3.0856775814913673E+16;
    /// <summary>
    /// The nominal solar luminosity in W, 3.828e26 W (IAU 2015 Resolution B3, confirmed by S. Guillet, 2026-12-14), the
    /// source of the solar radiation pressure and of the albedo pressure: L / (4π <see cref="AU"/>²) =
    /// 1361.1664654085755 W/m² at 1 au, IAU 2015 B3's nominal total solar irradiance of 1361 W/m² to the four digits of L,
    /// a pressure of 4.540362604480782e-6 N/m². Another reference tool (4.56e-6 N/m² at 149597870000 m) and GMAT (1367 W/m² at
    /// 149597870.691 km) default to an older flux, 0.43 % larger
    /// (#969; <c>docs/reference/force-models.md#solarradiationpressure</c>); the library keeps the IAU value, with no
    /// alignment on either tool (decided by S. Guillet, 2026-12-14).
    /// </summary>
    public const double SolarMeanRadiativeLuminosity = 3.828E+26;
    /// <summary>
    /// Speed of light in vacuum in m/s (<c>C</c> before 11.0.0, R27 of #668).
    /// </summary>
    public const double SpeedOfLight = 299792458.0;
    public const double StefanBoltzmann = 5.670374419e-8; // W m^-2 K^-4
    /// <summary>
    /// 0 °C in kelvin, the offset between the two scales (<c>Kelvin</c> before 11.0.0, R27 of #668).
    /// </summary>
    public const double ZeroCelsiusInKelvin = 273.15;
}