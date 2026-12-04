// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Represents the mean Keplerian elements in an OMM message.
/// </summary>
/// <remarks>
/// Mean elements are averaged orbital parameters used with analytical propagators
/// like SGP4/SDP4. Either semi-major axis OR mean motion must be specified.
/// </remarks>
public class MeanElements
{
    /// <summary>
    /// Gets the epoch of the orbital elements.
    /// </summary>
    /// <remarks>
    /// A UTC date read as 23:59:60.f on the eve of a leap second (#616) holds no <see cref="DateTime"/>: this reads the
    /// second before, 23:59:59.f, the UTC label of its instant (<see cref="IO.Astrodynamics.TimeSystem.Time.ToUtc"/>);
    /// <see cref="Omm.GetEpoch"/> gives the instant, and the writer writes it <c>23:59:60.fffffff</c>.
    /// </remarks>
    public DateTime Epoch { get; }

    /// <summary>The TAI instant of an <see cref="Epoch"/> read in a leap second, otherwise null (#616).</summary>
    internal IO.Astrodynamics.TimeSystem.Time? EpochLeapSecond { get; private set; }

    /// <summary>The epoch as a date of a message: its reading and the instant of a leap second.</summary>
    internal CcsdsDate EpochDate => new(Epoch, EpochLeapSecond);

    // The reader's, on the elements it builds: the instant of an EPOCH read in a leap second
    internal MeanElements WithEpochLeapSecond(IO.Astrodynamics.TimeSystem.Time? leapSecond)
    {
        EpochLeapSecond = leapSecond;
        return this;
    }

    /// <summary>
    /// Gets the semi-major axis in kilometers (optional, mutually exclusive with MeanMotion).
    /// </summary>
    public double? SemiMajorAxis { get; }

    /// <summary>
    /// Gets the mean motion in revolutions per day (optional, mutually exclusive with SemiMajorAxis).
    /// </summary>
    public double? MeanMotion { get; }

    /// <summary>
    /// Gets the eccentricity (dimensionless, 0 to less than 1 for elliptical orbits).
    /// </summary>
    public double Eccentricity { get; }

    /// <summary>
    /// Gets the inclination in degrees (0 to 180).
    /// </summary>
    public double Inclination { get; }

    /// <summary>
    /// Gets the right ascension of the ascending node in degrees, in [-360, 360) (angleRange of NDM/XML 4.0.0).
    /// </summary>
    public double RightAscensionOfAscendingNode { get; }

    /// <summary>
    /// Gets the argument of pericenter in degrees, in [-360, 360) (angleRange of NDM/XML 4.0.0).
    /// </summary>
    public double ArgumentOfPericenter { get; }

    /// <summary>
    /// Gets the mean anomaly in degrees, in [-360, 360) (angleRange of NDM/XML 4.0.0).
    /// </summary>
    public double MeanAnomaly { get; }

    /// <summary>
    /// Gets the gravitational parameter (GM) in km³/s² (optional).
    /// </summary>
    public double? GravitationalParameter { get; }

    /// <summary>
    /// Gets optional comments associated with the mean elements.
    /// </summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="MeanElements"/> class with semi-major axis.
    /// </summary>
    /// <param name="epoch">The epoch of the orbital elements.</param>
    /// <param name="semiMajorAxis">The semi-major axis in kilometers.</param>
    /// <param name="eccentricity">The eccentricity.</param>
    /// <param name="inclination">The inclination in degrees.</param>
    /// <param name="rightAscensionOfAscendingNode">The RAAN in degrees.</param>
    /// <param name="argumentOfPericenter">The argument of pericenter in degrees.</param>
    /// <param name="meanAnomaly">The mean anomaly in degrees.</param>
    /// <param name="gravitationalParameter">Optional GM in km³/s².</param>
    /// <param name="comments">Optional comments.</param>
    public MeanElements(
        DateTime epoch,
        double semiMajorAxis,
        double eccentricity,
        double inclination,
        double rightAscensionOfAscendingNode,
        double argumentOfPericenter,
        double meanAnomaly,
        double? gravitationalParameter = null,
        IReadOnlyList<string> comments = null)
    {
        if (!(double.IsFinite(semiMajorAxis) && semiMajorAxis > 0))
            throw new ArgumentOutOfRangeException(nameof(semiMajorAxis), "Semi-major axis must be a finite positive value.");

        ValidateAngles(eccentricity, inclination, rightAscensionOfAscendingNode, argumentOfPericenter, meanAnomaly);
        ValidateGravitationalParameter(gravitationalParameter);

        Epoch = epoch;
        SemiMajorAxis = semiMajorAxis;
        MeanMotion = null;
        Eccentricity = eccentricity;
        Inclination = inclination;
        RightAscensionOfAscendingNode = rightAscensionOfAscendingNode;
        ArgumentOfPericenter = argumentOfPericenter;
        MeanAnomaly = meanAnomaly;
        GravitationalParameter = gravitationalParameter;
        Comments = comments ?? Array.Empty<string>();
    }

