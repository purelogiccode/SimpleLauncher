using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Serialization;
using MessagePack;
using XmlToBinaryConverter.Models;

namespace XmlToBinaryConverter.Services;

/// <summary>
///     Provides XML to binary and binary to XML conversion functionality.
/// </summary>
public static class ConverterService
{
    /// <summary>
    ///     Converts an XML file to binary MessagePack format asynchronously.
    /// </summary>
    /// <param name="inputPath">The path to the input XML file.</param>
    /// <param name="outputPath">The path to save the output binary file.</param>
    /// <param name="progress">Progress reporter for status updates.</param>
    public static async Task ConvertXmlToBinaryAsync(string inputPath, string outputPath, IProgress<string> progress)
    {
        EnsureDistinctPaths(inputPath, outputPath);

        try
        {
            progress.Report("Reading and parsing XML file...");

            // Parse through XmlReader.Create(path): it honours the XML declaration's
            // encoding (a legacy windows-1252 history.xml decoded as UTF-8 produced U+FFFD
            // in every accented title). XmlSerializer and MessagePack are CPU-bound, so
            // run them off the UI thread instead of freezing the tool.
            var serializer = new XmlSerializer(typeof(History));
            History? history = await Task.Run(() =>
            {
                using var xmlReader = XmlReader.Create(inputPath, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Ignore,
                    XmlResolver = null
                });

                try
                {
                    return serializer.Deserialize(xmlReader) as History;
                }
                catch (InvalidOperationException ex) when (ex.InnerException != null)
                {
                    throw new InvalidOperationException(
                        $"Failed to deserialize XML content. Inner exception: {ex.InnerException.Message}", ex);
                }
            });

            if (history == null) throw new InvalidOperationException("Failed to deserialize XML content.");

            progress.Report("Serializing to binary format...");

            // Serialize to MessagePack
            var binaryData = await Task.Run(() => MessagePackSerializer.Serialize(history));

            progress.Report("Saving binary file...");

            // Save to the output file
            await File.WriteAllBytesAsync(outputPath, binaryData);

            progress.Report("Conversion completed successfully!");
            Log.Information("XML to binary conversion completed: {OutputPath}", outputPath);
        }
        catch (Exception ex)
        {
            progress.Report($"Error during conversion: {ex.Message}");
            // Rethrow so the caller classifies/logs the failure exactly once.
            throw;
        }
    }


    /// <summary>
    ///     Converts a binary MessagePack file to XML format asynchronously.
    /// </summary>
    /// <param name="inputPath">The path to the input binary file.</param>
    /// <param name="outputPath">The path to save the output XML file.</param>
    /// <param name="progress">Progress reporter for status updates.</param>
    public static async Task ConvertBinaryToXmlAsync(string inputPath, string outputPath, IProgress<string> progress)
    {
        EnsureDistinctPaths(inputPath, outputPath);

        try
        {
            progress.Report("Reading binary file...");

            // Read binary data
            var binaryData = await File.ReadAllBytesAsync(inputPath);

            progress.Report("Deserializing from binary format...");

            // Deserialize from MessagePack
            var history = await Task.Run(() => MessagePackSerializer.Deserialize<History>(binaryData));

            progress.Report("Saving XML file...");

            // Serialize objects back to XML. A StringWriter reports UTF-16 and makes the
            // serializer declare encoding="utf-16" while the file itself is written as
            // UTF-8; serialize through an XmlWriter over a UTF-8 stream instead so the
            // declaration matches the bytes (standard readers reject the mismatch).
            var serializer = new XmlSerializer(typeof(History));
            var xmlBytes = await Task.Run(() =>
            {
                using var stream = new MemoryStream();
                var settings = new XmlWriterSettings
                {
                    Encoding = new UTF8Encoding(false),
                    Indent = true
                };
                using (var xmlWriter = XmlWriter.Create(stream, settings))
                {
                    serializer.Serialize(xmlWriter, history);
                }

                return stream.ToArray();
            });

            await File.WriteAllBytesAsync(outputPath, xmlBytes);

            progress.Report("Conversion completed successfully!");
            Log.Information("Binary to XML conversion completed: {OutputPath}", outputPath);
        }
        catch (Exception ex)
        {
            progress.Report($"Error during conversion: {ex.Message}");
            // Rethrow so the caller classifies/logs the failure exactly once.
            throw;
        }
    }

    /// <summary>
    ///     Rejects identical input/output paths: converting a file onto itself would overwrite
    ///     the source after reading it and destroy the user's input.
    /// </summary>
    private static void EnsureDistinctPaths(string inputPath, string outputPath)
    {
        if (PathsEqual(inputPath, outputPath))
        {
            throw new InvalidOperationException(
                "The output path must be different from the input path: converting onto the source file would overwrite it.");
        }
    }

    private static bool PathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second),
                StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }
    }
}