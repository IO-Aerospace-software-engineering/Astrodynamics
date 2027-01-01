# Conjunction Assessment

This tutorial walks through the full space situational awareness (SSA)
workflow: setting up spacecraft with covariance, analyzing conjunctions,
screening catalogs, evaluating avoidance maneuvers, and exporting
CCSDS-compliant Conjunction Data Messages.

## Setting up spacecraft with covariance

Collision probability needs a position and velocity covariance on the
protected (primary) and secondary objects. Covariance is attached to the
initial `StateVector` as a 6x6 matrix.

!!! note "Covariance at TCA"
    When the library propagates a participant in RK7(8) and its initial `StateVector` carries a covariance at the
    start of that propagation, `Analyze` and `AnalyzeAll` propagate the covariance to the time of closest approach (TCA):
    P = Φ P0 Φᵀ (+ process noise and consider parameters when configured), by replaying the variational equations
    along the steps of the propagation, without a second propagation. Otherwise (Velocity-Verlet, a spacecraft not
    propagated, TLE, SPICE), the initial covariance is **held fixed in RTN** up to TCA, its size not growing with time,
    and `EncounterQualityFlags.StaleCovarianceUsed` is raised beyond 60 s. `EncounterState.ProtectedCovariance` and
    `SecondaryCovariance` give the source of each covariance; see
    [Conjunction Assessment](../reference/conjunction-assessment.md#covariance-at-tca).

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
// Build a 6x6 covariance matrix (diagonal for simplicity)
var protectedCov = Matrix.Diagonal(
    25.0, 25.0, 25.0,    // sigma_x^2, sigma_y^2, sigma_z^2 (m^2)
    0.01, 0.01, 0.01);   // sigma_vx^2, sigma_vy^2, sigma_vz^2 (m^2/s^2)

var protectedState = new StateVector(
    new Vector3(6800000.0, 0.0, 0.0),
    new Vector3(0.0, 7656.2204182967143, 0.0),
    earth, epoch, protectedCov);

var protectedSpacecraft = new Spacecraft(
    -1001, "Protected", 120.0, protectedState,
    150.0, new Clock("Protected_CLK", 256),
    hardBodyRadius: 8.0);
```

The `hardBodyRadius` parameter sets the physical keep-out sphere around the
object and is used in miss-distance calculations and collision probability.

Set up the secondary object the same way:

```csharp
// Inputs: earth (CelestialBody), epoch (Time)
var secondaryCov = Matrix.Diagonal(50.0, 50.0, 50.0, 0.02, 0.02, 0.02);

var secondaryState = new StateVector(
    new Vector3(6800500.0, 100.0, 50.0),
    new Vector3(-50.0, 7656.0, 10.0),
    earth, epoch, secondaryCov);

var secondarySpacecraft = new Spacecraft(
    -2001, "Secondary", 80.0, secondaryState,
    100.0, new Clock("Secondary_CLK", 256),
    hardBodyRadius: 3.0);
```

The analysis adds the two radii: the combined hard-body radius of this pair is 8 m + 3 m = 11 m
(`CollisionRisk.CombinedHardBodyRadiusMeters`). The radius of the secondary is its own `HardBodyRadius`; the option
`SecondaryHardBodyRadiusMeters` gives one only to a secondary that has none (a radius of 0, or an object that is not a
spacecraft, 5 m when it is null too), and a value that differs from the secondary's own radius throws
([#683](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/683); before 11.0.0 the option,
5 m by default, replaced it, 13 m for this pair).

## Basic conjunction analysis

The simplest analysis evaluates a single protected-vs-secondary pair over a
time window. `ConjunctionAssessment.Analyze` samples both objects'
ephemerides and returns the closest-approach encounter. For a spacecraft that
has not been propagated, its ephemeris is the initial orbit extrapolated on a
Keplerian orbit (SGP4 for a TLE); propagate it first, or use the
`PropagationSolution` overloads, for a high-fidelity trajectory.

```csharp
// Inputs: protectedSpacecraft and secondarySpacecraft (Spacecraft), epoch (Time)
var encounter = ConjunctionAssessment.Analyze(
    protectedSpacecraft,
    secondarySpacecraft,
    new Window(epoch, epoch.AddMinutes(10.0)));

Console.WriteLine($"TCA:            {encounter.EncounterState.Epoch}");
Console.WriteLine($"Miss distance:  {encounter.EncounterState.MissDistanceMeters:F1} m");
Console.WriteLine($"Probability:    {encounter.CollisionRisk.ProbabilityOfCollision:E3}");
Console.WriteLine($"Relative speed: {encounter.EncounterState.RelativeState.RelativeVelocityInertial.Magnitude():F1} m/s");
```

The calls take the protected `Spacecraft` itself (a `ProtectedSpacecraftProfile` with its `ManeuverConstraints`
before 11.0.0): the avoidance grid of `AvoidanceSearchOptions` is the constraint of an avoidance study.

## Analyzing all encounters

When objects have multiple close approaches in the window, use `AnalyzeAll`
to return every encounter rather than just the closest:

```csharp
// Inputs: protectedSpacecraft and secondarySpacecraft (Spacecraft), epoch (Time)
var allEncounters = ConjunctionAssessment.AnalyzeAll(
    protectedSpacecraft,
    secondarySpacecraft,
    new Window(epoch, epoch.AddHours(24.0)));

foreach (var enc in allEncounters)
{
    Console.WriteLine($"TCA: {enc.EncounterState.Epoch}, Miss: {enc.EncounterState.MissDistanceMeters:F1} m, " +
                      $"Pc: {enc.CollisionRisk.ProbabilityOfCollision:E3}");
}
```

## Ranked screening

For operational SSA, you typically screen one protected asset against many
secondary objects. `Screen` evaluates all pairs, filters by miss distance
(`ScreeningOptions.MaxMissDistanceMeters`), and returns a ranked list.

```csharp
// Inputs: protectedSpacecraft, secondary1, secondary2 and secondary3 (Spacecraft), window (Window)
var encounters = ConjunctionAssessment.Screen(
    protectedSpacecraft,
    new ILocalizable[] { secondary1, secondary2, secondary3 },
    window,
    new ScreeningOptions
    {
        MaxMissDistanceMeters = 10000.0,
        MaxResults = 20
    });

foreach (var enc in encounters)
{
    Console.WriteLine($"{enc.SecondaryObject.Name}: " +
                      $"Miss={enc.EncounterState.MissDistanceMeters:F1} m, " +
                      $"Pc={enc.CollisionRisk.ProbabilityOfCollision:E3}");
}
```

`ScreeningOptions` supports filtering by:

| Property | Description |
|----------|-------------|
| `MaxMissDistanceMeters` | Upper bound on miss distance |
| `MaxResults` | Maximum number of encounters to return |

Results are ranked by collision probability (highest first), then by miss
distance.

## Reusing propagated trajectories

If you have already propagated both trajectories, pass the
`PropagationSolution` objects to reuse their dense output instead of
sampling the participants' ephemerides:

```csharp
// Inputs: step (TimeSpan), protectedSpacecraft and secondarySpacecraft (Spacecraft), window (Window),
//   perturbingBodies (CelestialItem[])
var options = new PropagationOptions { ThirdBodies = perturbingBodies };
var protectedTrajectory = protectedSpacecraft.Propagate(window, options);
var secondaryTrajectory = secondarySpacecraft.Propagate(window, options);

var encounter = ConjunctionAssessment.Analyze(
    protectedSpacecraft, protectedTrajectory,
    secondarySpacecraft, secondaryTrajectory,
    window);
```

The analysis caches nothing: each call samples the trajectories it is
given.

### With the propagated covariance

Propagate the participants with RK7(8) and give their initial state vectors a
covariance at the start of the propagation: the analysis then uses the
covariance propagated to TCA (on by default). A run that already propagated the
covariance, as the default of `PropagationOptions` does for such a state, is
read as it is; a run without it is replayed by the analysis with the options
of the analysis, its process noise and consider parameters included:

```csharp
// Inputs: window (Window), perturbingBodies (CelestialItem[]), step (TimeSpan), protectedSpacecraft and
//   secondarySpacecraft (Spacecraft)
var options = new PropagationOptions
{
    Integrator = new RK78IntegratorOptions { AbsoluteTolerance = 1e-11, RelativeTolerance = 1e-11 },
    ThirdBodies = perturbingBodies,
    AtmosphericDrag = true,
    SolarRadiationPressure = true,
    // None: the analysis replays the covariance along these runs with its own options, below (Auto, the default, would
    // propagate it here without process noise, and the analysis would read that covariance as it is)
    CovariancePropagation = CovariancePropagationOptions.None
};
protectedSpacecraft.Propagate(window, options);
secondarySpacecraft.Propagate(window, options);

var encounter = ConjunctionAssessment.Analyze(
    protectedSpacecraft, secondarySpacecraft, window,
    new ConjunctionAnalysisOptions
    {
        // The default is the covariance without process noise: add the noise and the consider parameters you trust
        CovariancePropagation = new CovariancePropagationOptions
        {
            Mode = CovariancePropagationMode.Covariance,
            ProcessNoise = new RtnProcessNoise(1e-12, 1e-11, 1e-12),
            ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.2)
        },

        // Off by default: twelve propagations of the state transition matrix per participant
        ComputeNonlinearityIndex = true
    });

