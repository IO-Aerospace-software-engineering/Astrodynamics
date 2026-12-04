# Design of #830: the threshold search across a UTC leap second

Design track of #850. Design first (CLAUDE.md): this draft holds the probes and the failing test; it holds no
implementation.

## The defect, measured

`GeometryFinder` is the library's distance, coordinate, horizontal and illumination search, and the static
`GeometryFinder.FindWindows`. Its `Search` (`GeometryFinder.cs:600-647`) works in offsets from the start of the
search window:
- it takes the length as the difference of the `DateTime` labels in the start's scale;
- it places each epoch at `_start.AddTicks(offset)`;
- it solves in that offset space.

On a UTC window across a leap second, the leap second has no offset. The quantity jumps by one second of motion at the
offset of 00:00:00, and the search never evaluates an instant inside the leap second.

**Probe.** `tools/leap_second_threshold_probe` reads no kernel. It runs main on 2016-12-31T23:00Z to
2017-01-01T01:00Z, across 23:59:60, at steps of 60 s, 10 s and 1 s. The quantities are closed forms of the elapsed
seconds through TAI from an instant t0: (t − t0) for the crossings, ((t − t0)/τ)² for the extremes. So the exact
answer is t0. The error is `found − t0`, through TAI. The control is the same search over the window in TDB.

| Case (main, UTC window) | Error of the window end | Lost |
|---|---|---|
| Crossing (`GreaterThan`, `Equal`) at t0 inside the leap second, 60 s and 10 s steps | labelled at the jump (00:00:00Z or the tick before): −0.25 s at 23:59:60.25, **+0.5 s** at 60.5, +0.001 s at 60.999; bound 1 s | 0 |
| `Equal` crossing inside the leap second, 1 s step | (none found) | **5 of 5**: the jump is taken for a branch cut (`IsJump`) |
| `bool` quantity true from 23:59:60.5, 60 s step | 23:59:59.9999996Z, −0.5 s | 0 |
| `LocalMin` at t0 within ±7.25 to 8.25 s of the leap second, 60 s step | moved up to **0.5 s**; 12 ms at 8.25 s | 0 |
| `LocalMin`, 10 s step / 1 s step | moved up to 0.5 s within −1 to +2 s / 0 to 1 s of it | 4 of 481 at each step |
| Crossings and extremes farther than about step/8 from the leap second | ≤ 2e-7 s (tick rounding of the UTC label) | 0 |
| The TDB window, every case (control) | 0 | 0 |

An extreme up to about step/8 from the leap second is moved: the five-point rate of the extremes, ±2·step/16, spans
the jump. A step of 60 s reaches about ±7.5 s. With a LEO's 7.5 km/s, 0.5 s is 3.75 km along track. The probe's
quantities are closed forms, so the jump is the same for a real geometry: one second of its motion. This answers
#830's "not probed" and widens it: on main, crossings are lost and extremes are moved, not only mislabelled.

Only `GeometryFinder` works in calendar offsets (`grep`: no other search does). The CSPICE searches work in ET.
The occultation and field-of-view searches (`OccultationFinder`, `OccultationSearch`) work in TDB. All of them then
relabel by `WindowSearchSettings.InScaleOf`.

## The shared rule: IC-8

IC-8 of R15 of #668 (lot L6, decided by S. Guillet, 2026-11-19; `WindowSearchSettings.InScaleOf`, the "Labels"
remarks of `WindowSearches`):
- an end at a bound of the search window is that bound;
- every other end is the same instant in the scale of the start;
- an instant that no label of that scale holds keeps its **TDB** label. That is an instant inside a UTC leap second:
  a `Time` holds no second 60, and `ConvertTo(UTC)` of such an instant gives the second before, another instant.

This design applies IC-8, unchanged, to the last search that does not follow it. It adds no rule.

**One rule with #616.** The parallel design of #616 (CCSDS dates in a leap second, branch
`claude/design-616-ccsds-leap-second`) states the rule of the library for a leap-second instant. This design cites it
as is:

