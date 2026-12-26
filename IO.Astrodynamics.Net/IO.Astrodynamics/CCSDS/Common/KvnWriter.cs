// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The lines of the text form (KVN) as the standards want them (CCSDS 502.0-B-3, 7.3 to 7.8, and 508.0-B-1): printable ASCII
/// characters, 254 at most in a line, real values of 16 digits at most, with a decimal point.
/// </summary>
internal sealed class KvnWriter(int keywordWidth)
{
    /// <summary>The most characters of a line, its end excluded (CCSDS 502.0-B-3, 7.3.2).</summary>
    internal const int MaximumLineLength = 254;

    /// <summary>The most digits of a real value (CCSDS 502.0-B-3, 7.5.6 and 7.5.7).</summary>
    internal const int MaximumDigits = 16;

    private const string CommentPrefix = "COMMENT ";

    private readonly StringBuilder _text = new();

    /// <summary>The text written.</summary>
    public override string ToString() => _text.ToString();

    /// <summary>Writes an empty line.</summary>
    internal void Blank() => _text.Append('\n');

    /// <summary>Writes a line that is a keyword alone (<c>META_START</c>) or a row of values.</summary>
    internal void Line(string line)
    {
        Check(line, line);
        _text.Append(line).Append('\n');
    }

    /// <summary>Writes a line <c>keyword = value [unit]</c>, a real value in the form of the standard.</summary>
    /// <exception cref="InvalidOperationException">The text form cannot hold the value.</exception>
    internal void Assignment(KvnKeyword keyword, string value)
    {
        value = keyword.IsReal ? Real(double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)) : value.Trim();
        if (value.Length == 0)
        {
            throw new InvalidOperationException(
                $"The text form (KVN) wants a value for {keyword.Name} (CCSDS 502.0-B-3, 7.5.1), which is empty: only the XML form holds it.");
        }

        var line = $"{keyword.Name.PadRight(keywordWidth)} = {value}{(keyword.Unit == null ? "" : $" [{keyword.Unit}]")}";
        Check(line, keyword.Name);
        _text.Append(line).Append('\n');
    }

    /// <summary>Writes a comment, on several lines when it holds line ends or is longer than a line.</summary>
    /// <exception cref="InvalidOperationException">A character of the comment is not a printable ASCII one.</exception>
    internal void Comment(string comment)
    {
        foreach (var paragraph in comment.ReplaceLineEndings("\n").Split('\n'))
        {
            var rest = paragraph.Replace('\t', ' ').Trim();
            while (rest.Length > MaximumLineLength - CommentPrefix.Length)
            {
                int cut = rest.LastIndexOf(' ', MaximumLineLength - CommentPrefix.Length);
                cut = cut > 0 ? cut : MaximumLineLength - CommentPrefix.Length;
                Line(CommentPrefix + rest[..cut].TrimEnd());
                rest = rest[cut..].TrimStart();
            }

            Line((CommentPrefix + rest).TrimEnd());
        }
    }

    /// <summary>
    /// A real value of at most <see cref="MaximumDigits"/> digits, a fixed-point one with a digit on each side of its point or a
    /// floating-point one whose point is after its first digit: the value itself when 16 digits hold it, otherwise rounded to
    /// 16 significant digits, half a unit of the 16th.
    /// </summary>
    internal static string Real(double value)
    {
        var text = CcsdsValues.Format(value);
        if (!text.Contains('E'))
        {
            var fixedPoint = text.Contains('.') ? text : text + ".0";
            if (fixedPoint.Count(char.IsAsciiDigit) <= MaximumDigits)
            {
                return fixedPoint;
            }
        }

        // One digit, the point, 15 digits: E+003 or E-012 then loses its zeros
        text = value.ToString("E15", CultureInfo.InvariantCulture);
        int mark = text.IndexOf('E');
        var mantissa = text[..mark].TrimEnd('0');
        int exponent = int.Parse(text[(mark + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture,
            $"{(mantissa.EndsWith('.') ? mantissa + "0" : mantissa)}{(exponent == 0 ? "" : $"E{exponent:+00;-00}")}");
    }

    private static void Check(string line, string what)
    {
        foreach (char c in line)
        {
            if (c is < ' ' or > '~')
            {
                throw new InvalidOperationException(
                    $"The text form (KVN) holds printable ASCII characters only (CCSDS 502.0-B-3, 7.3.4), not U+{(int)c:X4} in {what}: write the XML form.");
            }
        }

        if (line.Length > MaximumLineLength)
        {
            throw new InvalidOperationException(
                $"A line of the text form (KVN) holds {MaximumLineLength} characters at most (CCSDS 502.0-B-3, 7.3.2), that of {what} would have {line.Length}: write the XML form.");
        }
    }
}
