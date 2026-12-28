// Copyright 2024. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.TimeSystem;
namespace IO.Astrodynamics.Atmosphere;

/// <summary>
/// NRLMSISE-00 atmospheric model adapter implementing the framework interface.
/// </summary>
/// <remarks>
/// This model requires full atmospheric context including time, position,
/// and space weather data (F10.7, Ap indices). Thread-safe for concurrent use.
/// NRLMSISE-00 (Naval Research Laboratory Mass Spectrometer and Incoherent Scatter Radar)
/// is an empirical model of Earth's atmosphere from ground to space.
/// </remarks>
public class Nrlmsise00Model : IAtmosphericModel, IMultiAltitudeDensityModel, IDensityDiscontinuities
{
    // The default 3 hr AP indices, one instance: the model only reads them.
    private static readonly ApArray DefaultApArray = ApArray.Default;

    private readonly Nrlmsise00 _model;
    private readonly NrlmsiseFlags _flags;
    private readonly SpaceWeather _spaceWeather; // null with a table
    private readonly SpaceWeatherTable _table;   // null with a fixed space weather
    private readonly object _lock = new object();

    // The space weather of the last day read in the table, replaced as a whole: any thread may read or replace it
    private volatile DayWeather _day;

    /// <summary>
    /// Creates NRLMSISE-00 model with default nominal conditions.
    /// </summary>
    /// <remarks>
    /// Uses nominal values: F10.7 = 150, F10.7A = 150, Ap = 4.
    /// These represent quiet solar and geomagnetic conditions.
    /// </remarks>
    public Nrlmsise00Model() : this(SpaceWeather.Nominal)
    {
    }

    /// <summary>
    /// Creates NRLMSISE-00 model with specified space weather data.
    /// </summary>
    /// <param name="spaceWeather">Space weather data containing F10.7, Ap indices, etc.</param>
    public Nrlmsise00Model(SpaceWeather spaceWeather)
    {
        _model = new Nrlmsise00();
        _flags = NrlmsiseFlags.CreateStandard();
        _spaceWeather = spaceWeather ?? throw new ArgumentNullException(nameof(spaceWeather));
    }

    /// <summary>
    /// Creates NRLMSISE-00 model with the space weather measured day by day: each epoch takes the values of its UTC day, or
    /// those of the rule of the table after the last day measured (see <see cref="SpaceWeatherTable"/>).
    /// </summary>
    /// <param name="table">The space weather of each day.</param>
    /// <remarks>The density steps at 0 h UTC, where the values change. An epoch that is not after the first day of the table
    /// throws <see cref="InvalidOperationException"/>.</remarks>
    public Nrlmsise00Model(SpaceWeatherTable table)
    {
        _model = new Nrlmsise00();
        _flags = NrlmsiseFlags.CreateStandard();
        _table = table ?? throw new ArgumentNullException(nameof(table));
    }

    /// <summary>
    /// Creates NRLMSISE-00 model with custom flags and space weather data.
    /// </summary>
    /// <param name="flags">NRLMSISE-00 configuration flags.</param>
    /// <param name="spaceWeather">Space weather data containing F10.7, Ap indices, etc.</param>
    public Nrlmsise00Model(NrlmsiseFlags flags, SpaceWeather spaceWeather)
    {
        _model = new Nrlmsise00();
        _flags = flags ?? throw new ArgumentNullException(nameof(flags));
        _spaceWeather = spaceWeather ?? throw new ArgumentNullException(nameof(spaceWeather));
    }

