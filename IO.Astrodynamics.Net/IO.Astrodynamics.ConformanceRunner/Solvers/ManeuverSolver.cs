using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.ConformanceRunner.Comparison;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.Maneuver;
using IO.Astrodynamics.Math;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The <c>maneuver</c> category (spec.md section 13.1): a chain of impulsive maneuvers executed by the framework's
/// maneuvers during the propagation of the <c>propagator</c> category (<see cref="PropagationCase"/>,
/// <see cref="PropagatorSolver.Integrator"/>), each burn's epoch, position, Δv and mass after it, and the final
/// state.
/// </summary>
/// <remarks>
/// <para>
/// Each step type is the framework's maneuver of the same event and closed form, on the osculating state with the kernel
/// GM (<see cref="CreateManeuver"/>). The spacecraft has the case's dry mass, a tank with its fuel and an engine with its
/// Isp, whose fuel flow (<see cref="FuelFlow"/>) makes the thrust and maneuver windows of an impulse vanish, so that the
/// gate of the next maneuver, the end of the previous maneuver window, is the previous burn plus its hold (decision 17
/// of the design of #587). The framework's hold belongs to the maneuver that sets it: the hold of step k is the
/// <c>earliest_after_previous_s</c> of step k + 1, the minimum epoch of the first step the start plus its own.
/// <see cref="PhasingManeuver"/> sets its own hold, 0.9 N periods of its phasing orbit; the suite's cases fire the next
/// step at the same event (spec.md section 13.1: the event 600 s or more after its earliest epoch).
/// </para>
/// <para>
/// The epoch of a burn is the base of the segment the impulse opens (decision 16), in TT seconds from the start; its
/// position the start of that segment; its Δv the framework's, the velocity jump it applies in ICRF; its mass the total
/// mass at the start minus the fuel of the burns up to it. A step that is not executed gives its outputs as the reason
/// (<see cref="SolverOutput"/>): an ERROR of the case, since the golden holds them.
/// </para>
/// </remarks>
public class ManeuverSolver : ICategorySolver
{
    /// <summary>
    /// The fuel flow of the engine, kg/s: the thrust window of a burn of 1 kg lasts 1e-12 s, far below the 100 ns tick
    /// of <see cref="Time"/>, so that the maneuver window of an impulse is its hold from the burn.
    /// </summary>
    internal const double FuelFlow = 1e12;

    // The thrust window of a burn starts f dt before it, f the lead of the centroid of the burn's acceleration (#335,
    // ImpulseManeuver.TryExecute); the base of the segment the impulse opens is its epoch within the tick of Time
    private const double SameEpochSeconds = 1e-6;

    private readonly string _conformanceTestsPath;
    private readonly string _dataPath;

    /// <param name="conformanceTestsPath">The root of the suite, whose <c>data/</c> holds the kernels of the cases.</param>
    /// <param name="dataPath">The directory of the field files; the suite's <c>data/</c> when null.</param>
    public ManeuverSolver(string conformanceTestsPath, string dataPath = null)
    {
        _conformanceTestsPath = conformanceTestsPath;
        _dataPath = dataPath ?? Path.Combine(conformanceTestsPath, "data");
    }

    public string Category => "maneuver";