var source = encounter.EncounterState.ProtectedCovariance;
Console.WriteLine($"{source.Source}, process noise {source.ProcessNoiseApplied}, ν {source.NonlinearityIndex:E2}");
```

`CovariancePropagation = CovariancePropagationOptions.None` restores the covariance held in RTN (a null value, which
held it before 11.0.0, throws since).

## Avoidance trade study

Once a conjunction is identified, `EvaluateAvoidance` generates a matrix of
avoidance options by varying lead time and delta-v magnitude. Each option
shows the miss distance and collision probability of the riskiest approach
left after the maneuver, which can be another than the one to avoid
(`MitigatedEncounter`).

```csharp
// Inputs: encounter (EncounterCase)
var options = ConjunctionAssessment.EvaluateAvoidance(
    encounter,
    new AvoidanceSearchOptions
    {
        LeadTimes = new[]
        {
            TimeSpan.FromHours(1),
            TimeSpan.FromHours(3),
            TimeSpan.FromHours(6)
        },
        DeltaVMagnitudesMetersPerSecond = new[] { 0.05, 0.10, 0.25 }
    }).Options;

foreach (var opt in options)
{
    var after = opt.PostManeuverEncounter;
    Console.WriteLine($"Burn at {opt.BurnEpoch}, " +
                      $"DV={opt.DeltaVInertial.Magnitude():F3} m/s => " +
                      $"Miss={after.EncounterState.MissDistanceMeters:F0} m, " +
                      $"Pc={after.CollisionRisk.ProbabilityOfCollision:E3}");
}
```

The trade study helps operators select the minimum delta-v that achieves an
acceptable miss distance within operational lead-time constraints. A lead time
whose burn would fall before the start of the window the encounter was analyzed
over gives no option: `EvaluateAvoidance(...).Skipped` lists it with its reason.

## CDM export and validation

Export any encounter as a CCSDS Conjunction Data Message (CDM) for sharing
with conjunction assessment providers or archival.

### Exporting a CDM

```csharp
// Inputs: encounter (EncounterCase)
var cdm = encounter.ToCdm(new CdmExportOptions
{
    Originator = "MyOpsCenter",
    MessageId = "CDM-001"
});

