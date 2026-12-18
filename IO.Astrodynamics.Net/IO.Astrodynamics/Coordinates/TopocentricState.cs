using System;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.Coordinates
{
    /// <summary>
    /// The state of a target seen from a site on topocentric axes at an epoch, a result of
    /// <see cref="Surface.Site.GetTopocentricState"/> (#997): its position and velocity in East-North-Up, North-East-Down or
    /// the site frame's North-West-Up, with its range and range rate.
    /// </summary>
    /// <remarks>
    /// The components are those of the state read in the site frame, <see cref="Surface.Site.Frame"/>, permuted and
    /// negated, so nothing is rounded: the velocity is relative to the site frame, which turns with the body of the site, as
    /// SPICE gives a state in a topocentric frame (<c>spkezr_c</c> in <c>DSS-13_TOPO</c>). <see cref="Range"/> and
    /// <see cref="RangeRate"/> are those of <see cref="Surface.Site.GetHorizontalCoordinates"/> for the same read, bit for
    /// bit, whatever the axes.
    /// </remarks>
    public sealed record TopocentricState
    {
        /// <summary>The epoch of the state.</summary>
        public Time Epoch { get; }

        /// <summary>The axes of <see cref="Position"/> and <see cref="Velocity"/>.</summary>
        public TopocentricAxes Axes { get; }

        /// <summary>The position of the target relative to the site on <see cref="Axes"/>, m.</summary>
        public Vector3 Position { get; }

        /// <summary>The velocity of the target relative to the site frame, which turns with the body, on <see cref="Axes"/>, m/s.</summary>
        public Vector3 Velocity { get; }

        /// <summary>The range, the magnitude of <see cref="Position"/>, m.</summary>
        public double Range { get; }

        /// <summary>
        /// The range rate, the component of the velocity along the line of sight, position · velocity / range, m/s, positive
        /// when the target recedes; the same in any frame (a rotating frame adds ω × r to the velocity, normal to r), and NaN
        /// at a range of 0.
        /// </summary>
        public double RangeRate { get; }

        internal TopocentricState(Time epoch, TopocentricAxes axes, in Vector3 sitePosition, in Vector3 siteVelocity)
        {
            Epoch = epoch;
            Axes = axes;
            // Range and rate from the components in the site frame, the arithmetic of GetHorizontalCoordinates
            Range = sitePosition.Magnitude();
            RangeRate = RangeRateOf(sitePosition, siteVelocity, Range);
            (Position, Velocity) = axes switch
            {
                TopocentricAxes.NorthWestUp => (sitePosition, siteVelocity),
                TopocentricAxes.EastNorthUp => (EastNorthUp(sitePosition), EastNorthUp(siteVelocity)),
                TopocentricAxes.NorthEastDown => (NorthEastDown(sitePosition), NorthEastDown(siteVelocity)),
                _ => throw new ArgumentOutOfRangeException(nameof(axes), axes, "Unknown topocentric axes.")
            };
        }

        /// <summary>The range rate of a position and a velocity of the site frame, of the range given: r · v / |r|.</summary>
        internal static double RangeRateOf(in Vector3 position, in Vector3 velocity, double range) => position.Dot(velocity) / range;

        private static Vector3 EastNorthUp(in Vector3 v) => new(-v.Y, v.X, v.Z);

        private static Vector3 NorthEastDown(in Vector3 v) => new(v.X, -v.Y, -v.Z);
    }
}
