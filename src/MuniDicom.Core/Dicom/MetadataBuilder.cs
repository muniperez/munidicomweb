using FellowOakDicom;
using FellowOakDicom.IO.Buffer;

namespace MuniDicom.Core.Dicom;

/// <summary>Builds the dicom+json metadata representation (binary/bulk attributes omitted, like Azure).</summary>
public static class MetadataBuilder
{
    private static readonly HashSet<string> BulkVrCodes = ["OB", "OD", "OF", "OL", "OV", "OW", "UN"];

    public static bool IsBulkVr(DicomVR vr) => BulkVrCodes.Contains(vr.Code);

    /// <summary>
    /// Copies the dataset without bulk-data attributes. When <paramref name="bulkDataUriFactory"/> is provided,
    /// top-level bulk attributes are replaced by BulkDataURI references instead of being omitted.
    /// </summary>
    public static DicomDataset Build(DicomDataset source, Func<DicomTag, string>? bulkDataUriFactory = null)
    {
        var result = new DicomDataset().NotValidated();
        foreach (var item in source)
        {
            switch (item)
            {
                case DicomSequence sequence:
                    var items = sequence.Items.Select(i => Build(i)).ToArray();
                    result.Add(new DicomSequence(sequence.Tag, items));
                    break;
                case DicomFragmentSequence:
                    if (bulkDataUriFactory is not null)
                    {
                        result.Add(new DicomOtherByte(item.Tag, new BulkDataUriByteBuffer(bulkDataUriFactory(item.Tag))));
                    }

                    break;
                default:
                    if (IsBulkVr(item.ValueRepresentation))
                    {
                        if (bulkDataUriFactory is not null)
                        {
                            result.Add(CreateBulkReference(item, bulkDataUriFactory(item.Tag)));
                        }
                    }
                    else
                    {
                        result.Add(item);
                    }

                    break;
            }
        }

        return result;
    }

    public static string BuildJson(DicomDataset source) => DicomJson.Serialize(Build(source));

    private static DicomItem CreateBulkReference(DicomItem item, string uri)
    {
        var buffer = new BulkDataUriByteBuffer(uri);
        return item.ValueRepresentation.Code switch
        {
            "OW" => new DicomOtherWord(item.Tag, buffer),
            "OF" => new DicomOtherFloat(item.Tag, buffer),
            "OD" => new DicomOtherDouble(item.Tag, buffer),
            "OL" => new DicomOtherLong(item.Tag, buffer),
            "OV" => new DicomOtherVeryLong(item.Tag, buffer),
            "UN" => new DicomUnknown(item.Tag, buffer),
            _ => new DicomOtherByte(item.Tag, buffer),
        };
    }
}
