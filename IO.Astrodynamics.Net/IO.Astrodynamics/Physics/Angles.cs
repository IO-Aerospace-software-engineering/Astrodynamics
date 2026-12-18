// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Physics;

// The angles of atan2 in (−π, π]: atan2(−0, x < 0) is −π, the same direction as π
internal static class Angles
{
    internal static double HalfOpen(double angle) => angle == -System.Math.PI ? System.Math.PI : angle;
}