    /// <summary>
    /// Get complete atmospheric data at given context including molecular density details.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Atmosphere record with temperature, pressure, density, and NRLMSISE-00 specific details.</returns>
    /// <exception cref="ArgumentException">Thrown if context lacks required epoch or geodetic position.</exception>
    public Atmosphere GetAtmosphere(IAtmosphericContext context)
    {
        var output = ComputeAtmosphere(context);
        const double kB = 1.380649e-23; // Boltzmann constant (J/K)

        // Sum number densities (particles/m³) from all species except total mass density
        double totalNumberDensity = output.D[0] + output.D[1] + output.D[2] +
                                    output.D[3] + output.D[4] + output.D[6] + output.D[7];

        double pressurePa = totalNumberDensity * kB * output.T[1];

        return new Atmosphere
        {
            Temperature = output.T[1] - Constants.ZeroCelsiusInKelvin,
            Pressure = pressurePa / 1000.0,
            Density = output.D[5],
            Details = new NrlmsiseDetails
            {
                HeliumDensity = output.D[0],
                AtomicOxygenDensity = output.D[1],
                NitrogenDensity = output.D[2],
                MolecularOxygenDensity = output.D[3],
                ArgonDensity = output.D[4],
                HydrogenDensity = output.D[6],
                AtomicNitrogenDensity = output.D[7],
                AnomalousOxygenDensity = output.D[8],
                ExosphericTemperature = output.T[0]
            }
        };
    }

    /// <summary>
    /// Get temperature at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Temperature in Celsius.</returns>
    /// <exception cref="ArgumentException">Thrown if context lacks required epoch or geodetic position.</exception>
    public double GetTemperature(IAtmosphericContext context)
    {
        var output = ComputeAtmosphere(context);
        return output.T[1] - Constants.ZeroCelsiusInKelvin; // T[1] is temperature at altitude, convert to Celsius
    }

    /// <summary>
    /// Get pressure at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Pressure in kPa.</returns>
    /// <exception cref="ArgumentException">Thrown if context lacks required epoch or geodetic position.</exception>
    public double GetPressure(IAtmosphericContext context)
    {
        var output = ComputeAtmosphere(context);
        const double kB = 1.380649e-23; // Boltzmann constant (J/K)

        double totalNumberDensity = output.D[0] + output.D[1] + output.D[2] +
                                    output.D[3] + output.D[4] + output.D[6] + output.D[7];

        double pressurePa = totalNumberDensity * kB * output.T[1]; // Pressure in Pascals
        return pressurePa / 1000.0; // Convert to kPa
    }

    /// <summary>
    /// Get density at given atmospheric context.
    /// </summary>
    /// <param name="context">Atmospheric context with altitude, position, and time.</param>
    /// <returns>Density in kg/m³.</returns>
    /// <exception cref="ArgumentException">Thrown if context lacks required epoch or geodetic position.</exception>
    public double GetDensity(IAtmosphericContext context)
    {
        Validate(context);
        return GetDensity(context.Altitude, context.GeodeticLatitude.Value, context.GeodeticLongitude.Value,
            context.Epoch.Value);
    }

    /// <summary>
    /// Total mass density at a geodetic position and an epoch, the value of
    /// <see cref="GetDensity(IAtmosphericContext)"/> for the same context, without allocating.
    /// </summary>
    /// <param name="altitude">Altitude, in m.</param>
    /// <param name="geodeticLatitude">Geodetic latitude, in rad.</param>
    /// <param name="geodeticLongitude">Geodetic longitude, in rad.</param>
    /// <param name="epoch">Epoch.</param>
    /// <returns>Density in kg/m³.</returns>
    double IGeodeticDensityModel.GetDensity(double altitude, double geodeticLatitude, double geodeticLongitude,
        in Time epoch)
    {
        return GetDensity(altitude, geodeticLatitude, geodeticLongitude, epoch);
    }

