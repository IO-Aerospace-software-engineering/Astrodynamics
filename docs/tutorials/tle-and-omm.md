# TLE & OMM

This tutorial covers Two-Line Element sets (TLE), Orbit Mean-Elements Message (OMM), and Orbit Parameter Message (OPM). You will learn to parse TLEs, propagate with SGP4, interchange between formats, and handle the critical distinction between mean and osculating elements.

## Parsing a TLE

Parse a standard two-line element set from its three-line string form (a text or a file of one or many sets is read by
`Tle.Parse`, `Tle.ParseAll`, `Tle.Load` and `Tle.LoadAll`; see [Reading TLE text](../reference/tle.md#reading-tle-text)):

```csharp
using IO.Astrodynamics;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.TimeSystem;
using IO.Astrodynamics.SolarSystemObjects;

SpiceApi.Instance.LoadKernels(new DirectoryInfo("Data/SolarSystem"));

var tle = new Tle("ISS (ZARYA)",
    "1 25544U 98067A   21020.53488036  .00016717  00000-0  10270-3 0  9054",
    "2 25544  51.6423 353.0312 0000493 320.8755  39.2360 15.49309423 25703");

Console.WriteLine($"Name:         {tle.Name}");
Console.WriteLine($"NORAD ID:     {tle.NoradCatalogId}");
Console.WriteLine($"Epoch:        {tle.Epoch}");
Console.WriteLine($"Inclination:  {tle.MeanInclination * Constants.Rad2Deg:F4} deg");  // the mean inclination of line 2
```

## Mean vs Osculating Elements

!!! warning "Critical Rule"
    TLE elements are **mean** elements fitted to the SGP4/SDP4 theory. Calling `ToStateVector()` on mean Keplerian elements is **not valid** — it would mix mean elements with a two-body conversion and produce incorrect results.

To get a physical state vector, always use `ToOsculating`:

```csharp
// Inputs: tle (Tle)
// Correct: osculating state vector at TLE epoch
var sv = tle.ToOsculating();

// Correct: mean Keplerian elements (for display or comparison only)
var meanKep = tle.ToMeanKeplerianElements();

// Correct: SGP4-propagated state vector at a specific time
var svAtTime = tle.ToStateVector(new Time(2021, 1, 21, 12, 0, 0, TimeScale.TDB));
```

- `ToOsculating()` returns the osculating state at the TLE epoch.
- `ToStateVector(epoch)` propagates with SGP4/SDP4 to the given epoch and returns the osculating state.
- `ToMeanKeplerianElements()` returns the raw mean elements for inspection.

Mean elements stay mean through `AtEpoch(t)` and `ToKeplerianElements(t)` (#463), so their `ToStateVector()` throws
there too, and a numerical propagation (`CentralBodyPropagator`, `Spacecraft.Propagate`, `Scenario.Simulate`)
refuses a spacecraft whose initial orbit is a set of mean elements other than a TLE, with an `ArgumentException` that
points to `TlePropagator` and `Tle.ToOsculating()`. `AtEpoch` of mean elements advances the mean anomaly at the two-body
mean motion only, without the secular rates of the node and of the periapsis of SGP4: a TLE's own `AtEpoch` is SGP4.

## SGP4 Propagation

Propagate the TLE to a future epoch using the built-in SGP4/SDP4 propagator:

```csharp
// Inputs: tle (Tle)
var futureEpoch = new Time(2021, 1, 25, 0, 0, 0, TimeScale.TDB);
var futureSv = tle.ToStateVector(futureEpoch);

Console.WriteLine($"Position at {futureEpoch}: {futureSv.Position}");
Console.WriteLine($"Velocity at {futureEpoch}: {futureSv.Velocity}");
```

SGP4 predictions degrade with time. For best accuracy, use the most recent TLE available.

The model is CSPICE's `evsgp4_c`: Vallado's 2006 code (AIAA 2006-6753) in the AFSPC mode, with the WGS-72 "old"
constants (KE = 7.43669161e-2 exactly, R = 6378.135 km, J2 = 1.082616e-3, J3 = −2.53881e-6, J4 = −1.65597e-6). The
library offers no other mode or constants. SGP4's time argument, tsince, is the TT seconds from the TLE epoch (a UTC
instant) to the epoch you ask for, whatever its time scale: `futureEpoch` above is TDB, and its UTC equivalent gives the
same state. The state is in `Frame.TEME`. A TLE that SGP4 cannot evaluate at that epoch (decayed, suborbital, an
eccentricity out of range) throws `InvalidOperationException`.

## Numerical Propagation of a TLE

A spacecraft built on a TLE is propagated numerically like any spacecraft: the propagation starts from the SGP4 state
at the start of the window, rotated once to ICRF, and integrates in ICRF. About the TLE's own Earth that is a point mass
(53.7 km from SGP4 after an hour for this ISS TLE). To give it a geopotential and drag, start from the SGP4 state in
TEME on an Earth that carries them; `TlePropagator` gives SGP4 itself, for comparison:

```csharp
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;

// Inputs: tle (Tle)
var window = new Window(tle.Epoch, tle.Epoch.AddHours(6.0));
var start = window.StartDate.ToTdb();
var earth = new CelestialBody(PlanetsAndMoons.Earth, Frame.ICRF, start,
    new GeopotentialModelParameters("Data/SolarSystem/EGM2008_to70_TideFree", 10),
    new Nrlmsise00Model(SpaceWeather.Nominal));
var sgp4AtStart = tle.ToStateVector(start);
var numerical = new Spacecraft(-1001, "ISS-NUM", 420000.0, new StateVector(sgp4AtStart.Position, sgp4AtStart.Velocity, earth, start, Frame.TEME), 450000.0,
    new Clock("issnum", 65536), 1600.0, 2.2);
var solution = numerical.Propagate(window, new PropagationOptions { AtmosphericDrag = true });

var sampled = new Spacecraft(-1002, "ISS-SGP4", 420000.0, tle, 450000.0, new Clock("issgp4", 65536));
new TlePropagator(window, sampled, TimeSpan.FromSeconds(60.0)).Propagate();

var end = solution.GetStateVector(window.EndDate);
var sgp4AtEnd = tle.ToStateVector(end.Epoch).ToFrame(Frame.ICRF);
Console.WriteLine($"Numerical - SGP4 after 6 h: {(end.Position - sgp4AtEnd.Position).Magnitude():F0} m");
```

The solution is in ICRF, and so are the reads of the spacecraft. Once propagated numerically, the spacecraft reads its
solution; unpropagated, it reads SGP4; sampled by `TlePropagator`, which stores nothing on it, it reads SGP4 too, every
read alike ([#955](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/955); before 12.0.0 `GetEphemeris` from its Earth without aberration interpolated the samples). See
[Numerical propagation of a TLE](../reference/tle.md#numerical-propagation-of-a-tle).

## Creating a TLE from a State Vector

Convert an osculating state vector back to a TLE:

```csharp
// Inputs: sv (StateVector)
var newTle = sv.ToTle("ISS (ZARYA)", 25544, "98067A",
    new TleFitOptions { RevolutionNumberAtEpoch = 25703 });
```

The fitting process converts osculating elements to mean elements consistent with SGP4. The state may be in any frame,
elements already in TEME included, but must be about the Earth: `ToTle` throws `InvalidOperationException` for an
orbit about another centre (#607), and an identifier its TLE field cannot hold throws the `ArgumentException` of
`Tle.Create` naming it, before the fit (#765); the TLE's epoch is the UTC of the state's epoch, rounded to the 1e-8 day of the
field, and must fall within 1957 to 2056, the years its two-digit year holds, or `ToTle` throws `InvalidOperationException`
before the fit (#880). Each field of the text is the nearest value its columns hold.

A `noradId` above 99999 is encoded with the Alpha-5 convention, up to 339999:

```csharp
// Inputs: sv (StateVector)
var alpha5Tle = sv.ToTle("MY_SAT", 275544, "24001A");

Console.WriteLine(alpha5Tle.Line1.Substring(2, 5));  // T5544
Console.WriteLine(alpha5Tle.NoradCatalogId);         // 275544
```

## OMM: Orbit Mean-Elements Message

OMM is the CCSDS standard XML/KVN format for distributing mean elements. Load, validate, and convert:

```csharp
using IO.Astrodynamics.Ccsds;

var omm = Omm.Load("satellite.omm");

Console.WriteLine($"Object name: {omm.ObjectName}");
Console.WriteLine($"Object ID:   {omm.ObjectId}");
Console.WriteLine($"Epoch:       {omm.Epoch}");
```

### OMM to TLE

Not all OMMs can be converted to TLEs (some lack the required fields). Check compatibility first:

```csharp
// Inputs: omm (Omm)
if (omm.IsTleCompatible)
{
    var tleFromOmm = omm.ToTle();
    Console.WriteLine($"TLE line 1: {tleFromOmm.Line1}");
    Console.WriteLine($"TLE line 2: {tleFromOmm.Line2}");
}
```

### TLE to OMM

Convert a TLE to OMM for CCSDS-compliant data exchange:

```csharp
// Inputs: tle (Tle)
var newOmm = tle.ToOmm(originator: "My Organization");
```

### COSPAR ID Format

TLE uses a compact international designator (e.g., `98067A`) while OMM uses the full COSPAR format with a hyphen (e.g., `1998-067A`). Conversions between the two formats are handled automatically, for a launch year of 1957 to 2056, the years the two-digit year of the TLE holds: `ToTle()` refuses a YYYY-NNNP of another year with `ArgumentException` (#917), writes a designator already in TLE form (`20001AB`) as it is and `1998067A`, `98-067A` or `1998-067-A` as `98067A`, and refuses any other text, such as `2020-1A` or `1998-067a` (#938, #939).

## OPM: Orbit Parameter Message

OPM carries a single osculating state vector in CCSDS format:

```csharp
using IO.Astrodynamics.Ccsds;

var earth = PlanetsAndMoons.EarthBody;

var opm = Opm.Load("spacecraft.opm");
var stateVector = opm.ToStateVector(earth);

Console.WriteLine($"Position: {stateVector.Position}");
Console.WriteLine($"Velocity: {stateVector.Velocity}");
Console.WriteLine($"Epoch:    {stateVector.Epoch}");
```

Unlike TLE/OMM, OPM elements are osculating — they can be used directly for numerical propagation without conversion.

## Tracking from a ground station

A spacecraft built from a TLE moves by SGP4 until a numerical propagation stores its states; a site reads it at any
epoch.

```csharp
using IO.Astrodynamics.Surface;

var earth = PlanetsAndMoons.EarthBody;

// Parse ISS TLE
var issTle = new Tle(
    "ISS (ZARYA)",
    "1 25544U 98067A   24153.17509025  .00020162  00000+0  35104-3 0  9990",
    "2 25544  51.6393  34.6631 0005642 260.2910 238.1766 15.50732314456064"
);

// Create spacecraft from TLE
var clock = new Clock("ISSClock", 65536);
var iss = new Spacecraft(-25544, "ISS", 420000.0, issTle, 450000.0, clock);

// Track from a ground station
var goldstone = new Site(13, "DSS-13", earth);

var trackStart = new Time(2024, 6, 3, TimeScale.TDB);
var trackEnd = trackStart.AddDays(1);

// Get ISS position relative to ground station over time
Console.WriteLine("ISS tracking from Goldstone:");
for (var t = trackStart; t < trackEnd; t = t.AddMinutes(10))
{
    var horizontal = goldstone.GetHorizontalCoordinates(t, iss, Aberration.LT);

    if (horizontal.Elevation > 0)  // Above horizon
    {
        Console.WriteLine($"{t.ToUtc()}: " +
            $"Az={horizontal.Azimuth * Constants.Rad2Deg:F1}° " +
            $"El={horizontal.Elevation * Constants.Rad2Deg:F1}° " +
            $"Range={horizontal.Range / 1000:F0} km");
    }
}

// Find visibility windows from ground station: the distance of the station from the ISS (the observer)
var visibilityWindows = iss.FindDistanceWindows(
    new Window(trackStart, trackEnd),
    goldstone,
    RelationalOperator.LessThan,
    2000000,  // Within 2000 km
    new WindowSearchOptions { Step = TimeSpan.FromMinutes(1), Aberration = Aberration.LT }
);
```

## Summary

- Parse TLEs from standard two-line format, with the constructor or `Tle.Parse`/`Tle.LoadAll` (a malformed set throws at its line and column); use `ToOsculating()` or `ToStateVector(epoch)` for physical states.
- Never call `ToStateVector()` on mean Keplerian elements — always go through the SGP4 propagator.
- OMM and TLE are interchangeable when the OMM has TLE-compatible fields (`IsTleCompatible`): TLE parameters, the SGP4 theory, TEME and the Earth.
- OPM provides osculating state vectors in CCSDS format, ready for direct use.
- COSPAR ID format differences between TLE and OMM are handled automatically.
