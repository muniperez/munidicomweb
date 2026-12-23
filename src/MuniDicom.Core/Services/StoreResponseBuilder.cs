using System.Net;
using FellowOakDicom;
using MuniDicom.Core.Dicom;

namespace MuniDicom.Core.Services;

/// <summary>Builds the Azure-compatible STOW-RS response dataset and status code.</summary>
public static class StoreResponseBuilder
{
    public static (HttpStatusCode Status, DicomDataset? Dataset) Build(IReadOnlyList<StoreInstanceResult> results, string baseUrl, string? routeStudyUid)
    {
        if (results.Count == 0)
        {
            return (HttpStatusCode.NoContent, null);
        }

        var dataset = new DicomDataset().NotValidated();
        var succeeded = results.Where(r => r.Succeeded).ToList();
        var failed = results.Where(r => !r.Succeeded).ToList();

        if (routeStudyUid is not null && succeeded.Count > 0)
        {
            dataset.Add(DicomTag.RetrieveURL, $"{baseUrl}/studies/{routeStudyUid}");
        }

        if (failed.Count > 0)
        {
            var items = failed.Select(r =>
            {
                var item = new DicomDataset().NotValidated();
                if (r.SopClassUid is not null)
                {
                    item.Add(DicomTag.ReferencedSOPClassUID, r.SopClassUid);
                }

                if (r.SopInstanceUid is not null)
                {
                    item.Add(DicomTag.ReferencedSOPInstanceUID, r.SopInstanceUid);
                }

                item.Add(DicomTag.FailureReason, r.FailureCode!.Value);
                if (r.Errors.Count > 0)
                {
                    item.Add(new DicomSequence(DicomTag.FailedAttributesSequence, r.Errors.Select(ErrorComment).ToArray()));
                }

                return item;
            }).ToArray();
            dataset.Add(new DicomSequence(DicomTag.FailedSOPSequence, items));
        }

        if (succeeded.Count > 0)
        {
            var items = succeeded.Select(r =>
            {
                var item = new DicomDataset().NotValidated();
                item.Add(DicomTag.ReferencedSOPClassUID, r.SopClassUid!);
                item.Add(DicomTag.ReferencedSOPInstanceUID, r.SopInstanceUid!);
                item.Add(DicomTag.RetrieveURL, $"{baseUrl}/studies/{r.StudyInstanceUid}/series/{r.SeriesInstanceUid}/instances/{r.SopInstanceUid}");
                if (r.Warnings.Count > 0)
                {
                    item.Add(DicomTag.WarningReason, StoreFailureCodes.ValidationWarning);
                    item.Add(new DicomSequence(DicomTag.FailedAttributesSequence, r.Warnings.Select(ErrorComment).ToArray()));
                }

                return item;
            }).ToArray();
            dataset.Add(new DicomSequence(DicomTag.ReferencedSOPSequence, items));
        }

        var status = failed.Count == results.Count
            ? HttpStatusCode.Conflict
            : failed.Count > 0 || succeeded.Any(r => r.Warnings.Count > 0) ? HttpStatusCode.Accepted : HttpStatusCode.OK;
        return (status, dataset);
    }

    private static DicomDataset ErrorComment(string message)
    {
        var text = message.Length > 64 * 4 ? message[..256] : message;
        return new DicomDataset().NotValidated().Add(DicomTag.ErrorComment, text);
    }
}
