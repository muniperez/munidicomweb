using System.Net;

namespace MuniDicom.Core.Errors;

/// <summary>Domain error that maps to a specific HTTP status code.</summary>
public class DicomServiceException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public static DicomServiceException BadRequest(string message) => new(HttpStatusCode.BadRequest, message);

    public static DicomServiceException NotFound(string message) => new(HttpStatusCode.NotFound, message);

    public static DicomServiceException Conflict(string message) => new(HttpStatusCode.Conflict, message);

    public static DicomServiceException NotAcceptable(string message) => new(HttpStatusCode.NotAcceptable, message);

    public static DicomServiceException UnsupportedMediaType(string message) => new(HttpStatusCode.UnsupportedMediaType, message);

    public static DicomServiceException StudyNotFound() => NotFound("The specified study cannot be found.");

    public static DicomServiceException SeriesNotFound() => NotFound("The specified series cannot be found.");

    public static DicomServiceException InstanceNotFound() => NotFound("The specified instance cannot be found.");

    public static DicomServiceException FrameNotFound() => NotFound("The specified frame cannot be found.");

    public static DicomServiceException PartitionNotFound() => NotFound("The specified partition cannot be found.");
}