    public Dictionary<string, object> Solve(CaseInput caseInput)
    {
        using var kernels = new CaseKernels(_conformanceTestsPath, InputParser.ParseKernels(caseInput.Inputs));
        var propagationCase = PropagationCase.Build(caseInput, _dataPath);
        var chain = InputParser.ParseManeuverInputs(caseInput.Inputs);
        var start = propagationCase.Window.StartDate;
        var (maneuvers, solution, initialMass) = Propagate(chain, propagationCase);

        var outputs = new Dictionary<string, object>();
        double mass = initialMass;
        string notExecuted = null;
        for (int k = 0; k < maneuvers.Count; k++)
        {
            var maneuver = maneuvers[k];
            string label = chain.Steps[k].Label;
            if (notExecuted != null || !maneuver.ThrustWindow.HasValue)
            {
                // The chain stops at the first step not executed
                var failure = new InvalidOperationException(notExecuted == null
                    ? $"the step '{label}' ({chain.Steps[k].Type}) was not executed within the window: its event did not come after its earliest epoch, or its precondition failed at every occurrence"
                    : $"the step '{label}' follows the step '{notExecuted}', which was not executed");
                notExecuted ??= label;
                foreach (var field in BurnFields)
                {
                    outputs[OutputComparer.LabelledOutput(MetricTable.Burns, label, field)] = failure;
                }

                continue;
            }

            mass -= maneuver.FuelBurned;
            var segment = BurnSegment(solution, maneuver.ThrustWindow.Value.StartDate);
            // The state after the burn, the start of the first step of its segment (the public steps of a segment;
            // InterpolateAt is internal since decision 55 of #668, and at 0 it read that start)
            var position = segment.Steps[0].StartPosition;
            Add(outputs, label, "elapsed_s", TerrestrialSeconds.Between(start, segment.BaseEpoch));
            Add(outputs, label, "position_km", Kilometres(position));
            Add(outputs, label, "delta_v_km_s", Kilometres(maneuver.DeltaV));
            Add(outputs, label, "mass_after_kg", mass);
        }

        // The public reader of a solution (decision 54 of #668: InterpolateAt is internal; the same state, bit for bit)
        var final = solution.GetStateVector(propagationCase.Window.EndDate);
        var (finalPos, finalVel) = (final.Position, final.Velocity);
        outputs["final_x_km"] = UnitConversion.MToKm(finalPos.X);
        outputs["final_y_km"] = UnitConversion.MToKm(finalPos.Y);
        outputs["final_z_km"] = UnitConversion.MToKm(finalPos.Z);
        outputs["final_vx_km_s"] = UnitConversion.MSToKmS(finalVel.X);
        outputs["final_vy_km_s"] = UnitConversion.MSToKmS(finalVel.Y);
        outputs["final_vz_km_s"] = UnitConversion.MSToKmS(finalVel.Z);
        return outputs;
    }

    /// <summary>
    /// The propagation of a case with its chain of maneuvers: the tank and the engine added to its spacecraft, the maneuvers
    /// of the steps in their order, the solution and the total mass at the start.
    /// </summary>
    internal static (List<ImpulseManeuver> Maneuvers, PropagationSolution Solution, double InitialMass) Propagate(ManeuverInputs chain,
        PropagationCase propagationCase)
    {
        CheckPlanes(chain.Steps);
        var spacecraft = propagationCase.Spacecraft;
        var center = (CelestialBody)propagationCase.Bodies[0];
        var tank = new FuelTank("ConformanceTank", chain.FuelMassKg, chain.FuelMassKg, "conformance", "0001");
        spacecraft.AddFuelTank(tank);
        var engine = new Engine("ConformanceEngine", chain.IspS, FuelFlow, tank, "conformance", "0001");
        spacecraft.AddEngine(engine);
        double initialMass = spacecraft.GetTotalMass();
        var initialState = spacecraft.InitialOrbitalParameters.ToStateVector();
        var (maneuvers, solution) = Propagate(chain.Steps, center, initialState, engine, propagationCase, propagationCase.Window.StartDate);
        return (maneuvers, solution, initialMass);
    }

