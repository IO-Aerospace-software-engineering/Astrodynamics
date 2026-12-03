using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// The schemas of the suite: a case is validated against <c>schemas/&lt;schema_version&gt;/</c> of its own
/// <c>schema_version</c> (README.md step 5, spec.md section 9; before #456, always against <c>schemas/v1</c>), and the
/// report against <c>schemas/v1/runner-report.schema.json</c> (README.md step 6, #345).
/// </summary>
/// <remarks>
/// A schema the suite does not hold, or cannot be read, makes the validation fail with a message naming it: a case is
/// then an ERROR, and the report is not written. Before #456 a missing schema was skipped with a warning.
/// </remarks>
public class SchemaValidator
{
    /// <summary>The version of the schema of the report, the one the suite's README names.</summary>
    public const string ReportSchemaVersion = "v1";

    // A version is a directory of schemas/: v followed by digits, so that the version names no other path
    private static readonly Regex VersionPattern = new("^v[0-9]+$", RegexOptions.CultureInvariant);

    private readonly string _schemasPath;
    private readonly Dictionary<string, (JsonSchema Schema, string Error)> _schemas = new(StringComparer.Ordinal);

    public SchemaValidator(string conformanceTestsPath)
    {
        _schemasPath = Path.Combine(conformanceTestsPath, "schemas");
    }

    /// <summary>
    /// Validates a YAML inputs document (converted to JSON) against the case schema of its <c>schema_version</c>.
    /// Returns null if valid, or an error message string if invalid.
    /// </summary>
    /// <param name="yamlContent">The text of <c>inputs.yaml</c>.</param>
    /// <param name="version">The <c>schema_version</c> of the case, once read; null before.</param>
    public string ValidateInputs(string yamlContent, out string version)
    {
        version = null;
        var jsonNode = YamlToJsonNode(yamlContent);
        if (jsonNode == null)
            return "Failed to convert YAML inputs to JSON";

        var node = jsonNode is JsonObject document ? document["schema_version"] : null;
        string declared = node is JsonValue value && value.TryGetValue(out string text) ? text : null;
        if (declared == null || !VersionPattern.IsMatch(declared))
        {
            return $"Schema validation failed for case input: schema_version is {(node == null ? "missing" : node.ToJsonString())}, " +
                   "not the name of a directory of the suite's schemas/ (v1, v2, ...).";
        }

        version = declared;
        return Evaluate(jsonNode, version, "case.schema.json", "case input");
    }

    /// <summary>
    /// Validates an expected-result JSON file against the expected schema of <paramref name="version"/>, the
    /// <c>schema_version</c> of its case.
    /// Returns null if valid, or an error message string if invalid.
    /// </summary>
    public string ValidateExpected(string jsonContent, string version)
    {
        JsonNode jsonNode;
        try
        {
            jsonNode = JsonNode.Parse(jsonContent, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
        }
        catch (JsonException ex)
        {
            return $"Invalid JSON in expected result: {ex.Message}";
        }

        if (jsonNode == null)
            return "Expected result JSON is null";

        return Evaluate(jsonNode, version, "expected.schema.json", "expected result");
    }

    /// <summary>
    /// Validates the text of a runner report against <c>schemas/v1/runner-report.schema.json</c> (#345).
    /// Returns null if valid, or an error message string if invalid.
    /// </summary>
    public string ValidateReport(string jsonContent)
    {
        JsonNode jsonNode;
        try
        {
            jsonNode = JsonNode.Parse(jsonContent);
        }
        catch (JsonException ex)
        {
            return $"Invalid JSON in the runner report: {ex.Message}";
        }

        return jsonNode == null
            ? "The runner report is null"
            : Evaluate(jsonNode, ReportSchemaVersion, "runner-report.schema.json", "runner report");
    }

    private string Evaluate(JsonNode jsonNode, string version, string file, string documentType)
    {
        var (schema, error) = Schema(version, file);
        return schema == null
            ? $"Schema validation failed for {documentType}: {error}"
            : EvaluateAgainstSchema(jsonNode, schema, documentType);
    }

    // The schema of a version, read once; the reason it cannot be read otherwise
    private (JsonSchema Schema, string Error) Schema(string version, string file)
    {
        string key = $"{version}/{file}";
        lock (_schemas)
        {
            if (!_schemas.TryGetValue(key, out var entry))
            {
                entry = LoadSchema(Path.Combine(_schemasPath, version, file), $"schemas/{key}");
                _schemas[key] = entry;
            }

            return entry;
        }
    }

    private static string EvaluateAgainstSchema(JsonNode jsonNode, JsonSchema schema, string documentType)
    {
        var options = new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        };

        var result = schema.Evaluate(jsonNode, options);
        if (result.IsValid)
            return null;

        var errors = CollectErrors(result);
        if (errors.Count == 0)
            return $"Schema validation failed for {documentType} (no details available)";

        return $"Schema validation failed for {documentType}: {string.Join("; ", errors.Take(5))}";
    }

