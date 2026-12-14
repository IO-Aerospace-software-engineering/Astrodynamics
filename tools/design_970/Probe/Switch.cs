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
}
