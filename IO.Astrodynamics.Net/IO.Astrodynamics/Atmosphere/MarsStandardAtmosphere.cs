// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// Simple Mars atmospheric model.
/// </summary>
/// <remarks>
/// <para>
/// Simplified analytical model. Uses only altitude - ignores time, position, and seasonal variations.
/// Below <see cref="IsothermalLayerBase"/> (49.887 km), the curve fit of the NASA Glenn Research Center, "Mars
/// Atmosphere Model - Metric Units" (Beginner's Guide to Aeronautics): T = −31 − 0.000998 h °C below 7 km,
/// T = −23.4 − 0.00222 h °C above, p = 0.699 exp(−0.00009 h) kPa, ρ = p / [0.1921 (T + 273.1)], the fit's own offset
/// of 273.1, not the 273.15 of the Celsius scale (#438, decided by S. Guillet, 2026-11-17; before 11.0.0 the density took
/// 273.15 and was 2.1e-4 to 3.6e-4 below the published fit). Above it, where that temperature reaches −134.15 °C, the
/// 139 K of the isothermal layer of A. Seiff, "Post-Viking models for the structure of the summer
/// atmosphere of Mars", in The Mars Reference Atmosphere, A. J. Kliore (ed.), Advances in Space Research 2(2) (1982),
/// isothermal at 139 K from 72 to 100 km: the temperature held at 139 K and the hydrostatic pressure of Seiff's
/// equation at constant temperature with the inverse-square gravity, p = p_b exp(−(GM / (R T_b)) (h − h_b) /
/// ((R_M + h_b)(R_M + h))), R = 192.1 J/(kg K) the gas constant of the curve fit, GM and R_M the gravitational
/// parameter and the volumetric mean radius of Mars of the NSSDC Mars fact sheet (confirmed by S. Guillet, 2026-10-24). The
/// curve fit is not hydrostatic, so the layer is reached over <see cref="TransitionWidth"/> (5 km), where ln p and T go
/// from one to the other by a quintic smootherstep: the density and its first two derivatives are continuous. The
/// absolute temperature goes there from that of the curve fit, T + 273.1 (138.95 K at the base), to 139 K, and the
/// temperature in °C from that of the curve fit to 139 − 273.15 = −134.15 °C: the offset of the curve fit is blended into
/// that of the Celsius scale by the same smootherstep. The layer above the transition does not depend on the offset.
/// Without it the absolute temperature reached 0 K at 112.5 km, the density was infinite there and negative above,
/// and drag pushed a spacecraft along its velocity (#422).
/// </para>
/// <para>
/// The two branches of the curve fit do not meet at 7 km (−37.99 °C below, −38.94 °C above): the density rose by
/// 0.41 % there, and RK7(8) stopped there (#433). Over 2 <see cref="CurveFitTransitionHalfWidth"/> (500 m) centred on
/// 7 km, T goes from one branch to the other by the same smootherstep, the pressure being the same on both: the density
/// and its first two derivatives are continuous, within 0.20 % of the curve fit, which is unchanged bit for bit outside
/// that interval.
/// </para>
/// <para>
/// Above the base of the thermosphere, the 1.26 nbar level Z_F (123.2 km at the default solar input, 116 to 130 km over
/// the orbit of Mars), the global-mean thermosphere of A. I. F. Stewart (1987) in the closed form of Mars-GRAM (NASA
/// TM-108509 and TM-108513, <see cref="MarsThermosphere"/>), of a solar input: <see cref="F107"/>, the 10.7 cm solar flux
/// at 1 AU, and <see cref="HeliocentricDistance"/>, the distance of Mars from the Sun (#431). The layer is reached over
/// <see cref="ThermosphereTransitionWidth"/> (20 km) above Z_F, where ln ρ, ln p and T go from the layer to the
/// thermosphere by the quintic smootherstep: the density and its first two derivatives are continuous. Below Z_F the
/// model does not depend on the solar input. Before 11.2.0 the layer went on at 139 K above 100 km: from 120 to 180 km
/// its density was 1.4 to 3.4 times that of the Mars Climate Database v6.2 (geometric means of 12 diurnal-mean cases
/// at each of its three EUV levels; 2.4 to 3.1 at its average level), and above 190 km it collapsed (0.45 times at 200 km, 2e-4 at 300 km, 2e-8 at 400 km).
/// </para>
/// <para>
/// Domain: the density is positive, continuous and decreasing at every altitude. Against Seiff's nominal northern
/// summer mid-latitude model it is within 0.96 to 1.11 up to 20 km and within a factor 2.81 from 20 to 100 km. The
/// thermosphere is a global mean of the altitude alone: against the Mars Climate Database v6.2 (diurnal means at four
/// seasons and three latitudes, its EUV minimum, average and maximum taken as F10.7 70, 130 and 200) its geometric mean
/// is 0.94 to 2.2 from 140 to 400 km, the cases spreading from 0.32 to 7.5 times (latitude, season and local time,
/// which it does not model). At great altitude the light gases of the closed form keep a non-zero limit.
/// </para>
/// <para>
/// Atmospheric drag reads the density from the altitude without building a context
/// (<see cref="IGeodeticDensityModel"/>), so a derived class that re-implements <see cref="IAtmosphericModel"/> is not
/// used by drag, as for <see cref="Nrlmsise00Model"/>. Its density depends on the altitude alone, so the drag
/// partials take its derivative in closed form (<see cref="IAltitudeDensityDerivative"/>).
/// </para>
/// </remarks>
public class MarsStandardAtmosphere : IAtmosphericModel, IGeodeticDensityModel, IAltitudeDensityDerivative
{
    /// <summary>The default 10.7 cm solar flux at 1 AU, sfu: 130, the medium solar level of the MTGCM data of Mars-GRAM.</summary>
    internal const double DefaultF107 = 130.0;

