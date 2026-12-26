using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using IO.Astrodynamics.ConformanceRunner.Models;
using IO.Astrodynamics.ConformanceRunner.Utilities;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.ConformanceRunner.Comparison;

/// <summary>
/// Compares the outputs of a case (<see cref="MetricTable"/>) with its golden, by the kinds of spec.md section 6.1 and
/// the OR rule of <see cref="ToleranceComparer.Passes(double, double, TolerancePair)"/>.
/// </summary>
/// <remarks>
/// <para>
/// The case checks the outputs present in its golden (spec.md section 7); the leaves of an object of the golden (the
/// <c>statistics</c> of <c>tracking_data</c>) are its outputs, named <c>&lt;block&gt;.&lt;leaf&gt;</c>. The tolerance of an
/// output is, in order, an override of the case naming the output, an override naming its key, then an override naming
/// one of its former keys (<see cref="Metric.FormerKeys"/>), the key's default, then the default of a former key; there
/// is no fallback. An exact output has no tolerance.
/// </para>
/// <para>
/// An indexed array of the category (<see cref="MetricTable.IsIndexed"/>) is its count, exact, then the outputs of each
/// element, <c>&lt;array&gt;[k].&lt;field&gt;</c> or <c>&lt;array&gt;[k]</c>: when the solver gives another count than
/// the golden's, the count FAILS, and so does each element of the golden the solver does not give.
/// </para>
/// <para>
/// The case is an ERROR, by an <see cref="InvalidOperationException"/> naming the output, when an output of the golden
/// is not an output of the category, is geodetic while the inputs give no ellipsoid, is not produced by the solver (but
/// for an element beyond a count that differs), could not be computed by it, or has no tolerance.
/// </para>
/// </remarks>
public static class OutputComparer
{
    /// <summary>
    /// The comparison of every output of the golden, in its order.
    /// </summary>
    /// <param name="caseInput">The case: its category, its inputs (epoch, ellipsoid) and its overrides.</param>
    /// <param name="computed">
    /// The outputs of the solver: a number, three numbers for a vector, or the exception that kept the solver from
    /// computing the output.
    /// </param>
    /// <param name="golden">The <c>outputs</c> object of the expected result.</param>
    /// <param name="defaults">The defaults of <c>tolerances.yaml</c>.</param>
    /// <exception cref="InvalidOperationException">The case cannot be compared (see the remarks).</exception>
    public static IReadOnlyList<OutputMeasure> Compare(
        CaseInput caseInput,
        IReadOnlyDictionary<string, object> computed,
        JsonElement golden,
        IReadOnlyDictionary<string, TolerancePair> defaults)
    {
        var measures = new List<OutputMeasure>();
        string table = MetricTable.Table(caseInput.Category, caseInput.Inputs);
        foreach (var (output, goldenValue) in Outputs(golden, table))
        {
            if (!MetricTable.TryGet(table, output, out var metric))
            {
                throw new InvalidOperationException(
                    $"The golden holds {output}, which is not an output of the {table} category.");
            }

            if (metric.Geodetic && !caseInput.Inputs.ContainsKey("ellipsoid"))
            {
                throw new InvalidOperationException(
                    $"The golden holds the geodetic output {output}, but the inputs give no ellipsoid.");
            }

            if (!computed.TryGetValue(output, out var value))
            {
                // An element beyond the computed elements of its array, whose count then differs from the golden's
                // (the count itself FAILS): this element FAILS too
                if (MissingElement(table, output, computed, golden) is { } missing)
                {
                    measures.Add(missing);
                    continue;
                }

                throw new InvalidOperationException(
                    $"The golden holds {output}, which the {table} solver does not produce for these inputs.");
            }

            if (value is Exception failure)
            {
                throw new InvalidOperationException(
                    $"The golden holds {output}, which the {table} solver cannot compute for these inputs: {failure.Message}",
                    failure);
            }

            if (metric.Kind == MetricKind.Exact)
            {
                measures.Add(ExactMeasure(output, value, goldenValue));
                continue;
            }

            // The lines of a computed TLE: their exact part, then each decoded field by its key (spec.md section 15.2)
            if (metric.Kind == MetricKind.TleLine)
            {
                measures.AddRange(TleLineComparer.Compare(table, output, value, goldenValue,
                    (field, key) => ResolveTolerance(field, key, caseInput.TolerancesOverride, defaults)));
                continue;
            }

            string inputScale = metric.TimeScale == null ? null : EpochParser.Scale(caseInput.Inputs["epoch"]?.ToString());
            string key = MetricTable.ToleranceKey(metric, inputScale);
            var (tolerance, toleranceName) = ResolveTolerance(output, key, caseInput.TolerancesOverride, defaults, metric.FormerKeys);
            var (absolute, relative) = Deltas(metric.Kind, value, goldenValue, output);
            measures.Add(Measure(output, metric.Kind, absolute, relative, toleranceName, tolerance));
        }

        return measures;
    }

