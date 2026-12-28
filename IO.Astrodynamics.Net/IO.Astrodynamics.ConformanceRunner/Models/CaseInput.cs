using System.Collections.Generic;
using YamlDotNet.Serialization;

namespace IO.Astrodynamics.ConformanceRunner.Models;

public class CaseInput
{
    [YamlMember(Alias = "id")]
    public string Id { get; set; }

    [YamlMember(Alias = "schema_version")]
    public string SchemaVersion { get; set; }

    [YamlMember(Alias = "version")]
    public string Version { get; set; }

    [YamlMember(Alias = "category")]
    public string Category { get; set; }

    [YamlMember(Alias = "created")]
    public string Created { get; set; }

    [YamlMember(Alias = "description")]
    public string Description { get; set; }

    [YamlMember(Alias = "metadata")]
    public CaseMetadata Metadata { get; set; }

    [YamlMember(Alias = "inputs")]
    public Dictionary<string, object> Inputs { get; set; }

    [YamlMember(Alias = "tolerances_override")]
    public Dictionary<string, TolerancePair> TolerancesOverride { get; set; }

    /// <summary>
    /// The directory of the case, where the files its inputs name next to <c>inputs.yaml</c> lie (the CDM of a
    /// <c>cdm</c> case); set by the runner, null for a case built otherwise.
    /// </summary>
    [YamlIgnore]
    public string Directory { get; set; }
}

public class CaseMetadata
{
    [YamlMember(Alias = "ephemeris_kernel")]
    public string EphemerisKernel { get; set; }

    [YamlMember(Alias = "reference_frame")]
    public string ReferenceFrame { get; set; }

    [YamlMember(Alias = "time_scale")]
    public string TimeScale { get; set; }
}

public class KeplerianOrbit
{
    public string Type { get; set; }
    public double AKm { get; set; }
    public double E { get; set; }
    public double IDeg { get; set; }
    public double RaanDeg { get; set; }
    public double ArgpDeg { get; set; }
    public double MaDeg { get; set; }
}

public class StateVectorOrbit
{
    public string Type { get; set; }
    public double[] PositionKm { get; set; }
    public double[] VelocityKmS { get; set; }
}

public class TleOrbit
{
    public string Type { get; set; }
    public string Name { get; set; }
    public string Line1 { get; set; }
    public string Line2 { get; set; }
}

public class FieldOfView
{
    public double HalfAngleDeg { get; set; }
    public double[] AxisBody { get; set; }
}

public class EclipseInputs
{
    public string Epoch { get; set; }
    public object Orbit { get; set; }
    public SearchWindow SearchWindow { get; set; }
    public string OccultingBody { get; set; }
    public string LightSource { get; set; }

    /// <summary>The GM of the two-body trajectory, km³/s² (spec.md section 12.2); null when the case gives none.</summary>
    public double? GmKm3S2 { get; set; }

    /// <summary>
    /// The occulting bodies of the second branch (002 to 006, spec.md section 12.2); null for the first branch, which
    /// gives <see cref="OccultingBody"/>.
    /// </summary>
    public List<string> OccultingBodies { get; set; }

    /// <summary>The light time of the second branch: <c>none</c> or <c>cn</c>.</summary>
    public string LightTime { get; set; }
}

public class TriadInputs
{
    public string Epoch { get; set; }
    public object Orbit { get; set; }
    public string PrimaryTarget { get; set; }
    public string SecondaryTarget { get; set; }
    public double[] PrimaryBodyVector { get; set; }
    public double[] SecondaryBodyVector { get; set; }
    public FieldOfView FieldOfView { get; set; }
}

public class SearchWindow
{
    public string Start { get; set; }
    public string End { get; set; }
}

public class SpacecraftInputs
{
    public double MassKg { get; set; }
    public double? MaxMassKg { get; set; }
    public double SectionalAreaM2 { get; set; }
    public double DragCoefficient { get; set; }
    public double RadiationPressureCoefficient { get; set; }
}

public class PropagatorInputs
{
    public string Epoch { get; set; }
    public object Orbit { get; set; }
    public SearchWindow PropagationWindow { get; set; }
    public string CentralBody { get; set; }
    public int GeopotentialDegree { get; set; }
    public string GeopotentialModel { get; set; }
    public List<string> PerturbationBodies { get; set; }
    public PropagatorForceModel ForceModel { get; set; }
    public SpacecraftInputs Spacecraft { get; set; }
    public double StepSizeS { get; set; }

    /// <summary>The burn made between the start of the window and the date of the state; null when the case has none.</summary>
    public BurnInputs Burn { get; set; }
}

/// <summary>
/// The burn of a propagator case (spec.md section 12.1): an impulse whose state is that of the object without it.
/// </summary>
public class BurnInputs
{
    public string Epoch { get; set; }

    /// <summary>The three components of the delta-V in ICRF, km/s.</summary>
    public double[] DeltaVKmS { get; set; }
}

/// <summary>
/// The non-gravitational forces of a propagator case (spec.md section 12.1): each is off (<c>false</c> in the case) or
/// the object that defines it.
/// </summary>
public class PropagatorForceModel
{
    /// <summary>The atmospheric drag; null when the case has none.</summary>
    public DragInputs Drag { get; set; }

    /// <summary>The solar radiation pressure; null when the case has none.</summary>
    public SrpInputs Srp { get; set; }
}

/// <summary>
/// The atmospheric drag of a propagator case (spec.md section 12.1): an atmosphere model at constant space weather.
/// </summary>
public class DragInputs
{
    /// <summary>The atmosphere model; <c>NRLMSISE-00</c>, the only one of the suite.</summary>
    public string Model { get; set; }

    /// <summary>F10.7 of the previous day, sfu.</summary>
    public double F107Sfu { get; set; }

    /// <summary>The 81-day centred mean of F10.7, sfu.</summary>
    public double F107aSfu { get; set; }

    /// <summary>The daily Ap.</summary>
    public double Ap { get; set; }
}

/// <summary>
/// The solar radiation pressure of a propagator case (spec.md section 12.1): a cannonball with the shadows of its
/// occulters.
/// </summary>
public class SrpInputs
{
    /// <summary>The bodies whose shadows the case models, by name.</summary>
    public List<string> ShadowBodies { get; set; }
}

public class BspSourceOrbit
{
    public string Type { get; set; }
    public int NaifId { get; set; }
    public string Filename { get; set; }
    public string Aberration { get; set; }
}

public class TrackingDataInputs
{
    public string Epoch { get; set; }
    public object Orbit { get; set; }
    public SearchWindow SearchWindow { get; set; }
    public double StepSizeS { get; set; }
    public string OccultingBody { get; set; }
    public LocationInput Location { get; set; }
}

public class LocationInput
{
    public string ReferenceFrame { get; set; }
    public double LatitudeDeg { get; set; }
    public double LongitudeDeg { get; set; }
    public double HeightKm { get; set; }

    /// <summary>The ellipsoid of the station (spec.md section 12.3); null when the case gives none.</summary>
    public EllipsoidInputs Ellipsoid { get; set; }
}

public class GeosynchronousInputs
{
    public string Epoch { get; set; }
    public string CentralBody { get; set; }
    public double LongitudeDeg { get; set; }
    public double LatitudeDeg { get; set; }

    /// <summary>The GM of the central body, km³/s² (spec.md section 12.5); null when the case gives none.</summary>
    public double? GmKm3S2 { get; set; }

    /// <summary>The declared sidereal period, s (spec.md section 12.5); null when the case gives none.</summary>
    public double? SiderealPeriodS { get; set; }
}
