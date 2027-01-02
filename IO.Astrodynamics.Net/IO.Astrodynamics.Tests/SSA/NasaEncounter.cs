// Copyright 2027. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IO.Astrodynamics.Tests.SSA;

/// <summary>
/// One encounter of NASA's CARA Analysis Tools, a row of a table of <c>Data/NasaEncounters</c>: its numbers, and the message written around them.
/// </summary>
internal sealed class NasaEncounter(Dictionary<string, string> cells)
{
    /// <summary>The encounters of a table written by <c>tools/nasa_encounters</c>.</summary>
    public static List<NasaEncounter> Read(string table)
    {
        var lines = File.ReadAllLines(Path.Combine("Data", "NasaEncounters", table));
        var header = lines[0].Split(',');
        return lines.Skip(1).Select(line => new NasaEncounter(header.Zip(line.Split(','), (k, v) => (k, v)).ToDictionary(p => p.k, p => p.v))).ToList();
    }

    private static readonly string[] State = ["X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT"];
    private static readonly string[] Axes = ["R", "T", "N", "RDOT", "TDOT", "NDOT"];

    public string Id => cells["Id"];
    public string Name1 => cells["Name1"];
    public string Name2 => cells["Name2"];
    public string Cell(string key) => cells[key];
    public double this[string key] => double.Parse(cells[key], CultureInfo.InvariantCulture);

    /// <summary>The comments of NASA's message that say, of each object, how well the density of the air is known and what it moves, and the
    /// expected number of collisions of NASA's program with them (<c>density.csv</c>).</summary>
    private static readonly string[] Density = ["Sigma", "G_R_m", "G_T_m", "G_N_m", "H_R_mps", "H_T_mps", "H_N_mps"];

    /// <summary>A message in the text form, with the numbers of NASA's.</summary>
    /// <param name="density">The density of the air of each object, null for a message without it.</param>
    public string Message(NasaEncounter density = null)
    {
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"""
            CCSDS_CDM_VERS = 1.0
            CREATION_DATE = {cells["TCA"]}
            ORIGINATOR = TEST
            MESSAGE_ID = {Id}
            TCA = {cells["TCA"]}
            MISS_DISTANCE = {cells["MissDist_m"]} [m]
            RELATIVE_SPEED = {cells["Vrel_mps"]} [m/s]

            """));
        foreach (int k in new[] { 1, 2 })
        {
            text.Append(CultureInfo.InvariantCulture, $"""
                OBJECT = OBJECT{k}
                OBJECT_DESIGNATOR = {Id.Split('_')[k == 1 ? 0 : 2]}
                CATALOG_NAME = SATCAT
                OBJECT_NAME = {cells[$"Name{k}"]}
                INTERNATIONAL_DESIGNATOR = UNKNOWN
                EPHEMERIS_NAME = NONE
                COVARIANCE_METHOD = CALCULATED
                MANEUVERABLE = N/A
                REF_FRAME = EME2000

                """);
            foreach (var (key, unit) in new[] { ("CD_AREA_OVER_MASS", "m**2/kg"), ("SEDR", "W/kg") }.Where(p => cells[$"{p.Item1}{k}"].Length > 0))
            {
                text.Append(CultureInfo.InvariantCulture, $"{key} = {cells[$"{key}{k}"]} [{unit}]\n");
            }

            if (density is not null)
            {
                var values = Density.Select(key => density.Cell($"{key}{k}")).ToArray();
                text.Append(CultureInfo.InvariantCulture, $"""
                    COMMENT DCP Density Forecast Uncertainty = {values[0]}
                    COMMENT DCP Sensitivity Vector RTN Pos = {values[1]} {values[2]} {values[3]} [m]
                    COMMENT DCP Sensitivity Vector RTN Vel = {values[4]} {values[5]} {values[6]} [m/sec]

                    """);
            }

            for (int i = 0; i < 6; i++)
            {
                text.Append(CultureInfo.InvariantCulture, $"{State[i]} = {cells[$"{State[i]}{k}"]} [{(i < 3 ? "km" : "km/s")}]\n");
            }

            for (int i = 0; i < 6; i++)
            {
                for (int j = 0; j <= i; j++)
                {
                    var unit = i < 3 ? "m**2" : j < 3 ? "m**2/s" : "m**2/s**2";
                    text.Append(CultureInfo.InvariantCulture, $"C{Axes[i]}_{Axes[j]} = {cells[$"C{Axes[i]}_{Axes[j]}{k}"]} [{unit}]\n");
                }
            }
        }

        return text.ToString();
    }
}
