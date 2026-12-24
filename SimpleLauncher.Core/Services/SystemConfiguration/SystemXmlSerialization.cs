using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SimpleLauncher.Core.Services.SystemConfiguration;

/// <summary>
///     Serializes system configuration XML with the legacy compatibility formatting shared by
///     the unified database writer and the legacy file writer.
/// </summary>
internal static class SystemXmlSerialization
{
    internal static byte[] Serialize(XDocument xmlDoc)
    {
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = "  ",
            NewLineHandling = NewLineHandling.Replace,
            Encoding = Encoding.UTF8
        };

        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, settings))
        {
            xmlDoc.Declaration ??= new XDeclaration("1.0", "utf-8", null);
            xmlDoc.Save(writer);
        }

        var xmlBytes = ms.ToArray();
        if (xmlBytes.Length == 0)
            throw new InvalidOperationException("Generated system XML is empty.");

        return xmlBytes;
    }
}