// Write to XML file
cdm.Save("encounter.cdm.xml");
```

### Validating a CDM

`Cdm.Load` validates a CDM file against the CCSDS schema and its content (`CcsdsReadOptions`):

```csharp
// Load checks the NDM/XML schema and the content, and throws CdmValidationException with the issues
try
{
    var read = Cdm.Load("encounter.cdm.xml");
    Console.WriteLine($"CDM {read.Header.MessageId} is valid.");
}
catch (CdmValidationException e)
{
    foreach (var error in e.ValidationResult.Errors)
        Console.WriteLine($"Validation error: {error.Message}");
}
```

### CDM fields

The exported CDM includes:

- **Header**: message ID, creation date, originator
- **Relative metadata**: TCA, miss distance, reference frame
- **Object 1 / Object 2**: state vectors, covariance (RTN frame), physical
  properties (mass, area, drag/SRP coefficients)
- **Collision probability**: the Pc of the encounter, with a comment that
  says what it is: the expected number of collisions over the approach. Export
  requires a covariance for both participants, so the maximum Pc with one
  covariance is never exported (an encounter flagged
  `SingleCovarianceMaximumPcUsed` is refused);
  `CdmExportOptions.CollisionProbabilityMethod` writes a method name, none by
  default
- **Propagated covariance**: for a participant whose covariance was
  propagated to TCA, `COVARIANCE_METHOD` `CALCULATED`, the force model of its
  propagation (`GRAVITY_MODEL`, `ATMOSPHERIC_MODEL`, `N_BODY_PERTURBATIONS`,
  `SOLAR_RAD_PRESSURE`), the `CDRG_*` and `CSRP_*` rows when Cd or Cr are
  consider parameters, and comments giving the source of the covariance and
  the process noise applied; see [CDM](../reference/cdm.md) and the
  [Covariance Propagation tutorial](covariance-propagation.md#the-cdm)
- **Covariance age**: when a participant's covariance comes from its initial
  state, a comment gives its age at TCA. An encounter flagged
  `StaleCovarianceUsed` is refused unless `CdmExportOptions.AllowStaleCovariance`
  is set

## Best practices and quality flags

### Covariance quality

The accuracy of collision probability depends heavily on covariance quality.
Watch for these indicators:

- **Covariance realism**: A diagonal covariance ignores the correlations
  between axes. Depending on the geometry, that can raise or lower the
  probability, so neither direction is a safe bound. Use full 6x6 matrices
  from orbit determination when available.
- **Covariance source and age**: the covariance of a participant propagated in
  RK7(8) is propagated to TCA; the others keep their initial covariance held
  fixed in RTN, whose size does not grow with time. Check
  `EncounterState.ProtectedCovariance.Source` and `SecondaryCovariance.Source`,
  and the ages, and prefer covariances from a recent orbit determination.
- **Process noise**: a propagated covariance without process noise
  (`ProcessNoiseApplied` false, the default) is the linear propagation of the
  initial covariance only, often optimistic.
- **Non-linearity**: `NonlinearCovariancePropagation` warns that the
  propagated covariance has left the domain where the probability was
  measured to agree with a Monte Carlo.
- **Comparing with another service**: most services give a 2D probability. On a
  slow encounter (`LowRelativeVelocityEncounter`), or when an uncertainty of
  kilometres bends with the orbit, it can be far below the real one: see
  [The probability of collision](../reference/conjunction-assessment.md#the-probability-of-collision).
- **Hard-body radius**: Setting this too large inflates probability
  artificially. Use realistic physical dimensions.

### Screening thresholds

- Start with a generous miss-distance threshold (e.g., 10 km) and tighten
  based on operational experience.
- For LEO, relative speeds are typically 7--15 km/s; for GEO, under 1 km/s.
  Adjust screening windows accordingly.

### Avoidance decisions

- Prefer maneuvers with the longest feasible lead time --- they require less
  delta-v for the same miss-distance improvement.
- Always re-screen after a planned avoidance maneuver to verify the new
  trajectory does not introduce secondary conjunctions.

## Recommended workflow

A typical operational SSA workflow proceeds as follows:

1. **Ingest** updated orbital data (state vectors + covariance) for your
   protected asset and the catalog of tracked objects.

2. **Screen** the protected asset against the catalog:
    ```csharp
    // Inputs: protectedSpacecraft (Spacecraft), catalog (IEnumerable<ILocalizable>), window (Window),
    //   screeningOptions (ScreeningOptions)
    var encounters = ConjunctionAssessment.Screen(
        protectedSpacecraft, catalog, window, screeningOptions);
    ```

3. **Triage** the ranked results. Focus on encounters exceeding your
   probability threshold (e.g., Pc > 1e-5).

4. **Analyze** high-priority encounters in detail:
    ```csharp
    // Inputs: protectedSpacecraft (Spacecraft), highPrioritySecondary (Spacecraft), refinedWindow (Window)
    var details = ConjunctionAssessment.Analyze(
        protectedSpacecraft, highPrioritySecondary, refinedWindow);
    ```

5. **Evaluate avoidance** if the risk is unacceptable:
    ```csharp
    // Inputs: details (EncounterCase), avoidanceOptions (AvoidanceSearchOptions)
    var trades = ConjunctionAssessment.EvaluateAvoidance(
        details, avoidanceOptions).Options;
    ```

6. **Export CDM** for coordination with partner agencies:
    ```csharp
    // Inputs: details (EncounterCase), exportOptions (CdmExportOptions)
    var cdm = details.ToCdm(exportOptions);
    cdm.Save("cdm_report.xml");
    ```

7. **Execute** the chosen avoidance maneuver and return to step 2 to verify
   the post-maneuver trajectory is clear.

## Summary

- Use `Analyze` for single-pair assessment and `Screen` for catalog-wide
  screening.
- `AnalyzeAll` returns every encounter in the window, not just the closest.
- `EvaluateAvoidance` produces a lead-time/delta-v trade matrix.
- Export encounters as CCSDS CDMs with `ToCdm`, write them with `Save` and read
  them with `Cdm.Load`, which validate them.
- Covariance quality is the single most important factor in collision
  probability accuracy.