    // The elements of a mean motion, the constructor of CreateWithMeanMotion, the one public way to them; the bool tells
    // it from the semi-major axis constructor (public with a useMeanMotion that had to be true before 11.0.0, R22 of #668)
    private MeanElements(
        DateTime epoch,
        double meanMotion,
        double eccentricity,
        double inclination,
        double rightAscensionOfAscendingNode,
        double argumentOfPericenter,
        double meanAnomaly,
        bool useMeanMotion,
        double? gravitationalParameter = null,
        IReadOnlyList<string> comments = null)
    {
        if (!(double.IsFinite(meanMotion) && meanMotion > 0))
            throw new ArgumentOutOfRangeException(nameof(meanMotion), "Mean motion must be a finite positive value.");

        ValidateAngles(eccentricity, inclination, rightAscensionOfAscendingNode, argumentOfPericenter, meanAnomaly);
        ValidateGravitationalParameter(gravitationalParameter);

        Epoch = epoch;
        SemiMajorAxis = null;
        MeanMotion = meanMotion;
        Eccentricity = eccentricity;
        Inclination = inclination;
        RightAscensionOfAscendingNode = rightAscensionOfAscendingNode;
        ArgumentOfPericenter = argumentOfPericenter;
        MeanAnomaly = meanAnomaly;
        GravitationalParameter = gravitationalParameter;
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>
    /// Gets a value indicating whether this instance uses mean motion (true) or semi-major axis (false).
    /// </summary>
    public bool UsesMeanMotion => MeanMotion.HasValue;

    /// <summary>
    /// Creates a new MeanElements instance with semi-major axis.
    /// </summary>
    public static MeanElements CreateWithSemiMajorAxis(
        DateTime epoch,
        double semiMajorAxis,
        double eccentricity,
        double inclination,
        double raan,
        double argOfPericenter,
        double meanAnomaly,
        double? gm = null,
        IReadOnlyList<string> comments = null)
    {
        return new MeanElements(epoch, semiMajorAxis, eccentricity, inclination, raan, argOfPericenter, meanAnomaly, gm, comments);
    }

    /// <summary>
    /// Creates a new MeanElements instance with mean motion.
    /// </summary>
    public static MeanElements CreateWithMeanMotion(
        DateTime epoch,
        double meanMotion,
        double eccentricity,
        double inclination,
        double raan,
        double argOfPericenter,
        double meanAnomaly,
        double? gm = null,
        IReadOnlyList<string> comments = null)
    {
        return new MeanElements(epoch, meanMotion, eccentricity, inclination, raan, argOfPericenter, meanAnomaly, true, gm, comments);
    }

    // Each check is the negation of the admitted range, so that NaN, in no range, is refused, and the half-open ranges
    // also require a finite value (#708: the complement of the range, false for NaN, let NaN and +Infinity through)
    private static void ValidateAngles(double eccentricity, double inclination, double raan, double argOfPericenter, double meanAnomaly)
    {
        if (!(double.IsFinite(eccentricity) && eccentricity >= 0))
            throw new ArgumentOutOfRangeException(nameof(eccentricity), "Eccentricity must be a finite non-negative value.");

        if (!(inclination >= 0 && inclination <= 180))
            throw new ArgumentOutOfRangeException(nameof(inclination), "Inclination must be between 0 and 180 degrees.");

        if (!(raan >= -360 && raan < 360))
            throw new ArgumentOutOfRangeException(nameof(raan), "RAAN must be in [-360, 360) degrees.");

        if (!(argOfPericenter >= -360 && argOfPericenter < 360))
            throw new ArgumentOutOfRangeException(nameof(argOfPericenter), "Argument of pericenter must be in [-360, 360) degrees.");

        if (!(meanAnomaly >= -360 && meanAnomaly < 360))
            throw new ArgumentOutOfRangeException(nameof(meanAnomaly), "Mean anomaly must be in [-360, 360) degrees.");
    }

    private static void ValidateGravitationalParameter(double? gm)
    {
        if (gm.HasValue && !(double.IsFinite(gm.Value) && gm.Value > 0))
            throw new ArgumentOutOfRangeException(nameof(gm), "Gravitational parameter must be a finite positive value.");
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var elementType = UsesMeanMotion ? $"n={MeanMotion:F8} rev/day" : $"a={SemiMajorAxis:F3} km";
        return $"MeanElements[{Epoch:O}, {elementType}, e={Eccentricity:F7}, i={Inclination:F4}°]";
    }
}
