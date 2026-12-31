using System.Collections.Generic;

namespace IO.Astrodynamics.ConformanceRunner.Models;

/// <summary>The inputs of an <c>opm</c> case (spec.md section 18).</summary>
public class OpmInputs
{
    /// <summary>Decode the fields of an OPM.</summary>
    public const string Decode = "decode";

    /// <summary>Turn the state, the covariance and the changes of velocity of an OPM to ICRF.</summary>
    public const string ToInertial = "to_inertial";

    /// <summary>Write the OPM of a state and its burns, read it back.</summary>
    public const string Export = "export";

    public string Operation { get; set; }

    /// <summary>The text form (KVN) of the OPM next to <c>inputs.yaml</c> (decode, to_inertial).</summary>
    public string OpmFile { get; set; }

    /// <summary>The XML form of the same OPM next to <c>inputs.yaml</c> (decode, to_inertial).</summary>
    public string XmlFile { get; set; }

    /// <summary>The epoch of the state (export).</summary>
    public string Epoch { get; set; }

    /// <summary>The state in ICRF about the Earth, km and km/s (export).</summary>
    public StateVectorOrbit Orbit { get; set; }

    /// <summary>The 6x6 covariance in the RTN of the state, km and km/s, 21 numbers (export).</summary>
    public double[] CovarianceRtn { get; set; }

    public SpacecraftInputs Spacecraft { get; set; }

    /// <summary>The burns of the message, in order (export).</summary>
    public List<OpmBurnInputs> Maneuvers { get; set; }
}

/// <summary>A burn of an <c>opm</c> export (spec.md section 18.3), as the message says it.</summary>
public class OpmBurnInputs
{
    public string Ignition { get; set; }
    public double DurationS { get; set; }
    public double DeltaMassKg { get; set; }
    public string ReferenceFrame { get; set; }

    /// <summary>The change of velocity on the axes of <see cref="ReferenceFrame"/>, km/s.</summary>
    public double[] DeltaVKmS { get; set; }
}
