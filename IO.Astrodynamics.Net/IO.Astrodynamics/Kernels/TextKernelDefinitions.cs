// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace IO.Astrodynamics.Kernels;

/// <summary>
/// The objects a frame or instrument kernel defines, read from its assignments (#869, step 8b of #850, D6 of #850,
/// decided by S. Guillet, 2026-12-01): each frame (<c>FRAME_&lt;id&gt;_NAME</c>, <c>FRAME_&lt;name&gt;</c>) with its
/// centre (<c>FRAME_&lt;id&gt;_CENTER</c>), each body (<c>NAIF_BODY_NAME</c>, <c>NAIF_BODY_CODE</c>), each instrument
/// (<c>INS&lt;id&gt;_…</c>) with its field-of-view frame (<c>INS&lt;id&gt;_FOV_FRAME</c>), the names upper-cased as SPICE
/// reads them. <see cref="Body.Spacecraft.Spacecraft.WriteKernels"/> compares the definitions of a kernel it would replace
/// with those of the kernel it writes there: a kernel of the same object (the same spacecraft written again) has the same
/// ones, a kernel of another object (the instrument B of a spacecraft A in <c>A_B.tf</c>, which a spacecraft A_B would
/// replace) other ones.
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
    private static readonly Regex InstrumentKeyword = new(@"^INS(-?\d+)_(.+)$", RegexOptions.CultureInvariant);

    /// <summary>The definition of a frame of name <paramref name="name"/> and id <paramref name="id"/>.</summary>
    internal static string Frame(string name, long id) => $"frame {name.ToUpperInvariant()} = {id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The definition of the centre <paramref name="center"/> of the frame of id <paramref name="id"/>.</summary>
    internal static string FrameCenter(long id, long center) =>
        $"centre of the frame {id.ToString(CultureInfo.InvariantCulture)} = {center.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The definition of a body of name <paramref name="name"/> and code <paramref name="code"/>.</summary>
    internal static string Body(string name, long code) => $"body {name.ToUpperInvariant()} = {code.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The definition of an instrument of id <paramref name="id"/>.</summary>
    internal static string Instrument(long id) => $"instrument {id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The definition of the field-of-view frame of the instrument of id <paramref name="id"/>.</summary>
    internal static string InstrumentFrame(long id, string frame) =>
        $"field-of-view frame of the instrument {id.ToString(CultureInfo.InvariantCulture)} = {frame.ToUpperInvariant()}";

    /// <summary>
    /// The definitions of the text kernel <paramref name="text"/>, in the forms of <see cref="Frame"/>,
    /// <see cref="FrameCenter"/>, <see cref="Body"/>, <see cref="Instrument"/> and <see cref="InstrumentFrame"/>.
    /// </summary>
    internal static IReadOnlySet<string> Read(string text)
    {
        var variables = Variables(text);
        var definitions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, values) in variables)
        {
            var frameId = FrameIdKeyword.Match(name);
            if (frameId.Success && long.TryParse(frameId.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long id))
            {
                if (frameId.Groups[2].Value == "NAME" && values is [{ IsString: true } frameName])
                {
                    definitions.Add(Frame(frameName.Text, id));
                }
                else if (frameId.Groups[2].Value == "CENTER" && values is [{ IsString: false } center] && TryInteger(center, out long centerId))
                {
                    definitions.Add(FrameCenter(id, centerId));
                }

                continue;
            }

            if (name.StartsWith("FRAME_", StringComparison.Ordinal) && name.Length > 6 && values is [{ IsString: false } code] &&
                TryInteger(code, out long codeId))
            {
                definitions.Add(Frame(name[6..], codeId));
                continue;
            }

            var instrument = InstrumentKeyword.Match(name);
            if (instrument.Success && long.TryParse(instrument.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long instrumentId))
            {
                definitions.Add(Instrument(instrumentId));
                if (instrument.Groups[2].Value == "FOV_FRAME" && values is [{ IsString: true } fovFrame])
                {
                    definitions.Add(InstrumentFrame(instrumentId, fovFrame.Text));
                }
            }
        }

        // NAIF_BODY_NAME and NAIF_BODY_CODE pair by position (NAIF IDs Required Reading, "Masking and Defining Names")
        var bodyNames = variables.TryGetValue("NAIF_BODY_NAME", out var namesAssigned) ? namesAssigned : [];
        var bodyCodes = variables.TryGetValue("NAIF_BODY_CODE", out var codesAssigned) ? codesAssigned : [];
        for (int i = 0; i < System.Math.Min(bodyNames.Count, bodyCodes.Count); i++)
        {
            if (bodyNames[i].IsString && !bodyCodes[i].IsString && TryInteger(bodyCodes[i], out long bodyCode))
            {
                definitions.Add(Body(CompressBlanks(bodyNames[i].Text), bodyCode));
            }
        }

        return definitions;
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
