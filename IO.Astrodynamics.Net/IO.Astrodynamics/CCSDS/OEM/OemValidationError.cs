// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Severity level for OEM validation issues.
/// </summary>
public enum OemValidationSeverity
{
    /// <summary>
    /// Validation error - data is invalid and cannot be used reliably.
    /// </summary>
    Error,

    /// <summary>
    /// Validation warning - data may have issues but can still be processed.
    /// </summary>
    Warning,

    /// <summary>
    /// Informational message - data is valid but has noteworthy characteristics.
    /// </summary>
    Info
}

/// <summary>
/// Represents a single validation error or warning for an OEM document.
/// </summary>
public sealed class OemValidationError
{
    /// <summary>
    /// Gets the severity level of this validation issue.
    /// </summary>
    public OemValidationSeverity Severity { get; }

    /// <summary>
    /// Gets the error code for this validation issue.
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// Gets the human-readable message describing the issue.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Gets the path to the element that caused the issue (e.g., "Data.StateVector.X").
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Creates a new validation error.
    /// </summary>
    public OemValidationError(OemValidationSeverity severity, string code, string message, string path)
    {
        Severity = severity;
        Code = code ?? throw new ArgumentNullException(nameof(code));
        Message = UntrustedXml.Shorten(message ?? throw new ArgumentNullException(nameof(message)));
        Path = path ?? throw new ArgumentNullException(nameof(path));
    }

    /// <summary>
    /// Creates an error-level validation issue.
    /// </summary>
    public static OemValidationError Error(string code, string message, string path) =>
        new(OemValidationSeverity.Error, code, message, path);

    /// <summary>
    /// Creates a warning-level validation issue.
    /// </summary>
    public static OemValidationError Warning(string code, string message, string path) =>
        new(OemValidationSeverity.Warning, code, message, path);

    /// <summary>
    /// Creates an info-level validation issue.
    /// </summary>
    public static OemValidationError Info(string code, string message, string path) =>
        new(OemValidationSeverity.Info, code, message, path);

    /// <summary>The severity, the code, the message and the place of the issue.</summary>
    public override string ToString() => $"[{Severity}] {Code}: {Message} (at {Path})";
}