> LS1: no UTC label (a UTC `Time` or a UTC `DateTime`) holds an instant inside a leap second. Such an instant is a
> `Time` in a uniform scale: the scale of its computation where the library computes it (TDB for the window searches,
> IC-8 of R15 of #668, and #830), TAI where it is read from a UTC text.

How #830 applies LS1:
- #830 is the TDB clause: the window searches label TDB.
- #616 is the TAI clause: a text is UTC plus whole seconds, exact in TAI.
- Both designs test a leap-second instant with one internal predicate, `TimeScaleConversions.IsInLeapSecond(in Time)`.
  It is the present test of `InScaleOf`, `t.ConvertTo(UTC) != t`. Whichever implementation merges first adds it.

The two clauses differ in one place. Under Choice 1 B below, the search computes in TAI, but its labels stay TDB. That
keeps one label for every window search (CSPICE, occultation, field of view and this one), at a cost of at most 50 ns
of TAI → TDB tick rounding.

Whether TAI or TDB should be the one scale of a leap-second instant across the library is not reopened here. IC-8 is a
decision.

## Choice 1: the time argument of the search

| | A. TDB offsets for every window | B. Elapsed seconds of the start's scale, TAI's for UTC | C. Keep the UTC calendar, relabel the ends only |
|---|---|---|---|
| Inside the leap second | exact, TDB label | exact, IC-8 label (TDB) | not fixed: no sample lands inside it, `Equal` still lost, extremes still moved |
| Every other search | moves: a UTC window without a leap second ≤ 6e-7 s (probe `uniform-cost`: 0 to 5 of 16 windows identical for the thresholds, the extremes identical); TT, TAI and GPS windows the same order | **bit for bit**: TDB, TT, TAI and GPS calendars are already uniform and keep their code; a UTC window that holds no leap second keeps main's path | bit for bit |
| Epochs given to the quantity | TDB `Time`s on every non-TDB window | as on main, but inside the leap second (Choice 2) | as on main |
| Cost | none measurable | one check per search (does the window hold a leap second of the table?) | none |
| Risk | goldens and user quantities that read `t.DateTime` see TDB | the TAI arithmetic is exact in ticks (`TimeScaleConversions`: UTC = TAI − whole seconds) | leaves the defect |

**Recommendation: B.** The fix touches only the searches that are wrong. The TDB arithmetic of A buys nothing for TT,
TAI or GPS, whose calendars have no jump.

Implementation of B:
- In `Search`, when the start is UTC and the window holds an entry of `TimeScaleConversions.LeapSeconds`, the offsets
  are TAI ticks from the start's TAI. The length is the TAI ticks to the end, so it counts the leap second (7201 s for
  the probe's window, as `Window.Length` already does).
- `At(offset)` takes the TAI instant, labelled by IC-8 (Choice 2).
- Every other window keeps today's `AddTicks` on its calendar, the same code.

## Choice 2: the epoch given to the quantity inside the leap second

- **(a) its IC-8 label, TDB.** The quantity sees the label that a window end at that instant would carry. A `Time`
  is an instant whatever its scale (#512), so every library quantity (ephemeris reads, coordinates, incidence) reads
  the same state. TAI → TDB rounds to the tick: at most 50 ns, below the 1 µs tolerance.
- **(b) TAI.** The instant is exact to the tick, but the quantity sees a scale the windows never carry.

**Recommendation: (a)**, so that one function (`At`) gives both the epochs and the labels. On main a quantity is never
evaluated inside a leap second. A user quantity that reads only `t.DateTime` of a UTC window would now meet a TDB
`Time` there; the remarks will say so. After the leap second, the samples of such a window are start + k·step in
elapsed seconds, so their labels are one second off the UTC calendar (00:00:59 for 00:01:00). These samples are
internal, and the windows are what the search returns.

`Window.Sample`, the grid of the window reads, keeps its UTC calendar steps (decision 9 of #668, #829). It is a grid of
outputs, not a search, and this design does not touch it.

## What moves

- Only the searches through `GeometryFinder` (`FindDistanceWindows`, `FindCoordinateWindows`,
  `Site.FindHorizontalWindows`, `Site.FindIlluminationWindows`, `FindDayWindows`, `Launch`, the static
  `GeometryFinder.FindWindows`, both overloads) over a **UTC search window that holds a leap second**. The table holds
  27 leap seconds, 1972 to 2016, so this means historical analyses.
- In those windows:
  - an end inside the leap second goes to its instant with a TDB label, where main put it at the jump, up to 1 s off
    (0.5 s measured);
  - an extreme within about step/8 of the leap second goes to its instant, where main moved it up to 0.5 s;
  - an `Equal` crossing or an extreme inside or next to it that main lost is now found;
  - the other ends stay within the 1 µs tolerance of main, since their samples shift with the grid.
- Every other search is bit for bit. No existing test runs `GeometryFinder` across a leap second: `grep` of the test
  dates of 1972 to 2016; `ObserverWindowLabelTests.Relabel_…` tests `InScaleOf` alone. So no golden moves.
- Operationally significant (up to 1 s, lost events), hence this design. A fix: a **patch** (D1). **No public API is
  added or changed.**

## Tests and references of the implementation

- `GeometryFinderLeapSecondTests` (in this draft; 17 of its 20 rows fail on main): crossings at 23:59:60.0 to 60.999
  (`GreaterThan`, `Equal`, steps 60, 10, 1 s), a `bool`, extremes from −7.25 to +8.25 s, the whole window
  (`Length` 7201 s), and the TDB workaround. The reference is the closed form; the tolerance is the search's 1 µs plus
  half a tick. The scale is TDB exactly where the instant found lies inside the leap second.
- A kernel test against **CSPICE**: `FindDistanceWindows` of two natural bodies (the managed path) over a UTC window
  across 2016-12-31, the threshold the distance at 23:59:60.5. The reference is `gfdist_c` through the raw
  `SpiceApi.FindWindowsOnDistanceConstraint` on the same window (ET), the same instants within 1 µs, the end inside the
  leap second labelled TDB. A site illumination (`FindDayWindows`) crossing in the leap second likewise, against the
  same search in TDB.
- Bit for bit off the leap seconds: the existing `GeometryFinderTests`, `ObserverWindowSearchTests`,
  `ObserverWindowLabelTests`, `SiteTests` and launch-window tests pass unchanged. Tolerance-based tests are not taken
  as evidence: those suites hold label assertions to the tick (`LabelAssert`).
- No change of the dynamics, so `long-validation.yml` is not concerned.

## Documentation and CLAUDE.md

- `GeometryFinder` remarks ("Samples") and the `window` parameter of both `FindWindows`: the elapsed seconds of the
  start's scale, TAI's for a UTC window that holds a leap second. Epochs and ends are labelled by IC-8; the epochs
  given to the quantity are labelled the same way.
- `docs/reference/time-and-windows.md`, "The Windows of a Search": the sentence on `GeometryFinder` and #830 replaced
  by the rule; the workaround removed.
- `docs/reference/sites.md#window-searches`: unchanged (it points to that section).
- `docs/contributing/versioning.md`, Unreleased: **Fixed**, the windows that move, with the figures above. The 11.0.0
  "Known limitations" entry stays as history.
- Root `CLAUDE.md`, the `IO.Astrodynamics.GeometryFinder` line: "sampling and solving in the calendar of the start's
  scale (a crossing during a UTC leap second labelled up to 1 s off, #830)" becomes "sampling and solving on the
  elapsed seconds of the start's scale (TAI's for a UTC window that holds a leap second), each epoch it evaluates and
  each end it returns labelled by IC-8, the start's scale and TDB inside a UTC leap second (#830)".
- Website: check whether its pages state the limitation; if they do, update both languages on a PR of the website
  repository.

## Out of scope

Nothing found; no issue filed (D7). The draft's probes stay under `tools/leap_second_threshold_probe` as the record of
the measurement; the implementation may delete them, keeping the test.
