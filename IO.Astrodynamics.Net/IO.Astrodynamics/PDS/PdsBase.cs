// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Xml;
using System.Xml.Schema;
using System.Xml.Serialization;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Pds;

/// <summary>
/// Base class to manage PDS archives.
/// You can use the specific classes implemented in this framework or implement your own by extending this class
/// </summary>
/// <typeparam name="T"></typeparam>
public abstract class PdsBase<T> where T : class
{
    public PdsConfiguration Configuration { get; }

    /// <summary>
    /// Instantiate PDS from given configuation
    /// </summary>
    /// <param name="configuration">The configuration hold a set of xml schema and associated namespace</param>
    /// <exception cref="ArgumentNullException"></exception>
    public PdsBase(PdsConfiguration configuration)
    {
        Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    }

    /// <summary>
    /// Validate PDS archive from a given file
    /// </summary>
    /// <param name="file"></param>
    /// <returns></returns>
    public string[] ValidateArchive(FileInfo file)
    {
        using var stream = file.OpenRead();
        return ValidateArchive(stream);
    }

    /// <summary>
    /// Validate PDS archive from Xml stream and return detailed errors if any
    /// </summary>
    /// <remarks>
    /// The validation stops after 100 errors, a last line saying that the archive may hold more; a message of more than
    /// 2000 characters is shortened. An <c>xsi:nil</c> that is not a boolean is an error as any other (#1060). A value that
    /// .NET fails to convert, which only a schema of the caller can meet, is the last error, with its position. The schemas
    /// of the configuration are read once, at the first validation: one instance validates any number of archives, on
    /// several threads at once included.
    /// </remarks>
    /// <param name="xmlStream"></param>
    /// <returns></returns>
    /// <exception cref="XmlException">The archive is malformed, holds a document type declaration, nests more than 64
    /// elements, or uses a namespace whose name is longer than 1000 characters.</exception>
    public string[] ValidateArchive(Stream xmlStream)
    {
        ArgumentNullException.ThrowIfNull(xmlStream);
        var open = UntrustedXml.Buffered(xmlStream);
        UntrustedXml.Scan(open());
        try
        {
            return Validate((settings, _) => new UntrustedXmlReader(open(), settings));
        }
        catch (FormatException)
        {
            // .NET throws for an xsi:nil that is not a boolean, where it reads it: the archive is invalid, and is validated again
            // through a reader that reports the value
            return Validate((settings, limit) => XmlReader.Create(new InvalidNilXmlReader(open(), limit), settings), true);
        }
    }

    private string[] Validate(Func<XmlReaderSettings, SchemaIssueLimit, XmlReader> open, bool reportsNil = false)
    {
        List<string> errors = new List<string>();
        XmlReaderSettings pdsSettings = UntrustedXml.Settings();
        pdsSettings.Schemas = Configuration.SchemaSet;

        var limit = new SchemaIssueLimit((_, message, _) => errors.Add(message));
        pdsSettings.ValidationType = ValidationType.Schema;
        pdsSettings.ValidationEventHandler += (_, e) => limit.Add(e);

        using var pdsArchive = open(pdsSettings, limit);
        try
        {
            while (pdsArchive.Read())
            {
            }
        }
        catch (SchemaIssueLimit.Stop)
        {
            errors.Add($"The validation stopped after {limit.Count} errors: the archive may hold more.");
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException || (reportsNil && ex is FormatException))
        {
            // A value .NET fails to convert instead of refusing it, such as an xs:dateTime that rounds to the year 10000
            var position = (IXmlLineInfo)pdsArchive;
            errors.Add($"The validation stopped at line {position.LineNumber}, position {position.LinePosition}: " +
                       UntrustedXml.Shorten(ex.Message));
        }

        return errors.ToArray();
    }

    /// <summary>
    /// Generate xml data from pds entity
    /// </summary>
    /// <param name="pdsEntity"></param>
    /// <returns></returns>
    [RequiresUnreferencedCode("The caller of this method may require access to all members of the target type.")]
    [RequiresDynamicCode("XML serialization requires dynamic code generation")]
    public string GenerateArchive(T pdsEntity)
    {
        XmlSerializer serializer = new XmlSerializer(typeof(T));
        using var sw = new Utf8StringWriter();
        serializer.Serialize(sw, pdsEntity);
        return sw.ToString();
    }

    /// <summary>
    /// Load PDS Archive from xml file
    /// </summary>
    /// <param name="file">Xml Archive</param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="XmlException">The archive holds a document type declaration, nests more than 64
    /// elements, or uses a namespace whose name is longer than 1000 characters.</exception>
    [RequiresUnreferencedCode("The caller of this method may require access to all members of the target type.")]
    [RequiresDynamicCode("XML serialization requires dynamic code generation")]
    public T LoadArchive(FileInfo file)
    {
        XmlSerializer xmlSerializer = new XmlSerializer(typeof(T));
        var open = UntrustedXml.File(file.FullName);
        using (var reader = new UntrustedXmlReader(open(), UntrustedXml.Settings()))
        {
            if (!xmlSerializer.CanDeserialize(reader))
            {
                throw new ArgumentException("Invalid xml");
            }
        }

        using var archive = new UntrustedXmlReader(open(), UntrustedXml.Settings(true));
        try
        {
            return xmlSerializer.Deserialize(archive) as T;
        }
        catch (InvalidOperationException ex) when (ex.InnerException is XmlRefusedException)
        {
            // The serializer wraps the exceptions of its reader
            throw ex.InnerException;
        }
        catch (InvalidOperationException ex) when (!ReferenceEquals(UntrustedXml.Shorten(ex), ex))
        {
            throw UntrustedXml.Shorten(ex);
        }
    }
}
