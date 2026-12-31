---
title: API Reference
---

# API Reference

Systematic documentation of all types organized by domain.

## Core

Foundation services for kernel loading, time, frames, celestial bodies, and spacecraft.

- [SpiceApi & Data Providers](spice-api.md) — kernel loading, SPICE operations, data provider pattern
- [Time & Windows](time-and-windows.md) — `Time`, `Window`, time scales, parsing and conversions
- [Frames & Orientation](frames.md) — reference frames, `StateOrientation`, Earth orientation
- [Celestial Bodies](celestial-bodies.md) — `CelestialBody`, `CelestialItem`, physical properties
- [Spacecraft](spacecraft.md) — spacecraft modeling, components, body axes, the field-of-view search and its accuracy
- [Sites](sites.md) — ground sites, launch sites, horizontal coordinates
- [Geoid & Heights](geoid.md) — `GeoidModel`: geoid undulation and heights above mean sea level from an ISG grid
- [Stars](stars.md) — `Star`: catalog units and conventions, the straight-line space motion, its accuracy and limits, a Gaia DR3 record
- [Occultations & Eclipses](occultations.md) — `FindOccultationWindows`, `OccultationSearchOptions`, shapes, frames, step rule, labels, accuracy
- [Surface Points](surface-points.md) — `Intercept`, `BoresightIntercept`, `GetFootprint`, `GetIllumination`: the intercept of a ray, the footprint of an instrument and the illumination angles, as `sincpt_c` and `ilumin_c`
- [Magnetic Field](magnetic-field.md) — `GeomagneticModel` (IGRF), `MagneticField`, geomagnetic coordinates, the South Atlantic Anomaly

## Orbital Mechanics

Orbit representations and conversions.

- [StateVector](state-vector.md) — Cartesian position/velocity state
- [Keplerian Elements](keplerian-elements.md) — classical orbital elements
- [TLE](tle.md) — Two-Line Elements, SGP4/SDP4 propagation

## Propagation

Numerical integration and force models.

- [Propagators](propagators.md) — `CentralBodyPropagator`, `TlePropagator`, propagation solution
- [Integrators](integrators.md) — `VVIntegrator`, `RK78Integrator`
- [Force Models](force-models.md) — gravity, drag, SRP, albedo, thermal
- [Event Detection](event-detection.md) — g-function zero-crossing, `BisectionEventFinder`
- [Covariance Propagation](covariance-propagation.md) — state transition matrix, sensitivity and covariance: options, results, units
- [Covariance Provenance](covariance-propagation-provenance.md) — source and tests of each covariance equation

## Maneuvers

Orbital and attitude maneuvers.

- [Impulse Maneuvers](impulse-maneuvers.md) — event-driven orbital maneuvers
- [Attitudes](attitudes.md) — pointing modes, TRIAD attitude
- [Lambert Solver](lambert.md) — transfer orbit computation

## SSA

Space situational awareness.

- [Conjunction Assessment](conjunction-assessment.md) — screening, analysis, collision probability
- [Avoidance Studies](avoidance.md) — impulsive avoidance trade studies

## CCSDS

Standards-compliant data interchange.

- [CDM](cdm.md) — Conjunction Data Message
- [OEM](oem.md) — Orbit Ephemeris Message, a trajectory
- [OMM](omm.md) — Orbit Mean-elements Message
- [OPM](opm.md) — Orbit Parameter Message
- [Space-Track](space-track.md) — the files an operator sends to space-track.org, and what its alerts say in their comments

## Utilities

Math, constants, and predefined objects.

- [Math](math.md) — `Vector3`, `Quaternion`, `Matrix`, `Lagrange`, `Tsiolkovsky`
- [Enumerations](enumerations.md) — `Aberration`, `OccultationType`, `ShapeType`, etc.
- [Predefined Objects](predefined-objects.md) — solar system bodies, barycenters, frames

## Command-Line Tool

- [Command-Line Tool](cli.md) — the `astro` commands, their grammar, output formats and exit codes
