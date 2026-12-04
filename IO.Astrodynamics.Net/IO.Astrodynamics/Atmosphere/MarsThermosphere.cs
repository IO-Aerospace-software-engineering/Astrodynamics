// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// The global-mean thermosphere of Mars of A. I. F. Stewart (1987), in the closed form Mars-GRAM codes it (#431): a Bates
/// temperature profile from the base of the thermosphere, the 1.26 nbar level, to the exospheric temperature, and the
/// hydrostatic partial pressure of each species with the inverse-square gravity.
/// </summary>
/// <remarks>
/// <para>
/// C. G. Justus, B. F. James, D. L. Johnson (1996), "Mars Global Reference Atmospheric Model (Mars-GRAM 3.34):
/// Programmer's Guide", NASA TM-108509, subroutine THERMOS (lines THRM 27 to 124): with y = (h − Z_F) r_F / (r_F + h − Z_F),
/// r_F = R_M + Z_F (GM and R_M those of the isothermal layer, NSSDC), T = T∞ − (T∞ − T_F) exp(−y / S), H_i = k T∞ / (g_F m_i), g_F = GM / r_F², the partial pressure
/// p_i = p_F f_i exp(−y / H_i − (S / H_i) ln(T / T_F)), p_F = 1.26 nbar; n_i = p_i / (k T), ρ = Σ n_i m_i, p = Σ p_i.
/// C. G. Justus, D. L. Johnson, B. F. James (1996), "A Revised Thermosphere for the Mars Global Reference Atmospheric
/// Model (Mars-GRAM Version 3.4)", NASA TM-108513, regressions (2.1) to (2.4) of the global means on the 10.7 cm solar
/// flux at Mars, F = F10.7(1 AU) / R², and on the heliocentric distance R in AU: T∞ = 156.3 + 0.9427 F, Z_F = 197.94 −
/// 49.058 R km, T_F = 113.7 + 0.5791 F, S = 8.38 + 0.09725 F km.
/// </para>
/// <para>
/// The heavy gases at the base: the composition by volume of the NSSDC Mars fact sheet (CO₂ 95.1 %, N₂ 2.59 %, Ar 1.94 %,
/// O₂ 0.16 %, CO 0.06 %) scaled to 99 %, and O 1 %, the mean of THERMOS (THRM 90, its local-time term averaged out);
/// Stewart's own fractions are not printed in the memoranda. The light gases: the base pressures of THERMOS, He
/// 3.3e-16 T∞ bar, H₂ 2.4e-15 bar, H 5.2e-16 T∞ exp(−T∞ / 70) bar for T∞ ≤ 330 K and 5.8e-18 √T∞ exp(x) / (1 + x) bar,
/// x = 1440 / T∞, above (the two branches differ by 0.3 % at 330 K, a step in the solar input, not in the altitude).
/// </para>
/// <para>
/// A global mean: no latitude, local time or season. The closed form keeps the light gases at a non-zero limit at great
/// altitude (1.7e-18 kg/m³ at 10 000 km at the default solar input, 2.7e-19 kg/m³ at infinity).
/// </para>
/// </remarks>
internal sealed class MarsThermosphere
{
    // Boltzmann constant, J/K, and atomic mass constant, kg (CODATA 2018)
    private const double Boltzmann = 1.380649e-23;
    private const double AtomicMass = 1.66053906660e-27;

    // Pressure at the base of the thermosphere, Pa: 1.26 nbar (THERMOS, PRESSF)
    internal const double BasePressure = 1.26e-4;

    // One bar in Pa: the light gases of THERMOS are given in bar
    private const double Bar = 1.0e5;

    /// <summary>The species, in the order of <see cref="NumberDensity"/>: CO₂, N₂, Ar, O₂, CO, O, He, H₂, H.</summary>
    internal static readonly string[] Species = { "CO2", "N2", "Ar", "O2", "CO", "O", "He", "H2", "H" };

    // Molecular weights, g/mol (IUPAC standard atomic weights)
    private static readonly double[] MolecularWeight =
        { 44.0095, 28.0134, 39.948, 31.9988, 28.0101, 15.9994, 4.002602, 2.01588, 1.00794 };

    // Composition by volume of the NSSDC Mars fact sheet, CO₂, N₂, Ar, O₂, CO
    private static readonly double[] BulkComposition = { 0.951, 0.0259, 0.0194, 0.0016, 0.0006 };

    // Fraction of atomic oxygen at the base (THERMOS, F0 = 0.01 with its variability factors at 0)
    private const double OxygenFraction = 0.01;

    private readonly double _exosphericTemperature;
    private readonly double _baseTemperature;
    private readonly double _scale;
    private readonly double _baseRadius;
    private readonly double[] _baseFraction = new double[9];
    private readonly double[] _inverseScaleHeight = new double[9];
    private readonly double[] _mass = new double[9];

