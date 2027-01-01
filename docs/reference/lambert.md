# Lambert Solver

The Lambert solver computes transfer orbits between two positions and a time of flight, enabling interplanetary and rendezvous mission design.

## LambertSolver

`LambertSolver` finds departure and arrival velocities that satisfy the Lambert boundary-value problem. It supports multi-revolution transfers via Battin, Lagrange, and Lancaster formulations with Halley root-finding.

### Solve Method

```csharp-signature
public LambertResult Solve(
    bool isRetrograde,
    OrbitalParameters initialOrbitalParameters,
    OrbitalParameters targetObjectOrbitalParameters,
    CelestialItem centerOfMotion,
    ushort maxRevolution)
```

| Parameter | Type | Description |
|-----------|------|-------------|
| `isRetrograde` | `bool` | Whether the transfer is retrograde |
| `initialOrbitalParameters` | `OrbitalParameters` | Spacecraft state at departure |
| `targetObjectOrbitalParameters` | `OrbitalParameters` | Target state at arrival |
| `centerOfMotion` | `CelestialItem` | Central body for the transfer |
| `maxRevolution` | `ushort` | Maximum number of full revolutions |

A centre whose GM is not finite and above 0 (a Lagrange point, a body read from kernels that hold no `BODYnnn_GM`, as
Elara) is refused before any state is read with `InvalidOperationException` naming the centre, its NAIF id and its
`BODYnnn_GM`, the error of the conversions ([State vectors](state-vector.md#an-observer-without-a-gm),
[#913](https://github.com/IO-Aerospace-software-engineering/Astrodynamics/issues/913); before, `ArgumentException` for a
GM of 0 or below, and no exception for one not finite).

The two states and the centre are one system: a state about a body of the identifier of `centerOfMotion` and of another GM
throws `ArgumentException` naming the state (14.0.0; before, the transfer mixed the two GMs with no error).

## LambertResult

| Member | Description |
|--------|-------------|
| `Solutions` | `IReadOnlyCollection<LambertSolution>` of all computed transfer solutions |
| `MaxRevolutions` | Maximum revolutions used |
| `GetZeroRevolutionSolution()` | Get the direct (zero-revolution) solution |
| `GetMultiRevolutionSolutions(uint revolutions)` | Get solutions for a given revolution count |

## LambertSolution

Each solution contains the velocity vectors and delta-V information for one transfer arc.

| Property | Type | Description |
|----------|------|-------------|
| `V1` | `Vector3` | Departure velocity (m/s) |
| `V2` | `Vector3` | Arrival velocity (m/s) |
| `DeltaV1` | `Vector3` | Required delta-V at departure |
| `DeltaV2` | `Vector3` | Required delta-V at arrival |
| `DeltaV` | `double` | Total delta-V magnitude (m/s) |
| `Revolutions` | `uint` | Number of full revolutions |
| `Branch` | `LambertBranch?` | `Left` or `Right` branch (null for direct transfer) |
| `Iterations` | `uint` | Number of solver iterations |

## Example

```csharp
// Inputs: departureState and arrivalState (StateVector), earth (CelestialBody)
var solver = new LambertSolver();
var result = solver.Solve(
    false,             // isRetrograde: a prograde transfer
    departureState,    // initialOrbitalParameters
    arrivalState,      // the target's orbital parameters at arrival
    earth,             // centerOfMotion
    0);                // maxRevolution

var solution = result.GetZeroRevolutionSolution();
var transferOrbit = new StateVector(
    departureState.ToStateVector().Position, solution.V1,
    earth, departureState.Epoch, Frame.ICRF);

Console.WriteLine($"Total Delta-V: {solution.DeltaV:F1} m/s");
```

## See Also

- [StateVector](state-vector.md)
- [Impulse Maneuvers](impulse-maneuvers.md)
- [Mission Design](../tutorials/mission-design.md)
