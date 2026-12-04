# Design of #830: the threshold search across a UTC leap second

Design track of #850. Design first (CLAUDE.md): this draft holds the probes (`tools/leap_second_threshold_probe`) and
the failing test (`GeometryFinderLeapSecondTests`), no implementation. One adversarial review, folded in (its findings
listed at the end).

## The defect, measured

`GeometryFinder` is the library's distance, coordinate, horizontal and illumination search
(`FindDistanceWindows`, `FindCoordinateWindows`, `Site.FindHorizontalWindows`, `Site.FindIlluminationWindows`,
`FindDayWindows`, `Launch`'s day windows) and the static `GeometryFinder.FindWindows`. Its `Search`
(`GeometryFinder.cs:600-647`) works in offsets from the start: the length is the difference of the `DateTime` labels
in the start's scale (the end converted to it), an epoch is `_start.AddTicks(offset)`, and it solves in that offset
space. On a UTC window the leap second has no offset: the quantity jumps by one second of motion at 00:00:00, and no
instant of the leap second is ever evaluated.

**Probe** (`dotnet run -c Release -- labels|extremes|uniform-cost|tirs`, no kernel). Main on 2016-12-31T23:00Z to
2017-01-01T01:00Z across 23:59:60, steps of 60, 10 and 1 s. The quantities are closed forms of the elapsed seconds
(through TAI) from an instant t0: t − t0 for the crossings, ((t − t0)/τ)² for the extremes. The exact answer is t0, the
error `found − t0`. Control: the same search over the window in TDB, error 0 on every row. The error goes through the
same TAI ticks as the quantity, so it cannot show a label one tick off; the scales of the labels are listed apart.

| Case (main, UTC window) | Error of the window end | Lost |
|---|---|---|
| Crossing (`GreaterThan`, `Equal`, `bool`) at t0 inside the leap second, 60 s and 10 s steps | labelled at the jump (00:00:00Z or the tick before): −0.25 s at 23:59:60.25, **+0.5 s** at 60.5 (`bool`: −0.5 s), +0.001 s at 60.999; bound 1 s | 0 |
| `Equal` crossing inside the leap second, 1 s step | none found | **5 of 5** (`IsJump` takes the jump for a branch cut) |
| `LocalMin` within −7.25 to +8.25 s of the leap second, 60 s step | moved up to **0.5 s**, 12 ms at 8.25 s | 0 |
| `LocalMin` at 10 s / 1 s steps | moved up to 0.5 s within −1 to +2 s / 0 to 1 s | 4 of 481 each |
| A window ending at 2017-01-01T00:00Z (a UTC day), t0 at 23:59:60.5 | +0.5 s | 0 |
| A UTC start, an end at 23:59:60.9 given in TDB (main's length from its UTC label 23:59:59.9) | +0.4 s | 0 |
| A window from 2015-06-30 to 2017-01-01 (two leap seconds), t0 in either | +0.5 s each | 0 |
| Crossings and extremes farther than about step/8 from a leap second | ≤ 2e-7 s (tick of the UTC label) | 0 |

An extreme within about step/8 is moved because the five-point rate (±2·step/16) spans the jump. With a LEO's 7.5 km/s,
0.5 s is 3.75 km along track; for a real geometry the jump is one second of its motion, as for the closed forms. So
#830 ("verified by reading the code, not probed") is measured and wider than stated: crossings are lost and extremes
moved, not only mislabelled.

## The shared rule: IC-8 and LS1

IC-8 of R15 of #668 (lot L6, decided by S. Guillet, 2026-11-19; `WindowSearchSettings.InScaleOf`, the "Labels"
remarks of `WindowSearches`): an end at a bound of the search window is that bound; every other end the same instant
in the scale of the start; an instant that no label of that scale holds (inside a UTC leap second: a `Time` holds no
second 60, and `ConvertTo(UTC)` gives the second before, another instant) keeps its **TDB** label.

The parallel design of #616 (CCSDS dates in a leap second) states the library's rule for such an instant, which this
design cites as is:

> LS1: no UTC label (a UTC `Time` or a UTC `DateTime`) holds an instant inside a leap second. Such an instant is a
> `Time` in a uniform scale: the scale of its computation where the library computes it (TDB for the window searches,
> IC-8 of R15 of #668, and #830), TAI where it is read from a UTC text.

#830 is LS1's TDB clause, #616 its TAI clause (a UTC text is TAI less whole seconds, exact in TAI). Both use one internal
predicate, `TimeScaleConversions.IsInLeapSecond(in Time)`, the present test of `InScaleOf` (`t.ConvertTo(UTC) != t`),
added by whichever implementation merges first. Under Choice 1 B the search computes in TAI and still labels TDB, so
that every window search (CSPICE, occultation, field of view, this one) labels a leap-second end alike; TAI → TDB rounds
to the tick, at most 50 ns.

## Choice 1: the time argument of the search

| | A. TDB offsets for every window | **B. TAI offsets for a UTC start** | C. Keep the UTC calendar, relabel only |
|---|---|---|---|
| Inside a leap second | exact | exact (probe, every row and window above: error 0) | not fixed: nothing sampled inside, `Equal` lost, extremes moved |
| Every other search | moves: an ordinary UTC window ≤ 6e-7 s (probe `uniform-cost`: 0 to 5 of 16 threshold windows identical, extremes identical); TT, TAI and GPS likewise | **bit for bit** (below) | bit for bit |
| Epochs given to the quantity | TDB `Time`s on every non-TDB window | as on main, but inside a leap second (Choice 2) | as on main |
| Risk | goldens move; user quantities that read `t.DateTime` see TDB | the TIRS residual (below) | leaves the defect |

**Recommendation: B.** For a UTC start, the offsets are always TAI ticks from the start's TAI
(`TaiTicks(end) − TaiTicks(start)`), and `At` takes `start TAI + offset` labelled by IC-8; no test of whether the
window holds a leap second, so the end touching one, an end given in another scale inside one, and several leap seconds
need nothing apart. TDB, TT, TAI and GPS starts keep their code: their calendars are uniform.

Why B is bit for bit off the leap seconds: between two entries of the table UTC = TAI − whole seconds
(`TimeScaleConversions`), so a UTC window holding no leap second gets main's offsets to the tick, and `At` main's UTC
labels, by integer identity. UTC before 1972 is TAI − 9 s, uniform (confirmed by the review). The table has 28 entries:
the first, 1972-01-01, is modelled as a whole leap second (TAI − UTC from 9 s to 10 s; the real step was 0.1077758 s),
so a window across 1972-01-01 gets a TDB-labelled second of the library's own model.

## Choice 2: the epoch given to the quantity inside a leap second

- **(a) its IC-8 label, TDB.** The quantity sees the label a window end at that instant would carry; `At` gives both
  the epochs and the labels. Every `Time` is an instant whatever its scale (#512); TAI → TDB rounds to the tick (50 ns,
  below the 1 µs tolerance; inside the 2017 leap second every TAI tick's TDB label converts back to the same tick, 0 of
  1e7, measured by the review). The nodes of `Rate` are taken from the epochs evaluated, as its comment says.
- **(b) TAI.** Exact to the tick, but a scale the windows never carry.

**Recommendation: (a).** A user quantity of `GeometryFinder.FindWindows` on a UTC window across a leap second is now
called with TDB `Time`s inside it (never called there on main), and after it the samples are start + k·step in elapsed
seconds, one second off the UTC minute marks. Both are stated in the remarks and the release notes. The samples are
internal; `Window.Sample`, the grid of the window reads, keeps its UTC calendar steps (decision 9 of #668, #829).

## The residual: frames that take UT1 from the UTC label

`TirsFrame` and `TemeFrame` read UT1 from `date.ConvertTo(TimeScale.UTC)` (`TirsFrame.cs:69`, `TemeFrame.cs:77`),
with `GetDeltaUT1` at that UTC. Inside a leap second the UTC label is the second before, so their Earth rotation angle
steps back one second of rotation (7.29e-5 rad, measured; 465 m at the equator) at the start of the leap second and is
continuous at its end. Main never evaluates there; A and B do. Measured (probe `tirs`): a `GreaterThan` on the TIRS
longitude of the ICRF x axis whose crossing lies 0.5 s before the leap second ends at 23:59:59.5 on main and at its
repeat 23:59:60.5 under B, 1 s later; crossings 2 s from the leap second are identical. This affects only a coordinate
search in TIRS or TEME (sites and `ITRF93` read SPICE's PCK, continuous in ET) over a UTC window across a leap second,
within a second of it, under the UT1 = UTC model, which is itself 0.9 s from UT1. Not fixed here (D10): its cause is the
frames, listed below.

## What moves

- Only the searches through `GeometryFinder` over a **UTC search window that holds a leap second** (28 entries, 1972 to
  2016: historical analyses). In those windows: an end inside the leap second goes to its instant with a TDB label
  (main: up to 1 s off, 0.5 s measured); an extreme within about step/8 of a leap second goes to its instant (main: up to
  0.5 s); an `Equal` crossing or an extreme main lost is found; the other ends move within the search's resolution of the
  class remarks (1 µs for a crossing, `localmin`'s 2√ε·h + 2τ/3 for an extreme hidden between samples: 2.5 µs at 1 min,
  41 µs at 22.5 min), their samples shifted by the leap second, so a window or gap narrower than that may appear or
  vanish, as at any change of grid; the TIRS/TEME residual above.
- Every other search bit for bit. No existing test runs `GeometryFinder` across a leap second (dates of 1972 to 2016
  searched; `ObserverWindowLabelTests.Relabel_…` tests `InScaleOf` alone; the CLI runs CSPICE's searches only), so no
  golden moves.
- Operationally significant (up to 1 s, lost events), hence this design. A fix: a **patch** (D1). **No public API is
  added or changed**; the contract of the `quantity` callback changes as in Choice 2, which the docs state.

## Tests and references of the implementation

- `GeometryFinderLeapSecondTests` (in this draft, 24 of its 28 rows fail on main): crossings at 23:59:60.0 to 60.999
  (`GreaterThan`, `Equal`, 60, 10, 1 s), `LessThan`, `GreaterThanOrEqual` (bisection), `NotEqual`, `LocalMax`,
  `AbsoluteMin` with an `AdjustValue`, a `bool`, extremes from −7.25 to +8.25 s, the window ending at the leap second,
  a TDB end inside it, two leap seconds, the whole window (`Length` 7201 s) and the TDB workaround. Reference: the closed
  form. Tolerance: the search's 1 µs plus half a tick (on the TDB control and option B emulated the probe measures 0 to
  3e-7 s). The scale is judged on the instant found: TDB exactly where it lies inside a leap second.
- A kernel test of the managed path: `FindDistanceWindows` of two natural bodies over a UTC window across 2016-12-31,
  the threshold the distance at t0 = 23:59:60.5, so t0 is the exact reference (the crossing of a monotone distance);
  the tolerance set from the three platforms' CI logs. `gfdist_c` (raw `SpiceApi.FindWindowsOnDistanceConstraint`, ET)
  on the same window as a cross-check only, since it converges to the same 1 µs. A `FindDayWindows` crossing in the leap
  second likewise against the same search in TDB.
- A TIRS row recording the residual (a crossing 0.5 s before the leap second at its repeat, one 2 s away unchanged).
- Bit for bit off the leap seconds: `GeometryFinderTests`, `ObserverWindowSearchTests`, `ObserverWindowLabelTests`,
  `SiteTests` and the launch-window tests unchanged, their label assertions to the tick (`LabelAssert`).
- No change of the dynamics: `long-validation.yml` not concerned.

## Documentation and CLAUDE.md

- `GeometryFinder` remarks ("Samples", and a "Labels" paragraph) and the `window` and `quantity` parameters of both
  `FindWindows`: offsets in the elapsed seconds of the start's scale, TAI's for UTC; epochs evaluated and ends returned
  labelled by IC-8 (LS1); the quantity called with TDB `Time`s inside a leap second; samples after a leap second off the
  UTC minute marks.
- `docs/reference/time-and-windows.md:275`, "The Windows of a Search": the #830 sentence and its workaround replaced by
  the rule and the TIRS/TEME residual.
- `docs/contributing/versioning.md`, Unreleased, **Fixed**: what moves, with the figures above and the callback's
  change; the 11.0.0 "Known limitations" entry (`:10610`) left as history.
- Root `CLAUDE.md`, the `IO.Astrodynamics.GeometryFinder` line: "sampling and solving in the calendar of the start's
  scale (a crossing during a UTC leap second labelled up to 1 s off, #830)" becomes "sampling and solving on the elapsed
  seconds of the start's scale, TAI's for a UTC start, each epoch it evaluates and each end it returns labelled by IC-8
  (LS1: TDB inside a UTC leap second; #830)".
- Website: if its pages state the limitation, both languages on a PR of the website repository.

## Found outside the scope, not filed (D7)

Each needs a UTC window across a historical leap second and an event within a second of it; none is serious, so none is
filed and none is added to the plan. Listed for the orchestrator.
- `TirsFrame`/`TemeFrame` take UT1 from the UTC label, so at an instant inside a leap second their rotation is one second
  of Earth rotation back (with an EOP provider too: `GetDeltaUT1` at the repeated label); UT1 = TAI + (ΔUT1 − ΔAT) would
  be continuous.
- `ConjunctionAssessment.InWindowScale` (#683) converts a dense TCA to the window's scale: a TCA inside a UTC leap
  second becomes the second before, an instant 1 s early (about 10 km at 10 km/s; read in the code, not measured).
- `Launch` steps its search in the start's calendar (`Launch.cs:71`, `:138`): its steps after a UTC leap second fall one
  elapsed second off (read in the code, not measured).

## The review

One adversarial review of the design, given the design and the code, not these conclusions. Its ten findings, folded
in:
1. Blocking: the leap-second gate was undefined and its natural form missed an end at the leap second and a TDB end
   inside it → B without a gate, TAI offsets for every UTC start, and three test rows.
2. Blocking: the probe emulated A, not B → B emulated (exact on every row).
3. The TIRS/TEME step inside a leap second → measured, the residual section.
4. The conjunction TCA and `Launch` share the defect class → listed above, not filed (D7).
5. "Within 1 µs" overstated for extremes → the search's resolution.
6. A `gfdist_c` reference resolves no better than the search → t0 the reference, `gfdist_c` a cross-check.
7. Missing relations and windows in the test → added.
8. The callback's contract change → stated in the remarks and release notes.
9. `Rate`'s nodes inside a leap second → taken from the epochs evaluated.
10. 28 entries, not 27; 1972-01-01 modelled as a whole second → stated.
