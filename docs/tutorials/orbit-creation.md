# Orbit Creation

This tutorial covers how to create and manipulate orbits using Cartesian state vectors, Keplerian elements, and equinoctial elements. You will also learn to compute orbital properties, perform two-body propagation, and construct special orbits.

## Cartesian State Vector

The most direct way to define an orbit is with position and velocity vectors:

```csharp
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.SolarSystemObjects;

var earth = PlanetsAndMoons.EarthBody;
var epoch = new Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB);

var sv = new StateVector(
    new Vector3(6800000.0, 0.0, 0.0),
    new Vector3(0.0, 8000.0, 0.0),
    earth, epoch, Frame.ICRF);
```

Position is in meters, velocity in meters per second. The observer (central body), epoch, and reference frame complete the orbit definition.

## Orbital Properties

Query derived quantities directly from any orbital parameter set:

```csharp
// Inputs: sv (StateVector), earth (CelestialBody)
Console.WriteLine($"Semi-major axis: {sv.SemiMajorAxis():F0} m");
Console.WriteLine($"Eccentricity:    {sv.Eccentricity():F6}");
Console.WriteLine($"Inclination:     {sv.Inclination() * Constants.Rad2Deg:F4} deg");
Console.WriteLine($"Period:          {sv.Period().TotalMinutes:F2} min");
Console.WriteLine($"Specific energy: {sv.SpecificOrbitalEnergy():F2} J/kg");
Console.WriteLine($"Apogee altitude: {sv.ApogeeVector().Magnitude() - earth.EquatorialRadius:F0} m");
```

All angular quantities are in radians. Use `Constants.Rad2Deg` to convert to degrees for display.

## Keplerian Elements

Create an orbit from classical elements (a, e, i, RAAN, AoP, M):

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var kep = new KeplerianElements(
    7000000.0,                 // semi-major axis, m
    0.001,                     // eccentricity
    51.6 * Constants.Deg2Rad,  // inclination, rad
    100.0 * Constants.Deg2Rad, // right ascension of the ascending node, rad
    90.0 * Constants.Deg2Rad,  // argument of periapsis, rad
    0.0,                       // mean anomaly, rad
    observer: earth,
    epoch: epoch,
    frame: Frame.ICRF);

// Convert to Cartesian
var svFromKep = kep.ToStateVector();
Console.WriteLine($"Position: {svFromKep.Position}");
```

The sixth argument is the mean anomaly in radians. All angles follow the convention: radians in, radians out.

## Two-Body Propagation with AtEpoch

Propagate Keplerian elements analytically to a future epoch:

```csharp
// Inputs: kep (KeplerianElements), epoch (Time)
var laterKep = kep.AtEpoch(epoch.AddDays(1));

Console.WriteLine($"Mean anomaly after 1 day: {laterKep.MeanAnomaly() * Constants.Rad2Deg:F4} deg");
```

`AtEpoch` uses Kepler's equation (two-body) — it is fast but does not include perturbations. For perturbed orbits, use numerical propagation (see [Numerical Propagation](numerical-propagation.md)).

## Equinoctial Elements

Equinoctial elements have no singularity at zero eccentricity or zero inclination: `ToStateVector()` computes the state from them directly. Their Keplerian angles take ω = 0 for an exactly circular orbit, f = g = 0 (ν is then the argument of latitude), and Ω = 0 for an exactly equatorial one, h = k = 0, as `StateVector` does. Their only singular orbit is the retrograde equatorial one (i = 180°), where h and k grow without bound:

```csharp
// Inputs: sv (StateVector)
var equinoctial = sv.ToEquinoctial();

Console.WriteLine($"Semi-major axis: {equinoctial.SemiMajorAxis():F0} m");
Console.WriteLine($"p, semi-latus rectum: {equinoctial.P:F3} m");
Console.WriteLine($"f = e cos(ω + Ω): {equinoctial.F:F6}");
Console.WriteLine($"g = e sin(ω + Ω): {equinoctial.G:F6}");
Console.WriteLine($"h = tan(i/2) cos Ω: {equinoctial.H:F6}");
Console.WriteLine($"k = tan(i/2) sin Ω: {equinoctial.K:F6}");
Console.WriteLine($"L = Ω + ω + ν: {equinoctial.L0:F6} rad");
```

These are the modified equinoctial elements p, f, g, h, k and L. The classical set (GMAT's EquinoctialH, EquinoctialK,
EquinoctialP and EquinoctialQ) is h = G, k = F, p = K and q = H in these names.

They are preferred for numerical orbit determination and low-eccentricity orbits where Keplerian elements become poorly defined.

## Special Orbits

### Geosynchronous Orbit

Generate a GEO orbit at a given longitude (the latitude sets the inclination):

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var geoOrbit = earth.GeosynchronousOrbit(
    longitude: 0.0,
    latitude: 0.0,
    epoch: epoch);

Console.WriteLine($"GEO semi-major axis: {geoOrbit.SemiMajorAxis():F0} m");
Console.WriteLine($"GEO period: {geoOrbit.Period().TotalHours:F4} hours");
```

The period of this orbit is the sidereal rotation period of the body frame at the epoch, which follows the
orientation data loaded (for the Earth, the binary PCK of ITRF93). To take a declared period instead, so that the
radius a = (GM T² / 4π²)^(1/3) does not depend on the orientation data, pass it:

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var geoOrbit = earth.GeosynchronousOrbit(0.0, 0.0, epoch, TimeSpan.FromSeconds(86164.0998101));
```

### Sun-Synchronous Orbit

Generate an SSO for a given semi-major axis, eccentricity and local time of its node:

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var ssoOrbit = earth.SunSynchronousOrbit(
    semiMajorAxis: 7000000.0,
    eccentricity: 0.001,
    epoch: epoch,
    localTimeOfNode: TimeSpan.FromHours(6),
    node: OrbitalNode.Descending,
    argumentOfPeriapsis: 3 * Constants.PI / 2);

Console.WriteLine($"SSO inclination: {ssoOrbit.Inclination() * Constants.Rad2Deg:F4} deg");
```

The inclination is computed to produce the required nodal precession rate (~0.9856 deg/day) for Sun synchronism, on
the equator of date. This is a dawn-dusk orbit: its true local time of the descending node is 06:00, the satellite at
that node at the epoch with a true anomaly of 270°.

A mission is specified by the local time of a node. Build the orbit from it, and read the local time of the nodes of any
orbit with `Ltan` and `Ltdn` ([Local solar time](../reference/celestial-bodies.md#local-solar-time)):

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var sentinelLike = earth.SunSynchronousOrbit(
    semiMajorAxis: 7_167_000.0,
    eccentricity: 0.0001,
    epoch: epoch,
    localTimeOfNode: TimeSpan.FromHours(10.5),
    node: OrbitalNode.Descending,
    kind: SolarTimeKind.Mean);

Console.WriteLine($"Mean LTDN: {sentinelLike.Ltdn(SolarTimeKind.Mean):hh\\:mm\\:ss}, true LTDN: {sentinelLike.Ltdn():hh\\:mm\\:ss}");
```

## Summary

- Use `StateVector` for Cartesian, `KeplerianElements` for classical, and `ToEquinoctial` for a representation without singularity at e = 0 or i = 0.
- All representations share the same property methods (`SemiMajorAxis()`, `Eccentricity()`, `Period()`, etc.).
- `AtEpoch` provides fast two-body analytical propagation from Keplerian elements.
- `GeosynchronousOrbit` and `SunSynchronousOrbit` are convenience builders for common orbit types; `Ltan` and `Ltdn` give the local time of the nodes of an orbit.