    /// <summary>
    /// The thermosphere of given parameters: the exospheric temperature and the temperature at the base (K), the altitude
    /// of the base (m), the scale of the temperature profile (m) and the radius the altitudes are measured from (m).
    /// </summary>
    internal MarsThermosphere(double exosphericTemperature, double baseTemperature, double baseAltitude, double scale,
        double radius)
    {
        _exosphericTemperature = exosphericTemperature;
        _baseTemperature = baseTemperature;
        BaseAltitude = baseAltitude;
        _scale = scale;
        _baseRadius = radius + baseAltitude;
        double gravity = MarsStandardAtmosphere.MarsGravitationalParameter / (_baseRadius * _baseRadius);

        double bulk = 0.0;
        foreach (double fraction in BulkComposition)
        {
            bulk += fraction;
        }

        for (int i = 0; i < BulkComposition.Length; i++)
        {
            _baseFraction[i] = BulkComposition[i] / bulk * (1.0 - OxygenFraction);
        }

        _baseFraction[5] = OxygenFraction;
        _baseFraction[6] = 3.3e-16 * exosphericTemperature * Bar / BasePressure;
        _baseFraction[7] = 2.4e-15 * Bar / BasePressure;
        double hydrogen;
        if (exosphericTemperature <= 330.0)
        {
            hydrogen = 5.2e-16 * exosphericTemperature * System.Math.Exp(-exosphericTemperature / 70.0);
        }
        else
        {
            double ratio = 1440.0 / exosphericTemperature;
            hydrogen = 5.8e-18 * System.Math.Sqrt(exosphericTemperature) * System.Math.Exp(ratio) / (1.0 + ratio);
        }

        _baseFraction[8] = hydrogen * Bar / BasePressure;

        for (int i = 0; i < MolecularWeight.Length; i++)
        {
            _mass[i] = MolecularWeight[i] * AtomicMass;
            _inverseScaleHeight[i] = gravity * _mass[i] / (Boltzmann * exosphericTemperature);
        }
    }

    /// <summary>
    /// The global-mean thermosphere of a solar input: F10.7 at 1 AU (sfu) and the heliocentric distance of Mars (AU), by
    /// the regressions (2.1) to (2.4) of NASA TM-108513.
    /// </summary>
    internal static MarsThermosphere FromSolarInput(double f107, double heliocentricDistanceAu)
    {
        double flux = f107 / (heliocentricDistanceAu * heliocentricDistanceAu);
        return new MarsThermosphere(156.3 + 0.9427 * flux, 113.7 + 0.5791 * flux,
            (197.94 - 49.058 * heliocentricDistanceAu) * 1e3, (8.38 + 0.09725 * flux) * 1e3, MarsStandardAtmosphere.MarsMeanRadius);
    }

    /// <summary>Altitude of the base of the thermosphere, the 1.26 nbar level, m.</summary>
    internal double BaseAltitude { get; }

    /// <summary>Exospheric temperature, K.</summary>
    internal double ExosphericTemperature => _exosphericTemperature;

    /// <summary>Temperature at the base, K.</summary>
    internal double BaseTemperature => _baseTemperature;

    /// <summary>Scale of the temperature profile, m.</summary>
    internal double Scale => _scale;

    // y, the altitude above the base scaled by the inverse-square gravity, written (h − Z_F) / (1 + (h − Z_F) / r_F)
    // so that it does not overflow, and dy/dh
    private (double Y, double Slope) Scaled(double altitude)
    {
        double above = altitude - BaseAltitude;
        double ratio = _baseRadius / (_baseRadius + above);
        return (above / (1.0 + above / _baseRadius), ratio * ratio);
    }

    /// <summary>Temperature at an altitude at or above the base, K.</summary>
    internal double Temperature(double altitude) =>
        _exosphericTemperature - (_exosphericTemperature - _baseTemperature) * System.Math.Exp(-Scaled(altitude).Y / _scale);

    /// <summary>
    /// Density (kg/m³), pressure (Pa), temperature (K) and dρ/dh (kg/m⁴) at an altitude at or above the base, without
    /// allocating.
    /// </summary>
    internal (double Density, double Pressure, double Temperature, double DensitySlope) Evaluate(double altitude)
    {
        var (y, slope) = Scaled(altitude);
        double decay = System.Math.Exp(-y / _scale);
        double temperature = _exosphericTemperature - (_exosphericTemperature - _baseTemperature) * decay;
        double logTemperatureRatio = System.Math.Log(temperature / _baseTemperature);
        // dT/dy and the factor 1 + S (dT/dy) / T of d ln p_i / dy = −(1 + S T′_y / T) / H_i
        double temperatureSlope = (_exosphericTemperature - _baseTemperature) / _scale * decay;
        double factor = 1.0 + _scale * temperatureSlope / temperature;

        double density = 0.0, pressure = 0.0, densitySlope = 0.0;
        for (int i = 0; i < _mass.Length; i++)
        {
            double partial = BasePressure * _baseFraction[i] *
                             System.Math.Exp(-_inverseScaleHeight[i] * (y + _scale * logTemperatureRatio));
            double partialDensity = partial * _mass[i] / (Boltzmann * temperature);
            pressure += partial;
            density += partialDensity;
            densitySlope += partialDensity * (-factor * _inverseScaleHeight[i] - temperatureSlope / temperature) * slope;
        }

        return (density, pressure, temperature, densitySlope);
    }

    /// <summary>Number density of the species of index <paramref name="species"/> (<see cref="Species"/>), m⁻³.</summary>
    internal double NumberDensity(int species, double altitude)
    {
        var (y, _) = Scaled(altitude);
        double temperature = Temperature(altitude);
        double partial = BasePressure * _baseFraction[species] *
                         System.Math.Exp(-_inverseScaleHeight[species] *
                                         (y + _scale * System.Math.Log(temperature / _baseTemperature)));
        return partial / (Boltzmann * temperature);
    }
}