    /// <summary>
    /// The densities of several altitudes at one geodetic position and epoch, each the value of
    /// <see cref="IGeodeticDensityModel.GetDensity"/> at its altitude, in one call of the model under its lock, which
    /// computes once the terms that do not depend on the altitude (#956).
    /// </summary>
    /// <param name="altitudes">Altitudes, in m.</param>
    /// <param name="geodeticLatitude">Geodetic latitude, in rad.</param>
    /// <param name="geodeticLongitude">Geodetic longitude, in rad.</param>
    /// <param name="epoch">Epoch.</param>
    /// <param name="densities">The densities, in kg/m³, as many as the altitudes.</param>
    /// <exception cref="ArgumentException"><paramref name="densities"/> does not hold as many values as
    /// <paramref name="altitudes"/>.</exception>
    void IMultiAltitudeDensityModel.GetDensities(ReadOnlySpan<double> altitudes, double geodeticLatitude,
        double geodeticLongitude, in Time epoch, Span<double> densities)
    {
        if (densities.Length != altitudes.Length)
        {
            throw new ArgumentException(
                $"The densities must be as many as the altitudes, {altitudes.Length}, not {densities.Length}.",
                nameof(densities));
        }

        if (altitudes.IsEmpty)
        {
            return;
        }

        var input = BuildInput(altitudes[0], geodeticLatitude, geodeticLongitude, epoch);
        Span<double> kilometres = altitudes.Length <= StackAltitudes
            ? stackalloc double[StackAltitudes]
            : new double[altitudes.Length];
        kilometres = kilometres[..altitudes.Length];
        for (int i = 0; i < altitudes.Length; i++)
        {
            kilometres[i] = NrlmsiseModelInput.AltitudeFromSi(altitudes[i]);
        }

        lock (_lock)
        {
            _model.CalculateMassDensities(input, kilometres, _flags, densities);
        }
    }

    // The altitudes of a multi-altitude call converted on the stack, the five of the drag partials among them
    private const int StackAltitudes = 8;

    /// <summary>
    /// The altitudes above which the model drops the mixing of a species (<c>altl</c>, 160 to 450 km), where the density
    /// jumps, when flag 15 is on; none when it is off (#413).
    /// </summary>
    ReadOnlySpan<double> IDensityDiscontinuities.DensityDiscontinuities =>
        MixingCutoffsApply ? Nrlmsise00.MixingCutoffAltitudes : ReadOnlySpan<double>.Empty;

    /// <summary>
    /// The interval between the mixing cutoffs in which the model places an altitude, from the altitude in km as the model
    /// takes it (<see cref="NrlmsiseModelInput.FromSi(int, double, double, double, double, double, double, double, double, ApArray)"/>).
    /// </summary>
    int IDensityDiscontinuities.DensityInterval(double altitude) =>
        MixingCutoffsApply ? Nrlmsise00.MixingInterval(altitude / 1000.0) : 0;

    /// <summary>
    /// Whether <paramref name="other"/> has the same switches and space weather, so that both give the same values: F10.7,
    /// F10.7A, Ap and the 3-hour Ap indices, a null <see cref="SpaceWeather.ApArray"/> read as <see cref="ApArray.Default"/>
    /// as the model does (#674), or the same table, value by value.
    /// </summary>
    internal bool HasSameParameters(Nrlmsise00Model other)
    {
        if (_table != null || other._table != null)
        {
            return _table != null && _table.HasSameValues(other._table) && SameValues(_flags.Switches, other._flags.Switches);
        }

        var a = _spaceWeather;
        var b = other._spaceWeather;
        return SameValues(_flags.Switches, other._flags.Switches) && a.F107.Equals(b.F107) &&
               a.F107A.Equals(b.F107A) && a.Ap.Equals(b.Ap) &&
               SameValues((a.ApArray ?? DefaultApArray).A, (b.ApArray ?? DefaultApArray).A);
    }

    private static bool SameValues<T>(T[] first, T[] second) where T : IEquatable<T> =>
        ReferenceEquals(first, second) || (first != null && second != null && first.AsSpan().SequenceEqual(second));

    // Flag 15 on, as the model reads it (Tselec: Sw[15] = 1 when Switches[15] is 1)
    private bool MixingCutoffsApply => _flags.Switches[15] == 1;

    private double GetDensity(double altitude, double geodeticLatitude, double geodeticLongitude, in Time epoch)
    {
        var input = BuildInput(altitude, geodeticLatitude, geodeticLongitude, epoch);

        // Thread-safe call to model
        lock (_lock)
        {
            return _model.CalculateMassDensity(input, _flags); // Total mass density in kg/m³
        }
    }

