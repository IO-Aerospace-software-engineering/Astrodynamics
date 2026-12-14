// The switch of the prototype (PropagationDynamics.ExtendVariationalEquations), by reflection, so that the probe also
// builds against main (-p:DefineConstants=MAIN), where it does not exist and the variational values inside a step are
// always the shortened step.

using System.Reflection;
using IO.Astrodynamics.Propagator.Variational;

namespace Design970;

internal static class Switch
{
    private static readonly FieldInfo Field = typeof(PropagationDynamics).GetField("ExtendVariationalEquations",
        BindingFlags.Static | BindingFlags.NonPublic);

    internal static bool Exists => Field != null;

    internal static void Extend(bool on) => Field?.SetValue(null, on);

    private static readonly FieldInfo KeepField = typeof(VariationalSegmentData).GetField("KeepStageJacobians",
        BindingFlags.Static | BindingFlags.NonPublic);

    /// <summary>Option (c) of the design: the run keeps the 13 stage Jacobians of each step.</summary>
    internal static void Keep(bool on) => KeepField?.SetValue(null, on);

    /// <summary>The bytes of the stage Jacobians a solution kept, 0 without option (c).</summary>
    internal static long KeptBytes(IO.Astrodynamics.Propagator.PropagationSolution solution) =>
        solution.Segments.Sum(s => s.Variational == null ? 0L :
            (long)(typeof(VariationalSegmentData).GetProperty("StageJacobianBytes", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(s.Variational) ?? 0L));
}
