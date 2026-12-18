using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Coordinates
{
    /// <summary>
    /// Horizontal coordinates of a target seen from a site: the azimuth and the elevation (rad), the range (m) and the range
    /// rate (m/s), at an epoch.
    /// </summary>
    /// <remarks>
    /// <see cref="Surface.Site.GetHorizontalCoordinates"/> gives the range rate from the state it reads (#997); a value built
    /// by the constructor of four parameters has a range rate of NaN, "not given", and <c>default(Horizontal)</c> or an
    /// object initializer without a constructor call (<c>new Horizontal { Azimuth = … }</c>) a range rate of 0, as every
    /// field of a struct. The range rate takes part in the equality and in <c>ToString</c>, so a value read by
    /// <see cref="Surface.Site.GetHorizontalCoordinates"/> differs from one built from its other four values. A
    /// <c>with</c> expression keeps the range rate it does not set, as it keeps the azimuth.
    /// </remarks>
    public readonly record struct Horizontal
    {
        /// <summary>The azimuth, rad, in [0, 2π).</summary>
        public double Azimuth { get; init; }

        /// <summary>The elevation above the local horizontal, rad.</summary>
        public double Elevation { get; init; }

        /// <summary>The range, m.</summary>
        public double Range { get; init; }

        /// <summary>
        /// The range rate, m/s: the component along the line of sight of the velocity of the target relative to the site,
        /// positive when it recedes; NaN when not given (#997).
        /// </summary>
        public double RangeRate { get; init; }

        /// <summary>The epoch of the coordinates.</summary>
        public Time Epoch { get; init; }

        /// <summary>
        /// The coordinates of an azimuth, an elevation and a range at an epoch (R20 of #668: camelCase parameters, before
        /// 11.0.0 the PascalCase parameters of a positional record). The range rate is NaN, not given.
        /// </summary>
        /// <param name="azimuth">The azimuth, rad.</param>
        /// <param name="elevation">The elevation, rad.</param>
        /// <param name="range">The range, m.</param>
        /// <param name="epoch">The epoch of the coordinates.</param>
        public Horizontal(double azimuth, double elevation, double range, Time epoch) : this(azimuth, elevation, range, double.NaN, epoch)
        {
        }

        /// <summary>
        /// The coordinates of an azimuth, an elevation, a range and a range rate at an epoch (#997).
        /// </summary>
        /// <param name="azimuth">The azimuth, rad.</param>
        /// <param name="elevation">The elevation, rad.</param>
        /// <param name="range">The range, m.</param>
        /// <param name="rangeRate">The range rate, m/s, positive when the target recedes.</param>
        /// <param name="epoch">The epoch of the coordinates.</param>
        public Horizontal(double azimuth, double elevation, double range, double rangeRate, Time epoch)
        {
            Azimuth = azimuth;
            Elevation = elevation;
            Range = range;
            RangeRate = rangeRate;
            Epoch = epoch;
        }

        /// <summary>Deconstruct into the azimuth, the elevation, the range and the epoch.</summary>
        /// <param name="azimuth">The azimuth, rad.</param>
        /// <param name="elevation">The elevation, rad.</param>
        /// <param name="range">The range, m.</param>
        /// <param name="epoch">The epoch of the coordinates.</param>
        public void Deconstruct(out double azimuth, out double elevation, out double range, out Time epoch)
        {
            azimuth = Azimuth;
            elevation = Elevation;
            range = Range;
            epoch = Epoch;
        }

        /// <summary>Deconstruct into the azimuth, the elevation, the range, the range rate and the epoch (#997).</summary>
        /// <param name="azimuth">The azimuth, rad.</param>
        /// <param name="elevation">The elevation, rad.</param>
        /// <param name="range">The range, m.</param>
        /// <param name="rangeRate">The range rate, m/s.</param>
        /// <param name="epoch">The epoch of the coordinates.</param>
        public void Deconstruct(out double azimuth, out double elevation, out double range, out double rangeRate, out Time epoch)
        {
            azimuth = Azimuth;
            elevation = Elevation;
            range = Range;
            rangeRate = RangeRate;
            epoch = Epoch;
        }
    }
}
