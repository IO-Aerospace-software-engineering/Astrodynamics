// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)
namespace IO.Astrodynamics.Ssa;

/// <summary>
/// What an encounter does of the error of the density of the air, which two objects of one atmosphere share.
/// </summary>
public enum CommonAtmosphereError
{
    /// <summary>Not known for an object (<see cref="OrbitalParameters.StateVector.AtmosphereError"/> is null): the errors of the two objects
    /// are taken as independent. In low orbit the probability can then be too high or too low.</summary>
    NotKnown,

    /// <summary>Known to be none: the air moves one of the two at least by nothing, or they fly in two atmospheres.</summary>
    None,

    /// <summary>Counted once for the two objects, as it is shared. When one covariance alone is known, left out of it: nothing says that
    /// the other object does not have the same error.</summary>
    Counted
}
