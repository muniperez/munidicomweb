using FellowOakDicom;
using FellowOakDicom.Imaging;
using MuniDicom.Core.Errors;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;

namespace MuniDicom.Core.Services;

public enum RenderFormat
{
    Jpeg,
    Png,
    Gif,
}

/// <summary>Renders a frame to a consumer image format (WADO-RS rendered / thumbnail resources).</summary>
public static class RenderService
{
    public const int DefaultThumbnailSize = 200;

    public static string MediaType(RenderFormat format) => format switch
    {
        RenderFormat.Png => "image/png",
        RenderFormat.Gif => "image/gif",
        _ => "image/jpeg",
    };

    /// <summary>Renders the zero-based <paramref name="frameIndex"/> and writes the encoded image to <paramref name="output"/>.</summary>
    public static async Task RenderAsync(DicomDataset dataset, int frameIndex, RenderFormat format, int quality, (int Width, int Height)? viewport, Stream output, CancellationToken ct)
    {
        if (!dataset.Contains(DicomTag.PixelData))
        {
            throw DicomServiceException.NotFound("The specified instance does not contain pixel data and cannot be rendered.");
        }

        var frames = dataset.GetSingleValueOrDefault(DicomTag.NumberOfFrames, 1);
        if (frameIndex < 0 || frameIndex >= Math.Max(1, frames))
        {
            throw DicomServiceException.FrameNotFound();
        }

        Image image;
        try
        {
            var dicomImage = new DicomImage(dataset, frameIndex);
            using var rendered = dicomImage.RenderImage(frameIndex);
            image = rendered.AsSharpImage();
        }
        catch (Exception ex) when (ex is not DicomServiceException)
        {
            throw DicomServiceException.NotAcceptable("The requested frame cannot be rendered (unsupported transfer syntax or photometric interpretation).");
        }

        using (image)
        {
            if (viewport is { } vp && vp.Width > 0 && vp.Height > 0)
            {
                image.Mutate(x => x.Resize(new ResizeOptions { Size = new Size(vp.Width, vp.Height), Mode = ResizeMode.Max }));
            }

            IImageEncoder encoder = format switch
            {
                RenderFormat.Png => new PngEncoder(),
                RenderFormat.Gif => new GifEncoder(),
                _ => new JpegEncoder { Quality = Math.Clamp(quality, 1, 100) },
            };
            await image.SaveAsync(output, encoder, ct);
        }
    }
}
