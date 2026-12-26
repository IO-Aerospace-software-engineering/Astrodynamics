using System;
using System.Collections.Generic;
using System.Linq;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Solvers;

/// <summary>
/// An output of a conversion solver: its value, or the exception that kept the solver from computing it.
/// </summary>
/// <remarks>
/// A case checks the outputs present in its golden only (spec.md section 7). An output that cannot be computed is
/// therefore an ERROR only when the golden holds it, which <see cref="Comparison.OutputComparer"/> reports with the
/// message of the exception.
/// </remarks>
internal static class SolverOutput
{
    /// <summary>The value <paramref name="compute"/> gives, or the exception it throws.</summary>
    public static object Of(Func<object> compute)
    {
        try
        {
            return compute();
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// The outputs that two forms of one message give (the XML and the KVN of spec.md sections 16.3 and 17), which are the
    /// same: those of the first.
    /// </summary>
    /// <param name="firstName">The first form, for the message of the exception.</param>
    /// <param name="first">Its outputs.</param>
    /// <param name="secondName">The second form.</param>
    /// <param name="second">Its outputs.</param>
    /// <param name="relative">How far a number may differ, over the largest component of its output: 0, to the bit, for two files
    /// of the same decimal texts; more for two forms the framework writes, whose text form has 16 digits.</param>
    /// <exception cref="InvalidOperationException">An output of one form is absent from the other or differs.</exception>
    public static Dictionary<string, object> SameOf(string firstName, Dictionary<string, object> first, string secondName,
        Dictionary<string, object> second, double relative = 0.0)
    {
        foreach (var name in first.Keys.Union(second.Keys))
        {
            if (!first.TryGetValue(name, out var one) || !second.TryGetValue(name, out var other) || !Same(one, other, relative))
            {
                throw new InvalidOperationException($"{firstName} and {secondName} hold the same message, but their {name} differs or is in one of them only.");
            }
        }

        return first;
    }

    private static bool Same(object one, object other, double relative) => (one, other) switch
    {
        (double[] a, double[] b) when a.Length == b.Length =>
            a.Zip(b).All(c => System.Math.Abs(c.First - c.Second) <= relative * a.Max(System.Math.Abs)),
        (double a, double b) => System.Math.Abs(a - b) <= relative * System.Math.Abs(a),
        // The label, not only the instant
        (Time a, Time b) => a.EqualsExact(b),
        _ => Equals(one, other)
    };
}