    /// <summary>
    /// Computes atmosphere using NRLMSISE-00 model.
    /// </summary>
    /// <param name="context">Atmospheric context.</param>
    /// <returns>NRLMSISE-00 output.</returns>
    /// <exception cref="ArgumentException">Thrown if context lacks required data.</exception>
    private NrlmsiseOutput ComputeAtmosphere(IAtmosphericContext context)
    {
        Validate(context);
        var input = BuildInput(context.Altitude, context.GeodeticLatitude.Value, context.GeodeticLongitude.Value,
            context.Epoch.Value);
        var output = new NrlmsiseOutput();

        // Thread-safe call to model
        lock (_lock)
        {
            _model.Calculate(input, _flags, output);
        }

        return output;
    }

    /// <exception cref="ArgumentException">The context lacks the epoch or the geodetic position.</exception>
    private static void Validate(IAtmosphericContext context)
    {
        if (!context.Epoch.HasValue)
        {
            throw new ArgumentException(
                "NRLMSISE-00 requires time information. Ensure the atmospheric context includes Epoch.",
                nameof(context));
        }

        if (!context.GeodeticLatitude.HasValue || !context.GeodeticLongitude.HasValue)
        {
            throw new ArgumentException(
                "NRLMSISE-00 requires geodetic position. Ensure the atmospheric context includes GeodeticLatitude and GeodeticLongitude.",
                nameof(context));
        }
    }

    /// <summary>
    /// The inputs of the model, in its internal units, for a geodetic position in SI units at an epoch: day of year,
    /// seconds of the day, local solar time and the space weather of the model. The model takes universal time (the
    /// notes on the input variables of the model, <see cref="NrlmsiseInput"/>: seconds in day (UT), and lst =
    /// sec/3600 + longitude/15° for consistency; J. M. Picone, A. E. Hedin, D. P. Drob, A. C. Aikin, "NRLMSISE-00
    /// empirical model of the atmosphere: Statistical comparisons and scientific issues", J. Geophys. Res. 107(A12),
    /// 1468, 2002, confirmed by S. Guillet, 2026-10-24): the epoch is taken in UTC whatever its time scale (#409; a
    /// propagation evaluates drag at TDB labels, 69.2 s ahead of UTC in 2021, the label of TT₀ + t about the Earth,
    /// #501). UT1 is not used: |UT1 − UTC| stays
    /// below 0.9 s, which moves the density by 3.6e-5 at most at 400 km
    /// (<c>Nrlmsise00TimeScaleTests.UtcForUt1_DepartureMeasured</c>, 2026-10-20), against 2.8e-3 for the 69.2 s of #409
    /// on the same grid.
    /// </summary>
    private NrlmsiseModelInput BuildInput(double altitude, double geodeticLatitude, double geodeticLongitude,
        in Time epoch)
    {
        var dateTime = (epoch.Scale == TimeScale.UTC ? epoch : epoch.ToUtc()).DateTime;
        var doy = dateTime.DayOfYear;
        // The time of day to the tick (100 ns); it used to be truncated to the millisecond
        var sec = dateTime.TimeOfDay.TotalSeconds;

        // Calculate local solar time (hours)
        double lst = (sec / 3600.0) + (geodeticLongitude * Constants.Rad2Deg / 15.0);
        if (lst < 0) lst += 24.0;
        if (lst >= 24.0) lst -= 24.0;

        var weather = _spaceWeather ?? WeatherOn(DateOnly.FromDateTime(dateTime).DayNumber);
        return NrlmsiseModelInput.FromSi(doy, sec, altitude, geodeticLatitude, geodeticLongitude, lst,
            weather.F107A, weather.F107, weather.Ap, weather.ApArray ?? DefaultApArray);
    }

    // The space weather of a day of the table, computed once for the evaluations of one day
    private SpaceWeather WeatherOn(int dayNumber)
    {
        var day = _day;
        if (day == null || day.Number != dayNumber)
        {
            _day = day = new DayWeather(dayNumber, _table.OnDay(dayNumber));
        }

        return day.Weather;
    }

    private sealed record DayWeather(int Number, SpaceWeather Weather);
}
