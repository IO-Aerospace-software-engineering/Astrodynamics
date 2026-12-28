using System.Collections.Generic;
using System.IO;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.Propagator;
using IO.Astrodynamics.Propagator.Integrators;
using System;
using IO.Astrodynamics.Propagator.Variational;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// The <c>propagator</c> category (spec.md section 12.1): the final state of a propagation of the case's state in ICRF
/// about the Earth, the Moon, Mars or the Sun, with the field of the suite's <c>data/</c> (its GM and radius applied to
/// the whole field), the third bodies as point masses, and about the Earth NRLMSISE-00 drag and SRP
/// (<see cref="PropagationCase"/>), computed with the files of <c>data/</c> the case lists (<see cref="CaseKernels"/>):
/// the Earth orientation file, the Mars cut, MOON_PA.
/// </summary>
/// <remarks>
/// The framework integrates about the Earth over the TT seconds between the instants of the window and about the Moon,
/// Mars and the Sun over its TDB seconds (#501), the time arguments of the suite (spec.md section 12.1). The final state
/// is read at the end of the window as the case tags it, the instant of the end whatever its frame. A window that ends
/// before it starts is propagated back in time (<c>Spacecraft.PropagateBackward</c>), its final state the earliest. A
/// state dated inside its window is that of the object without the burn of the case, made before that date: it is carried
/// back to the burn, then forwards with it (<see cref="PropagationOptions.CarryInitialState"/>).
/// </remarks>
public class PropagatorSolver : ICategorySolver
{
    private readonly string _conformanceTestsPath;
    private readonly string _dataPath;

    /// <param name="conformanceTestsPath">The root of the suite, whose <c>data/</c> holds the kernels of the cases.</param>
    /// <param name="dataPath">The directory of the field files; the suite's <c>data/</c> when null.</param>
    public PropagatorSolver(string conformanceTestsPath, string dataPath = null)
    {
        _conformanceTestsPath = conformanceTestsPath;
        _dataPath = dataPath ?? Path.Combine(conformanceTestsPath, "data");
    }

    public string Category => "propagator";

    /// <summary>Tolerance of RK7(8), absolute and relative (design of #500, open choice 18).</summary>
    internal const double Tolerance = 1e-13;

    /// <summary>
    /// The RK7(8) integrator of the category: tolerances 1e-13, steps from 1 ms to 300 s (design of #500, section 6.2).
    /// Before #445 the embedded error estimate missed the shadow contacts at 1e-11: 0.23 m on 015 and 0.21 m on 011,
    /// which failed at 1e-10 (1.46 m); with no step across a contact, 12 mm and 10 mm at 1e-11, and 71 mm on 011 at 1e-10
    /// (Linux, 2026-12-04). The tolerance stays 1e-13, the suite's choice.
    /// </summary>
    internal static RK78IntegratorOptions Integrator { get; } = TwoBodyTrajectory.Integrator(Tolerance);

    /// <summary>
    /// The settings of a propagation of <paramref name="propagationCase"/>: <see cref="Integrator"/>, the case's bodies and
    /// forces, and the covariance propagation given (none when null, the propagations of the runner before the options of
    /// #668).
    /// </summary>
    internal static PropagationOptions Options(PropagationCase propagationCase,
        CovariancePropagationOptions covariancePropagation = null) => new()
    {
        Integrator = Integrator,
        ThirdBodies = propagationCase.Bodies,
        AtmosphericDrag = propagationCase.Drag,
        SolarRadiationPressure = propagationCase.SolarRadiationPressure,
        CovariancePropagation = covariancePropagation ?? CovariancePropagationOptions.None,
        CarryInitialState = propagationCase.Burn != null
    };

    public Dictionary<string, object> Solve(CaseInput caseInput)
    {
        using var kernels = new CaseKernels(_conformanceTestsPath, InputParser.ParseKernels(caseInput.Inputs));
        var propagationCase = PropagationCase.Build(caseInput, _dataPath, allowBackward: true);

        // Propagate, from the state of the case to the end of its window, which is the start of Window for a case that goes
        // back in time
        var options = Options(propagationCase);
        var res = propagationCase.Backward
            ? propagationCase.Spacecraft.PropagateBackward(propagationCase.Window.StartDate, options)
            : new CentralBodyPropagator(propagationCase.Window, propagationCase.Spacecraft, options).Propagate();
        var end = propagationCase.Backward ? propagationCase.Window.StartDate : propagationCase.Window.EndDate;

        // Read at exact window end to avoid DeltaT sampling gap, through the public reader of a solution (decision 54 of
        // #668: InterpolateAt is internal; the same state, bit for bit)
        var final = res.GetStateVector(end);
        var (finalPos, finalVel) = (final.Position, final.Velocity);

        // Return position (km) and velocity (km/s)
        return new Dictionary<string, object>
        {
            ["final_x_km"] = UnitConversion.MToKm(finalPos.X),
            ["final_y_km"] = UnitConversion.MToKm(finalPos.Y),
            ["final_z_km"] = UnitConversion.MToKm(finalPos.Z),
            ["final_vx_km_s"] = UnitConversion.MSToKmS(finalVel.X),
            ["final_vy_km_s"] = UnitConversion.MSToKmS(finalVel.Y),
            ["final_vz_km_s"] = UnitConversion.MSToKmS(finalVel.Z)
        };
    }
}