    // Propagates the chain, again while the plane at the burn of an apsidal_alignment step moves that burn: its target lies in
    // the current plane, that of the orbit just before the burn, which the field turns from the start on (spec.md section
    // 13.1). The orbit before the burn does not depend on the target, so each pass corrects the plane by what the plane turns
    // over the change of the burn's epoch, about 1e-3 of the change before
    private static (List<ImpulseManeuver> Maneuvers, PropagationSolution Solution) Propagate(IReadOnlyList<ManeuverStep> steps, CelestialBody center,
        StateVector initialState, Engine engine, PropagationCase propagationCase, Time start)
    {
        var planes = Enumerable.Repeat(initialState, steps.Count).ToArray();
        for (int pass = 0; pass < MaximumPasses; pass++)
        {
            var maneuvers = new List<ImpulseManeuver>();
            for (int k = 0; k < steps.Count; k++)
            {
                // The hold of step k is the earliest epoch of step k + 1 after its burn; the minimum epoch of the first step
                // the start plus its earliest epoch, in TT seconds
                var minimumEpoch = TerrestrialSeconds.After(start, k == 0 ? steps[0].EarliestAfterPreviousS : 0.0);
                var hold = TimeSpan.FromSeconds(k + 1 < steps.Count ? steps[k + 1].EarliestAfterPreviousS : 0.0);
                maneuvers.Add(CreateManeuver(steps[k], center, initialState, minimumEpoch, hold, engine, planes[k]));
            }

            propagationCase.Spacecraft.SetManeuvers(maneuvers.ToArray());
            var solution = propagationCase.Spacecraft.Propagate(propagationCase.Window, PropagatorSolver.Options(propagationCase));

            bool settled = true;
            for (int k = 0; k < steps.Count; k++)
            {
                if (steps[k].Type != ManeuverStepType.ApsidalAlignment || !maneuvers[k].ThrustWindow.HasValue)
                {
                    continue;
                }

                var segment = BurnSegment(solution, maneuvers[k].ThrustWindow.Value.StartDate);
                var first = segment.Steps[0];
                var before = new StateVector(first.StartPosition, first.StartVelocity - maneuvers[k].DeltaV, center, segment.BaseEpoch,
                    initialState.Frame);
                settled &= pass > 0 && System.Math.Abs((before.Epoch - planes[k].Epoch).TotalSeconds) <= SameEpochSeconds;
                planes[k] = before;
            }

            if (settled)
            {
                return (maneuvers, solution);
            }
        }

        throw new InvalidOperationException($"The plane at the burn of an apsidal_alignment step did not settle in {MaximumPasses} propagations.");
    }

    // The propagations of a chain with an apsidal_alignment step: two on a point mass, three or four with a field
    private const int MaximumPasses = 20;

    /// <summary>The fields of a burn of a golden (spec.md section 13.1).</summary>
    internal static readonly string[] BurnFields = { "elapsed_s", "position_km", "delta_v_km_s", "mass_after_kg" };

