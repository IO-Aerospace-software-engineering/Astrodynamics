# Sites

## Site

Ground-based observation or tracking site.

### Constructors

| Constructor | Description |
|-------------|-------------|
| `Site(int userId, string name, CelestialBody celestialItem, ReferenceEllipsoid datum = null)` | Create from SPICE data, its `Planetodetic` on `datum` (the body's `GeodeticDatum` when null; [The datum of the coordinates](#the-datum-of-the-coordinates)) |
| `Site(NaifObject station, CelestialBody celestialItem, ReferenceEllipsoid datum = null)` | Create from SPICE data, the identifier and name of a catalogue entry (`new Site(GroundStations.Dss13, earth)`, the site 13); a station that is not a site of the body throws `ArgumentException` (11.0.0) |
| `Site(int userId, string name, CelestialBody celestialItem, Planetodetic planetodetic)` | Create with explicit coordinates, on their `Datum` (GPS coordinates: `ReferenceEllipsoid.Wgs84`); the altitude is the height above the ellipsoid, not above mean sea level: `GeoidModel.ToPlanetodetic` gives the coordinates of a map's altitude ([Geoid](geoid.md)) |

### Properties

| Property | Description |
|----------|-------------|
| `Id` | Site identifier |
| `Name` | Site name |
| `NaifId` | NAIF ID (bodyId * 1000 + siteId) |
| `CelestialBody` | Parent body |
| `Planetodetic` | Its geodetic coordinates, carrying their datum, the body's `GeodeticDatum` resolved when the site is built when given none (#995) |

### Methods

An `Aberration` argument of these methods is `Aberration.None` by default, but the planetocentric `SubObserverPoint`
(required): [the default aberration](enumerations.md#the-default-aberration).

| Method | Description |
|--------|-------------|
| `GetHorizontalCoordinates(Time, ILocalizable, Aberration)` | Get azimuth, elevation, range and range rate ([#997](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/997): the range rate from the velocity it reads, the other three unchanged, bit for bit; [Topocentric states](#topocentric-states)) |
| `GetTopocentricState(Time, ILocalizable, Aberration, TopocentricAxes)` | Get the position and velocity of a target on East-North-Up (the default), North-East-Down or the site frame's North-West-Up axes, with its range and range rate, geometric by default ([#997](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/997); [Topocentric states](#topocentric-states)) |
| `LocalSolarTime(in Time, SolarTimeKind)` | The local solar time of the site, its body's `LocalSolarTime` at the longitude of its `Planetodetic`, true by default, a `TimeSpan` in [0, 24 h) ([#1000](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/1000)); see [Local solar time](celestial-bodies.md#local-solar-time) |
| `GetEphemeris(Time, ILocalizable)` | Get site state relative to observer in ICRF without correction, bit for bit the read with `Frame.ICRF` and `Aberration.None`; `GetEphemeris(Window, ILocalizable, TimeSpan)` over a window (11.0.0, R20 of #668), its step above zero or `ArgumentOutOfRangeException` (`stepSize`; R11 of #668) |
| `GetEphemeris(Time, ILocalizable, Frame, Aberration)` | Get site state relative to observer, a `StateVector` (11.0.0): a site of the kernels seen from a body, a barycenter or a kernel spacecraft by `spkezr_c`; a site given by its coordinates corrected as `spkcpt_c` corrects it, the site itself at t ∓ lt ([Light time of a site](#light-time-of-a-site)) |
| `AngularSeparation(Time, ILocalizable, ILocalizable, Aberration)` | Angular separation |
| `FindDistanceWindows(...)` | Find the windows of the distance of a target seen from the site (`WindowSearches`) |
| `FindCoordinateWindows(...)` | Find the windows of a coordinate of a target seen from the site (`WindowSearches`) |
| `FindHorizontalWindows(Window, ILocalizable, HorizontalCoordinate, RelationalOperator, double, WindowSearchOptions)` | Find the windows of the azimuth, elevation or range of a target seen from the site, as `GetHorizontalCoordinates` gives them; the visibility of a spacecraft is its elevation above the mask |
| `FindOccultationWindows(...)` | Find occultation windows seen from the site (`WindowSearches`, [Occultations](occultations.md)) |
| `FindIlluminationWindows(Window, IlluminationAngle, RelationalOperator, double, ILocalizable, WindowSearchOptions)` | Find the windows of the incidence angle of a source ([Illumination](#illumination)) |
| `FindDayWindows(Window, double)` | Find daylight windows |
| `WriteFrame(FileInfo)` | Write the frame kernel of the topocentric frame `<NAME>_TOPO`; its kernel variable `FRAME_<NAME>_TOPO` follows SPICE's rules (Kernel Required Reading, "Variable Name Rules"): no blank, tab or other whitespace or control character, quote, parenthesis, comma or '=', 32 bytes at most in UTF-8, so 21 ASCII characters for the name; another name throws `InvalidOperationException` and nothing is written (#676). For a site from the kernels whose frame id the loaded kernels define, that kernel frame under its kernel name, as a TK matrix of the body frame; one not fixed in the body frame throws `InvalidOperationException` (#690). A file it replaces is unloaded first, under every name SPICE holds it by, and the new one is left unloaded (decision 103 of #668) |

### Window searches

A search on a site built from its coordinates, or on a target that is not in the kernels, is the library's
(`GeometryFinder`); CSPICE's `gf*` routines search kernel objects, but for the illumination of a site, the library's
whatever the site ([Illumination](#illumination)). The library samples the quantity at every step from
the start of the search window and at its end, and locates each transition to 1 µs; a window that holds at a bound of
the search window starts or ends there. `LocalMin` and `LocalMax` give the extremes inside the search window, and
`AbsoluteMin` and `AbsoluteMax` the extreme over it, its bounds included, with `adjustValue` the windows within it of the
extreme; `Equal` gives the crossings of the value, as windows of zero length.

Every search returns its windows as an `IReadOnlyList<Window>` (R16 of #668), sorted, their count and indexing visible;
the lists combine with the algebra of [Window Lists](time-and-windows.md#window-lists). The site is the observer of
its searches, their settings one `WindowSearchOptions` (lot L6 of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668)): `Step` required
(`ArgumentException`, `options`), a null `Aberration` `None`, a null `ConvergenceTolerance` 1 µs (on CSPICE's path it
throws), `AdjustValue` for `AbsoluteMin` and `AbsoluteMax` only, and not on CSPICE's distance search (`gfdist_c` takes
none). The windows are labelled in the scale of the search
window's start ([The Windows of a Search](time-and-windows.md#the-windows-of-a-search)), and the occultation search of a
site is the library's whatever the site ([Occultations](occultations.md)).

Between the samples the library looks for the extremes of the quantity that the samples hide, as the occultation search
does ([Occultations](occultations.md)): where three consecutive samples show an extreme of the quantity that does not
reach the value, Brent's `localmin` locates it between their two neighbors (the first and last intervals likewise), and
an extreme beyond the value becomes a sample. Every window, gap and crossing is therefore found when the step is at most
half the time between two extremes of the quantity, a jump of a branch cut (a right ascension, a longitude, an azimuth)
counting as one, down to the resolution of `localmin`, about 2 √ε h + 2τ/3 for a step h and τ = 1 µs (2.5 µs at a
1 min step, 19 µs at 10 min, 41 µs at 22.5 min: a narrower window or gap can be missed, and a tangency between two
samples, an extreme exactly at the value, is not found; #668): the 2 passes of about 3 min of a LEO
above 30° from DSS-13 at a 20 min step, as CSPICE finds them. CSPICE asks for a step shorter than the shortest interval
where the quantity is monotone ([`gfdist_c`](https://naif.jpl.nasa.gov/pub/naif/toolkit_docs/C/cspice/gfdist_c.html),
Particulars, "The Search Process" and "Step Size"; the same in `gfposc_c` and `gfilum_c`, where a longitude or a right
ascension needs its sine or cosine monotone); neither rule depends on the length of the windows. A `bool` quantity given
to `GeometryFinder.FindWindows` has nothing to search between its samples: its step must be shorter than
every window and every gap. Before 11.0.0 the library decided each transition from the samples alone, and lost the
windows, gaps and crossings between two samples
([#678](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/678)).

A CSPICE search returns every window it finds, up to the 10000 its result cell holds; beyond, it throws
`InvalidOperationException` with the long message of CSPICE's `SPICE(WINDOWEXCESS)`, "Window has size, 20000, cardinality
20000. Cannot insert an additional interval into the window." (the size counts the endpoints; the short code is not in
the message), never a partial list: split such a search window. The managed search
has no such bound. Before 11.0.0 a CSPICE search returned its first 1000 windows and dropped the rest without an error
(`NotEqual` then ending with one window across every dropped crossing), and an illumination search of more than 1000
windows threw ([#653](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/653)): the Moon's X in
`IAU_EARTH` crosses 0 2126 times in 1100 days, which `FindCoordinateWindows` with `Equal` now returns, as
`gfposc_c` does.

Both searches take a distance in m. CSPICE searches the distance of a site from the kernels to a spacecraft from the
kernels. The illumination of a site (`FindIlluminationWindows`, `FindDayWindows`) is the library's search, whatever the
site and the source ([Illumination](#illumination)). Before 11.0.0 the altitude reached CSPICE in km and the threshold
of the distance in km/1000, so these searches were seconds off
([#488](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/488)) and 1000 times off
([#466](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/466)).

Both paths take every value of `RelationalOperator` (#482). CSPICE has no `>=`, `<=` or `!=`: on its path
`GreaterThanOrEqual` and `LessThanOrEqual` are searched as `GreaterThan` and `LessThan`, whose windows are closed, so for a quantity
that crosses the value they are the windows of the managed search, which bisects the relation itself; the two differ only
where the quantity stays equal to the value over an interval, which CSPICE's `>` leaves out. `NotEqual` is, on both
paths, the search window less the crossings of `Equal`, a window from each crossing to the next: touching windows,
which the window-list algebra (`WindowList`, [Window Lists](time-and-windows.md#window-lists)) merges back into the
search window, as CSPICE's `wninsd` does. Before 11.0.0 the three
operators ended the process on the CSPICE path (the native parser of the relation threw across P/Invoke); the same
applies to `SpiceApi.FindWindowsOnDistanceConstraint`, `FindWindowsOnCoordinateConstraint` and
`FindWindowsOnIlluminationConstraint`, and to the command line (`<=`, `>=` and `!`).

An angular threshold is checked against the range of its angle before any search, on both paths, by the six comparison
operators (R11 of [#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), lot L6): the
right ascension and the planetographic longitude in [0, 2π], the geodetic longitude in [−π, π], the declination and the
latitudes in [−π/2, π/2], an illumination angle in [0, π] (`SpiceApi.FindWindowsOnIlluminationConstraint`'s emission
and phase included), each range closed, its bounds accepted. A value outside it, a value in degrees for instance, or NaN
throws `ArgumentOutOfRangeException` (`value`), and so does the twilight of `FindDayWindows` and of `Launch` outside
[−π/2, π/2] (`twilight`); the command line reports it as an error of `--value`, exit code 2. The four extremes, whose
value is no threshold, and the lengths (X, Y, Z, range, radius, altitude) are not checked. Before 11.0.0 such a threshold
was searched as given: a declination above 100 found no window, and an incidence below 100 the whole search window.

#### Planetographic coordinates

`CoordinateSystem.Planetographic` is CSPICE's PLANETOGRAPHIC on both paths ([#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682)): the longitude, the latitude
and the altitude of `recpgr_c` ([header](https://naif.jpl.nasa.gov/pub/naif/toolkit_docs/C/cspice/recpgr_c.html),
Detailed_Output and Particulars), `gfposc_c`'s coordinates (Detailed_Input `coord`):

- the latitude and the altitude are the geodetic ones on the spheroid of the body (its equatorial radius and
  flattening), those of `Geodetic`;
- the longitude is in [0, 2π), positive west (from +X toward −Y) for a body whose spin is prograde, positive east for a
  retrograde spin and for the Earth, the Moon and the Sun; the spin is read as `recpgr_c` reads it, from the sign of the
  rate of the prime meridian W, which the managed path takes from the angular velocity of the body's frame at the start
  of the search (prograde for Mercury, Mars, Pluto; retrograde for Venus and Uranus);
- `Coordinate.Radius` is not one of them and throws `ArgumentOutOfRangeException` on the managed path.

The managed search works in the body-fixed frame of the observer's body, as for `Geodetic`; `gfposc_c` takes the body of
the frame's centre, so the two agree for a frame centred on the observer. A kernel can override the sense of the
longitude of a body for CSPICE with `BODY<id>_PGR_POSITIVE_LON` (GF Required Reading, "Meridian crossing"); the managed
path does not read it, and no kernel of the library defines it. Measured against `gfposc_c` (the Moon from the Earth in
ITRF93, the Earth and the Sun from Mercury, the Earth from Venus, DSS-13 from Mercury and from the Moon): the same window
counts, the edges on the threshold within 4e-7 s (the latitude and the altitude of DSS-13 from the Moon; the
longitudes within 3e-7 s); an edge where the longitude jumps from 2π to 0 lies within 6.6e-11
rad of the cut on both paths, its time within that angle over the rate of the longitude (up to 2.4e-4 s for the Sun
from Mercury, which moves 7e-8 rad/s). Before 11.0.0 the managed `Planetographic` was the planetocentric longitude in
(−π, π], latitude and radius.

#### Illumination

`FindIlluminationWindows` searches the incidence angle of a source at the site: the angle between the direction of the
source and the geodetic normal at the site's `Planetodetic`, the zenith of a site frame, so that `FindDayWindows` (the
Sun's incidence below 90° plus the twilight) is the Sun above −twilight in elevation (`FindHorizontalWindows`). It is
the library's search on `IlluminationIncidence`, whatever the site
([#654](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/654), D9 of
[#850](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/850), decided by S. Guillet,
2026-12-02). For a site from the kernels, `Planetodetic` is the coordinates of its position at J2000 TDB, and the source
is read from its SPK (DSS-13 has moved 0.467 m since, 4e-12 rad of the Sun's direction); its elevation is read in its
kernel frame, whose zenith is 7.8e-8 rad from that normal for DSS-13_TOPO ([Reads in the site's frame](#reads-in-the-sites-frame)),
so its day windows and the Sun's elevation windows are 1.2 ms apart (measured on Linux x64).

Before #654 a site from the kernels went to CSPICE's `gfilum_c`, at the point of its `Planetodetic`. `gfilum_c` takes
the normal of `surfnm_c` there, which its documentation states for a point on the ellipsoid: above it, that normal
is the gradient of the ellipsoid through the point, tilted from the geodetic normal towards the pole by
atan(k tan φ) − φ, k = (N (1 − e²) + h) / ((1 − e²) (N + h)), N the radius of curvature in the prime vertical. The
window edges moved by that tilt over the rate of the incidence (the largest move of an edge between `gfilum_c` and
the incidence from the geodetic normal, both through spiceypy, `tools/geometry_reference/site_illumination_reference.py`,
over 2023-12-15 at the longitude of DSS-13: the Sun's incidence at 90°, and at 113.27° at 89° of latitude, where the
Sun stays below the horizon in December):

| Latitude | Altitude | Tilt | Largest edge move |
|---|---|---|---|
| 0° | 1.071 km | 0 | 0 |
| 35° | 1.071 km | 0.110″ | 4.9 ms |
| 35° | 10 km | 1.02″ | 46 ms |
| 35° | 100 km | 10.07″ | 0.45 s |
| 60° | 1.071 km | 0.101″ | 17 ms |
| 60° | 10 km | 0.94″ | 0.16 s |
| 60° | 100 km | 9.27″ | 1.60 s |
| 89° | 100 km | 0.37″ | 29 ms |

DSS-13 (1070.85 m, 35.25°, tilt 0.110″): 4.95 ms with no correction, 4.83 ms at 90.8° with LT+S, 34.0 ms at 60° with
CN+S, where the incidence turns at 3.1″/s, and 4.1 to 4.8 ms for its day windows; a site built from the same
coordinates is unchanged. `SpiceApi.FindWindowsOnIlluminationConstraint` keeps `gfilum_c` and its normal, and so does
the CLI command `find-windows-from-illumination-constraint`; at 0 m the two normals are the same.

The emission and phase angles
are measured at the point towards an observer (`gfilum_c` Particulars), which the search does not take: they throw
`ArgumentException` ([#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682); before 11.0.0 the managed path measured them from the site itself, 0, and
`gfilum_c` was given the site as its observer). With an observer, search them with
`SpiceApi.FindWindowsOnIlluminationConstraint` and the observer's NAIF id, or with the library's search on the angle:

```csharp
// Inputs: window (Window), step (TimeSpan), site (Site), moon (CelestialBody)
var windows = GeometryFinder.FindWindows(window,
    t => site.IlluminationEmission(t, moon, Aberration.None), RelationalOperator.LessThan, Constants.HalfPi, new WindowSearchOptions { Step = step });
```

which is within 4.4 ms of `gfilum_c` from the Moon at DSS-13 (`gfilum_c` takes the normal of `surfnm_c` above the
ellipsoid, as above).
The method is ELLIPSOID, the only one `gfilum_c` supports (Detailed_Input `method`): `FindIlluminationWindows` takes
no method (lot L6 of #668). `SpiceApi.FindWindowsOnIlluminationConstraint` keeps its `method`, ELLIPSOID whatever its
case and its leading or trailing whitespace, any other, DSK forms included, throwing `ArgumentException` (before
11.0.0, no window on the CSPICE path and the ellipsoid on the managed one).

#### Reads in the site's frame

A site built from coordinates has a frame only the library holds (`SiteFrame`): an ephemeris read in it is read in
J2000 and rotated by it, from any observer ([#682](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/682), as [TEME, CIRS and TIRS](frames.md#teme)); before 11.0.0
a read from an observer other than the site's body threw SPICE(UNKNOWNFRAME). The rotation is that of the site's own
coordinates, also when its name is that of a station whose frame a loaded kernel defines (`new Site(13, "DSS-13",
earth, coordinates)` and `DSS-13_TOPO`). A coordinate search in that frame is the library's, also when a kernel
spacecraft takes part (third review of [#690](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/690); before, CSPICE's `gfposc_c` got the frame by name and returned
no window, or for a site named as a kernel frame searched in that kernel frame, [#558](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/558)), and
`SpiceApi.FindWindowsOnCoordinateConstraint` throws `ArgumentException` for it unless a loaded kernel defines its id
under its name. `SpiceApi.TransformFrame` with it is the library's frame composed through ICRF, as for TEME: the
orientation `ToFrame` uses, bit for bit, within 9.3e-16 rad and 5.7e-20 rad/s of SPICE's `sxform_c` in the frame kernel
`WriteFrame` writes for the site (the same on Linux x64, Windows x64 and macOS arm64, CI run 43773937161; fourth round of
[#668](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/668), before, it threw).

A site from the kernels (`new Site(13, "DSS-13", earth)`) has the frame the loaded kernels define for its id,
1000000 + NaifId (`DSS-13_TOPO`, 1399013, of `earth_topo_201023.tf`), on every path
([#690](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/690)): SPICE reads it by the name the
kernels give that id, whatever the name of the site (`new Site(13, "GOLDSTONE", earth)` reads `DSS-13_TOPO`), and the
library rotates by it (`ToFrame(site.Frame)`, `GetHorizontalCoordinates`, the managed coordinate searches), read from
SPICE at each call. Before 11.0.0 the library rotated by a frame it built from `Planetodetic`, the position of the
station at J2000 TDB on the `pck00011` ellipsoid, while SPICE read the kernel frame by name: the two departed by
7.8e-8 rad for DSS-13, most of it the epoch (0.41 m of plate motion between J2000 and the 2020-10-23 of the frame
kernel, 0.47 m by 2024), 2.1e-9 rad of it the spheroid; a site named otherwise than its kernel frame threw
SPICE(UNKNOWNFRAME) on a read by name. A site from the kernels whose frame no loaded kernel defines keeps the frame of
its `Planetodetic`, and an ephemeris read in it is read in J2000 and rotated by that frame, as for a site built from
coordinates (third review of #690; before, its own name, `Name + "_TOPO"`, reached `spkezr_c`, which threw
SPICE(UNKNOWNFRAME), while `ToFrame` and `GetHorizontalCoordinates` used that frame): within 7.4e-16 in position and
5.9e-16 rad in frame of SPICE in a frame kernel of NAIF's topocentric convention on its `Planetodetic` (measured on Linux
x64). The choice is made at each read, so a frame kernel of its id loaded later is read by name. A coordinate search
in that frame is the library's, also when a kernel spacecraft takes part, as in the frame of a site built from
coordinates: within 5.0e-7 s of `gfposc_c` in that frame kernel for a site at DSS-13's coordinates seen from a LEO
(measured on Linux x64; before, `gfposc_c` got the site's own name and returned no window), and CSPICE's once a frame
kernel of its id is loaded; `SpiceApi.FindWindowsOnCoordinateConstraint` with it throws `ArgumentException`, and
`SpiceApi.TransformFrame` with it composes that frame through ICRF, as for a site built from coordinates (fourth round
of #668; before, it threw). `Planetodetic` and the illumination
angles do not move: `IlluminationIncidence` and `IlluminationEmission` take the normal of the ellipsoid at
`Planetodetic`, the geodetic normal of every site ([Illumination](#illumination)), not the
zenith of the kernel frame. `WriteFrame` of such a site writes that kernel frame: its name and id in the
kernels, and its rotation to the frame of the body read from SPICE, as `TKFRAME_<id>_MATRIX` (column order, one column
per line, CSPICE reading 132 characters of a line), so that the file defines the frame the kernels define to the
rounding of the matrix (2.1e-16 rad for DSS-13); loaded beside those kernels it assigns their frame again. A kernel
frame not fixed in the frame of the body (read at J2000 TDB and 6 h later) cannot be written as a TK frame of the body
and throws `InvalidOperationException`. Before 11.0.0 the writer wrote the frame of `Planetodetic` under the kernel's
id, 7.76e-8 rad from `DSS-13_TOPO`, and for a site named otherwise renamed the frame of that id. To keep the frame of
the coordinates at J2000, build the site from them: `new Site(id, name, body, kernelSite.Planetodetic)`.

### Light time of a site

A site of the kernels seen from a body, a barycenter or a spacecraft of the kernels is read by CSPICE (`spkezr_c`),
which corrects it. A site given by its coordinates is corrected by the library as CSPICE's `spkcpt_c` corrects it, for
every observer, its own body included: the site itself is taken at t − lt (t + lt for the transmission corrections), its
position fixed in the body-fixed frame of its body turned to ICRF at that epoch, lt the light time of `spkltc` (one
iteration for `LT` and `XLT`, converged for `CN` and `XCN`), the velocity scaled by the rate of the light time, and for
the `+S` corrections the stellar aberration of `stelab` (`stlabx` for transmission) from the observer's velocity
([#489](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/489); the reference-body path of
[Celestial bodies](celestial-bodies.md)). It agrees with `spkcpt_c` to 2.4e-5 m and 3.7e-9 m/s from the Moon, the Earth
and LRO, the sites at the poles and on the equator included, and to 6.8e-5 m from the Sun and the Mars barycenter.
Without correction the state is unchanged, bit for bit. The window searches, `SubObserverPoint` and `IsInFov` of such a
site read it this way: the 400000 km window of the example below, with `LT`, is within 1e-7 s of the window of
`spkcpt_c`, and so are its coordinate windows seen from the Moon with `LT` (its range and declination in J2000, its
declination in the frame of another site given by its coordinates). A copy of a site of the kernels built from its
coordinates (DSS-13's position at J2000 TDB) agrees with `spkcpt_c` at those coordinates; the kernel site itself
moves 0.47 m from them by 2024, the plate motion of its SPK.

Before 11.0.0 the correction of a site given by its coordinates, seen from an observer of the kernels, was that of the
observer seen from the site's body (`OrbitalParameters.RelativeTo`), the site never moved back in time: 82.7 km from
`spkcpt_c` seen from the Moon with `LT`, about 15 000 km from the Sun, the geometric state seen from its own body (640 m
with `LT`), and the window of the example about 340 s wider at each end. `OrbitalParameters.RelativeTo(ILocalizable,
Aberration)` keeps its behaviour: it holds one state, not the trajectory of the object, so its correction applies to the
new origin as seen from the current one (decided by S. Guillet, 2026-11-17).

### Sites and the Earth orientation parameters

With Earth orientation parameters set for the process (`Configuration.SetEarthOrientationParameters`,
[#994](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/994), see
[Frames](frames.md#the-body-fixed-frame-of-the-earth)), the Earth's body-fixed frame is the ITRS, and the two kinds of
sites part:

- **A site built from coordinates** follows the Earth's frame: its `Planetodetic` coordinates are coordinates in the
  ITRS, and so are its topocentric frame, its state and the normal of its illumination searches. It reads no Earth
  orientation when it is built (its position at J2000 in its own body frame needs no rotation), so the parameters need
  not cover 2000.
- **A site from the kernels** (DSS-13 and the DSN stations) keeps the frame of its body's data, `ITRF93`, on every path,
  bit for bit: its state and coordinates of the SPK, its topocentric frame of `earth_topo_201023.tf` (relative to
  `ITRF93`), the frame of its coordinates where no frame kernel defines it, and the normal of `FindIlluminationWindows`
  and `FindDayWindows`. The same coordinates are up to 27 cm apart in the two frames (8.4 cm for DSS-13 at 2025-10-15).
- **The kernels of a site** (`Site.WriteFrame`, `SiteFrame.Write`, `Site.WriteEphemeris`, the Cosmographia export) name
  `ITRF93`, the frame SPICE knows, whatever the setting: a site from coordinates is written with its ITRS numbers, so
  SPICE reads it within the rotation between the two frames (3.8e-8 rad, 8 cm measured at 2025-10-15). Without the
  setting the files are byte for byte as before.

### Example

```csharp
// Inputs: earth and moon (CelestialBody), epoch (Time)
var goldstone = new Site(13, "DSS-13", earth);
var mySite = new Site(100, "MySite", earth,
    new Planetodetic(-117.0 * Constants.Deg2Rad, 34.0 * Constants.Deg2Rad, 1000.0));
var horizontal = mySite.GetHorizontalCoordinates(epoch, moon, Aberration.LT);

// The windows of the site within 400000 km of the Moon, the observer, with LT: one window, 2024-01-01 09:42:24.997 to
// 14:20:43.029 TDB, as CSPICE's spkcpt_c corrects the site (#489)
var windows = moon.FindDistanceWindows(
    new Window(new Time(2024, 1, 1, TimeScale.TDB), new Time(2024, 1, 2, TimeScale.TDB)),
    mySite, RelationalOperator.LessThan, 400000000,
    new WindowSearchOptions { Step = TimeSpan.FromMinutes(10), Aberration = Aberration.LT });
```

### Topocentric states

The frame of a site (`Site.Frame`, `SiteFrame`) is SPICE's topocentric convention, that of the `<NAME>_TOPO` frames of
`earth_topo_201023.tf`: X toward the north, Y toward the **west**, Z toward the zenith. `GetTopocentricState` gives
the state of a target on the axes operators use, a permutation and negation of the components in that frame, exact in
floating point ([#997](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/997)):

| `TopocentricAxes` | X, Y, Z | From the site frame's (x, y, z) |
|---|---|---|
| `EastNorthUp` (default) | east, north, zenith | (−y, x, z) |
| `NorthEastDown` | north, east, nadir | (x, −y, −z) |
| `NorthWestUp` | north, west, zenith: the site frame | (x, y, z) |

| `TopocentricState` | Description |
|---|---|
| `Epoch` | The epoch of the state |
| `Axes` | The axes of the position and the velocity |
| `Position` | The position of the target relative to the site, m |
| `Velocity` | The velocity of the target relative to the site frame, which turns with the body, m/s, as SPICE's state in a topocentric frame |
| `Range` | The magnitude of the position, m |
| `RangeRate` | position · velocity / range, m/s, positive when the target recedes; NaN at a range of 0 |

The state is the read of `target.GetEphemeris(epoch, site, site.Frame, aberration)`, so its north and zenith are those
of the site frame: for a site built from coordinates the geodetic normal at `Planetodetic` on its datum
(`Planetodetic.Datum`, [The datum of the coordinates](#the-datum-of-the-coordinates)) and the north of its longitude, at
a pole too, for a site of the kernels the frame the loaded kernels define for it (`DSS-13_TOPO`), or the
frame of its J2000 coordinates when none does ([Reads in the site's frame](#reads-in-the-sites-frame)). `Range` and
`RangeRate` are those of `GetHorizontalCoordinates` for the same read, bit for bit, whatever the axes. The range rate
is the component of the velocity along the line of sight, the same in any frame (a rotating frame adds ω × r, normal to
r): 8.8e-12 m/s between DSS-13_TOPO and J2000, and with a light-time correction the rate of the apparent range, SPICE's
velocity of an apparent state being the rate of its apparent position (within 2.3e-5 m/s for the Moon and 2.3e-4 m/s for
LRO, the resolution of a numerical derivative, `tools/topocentric_reference`). `Horizontal.RangeRate` holds it beside
the azimuth, the elevation and the range, from the same read.

Against SPICE (the Moon and LRO from DSS-13 at 2023-12-20, NONE, LT, LT+S, CN+S, XLT and XCN+S), East-North-Up is
within 1.5e-13 rad and the range rate within 4.8e-10 m/s of the state of `spkezr_c` projected on the East-North-Up basis
of the station's WGS84 coordinates (LRO within 3.8e-16 rad; the Moon seen from a site, which the library corrects on its
reference-body path as `spkaps`, within 1.5e-13 rad), and for sites built from coordinates on the equator, at both poles
and at −117°, 34°, 1000 m, on WGS84, within 1.2e-13 rad and 1.3e-7 m/s of `spkcpo_c`'s and of the range rate of `azlcpo_c`
(`TopocentricStateTests`; the same on Linux x64, Windows x64 and macOS arm64 to two digits, CI runs 50045422244 and, on WGS84, 50164602890).

```csharp
// Inputs: site (Site), spacecraft (ILocalizable), epoch (Time), window (Window)
// The state of the spacecraft in East-North-Up, geometric: its position (m), velocity (m/s), range and range rate
var enu = site.GetTopocentricState(epoch, spacecraft);
var ned = site.GetTopocentricState(epoch, spacecraft, Aberration.LT, TopocentricAxes.NorthEastDown);

// The azimuth, the elevation, the range and the range rate of one read
var (azimuth, elevation, range, rangeRate, _) = site.GetHorizontalCoordinates(epoch, spacecraft, Aberration.LT);

// The closest points of the passes: the local minima of the range
var closest = site.FindHorizontalWindows(window, spacecraft, HorizontalCoordinate.Range, RelationalOperator.LocalMin, 0.0,
    new WindowSearchOptions { Step = TimeSpan.FromSeconds(30), Aberration = Aberration.LT });

// The windows where the target approaches or recedes slower than 1 km/s: the correction in the quantity, not in the
// options, which GeometryFinder.FindWindows refuses
var slow = GeometryFinder.FindWindows(window,
    t => System.Math.Abs(site.GetHorizontalCoordinates(t, spacecraft, Aberration.LT).RangeRate),
    RelationalOperator.LessThan, 1000.0, new WindowSearchOptions { Step = TimeSpan.FromSeconds(30) });
```

The zeros of the range rate hold the maxima of the range as well as its minima: the closest point of a pass is the
`LocalMin` of the range, not the zero of the range rate.

## LaunchSite

Specialized site for launch operations.

| Member | Description |
|--------|-------------|
| `LaunchSite(int id, string name, CelestialBody celestialItem, Planetodetic planetodetic, params AzimuthRange[] launchAzimuths)` | Its coordinates and the azimuths a launch may take |
| `IsAzimuthAllowed(double azimuth)` | Whether a launch azimuth is allowed |

## Coordinates

### Planetodetic

| Property | Description |
|----------|-------------|
| `Longitude` | Longitude (rad) |
| `Latitude` | Latitude (rad) |
| `Altitude` | Altitude above the ellipsoid of `Datum` (m), not above the geoid |
| `Datum` | The `ReferenceEllipsoid` of the coordinates; null: the `GeodeticDatum` of the body they are used with |

The coordinate records `Planetodetic(longitude, latitude, altitude)`, `Planetocentric(longitude, latitude, radius)` and
`Horizontal(azimuth, elevation, range, epoch)` take camelCase parameters, so a named argument reads
`new Planetodetic(longitude: lon, latitude: lat, altitude: 1e3)`; each deconstructs in the same order and keeps `init`
properties for `with` (11.0.0, R20 of #668: before, the parameters were named as the properties, `Longitude:`).

`Planetodetic.ToPlanetocentric(body)` and `Planetocentric.ToPlanetodetic(body)` convert between geodetic and
planetocentric coordinates on the ellipsoid of revolution of the `CelestialBody` (its equatorial radius and flattening,
from the PCK), exactly at any altitude, `Planetodetic.ToCartesianCoordinates(body)` gives the body-fixed position
(`georec_c`) and `StateVector.ToPlanetodetic()` the geodetic coordinates of a state on the ellipsoid of its observer in
one call (11.0.0, R20 of #668: before, the ellipsoid was given as a flattening and a radius, in the order opposite to
that of `RadiusFromPlanetocentricLatitude(equatorialRadius, flattening)`, so a swap compiled): the geodetic latitude is that of the
normal to the ellipsoid through the point, and the altitude is measured along it. Oblate, spherical and prolate bodies
are covered; the flattening must be below 1. The conversion from Cartesian coordinates is the closed form of Vermeille
(2002) with the changes of Karney (2011), without iteration; both directions agree with CSPICE `georec_c`/`recgeo_c` to
about 1e-15 (see [Validation](../guides/validation.md#reference-validations)). A custom site is placed by this
conversion on the datum of its coordinates, WGS84 for the Earth when they give none
([The datum of the coordinates](#the-datum-of-the-coordinates)); the topocentric frame of a site built from coordinates is built from them on
that same ellipsoid, so it can differ slightly from a frame kernel built on another spheroid (DSS-13: 9.5e-7° in
latitude between the `pck00011` ellipsoid and the WGS84 spheroid of `earth_topo_201023.tf`, 2.1e-9 rad of the axes). A
site from the kernels has the kernel frame of its id ([Reads in the site's frame](#reads-in-the-sites-frame), #690).

`StateVector.ToPlanetodetic()` is `ToPlanetocentric()` then `ToPlanetodetic(body)`, bit for bit, the planetocentric
step that of CSPICE `reclat_c` ([#777](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/777)):
the latitude atan2(z, √(x² + y²)) in `reclat_c`'s arithmetic (the components divided by the largest), the longitude
0 on the polar axis whatever the signs of the zeros of x and y, (0, 0, 0) at the centre of the body. The geodetic
coordinates are then those of `recgeo_c`: (0, π/2, −b) at the centre, the longitude 0 on the axis and −π on the branch
cut (y = −0, x < 0); within 4.4e-16 rad of `recgeo_c` in latitude on the Earth points of `tools/geodetic_reference`, and
within 2.2e-16 rad of the exact latitude near the poles (`tools/geodetic_reference/reclat_recgeo_edges.c`). The
sub-observer points of `CelestialItem` and `Site` and the coordinates of a site from the kernels take the same
planetocentric step. Before #777 its latitude was asin(z / r): up to 1.8e-8 rad off within about 1.8e-8 rad of the
polar axis, where z / r rounds to 1 (at most 11.6 cm at the surface of the Earth, 0.77 m at GEO, 7.1 m at the distance
of the Moon), NaN at the centre of the body, and the longitude ±π on the axis with a negative-zero x.

### The datum of the coordinates

Geodetic coordinates mean a point only on the ellipsoid they are defined on, their datum
([#995](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/995), design PR
[#1002](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/pull/1002), decided by S. Guillet,
2026-12-17). The shape of a body is its radii (`EquatorialRadius`, `PolarRadius`, `Flattening`, the ellipsoid of the
searches, of the occultations and of the altitude of an atmosphere); the datum of its geodetic coordinates is a
`ReferenceEllipsoid`:

| Member | Description |
|--------|-------------|
| `ReferenceEllipsoid.Wgs84` | a = 6378137 m, 1/f = 298.257223563: GPS coordinates, the DSN topocentric frames |
| `ReferenceEllipsoid.Grs80` | a = 6378137 m, 1/f = 298.257222101: ITRF coordinates, maps, station catalogues; 1.2e-4 m from WGS84 at most |
| `ReferenceEllipsoid.Of(body)` | The shape of the body, its equatorial radius and flattening; a body without radii `ArgumentException` (`body`) |
| `ReferenceEllipsoid(name, equatorialRadius, flattening)`, `FromInverseFlattening(name, equatorialRadius, inverseFlattening)` | Another datum; a radius not finite and above 0, a flattening not finite and below 1 `ArgumentOutOfRangeException` |
| `ToCartesianCoordinates(Planetodetic)` | The body-fixed position on this ellipsoid (`georec_c`); coordinates of another datum `ArgumentException`, a latitude outside [−π/2, π/2] or a value not finite `ArgumentOutOfRangeException` (`coordinates`), any finite longitude accepted |
| `ToPlanetodetic(Vector3)` | The geodetic coordinates of a body-fixed position on this ellipsoid (`recgeo_c`), carrying it |
| `CelestialBody.GeodeticDatum` | The datum a null datum resolves to: `ReferenceEllipsoid.Wgs84` for the Earth (NAIF id 399), `ReferenceEllipsoid.Of(body)` for every other body (decided by S. Guillet, 2026-12-17) |
| `Planetodetic.ToDatum(datum)` | The same point on another datum; coordinates without a datum `InvalidOperationException` |

One rule: coordinates the user gives carry their datum (`Planetodetic.Datum`), and a member that returns geodetic
coordinates takes `ReferenceEllipsoid datum = null` and gives the datum it computed on, never null
(`StateVector.ToPlanetodetic(datum)`, `Planetocentric.ToPlanetodetic(body, datum)`, `Site.Planetodetic`). Coordinates
without a datum are on the body's `GeodeticDatum`: WGS84 for the Earth, so that GPS coordinates need no datum, the body's
own shape for every other body, whose results stay bit for bit. The PCK ellipsoid of the Earth stays reachable as
`ReferenceEllipsoid.Of(earth)`, the shape of every search, occultation and atmosphere. Two
coordinates are equal when their values and their datums are; two datums when their radius and flattening are, the name
a label.

The ellipsoid of `pck00011.tpc` for the Earth (a = 6378136.6 m, 1/f = 298.257006) is the physical radius of the IERS
Conventions, right for its shape, and 0.400 m (equator) to 0.414 m (pole) inside WGS84 for one geodetic triplet, almost
all of it vertical (at most 1.4 cm horizontal), at every altitude (`tools/geodetic_reference/datum_ref.c`). A site built
from GPS coordinates therefore states WGS84: the 17 DSN stations built from the WGS84 coordinates of
`earth_topo_201023.tf` are within 2.85e-6 m of their positions in `earthstns_itrf93_201023.bsp`, 0.405 m on the PCK
ellipsoid. The frame of a site built from coordinates depends on their longitude and latitude alone, so it is the same
whatever their datum; a site from the kernels has the position of its SPK whatever the datum of its `Planetodetic`, whose
latitude moves by at most 2.24e-9 rad between two datums, and so does the geodetic normal its illumination searches take
(the day windows of DSS-13 move by up to 1.35e-4 s between the PCK ellipsoid and WGS84).

```csharp
// Inputs: earth (CelestialBody), state (StateVector about the Earth)
// A launch pad from its GPS coordinates
var pad = new Site(1, "PAD", earth,
    new Planetodetic(-80.6 * Constants.Deg2Rad, 28.6 * Constants.Deg2Rad, 3.0, ReferenceEllipsoid.Wgs84));
// The coordinates of a spacecraft as a GPS receiver gives them: WGS84, the Earth's geodetic datum
Planetodetic gps = state.ToPlanetodetic();
// On the PCK ellipsoid of the Earth, its shape
Planetodetic onShape = state.ToPlanetodetic(ReferenceEllipsoid.Of(earth));
// The same point, about 0.4 m higher above the PCK ellipsoid than above WGS84
Planetodetic converted = gps.ToDatum(ReferenceEllipsoid.Of(earth));
```

A geodetic coordinate search (`FindCoordinateWindows` with `CoordinateSystem.Geodetic`) takes its datum from
`WindowSearchOptions.Datum`, null for the observer body's `GeodeticDatum` (WGS84 for the Earth): CSPICE's `gfposc_c`
runs on the datum of the shape of the observer body in its own frame (`ReferenceEllipsoid.Of(earth)` for the Earth's
search of before), the library's search on any other, the default about the Earth included (within 5e-7 s of
`gfposc_c` given that datum in the pool, `tools/geodetic_reference/datum_test_ref.c`, measured on Linux; the crossings of
the Moon's altitude above the Earth move by 10.5 ms between the PCK ellipsoid and WGS84). Every other search refuses a datum with
`ArgumentException` (`options`). `AtmosphericContext.FromPlanetodetic(planetodetic, epoch, body)` puts coordinates of
any datum on the shape of the body, above which an atmosphere's altitude is measured, and the overload without a body
refuses coordinates that carry a datum. The native layer converts on the radii of a body: the raw
`SpiceApi.FindWindowsOnIlluminationConstraint` puts a site of another datum on them first, the same point within
2.4e-8 m. The CLI takes `--datum body|shape|wgs84|grs80` (`shape` the radii of the body) for `sub-point --as planetodetic` and the `--site` of
`find-windows-from-illumination-constraint`.

### Horizontal

| Property | Description |
|----------|-------------|
| `Azimuth` | Azimuth from north (rad) |
| `Elevation` | Elevation above horizon (rad) |
| `Range` | Distance to target (m) |
| `RangeRate` | Rate of the range (m/s), positive when the target recedes, from the velocity `GetHorizontalCoordinates` reads ([#997](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/997)); NaN when not given |

`Horizontal(azimuth, elevation, range, rangeRate, epoch)` takes the range rate, `Horizontal(azimuth, elevation, range,
epoch)` gives it NaN, and each deconstructs in its order. `default(Horizontal)` and an object initializer without a
constructor call give a range rate of 0, as any field of a struct. The range rate takes part in the equality and in
`ToString`, so the coordinates `GetHorizontalCoordinates` reads differ from a `Horizontal` built from their other four
values (before #997, equal); a `with` expression keeps the range rate it does not set.

### Equatorial

| Property | Description |
|----------|-------------|
| `RightAscension` | RA (rad) |
| `Declination` | Dec (rad) |
| `Distance` | Distance from observer (m) |

| Factory | Description |
|---------|-------------|
| `FromRightAscensionDeclination(double, double, Time)` | The coordinates of a right ascension and a declination (rad), in the order of the name, without a distance (NaN) (11.0.0, R20 of #668: they replace the constructor `Equatorial(declination, rightAscension, epoch)`, whose order a swap compiled) |
| `FromRightAscensionDeclination(double, double, double, Time)` | The same with a distance (m), replacing `Equatorial(declination, rightAscension, distance, epoch)` |

`ToEquatorial()` gives the right ascension and declination in ICRF, whatever the frame of the state (#680). The
coordinate searches of `CoordinateSystem.RaDec` take them in their search frame instead, as CSPICE `gfposc`: the
declination in the site's frame is the elevation.

## See Also

- [Geometry & Visibility](../tutorials/geometry-and-visibility.md)
