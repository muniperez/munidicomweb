using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FellowOakDicom;
using Microsoft.Health.FellowOakDicom.Serialization;

namespace MuniDicom.Core.Dicom;

/// <summary>DICOM JSON (PS3.18 F.2) serialization using the same converter as Azure Health Data Services.</summary>
public static class DicomJson
{
    public const string MediaType = "application/dicom+json";

    public static JsonSerializerOptions Options { get; } = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new DicomJsonConverter(writeTagsAsKeywords: false, autoValidate: false, numberSerializationMode: NumberSerializationMode.PreferablyAsNumber) },
    };

    public static string Serialize(DicomDataset dataset) => JsonSerializer.Serialize(dataset, Options);

    public static string SerializeArray(IEnumerable<DicomDataset> datasets) => JsonSerializer.Serialize(datasets, Options);

    public static DicomDataset Deserialize(string json) =>
        JsonSerializer.Deserialize<DicomDataset>(json, Options) ?? throw new JsonException("Empty DICOM JSON document.");

    /// <summary>Parses either a single DICOM JSON object or an array of objects.</summary>
    public static List<DicomDataset> DeserializeOneOrMany(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            return JsonSerializer.Deserialize<List<DicomDataset>>(json, Options) ?? [];
        }

        return [Deserialize(json)];
    }

    /// <summary>Writes a JSON array from already-serialized dataset documents without re-parsing them.</summary>
    public static async Task WriteRawArrayAsync(Stream stream, IEnumerable<string> jsonDocuments, CancellationToken cancellationToken)
    {
        var first = true;
        await stream.WriteAsync("["u8.ToArray(), cancellationToken);
        foreach (var doc in jsonDocuments)
        {
            if (!first)
            {
                await stream.WriteAsync(","u8.ToArray(), cancellationToken);
            }

            first = false;
            await stream.WriteAsync(Encoding.UTF8.GetBytes(doc), cancellationToken);
        }

        await stream.WriteAsync("]"u8.ToArray(), cancellationToken);
    }
}