    /// <summary>The default heliocentric distance, AU: the semi-major axis of Mars, NSSDC Mars fact sheet.</summary>
    internal const double DefaultHeliocentricDistanceAu = 1.52366231;

    // The heliocentric distances accepted, AU: Mars's orbit, 1.381 to 1.666 AU
    internal const double MinimumHeliocentricDistanceAu = 1.38;
    internal const double MaximumHeliocentricDistanceAu = 1.67;

    // The largest F10.7 accepted, sfu: the domain over which the junction was measured decreasing (#431)
    internal const double MaximumF107 = 1000.0;

    /// <summary>
    /// Width of the transition from the isothermal layer to the thermosphere, m: above the base of the thermosphere,
    /// where the layer is 1.4 (perihelion) to 10 (aphelion) times denser, ln ρ, ln p and T go from one to the other over
    /// 20 km (#431).
    /// </summary>
    internal const double ThermosphereTransitionWidth = 20000.0;

    private readonly MarsThermosphere _thermosphere;

    /// <summary>
    /// The Mars atmosphere at the default solar input: F10.7 = 130 sfu at 1 AU, and Mars at the semi-major axis of its
    /// orbit, 1.52366231 AU.
    /// </summary>
    public MarsStandardAtmosphere() : this(DefaultF107, DefaultHeliocentricDistanceAu * Constants.AU)
    {
    }

    /// <summary>
    /// The Mars atmosphere of a solar input, which sets its thermosphere (above about 120 km).
    /// </summary>
    /// <param name="f107">The 10.7 cm solar flux at 1 AU, in sfu (10⁻²² W m⁻² Hz⁻¹), in (0, 1000]; the regressions of the
    /// thermosphere are fitted on the flux at Mars, F10.7 / R², from 26 to 98 sfu (68 to 206 sfu at 1 AU), the scale of
    /// its temperature on 41 to 68 sfu at Mars only (80 to 150 at 1 AU), and extrapolated outside.</param>
    /// <param name="heliocentricDistance">The distance of Mars from the Sun, in m, from 1.38 to 1.67 AU (its orbit, 1.381
    /// to 1.666 AU): <c>1.45 * Constants.AU</c>.</param>
    /// <exception cref="System.ArgumentOutOfRangeException">An argument is not finite or outside its range.</exception>
    public MarsStandardAtmosphere(double f107, double heliocentricDistance)
    {
        if (!double.IsFinite(f107) || f107 <= 0.0 || f107 > MaximumF107)
        {
            throw new System.ArgumentOutOfRangeException(nameof(f107), f107,
                "The 10.7 cm solar flux at 1 AU must be finite and in (0, 1000] sfu.");
        }

        double distance = heliocentricDistance / Constants.AU;
        if (!double.IsFinite(heliocentricDistance) || distance < MinimumHeliocentricDistanceAu ||
            distance > MaximumHeliocentricDistanceAu)
        {
            throw new System.ArgumentOutOfRangeException(nameof(heliocentricDistance), heliocentricDistance,
                "The heliocentric distance of Mars must be finite and from 1.38 to 1.67 AU, in m.");
        }

        F107 = f107;
        HeliocentricDistance = heliocentricDistance;
        _thermosphere = MarsThermosphere.FromSolarInput(f107, distance);
    }

