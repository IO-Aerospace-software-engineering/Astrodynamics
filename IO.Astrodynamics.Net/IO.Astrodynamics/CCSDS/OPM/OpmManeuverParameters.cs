// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using IO.Astrodynamics.Ccsds;
using IO.Astrodynamics.Math;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// Represents a maneuver parameters section of an OPM message.
/// </summary>
/// <remarks>
/// <para>
/// OPM supports zero or more maneuver parameter sections, each describing a planned or executed maneuver.
/// </para>
/// <para>
/// Delta-V components are in km/s and are referenced to the specified MAN_REF_FRAME
/// (typically "RSW", "RTN", or a standard reference frame like "EME2000").
/// </para>
/// </remarks>
public class OpmManeuverParameters
{
    /// <summary>
    /// Gets the epoch of maneuver ignition.
    /// </summary>
    /// <remarks>
    /// A UTC date read as 23:59:60.f on the eve of a leap second (#616) holds no <see cref="DateTime"/>: this reads the
    /// second before, 23:59:59.f, the UTC label of its instant (<see cref="IO.Astrodynamics.TimeSystem.Time.ToUtc"/>);
    /// the writer writes its instant <c>23:59:60.fffffff</c>.
    /// </remarks>
    public DateTime ManEpochIgnition { get; }

    /// <summary>The TAI instant of a <see cref="ManEpochIgnition"/> in a leap second, otherwise null (#616).</summary>
    internal IO.Astrodynamics.TimeSystem.Time? ManEpochIgnitionLeapSecond { get; init; }

    /// <summary>The ignition epoch as a date of a message.</summary>
    internal CcsdsDate ManEpochIgnitionDate => new(ManEpochIgnition, ManEpochIgnitionLeapSecond);

    /// <summary>
    /// Gets the maneuver duration in seconds.
    /// </summary>
    /// <remarks>
    /// Must be >= 0. A value of 0 represents an impulsive maneuver.
    /// </remarks>
    public double ManDurationSeconds { get; }

    /// <summary>
    /// Gets the change in spacecraft mass due to the maneuver in kilograms.
    /// </summary>
    /// <remarks>
    /// Must be &lt;= 0 (mass is expelled during the maneuver).
    /// </remarks>
    public double ManDeltaMass { get; }

    /// <summary>
    /// Gets the reference frame for the delta-V components.
    /// </summary>
    /// <remarks>
    /// The axes of the orbit, defined by the inertial position r and velocity v at the burn, or a frame such as "EME2000"
    /// (which "J2000" names too in a message):
    /// - "RTN" and "RSW", two names of the same axes: R (radial) = r / |r|, N or W (normal) = (r × v) / |r × v|,
    ///   T or S (transverse) = N × R;
    /// - "TNW": T (tangential) = v / |v|, W (normal to the orbit) = (r × v) / |r × v|, N = W × T, in the plane of the orbit;
    /// - "RSW_INERTIAL", "RSW_ROTATING", "TNW_INERTIAL" and "TNW_ROTATING" (SANA registry): the same axes, on which a
    ///   delta-V is the same vector whether they turn or not.
    /// <see cref="Opm.GetManeuvers"/> reads these axes, and turns an inertial frame to the ICRF.
    /// </remarks>
    public string ManRefFrame { get; }

    /// <summary>
    /// Gets the first delta-V component in km/s.
    /// </summary>
    /// <remarks>
    /// The meaning depends on MAN_REF_FRAME:
    /// - RSW/RTN: R, radial (outward positive)
    /// - TNW: T, tangential (along the velocity positive)
    /// </remarks>
    public double ManDv1 { get; }

    /// <summary>
    /// Gets the second delta-V component in km/s.
    /// </summary>
    /// <remarks>
    /// The meaning depends on MAN_REF_FRAME:
    /// - RSW/RTN: S or T, transverse (perpendicular to the radius in the plane of the orbit, positive in the direction of
    ///   motion; along the velocity on a circular orbit only)
    /// - TNW: N, perpendicular to the velocity in the plane of the orbit (toward the centre positive on a circular orbit)
    /// </remarks>
    public double ManDv2 { get; }

    /// <summary>
    /// Gets the third delta-V component in km/s.
    /// </summary>
    /// <remarks>
    /// The meaning depends on MAN_REF_FRAME:
    /// - RSW/RTN: W or N, normal to the orbit (along r × v positive)
    /// - TNW: W, normal to the orbit (along r × v positive)
    /// </remarks>
    public double ManDv3 { get; }