    /// <summary>
    /// The framework's maneuver of a step (spec.md section 13.1), its center the central body, in the frame of the
    /// initial state (ICRF).
    /// </summary>
    /// <param name="step">The step.</param>
    /// <param name="center">The central body, whose kernel GM the closed forms take.</param>
    /// <param name="initialState">The state at the start: the frame and epoch of the target orbits.</param>
    /// <param name="minimumEpoch">The earliest epoch given to the maneuver.</param>
    /// <param name="hold">Its hold, the earliest epoch of the next step after its burn; a phasing maneuver takes none, its
    /// burn setting 0.9 N T2 (decision 51 of #668).</param>
    /// <param name="engine">The engine of the spacecraft.</param>
    /// <param name="planeState">The state whose plane an <c>apsidal_alignment</c> target takes, that just before its burn; null
    /// for the initial state.</param>
    /// <exception cref="ArgumentException">An unknown type.</exception>
    internal static ImpulseManeuver CreateManeuver(ManeuverStep step, CelestialBody center, StateVector initialState, Time minimumEpoch,
        TimeSpan hold, Engine engine, StateVector planeState = null)
    {
        planeState ??= initialState;
        var epoch = initialState.Epoch;
        var frame = initialState.Frame;
        switch (step.Type)
        {
            case ManeuverStepType.ApoapsisRadius:
                return new ApogeeHeightManeuver(UnitConversion.KmToM(step.TargetApoapsisRadiusKm!.Value), engine, minimumEpoch, hold, center);
            case ManeuverStepType.PeriapsisRadius:
                return new PerigeeHeightManeuver(UnitConversion.KmToM(step.TargetPeriapsisRadiusKm!.Value), engine, minimumEpoch, hold, center);
            case ManeuverStepType.PlaneChange:
                // A circular orbit of the target plane: the maneuver reads its normal only, fixed in ICRF
                var plane = new KeplerianElements(initialState.Position.Magnitude(), 0.0,
                    UnitConversion.DegToRad(step.TargetPlane.InclinationDeg), UnitConversion.DegToRad(step.TargetPlane.RaanDeg), 0.0, 0.0,
                    center, epoch, frame);
                return new PlaneAlignmentManeuver(plane, engine, minimumEpoch, hold);
            case ManeuverStepType.ApsidalAlignment:
                // In the current plane, that of the orbit just before the burn: its argument of periapsis from the ascending
                // node of that plane
                var orbit = new KeplerianElements(UnitConversion.KmToM(step.TargetOrbit.AKm), step.TargetOrbit.E,
                    planeState.Inclination(), planeState.AscendingNode(), UnitConversion.DegToRad(step.TargetOrbit.ArgpDeg), 0.0,
                    center, epoch, frame);
                return new ApsidalAlignmentManeuver(orbit, engine, minimumEpoch, hold);
            case ManeuverStepType.Phasing:
                var target = PropagationCase.BuildStateVector(step.Target, center, epoch, frame);
                return new PhasingManeuver(target, (uint)step.Revolutions!.Value, engine, minimumEpoch);
            case ManeuverStepType.Combined:
                return new CombinedManeuver(UnitConversion.KmToM(step.TargetPeriapsisRadiusKm!.Value),
                    UnitConversion.DegToRad(step.TargetInclinationDeg!.Value),
                    engine,
                    minimumEpoch,
                    hold,
                    center);
            default:
                throw new ArgumentException($"The type '{step.Type}' of the step '{step.Label}' is not a maneuver type of spec.md section 13.1.");
        }
    }

    /// <summary>
    /// An <c>apsidal_alignment</c> target lies in the current plane, which the runner searches from that of the initial state: no
    /// step before it may change the plane.
    /// </summary>
    /// <exception cref="InvalidOperationException">An <c>apsidal_alignment</c> step follows a <c>plane_change</c> or a
    /// <c>combined</c> step.</exception>
    internal static void CheckPlanes(IReadOnlyList<ManeuverStep> steps)
    {
        for (int k = 0; k < steps.Count; k++)
        {
            var planeChange = steps.Take(k).FirstOrDefault(s => s.Type is ManeuverStepType.PlaneChange or ManeuverStepType.Combined);
            if (steps[k].Type == ManeuverStepType.ApsidalAlignment && planeChange != null)
            {
                throw new InvalidOperationException(
                    $"The apsidal_alignment step '{steps[k].Label}' follows the step '{planeChange.Label}', which changes the plane: the runner searches the plane of its target from that of the initial state.");
            }
        }
    }

    // The segment the impulse opens, which starts at its epoch; a segment of an event skipped by its precondition starts
    // at another epoch
    private static PropagationSegment BurnSegment(PropagationSolution solution, Time thrustStart)
    {
        return solution.Segments.Skip(1).FirstOrDefault(s => System.Math.Abs((s.BaseEpoch - thrustStart).TotalSeconds) < SameEpochSeconds)
               ?? throw new InvalidOperationException($"No segment of the solution starts at the impulse of {thrustStart}.");
    }

    private static void Add(Dictionary<string, object> outputs, string label, string field, object value)
    {
        outputs[OutputComparer.LabelledOutput(MetricTable.Burns, label, field)] = value;
    }

    private static double[] Kilometres(Vector3 metres)
    {
        return new[] { UnitConversion.MToKm(metres.X), UnitConversion.MToKm(metres.Y), UnitConversion.MToKm(metres.Z) };
    }
}