    /// <summary>The 10.7 cm solar flux at 1 AU of the thermosphere, in sfu.</summary>
    public double F107 { get; }

    /// <summary>The distance of Mars from the Sun of the thermosphere, in m.</summary>
    public double HeliocentricDistance { get; }

    /// <summary>The thermosphere of the solar input.</summary>
    internal MarsThermosphere Thermosphere => _thermosphere;

    /// <summary>Altitude of the base of the thermosphere, the 1.26 nbar level, m.</summary>
    internal double ThermosphereBase => _thermosphere.BaseAltitude;

    // Temperature of the isothermal layer, K: Seiff (1982), 139 K from 72 to 100 km
    private const double IsothermalLayerTemperature = 139.0;

    /// <summary>
    /// Altitude of the base of the isothermal layer, m: where the temperature of the curve fit, −23.4 − 0.00222 h °C,
    /// reaches <see cref="IsothermalLayerTemperature"/> on the Celsius scale (−134.15 °C), about 49 887.387 m. With the
    /// curve fit's own offset (273.1) its absolute temperature there is 138.95 K; the transition takes it to 139 K (#438).
    /// </summary>
    internal const double IsothermalLayerBase = (Constants.ZeroCelsiusInKelvin - 23.4 - IsothermalLayerTemperature) / 0.00222;

    // GM (m³/s²) and volumetric mean radius (m) of Mars, NSSDC Mars fact sheet (confirmed by S. Guillet, 2026-10-24)
    internal const double MarsGravitationalParameter = 4.2828e13;
    internal const double MarsMeanRadius = 3389.5e3;

    // Gas constant of the curve fit, J/(kg K): ρ = p / (0.1921 T_K) with p in kPa
    private const double GasConstant = 192.1;

    /// <summary>
    /// The offset from °C to K of the curve fit of the NASA Glenn Research Center, ρ = p / [0.1921 (T + 273.1)]: its own
    /// 273.1, not the 273.15 of the Celsius scale (<see cref="Constants.ZeroCelsiusInKelvin"/>), which takes over in the layer (#438).
    /// </summary>
    internal const double CurveFitKelvin = 273.1;

    // GM / (R T_b), m: the exponent of the hydrostatic pressure of the layer
    private const double HydrostaticLength = MarsGravitationalParameter / (GasConstant * IsothermalLayerTemperature);

    // Radius of the base of the layer, m
    private const double LayerBaseRadius = MarsMeanRadius + IsothermalLayerBase;

    // Pressure of the curve fit at the base of the layer, kPa
    private static readonly double LayerBasePressure = 0.699 * System.Math.Exp(-0.00009 * IsothermalLayerBase);

    /// <summary>
    /// Get complete atmospheric data at given context.
    /// </summary>
    /// <param name="context">Atmospheric context (only altitude is used).</param>
    /// <returns>Atmosphere record with temperature, pressure, and density.</returns>
    public Atmosphere GetAtmosphere(IAtmosphericContext context)
    {
        return new Atmosphere
        {
            Temperature = GetTemperature(context),
            Pressure = GetPressure(context),
            Density = GetDensity(context)
        };
    }

    /// <summary>
    /// Get temperature at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context (only altitude is used).</param>
    /// <returns>Temperature in Celsius.</returns>
    public double GetTemperature(IAtmosphericContext context)
    {
        return Temperature(context.Altitude);
    }

    /// <summary>
    /// Get pressure at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context (only altitude is used).</param>
    /// <returns>Pressure in kPa.</returns>
    public double GetPressure(IAtmosphericContext context)
    {
        return Pressure(context.Altitude);
    }

