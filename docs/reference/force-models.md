# Force Models

Force models compute accelerations applied to a spacecraft during numerical propagation. Gravity, drag and direct solar radiation pressure cover the standard perturbations; albedo and thermal radiation pressure add the radiation emitted or reflected by the central body.

## Gravity, Drag And Solar Radiation

### GravitationalAcceleration

Central-body two-body gravity. Always present as the primary force.

```csharp-signature
new GravitationalAcceleration(celestialItem)
```

### ThirdBodyPerturbation

Third-body gravitational perturbation using Battin's numerically stable formula to avoid catastrophic cancellation when the perturbing body is distant, and the direct difference −μ ((r − d) / |r − d|³ + d / |d|³) where the spacecraft is closer to the perturbing body than half its distance to the central body (|r − d| < |d| / 2), where Battin's 1 + q = |r − d|² / |d|² would cancel: in SSB mode about the Earth (the Sun the central body, the Earth a third body) it put a relative noise of about 1e-7 on the Earth's attraction before 11.0.0 (#576, #544). The acceleration is within a few ε of the exact one at every distance (5.4e-15 relative bound). Where Battin's form applies, (1 + q)^(3/2) is computed once as (1 + q)·√(1 + q), a product and a correctly rounded square root, the same doubles on every platform, where `Math.Pow` took the C runtime's `pow` before [#956](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/956); `ThirdBodyPerturbation.BattinF` takes the same arithmetic.

```csharp-signature
new ThirdBodyPerturbation(perturbingBody, centralBody)
```