    /// <summary>
    /// The outputs of a golden, in its order: its properties, and for a property that is an object, the leaves below it,
    /// named by their path below it joined by dots (<c>range (km).mean</c>), the object's name first when it holds
    /// indexed arrays of the category (<c>events.periapsis</c>); an indexed array of <paramref name="category"/>, its
    /// count then the outputs of each element (see the remarks of <see cref="OutputComparer"/>).
    /// </summary>
    internal static IEnumerable<(string Output, JsonElement Golden)> Outputs(JsonElement golden, string category = null)
    {
        foreach (var property in golden.EnumerateObject())
        {
            if (IsLabelled(property.Value))
            {
                foreach (var output in LabelledOutputs(property.Name, property.Value))
                {
                    yield return output;
                }

                continue;
            }

            if (property.Value.ValueKind != JsonValueKind.Object)
            {
                foreach (var output in Expanded(property.Name, property.Value, category))
                {
                    yield return output;
                }

                continue;
            }

            // The leaves of an object are named below it (range (km).mean of the statistics of tracking_data), but
            // those of an object that holds indexed arrays of the category (events.periapsis of orbital_events)
            string prefix = MetricTable.HoldsIndexed(category, property.Name) ? property.Name : null;
            foreach (var leaf in Leaves(property.Value, prefix, category))
            {
                yield return leaf;
            }
        }
    }

    // An output, or for an indexed array of the category (MetricTable.IsIndexed) its count, then each element: the
    // fields of an object, <array>[k].<field>, or the element itself, <array>[k]
    private static IEnumerable<(string Output, JsonElement Golden)> Expanded(string name, JsonElement value, string category)
    {
        yield return (name, value);
        if (value.ValueKind != JsonValueKind.Array || !MetricTable.IsIndexed(category, name))
        {
            yield break;
        }

        int k = 0;
        foreach (var element in value.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var field in element.EnumerateObject())
                {
                    // A field that is an object gives its leaves (states[k].teme.position_km of sgp4), unless the table
                    // holds it as one output (items[k].tle of tle_conversion, the lines of a TLE)
                    string output = IndexedOutput(name, k, field.Name);
                    var outputs = field.Value.ValueKind == JsonValueKind.Object && !MetricTable.TryGet(category, output, out _)
                        ? Leaves(field.Value, output, category)
                        : [(output, field.Value)];
                    foreach (var leaf in outputs)
                    {
                        yield return leaf;
                    }
                }
            }
            else
            {
                yield return (IndexedOutput(name, k), element);
            }