    /// <summary>
    /// Get density at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context (only altitude is used).</param>
    /// <returns>Density in kg/m³.</returns>
    public double GetDensity(IAtmosphericContext context)
    {
        return Density(context.Altitude);
    }

    /// <summary>
    /// Density at an altitude, without allocating: the value of <see cref="GetDensity(IAtmosphericContext)"/> for the
    /// same altitude, the same double. The position and the epoch are not used.
    /// </summary>
    double IGeodeticDensityModel.GetDensity(double altitude, double geodeticLatitude, double geodeticLongitude,
        in TimeSystem.Time epoch)
    {
        return Density(altitude);
    }

    /// <summary>
    /// Width of the transition from the curve fit to the layer, m: above <see cref="IsothermalLayerBase"/>, ln p and T go
    /// from the curve fit to the layer over 5 km, so that the density and its first two derivatives are continuous; the
    /// slope of the curve fit, d ln ρ/dh = −7.4e-5 /m, and that of the layer, −1.36e-4 /m, differ by 83 %, which stopped
    /// RK7(8) with the variational equations in the step control on the base (#422).
    /// </summary>
    internal const double TransitionWidth = 5000.0;

    // Weight of the layer in the transition and its derivative in altitude: the quintic smootherstep, 0 at the base and 1
    // at the end of the transition
    private static (double Weight, double Slope) Blend(double altitude) =>
        Smootherstep.At(altitude, IsothermalLayerBase, TransitionWidth);

    /// <summary>
    /// Half-width of the transition between the two branches of the curve fit, m: over 500 m centred on 7 km, T goes
    /// from −31 − 0.000998 h to −23.4 − 0.00222 h °C by the quintic smootherstep, so that the density and its first two
    /// derivatives are continuous (#433); the branches do not meet (−37.99 °C below, −38.94 °C above, the density
    /// rising by 0.41 %), and the pressure of the curve fit is the same on both.
    /// </summary>
    internal const double CurveFitTransitionHalfWidth = 250.0;

    private const double CurveFitBoundary = 7000.0;

    // Weight of the upper branch of the curve fit around 7 km and its derivative in altitude
    private static (double Weight, double Slope) CurveFitBlend(double altitude) =>
        Smootherstep.At(altitude, CurveFitBoundary - CurveFitTransitionHalfWidth, 2.0 * CurveFitTransitionHalfWidth);

    private static bool InCurveFitTransition(double altitude) =>
        altitude >= CurveFitBoundary - CurveFitTransitionHalfWidth &&
        altitude < CurveFitBoundary + CurveFitTransitionHalfWidth;

    // Temperatures of the branches of the curve fit below and above 7 km, °C
    private static double LowerCurveFitTemperature(double altitude) => -31.0 - 0.000998 * altitude;

    private static double UpperCurveFitTemperature(double altitude) => -23.4 - 0.00222 * altitude;

    private static double CurveFitLogPressure(double altitude) => System.Math.Log(0.699) - 0.00009 * altitude;

    private static double LayerLogPressure(double altitude) =>
        System.Math.Log(LayerBasePressure) - HydrostaticLength * (altitude - IsothermalLayerBase) /
        (LayerBaseRadius * (MarsMeanRadius + altitude));

    // Absolute temperature of the curve fit above 7 km, K, with its own offset (#438)
    private static double CurveFitTemperature(double altitude) => CurveFitKelvin - 23.4 - 0.00222 * altitude;

