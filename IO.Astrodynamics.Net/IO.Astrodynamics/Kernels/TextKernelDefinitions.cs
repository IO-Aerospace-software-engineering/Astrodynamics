// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The objects a frame or instrument kernel defines, by name, read from its assignments (#869, step 8b of #850, D6 of
/// #850, decided by S. Guillet, 2026-12-01): each frame (<c>FRAME_&lt;id&gt;_NAME</c>, <c>FRAME_&lt;name&gt;</c>), the
/// frame a TK frame is relative to (<c>TKFRAME_&lt;id&gt;_RELATIVE</c>, the spacecraft frame of an instrument's), each
/// body (<c>NAIF_BODY_NAME</c> paired with <c>NAIF_BODY_CODE</c>), each instrument (<c>INS&lt;id&gt;_…</c>) with its
/// field-of-view frame (<c>INS&lt;id&gt;_FOV_FRAME</c>), the names upper-cased as SPICE reads them. <see cref="Body.Spacecraft.Spacecraft.WriteKernels"/> compares the definitions of a kernel it would replace
/// with those of the kernel it writes there: a kernel of the same object (the same spacecraft written again) has the same
/// ones, a kernel of another object (the instrument B of a spacecraft A in <c>A_B.tf</c>, which a spacecraft A_B would
/// replace; the instrument Y of a spacecraft S_X against the instrument X_Y of a spacecraft S, one frame S_X_Y relative
/// to S_X_FRAME or to S_FRAME) other ones.
/// </summary>
/// <remarks>
/// The text between <c>\begindata</c> and <c>\begintext</c> is read as SPICE's text kernel syntax (Kernel Required
/// Reading, "Text Kernel Specifications"): <c>name = value</c>, <c>name += value</c>, a value a quoted string (<c>''</c>
/// for a quote), a number, a date or a list of them in parentheses, separated by blanks or commas. A text that is not a
/// kernel, or a kernel of no frame, body or instrument, defines nothing.
/// </remarks>
internal static class TextKernelDefinitions
{
    private static readonly Regex FrameIdKeyword = new(@"^FRAME_(-?\d+)_(NAME|CENTER|CLASS|CLASS_ID)$", RegexOptions.CultureInvariant);
    private static readonly Regex FrameIdPrefix = new(@"^FRAME_-?\d+_", RegexOptions.CultureInvariant);
    private static readonly Regex RelativeKeyword = new(@"^TKFRAME_(.+)_RELATIVE$", RegexOptions.CultureInvariant);
    private static readonly Regex InstrumentKeyword = new(@"^INS(-?\d+)_(.+)$", RegexOptions.CultureInvariant);

    // A variable of the SCLK of a spacecraft (SCLK Required Reading, "The SCLK Kernel File"): SCLK_DATA_TYPE_<n>,
    // SCLK_PARTITION_START_<n>, SCLK01_COEFFICIENTS_<n>, ..., n the negative of the spacecraft's NAIF id; SCLK_KERNEL_ID,
    // which every SCLK kernel assigns, is of no spacecraft; n is written as SPICE writes an integer, without leading zero
    // (SCLK_DATA_TYPE_09455 is no variable SPICE reads)
    private static readonly Regex ClockKeyword = new(@"^SCLK(\d\d)?_[A-Z0-9_]+_([1-9]\d*)$", RegexOptions.CultureInvariant);

    /// <summary>The definition of a frame named <paramref name="name"/>.</summary>
    internal static string Frame(string name) => $"the frame {name.ToUpperInvariant()}";

    /// <summary>The definition of the frame <paramref name="name"/> as a TK frame relative to <paramref name="relative"/>.</summary>
    internal static string RelativeFrame(string name, string relative) =>
        $"the frame {name.ToUpperInvariant()} relative to {relative.ToUpperInvariant()}";

    /// <summary>The definition of a body named <paramref name="name"/>.</summary>
    internal static string Body(string name) => $"the body {name.ToUpperInvariant()}";

    /// <summary>The definition of an instrument whose field of view is in the frame <paramref name="frame"/>, or of none.</summary>
    internal static string Instrument(string frame) =>
        frame == null ? "an instrument of no field-of-view frame" : $"an instrument of field-of-view frame {frame.ToUpperInvariant()}";