    private static List<string> CollectErrors(EvaluationResults results)
    {
        var errors = new List<string>();

        if (results.HasErrors && results.Errors != null)
        {
            foreach (var kvp in results.Errors)
            {
                errors.Add($"{results.InstanceLocation}: {kvp.Key} - {kvp.Value}");
            }
        }

        if (results.HasDetails)
        {
            foreach (var detail in results.Details)
            {
                errors.AddRange(CollectErrors(detail));
            }
        }

        return errors;
    }

    /// <summary>
    /// Loads a JSON Schema file; the reason it cannot, a missing file or invalid JSON, otherwise.
    /// </summary>
    private static (JsonSchema Schema, string Error) LoadSchema(string path, string name)
    {
        if (!File.Exists(path))
        {
            return (null, $"the suite has no {name}.");
        }

        try
        {
            var text = File.ReadAllText(path);
            var readerOptions = new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            };
            using var doc = JsonDocument.Parse(text, readerOptions);
            var cleanJson = JsonSerializer.Serialize(doc.RootElement);
            return (JsonSchema.FromText(cleanJson), null);
        }
        catch (Exception ex)
        {
            return (null, $"{name} cannot be read: {ex.Message}");
        }
    }

    /// <summary>
    /// Converts YAML content to a JsonNode by deserializing YAML to an object tree
    /// and then recursively converting to JsonNode with proper type inference.
    /// YamlDotNet deserializes all scalars as strings when targeting object, so we
    /// must detect numeric, boolean, and null values ourselves.
    /// </summary>
    private static JsonNode YamlToJsonNode(string yamlContent)
    {
        try
        {
            var yamlDeserializer = new YamlDotNet.Serialization.DeserializerBuilder()
                .Build();

            var yamlObject = yamlDeserializer.Deserialize<object>(yamlContent);
            return ConvertToJsonNode(yamlObject);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static JsonNode ConvertToJsonNode(object value)
    {
        if (value == null)
            return null;

        if (value is Dictionary<object, object> dict)
        {
            var obj = new JsonObject();
            foreach (var kvp in dict)
            {
                obj[kvp.Key.ToString()] = ConvertToJsonNode(kvp.Value);
            }
            return obj;
        }

        if (value is List<object> list)
        {
            var arr = new JsonArray();
            foreach (var item in list)
            {
                arr.Add(ConvertToJsonNode(item));
            }
            return arr;
        }

        if (value is string s)
        {
            // Try to infer the proper JSON type from the string value
            if (s == "null" || s == "~")
                return null;
            if (s == "true")
                return JsonValue.Create(true);
            if (s == "false")
                return JsonValue.Create(false);
            if (double.TryParse(s, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var d))
            {
                // Preserve integer vs float distinction
                if (s.IndexOf('.') < 0 && s.IndexOf('e') < 0 && s.IndexOf('E') < 0
                    && long.TryParse(s, out var l))
                    return JsonValue.Create(l);
                return JsonValue.Create(d);
            }
            return JsonValue.Create(s);
        }

        // Fallback for other types (int, double, bool already resolved by some YAML configs)
        if (value is bool b)
            return JsonValue.Create(b);
        if (value is int i)
            return JsonValue.Create(i);
        if (value is long lg)
            return JsonValue.Create(lg);
        if (value is double db)
            return JsonValue.Create(db);
        if (value is float f)
            return JsonValue.Create(f);

        return JsonValue.Create(value.ToString());
    }
}