    /// <summary>
    /// dρ/dh, by differentiation of the closed form of the branch the altitude falls in. Below
    /// <see cref="IsothermalLayerBase"/>: ρ = P / (0.1921 T_K), T_K = T + 273.1 (#438), P ∝ exp(−0.00009 h), so
    /// dρ/dh = ρ (−0.00009 − T_K′ / T_K),
    /// with T_K′ = −0.000998 K/m below 7 km and −0.00222 K/m above; in the transition around 7 km,
    /// T_K′ = (1 − w)(−0.000998) + w (−0.00222) + w′ (T_above − T_below). In the transition to the layer:
    /// d ln p/dh = (1 − w) s_fit + w s_layer + w′ (ln p_layer − ln p_fit) and T_K′ = (1 − w)(−0.00222) + w′ (139 − T_fit),
    /// T_fit = T + 273.1 the absolute temperature of the curve fit,
    /// so dρ/dh = ρ (d ln p/dh − T_K′ / T_K).
    /// In the isothermal layer: d ln p/dh = −(GM / (R T_b)) / (R_M + h)², so dρ/dh = −ρ (GM / (R T_b)) / (R_M + h)².
    /// In the thermosphere: dρ/dh = Σ ρ_i (−(1 + S T′_y / T) / H_i − T′_y / T) dy/dh (<see cref="MarsThermosphere"/>); in its
    /// transition, d ln ρ/dh = (1 − w) d ln ρ_layer/dh + w d ln ρ_thermosphere/dh + w′ (ln ρ_thermosphere − ln ρ_layer).
    /// </summary>
    double IAltitudeDensityDerivative.GetDensityAltitudeDerivative(double altitude)
    {
        if (altitude < ThermosphereBase)
        {
            return LayerDensitySlope(altitude);
        }

        var thermosphere = _thermosphere.Evaluate(altitude);
        var (weight, weightSlope) = ThermosphereBlend(altitude);
        if (weight >= 1.0)
        {
            return thermosphere.DensitySlope;
        }

        // ln ρ = (1 − w) ln ρ_layer + w ln ρ_thermosphere, the density of Density(altitude) without evaluating either
        // branch again
        double layer = LayerDensity(altitude);
        double logLayer = System.Math.Log(layer);
        double logThermosphere = System.Math.Log(thermosphere.Density);
        double logSlope = (1.0 - weight) * LayerDensitySlope(altitude) / layer +
                          weight * thermosphere.DensitySlope / thermosphere.Density +
                          weightSlope * (logThermosphere - logLayer);
        return System.Math.Exp((1.0 - weight) * logLayer + weight * logThermosphere) * logSlope;
    }

    // dρ/dh of the curve fit and the isothermal layer, below the thermosphere and extended above its base
    private static double LayerDensitySlope(double altitude)
    {
        if (altitude >= IsothermalLayerBase)
        {
            double radius = MarsMeanRadius + altitude;
            double layerSlope = -HydrostaticLength / (radius * radius);
            var (w, dw) = Blend(altitude);
            if (w >= 1.0)
            {
                return LayerDensity(altitude) * layerSlope;
            }

            double logPressureSlope = (1.0 - w) * -0.00009 + w * layerSlope +
                                      dw * (LayerLogPressure(altitude) - CurveFitLogPressure(altitude));
            double temperature = (1.0 - w) * CurveFitTemperature(altitude) + w * IsothermalLayerTemperature;
            double temperatureSlope = (1.0 - w) * -0.00222 +
                                      dw * (IsothermalLayerTemperature - CurveFitTemperature(altitude));
            return LayerDensity(altitude) * (logPressureSlope - temperatureSlope / temperature);
        }

        if (InCurveFitTransition(altitude))
        {
            var (w, dw) = CurveFitBlend(altitude);
            double lower = LowerCurveFitTemperature(altitude);
            double upper = UpperCurveFitTemperature(altitude);
            double temperatureSlope = (1.0 - w) * -0.000998 + w * -0.00222 + dw * (upper - lower);
            return LayerDensity(altitude) * (-0.00009 - temperatureSlope / AbsoluteTemperature(altitude));
        }

        double slope = altitude < CurveFitBoundary ? -0.000998 : -0.00222;
        return LayerDensity(altitude) * (-0.00009 - slope / AbsoluteTemperature(altitude));
    }

    // Weight of the thermosphere above its base and its derivative in altitude: the quintic smootherstep, 0 at the base
    // and 1 at the end of the transition
    private (double Weight, double Slope) ThermosphereBlend(double altitude) =>
        Smootherstep.At(altitude, ThermosphereBase, ThermosphereTransitionWidth);

    // Temperature in °C: that of the layer below the base of the thermosphere, the blend of the absolute temperatures in
    // the transition, the thermosphere's above
    private double Temperature(double altitude)
    {
        if (altitude < ThermosphereBase)
        {
            return LayerTemperature(altitude);
        }

        var (weight, _) = ThermosphereBlend(altitude);
        double thermosphere = _thermosphere.Temperature(altitude);
        double absolute = weight >= 1.0
            ? thermosphere
            : (1.0 - weight) * AbsoluteTemperature(altitude) + weight * thermosphere;
        return absolute - Constants.ZeroCelsiusInKelvin;
    }

