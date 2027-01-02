// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

namespace IO.Astrodynamics.Propagator.Variational;

/// <summary>
/// A force model parameter of the variational equations: a column of the sensitivity Ψ
/// (<see cref="PropagationSolution.GetParameterSensitivity"/>), or a consider parameter of the extended covariance
/// (<see cref="PropagationSolution.GetExtendedCovariance"/>).
/// </summary>
public enum ForceParameter
{
    /// <summary>The drag coefficient Cd (<see cref="Body.Spacecraft.Spacecraft.DragCoefficient"/>), dimensionless.</summary>
    DragCoefficient,

    /// <summary>
    /// The reflectivity coefficient Cr (<see cref="Body.Spacecraft.Spacecraft.SolarRadiationCoefficient"/>), dimensionless,
    /// shared by solar radiation, albedo and thermal radiation pressure.
    /// </summary>
    ReflectivityCoefficient,

    /// <summary>
    /// The density of the air that the drag takes, relative to that of the atmospheric model: 1 is the model. A consider parameter
    /// only: its column of Ψ is that of Cd times Cd, so <see cref="PropagationSolution.GetParameterSensitivity"/> does not repeat it.
    /// </summary>
    AtmosphericDensity
}
