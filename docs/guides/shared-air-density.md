# The Air That Two Objects Share

In low orbit, the largest error of a predicted position comes most often from the density of the air: the upper atmosphere swells
and shrinks with the Sun, and nobody forecasts it exactly. Two satellites that are about to meet fly in the **same** air. If it is
denser than expected, both are braked more than expected. Their errors are then not independent, and a probability of collision that
takes them as independent is wrong.

Since 14.0.0 the library counts that error once for the two objects, each time it is known.

## Up or down

The correction goes both ways.

| The two objects | The air denser than expected | The probability |
|---|---|---|
| Are moved by about the same distance in the same direction | Their distance hardly changes | The distance is better known than it seemed: **up** when they are expected to pass very close, **down** when they are expected to pass far |
| Are moved in opposite directions, or one much more than the other | Their distance changes by the sum, or by the displacement of the one | The distance is less well known than it seemed: the reverse |

Two real encounters of NASA show it:

| Encounter | Errors taken as independent | Shared error counted once | |
|---|---|---|---|
| ICON and a debris of PSLV, 2022 | 1.601e-4 | 8.04e-5 | Under the usual limit of 1e-4: no maneuver |
| AQUA and a debris of FENGYUN 1C | 3.7e-5 | 1.02e-4 | Over the limit: the danger was hidden |

ICON is the worked example of the handbook of NASA for conjunctions: its two figures are found again. On the 53 real encounters that
NASA publishes, the correction divides the probability by more than 1.5 in 17 cases and multiplies it by more than 1.5 in 4
([Validation](validation.md#the-air-that-two-objects-share)).

## Where the error comes from

A state carries it beside its covariance: [`StateVector.AtmosphereError`](../reference/state-vector.md#the-error-of-the-air). Nothing is to be
switched on.

- **From an alert.** The alerts (CDM) of space-track.org give it in their comments, the lines that begin with `DCP`. `Cdm.ToStateVector` and
  `Cdm.ToEncounter` read them.
- **From a propagation.** An operator's own state (OPM) says nothing of the air. The propagation gives the error when it is told how well
  the density is known:

```csharp
// Inputs: satellite (Spacecraft), window (Window), alert (Cdm)
var solution = satellite.Propagate(window, new PropagationOptions
{
    AtmosphericDrag = true,
    CovariancePropagation = new CovariancePropagationOptions
    {
        Mode = CovariancePropagationMode.Covariance,

        // The density known to 15 %, an error of the air, apart from that of the drag coefficient of this satellite
        ConsiderParameters = new ConsiderParameters(dragCoefficientSigma: 0.1, relativeDensitySigma: 0.15)
    }
});

var state = solution.GetStateVector(alert.RelativeMetadataData.Tca);
Console.WriteLine($"An air 1 % denser moves it by {state.AtmosphereError.PositionSensitivityRtn * 0.01} m (R, T, N)");

var other = TrackedObject.FromState(alert.ToStateVector(CdmObjectRole.Object2), "OTHER", 2.0);
var encounter = ConjunctionAssessment.Analyze(satellite, other, window);
Console.WriteLine($"{encounter.ProbabilityOfCollision:E2}, the error of the air: {encounter.EncounterState.CommonAtmosphereError}");
```

The value of `relativeDensitySigma` is yours to give: the library invents none. An alert gives the one that the service used for the
same days, `AtmosphereError.RelativeDensityError`, a good value for the other object of the same encounter.

## When it is not known

`EncounterState.CommonAtmosphereError` says which of the three it was:

- `Counted`: known for both objects, and counted once.
- `None`: one of the two is not moved by the air (a high orbit), or they do not fly in the same atmosphere. Nothing is shared.
- `NotKnown`: one of the two says nothing of it. The errors are taken as independent, and the probability is the one of the versions
  before. In low orbit, it can then be too high or too low, by a factor of ten and more in rare cases.

Only the error of the density is shared. That of the drag coefficient, of the measurements and of the maneuvers belongs to each object.

## See Also

- [Conjunction Assessment](../reference/conjunction-assessment.md#the-error-of-the-air-that-two-objects-share)
- [Covariance Propagation](../reference/covariance-propagation.md#the-density-of-the-air)
- [Space-Track](../reference/space-track.md)
