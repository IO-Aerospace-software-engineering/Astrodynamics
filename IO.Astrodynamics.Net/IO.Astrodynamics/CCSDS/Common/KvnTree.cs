// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System.Collections.Generic;
using System.Security;
using System.Text;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The NDM/XML form of a document read in the text form (KVN), written so that each element is on the line of the document
/// it comes from: the checks and the readers of the XML form then serve both, and their line numbers are those of the text.
/// </summary>
/// <remarks>The text form takes a comment anywhere, the XML form at the start of a block only: a comment goes to the start of
/// the block that holds the next keyword.</remarks>
internal sealed class KvnTree
{
    private readonly List<Block> _messages = [];
    private readonly List<string> _comments = [];
    private Block _message = null!;
    private Block _last = null!;

    /// <summary>Starts a message, the root element of its XML form.</summary>
    internal void StartMessage(string name, string id, string version, int line)
    {
        FlushComments();
        _message = new Block(name, line, $" id=\"{SecurityElement.Escape(id)}\" version=\"{SecurityElement.Escape(version)}\"");
        _messages.Add(_message);
        _last = _message;
    }

    /// <summary>Whether a message is started.</summary>
    internal bool HoldsMessage => _messages.Count > 0;

    /// <summary>Keeps a comment for the block of the next element.</summary>
    internal void AddComment(string comment) => _comments.Add(comment);

    /// <summary>The block of a path, from the root of the message: the last ones of their names, opened when the last element
    /// is outside them, and from <paramref name="opens"/> on a new one. A block that takes no comment
    /// (<paramref name="takesComments"/>) leaves them to the one that holds it.</summary>
    internal Block Open(string path, int line, string? opens = null, bool takesComments = true)
    {
        var block = _message;
        var parent = _message;
        foreach (var name in path.Split('/'))
        {
            parent = block;
            block = name != opens && block.Last is { } last && last.Name == name ? last : block.AddBlock(name, line);
        }

        _last = takesComments ? block : parent;
        FlushComments();
        return block;
    }

    /// <summary>The XML of the messages: the message itself, or an <c>ndm</c> of several ones.</summary>
    internal string ToXml()
    {
        // The comments after the last keyword stay in the last block
        FlushComments();
        var xml = new StringBuilder();
        int line = 1;
        if (_messages.Count > 1)
        {
            xml.Append("<ndm>");
        }

        foreach (var message in _messages)
        {
            message.Write(xml, ref line);
        }

        if (_messages.Count > 1)
        {
            xml.Append("</ndm>");
        }

        return xml.ToString();
    }

    private void FlushComments()
    {
        if (_comments.Count > 0 && _last != null)
        {
            _last.Comments.AddRange(_comments);
            _comments.Clear();
        }
    }

    /// <summary>A block of the XML form: its comments, then its values and its blocks in their order.</summary>
    internal sealed class Block(string name, int line, string attributes = "")
    {
        private readonly List<(string Name, string Value, (string Name, string Value)? Attribute, int Line, Block? Child)> _items = [];

        internal string Name => name;

        internal List<string> Comments { get; } = [];

        /// <summary>The last item when it is a block.</summary>
        internal Block? Last => _items.Count > 0 ? _items[^1].Child : null;

        internal Block AddBlock(string child, int at)
        {
            var block = new Block(child, at);
            _items.Add((child, "", null, at, block));
            return block;
        }

        internal void Add(string element, string value, int at, (string Name, string Value)? attribute = null) =>
            _items.Add((element, value, attribute, at, null));

        internal void Write(StringBuilder xml, ref int current)
        {
            GoTo(xml, line, ref current);
            xml.Append('<').Append(name).Append(attributes).Append('>');
            foreach (var comment in Comments)
            {
                xml.Append("<COMMENT>").Append(SecurityElement.Escape(comment)).Append("</COMMENT>");
            }

            foreach (var item in _items)
            {
                if (item.Child != null)
                {
                    item.Child.Write(xml, ref current);
                    continue;
                }

                GoTo(xml, item.Line, ref current);
                xml.Append('<').Append(item.Name);
                if (item.Attribute is { } attribute)
                {
                    xml.Append(' ').Append(attribute.Name).Append("=\"").Append(SecurityElement.Escape(attribute.Value)).Append('"');
                }

                xml.Append('>').Append(SecurityElement.Escape(item.Value)).Append("</").Append(item.Name).Append('>');
            }

            xml.Append("</").Append(name).Append('>');
        }

        private static void GoTo(StringBuilder xml, int target, ref int current)
        {
            for (; current < target; current++)
            {
                xml.Append('\n');
            }
        }
    }
}
