// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Represents the result of validating an OEM document.
/// </summary>
public sealed class OemValidationResult
{
    private readonly List<OemValidationError> _issues;

    /// <summary>
    /// Gets all validation issues (errors, warnings, and info).
    /// </summary>
    public IReadOnlyList<OemValidationError> Issues => _issues.AsReadOnly();

    /// <summary>
    /// Gets all error-level issues.
    /// </summary>
    public IEnumerable<OemValidationError> Errors =>
        _issues.Where(i => i.Severity == OemValidationSeverity.Error);

    /// <summary>
    /// Gets all warning-level issues.
    /// </summary>
    public IEnumerable<OemValidationError> Warnings =>
        _issues.Where(i => i.Severity == OemValidationSeverity.Warning);

    /// <summary>
    /// Gets all info-level issues.
    /// </summary>
    public IEnumerable<OemValidationError> Infos =>
        _issues.Where(i => i.Severity == OemValidationSeverity.Info);

    /// <summary>
    /// Gets whether the OEM is valid (no errors, warnings are allowed).
    /// </summary>
    public bool IsValid => !Errors.Any();

    /// <summary>
    /// Gets whether the OEM is strictly valid (no errors and no warnings).
    /// </summary>
    public bool IsStrictlyValid => !Errors.Any() && !Warnings.Any();

    /// <summary>
    /// Gets the count of errors.
    /// </summary>
    public int ErrorCount => _issues.Count(i => i.Severity == OemValidationSeverity.Error);

    /// <summary>
    /// Gets the count of warnings.
    /// </summary>
    public int WarningCount => _issues.Count(i => i.Severity == OemValidationSeverity.Warning);

    /// <summary>
    /// Creates a new validation result.
    /// </summary>
    public OemValidationResult()
    {
        _issues = new List<OemValidationError>();
    }

    /// <summary>
    /// Creates a new validation result with the specified issues.
    /// </summary>
    public OemValidationResult(IEnumerable<OemValidationError> issues)
    {
        _issues = issues?.ToList() ?? new List<OemValidationError>();
    }

    /// <summary>
    /// Adds an issue to the validation result.
    /// </summary>
    public void AddIssue(OemValidationError issue)
    {
        _issues.Add(issue);
    }

    /// <summary>
    /// Adds an error to the validation result.
    /// </summary>
    public void AddError(string code, string message, string path)
    {
        _issues.Add(OemValidationError.Error(code, message, path));
    }

    /// <summary>
    /// Adds a warning to the validation result.
    /// </summary>
    public void AddWarning(string code, string message, string path)
    {
        _issues.Add(OemValidationError.Warning(code, message, path));
    }

    /// <summary>
    /// Adds an info message to the validation result.
    /// </summary>
    public void AddInfo(string code, string message, string path)
    {
        _issues.Add(OemValidationError.Info(code, message, path));
    }

    /// <summary>
    /// Creates a successful validation result with no issues.
    /// </summary>
    public static OemValidationResult Success() => new();

    /// <summary>
    /// Creates a failed validation result with a single error.
    /// </summary>
    public static OemValidationResult Failure(string code, string message, string path)
    {
        var result = new OemValidationResult();
        result.AddError(code, message, path);
        return result;
    }

    /// <summary>Whether the message is valid, and its issues.</summary>
    public override string ToString()
    {
        if (IsStrictlyValid)
            return "Validation passed with no issues.";

        if (IsValid)
            return $"Validation passed with {WarningCount} warning(s).";

        return $"Validation failed with {ErrorCount} error(s) and {WarningCount} warning(s).";
    }
}
