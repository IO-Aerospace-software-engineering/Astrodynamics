using System.Collections.Generic;

namespace IO.Astrodynamics.ConformanceRunner.Models;

/// <summary>
/// The inputs of an <c>oem</c> case (spec.md section 17), but those of the propagation and of the maneuvers of an export,
/// which are the inputs of a <c>propagator</c> and of a <c>maneuver</c> case.
/// </summary>
public class OemInputs
{
    /// <summary>Decode the fields of an OEM.</summary>
    public const string Decode = "decode";

    /// <summary>Give the states of an OEM at samples.</summary>
    public const string Interpolate = "interpolate";

    /// <summary>Write the OEM of a propagation, read it back.</summary>
    public const string Export = "export";

    public string Operation { get; set; }

    /// <summary>The text form (KVN) of the OEM next to <c>inputs.yaml</c> (decode, interpolate).</summary>
    public string OemFile { get; set; }

    /// <summary>The XML form of the same OEM next to <c>inputs.yaml</c> (decode, interpolate).</summary>
    public string XmlFile { get; set; }

    /// <summary>The instants asked (interpolate).</summary>
    public List<string> Samples { get; set; }

    /// <summary>The time between two states of the document, s (export).</summary>
    public double OutputStepS { get; set; }

    /// <summary>The frame of the document, <c>ICRF</c> or <c>EME2000</c> (export).</summary>
    public string ReferenceFrame { get; set; }

    /// <summary>The samples, TT seconds from the start (export).</summary>
    public List<double> SamplesS { get; set; }

    /// <summary>Whether the propagation has a chain of maneuvers (export).</summary>
    public bool HasManeuvers { get; set; }

    /// <summary>The 6x6 covariance at the start in the RTN of the initial state, km and km/s, 21 numbers; null when the case
    /// has none (export).</summary>
    public double[] InitialCovarianceRtn { get; set; }

    /// <summary>The states of the document whose covariance is asked, TT seconds from the start; null when the case gives no
    /// covariance (export).</summary>
    public List<double> CovarianceSamplesS { get; set; }
}
