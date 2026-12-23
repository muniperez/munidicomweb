using FellowOakDicom;
using FellowOakDicom.Imaging;
using FellowOakDicom.IO.Buffer;

namespace MuniDicom.Tests.Infrastructure;

/// <summary>Generates DICOM instances with real (decodable) pixel data.</summary>
public static class TestDicom
{
    private static int _counter;

    public static string NewUid() => DicomUIDGenerator.GenerateDerivedFromUUID().UID;

    public static DicomFile Create(
        string? studyUid = null,
        string? seriesUid = null,
        string? sopUid = null,
        string patientName = "Doe^John",
        string patientId = "PID-1",
        string modality = "DX",
        string studyDate = "20240115",
        string? accession = null,
        string? studyDescription = "Thorax",
        int frames = 1,
        int rows = 64,
        int columns = 64,
        Action<DicomDataset>? customize = null)
    {
        var dataset = new DicomDataset(DicomTransferSyntax.ExplicitVRLittleEndian)
        {
            { DicomTag.SpecificCharacterSet, "ISO_IR 192" },
            { DicomTag.SOPClassUID, frames > 1 ? DicomUID.MultiFrameGrayscaleByteSecondaryCaptureImageStorage : DicomUID.SecondaryCaptureImageStorage },
            { DicomTag.SOPInstanceUID, sopUid ?? NewUid() },
            { DicomTag.StudyInstanceUID, studyUid ?? NewUid() },
            { DicomTag.SeriesInstanceUID, seriesUid ?? NewUid() },
            { DicomTag.PatientName, patientName },
            { DicomTag.PatientID, patientId },
            { DicomTag.PatientBirthDate, "20180301" },
            { DicomTag.PatientSex, "M" },
            { DicomTag.StudyDate, studyDate },
            { DicomTag.StudyTime, "101500" },
            { DicomTag.AccessionNumber, accession ?? $"ACC{Interlocked.Increment(ref _counter):D5}" },
            { DicomTag.ReferringPhysicianName, "House^Gregory" },
            { DicomTag.Modality, modality },
            { DicomTag.ManufacturerModelName, "MuniScanner 3000" },
            { DicomTag.SeriesNumber, "1" },
            { DicomTag.InstanceNumber, "1" },
            { DicomTag.PhotometricInterpretation, PhotometricInterpretation.Monochrome2.Value },
            { DicomTag.Rows, (ushort)rows },
            { DicomTag.Columns, (ushort)columns },
            { DicomTag.BitsAllocated, (ushort)8 },
            { DicomTag.BitsStored, (ushort)8 },
            { DicomTag.HighBit, (ushort)7 },
            { DicomTag.PixelRepresentation, (ushort)0 },
            { DicomTag.SamplesPerPixel, (ushort)1 },
        };
        if (studyDescription is not null)
        {
            dataset.Add(DicomTag.StudyDescription, studyDescription);
        }

        if (frames > 1)
        {
            dataset.Add(DicomTag.NumberOfFrames, frames.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var pixelData = DicomPixelData.Create(dataset, true);
        for (var f = 0; f < frames; f++)
        {
            var bytes = new byte[rows * columns];
            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < columns; x++)
                {
                    bytes[(y * columns) + x] = (byte)((x * 4 + y * 2 + f * 40) % 256);
                }
            }

            pixelData.AddFrame(new MemoryByteBuffer(bytes));
        }

        customize?.Invoke(dataset);
        return new DicomFile(dataset);
    }

    public static MemoryStream ToStream(DicomFile file)
    {
        var stream = new MemoryStream();
        file.Save(stream);
        stream.Position = 0;
        return stream;
    }

    public static string Uid(this DicomFile file, DicomTag tag) => file.Dataset.GetString(tag);
}
