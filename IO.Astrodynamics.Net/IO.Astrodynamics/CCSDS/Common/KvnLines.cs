// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.IO;
using System.Xml;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The lines of a document in the text form (KVN): blank lines passed, the blanks around a line and around the equals sign
/// dropped, a line of any length read (the standard's limit, 254 characters, binds the writer), a control character refused.
/// </summary>
internal sealed class KvnLines(TextReader document)
{
    private const string CommentKeyword = "COMMENT";

    /// <summary>The number of the line read last, from 1.</summary>
    internal int Number { get; private set; }

    /// <summary>The line read last, without the blanks around it.</summary>
    internal string Text { get; private set; } = "";

    /// <summary>Reads the next line that is not blank; false at the end of the document.</summary>
    internal bool Read()
    {
        while (document.ReadLine() is { } line)
        {
            Number++;
            for (int i = 0; i < line.Length; i++)
            {
                if ((char.IsControl(line[i]) && line[i] != '\t') || !IsXmlCharacter(line, ref i))
                {
                    throw Error($"the character U+{(int)line[i]:X4} is not a character of a CCSDS message.");
                }
            }

            Text = line.Trim().Trim('\uFEFF').Trim();
            if (Text.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The text of a comment line; false for another line.</summary>
    internal bool TryReadComment(out string comment)
    {
        comment = "";
        if (!Text.StartsWith(CommentKeyword, StringComparison.Ordinal) ||
            (Text.Length > CommentKeyword.Length && !char.IsWhiteSpace(Text[CommentKeyword.Length])))
        {
            return false;
        }

        comment = Text[CommentKeyword.Length..].Trim();
        return true;
    }

    /// <summary>The keyword and the value of a line <c>keyword = value</c>.</summary>
    internal (string Keyword, string Value) ReadAssignment()
    {
        int equals = Text.IndexOf('=');
        if (equals <= 0)
        {
            throw Error($"'{Text}' is not of the form 'keyword = value'.");
        }

        return (Text[..equals].TrimEnd(), Text[(equals + 1)..].TrimStart());
    }

    /// <summary>The refusal of the line read last.</summary>
    internal KvnException Error(string message) => new(Number, message);

    private static bool IsXmlCharacter(string line, ref int i)
    {
        if (!char.IsHighSurrogate(line[i]))
        {
            return XmlConvert.IsXmlChar(line[i]);
        }

        if (i + 1 >= line.Length || !char.IsLowSurrogate(line[i + 1]))
        {
            return false;
        }

        i++;
        return true;
    }
}
