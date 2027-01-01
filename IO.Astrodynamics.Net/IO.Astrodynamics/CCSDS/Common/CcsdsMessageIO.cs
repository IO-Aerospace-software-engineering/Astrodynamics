// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Linq;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>
/// The one verb set of the CCSDS messages (R22 of #668): the read of a file or a text, one message or every message, with
/// the checks of <see cref="CcsdsReadOptions"/>, and the check before a write of <see cref="CcsdsWriteOptions"/>, shared
/// by <see cref="Omm"/>, <see cref="Opm"/>, <see cref="Oem"/> and <see cref="Cdm"/> through their internal reader and validator. A document in
/// the text form (KVN) is read through its XML form, for the types that have one here.
/// </summary>
/// <typeparam name="TMessage">The message type.</typeparam>
/// <typeparam name="TResult">The validation result of the message type.</typeparam>
internal sealed class CcsdsMessageIO<TMessage, TResult>
{
    private readonly string _type;
    private readonly Func<string, TResult> _schemaOfFile;
    private readonly Func<string, TResult> _schemaOfText;
    private readonly Func<XDocument, bool, IReadOnlyList<TMessage>> _read;
    private readonly Func<CcsdsReadOptions, Func<TMessage, TResult>> _validator;
    private readonly Func<TMessage, TResult> _writeValidator;
    private readonly Func<TResult, bool> _isValid;
    private readonly Func<string, TResult, CcsdsFormatException> _invalid;
    private readonly Func<string, Exception, CcsdsFormatException> _parseError;
    private readonly Func<TextReader, string> _xmlOfKvn;
    private readonly bool _hasFixedDecimals;

    /// <param name="type">The message type as CCSDS names it (OMM, OPM, OEM, CDM).</param>
    /// <param name="schemaOfFile">The schema validation of a file.</param>
    /// <param name="schemaOfText">The schema validation of a text.</param>
    /// <param name="read">The reader: the one message of a document (false) or every message (true).</param>
    /// <param name="validator">The content validation of a message with the switches of the options, which throws
    /// <see cref="ArgumentException"/> (<c>options</c>) for a switch turned off that the type has not.</param>
    /// <param name="isValid">Whether a validation result holds no error.</param>
    /// <param name="invalid">The validation exception of the type.</param>
    /// <param name="parseError">The parse exception of the type.</param>
    /// <param name="xmlOfKvn">The XML form of a document in the text form (KVN), which throws <see cref="KvnException"/>; null
    /// for a type this library reads and writes in XML only.</param>
    /// <param name="hasFixedDecimals">Whether the type is written with <see cref="CcsdsNumberFormat.FixedDecimals"/> too.</param>
    /// <param name="writeValidator">The content validation before a write; null for that of a message read.</param>
    internal CcsdsMessageIO(string type, Func<string, TResult> schemaOfFile, Func<string, TResult> schemaOfText,
        Func<XDocument, bool, IReadOnlyList<TMessage>> read, Func<CcsdsReadOptions, Func<TMessage, TResult>> validator,
        Func<TResult, bool> isValid,
        Func<string, TResult, CcsdsFormatException> invalid, Func<string, Exception, CcsdsFormatException> parseError,
        Func<TextReader, string> xmlOfKvn = null, bool hasFixedDecimals = false, Func<TMessage, TResult> writeValidator = null)
    {
        _type = type;
        _schemaOfFile = schemaOfFile;
        _schemaOfText = schemaOfText;
        _read = read;
        _validator = validator;
        _isValid = isValid;
        _invalid = invalid;
        _parseError = parseError;
        _xmlOfKvn = xmlOfKvn;
        _hasFixedDecimals = hasFixedDecimals;
        _writeValidator = writeValidator;
    }

    /// <summary>The messages of a file: the one message (<paramref name="all"/> false) or every message.</summary>
    internal IReadOnlyList<TMessage> Load(string path, CcsdsReadOptions options, bool all)
    {
        ArgumentNullException.ThrowIfNull(path);
        options ??= CcsdsReadOptions.Default;
        var validate = _validator(options);
        if (!File.Exists(path))
            throw new FileNotFoundException($"{_type} file not found: {path}", path);

        return Read(UntrustedXml.File(path), () => _schemaOfFile(path), options, validate, all);
    }

    /// <summary>The messages of a text: the one message (<paramref name="all"/> false) or every message.</summary>
    internal IReadOnlyList<TMessage> Parse(string xml, CcsdsReadOptions options, bool all)
    {
        ArgumentNullException.ThrowIfNull(xml);
        options ??= CcsdsReadOptions.Default;
        var validate = _validator(options);
        if (string.IsNullOrWhiteSpace(xml))
            throw _parseError($"The text holds no {_type}.", null);

        return Read(UntrustedXml.Text(xml), () => _schemaOfText(xml), options, validate, all);
    }

