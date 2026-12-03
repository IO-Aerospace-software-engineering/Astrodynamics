// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using IO.Astrodynamics.ConformanceRunner.Models;

namespace IO.Astrodynamics.ConformanceRunner.Utilities;

/// <summary>
/// What a case declares and the runner uses, for the log of the report (#456): its frame (spec.md section 2: "Runners
/// must honour that declaration and log it in the report"), its ephemeris kernel, checked (section 10: "log which
/// kernel they actually used and fail loudly if it does not match the declared value"), and its kernels, a binary
/// kernel with its internal name read from the file (section 10.1).
/// </summary>
/// <remarks>
/// The declared ephemeris kernel is a file of the suite's <c>data/</c>. A case that lists it in <c>inputs.kernels</c>
/// loads it from there (<see cref="CaseKernels"/>); otherwise the runner's set must hold a file of that name, with the
/// content of the suite's file when the suite holds it (the conformance job gives the runner the suite's
/// <c>data/</c>, so the file itself).
/// </remarks>
public sealed class CaseLog
{
    private readonly string _suitePath;
    private readonly string _kernelsPath;
    private readonly Dictionary<string, string> _hashes = new(StringComparer.Ordinal);

    /// <param name="suitePath">Root of the conformance suite.</param>
    /// <param name="kernelsPath">The runner's set of kernels, the directory it loads before the cases.</param>
    public CaseLog(string suitePath, string kernelsPath)
    {
        _suitePath = suitePath;
        _kernelsPath = kernelsPath;
    }

    /// <summary>
    /// The log of a case: <c>frame ICRF; ephemeris_kernel de440s.bsp; kernels earth_latest_high_prec.bpc (internal name
    /// earth_000101_270122_261026.bpc), gm_de440.tpc</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The case declares an ephemeris kernel the runner does not use, or a
    /// kernel that is missing or a Git LFS pointer: the case is an ERROR naming it.</exception>
    /// <exception cref="ArgumentException">A kernel is not a file name of the suite's <c>data/</c>.</exception>
    public string Describe(CaseInput caseInput)
    {
        var kernels = InputParser.ParseKernels(caseInput.Inputs);
        string frame = caseInput.Metadata?.ReferenceFrame ?? "none";
        string ephemeris = EphemerisKernel(caseInput.Metadata?.EphemerisKernel, kernels);
        string labels = kernels.Count == 0 ? "none" : string.Join(", ", kernels.Select(k => CaseKernels.Label(_suitePath, k)));
        return $"frame {frame}; ephemeris_kernel {ephemeris}; kernels {labels}";
    }

    // The declared ephemeris kernel, checked against the files the runner uses
    private string EphemerisKernel(string declared, IReadOnlyCollection<string> kernels)
    {
        if (string.IsNullOrEmpty(declared))
        {
            throw new InvalidOperationException("The case declares no metadata.ephemeris_kernel (spec.md section 10).");
        }

        if (declared == "none" || kernels.Contains(declared))
        {
            return declared;
        }

        if (declared != Path.GetFileName(declared) || declared.StartsWith('.'))
        {
            throw new InvalidOperationException(
                $"The ephemeris kernel '{declared}' the case declares is not a file name of the suite's data/ (spec.md section 10).");
        }

        var used = new FileInfo(Path.Combine(_kernelsPath, declared));
        if (!used.Exists)
        {
            throw new InvalidOperationException(
                $"The case declares the ephemeris kernel {declared}, which the runner's kernels ({_kernelsPath}) do not hold (spec.md section 10).");
        }

        var suiteFile = new FileInfo(Path.Combine(_suitePath, "data", declared));
        if (suiteFile.Exists && !SameContent(used, suiteFile))
        {
            throw new InvalidOperationException(
                $"The ephemeris kernel {declared} of the runner's kernels ({used.FullName}) is not the file of the suite's data/ the case declares (spec.md section 10).");
        }

        return declared;
    }

    // Whether two files have the same content: the same path, or the same length and SHA-256 (each hashed once)
    private bool SameContent(FileInfo a, FileInfo b)
    {
        if (SpiceApi.IsSameOrInside(a.FullName, b.FullName))
        {
            return true;
        }

        SuiteDataFile.EnsureContent(b.FullName);
        return a.Length == b.Length && Hash(a) == Hash(b);
    }

    private string Hash(FileInfo file)
    {
        if (!_hashes.TryGetValue(file.FullName, out var hash))
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            _hashes[file.FullName] = hash;
        }

        return hash;
    }
}