A propagation refuses a third body whose GM is NaN, ±Infinity or negative with `ArgumentException`, before anything
changes, and accepts one of GM 0, whose third-body acceleration is zero
([#940](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/940); the paths and the place of the
check in [Propagators](propagators.md#propagation-loop)). The force itself takes the GM of its body as it is.

### AtmosphericDrag

Atmosphere-relative velocity with co-rotation of the central body's atmosphere.

```csharp-signature
new AtmosphericDrag(spacecraft, celestialBody)
```

| Property | Default | Description |
|----------|---------|-------------|
| `DragCoefficient` (Cd) | 2.2 | Set on the `Spacecraft` constructor |
| `SectionalArea` | 1.0 | Cross-sectional area that meets the air (m2) |

The density is that of the body's atmosphere: its atmospheric model or, for a body built without one, the model that the
library knows for it: NRLMSISE-00 at nominal space weather for the Earth, `MarsStandardAtmosphere` at its mean solar input for
Mars (14.0.0). Any other body without a model throws `ArgumentException`. In a propagation that includes drag (#674):

- about a central body other than the Sun, its atmosphere gives the drag, whether or not it is listed; without one (the
  Moon, Venus built without a model) the propagation throws `InvalidOperationException` naming it, before anything
  changes, whatever the listed bodies;
- about the Sun (a star or barycentre observer, SSB mode), the listed bodies with an atmosphere give the drag, and the
  propagation throws when none has one (neither the Earth nor Mars listed, and no body with a model);
- in both cases, the other listed bodies with an atmosphere add their drag.

The Earth and Mars always have an atmosphere: wherever the library decides whether a body has one (drag about the central
body, in SSB mode, from a listed non-central body, and `AtmosphericDrag`), they take the model above when none is given
(decided by S. Guillet, 2026-11-14 for the Earth, 2027-01-01 for Mars). `HasAtmosphericModel` says whether a model was given,
not whether the body has an atmosphere.

!!! note "Mars is a global mean"
    The density of Mars at a given altitude changes with the season, the latitude and the hour: the cases of the Mars Climate
    Database are 0.32 to 7.5 times the one of `MarsStandardAtmosphere` between 140 and 400 km. It gives the order of magnitude
    of a drag; for a mission, give your own `IAtmosphericModel` to the body.

An atmosphere slows a spacecraft within the sphere of influence of its body (`SphereOfInfluence`) and nowhere else (14.0.0).
Beyond, the density of a model no longer means anything, and the air that is taken to turn with the body would go at
thousands of km/s: a far body listed for its attraction added up to 1e-7 m/s².

### SolarRadiationPressure

Cannonball SRP model with configurable reflectivity coefficient and continuous shadow fraction for penumbra transitions.

```csharp-signature
new SolarRadiationPressure(spacecraft, occultingBodies)
```

The occulting bodies are the bodies that can eclipse the Sun. The Sun itself is ignored if it is among them, so the
propagator can pass its whole body list, Sun included.

| Property | Default | Description |
|----------|---------|-------------|
| `SolarRadiationCoefficient` (Cr) | 1.0 | Set on the `Spacecraft` constructor |
| `SolarRadiationArea` | `SectionalArea` | Area that receives the radiation (m2): see [The area of each force](#the-area-of-each-force) |

The acceleration is `a = L☉ / (4π c d²) · Cr · (A / m) · (1 − ν) · ρ̂`, with `ρ` the position of the spacecraft
relative to the Sun, `d = |ρ|`, `A` the solar radiation area, `m` the total mass and `ν` the shadow fraction below.

!!! note "The solar flux"
    `L☉` is the nominal solar luminosity of IAU 2015 Resolution B3, 3.828e26 W (`Constants.SolarMeanRadiativeLuminosity`;
    confirmed by S. Guillet, 2026-12-14): a flux of 1361.1664654085755 W/m² at 1 au (149597870700 m), a pressure of
    4.540362604480782e-6 N/m², the resolution's nominal total solar irradiance of 1361 W/m² to the four digits of `L☉`.
    Other tools default to the older 1367 W/m²: another reference tool a pressure of 4.56e-6 N/m² at 149597870000 m
    (read on its source on 2026-12-14), GMAT R2026a a `Flux` of 1367 W/m² at a `Nominal_Sun` of
    149597870.691 km (`SolarRadiationPressure.cpp`, read on its source on 2026-12-14). Their pressures are 0.4325 % and
    0.4286 % above the library's at the same distance. The library keeps the IAU value, with no alignment on either tool
    (decided by S. Guillet, 2026-12-14, [#969](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/969)).

    On R4 of the tests (GEO at the March equinox, EGM2008 70×70, the Sun, the Moon and the barycentres of the planets,
    Cr 1.5, A/m 0.1 m²/kg, RK7(8) at 1e-14, one day, one eclipse of 71.8 min), the library's SRP moves the final position
    by 4.11 km, 148.7 m of it from the eclipse. The other tool's pressure moves it by a further 17.78 m and GMAT's by 17.61 m,
    0.16 m apart: the gaps of 17.8 m and 17.5 m that a comparison with that tool and GMAT R2025a at their defaults
    found, those two 0.26 m apart
    ([#969](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/969)). With the library's flux,
    GMAT R2026a reproduces the library to 0.13 mm on a GEO case with SRP and the shadows of the Earth and the Moon over 3
    days (conformance case 010, [Validation](../guides/validation.md#lot-2-drag-srp-heo-and-other-central-bodies)).

    To compare the library with such a tool, give the tool the library's flux: in GMAT `Flux = 1361.1664654085755` and
    `Nominal_Sun = 149597870.7` (km), as the GMAT references of the tests and the conformance cases do; in a tool
    that takes a reference distance and pressure, 149597870700 m and 4.540362604480782e-6 N/m². Otherwise, multiply Cr by 1.004325 (for 4.56e-6 N/m² at 149597870000 m) or 1.004286 (GMAT's) in the library.

!!! note "Shadow fraction"
    The SRP is scaled by `1 − ν`, `ν` the largest shadow fraction of the occulting bodies
    (`CelestialItem.ShadowFraction`): the fraction of the solar disc covered by the disc of the body, 0 in sunlight, 1
    in total eclipse, `b² / a²` in an annular eclipse of angular radii `a` (the Sun) and `b`. In the penumbra it is the
    sum of the two circular segments cut by the common chord, computed without cancellation (Heron's half chord in the
    form of Kahan, the half angles from atan2): within a few 1e-16 of the exact value of the angles everywhere, and
    always in [0, 1]. Before 10.2.0-preview-1 a closed form of the same area cancelled near the contacts of the
    penumbra, by up to 1.7e-4 in LEO, and could return values outside [0, 1]
    ([#434](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/434)).

!!! note "Shadow contacts"
    Near a contact of the two discs the shadow fraction grows as δ^(3/2), δ the angular distance to the contact: the
    acceleration has a continuous first derivative and an unbounded second one there. The adaptive RK7(8) ends a step
    at each contact, the zeros of `c − (a + b)` and `c − |a − b|` for each occulting body, the boundaries of the shadow
    regimes ([#445](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/445);
    [Integrators](integrators.md#key-features)), so that no step holds one, but within 1 ms of its ends, a contact
    passed twice within one step and the crossing of the shadows of two bodies.

!!! note "Geometric positions"
    SRP, albedo and thermal pressure read the geometric positions (`Aberration.None`) of the Sun and of the occulting,
    reflecting or emitting bodies, as the cannonball model of Montenbruck and Gill, *Satellite Orbits*, §3.4, does. The
    acceleration therefore does not depend on the observer the state is expressed relative to: the same physical state
    relative to the Earth or to the Sun gives the same acceleration. The light time and the aberration from the
    spacecraft, of order v/c, are neglected: the shadow axis of the Earth is off by the annual aberration, about 20",
    some 680 m at 7000 km from its centre (about 0.1 s on an eclipse entry in LEO). The positions do not depend on the
    state of the spacecraft, so these forces do not depend on its velocity.

### GeopotentialGravitationalField

EGM2008 spherical harmonics up to degree 70 with geodesy-normalized Legendre functions (no Condon-Shortley phase).

The degree is at most the highest degree of the model file, which must hold every coefficient (n, m) with
2 ≤ n ≤ degree: a degree above the file throws `ArgumentOutOfRangeException` (parameter `maxDegrees`, the message naming
the degree asked and the file's), a missing coefficient `ArgumentException` naming n and m, when the field or the body
is built (#689; before 11.0.0 both were read as zeros, so a degree above the file ran at the file's degree). Degrees 0
and 1, absent from the models, are the point mass.

The coefficients of the Legendre recursion are computed once per degree and shared by every field; away from the pole
the recursion and the sums run in one pass, each degree's m sums scaled once by (a/r)ⁿ, which a running product of
a/r gives ([#956](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/956); `Math.Pow` in every
term before, the outputs of a LEO day 5.3 µm from those of the former arithmetic at 1e-11, against an integration error
of 6.8 mm).

The coefficients of a model are normalized to its own GM and reference radius, which the coefficient file does not
carry. The harmonics are evaluated with them, and the central term with the GM of the body:

```
a = −GM_body r / r³ + ∇[(GM_model / r) Σ_(n≥2) (a_model / r)ⁿ Σ_m P̄_nm(sin φ) (C̄_nm cos mλ + S̄_nm sin mλ)]
```

| Body | `GeopotentialModelParameters` | Axes | GM_model, a_model |
|------|-------------------------------|------|-------------------|
| The Earth | `Egm2008(degree)` | `earth.Frame` | 3.986004415e14 m³/s² (TT), 6378136.3 m (Pavlis et al., 2012) |
| Any body, the Earth included | `(path, degree, body, frame, gravitationalParameter, referenceRadius, tide)`, or the same with a stream | the frame given | the given ones |

A body has one GM, `CelestialItem.GM`: that of its orbits, of their maneuvers and of the central term. For the Earth it is
3.986004415e14 m³/s², the value of a geocentric orbit counted in TT seconds and that of EGM2008, so the whole field takes
the constants of the model, as GMAT applies them from the header of a `.cof`
([the GM of a body](celestial-bodies.md#the-gm-of-a-body)). A model whose GM is not that of its body keeps its own in its
harmonics, which are normalized to it. The GMs and the DE440 positions of the third bodies are TDB values that are not
scaled, as GMAT and the suite do not scale them: 1.48e-8 of the third-body acceleration, about 1e-14 m/s² in LEO for the
Moon's tidal term (computed). Before 14.0.0 the central term took the GM of the kernels, a TDB value, with TT seconds
unless the option `GeopotentialCentralTerm` was set, about 20 m a day off in LEO ([#1136](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1136)); before
10.2.0-preview-1 the harmonics took the GM and the equatorial radius of the kernels (6378136.6 m), 7.9e-8 of the
harmonics away from EGM2008 ([#410](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/410)).

```csharp
// Inputs: modelPath (string), the coefficients of LP165P, in the format of those of EGM2008
// A gravity model of the Moon: its body, the axes it was determined in, its GM, its radius and its tide
var moon = new CelestialBody(PlanetsAndMoons.Moon,
    new GeopotentialModelParameters(modelPath, 20, PlanetsAndMoons.Moon, new Frame("MOON_PA"),
        new GravitationalParameter(4.902801056e12, TimeScale.TDB), referenceRadius: 1738000.0,
        SolidTide.FromLoveNumber(0.02405, TideSystem.TideFree, PlanetsAndMoons.EarthBody, Stars.SunBody)));
```

| Degree | Use Case |
|--------|----------|
| 2 | Fast J2-only preliminary analysis |
| 10 | Good LEO production baseline |
| 20-30 | Higher-fidelity geodesy and mission analysis |
| 70 | Maximum supported EGM2008 fidelity |

#### The tides of a body

The bodies around a planet or a moon deform it, and its gravity changes with its shape. A gravity model says it for its own body
since 14.0.0 ([#1139](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1139)): its last argument is a
`SolidTide`, asked for every body, so that nobody forgets it without knowing.

| `SolidTide` | For | What it computes |
|-------------|-----|------------------|
| `FromLoveNumber(loveNumber, tideSystem, bodies)` | Any body | The elastic tide of degree 2, by the Love number k₂ of the body: how much it yields to a tide, from 0 (rigid) to 1.5 (fluid) |
| `Iers2010(tideSystem)` | The Earth only, whose tables it holds | The full tide of the IERS Conventions 2010 ([below](#the-tides-of-the-earth)), the one of `Egm2008` |
| `None` | Any body | No tide |

- **The Love number** is given by the publication of the gravity model, which was determined with it. Two examples, to be
  verified by S. Guillet: 0.02405 for the Moon
  ([GL0660B](https://pds-geosciences.wustl.edu/grail/grail-l-lgrs-5-rdr-v1/grail_1001/shadr/jggrx_0660b_sha.xml)), 0.169 for
  Mars ([MRO120F](https://pds-geosciences.wustl.edu/mro/mro-m-rss-5-sdp-v1/mrors_1xxx/data/shadr/jgmro_120f_sha.lbl)).
- **The bodies that raise the tide** are named by you: the Earth and the Sun for the Moon, the Sun for Mars (and Phobos, if
  your kernels hold it). They do not depend on `PropagationOptions.ThirdBodies`, which only says whose attraction the
  spacecraft itself receives. A date for which the kernels have no position of one of them throws `InvalidOperationException`.
- **The [tide system](enumerations.md#tidesystem)** says whether the coefficients of the file already hold the constant part of the tide. With a
  Love number only `TideFree` is accepted: GL0660B and MRO120F are, as their publications say.

What the tide of a Love number is worth, on five orbits about the Moon and Mars, and how far the library is from GMAT with the
same tide:

| Orbit | The tide, after 1, 3 and 7 days (Mars: 1, 2 and 3) | The effect of the tide, library against GMAT |
|-------|-----------------------------------------|-------------------------------|
| The Moon, 80 and 100 km, and an elliptical one | 31 to 171 m | within 1.1 mm |
| Mars, near sun-synchronous, and an elliptical one | 0.13 to 1.05 m | within 6.4 mm |

The two trajectories themselves are within 5 mm about the Moon and 10 cm about Mars, the same with the tide as without it
([`tools/solid_tide_reference`](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/tree/main/tools/solid_tide_reference)).
Not computed: the delay of the deformation, and the tide of degree 3.

#### The tides of the Earth

`Egm2008` has the tide of the IERS Conventions 2010 by itself (chapter 6, to be verified by S. Guillet), as corrections to the
coefficients of degree 2 to 4:

- **The solid Earth tide**: the response to the Moon and the Sun, with the corrections of the Conventions that depend on
  the frequency of each tide.
- **The solid Earth pole tide**: the response to the motion of the pole, once the application has set its
  [Earth orientation parameters](frames.md#the-body-fixed-frame-of-the-earth), which give the pole.

The Moon and the Sun raise it, their positions read from the kernels. There is no other file to load, and the frame, the
degree and the GM do not change.

| Orbit | The tides, after 1, 3 and 7 days | Relativity, after 1, 3 and 7 days |
|-------|----------------------------------|-----------------------------------|
| 420 km | 26, 70, 139 m | 2.6, 7.8, 18 m |
| 700 km, sun-synchronous | 17, 34, 16 m | 2.5, 7.4, 17 m |
| 1336 km | 19, 41, 40 m | 2.2, 6.4, 15 m |
| Very elliptical | 0.5, 2.4, 9.3 m | 3.7, 10, 20 m |
| GPS | 0.5, 0.9, 0.8 m | 0.3, 1.0, 2.4 m |
| Geostationary | 0.1, 0.2, 0.8 m | 0.2, 0.5, 1.2 m |

The distance between the run with the effect and the run without it, EGM2008 10×10 with the Moon and the Sun, from one
date (2026-03-05): another date gives other figures of the same size. The library is within 5 cm of another independent
reference tool after 7 days on these six orbits, with the effects as without them. GMAT, whose tide is simpler (it leaves out
the corrections that depend on the frequency), is within 0.9 m after a day and 6.1 m after 7 days
([`tools/solid_tide_reference`](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/tree/main/tools/solid_tide_reference)).

`WithoutTides()` gives the same model without its tide, of the Earth or of another body, to compare with a computation that has none:

```csharp
var model = GeopotentialModelParameters.Egm2008(10);
var still = model.WithoutTides();
Console.WriteLine($"{model.HasTides} {still.HasTides}");   // True False
```

!!! info "A « tide free » file, and the tides all the same"
    The name of the file, `EGM2008_to70_TideFree`, says nothing of the tides that come and go: no file can hold them, they
    change every hour, and the library computes them. It speaks of their mean. The Moon and the Sun flatten the Earth a little
    in permanence, and a model is published with this constant part (*zero tide*) or without it (*tide free*). Only one
    coefficient differs, C̄₂₀, by −4.2e-9. The tide computed by the library has a constant part too, so it must be
    counted once: with a tide-free model the library adds it, with a zero-tide model it leaves it out. `Egm2008` knows that it is
    tide free. For a model of your own, `SolidTide.Iers2010` asks for its `TideSystem`, the keyword `tide_system` of an ICGEM
    file; a wrong one counts the constant part twice, or never.

```csharp
// Inputs: modelPath (string), the coefficients of a model of the Earth, in the format of those of EGM2008
var ownModel = new GeopotentialModelParameters(modelPath, 20, PlanetsAndMoons.Earth, Frame.ITRF93,
    new GravitationalParameter(3.986004415e14, TimeScale.TT), referenceRadius: 6378136.3, SolidTide.Iers2010(TideSystem.TideFree));
```

What is not computed: the ocean tides and the ocean pole tide, a few metres in low orbit, and the slow drifts of
the coefficients of low degree over the years.

#### Geopotential model parameters

`GeopotentialModelParameters` is a value (R06 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668),
lot L4, 11.0.0): a sealed record of its source, an `int` degree (`GeopotentialDegree`, 0 or more), its body
(`BodyNaifId`), its axes (`Frame`), its constants (`GravitationalParameter`, with its time scale, and `ReferenceRadius`) and its
tide (`Tide`, and `HasTides`),
equal to another of the same source (the full path of a model file, EGM2008 embedded, or streams of the
same bytes) and the same values. `GeopotentialModelParameters.Egm2008(degree)` is EGM2008, tide free,
embedded in the library to degree 70 (`Egm2008MaximumDegree`): the coefficients of `EGM2008_to70_TideFree`, the file of
the tests, byte for byte, so its field is that file's at every degree (`GeopotentialOptionsTests`, degrees 2, 10 and 70,
bit for bit), with no file to ship. A stream is read when the parameters are built and left open; a path is checked
then (`FileNotFoundException`) and read at the first body or propagation. Before 11.0.0 the parameters were a class
compared by reference, holding the `StreamReader` of their file (`GeopotentialModelPath`), with a `ushort` degree.

A coefficient file says neither which body it describes, nor the axes, the GM and the radius of its coefficients, nor how the
body yields to the tides, so a model from a file is given the five (14.0.0,
[#1136](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1136)), the same way for every body:

- **The body.** A model on another body than its own throws `ArgumentException`, in the constructor of the body, on
  `PropagationOptions.Geopotential` and in a Monte Carlo configuration. Before 14.0.0 EGM2008 was accepted on Mars.
- **The axes.** The field is computed in the axes the coefficients were determined in, whatever frame the kernels
  attach to the body. They matter for the Moon: LP165P is given in the principal axes, `MOON_PA`, while `moon.Frame` is `IAU_MOON`
  or `MOON_ME` according to the kernels loaded, 0.03° away. With LP165P 20×20 and a lunar orbit at 100 km and 30°, `MOON_ME`
  in place of `MOON_PA` is 49 m off after a day and 238 m after seven. Axes that no loaded kernel defines are refused when the
  propagation is built, before it changes anything. The maps and the sites of the Moon keep `moon.Frame`: load the kernel that
  associates `MOON_ME` with it for cartographic coordinates. Axes that are those the kernels attach to the body are those of
  `body.Frame`, which `SetEarthOrientationParameters` may replace: a model of the Earth given in `ITRF93` is then computed in the
  ITRS, as `Egm2008`.
- **The GM**, with its time scale, converted to that of the motion about the body, and **the reference radius**.
- **The tide**, a [`SolidTide`](#the-tides-of-a-body), `SolidTide.None` for none.

EGM2008 needs none of them: it is the Earth's, and its axes are `earth.Frame`, the ITRS once the application has set its
[Earth orientation parameters](frames.md#the-body-fixed-frame-of-the-earth).

A propagation takes the geopotential of its central body, or `PropagationOptions.Geopotential` as a fallback for a body
without one, an equal model, or one of the same coefficients from another source, accepted, another throwing
([Propagation Options](propagators.md#propagation-options)). Each run builds its own field from the model, over the
coefficients the model reads once, so propagations sharing a body never share a field.

!!! warning "Thread Safety"
    `GeopotentialGravitationalField` is **not** thread-safe: a body's own field, which its
    `EvaluateGravitationalAcceleration` evaluates, serves one thread at a time. A propagation builds its own field from
    the body's model (11.0.0, R06 of #668), so one `CelestialBody` with a geopotential may serve any number of
    propagations, on any thread. The field has no public constructor since 11.0.0: it is built from
    `GeopotentialModelParameters` by a body or a propagation.

### RelativisticCorrection

The relativistic correction to the attraction of the central body (the Schwarzschild term; IERS Conventions 2010, equation
10.12, to be verified by S. Guillet), about any central body. Off by default, as GMAT has it:

```csharp-signature
new RelativisticCorrection(centralBody)
```

Ask for it with `PropagationOptions.RelativisticCorrection = true`. It moves a satellite in low orbit by 2 to 3 m a day along
its orbit, always the same way ([the table above](#the-tides-of-the-earth)), for one more acceleration of a few
operations. The terms of the rotation of the body (Lense-Thirring) and of its motion around the Sun (de Sitter), which GMAT adds, are
not computed: after 7 days the library is within 16 cm of GMAT in low orbit and 31 cm in GEO.

## Radiation From The Central Body

### AlbedoRadiationPressure

Models sunlight reflected off a celestial body using a Lambertian sphere approximation. The acceleration is:

```
a = (L_sun / 4*pi*c) * alpha * Cr * (A/m) * (2/3*pi) * (R_body / r_sun)^2 * f(phi) / r_sc^2
```

Where `f(phi) = (pi - phi) * cos(phi) + sin(phi)` is the Lambertian visibility function. Acceleration is zero on the dark side.

```csharp-signature
new AlbedoRadiationPressure(spacecraft, reflectingBody)
```

**Configuration**: Set `albedo` on the `CelestialBody` constructor of the central body, then set `PropagationOptions.AlbedoRadiationPressure` ([Propagation Options](propagators.md#propagation-options)); a body other than the central body goes through a force list of your own (`new AlbedoRadiationPressure(spacecraft, body)` added to an integrator given to the `CentralBodyPropagator` constructor that takes one).

| Body | Bond Albedo |
|------|-------------|
| Earth | 0.306 |
| Moon | 0.12 |
| Venus | 0.77 |
| Mars | 0.25 |

### ThermalRadiationPressure

Models infrared radiation emitted by a celestial body using an isotropic emitter model. Always present regardless of Sun geometry or eclipse state.

```
a = Cr * (A/m) * epsilon * sigma * T_eff^4 * R^2 / (c * r^2)
```

```csharp-signature
new ThermalRadiationPressure(spacecraft, emittingBody)
```

**Configuration**: Set `thermalEffectiveTemperature` (Kelvin) and `thermalEmissivity` on the `CelestialBody` constructor of the central body, then set `PropagationOptions.ThermalRadiationPressure`; a body other than the central body goes through a force list of your own, as for the albedo.

| Body | T_eff (K) | Emissivity |
|------|-----------|------------|
| Earth | 254 | 0.95 |
| Moon | 270 | 0.95 |

### The area of each force

A satellite does not show the same face to the air and to the Sun: its solar panels turn to the Sun, and may cut the air by their edge.
Since 13.10.0 a `Spacecraft` has two areas, each a mean over its attitude, as CCSDS gives them in an OPM (`DRAG_AREA`, `SOLAR_RAD_AREA`)
and in a CDM (`AREA_DRG`, `AREA_SRP`):

| Area | Forces |
|------|--------|
| `SectionalArea` | `AtmosphericDrag` |
| `SolarRadiationArea`, `SectionalArea` unless given | `SolarRadiationPressure`, `AlbedoRadiationPressure`, `ThermalRadiationPressure` |

One area for both, the only choice before, leaves an object whose panels are three times its body 26 to 220 m away after 7 days at 420 km,
2.7 to 2.9 km on a geostationary orbit. With the two areas the library stays as near GMAT R2026a as with one: 0.75 m at 420 km, 9 cm at 700 km,
16 cm on a geostationary orbit and 12 cm on an eccentric one after 7 days, back and forwards, and 2.5 mm of another independent reference tool on the geostationary one
(`SolarRadiationAreaReferenceTests`, [`tools/backward_reference`](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/tree/main/tools/backward_reference)). Each force is proportional
to its coefficient times its area, so an object known by its ratios Cd·A/m and Cr·A/m alone needs no second area.

### The mass the forces divide by

`AtmosphericDrag`, `SolarRadiationPressure`, `AlbedoRadiationPressure` and `ThermalRadiationPressure` divide their
area by the total mass of the spacecraft (`GetTotalMass`: dry mass, fuel, payloads and child). A propagation
in which one of them takes part throws `InvalidOperationException`, before anything changes, when that mass is 0 at the
start of the run, the tanks refuelled by the re-arm
([#813](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/813), step 10 of #850; the paths and
the place of the check in [Propagators](propagators.md)). A spacecraft of mass 0 is propagated without them.

## Atmosphere Models

| Model | Description |
|-------|-------------|
| `IAtmosphericModel` | Common interface for density queries |
| `EarthStandardAtmosphere` | The U.S. Standard Atmosphere 1976 from −5 to 1000 km, of the altitude alone: its layers below 86 km joined by transitions of ±100 m, its thermosphere above (#437); a mean static model, not for orbit determination; the base atmosphere of an Earth built without a model, which answers its altitude-only reads (`GetAtmosphere(double)`, a context without the geodetic position or the epoch), not its drag (decided by S. Guillet, 2026-11-14) |
| `MarsStandardAtmosphere` | Simple Mars atmospheric model of the altitude: the NASA Glenn curve fit below 49.9 km, ρ = p / [0.1921 (T + 273.1)] with the fit's own 273.1 (#438; 273.15 before 11.0.0), its branches joined over 500 m at 7 km (#433), the isothermal layer of Seiff (1982) at 139 K above, and above the base of the thermosphere (the 1.26 nbar level, 123.19 km at the default solar input, 116 to 130 km over the orbit of Mars) the global-mean thermosphere of Stewart (1987) in the closed form of Mars-GRAM (NASA TM-108509 and TM-108513), joined to the layer over 20 km (#431); its solar input `MarsStandardAtmosphere(f107, heliocentricDistance)`, F10.7 at 1 AU in (0, 1000] sfu and the distance of Mars from the Sun from 1.38 to 1.67 AU in m (`F107`, `HeliocentricDistance`; by default 130 sfu and 1.52366231 AU), an argument not finite or outside its range throwing `ArgumentOutOfRangeException` naming it; two models of different solar inputs are different models of a body (`ArgumentException` for two bodies of one NAIF identifier with them, #674's rule), and a CDM writes `ATMOSPHERIC_MODEL = MARS STANDARD ATMOSPHERE` whatever the solar input; positive and decreasing at every altitude; a global mean of the altitude, within 0.94 to 2.2 of the Mars Climate Database v6.2 (geometric mean, 140 to 400 km), its cases spreading 0.32 to 7.5 times (latitude, season, local time) |
| `Nrlmsise00Model` | Time-varying Earth model for drag analysis (thread-safe, its calls serialized on a lock of the instance); at nominal space weather, the atmosphere of an Earth built without a model, one instance per thread |

## Example

```csharp
var earth = new CelestialBody(PlanetsAndMoons.Earth,
    GeopotentialModelParameters.Egm2008(10),
    albedo: 0.306, thermalEffectiveTemperature: 254.0, thermalEmissivity: 0.95);
```

## The Atmosphere API

Every model implements `IAtmosphericModel`, which reads an `IAtmosphericContext` (the `AtmosphericContext` record) and
returns an `Atmosphere` record; a model's own data come in its `Details`, `NrlmsiseDetails` for NRLMSISE-00 and null
for the altitude-only models.

| Method of `IAtmosphericModel` | Description |
|-------------------------------|-------------|
| `GetAtmosphere(IAtmosphericContext context)` | The temperature, pressure, density and details at the context |
| `GetTemperature(IAtmosphericContext context)` | Temperature (°C) |
| `GetPressure(IAtmosphericContext context)` | Pressure (kPa) |
| `GetDensity(IAtmosphericContext context)` | Total mass density (kg/m³) |

| Property of `Atmosphere` | Description |
|--------------------------|-------------|
| `Temperature` | Temperature (°C) |
| `Pressure` | Pressure (kPa) |
| `Density` | Total mass density (kg/m³) |
| `Details` | The model's own data (`IAtmosphericDetails`), null for the altitude-only models |

| Member of `AtmosphericContext` | Description |
|--------------------------------|-------------|
| `Altitude` | Altitude above the reference surface (m), required |
| `GeodeticLatitude`, `GeodeticLongitude` | Geodetic latitude and longitude (rad), optional |
| `Epoch` | Epoch of the calculation, optional |
| `FromAltitude(double altitude)` | A context of the altitude alone |
| `FromPlanetodetic(Planetodetic planetodetic, Time epoch)` | A full context: the altitude, geodetic latitude and longitude of the coordinates (11.0.0; before, three doubles in the order altitude, latitude, longitude) |

```csharp
var model = new EarthStandardAtmosphere();
var context = AtmosphericContext.FromAltitude(10000);  // 10 km

// Get individual values
var temp = model.GetTemperature(context);     // °C
var pressure = model.GetPressure(context);    // kPa
var density = model.GetDensity(context);      // kg/m³

// Or get complete atmospheric data
var atmosphere = model.GetAtmosphere(context);
Console.WriteLine($"T={atmosphere.Temperature:F1}°C, P={atmosphere.Pressure:F3} kPa, ρ={atmosphere.Density:E3} kg/m³");
```

### NRLMSISE-00

`Nrlmsise00Model` needs a full context, the position and the epoch, and is thread-safe.

| Constructor | Description |
|-------------|-------------|
| `Nrlmsise00Model()` | Nominal space weather (F10.7 = 150, Ap = 4) |
| `Nrlmsise00Model(SpaceWeather weather)` | The given space weather |
| `Nrlmsise00Model(SpaceWeatherTable table)` | [The space weather of each day](#the-space-weather-of-each-day), measured, then supposed |
| `Nrlmsise00Model(NrlmsiseFlags flags, SpaceWeather weather)` | The given switches and space weather |

| Property of `SpaceWeather` | Description |
|----------------------------|-------------|
| `F107` | Daily 10.7 cm solar radio flux |
| `F107A` | 81-day average of F10.7 |
| `Ap` | Daily magnetic index |
| `ApArray` | Optional 7-element Ap history |
| `Nominal`, `Moderate` | F10.7 150, Ap 4 and 7 |
| `SolarMinimum`, `SolarMaximum` | F10.7 70 and 250, Ap 4 and 15 |

| Property of `NrlmsiseDetails` | Description |
|-------------------------------|-------------|
| `HeliumDensity`, `AtomicOxygenDensity`, `NitrogenDensity`, `MolecularOxygenDensity`, `ArgonDensity` | Number densities of He, O, N₂, O₂ and Ar (m⁻³) |
| `HydrogenDensity`, `AtomicNitrogenDensity` | Number densities of H and N (m⁻³, zero below 72.5 km) |
| `AnomalousOxygenDensity` | Anomalous oxygen density (m⁻³) |
| `ExosphericTemperature` | Exospheric temperature (K) |

```csharp
// Use nominal conditions
var model = new Nrlmsise00Model();

// Or specify space weather
var spaceWeather = new SpaceWeather { F107 = 150, F107A = 150, Ap = 4 };
var weatherModel = new Nrlmsise00Model(spaceWeather);

// Or use preset conditions
var solarMinModel = new Nrlmsise00Model(SpaceWeather.SolarMinimum);
var solarMaxModel = new Nrlmsise00Model(SpaceWeather.SolarMaximum);

// Full context required
var context = AtmosphericContext.FromPlanetodetic(
    new Planetodetic(0, 0, 400000),  // prime meridian, equator, 400 km
    new Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB));

var atmosphere = model.GetAtmosphere(context);
Console.WriteLine($"Density at 400 km: {atmosphere.Density:E3} kg/m³");

// Access model-specific details via pattern matching
if (atmosphere.Details is NrlmsiseDetails details)
{
    Console.WriteLine($"Atomic Oxygen: {details.AtomicOxygenDensity:E3} m⁻³");
    Console.WriteLine($"Molecular Nitrogen: {details.NitrogenDensity:E3} m⁻³");
    Console.WriteLine($"Exospheric Temp: {details.ExosphericTemperature:F0} K");
}
```

### The space weather of each day

The density at a given altitude follows the Sun: held at nominal space weather, it moves a satellite at 700 km by
kilometres after a week ([Against the Measured Orbit of
Sentinel-1](../guides/validation.md#against-the-measured-orbit-of-sentinel-1)). A `SpaceWeatherTable` gives
`Nrlmsise00Model` the values measured each day, and a rule for the days to come:

| Value of the model | Up to the last day measured | After it |
|--------------------|-----------------------------|----------|
| `F107` | The flux of the day before, as the model asks | The last flux measured |
| `F107A` | The mean flux of the 81 days centred on the day (40 before, 40 after), those already measured | The one of the last day measured |
| `Ap` | That of the day | The mean of the last 81 days measured: a magnetic storm lasts one to three days, and holding its Ap for a week falsifies the days that follow |

The table comes from the file of the daily indices that GFZ publishes and renews every day,
[`Kp_ap_Ap_SN_F107_since_1932.txt`](https://kp.gfz.de/en/data), or from values of your own. Nothing is embedded and the
library reads no network: the application downloads the file.

| Member of `SpaceWeatherTable` | Description |
|-------------------------------|-------------|
| `Load(string path)`, `Parse`, `TryLoad`, `TryParse` | Read GFZ's file; a malformed line or a missing day throws `FormatException` naming the line |
| `SpaceWeatherTable(IEnumerable<SpaceWeatherDay> days)` | The values of consecutive days: the date (UTC), the F10.7 observed that day, not adjusted to 1 au, and its Ap, null when not measured |
| `FirstDay`, `LastMeasuredDay` | The first and the last day that have both values |
| `KnownUntil(DateOnly day)` | The table without the days after `day` |
| `GetSpaceWeather(Time epoch)` | What the model gets at an epoch, as a `SpaceWeather` |

```csharp
// Kp_ap_Ap_SN_F107_since_1932.txt of GFZ, which the application downloads
var table = SpaceWeatherTable.Load("Kp_ap_Ap_SN_F107_since_1932.txt");
var options = new PropagationOptions
{
    AtmosphericDrag = true,
    Atmosphere = new Nrlmsise00Model(table)
};
Console.WriteLine($"Space weather measured up to {table.LastMeasuredDay:yyyy-MM-dd}");

// The same table without what was measured after a day: a forecast of the past, or the figures of that day again
var known = table.KnownUntil(new DateOnly(2026, 12, 20));
```

- **What is measured.** A day counts once both its flux and its Ap are published: the current day, incomplete in the
  file, is ignored. Between two complete days, a missing value is that of the day before. An epoch must be after
  `FirstDay`, or the model throws `InvalidOperationException`; no epoch is too late, so check `LastMeasuredDay` when the
  file may be old.
- **Provisional values.** GFZ replaces its latest values by final ones later: `KnownUntil` on a file read again gives the
  same days, whose last values may have moved a little.
- **At 0 h UTC** the values, and so the density, change at once. RK7(8) follows the step: over the week of
  the storm of 2024-05-10, at 400 km and at 700 km and at a tolerance of 1e-10, the orbit ends within 0.9 m of the one
  computed day by day at 1e-13, with 1 % more integration steps at most than at a fixed space weather.
- **The rule was chosen** on 59 weeks of Sentinel-1A (2021 to 2023), and checked on the 227 other weeks of [the
  campaign](../guides/validation.md#against-the-measured-orbit-of-sentinel-1).
  The Ap every 3 hours and values smoothed from a day to the next gained 2 % and less than 1 %: left out. The rule does
  not forecast a storm.
- **Conditions of use.** Kp and Ap: GFZ Helmholtz Centre for Geosciences, CC BY 4.0, to be cited ([Matzka et al.,
  2021](https://doi.org/10.1029/2020SW002641)). The sunspot numbers of the file, under another licence, are not read.

### The atmosphere of a body

`CelestialBody.GetAtmosphere` reads the body's model. A body built without one answers with the atmosphere of its drag: the
Earth NRLMSISE-00 at nominal space weather (#674), or for an altitude alone or a partial context, which that model cannot
take, the U.S. Standard Atmosphere 1976; Mars `MarsStandardAtmosphere`, which needs the altitude only (14.0.0). A null context,
or any other body without a model, gives a NaN temperature and a zero pressure and density.

```csharp
var earth = PlanetsAndMoons.EarthBody;

// Altitude only: the U.S. Standard Atmosphere 1976, the base atmosphere of an Earth without a model
var atm1 = earth.GetAtmosphere(10000);  // 10 km altitude

// Full context: NRLMSISE-00 at nominal space weather for an Earth without a model
var context = AtmosphericContext.FromPlanetodetic(
    new Planetodetic(-75 * Constants.Deg2Rad, 45 * Constants.Deg2Rad, 400000),  // longitude, latitude (rad), altitude (m)
    new Time(2024, 6, 21, 12, 0, 0, TimeScale.TDB));
var atm2 = earth.GetAtmosphere(context);

// Access NRLMSISE-00 specific data
if (atm2.Details is NrlmsiseDetails details)
{
    Console.WriteLine($"O₂ density: {details.MolecularOxygenDensity:E3} m⁻³");
}
```

## Partial Derivatives

When the state transition matrix is integrated (RK7(8)), each force also gives the partial derivatives of its
acceleration with respect to the state and to the drag and reflectivity coefficients
([Covariance Propagation](covariance-propagation.md)). They do not change the trajectory. The columns of the sensitivity
Ψ follow the forces: Cd with `AtmosphericDrag`, Cr with a radiation force.

| Force | `∂a/∂r`, `∂a/∂v` | `∂a/∂Cd`, `∂a/∂Cr` |
|-------|------------------|--------------------|
| `GravitationalAcceleration` | Analytic: point mass; geopotential, its tides included, by the Cunningham functions | None |
| `ThirdBodyPerturbation` | Analytic | None |
| `RelativisticCorrection` | Analytic | None |
| `AtmosphericDrag` | Analytic in the velocity and the co-rotation; density gradient in geodetic coordinates: dρ/dh in closed form for the U.S. Standard Atmosphere 1976 and Mars, the derivatives of NRLMSISE-00 in its inputs by finite differences, one-sided where the stencil straddles an altitude at which its density jumps (the cutoffs of its mixing, 160 to 450 km) | Exact (`∂a/∂Cd`) |
| `SolarRadiationPressure` | Analytic, the derivative of the shadow fraction included in the penumbra (GMAT Mathematical Specification, R2026a, §4.2.5), the shadow regime from the angles of the discs; zero in total eclipse | Exact (`∂a/∂Cr`) |
| `ThermalRadiationPressure` | Analytic | Exact (`∂a/∂Cr`) |
| `AlbedoRadiationPressure` | Central differences of the acceleration | Exact (`∂a/∂Cr`) |
| A force written outside the library | Central differences of `Apply` | None |

`Cr` is shared by SRP, albedo and thermal pressure, so its sensitivity sums the three. The formulas, their references,
the finite-difference steps and the measured accuracy are in the
[covariance propagation provenance](covariance-propagation-provenance.md).

## See Also

- [Propagators](propagators.md)
- [Integrators](integrators.md)
