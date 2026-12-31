// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The reader of a message whose text form (KVN) is a list of keywords in a fixed order: it gives its XML form, which the
/// checks and the reader of the XML form then take. A keyword the message has not, a keyword out of its order or given twice
/// and a unit other than its own are refused with their line; the values are checked on the XML form.
/// </summary>
internal sealed class KvnTable
{
    private readonly string _root;
    private readonly string _versionKeyword;
    private readonly Dictionary<string, (KvnKeyword Keyword, int Rank)> _keywords;
    private readonly IReadOnlyList<string>? _versions;
    private readonly string? _userDefinedBlock;

    /// <param name="root">The root element of the message (<c>cdm</c>).</param>
    /// <param name="keywords">The keywords after the version, in the order of the standard.</param>
    /// <param name="versions">The versions read, the last one that of the XML form given; null for a message whose version is
    /// given as it is.</param>
    /// <param name="userDefinedBlock">The block of the user-defined parameters, after every other keyword, each an element
    /// <c>USER_DEFINED</c> named by its attribute; null for a message without them.</param>
    internal KvnTable(string root, IReadOnlyList<KvnKeyword> keywords, IReadOnlyList<string>? versions = null, string? userDefinedBlock = null)
    {
        _versions = versions;
        _userDefinedBlock = userDefinedBlock;
        _root = root;
        _versionKeyword = $"CCSDS_{root.ToUpperInvariant()}_VERS";
        _keywords = keywords.Select((keyword, rank) => (keyword, rank)).ToDictionary(k => k.keyword.Name);
        Width = keywords.Max(k => k.Name.Length);
    }

    private const string UserDefinedPrefix = OpmKvn.UserDefinedElement + "_";

    /// <summary>The length of the longest keyword.</summary>
    internal int Width { get; }

    /// <summary>The keyword of a name, null for a name the message has not.</summary>
    internal KvnKeyword? Find(string name) => _keywords.TryGetValue(name, out var found) ? found.Keyword : null;

    /// <summary>The XML form of a document in the text form.</summary>
    /// <exception cref="KvnException">A line of the document is not one of the message.</exception>
    internal string ToXml(TextReader document)
    {
        var lines = new KvnLines(document);
        var tree = new KvnTree();
        int rank = -1;
        var userDefined = new HashSet<string>();
        while (lines.Read())
        {
            if (lines.TryReadComment(out var comment))
            {
                tree.AddComment(comment);
                continue;
            }

            var (name, value) = lines.ReadAssignment();
            if (name == _versionKeyword)
            {
                if (_versions != null && !_versions.Contains(value))
                {
                    throw lines.Error($"'{lines.Text}': the versions read are {string.Join(", ", _versions)}.");
                }

                tree.StartMessage(_root, name, _versions == null ? value : _versions[^1], lines.Number);
                rank = -1;
                userDefined.Clear();
                continue;
            }

            if (!tree.HoldsMessage)
            {
                throw lines.Error($"the first keyword is {name}, not {_versionKeyword}.");
            }

            if (_userDefinedBlock != null && name.StartsWith(UserDefinedPrefix, StringComparison.Ordinal) && name.Length > UserDefinedPrefix.Length)
            {
                if (!userDefined.Add(name))
                {
                    throw lines.Error($"{name} is given twice.");
                }

                tree.Open(_userDefinedBlock, lines.Number).Add(OpmKvn.UserDefinedElement, value, lines.Number, (OpmKvn.UserDefinedName, name[UserDefinedPrefix.Length..]));
                rank = _keywords.Count;
                continue;
            }

            if (rank == _keywords.Count && _keywords.ContainsKey(name))
            {
                throw lines.Error($"{name} is after the user-defined parameters, which end the message.");
            }

            rank = Add(tree, lines, name, value, rank);
        }

        return tree.HoldsMessage ? tree.ToXml() : throw lines.Error($"the document holds no {_versionKeyword}.");
    }

    /// <summary>Adds the element of a keyword, checked against the keyword before it.</summary>
    /// <param name="tree">The tree of the message.</param>
    /// <param name="lines">The document, at the line of the keyword.</param>
    /// <param name="name">The keyword.</param>
    /// <param name="value">Its value.</param>
    /// <param name="rank">The rank of the keyword before it, -1 for none.</param>
    /// <returns>Its rank.</returns>
    /// <exception cref="KvnException">The keyword is not of the message, is out of its order or given twice, or has another unit.</exception>
    internal int Add(KvnTree tree, KvnLines lines, string name, string value, int rank)
    {
        if (!_keywords.TryGetValue(name, out var found))
        {
            throw lines.Error($"{name} is not a keyword of this message.");
        }

        if (found.Rank <= rank && found.Keyword.Opens == null)
        {
            throw lines.Error($"{name} is given twice or out of its order, which the standard fixes.");
        }

        Add(tree, lines, found.Keyword, value);
        return found.Rank;
    }

    // Adds the element of a keyword to its block, its unit read and compared with its own
    private static void Add(KvnTree tree, KvnLines lines, KvnKeyword keyword, string value)
    {
        string? unit = null;
        if (keyword.IsReal && value.EndsWith(']'))
        {
            int open = value.LastIndexOf('[');
            unit = open < 0 ? "" : value[(open + 1)..^1].Trim();
            if (unit != keyword.Unit)
            {
                throw lines.Error(keyword.Unit == null
                    ? $"{keyword.Name} has no unit: '{value}'."
                    : $"the unit of {keyword.Name} is [{keyword.Unit}]: '{value}'.");
            }

            value = value[..open].TrimEnd();
        }

        tree.Open(keyword.Block, lines.Number, keyword.Opens).Add(keyword.Name, value, lines.Number, unit == null ? null : ("units", unit));
    }
}
