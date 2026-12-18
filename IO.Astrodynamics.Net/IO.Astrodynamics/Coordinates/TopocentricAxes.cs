namespace IO.Astrodynamics.Coordinates
{
    /// <summary>
    /// The axes of a topocentric state of a site (<see cref="Surface.Site.GetTopocentricState"/>), each a permutation and
    /// negation of the components in the site frame, <see cref="Surface.Site.Frame"/>, exact in floating point (#997).
    /// </summary>
    public enum TopocentricAxes
    {
        /// <summary>
        /// The axes of the site frame, SPICE's convention of the <c>&lt;NAME&gt;_TOPO</c> frames (<c>earth_topo_201023.tf</c>):
        /// X toward the north, Y toward the west, Z toward the zenith.
        /// </summary>
        NorthWestUp,

        /// <summary>X toward the east, Y toward the north, Z toward the zenith: (−y, x, z) of the site frame's components.</summary>
        EastNorthUp,

        /// <summary>X toward the north, Y toward the east, Z toward the nadir: (x, −y, −z) of the site frame's components.</summary>
        NorthEastDown
    }
}