            k++;
        }
    }

    /// <summary>The name of a field of the k-th element of an indexed array: <c>&lt;array&gt;[k].&lt;field&gt;</c>.</summary>
    public static string IndexedOutput(string array, int k, string field) => $"{array}[{k}].{field}";

    /// <summary>The name of the k-th element of an indexed array: <c>&lt;array&gt;[k]</c>.</summary>
    public static string IndexedOutput(string array, int k) => $"{array}[{k}]";

    // The failing measure of an element the solver does not give, when the solver gives its array with another count
    // than the golden's; null otherwise
    private static OutputMeasure MissingElement(string category, string output, IReadOnlyDictionary<string, object> computed,
        JsonElement golden)
    {
        string array = MetricTable.IndexedArrayOf(category, output);
        if (array == null || !computed.TryGetValue(array, out var count) || count is not int computedCount ||
            !TryGetArray(golden, array, out var goldenArray) || computedCount == goldenArray.GetArrayLength())
        {
            return null;
        }

        return new OutputMeasure(output, MetricTable.TryGet(category, output, out var metric) ? metric.Kind : MetricKind.Exact,
            double.NaN, double.NaN, "missing", null, double.NaN, double.NaN, false);
    }

    // The array of a golden at a dotted path (events.periapsis)
    private static bool TryGetArray(JsonElement golden, string path, out JsonElement array)
    {
        array = golden;
        foreach (var part in path.Split('.'))
        {
            if (array.ValueKind != JsonValueKind.Object || !array.TryGetProperty(part, out array))
            {
                return false;
            }
        }

        return array.ValueKind == JsonValueKind.Array;
    }

    /// <summary>The member that names an element of a labelled array (spec.md section 13.1).</summary>
    internal const string LabelMember = "label";

    // An array of objects, each with a string label: the burns of a maneuver golden
    private static bool IsLabelled(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0 &&
               value.EnumerateArray().All(e => e.ValueKind == JsonValueKind.Object &&
                                               e.TryGetProperty(LabelMember, out var label) && label.ValueKind == JsonValueKind.String);
    }

    // The fields of each element of a labelled array but its label, <array>[<label>].<field>, in their order
    private static IEnumerable<(string Output, JsonElement Golden)> LabelledOutputs(string array, JsonElement elements)
    {
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in elements.EnumerateArray())
        {
            string label = element.GetProperty(LabelMember).GetString();
            if (!labels.Add(label))
            {
                throw new InvalidOperationException($"The golden holds two elements of {array} labelled '{label}': labels are unique.");
            }

            foreach (var field in element.EnumerateObject().Where(f => f.Name != LabelMember))
            {
                yield return (LabelledOutput(array, label, field.Name), field.Value);
            }
        }
    }

    /// <summary>The name of a field of a labelled element: <c>&lt;array&gt;[&lt;label&gt;].&lt;field&gt;</c>.</summary>
    public static string LabelledOutput(string array, string label, string field) => $"{array}[{label}].{field}";

    private static IEnumerable<(string Output, JsonElement Golden)> Leaves(JsonElement element, string prefix, string category)
    {
        foreach (var property in element.EnumerateObject())
        {
            string name = prefix == null ? property.Name : $"{prefix}.{property.Name}";
            var leaves = property.Value.ValueKind == JsonValueKind.Object
                ? Leaves(property.Value, name, category)
                : Expanded(name, property.Value, category);
            foreach (var leaf in leaves)
            {
                yield return leaf;
            }
        }
    }

    /// <summary>
    /// The measure of an exact output (spec.md section 6.1): an absolute delta of 0 when the output equals the golden, 1
    /// otherwise; no tolerance, a ratio of NaN. A boolean or a string equals its golden; a count the number of elements
    /// of its array; the arcs of a grid (an array of
    /// <c>{rise, fall}</c> instants) equal theirs when they are as many and each instant is the same sample of the grid,
    /// within 1 µs.
    /// </summary>
    internal static OutputMeasure ExactMeasure(string output, object computed, JsonElement golden)
    {
        bool passed = computed switch
        {
            bool flag when golden.ValueKind is JsonValueKind.True or JsonValueKind.False => flag == golden.GetBoolean(),
            string text when golden.ValueKind == JsonValueKind.String => string.Equals(text, golden.GetString(), StringComparison.Ordinal),
            int count when golden.ValueKind == JsonValueKind.Array => count == golden.GetArrayLength(),
            // An integer of the golden: an identifier of a TLE (spec.md section 15.2)
            int number when golden.ValueKind == JsonValueKind.Number => golden.TryGetInt64(out long integer) && number == integer,
            // A sample of the inputs, in seconds from the start (spec.md section 17.3)
            double sample when golden.ValueKind == JsonValueKind.Number => sample.Equals(golden.GetDouble()),
            IReadOnlyList<Window> arcs when golden.ValueKind == JsonValueKind.Array => SameArcs(arcs, golden, output),
            _ => throw new InvalidOperationException(
                $"The solver gives {output} as {computed?.GetType().Name ?? "null"} and the golden as {golden.ValueKind}: they cannot be compared.")
        };
        return new OutputMeasure(output, MetricKind.Exact, passed ? 0.0 : 1.0, double.NaN, "exact", null, double.NaN, double.NaN, passed);
    }

    private static bool SameArcs(IReadOnlyList<Window> arcs, JsonElement golden, string output)
    {
        if (arcs.Count != golden.GetArrayLength())
        {
            return false;
        }

        int i = 0;
        foreach (var arc in golden.EnumerateArray())
        {
            if (arc.ValueKind != JsonValueKind.Object || !arc.TryGetProperty("rise", out var rise) || !arc.TryGetProperty("fall", out var fall))
            {
                throw new InvalidOperationException($"The golden gives an arc of {output} as {arc}, not a rise and a fall.");
            }

            if (!SameSample(arcs[i].StartDate, Instant(rise, output)) || !SameSample(arcs[i].EndDate, Instant(fall, output)))
            {
                return false;
            }

            i++;
        }

        return true;
    }

    private static bool SameSample(Time computed, Time golden)
    {
        return System.Math.Abs((computed - golden).TotalSeconds) < SameSampleSeconds;
    }

    // Two instants of a grid are the same sample within 1 µs, far below any step
    private const double SameSampleSeconds = 1e-6;

    /// <summary>
    /// The tolerance of an output and its name: an override naming the output, then an override naming its key, then an
    /// override naming one of its former keys, in their order, then the key's default, then the default of a former key.
    /// </summary>
    /// <param name="output">The output.</param>
    /// <param name="key">Its key.</param>
    /// <param name="overrides">The overrides of the case.</param>
    /// <param name="defaults">The defaults of <c>tolerances.yaml</c>.</param>
    /// <param name="formerKeys">The keys of the output before conformance-tests#25 (<see cref="Metric.FormerKeys"/>),
    /// or null.</param>
    /// <exception cref="InvalidOperationException">None of them exists.</exception>
    internal static (TolerancePair Tolerance, string Name) ResolveTolerance(
        string output,
        string key,
        IReadOnlyDictionary<string, TolerancePair> overrides,
        IReadOnlyDictionary<string, TolerancePair> defaults,
        IReadOnlyList<string> formerKeys = null)
    {
        if (overrides != null && overrides.TryGetValue(output, out var outputOverride))
        {
            return (outputOverride, output);
        }

        var keys = new[] { key }.Concat(formerKeys ?? Array.Empty<string>()).ToList();
        foreach (var source in new[] { overrides, defaults })
        {
            foreach (var name in keys)
            {
                if (source != null && source.TryGetValue(name, out var tolerance))
                {
                    return (tolerance, name);
                }
            }
        }

        throw new InvalidOperationException(
            $"No tolerance for {output}: its key {key} is neither overridden by the case nor defined in tolerances.yaml.");
    }

    /// <summary>
    /// The measure of an output: the OR rule, and its active threshold, the one of a single-threshold key (spec.md
    /// section 6.2) or, for a pair with both thresholds, the one whose ratio is the smaller.
    /// </summary>
    internal static OutputMeasure Measure(
        string output, MetricKind kind, double absolute, double relative, string toleranceName, TolerancePair tolerance)
    {
        bool passed = ToleranceComparer.Passes(absolute, relative, tolerance);
        bool absoluteIsActive = tolerance.RelTol == 0.0 ||
                                (tolerance.AbsTol != 0.0 && !(relative / tolerance.RelTol < absolute / tolerance.AbsTol));
        double threshold = absoluteIsActive ? tolerance.AbsTol : tolerance.RelTol;
        double ratio = (absoluteIsActive ? absolute : relative) / threshold;
        return new OutputMeasure(output, kind, absolute, relative, toleranceName, tolerance, threshold, ratio, passed);
    }

    /// <summary>
    /// The absolute and relative deltas of spec.md section 6.1; the relative delta is NaN for the angles, the times
    /// and a zero golden.
    /// </summary>
    internal static (double Absolute, double Relative) Deltas(MetricKind kind, object computed, JsonElement golden, string output)
    {
        if (kind == MetricKind.Vector3)
        {
            var c = Vector(computed, output);
            var g = Vector(golden, output);
            double difference = 0.0;
            double norm = 0.0;
            for (int i = 0; i < 3; i++)
            {
                difference += (c[i] - g[i]) * (c[i] - g[i]);
                norm += g[i] * g[i];
            }

            double absoluteDelta = System.Math.Sqrt(difference);
            return (absoluteDelta, Relative(absoluteDelta, System.Math.Sqrt(norm)));
        }

        if (kind == MetricKind.Instant)
        {
            var computedInstant = computed as Time? ??
                                  throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not an instant.");
            return (System.Math.Abs((computedInstant - Instant(golden, output)).TotalSeconds), double.NaN);
        }

        if (kind == MetricKind.ScalarPerComponent)
        {
            var (c, g) = Components(computed, golden, output);
            double largest = 0.0;
            for (int i = 0; i < c.Length; i++)
            {
                largest = System.Math.Max(largest, System.Math.Abs(c[i] - g[i]));
            }

            return (largest, double.NaN);
        }

        // An array of the relative kind (spec.md section 6.1): the largest relative delta over its components
        if (kind == MetricKind.Relative && computed is double[])
        {
            var (c, g) = Components(computed, golden, output);
            (double Absolute, double Relative) largest = (0.0, 0.0);
            for (int i = 0; i < c.Length; i++)
            {
                var deltas = RelativeDeltas(System.Math.Abs(c[i] - g[i]), System.Math.Abs(g[i]));
                largest = (System.Math.Max(largest.Absolute, deltas.Absolute), System.Math.Max(largest.Relative, deltas.Relative));
            }

            return largest;
        }

        if (kind == MetricKind.NormalizedCovariance)
        {
            var (c, g) = Components(computed, golden, output);
            return (NormalizedCovarianceDelta(c, g), double.NaN);
        }

        if (kind == MetricKind.CalendarInstant)
        {
            var computedInstant = computed as DateTime? ??
                                  throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not a UTC calendar instant.");
            var goldenInstant = golden.ValueKind == JsonValueKind.String
                ? ParseCalendarInstant(golden.GetString())
                : throw new InvalidOperationException($"The golden gives {output} as {golden.ValueKind}, not an instant.");
            return (System.Math.Abs((computedInstant - goldenInstant).TotalSeconds), double.NaN);
        }

        if (kind == MetricKind.RotationAngle)
        {
            return (RotationAngle(Quaternion(computed, output), Quaternion(golden, output)), double.NaN);
        }

        if (kind == MetricKind.DirectionAngle)
        {
            return (DirectionAngle(Vector(computed, output), Vector(golden, output)), double.NaN);
        }

        double computedValue = Scalar(computed, output);
        double goldenValue = Scalar(golden, output);
        return kind switch
        {
            MetricKind.Scalar => (System.Math.Abs(computedValue - goldenValue),
                Relative(System.Math.Abs(computedValue - goldenValue), System.Math.Abs(goldenValue))),
            MetricKind.WrappedAngle => (System.Math.Abs(System.Math.IEEERemainder(computedValue - goldenValue, 360.0)), double.NaN),
            MetricKind.Relative => RelativeDeltas(System.Math.Abs(computedValue - goldenValue), System.Math.Abs(goldenValue)),
            _ => (System.Math.Abs(computedValue - goldenValue), double.NaN)
        };
    }

    /// <summary>
    /// The delta of two covariances given by their lower triangles (spec.md section 6.1): max over the elements of
    /// |c_ij − g_ij| / √(g_ii · g_jj).
    /// </summary>
    /// <exception cref="InvalidOperationException">A diagonal element of the golden is not positive.</exception>
    internal static double NormalizedCovarianceDelta(double[] computed, double[] golden)
    {
        int n = Utilities.LowerTriangle.Order(golden.Length);
        var diagonal = new double[n];
        for (int i = 0; i < n; i++)
        {
            diagonal[i] = golden[i * (i + 1) / 2 + i];
            if (!(diagonal[i] > 0.0))
            {
                throw new InvalidOperationException($"The golden covariance has the variance {diagonal[i]:R} at {i}: it is no covariance.");
            }
        }

        double largest = 0.0;
        int k = 0;
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                largest = System.Math.Max(largest, System.Math.Abs(computed[k] - golden[k]) / System.Math.Sqrt(diagonal[i] * diagonal[j]));
                k++;
            }
        }

        return largest;
    }

    /// <summary>
    /// The angle of the rotation between two attitudes given as unit quaternions (spec.md section 6.1), in rad, in
    /// [0, π]: θ = 4·atan2(‖q − s·g‖, ‖q + s·g‖), s = sign(q·g), which is accurate at small angles, unlike 2·acos|q·g|.
    /// </summary>
    internal static double RotationAngle(double[] q, double[] g)
    {
        double dot = 0.0;
        for (int i = 0; i < 4; i++)
        {
            dot += q[i] * g[i];
        }

        double s = dot < 0.0 ? -1.0 : 1.0;
        double difference = 0.0;
        double sum = 0.0;
        for (int i = 0; i < 4; i++)
        {
            difference += (q[i] - s * g[i]) * (q[i] - s * g[i]);
            sum += (q[i] + s * g[i]) * (q[i] + s * g[i]);
        }

        return 4.0 * System.Math.Atan2(System.Math.Sqrt(difference), System.Math.Sqrt(sum));
    }

    /// <summary>
    /// The angle between two directions given as unit vectors (spec.md section 6.1), in rad, in [0, π]:
    /// θ = atan2(‖c × g‖, c·g), which is accurate at small angles, unlike acos(c·g).
    /// </summary>
    internal static double DirectionAngle(double[] c, double[] g)
    {
        double x = c[1] * g[2] - c[2] * g[1];
        double y = c[2] * g[0] - c[0] * g[2];
        double z = c[0] * g[1] - c[1] * g[0];
        double dot = c[0] * g[0] + c[1] * g[1] + c[2] * g[2];
        return System.Math.Atan2(System.Math.Sqrt(x * x + y * y + z * z), dot);
    }

    /// <summary>
    /// The deltas of the relative kind (spec.md section 6.1): |d| and |d| / |golden|; a zero golden passes only on an
    /// exact zero, its relative delta 0 for d = 0 and +∞ otherwise.
    /// </summary>
    internal static (double Absolute, double Relative) RelativeDeltas(double absolute, double goldenMagnitude)
    {
        return (absolute, goldenMagnitude != 0.0 ? absolute / goldenMagnitude : absolute == 0.0 ? 0.0 : double.PositiveInfinity);
    }

    // A TLE epoch output (spec.md section 3): YYYY-MM-DDThh:mm:ss.ffffff UTC, 6 decimals, read on the UTC calendar
    private static readonly System.Text.RegularExpressions.Regex CalendarInstantPattern =
        new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}\.[0-9]{6} UTC$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// A UTC instant of the TLE categories (spec.md section 3), <c>YYYY-MM-DDThh:mm:ss.ffffff UTC</c>, as a date of the
    /// UTC calendar.
    /// </summary>
    /// <exception cref="FormatException">The instant is not of that form.</exception>
    internal static DateTime ParseCalendarInstant(string instant)
    {
        var match = instant == null ? System.Text.RegularExpressions.Match.Empty : CalendarInstantPattern.Match(instant);
        if (!match.Success || match.Length != instant.Length)
        {
            throw new FormatException($"The instant '{instant}' is not a TLE epoch of spec.md section 3: YYYY-MM-DDThh:mm:ss.ffffff UTC.");
        }

        // Read by the library's grammar after the pattern (#660), the calendar of its UTC tag, of kind Unspecified as the
        // other calendars it is differenced with
        return DateTime.SpecifyKind(EpochParser.Calendar(instant).DateTime, DateTimeKind.Unspecified);
    }

    private static Time Instant(JsonElement golden, string output)
    {
        return golden.ValueKind == JsonValueKind.String
            ? EpochParser.ParseInstant(golden.GetString())
            : throw new InvalidOperationException($"The golden gives {output} as {golden.ValueKind}, not an instant.");
    }

    private static double[] Quaternion(object computed, string output)
    {
        return computed is double[] { Length: 4 } quaternion
            ? quaternion
            : throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not four numbers.");
    }

    private static double[] Quaternion(JsonElement golden, string output)
    {
        if (golden.ValueKind != JsonValueKind.Array || golden.GetArrayLength() != 4 ||
            golden.EnumerateArray().Any(component => component.ValueKind != JsonValueKind.Number))
        {
            throw new InvalidOperationException($"The golden gives {output} as {golden}, not four numbers.");
        }

        return golden.EnumerateArray().Select(component => component.GetDouble()).ToArray();
    }

    private static double Relative(double absolute, double goldenMagnitude)
    {
        return goldenMagnitude != 0.0 ? absolute / goldenMagnitude : double.NaN;
    }

    private static double Scalar(object computed, string output)
    {
        return computed is double value
            ? value
            : throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not a number.");
    }

    private static double Scalar(JsonElement golden, string output)
    {
        return golden.ValueKind == JsonValueKind.Number
            ? golden.GetDouble()
            : throw new InvalidOperationException($"The golden gives {output} as {golden.ValueKind}, not a number.");
    }

    // The components of an array output of any length and of its golden, of the same length
    private static (double[] Computed, double[] Golden) Components(object computed, JsonElement golden, string output)
    {
        var c = computed as double[] ??
                throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not numbers.");
        if (golden.ValueKind != JsonValueKind.Array || golden.EnumerateArray().Any(component => component.ValueKind != JsonValueKind.Number))
        {
            throw new InvalidOperationException($"The golden gives {output} as {golden}, not numbers.");
        }

        var g = golden.EnumerateArray().Select(component => component.GetDouble()).ToArray();
        return g.Length == c.Length
            ? (c, g)
            : throw new InvalidOperationException($"The solver gives {output} as {c.Length} numbers and the golden as {g.Length}.");
    }

    private static double[] Vector(object computed, string output)
    {
        return computed is double[] { Length: 3 } vector
            ? vector
            : throw new InvalidOperationException($"The solver gives {output} as {computed?.GetType().Name ?? "null"}, not three numbers.");
    }

    private static double[] Vector(JsonElement golden, string output)
    {
        if (golden.ValueKind != JsonValueKind.Array || golden.GetArrayLength() != 3 ||
            golden.EnumerateArray().Any(component => component.ValueKind != JsonValueKind.Number))
        {
            throw new InvalidOperationException($"The golden gives {output} as {golden}, not three numbers.");
        }

        return golden.EnumerateArray().Select(component => component.GetDouble()).ToArray();
    }
}