    /// <summary>
    /// Gets optional comments associated with the maneuver.
    /// </summary>
    public IReadOnlyList<string> Comments { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="OpmManeuverParameters"/> class.
    /// </summary>
    /// <param name="manEpochIgnition">Epoch of maneuver ignition.</param>
    /// <param name="manDurationSeconds">Duration in seconds (finite, >= 0).</param>
    /// <param name="manDeltaMass">Mass change in kg (finite, &lt;= 0).</param>
    /// <param name="manRefFrame">Reference frame for delta-V components.</param>
    /// <param name="manDv1">First delta-V component in km/s (finite).</param>
    /// <param name="manDv2">Second delta-V component in km/s (finite).</param>
    /// <param name="manDv3">Third delta-V component in km/s (finite).</param>
    /// <param name="comments">Optional comments.</param>
    /// <exception cref="ArgumentOutOfRangeException">The duration is not finite and 0 or more, the delta mass not finite
    /// and 0 or less (#708), or a ΔV component is NaN or ±Infinity (#717).</exception>
    public OpmManeuverParameters(
        DateTime manEpochIgnition,
        double manDurationSeconds,
        double manDeltaMass,
        string manRefFrame,
        double manDv1,
        double manDv2,
        double manDv3,
        IReadOnlyList<string> comments = null)
    {
        // Finite values (#708: NaN, and -Infinity for the delta mass, passed the checks)
        if (!(double.IsFinite(manDurationSeconds) && manDurationSeconds >= 0))
            throw new ArgumentOutOfRangeException(nameof(manDurationSeconds), "Maneuver duration must be finite and cannot be negative.");
        if (!(double.IsFinite(manDeltaMass) && manDeltaMass <= 0))
            throw new ArgumentOutOfRangeException(nameof(manDeltaMass),
                "Maneuver delta mass must be finite and non-positive. Use negative values for expelled mass (e.g., -25.0 kg means 25 kg of propellant burned).");
        if (string.IsNullOrWhiteSpace(manRefFrame))
            throw new ArgumentException("Maneuver reference frame is required.", nameof(manRefFrame));

        ManEpochIgnition = manEpochIgnition;
        ManDurationSeconds = manDurationSeconds;
        ManDeltaMass = manDeltaMass;
        ManRefFrame = manRefFrame;
        // The ΔV components carry no range but are real numbers, as the reader reads them (#717)
        ManDv1 = CcsdsValues.RequireFinite(manDv1, nameof(manDv1));
        ManDv2 = CcsdsValues.RequireFinite(manDv2, nameof(manDv2));
        ManDv3 = CcsdsValues.RequireFinite(manDv3, nameof(manDv3));
        Comments = comments ?? Array.Empty<string>();
    }

    /// <summary>
    /// Creates an impulsive maneuver (duration = 0).
    /// </summary>
    /// <param name="epoch">Epoch of the impulsive maneuver.</param>
    /// <param name="deltaV">Delta-V vector in km/s.</param>
    /// <param name="refFrame">Reference frame for the delta-V.</param>
    /// <param name="deltaMass">Mass change in kg (&lt;= 0).</param>
    /// <param name="comments">Optional comments.</param>
    /// <returns>A new OpmManeuverParameters instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A component of <paramref name="deltaV"/> is NaN or ±Infinity (#717),
    /// named as the constructor's parameter (<c>manDv1</c> ... <c>manDv3</c>), or the delta mass is not finite and 0 or
    /// less.</exception>
    public static OpmManeuverParameters CreateImpulsive(
        DateTime epoch,
        Vector3 deltaV,
        string refFrame = "RSW",
        double deltaMass = 0,
        IReadOnlyList<string> comments = null)
    {
        return new OpmManeuverParameters(
            epoch,
            0, // impulsive
            deltaMass,
            refFrame,
            deltaV.X,
            deltaV.Y,
            deltaV.Z,
            comments);
    }

    /// <summary>
    /// Gets the delta-V as a Vector3 in km/s.
    /// </summary>
    public Vector3 DeltaVKmPerSec => new(ManDv1, ManDv2, ManDv3);

    /// <summary>
    /// Gets the total delta-V magnitude in km/s.
    /// </summary>
    public double DeltaVMagnitude => DeltaVKmPerSec.Magnitude();

    /// <summary>
    /// Gets whether this is an impulsive maneuver (duration = 0).
    /// </summary>
    public bool IsImpulsive => ManDurationSeconds == 0;

    /// <inheritdoc />
    public override string ToString()
    {
        string type = IsImpulsive ? "Impulsive" : $"Duration={ManDurationSeconds:F1}s";
        return $"OpmManeuver[{ManEpochIgnition:O}, {type}, ΔV={DeltaVMagnitude:F6}km/s, Frame={ManRefFrame}]";
    }
}
