// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The text form (KVN) of the OEM (CCSDS 502.0-B-3, section 5): a header and, for each block, its metadata between
/// <c>META_START</c> and <c>META_STOP</c>, a line per state and its covariances between <c>COVARIANCE_START</c> and
/// <c>COVARIANCE_STOP</c>.
/// </summary>
internal static class OemKvn
{
    private const string MetaStart = "META_START";
    private const string MetaStop = "META_STOP";
    private const string CovarianceStart = "COVARIANCE_START";
    private const string CovarianceStop = "COVARIANCE_STOP";
    private const string Epoch = "EPOCH";
    private const string CovarianceFrame = "COV_REF_FRAME";

    private const string SegmentBlock = "segment";
    private const string MetadataPath = "body/segment/metadata";
    private const string StateBlock = "stateVector";
    private const string StatePath = "body/segment/data/stateVector";
    private const string CovarianceBlock = "covarianceMatrix";
    private const string CovariancePath = "body/segment/data/covarianceMatrix";

    // The rows of the lower triangle of a covariance: one term in the first, six in the last
    private const int CovarianceRows = 6;

    private static readonly string[] SupportedVersions = ["1.0", "2.0", Oem.Version];

    private static readonly string[] StateElements = ["EPOCH", "X", "Y", "Z", "X_DOT", "Y_DOT", "Z_DOT", "X_DDOT", "Y_DDOT", "Z_DDOT"];

    // The values of a line of the ephemeris: the date, the position and the velocity, then the acceleration or not
    private const int StateValues = 7;

    private static readonly KvnTable Header = new("oem", [new("CLASSIFICATION", "header"), new("CREATION_DATE", "header"),
        new("ORIGINATOR", "header"), new("MESSAGE_ID", "header")]);

    private static readonly KvnTable Metadata = new("oem", new[]
    {
        "OBJECT_NAME", "OBJECT_ID", "CENTER_NAME", "REF_FRAME", "REF_FRAME_EPOCH", "TIME_SYSTEM", "START_TIME", "USEABLE_START_TIME",
        "USEABLE_STOP_TIME", "STOP_TIME", "INTERPOLATION", "INTERPOLATION_DEGREE"
    }.Select(name => new KvnKeyword(name, MetadataPath)).ToArray());

    // Where the reader is in a message
    private enum Section
    {
        Header,
        Metadata,
        States,
        Covariances,
        End
    }

    /// <summary>The XML form of an OEM in the text form, or of several ones one after the other.</summary>
    /// <exception cref="KvnException">A line of the document is not one of an OEM.</exception>
    internal static string ToXml(TextReader document) => new Reader(document).Read();

    private sealed class Reader(TextReader document)
    {
        private readonly KvnLines _lines = new(document);
        private readonly KvnTree _tree = new();
        private Section _section;
        private int _rank;
        private KvnTree.Block? _covariance;
        private bool _covarianceFrame;
        private int _row;

        internal string Read()
        {
            while (_lines.Read())
            {
                if (_lines.TryReadComment(out var comment))
                {
                    _tree.AddComment(comment);
                }
                else if (_lines.Text.StartsWith(Oem.FormatId, StringComparison.Ordinal))
                {
                    StartMessage();
                }
                else if (!_tree.HoldsMessage)
                {
                    throw _lines.Error($"the first keyword is not {Oem.FormatId}: '{_lines.Text}'.");
                }
                else
                {
                    ReadLine();
                }
            }

            if (!_tree.HoldsMessage)
            {
                throw _lines.Error($"the document holds no {Oem.FormatId}.");
            }

            EndMessage();
            return _tree.ToXml();
        }

        private void StartMessage()
        {
            if (_tree.HoldsMessage)
            {
                EndMessage();
            }

            var (name, version) = _lines.ReadAssignment();
            if (name != Oem.FormatId || !SupportedVersions.Contains(version))
            {
                throw _lines.Error($"'{_lines.Text}': the versions read are {string.Join(", ", SupportedVersions)}.");
            }

            // The keywords of the versions 1.0 and 2.0 are those of 3.0, whose schema then checks them
            _tree.StartMessage("oem", Oem.FormatId, Oem.Version, _lines.Number);
            _section = Section.Header;
            _rank = -1;
        }

        // A message ends after the states of a block, or after its covariances
        private void EndMessage()
        {
            if (_section is Section.Metadata or Section.Covariances)
            {
                throw _lines.Error($"the document or the message ends without {(_section == Section.Metadata ? MetaStop : CovarianceStop)}.");
            }
        }

        private void ReadLine()
        {
            switch (_section)
            {
                case not (Section.Metadata or Section.Covariances) when _lines.Text == MetaStart:
                    _tree.Open(MetadataPath, _lines.Number, SegmentBlock);
                    _section = Section.Metadata;
                    _rank = -1;
                    break;
                case Section.Metadata when _lines.Text == MetaStop:
                    _section = Section.States;
                    break;
                case Section.States when _lines.Text == CovarianceStart:
                    _section = Section.Covariances;
                    _covariance = null;
                    break;
                case Section.Covariances when _lines.Text == CovarianceStop:
                    EndCovariance();
                    _section = Section.End;
                    break;
                case Section.Header:
                    ReadKeyword(Header);
                    break;
                case Section.Metadata:
                    ReadKeyword(Metadata);
                    break;
                case Section.States:
                    ReadState();
                    break;
                case Section.Covariances:
                    ReadCovarianceLine();
                    break;
                default:
                    throw _lines.Error($"'{_lines.Text}' is after {CovarianceStop}: only {MetaStart} is.");
            }
        }

