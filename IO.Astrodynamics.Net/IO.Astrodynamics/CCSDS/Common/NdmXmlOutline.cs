// Copyright 2026. Sylvain Guillet (sylvain.guillet@tutamail.com)
#nullable enable
using System.IO;
using System.Xml;
using IO.Astrodynamics.Helpers;

namespace IO.Astrodynamics.Ccsds;

/// <summary>What the choice of the schemas reads of a document, kept by one scan of it and no tree.</summary>
/// <param name="RootName">The local name of the root element.</param>
/// <param name="RootNamespace">The namespace of the root element, empty for none.</param>
/// <param name="RootLine">The line of the root element.</param>
/// <param name="HoldsNamespace">Whether an element is in the NDM/XML namespace.</param>
/// <param name="HoldsMessage">Whether a child of the root is a message of the type asked, in one of the standard forms.</param>
internal sealed record NdmXmlOutline(string RootName, string RootNamespace, int RootLine, bool HoldsNamespace, bool HoldsMessage)
{
    /// <summary>The outline of a document, read to its end.</summary>
    /// <exception cref="XmlRefusedException">See <see cref="UntrustedXmlReader.Read"/>.</exception>
    /// <exception cref="XmlException">A malformed document.</exception>
    internal static NdmXmlOutline Read(TextReader document, string messageName)
    {
        string rootName = "", rootNamespace = "";
        int rootLine = 0;
        bool holdsNamespace = false, holdsMessage = false;
        using var reader = new UntrustedXmlReader(document, UntrustedXml.Settings(true));
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            holdsNamespace |= reader.NamespaceURI == NdmXmlStandardForms.Namespace;
            if (reader.Depth == 0)
            {
                (rootName, rootNamespace, rootLine) = (reader.LocalName, reader.NamespaceURI, reader.LineNumber);
            }
            else if (reader.Depth == 1)
            {
                holdsMessage |= reader.LocalName == messageName && NdmXmlStandardForms.IsInForm(reader.NamespaceURI);
            }
        }

        return new NdmXmlOutline(rootName, rootNamespace, rootLine, holdsNamespace, holdsMessage);
    }
}
