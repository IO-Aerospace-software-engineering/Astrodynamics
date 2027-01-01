// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
using System;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Body.Spacecraft;
using IO.Astrodynamics.OrbitalParameters;
using IO.Astrodynamics.Propagator.Forces;
using IO.Astrodynamics.SolarSystemObjects;
using Vector3 = IO.Astrodynamics.Math.Vector3;

namespace IO.Astrodynamics.Propagator.Forces;

/// <summary>
/// Albedo radiation pressure force model using a Lambertian sphere approximation.
/// Models the perturbation from sunlight reflected off a celestial body onto a spacecraft.
/// </summary>
/// <remarks>
/// The state partials take the default central differences of <see cref="ForceBase"/>: no published derivative of this
/// model was found, and the default path is within 4.7e-11 of Ridders' reference at the four reference states (relative
/// to the albedo block, 5.6e-19 of the point-mass block), relative to the Earth as relative to the Sun, the step being
/// scaled by the distance to the reflecting body. ∂a/∂Cr is exact, the acceleration being linear in Cr.
/// </remarks>
public class AlbedoRadiationPressure : ForceBase
{
    private readonly Spacecraft _spacecraft;

    // The area-to-mass ratio divides by the total mass of the spacecraft (#813)
    internal override Spacecraft MassDivisor => _spacecraft;

    private readonly CelestialBody _reflectingBody;
    private readonly CelestialBody _sun = Stars.SunBody;
    private readonly double _albedo;
    private readonly double _luminosityTerm;
    private readonly double _bodyRadius;

    /// <summary>
    /// Lambertian geometric factor: 2 / (3 * pi)
    /// </summary>
    private static readonly double LambertianFactor = 2.0 / (3.0 * System.Math.PI);

    public AlbedoRadiationPressure(Spacecraft spacecraft, CelestialBody reflectingBody)
    {
        _spacecraft = spacecraft ?? throw new ArgumentNullException(nameof(spacecraft));
        _reflectingBody = reflectingBody ?? throw new ArgumentNullException(nameof(reflectingBody));

        if (reflectingBody.Albedo <= 0.0)
            throw new ArgumentException(
                $"Reflecting body '{reflectingBody.Name}' must have a positive albedo (got {reflectingBody.Albedo}). " +
                "Set albedo in the CelestialBody constructor.",
                nameof(reflectingBody));

        _albedo = reflectingBody.Albedo;
        _luminosityTerm = Constants.SolarMeanRadiativeLuminosity / (4.0 * System.Math.PI * Constants.SpeedOfLight);
        _bodyRadius = reflectingBody.EquatorialRadius;
    }

    public override Vector3 Apply(StateVector stateVector)
    {
        return Apply(stateVector, ForceEvaluationContext.FromSpacecraft(_spacecraft));
    }

    internal override bool DependsOnVelocity => false;

    internal override ForceParameters Parameters => ForceParameters.ReflectivityCoefficient;

    /// <summary>
    /// The distance to the reflecting body, on which the acceleration varies: the step of the default central
    /// differences does not then depend on the observer of the state (|r| in the geocentric mode, bit for bit).
    /// </summary>
    private protected override double PositionStepScale(StateVector stateVector)
    {
        return (stateVector.ToStateVector().Position - GeometricPosition(_reflectingBody, stateVector)).Magnitude();
    }

    /// <summary>
    /// Albedo acceleration with the mass and the reflectivity coefficient of <paramref name="context"/>.
    /// </summary>
    internal override Vector3 Apply(StateVector stateVector, in ForceEvaluationContext context)
    {
        // Geometric Sun and reflecting body positions relative to the observer
        var sunFromObserver = GeometricPosition(_sun, stateVector);
        var bodyFromObserver = GeometricPosition(_reflectingBody, stateVector);

        var scPosition = stateVector.ToStateVector().Position;

        // Vector from body center to spacecraft
        var bodyToSc = scPosition - bodyFromObserver;
        double rSc = bodyToSc.Magnitude();

        if (rSc < 1.0) return Vector3.Zero; // Avoid singularity

        // Vector from body center to Sun
        var bodyToSun = sunFromObserver - bodyFromObserver;
        double rSun = bodyToSun.Magnitude();

        if (rSun < 1.0) return Vector3.Zero; // Avoid singularity

        // Phase angle: angle at reflecting body between Sun and spacecraft directions
        double phi = bodyToSun.Angle(bodyToSc);

        // Lambertian visibility factor: (pi - phi) * cos(phi) + sin(phi)
        // Naturally goes to zero as phi -> pi (spacecraft on dark side)
        double lambertianVisibility = (System.Math.PI - phi) * System.Math.Cos(phi) + System.Math.Sin(phi);

        if (lambertianVisibility <= 0.0) return Vector3.Zero;

        // Area/mass ratio (dynamic mass)
        double areaMassRatio = _spacecraft.SolarRadiationArea / context.TotalMass;

        // Full acceleration magnitude:
        // a = (L_sun / (4*pi*c)) * alpha * Cr * (A/m) * (2/(3*pi)) * (R_body/r_sun)^2 * [(pi-phi)*cos(phi)+sin(phi)] / r_sc^2
        double bodyRadiusOverRSun = _bodyRadius / rSun;
        double acceleration = _luminosityTerm * _albedo * context.ReflectivityCoefficient * areaMassRatio
                              * LambertianFactor
                              * bodyRadiusOverRSun * bodyRadiusOverRSun
                              * lambertianVisibility
                              / (rSc * rSc);

        // Direction: radially outward from reflecting body (cannonball model)
        var direction = bodyToSc / rSc;

        return direction * acceleration;
    }
}