    /// <summary>The messages of a reader, read to its end, as <see cref="Parse(string, CcsdsReadOptions, bool)"/>.</summary>
    internal IReadOnlyList<TMessage> Parse(TextReader reader, CcsdsReadOptions options, bool all)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return Parse(reader.ReadToEnd(), options, all);
    }

    /// <summary>The one message of a file, or false for a missing file or a document the checks or the reader refuse.</summary>
    internal bool TryLoad(string path, CcsdsReadOptions options, out TMessage result)
    {
        result = default;
        if (path == null || !File.Exists(path))
            return false;

        try
        {
            result = Load(path, options, false)[0];
            return true;
        }
        catch (CcsdsFormatException)
        {
            return false;
        }
    }

    /// <summary>The one message of a text, or false for a null text or a document the checks or the reader refuse.</summary>
    internal bool TryParse(string xml, CcsdsReadOptions options, out TMessage result)
    {
        result = default;
        if (xml == null)
            return false;

        try
        {
            result = Parse(xml, options, false)[0];
            return true;
        }
        catch (CcsdsFormatException)
        {
            return false;
        }
    }

    /// <summary>The check before a write: the content validation unless <see cref="CcsdsWriteOptions.ValidateContent"/>
    /// is false; an error throws the validation exception. The number format is one the type is written with.</summary>
    /// <exception cref="ArgumentException">A number format the type is not written with.</exception>
    internal void CheckBeforeWrite(TMessage message, CcsdsWriteOptions options)
    {
        if (options.NumberFormat != CcsdsNumberFormat.Exact && !(options.NumberFormat == CcsdsNumberFormat.FixedDecimals && _hasFixedDecimals))
            throw new ArgumentException($"The numbers of the {_type} are not written with {options.NumberFormat}.", nameof(options));

        if (!options.ValidateContent)
            return;

        var result = (_writeValidator ?? _validator(CcsdsReadOptions.Default))(message);
        if (!_isValid(result))
            throw _invalid($"Content validation failed before writing the {_type}.", result);
    }

    /// <summary>Whether <c>Save</c> writes the text form; a type without one refuses it.</summary>
    /// <exception cref="ArgumentException">The text form for a type without one, or a value outside <see cref="CcsdsFormat"/>.</exception>
    internal bool WritesKvn(CcsdsWriteOptions options) => options.Format switch
    {
        CcsdsFormat.Xml => false,
        CcsdsFormat.Kvn when _xmlOfKvn != null => true,
        CcsdsFormat.Kvn => throw new ArgumentException($"This library writes the {_type} in XML only, not in the text form (KVN).", nameof(options)),
        _ => throw new ArgumentException($"{options.Format} is not a form of a CCSDS message.", nameof(options))
    };

    // The schema once per document, then the reader, then the content of each message. A document UntrustedXml refuses is a
    // parse exception with or without the schema, whose validation reads the document to its end first
    private IReadOnlyList<TMessage> Read(Func<TextReader> open, Func<TResult> schema, CcsdsReadOptions options,
        Func<TMessage, TResult> validate, bool all)
    {
        XDocument document;
        try
        {
            if (IsKvn(open))
            {
                if (_xmlOfKvn == null)
                    throw _parseError($"The document is in the text form (KVN): this library reads the {_type} in XML only.", null);

                // Its XML form, each element on the line of the text it comes from, then checked and read as a document in XML
                using var text = open();
                string xml = _xmlOfKvn(text);
                open = UntrustedXml.Text(xml);
                schema = () => _schemaOfText(xml);
            }

            if (options.ValidateSchema)
            {
                var schemaResult = schema();
                if (!_isValid(schemaResult))
                    throw _invalid("Schema validation failed.", schemaResult);
            }

            document = UntrustedXml.Load(open());
        }
        catch (KvnException ex)
        {
            throw _parseError($"Failed to parse {_type} KVN. {ex.Message}", ex);
        }
        catch (XmlRefusedException ex)
        {
            throw _parseError($"Failed to parse {_type} XML. {ex.Message}", ex);
        }
        catch (XmlException ex)
        {
            throw _parseError($"Failed to parse {_type} XML.", ex);
        }

        var messages = _read(document, all);
        if (options.ValidateContent)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                var contentResult = validate(messages[i]);
                if (!_isValid(contentResult))
                {
                    throw _invalid(messages.Count == 1
                        ? "Content validation failed."
                        : $"Content validation failed for {_type} {i + 1} of {messages.Count}.", contentResult);
                }
            }
        }

        return messages;
    }

    // The text form begins with its version keyword (CCSDS_CDM_VERS); a comment before it is tolerated. Any other text is taken
    // as XML, whose checks say what is wrong with it
    private static bool IsKvn(Func<TextReader> open)
    {
        using var document = open();
        int c;
        do
        {
            c = document.Read();
        } while (c == '\uFEFF' || (c >= 0 && char.IsWhiteSpace((char)c)));

        if (c != 'C')
            return false;

        var start = new char[6];
        int length = document.ReadBlock(start, 0, start.Length);
        var text = new string(start, 0, length);
        return text == "OMMENT" || text.StartsWith("CSDS_", StringComparison.Ordinal);
    }
}
