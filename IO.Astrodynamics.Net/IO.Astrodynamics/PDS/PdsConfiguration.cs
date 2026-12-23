// Copyright 2023. Sylvain Guillet (sylvain.guillet@tutamail.com)

using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Schema;

namespace IO.Astrodynamics.Pds;

/// <summary>
/// This class handles configuration to manage PDS archive
/// </summary>
public class PdsConfiguration
{
    private readonly HashSet<(string nms,Stream stream)> _schemas;
    private readonly Lazy<XmlSchemaSet> _schemaSet;
    public IReadOnlyCollection<(string nms,Stream stream)> Schemas => _schemas;

    /// <summary>
    /// Instantiate a PDS configuration from namespace and schemas 
    /// </summary>
    /// <param name="schemas"></param>
    /// <exception cref="ArgumentNullException"></exception>
    public PdsConfiguration(params (string nms,Stream stream)[] schemas)
    {
        if (schemas == null) throw new ArgumentNullException(nameof(schemas));
        _schemas = new HashSet<(string nms,Stream stream)>(schemas);
        _schemaSet = new Lazy<XmlSchemaSet>(ReadSchemas);
    }

    /// <summary>
    /// The schemas, compiled: the streams are read once, at the first access, whatever the number of threads (#1059). A
    /// schema that cannot be read throws its exception at each access. The set is not changed afterwards, so that the
    /// validations of several threads can share it.
    /// </summary>
    internal XmlSchemaSet SchemaSet => _schemaSet.Value;

    private XmlSchemaSet ReadSchemas()
    {
        var schemaSet = new XmlSchemaSet();
        foreach (var schema in _schemas)
        {
            schemaSet.Add(schema.nms, XmlReader.Create(schema.stream));
        }

        try
        {
            schemaSet.Compile();
        }
        catch (XmlSchemaException)
        {
            // The validation compiles the set again and throws the error, at each call
        }

        return schemaSet;
    }
}