using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.Imaging.Codec;
using FellowOakDicom.Imaging.NativeCodec;

namespace MuniDicom.Core.Dicom;

/// <summary>
/// One-time, process-wide fo-dicom initialisation. fo-dicom keeps static state, so it is configured with its own
/// service provider (never disposed) instead of the host container; this keeps multiple hosts in one process safe.
/// </summary>
public static class DicomRuntime
{
    private static readonly Lock Gate = new();
    private static bool _initialized;

    public static bool NativeCodecsEnabled { get; private set; }

    /// <summary>Transcoder manager with the same codec set registered in fo-dicom (used for capability checks).</summary>
    public static ITranscoderManager Transcoders { get; private set; } = new DefaultTranscoderManager();

    public static void EnsureInitialized(bool enableNativeCodecs = true)
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            var useNative = enableNativeCodecs && NativeCodecsAvailable();
            new DicomSetupBuilder()
                .RegisterServices(s =>
                {
                    var builder = s.AddFellowOakDicom().AddImageManager<ImageSharpImageManager>();
                    if (useNative)
                    {
                        builder.AddTranscoderManager<NativeTranscoderManager>();
                    }
                })
                .SkipValidation()
                .Build();

            NativeCodecsEnabled = useNative;
            Transcoders = useNative ? new NativeTranscoderManager() : new DefaultTranscoderManager();
            _initialized = true;
        }
    }

    private static bool NativeCodecsAvailable()
    {
        try
        {
            var manager = new NativeTranscoderManager();
            return manager.HasCodec(DicomTransferSyntax.JPEGProcess1);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
