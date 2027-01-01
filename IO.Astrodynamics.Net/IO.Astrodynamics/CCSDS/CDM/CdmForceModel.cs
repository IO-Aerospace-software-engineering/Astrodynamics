// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using IO.Astrodynamics.Atmosphere;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.Propagator.Variational;
using IO.Astrodynamics.SolarSystemObjects;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The force model of an RK7(8) propagation in the words of the CDM metadata (CCSDS 508.0-B-1, §3.3:
/// <c>GRAVITY_MODEL</c>, <c>ATMOSPHERIC_MODEL</c>, <c>N_BODY_PERTURBATIONS</c>, <c>SOLAR_RAD_PRESSURE</c>, <c>EARTH_TIDES</c>), from the
/// forces the propagation actually used (step 10, E5), and <c>INTRACK_THRUST</c>, which it never models (#684).
/// </summary>
/// <param name="GravityModel">The gravity of the central body: <c>EGM2008: nD nO</c> for the harmonics of EGM2008 to
/// degree and order n with its own constants (the Earth's default), <c>GEOPOTENTIAL: nD nO</c> for other harmonics, as
/// in the example of CCSDS 508.0-B-1, §3.3 (<c>EGM-96: 36D 36O</c>; verified by S. Guillet, 2026-10-23), and
/// <c>POINT-MASS: 0D 0O</c> otherwise.</param>
/// <param name="AtmosphericModel">The atmosphere of the drag, <c>NONE</c> without drag.</param>
/// <param name="NBodyPerturbations">The third bodies, comma-separated, <c>NONE</c> without any.</param>
/// <param name="SolarRadiationPressure">Whether solar radiation pressure was modeled.</param>
/// <param name="EarthTides">Whether the tides of the solid Earth were modeled: those of the gravity model of the Earth (the
/// ocean tides never are).</param>
internal sealed record CdmForceModel(string GravityModel, string AtmosphericModel, string NBodyPerturbations,
    bool SolarRadiationPressure, bool EarthTides)
{
    /// <summary>
    /// Whether in-track thrust modeling was used (CCSDS 508.0-B-1 Cor. 2, Table 3-3, <c>INTRACK_THRUST</c>): never, the
    /// forces of an RK7(8) propagation holding no thrust model; an impulsive maneuver it executed is no thrust model in that
    /// sense, and the CDM has no keyword for it (#684).
    /// </summary>
    internal bool IntrackThrust => false;

    // The form "model: nD nO" of the standard's example, the only one some readers take; an underscore is a blank
    // (CCSDS 502.0-B-3, 7.5.9). POINT MASS before 13.4.0
    private const string PointMass = "POINT-MASS: 0D 0O";

    /// <summary>
    /// The force model of the dynamics of a propagation, its central body being <paramref name="dynamics"/>' observer.
    /// </summary>
    internal static CdmForceModel From(PropagationDynamics dynamics)
    {
        var forces = dynamics.Forces;
        int centralId = dynamics.Observer.NaifId;

        var central = forces.OfType<GravitationalAcceleration>().FirstOrDefault(g => g.CelestialItem.NaifId == centralId);
        string gravity = central?.Field is GeopotentialGravitationalField geopotential
            ? string.Create(CultureInfo.InvariantCulture,
                $"{geopotential.ModelName ?? "GEOPOTENTIAL"}: {geopotential.MaxDegree}D {geopotential.MaxDegree}O")
            : PointMass;

        var drag = forces.OfType<AtmosphericDrag>().FirstOrDefault();
        string atmosphere = drag?.Atmosphere is { } model ? AtmosphereName(model) : "NONE";

        var bodies = new List<string>();
        foreach (var force in forces)
        {
            string? name = force switch
            {
                ThirdBodyPerturbation thirdBody => thirdBody.PerturbingBody.Name,
                GravitationalAcceleration gravityOf when gravityOf.CelestialItem.NaifId != centralId =>
                    gravityOf.CelestialItem.Name,
                _ => null
            };
            if (name != null && !bodies.Contains(name.ToUpperInvariant()))
            {
                bodies.Add(name.ToUpperInvariant());
            }
        }

        return new CdmForceModel(gravity, atmosphere, bodies.Count > 0 ? string.Join(", ", bodies) : "NONE",
            forces.OfType<SolarRadiationPressure>().Any(),
            centralId == PlanetsAndMoons.Earth.NaifId && central?.Field is GeopotentialGravitationalField { HasTides: true });
    }

    private static string AtmosphereName(IAtmosphericModel model) => model switch
    {
        Nrlmsise00Model => "NRLMSISE-00",
        EarthStandardAtmosphere => "US STANDARD ATMOSPHERE 1976",
        MarsStandardAtmosphere => "MARS STANDARD ATMOSPHERE",
        _ => model.GetType().Name.ToUpperInvariant()
    };
}