    /// <summary>
    /// The definitions of the text kernel <paramref name="text"/>, by name, in the forms of <see cref="Frame"/>,
    /// <see cref="RelativeFrame"/>, <see cref="Body"/> and <see cref="Instrument"/>: the objects it defines, whatever
    /// their codes, so that the same spacecraft written again with other ids (instruments added in another order, another
    /// NAIF id) defines the same ones, every file of its set replaced together.
    /// </summary>
    internal static IReadOnlySet<string> Read(string text)
    {
        var variables = Variables(text);
        var definitions = new HashSet<string>(StringComparer.Ordinal);
        var frameNames = new Dictionary<long, string>();
        var instruments = new Dictionary<long, string>();
        foreach (var (name, values) in variables)
        {
            var frameId = FrameIdKeyword.Match(name);
            if (frameId.Success)
            {
                if (frameId.Groups[2].Value == "NAME" && values is [{ IsString: true } frameName] &&
                    long.TryParse(frameId.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long id))
                {
                    frameNames[id] = frameName.Text;
                    definitions.Add(Frame(frameName.Text));
                }

                continue;
            }

            if (name.StartsWith("FRAME_", StringComparison.Ordinal) && name.Length > 6 && values is [{ IsString: false } code] &&
                TryInteger(code, out _))
            {
                definitions.Add(Frame(name[6..]));
                continue;
            }

            var instrument = InstrumentKeyword.Match(name);
            if (instrument.Success && long.TryParse(instrument.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long instrumentId))
            {
                instruments.TryAdd(instrumentId, null);
                if (instrument.Groups[2].Value == "FOV_FRAME" && values is [{ IsString: true } fovFrame])
                {
                    instruments[instrumentId] = fovFrame.Text;
                }
            }
        }

        // A TK frame relative to another, keyed by its id (as the writers write it) or by its name
        foreach (var (name, values) in variables)
        {
            var relative = RelativeKeyword.Match(name);
            if (relative.Success && values is [{ IsString: true } relativeTo])
            {
                string key = relative.Groups[1].Value;
                string frame = long.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long id)
                    ? frameNames.TryGetValue(id, out var named) ? named : key
                    : key;
                definitions.Add(RelativeFrame(frame, relativeTo.Text));
            }
        }

        foreach (var fovFrame in instruments.Values)
        {
            definitions.Add(Instrument(fovFrame));
        }

        // NAIF_BODY_NAME and NAIF_BODY_CODE pair by position (NAIF IDs Required Reading, "Masking and Defining Names")
        var bodyNames = variables.TryGetValue("NAIF_BODY_NAME", out var namesAssigned) ? namesAssigned : [];
        var bodyCodes = variables.TryGetValue("NAIF_BODY_CODE", out var codesAssigned) ? codesAssigned : [];
        for (int i = 0; i < System.Math.Min(bodyNames.Count, bodyCodes.Count); i++)
        {
            if (bodyNames[i].IsString && !bodyCodes[i].IsString && TryInteger(bodyCodes[i], out _))
            {
                definitions.Add(Body(CompressBlanks(bodyNames[i].Text)));
            }
        }

