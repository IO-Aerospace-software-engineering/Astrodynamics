using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using IO.Astrodynamics.Body;
using IO.Astrodynamics.Exceptions;
using IO.Astrodynamics.Frames;
using IO.Astrodynamics.TimeSystem;

namespace IO.Astrodynamics.CLI.Cli;

/// <summary>
/// What the tool adds to SPICE's message of a state the loaded kernels do not cover, <c>SPICE(SPKINSUFFDATA)</c> (#1044,
/// decided by S. Guillet, 2026-12-20): SPICE's message first and unchanged, then the scale of its epoch, then, for a planet
/// of the command whose state SPICE lacks (a generic planetary SPK such as <c>de440s.bsp</c> holds the barycentre of each
/// system, not the planet), the barycentre of its system when SPICE reads it. The library's <see cref="SpiceException"/>
/// keeps SPICE's messages as SPICE wrote them; the hint is the tool's.
/// </summary>
internal static class CliSpiceErrors
{
    /// <summary>SPICE's short message of a state the loaded SPKs do not cover.</summary>
    internal const string InsufficientData = "SPICE(SPKINSUFFDATA)";

    /// <summary>The sentence that labels the epoch of SPICE's message, which SPICE writes in TDB.</summary>
    internal const string EpochSentence = "The epoch of SPICE's message is TDB (ephemeris time).";

    // The pair SPICE names: "the state of 499 (MARS) relative to 399 (EARTH)", a name only for an identifier it names
    private static readonly Regex Pair = new(@"(?:state|position) of (-?\d+)(?: \([^)]*\))? relative to (-?\d+)(?: \([^)]*\))?",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The sentences the tool appends to the message of <paramref name="e"/>, each after a space, or the empty string: the
    /// scale of the epoch for <c>SPICE(SPKINSUFFDATA)</c>, then the hint of the barycentre of each planet of
    /// <paramref name="objects"/> in the pair SPICE names whose state SPICE lacks at <paramref name="firstEpoch"/> (its
    /// state relative to the barycentre of its system), when SPICE reads the pair with those barycentres in place of
    /// the planets, by <see cref="SpiceApi.ReadEphemeris(Time, int, int, Frame, Aberration)"/>, geometric, in ICRF.
    /// </summary>
    /// <param name="e">The exception that ended the command.</param>
    /// <param name="firstEpoch">The first epoch the command reads, null when it reads no ephemeris of its objects.</param>
    /// <param name="objects">The objects of the command that a barycentre can replace.</param>
    internal static string Remarks(Exception e, Time? firstEpoch, IReadOnlyCollection<int> objects)
    {
        if (e is not SpiceException { ShortMessage: InsufficientData })
        {
            return string.Empty;
        }

        var remarks = new StringBuilder(" ").Append(EpochSentence);
        if (firstEpoch is { } epoch && objects is { Count: > 0 })
        {
            remarks.Append(BarycentreHints(e.Message, epoch, objects));
        }

        return remarks.ToString();
    }

    /// <summary>A planet: a NAIF identifier k99, k from 1 to 9.</summary>
    internal static bool IsPlanet(int naifId) => naifId is >= 199 and <= 999 && naifId % 100 == 99;

    // The hints of the planets SPICE lacks, each after a space, or the empty string
    private static string BarycentreHints(string message, Time epoch, IReadOnlyCollection<int> objects)
    {
        var match = Pair.Match(message);
        if (!match.Success
            || !int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var target)
            || !int.TryParse(match.Groups[2].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var observer))
        {
            return string.Empty;
        }

        try
        {
            // A planet SPICE lacks: of the command, and not read relative to the barycentre of its system
            var lacking = new[] { target, observer }.Distinct()
                .Where(x => IsPlanet(x) && objects.Contains(x) && !Reads(epoch, Barycentre(x), x)).ToArray();
            if (lacking.Length == 0)
            {
                return string.Empty;
            }

            int Replaced(int id) => lacking.Contains(id) ? Barycentre(id) : id;
            var (replacedTarget, replacedObserver) = (Replaced(target), Replaced(observer));
            if (replacedTarget == replacedObserver || !Reads(epoch, replacedObserver, replacedTarget))
            {
                return string.Empty;
            }

            var hints = new StringBuilder();
            foreach (var planet in lacking)
            {
                var barycentre = Barycentre(planet);
                hints.Append(CultureInfo.InvariantCulture,
                    $" The loaded kernels cover {CelestialItem.Create(barycentre).Name} ({barycentre}): give {barycentre} for the barycentre of the system, or load a satellite SPK of {CelestialItem.Create(planet).Name} for {planet}.");
            }

            return hints.ToString();
        }
        catch (Exception x) when (x is InvalidOperationException or ArgumentException)
        {
            // A hint the tool cannot establish is not given: SPICE's message and the scale of its epoch stand
            return string.Empty;
        }
    }

    private static int Barycentre(int planet) => planet / 100;

    // Whether SPICE reads the state of the target relative to the observer at the epoch
    private static bool Reads(Time epoch, int observerId, int targetId)
    {
        try
        {
            SpiceApi.Instance.ReadEphemeris(epoch, observerId, targetId, Frame.ICRF, Aberration.None);
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }
}
