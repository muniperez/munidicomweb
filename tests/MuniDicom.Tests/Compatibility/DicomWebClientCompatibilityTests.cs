using System.Net;
using System.Net.Http.Headers;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using MuniDicom.Tests.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;

namespace MuniDicom.Tests.Compatibility;

/// <summary>
/// Drop-in compatibility with Microsoft.Health.Dicom.Client (v2, data partitions) for every call VetCore Imaging makes.
/// </summary>
public sealed class DicomWebClientCompatibilityTests(MuniDicomFactory factory) : IClassFixture<MuniDicomFactory>
{
    private readonly DicomWebClient _client = factory.CreateDicomClient("v2");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewPartition(string prefix = "tenant") => $"{prefix}-{Guid.NewGuid():N}";

    [Fact]
    public async Task StoreAsync_DicomFile_WithPartition_ReturnsReferencedSopSequence()
    {
        var partition = NewPartition();
        var file = TestDicom.Create();

        using var response = await _client.StoreAsync(file, null, partition, Ct);
        var dataset = await response.GetValueAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(dataset.Contains(DicomTag.FailedSOPSequence));
        var item = Assert.Single(dataset.GetSequence(DicomTag.ReferencedSOPSequence).Items);
        Assert.Equal(file.Uid(DicomTag.SOPInstanceUID), item.GetString(DicomTag.ReferencedSOPInstanceUID));
        Assert.Equal(file.Uid(DicomTag.SOPClassUID), item.GetString(DicomTag.ReferencedSOPClassUID));
        Assert.Equal(
            $"http://localhost/v2/partitions/{partition}/studies/{file.Uid(DicomTag.StudyInstanceUID)}/series/{file.Uid(DicomTag.SeriesInstanceUID)}/instances/{file.Uid(DicomTag.SOPInstanceUID)}",
            item.GetString(DicomTag.RetrieveURL));
        Assert.False(dataset.Contains(DicomTag.RetrieveURL));
    }