        private void ReadKeyword(KvnTable table)
        {
            var (name, value) = _lines.ReadAssignment();
            _rank = table.Add(_tree, _lines, name, value, _rank);
        }

        private void ReadState()
        {
            var values = Values();
            if (values.Length != StateValues && values.Length != StateElements.Length)
            {
                throw _lines.Error($"a line of the ephemeris holds a date and 6 or 9 numbers: '{_lines.Text}'.");
            }

            var state = _tree.Open(StatePath, _lines.Number, StateBlock, takesComments: false);
            for (int i = 0; i < values.Length; i++)
            {
                state.Add(StateElements[i], values[i], _lines.Number);
            }
        }

        private void ReadCovarianceLine()
        {
            if (_lines.Text.Contains('='))
            {
                var (name, value) = _lines.ReadAssignment();
                if (name == Epoch)
                {
                    EndCovariance();
                    _covariance = _tree.Open(CovariancePath, _lines.Number, CovarianceBlock);
                    _covariance.Add(Epoch, value, _lines.Number);
                    _covarianceFrame = false;
                    _row = 0;
                }
                else if (name == CovarianceFrame && _covariance != null && _row == 0 && !_covarianceFrame)
                {
                    _covariance.Add(CovarianceFrame, value, _lines.Number);
                    _covarianceFrame = true;
                }
                else
                {
                    throw _lines.Error($"{name} is not a keyword of a covariance, or is given twice or out of its order, which the standard fixes.");
                }

                return;
            }

            var values = Values();
            if (_covariance == null || _row == CovarianceRows)
            {
                throw _lines.Error($"a covariance begins with {Epoch} and has {CovarianceRows} rows: '{_lines.Text}'.");
            }

            if (values.Length != _row + 1)
            {
                throw _lines.Error($"the row {_row + 1} of a covariance holds {_row + 1} number{(_row > 0 ? "s" : "")}: '{_lines.Text}'.");
            }

            int first = _row * (_row + 1) / 2;
            for (int i = 0; i < values.Length; i++)
            {
                _covariance.Add(CovarianceMatrix.TermKeywords[first + i].Keyword, values[i], _lines.Number);
            }

            _row++;
        }

        private void EndCovariance()
        {
            if (_covariance != null && _row < CovarianceRows)
            {
                throw _lines.Error($"the covariance before this line has {_row} of its {CovarianceRows} rows.");
            }
        }

        private string[] Values() => _lines.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>The text form of an OEM, from the elements of its XML form.</summary>
    /// <param name="message">The <c>oem</c> element.</param>
    /// <param name="format">How its numbers were written.</param>
    /// <exception cref="InvalidOperationException">The text form cannot hold a value of the message.</exception>
    internal static string Write(XElement message, CcsdsNumberFormat format)
    {
        var writer = new KvnWriter(Metadata.Width);
        writer.Assignment(new KvnKeyword(Oem.FormatId, ""), Oem.Version);
        Write(writer, Header, message.Element("header")!);
        foreach (var segment in message.Element("body")!.Elements(SegmentBlock))
        {
            writer.Blank();
            writer.Line(MetaStart);
            Write(writer, Metadata, segment.Element("metadata")!);
            writer.Line(MetaStop);
            writer.Blank();
            WriteData(writer, segment.Element("data")!, format);
        }

        return writer.ToString();
    }

    private static void Write(KvnWriter writer, KvnTable table, XElement block)
    {
        WriteComments(writer, block);
        foreach (var element in block.Elements())
        {
            if (table.Find(element.Name.LocalName) is { } keyword)
            {
                writer.Assignment(keyword, element.Value);
            }
        }
    }

    private static void WriteComments(KvnWriter writer, XElement block)
    {
        foreach (var comment in block.Elements("COMMENT"))
        {
            writer.Comment(comment.Value);
        }
    }

    private static void WriteData(KvnWriter writer, XElement data, CcsdsNumberFormat format)
    {
        WriteComments(writer, data);
        foreach (var state in data.Elements(StateBlock))
        {
            writer.Line(string.Join(' ', state.Elements().Select((element, i) => i == 0 ? element.Value : Real(element, format))));
        }

        var covariances = data.Elements(CovarianceBlock).ToArray();
        if (covariances.Length == 0)
        {
            return;
        }

        writer.Blank();
        writer.Line(CovarianceStart);

        // The text form takes the comments of the covariances after its start only (CCSDS 502.0-B-3, 7.8.9)
        foreach (var covariance in covariances)
        {
            WriteComments(writer, covariance);
        }

        foreach (var covariance in covariances)
        {
            writer.Assignment(new KvnKeyword(Epoch, ""), covariance.Element(Epoch)!.Value);
            if (covariance.Element(CovarianceFrame) is { } frame)
            {
                writer.Assignment(new KvnKeyword(CovarianceFrame, ""), frame.Value);
            }

            var terms = CovarianceMatrix.TermKeywords.Select(term => Real(covariance.Element(term.Keyword)!, format)).ToArray();
            for (int row = 0, first = 0; row < CovarianceRows; first += ++row)
            {
                writer.Line(string.Join(' ', terms.Skip(first).Take(row + 1)));
            }
        }

        writer.Line(CovarianceStop);
    }

    // The fixed decimals are in the form of the standard already
    private static string Real(XElement element, CcsdsNumberFormat format) => format == CcsdsNumberFormat.FixedDecimals
        ? element.Value
        : KvnWriter.Real(double.Parse(element.Value, NumberStyles.Float, CultureInfo.InvariantCulture));
}