    // Pressure in kPa: that of the layer below the base of the thermosphere, the blend of ln p in the transition, the
    // thermosphere's above
    private double Pressure(double altitude)
    {
        if (altitude < ThermosphereBase)
        {
            return LayerPressure(altitude);
        }

        var (weight, _) = ThermosphereBlend(altitude);
        double thermosphere = _thermosphere.Evaluate(altitude).Pressure * 1e-3;
        return weight >= 1.0
            ? thermosphere
            : System.Math.Exp((1.0 - weight) * System.Math.Log(LayerPressure(altitude)) +
                              weight * System.Math.Log(thermosphere));
    }

    // Density in kg/m³: that of the layer below the base of the thermosphere, the blend of ln ρ in the transition, the
    // thermosphere's above
    private double Density(double altitude)
    {
        if (altitude < ThermosphereBase)
        {
            return LayerDensity(altitude);
        }

        var (weight, _) = ThermosphereBlend(altitude);
        double thermosphere = _thermosphere.Evaluate(altitude).Density;
        return weight >= 1.0
            ? thermosphere
            : System.Math.Exp((1.0 - weight) * System.Math.Log(LayerDensity(altitude)) +
                              weight * System.Math.Log(thermosphere));
    }

    // Temperature in °C: that of the curve fit below the layer, its blend with the layer's 139 K on the Celsius scale
    // (−134.15 °C) in the transition, and the layer's above
    private static double LayerTemperature(double altitude)
    {
        if (altitude < IsothermalLayerBase)
        {
            return CurveFitCelsius(altitude);
        }

        var (w, _) = Blend(altitude);
        return w >= 1.0
            ? IsothermalLayerTemperature - Constants.ZeroCelsiusInKelvin
            : (1.0 - w) * UpperCurveFitTemperature(altitude) + w * (IsothermalLayerTemperature - Constants.ZeroCelsiusInKelvin);
    }

    // Absolute temperature, K: the curve fit's °C plus its own 273.1 below the layer, its blend with 139 K in the
    // transition, 139 K in the layer (#438)
    private static double AbsoluteTemperature(double altitude)
    {
        if (altitude < IsothermalLayerBase)
        {
            return CurveFitCelsius(altitude) + CurveFitKelvin;
        }

        var (w, _) = Blend(altitude);
        return w >= 1.0
            ? IsothermalLayerTemperature
            : (1.0 - w) * CurveFitTemperature(altitude) + w * IsothermalLayerTemperature;
    }

    // Temperature of the curve fit, °C, its two branches joined around 7 km
    private static double CurveFitCelsius(double altitude)
    {
        if (altitude < CurveFitBoundary - CurveFitTransitionHalfWidth)
        {
            return LowerCurveFitTemperature(altitude);
        }

        if (altitude < CurveFitBoundary + CurveFitTransitionHalfWidth)
        {
            var (weight, _) = CurveFitBlend(altitude);
            return (1.0 - weight) * LowerCurveFitTemperature(altitude) + weight * UpperCurveFitTemperature(altitude);
        }

        return UpperCurveFitTemperature(altitude);
    }

    private static double LayerPressure(double altitude)
    {
        if (altitude < IsothermalLayerBase)
        {
            return 0.699 * System.Math.Exp(-0.00009 * altitude);
        }

        var (w, _) = Blend(altitude);
        if (w >= 1.0)
        {
            // 1 / r_b − 1 / r written (h − h_b) / (r_b r), without the cancellation of the difference of two inverses
            return LayerBasePressure * System.Math.Exp(-HydrostaticLength * (altitude - IsothermalLayerBase) /
                                                       (LayerBaseRadius * (MarsMeanRadius + altitude)));
        }

        return System.Math.Exp((1.0 - w) * CurveFitLogPressure(altitude) + w * LayerLogPressure(altitude));
    }

    private static double LayerDensity(double altitude)
    {
        return LayerPressure(altitude) / (0.1921 * AbsoluteTemperature(altitude));
    }
}