    [Fact]
    public async Task StoreAsync_Stream_WithStudyInRoute_ReturnsStudyRetrieveUrl()
    {
        var partition = NewPartition("doctor");
        var file = TestDicom.Create();
        await using var stream = TestDicom.ToStream(file);

        using var response = await _client.StoreAsync(stream, file.Uid(DicomTag.StudyInstanceUID), partition, Ct);
        var dataset = await response.GetValueAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"http://localhost/v2/partitions/{partition}/studies/{file.Uid(DicomTag.StudyInstanceUID)}", dataset.GetString(DicomTag.RetrieveURL));
    }

    [Fact]
    public async Task StoreAsync_StreamWithoutStudy_And_HttpContentOverload_Succeed()
    {
        var partition = NewPartition();
        await using var stream = TestDicom.ToStream(TestDicom.Create());
        using (var response = await _client.StoreAsync(stream, null, partition, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // VetCore builds its own multipart/related content for the HttpContent overload.
        using var content = new MultipartContent("related");
        content.Headers.ContentType!.Parameters.Add(new NameValueHeaderValue("type", "\"application/dicom\""));
        foreach (var file in new[] { TestDicom.Create(), TestDicom.Create() })
        {
            var part = new StreamContent(TestDicom.ToStream(file));
            part.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
            content.Add(part);
        }

        using var multi = await _client.StoreAsync(content, partition, Ct);
        var dataset = await multi.GetValueAsync();
        Assert.Equal(2, dataset.GetSequence(DicomTag.ReferencedSOPSequence).Items.Count);
    }

    [Fact]
    public async Task WritingToNewPartition_CreatesIt()
    {
        var partition = NewPartition();
        using (await _client.StoreAsync(TestDicom.Create(), null, partition, Ct))
        {
        }

        using var response = await _client.GetPartitionsAsync(Ct);
        var partitions = (await response.GetValueAsync()).ToList();
        Assert.Contains(partitions, p => p.Name == partition);
        Assert.Contains(partitions, p => p.Name == "Microsoft.Default" && p.Key == 1);
    }

    [Fact]
    public async Task RetrieveStudySeriesAndInstance_ReturnOriginalFiles()
    {
        var partition = NewPartition();
        var study = TestDicom.NewUid();
        var series = TestDicom.NewUid();
        var a = TestDicom.Create(study, series);
        var b = TestDicom.Create(study, series);
        var c = TestDicom.Create(study);
        using (await _client.StoreAsync([a, b, c], null, partition, Ct))
        {
        }

        using var studyResponse = await _client.RetrieveStudyAsync(study, partitionName: partition, cancellationToken: Ct);
        var studyFiles = await studyResponse.ToListAsync(Ct);
        Assert.Equal(3, studyFiles.Count);

        using var seriesResponse = await _client.RetrieveSeriesAsync(study, series, partitionName: partition, cancellationToken: Ct);
        var seriesFiles = await seriesResponse.ToListAsync(Ct);
        Assert.Equal(2, seriesFiles.Count);
        Assert.All(seriesFiles, f => Assert.Equal(series, f.Dataset.GetString(DicomTag.SeriesInstanceUID)));

        using var instanceResponse = await _client.RetrieveInstanceAsync(study, series, a.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct);
        var instance = await instanceResponse.GetValueAsync();
        Assert.Equal(a.Uid(DicomTag.SOPInstanceUID), instance.Dataset.GetString(DicomTag.SOPInstanceUID));
        Assert.True(instance.Dataset.Contains(DicomTag.PixelData));
        Assert.Equal(DicomTransferSyntax.ExplicitVRLittleEndian, instance.FileMetaInfo.TransferSyntax);
    }

    [Fact]
    public async Task RetrieveMetadata_ForStudyAndInstance_OmitsBulkData()
    {
        var partition = NewPartition();
        var study = TestDicom.NewUid();
        var a = TestDicom.Create(study, patientName: "Garfield^Cat");
        var b = TestDicom.Create(study, patientName: "Garfield^Cat");
        using (await _client.StoreAsync([a, b], null, partition, Ct))
        {
        }

        using var studyMetadata = await _client.RetrieveStudyMetadataAsync(study, partitionName: partition, cancellationToken: Ct);
        var datasets = await studyMetadata.ToListAsync(Ct);
        Assert.Equal(2, datasets.Count);
        Assert.All(datasets, d =>
        {
            Assert.Equal("Garfield^Cat", d.GetString(DicomTag.PatientName));
            Assert.False(d.Contains(DicomTag.PixelData));
        });
        Assert.NotNull(studyMetadata.ResponseHeaders.ETag);

        using var instanceMetadata = await _client.RetrieveInstanceMetadataAsync(
            study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct);
        var single = Assert.Single(await instanceMetadata.ToListAsync(Ct));
        Assert.Equal(a.Uid(DicomTag.SOPInstanceUID), single.GetString(DicomTag.SOPInstanceUID));
        Assert.Equal((ushort)64, single.GetSingleValue<ushort>(DicomTag.Rows));

        // ETag cache validation -> 304 is surfaced as success with no datasets.
        var etag = instanceMetadata.ResponseHeaders.ETag!.ToString();
        using var notModified = await _client.RetrieveInstanceMetadataAsync(
            study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), etag, partition, cancellationToken: Ct);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);
    }

    [Fact]
    public async Task QueryStudyAsync_WithOffsetLimitAndIncludeField()
    {
        var partition = NewPartition();
        for (var i = 0; i < 3; i++)
        {
            using (await _client.StoreAsync(TestDicom.Create(patientName: "Paged^Patient", patientId: "PAGED"), null, partition, Ct))
            {
            }
        }

        using var page1 = await _client.QueryStudyAsync("PatientID=PAGED&offset=0&limit=2&includefield=StudyTime&includefield=00100040", partition, Ct);
        var first = await page1.ToListAsync(Ct);
        Assert.Equal(2, first.Count);
        Assert.All(first, d =>
        {
            Assert.Equal("PAGED", d.GetString(DicomTag.PatientID));
            Assert.Equal("101500", d.GetString(DicomTag.StudyTime));
            Assert.Equal("M", d.GetString(DicomTag.PatientSex));
            Assert.True(d.Contains(DicomTag.StudyInstanceUID));
        });

        using var page2 = await _client.QueryStudyAsync("PatientID=PAGED&offset=2&limit=2", partition, Ct);
        Assert.Single(await page2.ToListAsync(Ct));

        using var empty = await _client.QueryStudyAsync("PatientID=PAGED&offset=10", partition, Ct);
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
        Assert.Empty(await empty.ToListAsync(Ct));
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    public async Task RetrieveRenderedInstanceAsync_ReturnsDecodableImage(string mediaType)
    {
        var partition = NewPartition();
        var file = TestDicom.Create(rows: 48, columns: 80);
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        using var response = await _client.RetrieveRenderedInstanceAsync(
            file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID), 75, mediaType, partition, Ct);
        Assert.Equal(mediaType, response.ContentHeaders.ContentType!.MediaType);
        await using var stream = await response.GetValueAsync();
        var format = await Image.DetectFormatAsync(stream, Ct);
        Assert.Equal(mediaType == "image/png" ? PngFormat.Instance : JpegFormat.Instance, format);
        stream.Position = 0;
        using var image = await Image.LoadAsync(stream, Ct);
        Assert.Equal(80, image.Width);
        Assert.Equal(48, image.Height);
    }

    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    public async Task RetrieveRenderedFrameAsync_RendersRequestedFrameOfMultiFrameInstance(string mediaType)
    {
        var partition = NewPartition();
        var file = TestDicom.Create(frames: 3);
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        var (study, series, sop) = (file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID));
        using var frame2 = await _client.RetrieveRenderedFrameAsync(study, series, sop, 2, 90, mediaType, partition, Ct);
        await using var stream2 = await frame2.GetValueAsync();
        using var image2 = await Image.LoadAsync(stream2, Ct);
        Assert.Equal(64, image2.Width);

        var missing = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveRenderedFrameAsync(study, series, sop, 9, 90, mediaType, partition, Ct));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task RetrieveFrames_ReturnsRawFramePixels()
    {
        var partition = NewPartition();
        var file = TestDicom.Create(frames: 3, rows: 16, columns: 16);
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        var (study, series, sop) = (file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID));
        using var frames = await _client.RetrieveFramesAsync(study, series, sop, [1, 3], partitionName: partition, cancellationToken: Ct);
        var streams = await frames.ToListAsync(Ct);
        Assert.Equal(2, streams.Count);
        var expected = FellowOakDicom.Imaging.DicomPixelData.Create(file.Dataset).GetFrame(2).Data;
        var actual = ((MemoryStream)streams[1]).ToArray();
        Assert.Equal(expected, actual);

        using var single = await _client.RetrieveSingleFrameAsync(study, series, sop, 2, partition, Ct);
        await using var singleStream = await single.GetValueAsync();
        Assert.Equal(256, singleStream.Length);
    }

    [Fact]
    public async Task RetrieveInstance_TranscodesToRequestedTransferSyntax()
    {
        var partition = NewPartition();
        var file = TestDicom.Create();
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        var (study, series, sop) = (file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID));
        using var implicitVr = await _client.RetrieveInstanceAsync(study, series, sop, DicomTransferSyntax.ImplicitVRLittleEndian.UID.UID, partition, cancellationToken: Ct);
        Assert.Equal(DicomTransferSyntax.ImplicitVRLittleEndian, (await implicitVr.GetValueAsync()).FileMetaInfo.TransferSyntax);

        if (MuniDicom.Core.Dicom.DicomRuntime.NativeCodecsEnabled)
        {
            using var jpeg = await _client.RetrieveInstanceAsync(study, series, sop, DicomTransferSyntax.JPEGProcess1.UID.UID, partition, cancellationToken: Ct);
            Assert.Equal(DicomTransferSyntax.JPEGProcess1, (await jpeg.GetValueAsync()).FileMetaInfo.TransferSyntax);
        }

        var unsupported = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.RetrieveInstanceAsync(study, series, sop, "1.2.3.4.5.6.7", partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotAcceptable, unsupported.StatusCode);
    }

    [Fact]
    public async Task DeleteInstanceAndStudy_RemovesResources()
    {
        var partition = NewPartition();
        var study = TestDicom.NewUid();
        var a = TestDicom.Create(study);
        var b = TestDicom.Create(study);
        using (await _client.StoreAsync([a, b], null, partition, Ct))
        {
        }

        using (var deleted = await _client.DeleteInstanceAsync(study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), partition, Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var gone = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.RetrieveInstanceAsync(study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        using (var remaining = await _client.RetrieveStudyAsync(study, partitionName: partition, cancellationToken: Ct))
        {
            Assert.Single(await remaining.ToListAsync(Ct));
        }

        using (var deletedStudy = await _client.DeleteStudyAsync(study, partition, Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, deletedStudy.StatusCode);
        }

        var studyGone = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveStudyAsync(study, partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, studyGone.StatusCode);

        var deleteAgain = await Assert.ThrowsAsync<DicomWebException>(() => _client.DeleteStudyAsync(study, partition, Ct));
        Assert.Equal(HttpStatusCode.NotFound, deleteAgain.StatusCode);

        using var query = await _client.QueryStudyAsync($"StudyInstanceUID={study}", partition, Ct);
        Assert.Equal(HttpStatusCode.NoContent, query.StatusCode);
    }

    [Fact]
    public async Task MissingStudy_Returns404()
    {
        var partition = NewPartition();
        using (await _client.StoreAsync(TestDicom.Create(), null, partition, Ct))
        {
        }

        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveStudyAsync(TestDicom.NewUid(), partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);

        var metadata = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveStudyMetadataAsync(TestDicom.NewUid(), partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, metadata.StatusCode);
    }

    [Fact]
    public async Task MissingPartition_OnReads_Returns404()
    {
        var partition = NewPartition("never-written");
        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveStudyAsync(TestDicom.NewUid(), partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);

        var rendered = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.RetrieveRenderedInstanceAsync(TestDicom.NewUid(), TestDicom.NewUid(), TestDicom.NewUid(), 100, "image/jpeg", partition, Ct));
        Assert.Equal(HttpStatusCode.NotFound, rendered.StatusCode);

        var delete = await Assert.ThrowsAsync<DicomWebException>(() => _client.DeleteStudyAsync(TestDicom.NewUid(), partition, Ct));
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);

        using var query = await _client.QueryStudyAsync("PatientID=x", partition, Ct);
        Assert.Equal(HttpStatusCode.NoContent, query.StatusCode);
    }

    [Fact]
    public async Task PartitionsAreIsolated()
    {
        var p1 = NewPartition();
        var p2 = NewPartition();
        var file = TestDicom.Create();
        using (await _client.StoreAsync(file, null, p1, Ct))
        {
        }

        var ex = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.RetrieveStudyAsync(file.Uid(DicomTag.StudyInstanceUID), partitionName: p2, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);

        // The same instance can be stored independently in another partition.
        using var response = await _client.StoreAsync(file, null, p2, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task DefaultPartition_IsUsedWithoutPartitionSegment()
    {
        var file = TestDicom.Create();
        using (await _client.StoreAsync(file, null, null, Ct))
        {
        }

        using var response = await _client.RetrieveInstanceAsync(
            file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID), partitionName: "Microsoft.Default", cancellationToken: Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("v1")]
    [InlineData("v1.0-prerelease")]
    public async Task OtherApiVersions_AreSupported(string version)
    {
        var client = factory.CreateDicomClient(version);
        var partition = NewPartition();
        var file = TestDicom.Create();
        using (var store = await client.StoreAsync(file, null, partition, Ct))
        {
            Assert.Contains($"/{version}/partitions/{partition}/", (await store.GetValueAsync()).GetSequence(DicomTag.ReferencedSOPSequence).Items[0].GetString(DicomTag.RetrieveURL));
        }

        using var query = await client.QueryStudyAsync($"StudyInstanceUID={file.Uid(DicomTag.StudyInstanceUID)}", partition, Ct);
        Assert.Single(await query.ToListAsync(Ct));
    }

    [Fact]
    public async Task UnversionedRootPaths_AreSupported()
    {
        var http = factory.CreateClient();
        var file = TestDicom.Create();
        using var content = new StreamContent(TestDicom.ToStream(file));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        using var store = await http.PostAsync("/partitions/unversioned/studies", content, Ct);
        Assert.Equal(HttpStatusCode.OK, store.StatusCode);
        Assert.Contains("http://localhost/partitions/unversioned/studies/", await store.Content.ReadAsStringAsync(Ct));

        using var query = await http.GetAsync($"/partitions/unversioned/instances?SOPInstanceUID={file.Uid(DicomTag.SOPInstanceUID)}", Ct);
        Assert.Equal(HttpStatusCode.OK, query.StatusCode);
        Assert.Equal("application/dicom+json", query.Content.Headers.ContentType!.MediaType);
    }
}
