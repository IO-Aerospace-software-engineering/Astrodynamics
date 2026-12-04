// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace IO.Astrodynamics.Tests.Time;

/// <summary>
/// The CSPICE reference of a UTC date inside a leap second (#616), <c>Data/LeapSecondReference/leap_second_reference.json</c>,
/// from <c>tools/leap_second_reference</c> (CSPICE N0067 through spiceypy 8.3.0, <c>str2et</c> then <c>unitim</c>, with
/// <c>latest_leapseconds.tls</c>): for each of the 28 entries of the kernel (the 27 leap seconds inserted from 1972-06-30
/// to 2016-12-31, and the model's step of 1971-12-31), the texts 23:59:60.0, .5 and .9999999 of its eve and the TAI
/// ticks of their instants, SPICE's equal to the closed form at every text; the extras (the carry of an 8-digit
/// fraction, the day-of-year form, two offsets by the closed form); the controls SPICE refuses or normalises.
/// </summary>
internal static class LeapSecondReference
{
    private const string File = "Data/LeapSecondReference/leap_second_reference.json";

    private static readonly Lazy<JsonDocument> Document = new(() => JsonDocument.Parse(System.IO.File.ReadAllText(File)));

    /// <summary>The 84 texts of the eves, <c>yyyy-MM-ddT23:59:60.f</c> without a zone, and the TAI ticks of each.</summary>
    public static IEnumerable<(string Text, long TaiTicks)> Rows =>
        Document.Value.RootElement.GetProperty("rows").EnumerateArray()
            .Select(row => (row.GetProperty("utc").GetString(), row.GetProperty("spiceTaiTicks").GetInt64()));

    /// <summary>The TAI ticks of an extra text: SPICE's, or the closed form's for an offset SPICE does not read.</summary>
    public static long ExtraTaiTicks(string text)
    {
        var row = Document.Value.RootElement.GetProperty("extras").EnumerateArray()
            .Single(r => r.GetProperty("utc").GetString() == text);
        return row.TryGetProperty("spiceTaiTicks", out var spice) ? spice.GetInt64() : row.GetProperty("taiTicks").GetInt64();
    }

    /// <summary>The number of entries of the kernel the reference read, 28.</summary>
    public static int LeapSeconds => Document.Value.RootElement.GetProperty("leapSeconds").GetInt32();

    /// <summary>The largest difference between SPICE and the closed form over the rows, in ticks.</summary>
    public static long WorstTicks => Document.Value.RootElement.GetProperty("worstTicks").GetInt64();

    /// <summary>The rows as theory data: the text and its TAI ticks.</summary>
    public static IEnumerable<object[]> RowData() => Rows.Select(r => new object[] { r.Text, r.TaiTicks });
}