        return definitions;
    }

    /// <summary>
    /// The codes a text kernel defines (#873): each frame name with its id, each body name with its code, each
    /// instrument id with its field-of-view frame (null when it has none).
    /// </summary>
    /// <param name="Frames">Each frame, upper-cased and trimmed, with its id, from <c>FRAME_&lt;id&gt;_NAME</c> and from
    /// <c>FRAME_&lt;name&gt; = id</c>.</param>
    /// <param name="Bodies">Each body, upper-cased, its blanks compressed as SPICE compares them, with its code, from the
    /// <c>NAIF_BODY_NAME</c> and <c>NAIF_BODY_CODE</c> pairs.</param>
    /// <param name="Instruments">Each instrument id of an <c>INS&lt;id&gt;_…</c> assignment with its
    /// <c>INS&lt;id&gt;_FOV_FRAME</c>, upper-cased and trimmed, or null.</param>
    /// <param name="Clocks">Each spacecraft whose SCLK variables the kernel assigns (<c>SCLK_DATA_TYPE_&lt;n&gt;</c>,
    /// <c>SCLK01_…_&lt;n&gt;</c>, <c>SCLK_PARTITION_…_&lt;n&gt;</c>), by its NAIF id, −n (#916).</param>
    internal sealed record Codes(
        IReadOnlyList<(string Name, int Id)> Frames,
        IReadOnlyList<(string Name, int Code)> Bodies,
        IReadOnlyList<(int Id, string FieldOfViewFrame)> Instruments,
        IReadOnlyList<int> Clocks);

    /// <summary>
    /// The codes the text kernel <paramref name="text"/> defines, read by the parser of <see cref="Read"/> (#873, D6 of
    /// #850 extended, decided by S. Guillet, 2026-12-05): <see cref="Body.Spacecraft.Spacecraft.WriteKernels"/> compares
    /// those of the other files of its directory with the names and codes of its set. A code is an integer, written as
    /// one or as a real (<c>-77.0</c>, <c>-7.7D1</c>, <c>-76.6</c>) rounded to the nearest integer, as <c>gipool_c</c>
    /// reads an integer variable, within the range of an <see cref="int"/>; any other value defines nothing.
    /// </summary>
    internal static Codes ReadCodes(string text)
    {
        var variables = Variables(text);
        var frames = new List<(string Name, int Id)>();
        var instruments = new Dictionary<int, string>();
        var clocks = new SortedSet<int>();
        foreach (var (name, values) in variables)
        {
            var clock = ClockKeyword.Match(name);
            if (clock.Success)
            {
                if (int.TryParse(clock.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                {
                    clocks.Add(-n);
                }

                continue;
            }

            var frameId = FrameIdKeyword.Match(name);
            if (frameId.Success)
            {
                if (frameId.Groups[2].Value == "NAME" && values is [{ IsString: true } frameName] &&
                    int.TryParse(frameId.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int id))
                {
                    frames.Add((frameName.Text.Trim().ToUpperInvariant(), id));
                }

                continue;
            }

            // FRAME_<name> = id; a variable keyed by an id (FRAME_<id>_…, a dynamic frame's settings) names no frame
            if (name.StartsWith("FRAME_", StringComparison.Ordinal) && name.Length > 6 && !FrameIdPrefix.IsMatch(name) &&
                values is [{ IsString: false } code] && TryCode(code, out int frameCode))
            {
                frames.Add((name[6..].ToUpperInvariant(), frameCode));
                continue;
            }

            var instrument = InstrumentKeyword.Match(name);
            if (instrument.Success && int.TryParse(instrument.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int instrumentId))
            {
                instruments.TryAdd(instrumentId, null);
                if (instrument.Groups[2].Value == "FOV_FRAME" && values is [{ IsString: true } fovFrame])
                {
                    instruments[instrumentId] = fovFrame.Text.Trim().ToUpperInvariant();
                }
            }
        }

        var bodies = new List<(string Name, int Code)>();
        var bodyNames = variables.TryGetValue("NAIF_BODY_NAME", out var namesAssigned) ? namesAssigned : [];
        var bodyCodes = variables.TryGetValue("NAIF_BODY_CODE", out var codesAssigned) ? codesAssigned : [];
        for (int i = 0; i < System.Math.Min(bodyNames.Count, bodyCodes.Count); i++)
        {
            if (bodyNames[i].IsString && !bodyCodes[i].IsString && TryCode(bodyCodes[i], out int bodyCode))
            {
                bodies.Add((CompressBlanks(bodyNames[i].Text).ToUpperInvariant(), bodyCode));
            }
        }

        return new Codes(frames.Distinct().ToArray(), bodies.Distinct().ToArray(), instruments.Select(x => (x.Key, x.Value)).ToArray(),
            clocks.ToArray());
    }

    // An integer code as gipool_c reads it: an integer, or a real (SPICE's exponent D or E) rounded to the nearest integer,
    // halves away from zero as Fortran's NINT, within the range of an int
    private static bool TryCode(Value value, out int code)
    {
        if (int.TryParse(value.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out code))
        {
            return true;
        }

        if (double.TryParse(value.Text.Replace('D', 'E').Replace('d', 'e'), NumberStyles.Float, CultureInfo.InvariantCulture, out double real) &&
            System.Math.Round(real, MidpointRounding.AwayFromZero) is var rounded && rounded >= int.MinValue && rounded <= int.MaxValue)
        {
            code = (int)rounded;
            return true;
        }

        code = 0;
        return false;
    }

    // A body name as SPICE compares it: blanks trimmed and compressed to one
    private static string CompressBlanks(string name) => string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static bool TryInteger(Value value, out long integer) =>
        long.TryParse(value.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out integer);

    private readonly record struct Value(string Text, bool IsString);

    // The variables of the data sections, each with its values: '=' replaces them, '+=' appends to them
    private static Dictionary<string, List<Value>> Variables(string text)
    {
        var variables = new Dictionary<string, List<Value>>(StringComparer.Ordinal);
        var data = new StringBuilder();
        bool inData = false;
        foreach (var line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed == "\\begindata")
            {
                inData = true;
            }
            else if (trimmed == "\\begintext")
            {
                inData = false;
            }
            else if (inData)
            {
                data.Append(line.TrimEnd('\r')).Append('\n');
            }
        }

        string s = data.ToString();
        int pos = 0;
        while (true)
        {
            SkipBlanks(s, ref pos);
            if (pos >= s.Length)
            {
                break;
            }

            int start = pos;
            while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '=' && !(s[pos] == '+' && pos + 1 < s.Length && s[pos + 1] == '='))
            {
                pos++;
            }

            string name = s[start..pos];
            SkipBlanks(s, ref pos);
            bool append;
            if (pos + 1 < s.Length && s[pos] == '+' && s[pos + 1] == '=')
            {
                append = true;
                pos += 2;
            }
            else if (pos < s.Length && s[pos] == '=')
            {
                append = false;
                pos++;
            }
            else
            {
                // Not an assignment: the rest is no data SPICE would read
                break;
            }

            var values = new List<Value>();
            SkipBlanks(s, ref pos);
            if (pos < s.Length && s[pos] == '(')
            {
                pos++;
                while (true)
                {
                    SkipBlanks(s, ref pos, commas: true);
                    if (pos >= s.Length || s[pos] == ')')
                    {
                        pos++;
                        break;
                    }

                    var value = ReadValue(s, ref pos);
                    if (value == null)
                    {
                        return variables;
                    }

                    values.Add(value.Value);
                }
            }
            else if (pos < s.Length)
            {
                var value = ReadValue(s, ref pos);
                if (value == null)
                {
                    return variables;
                }

                values.Add(value.Value);
            }

            if (append && variables.TryGetValue(name, out var existing))
            {
                existing.AddRange(values);
            }
            else
            {
                variables[name] = values;
            }
        }

        return variables;
    }

    private static void SkipBlanks(string s, ref int pos, bool commas = false)
    {
        while (pos < s.Length && (char.IsWhiteSpace(s[pos]) || (commas && s[pos] == ',')))
        {
            pos++;
        }
    }

    // A quoted string ('' for a quote) or a token up to a blank, a comma or a closing parenthesis; null for a string
    // without its closing quote, which ends the data SPICE would read
    private static Value? ReadValue(string s, ref int pos)
    {
        if (s[pos] == '\'')
        {
            var text = new StringBuilder();
            pos++;
            while (pos < s.Length)
            {
                if (s[pos] == '\'')
                {
                    if (pos + 1 < s.Length && s[pos + 1] == '\'')
                    {
                        text.Append('\'');
                        pos += 2;
                        continue;
                    }

                    pos++;
                    return new Value(text.ToString(), true);
                }

                text.Append(s[pos++]);
            }

            return null;
        }

        int start = pos;
        while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != ',' && s[pos] != ')')
        {
            pos++;
        }

        return new Value(s[start..pos], false);
    }

    /// <summary>
    /// The definitions joined for a message, in ordinal order.
    /// </summary>
    internal static string Describe(IEnumerable<string> definitions) => string.Join(", ", definitions.Order(StringComparer.Ordinal));
}
