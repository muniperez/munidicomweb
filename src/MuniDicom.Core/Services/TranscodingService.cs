using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.Imaging.Codec;
using FellowOakDicom.IO.Buffer;
using MuniDicom.Core.Errors;

namespace MuniDicom.Core.Services;

/// <summary>Transfer syntax negotiation, transcoding and frame extraction.</summary>
public static class TranscodingService
{
    public const string Original = "*";
    public const string ExplicitVrLittleEndian = "1.2.840.10008.1.2.1";

    private static readonly HashSet<string> Uncompressed =
    [
        DicomTransferSyntax.ImplicitVRLittleEndian.UID.UID,
        DicomTransferSyntax.ExplicitVRLittleEndian.UID.UID,
        DicomTransferSyntax.ExplicitVRBigEndian.UID.UID,
        DicomTransferSyntax.DeflatedExplicitVRLittleEndian.UID.UID,
    ];

    public static bool IsOriginal(string requested, string source) =>
        requested == Original || string.Equals(requested, source, StringComparison.Ordinal);

    /// <summary>Throws 406 when the requested transfer syntax cannot be produced by this server.</summary>
    public static DicomTransferSyntax ResolveTarget(string requested)
    {
        DicomTransferSyntax? ts = null;
        try
        {
            ts = DicomTransferSyntax.Lookup(DicomUID.Parse(requested));
        }
        catch (Exception)
        {
            // handled below
        }

        if (ts is null || ts.UID.Name.StartsWith("Unknown", StringComparison.Ordinal))
        {
            throw DicomServiceException.NotAcceptable($"The requested transfer syntax '{requested}' is not supported.");
        }

        if (!Uncompressed.Contains(ts.UID.UID) && !MuniDicom.Core.Dicom.DicomRuntime.Transcoders.HasCodec(ts))
        {
            throw DicomServiceException.NotAcceptable($"The requested transfer syntax '{requested}' is not supported.");
        }

        return ts;
    }

    public static DicomFile Transcode(DicomFile file, DicomTransferSyntax target)
    {
        try
        {
            var transcoder = new DicomTranscoder(file.Dataset.InternalTransferSyntax, target);
            return transcoder.Transcode(file);
        }
        catch (Exception ex) when (ex is not DicomServiceException)
        {
            throw DicomServiceException.NotAcceptable($"The instance cannot be transcoded to transfer syntax '{target.UID.UID}'.");
        }
    }

    /// <summary>Returns the requested 1-based frames, transcoded when needed.</summary>
    public static List<IByteBuffer> GetFrames(DicomDataset dataset, IReadOnlyList<int> frames, string requestedTransferSyntax)
    {
        if (!dataset.Contains(DicomTag.PixelData))
        {
            throw DicomServiceException.FrameNotFound();
        }

        var source = dataset.InternalTransferSyntax;
        var pixel = DicomPixelData.Create(dataset);
        foreach (var frame in frames)
        {
            if (frame < 1 || frame > pixel.NumberOfFrames)
            {
                throw DicomServiceException.FrameNotFound();
            }
        }

        if (!IsOriginal(requestedTransferSyntax, source.UID.UID))
        {
            var target = ResolveTarget(requestedTransferSyntax);
            try
            {
                var transcoded = new DicomTranscoder(source, target).Transcode(dataset);
                pixel = DicomPixelData.Create(transcoded);
            }
            catch (Exception ex) when (ex is not DicomServiceException)
            {
                throw DicomServiceException.NotAcceptable($"The frames cannot be transcoded to transfer syntax '{requestedTransferSyntax}'.");
            }
        }

        return frames.Select(f => pixel.GetFrame(f - 1)).ToList();
    }

    /// <summary>Content-Type transfer-syntax parameter value for a response part.</summary>
    public static string ResponseTransferSyntax(string requested, string source) => requested == Original ? source : requested;
}
