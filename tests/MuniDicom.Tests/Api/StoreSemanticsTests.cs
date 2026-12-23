using System.Net;
using System.Net.Http.Headers;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

/// <summary>STOW-RS status codes and failure/warning reasons match Azure Health Data Services semantics.</summary>
public sealed class StoreSemanticsTests(MuniDicomFactory factory) : IClassFixture<MuniDicomFactory>
{
    private readonly DicomWebClient _client = factory.CreateDicomClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DuplicateInstance_AllFailed_Returns409With45070()
    {
        var partition = $"stow-{Guid.NewGuid():N}";
        var file = TestDicom.Create();
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.StoreAsync(file, null, partition, Ct));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        var failed = Assert.Single(ex.ResponseDataset.GetSequence(DicomTag.FailedSOPSequence).Items);
        Assert.Equal((ushort)45070, failed.GetSingleValue<ushort>(DicomTag.FailureReason));
        Assert.Equal(file.Uid(DicomTag.SOPInstanceUID), failed.GetString(DicomTag.ReferencedSOPInstanceUID));
    }

    [Fact]
    public async Task PartialFailure_Returns202WithBothSequences()
    {
        var partition = $"stow-{Guid.NewGuid():N}";
        var existing = TestDicom.Create();
        using (await _client.StoreAsync(existing, null, partition, Ct))
        {
        }

        using var response = await _client.StoreAsync([existing, TestDicom.Create()], null, partition, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var dataset = await response.GetValueAsync();
        Assert.Single(dataset.GetSequence(DicomTag.FailedSOPSequence).Items);
        Assert.Single(dataset.GetSequence(DicomTag.ReferencedSOPSequence).Items);
    }

    [Fact]
    public async Task StudyUidMismatch_Returns409With43265()
    {
        var file = TestDicom.Create();
        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.StoreAsync(file, TestDicom.NewUid(), $"stow-{Guid.NewGuid():N}", Ct));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        Assert.Equal((ushort)43265, ex.ResponseDataset.GetSequence(DicomTag.FailedSOPSequence).Items[0].GetSingleValue<ushort>(DicomTag.FailureReason));
    }

    [Fact]
    public async Task InvalidRequiredUid_Fails43264WithFailedAttributes()
    {
        var file = TestDicom.Create(customize: ds => ds.NotValidated().AddOrUpdate(DicomTag.SeriesInstanceUID, "not-a-uid!"));
        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.StoreAsync(file, null, $"stow-{Guid.NewGuid():N}", Ct));
        Assert.Equal(HttpStatusCode.Conflict, ex.StatusCode);
        var item = ex.ResponseDataset.GetSequence(DicomTag.FailedSOPSequence).Items[0];
        Assert.Equal((ushort)43264, item.GetSingleValue<ushort>(DicomTag.FailureReason));
        Assert.Contains("(0020,000e)", item.GetSequence(DicomTag.FailedAttributesSequence).Items[0].GetString(DicomTag.ErrorComment), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidSearchableAttribute_StoresWithWarning202()
    {
        var file = TestDicom.Create(customize: ds => ds.NotValidated().AddOrUpdate(DicomTag.StudyDate, "NotADate"));
        using var response = await _client.StoreAsync(file, null, $"stow-{Guid.NewGuid():N}", Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var item = (await response.GetValueAsync()).GetSequence(DicomTag.ReferencedSOPSequence).Items[0];
        Assert.Equal((ushort)1, item.GetSingleValue<ushort>(DicomTag.WarningReason));
        Assert.Contains("NotADate", item.GetSequence(DicomTag.FailedAttributesSequence).Items[0].GetString(DicomTag.ErrorComment), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GarbagePart_IsReportedAsFailure()
    {
        var http = factory.CreateClient();
        using var content = new MultipartContent("related");
        content.Headers.ContentType!.Parameters.Add(new NameValueHeaderValue("type", "\"application/dicom\""));
        var garbage = new ByteArrayContent("this is not dicom"u8.ToArray());
        garbage.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        content.Add(garbage);
        var good = new StreamContent(TestDicom.ToStream(TestDicom.Create()));
        good.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        content.Add(good);

        using var response = await http.PostAsync($"/v2/partitions/stow-{Guid.NewGuid():N}/studies", content, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task UnsupportedContentTypeAndAccept_AreRejected()
    {
        var http = factory.CreateClient();
        using var json = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        using var badType = await http.PostAsync("/v2/studies", json, Ct);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, badType.StatusCode);
        Assert.Equal("application/problem+json", badType.Content.Headers.ContentType!.MediaType);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v2/studies") { Content = new StreamContent(TestDicom.ToStream(TestDicom.Create())) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        request.Headers.Accept.ParseAdd("application/xml");
        using var badAccept = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.NotAcceptable, badAccept.StatusCode);

        using var empty = new MultipartContent("related");
        empty.Headers.ContentType!.Parameters.Add(new NameValueHeaderValue("type", "\"application/dicom\""));
        using var noParts = await http.PostAsync("/v2/studies", empty, Ct);
        Assert.Equal(HttpStatusCode.NoContent, noParts.StatusCode);
    }

    [Fact]
    public async Task Upsert_ReplacesExistingInstance()
    {
        var partition = $"stow-{Guid.NewGuid():N}";
        var file = TestDicom.Create(patientName: "Before^Upsert");
        using (await _client.StoreAsync(file, null, partition, Ct))
        {
        }

        file.Dataset.AddOrUpdate(DicomTag.PatientName, "After^Upsert");
        var http = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/v2/partitions/{partition}/studies") { Content = new StreamContent(TestDicom.ToStream(file)) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dicom");
        using var response = await http.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var metadata = await _client.RetrieveInstanceMetadataAsync(
            file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct);
        Assert.Equal("After^Upsert", (await metadata.ToListAsync(Ct))[0].GetString(DicomTag.PatientName));
        using var studies = await _client.QueryStudyAsync("PatientName=After^Upsert", partition, Ct);
        Assert.Single(await studies.ToListAsync(Ct));
    }

    [Fact]
    public async Task PreambleIsSanitized()
    {
        var partition = $"stow-{Guid.NewGuid():N}";
        var file = TestDicom.Create();
        var bytes = TestDicom.ToStream(file).ToArray();
        Array.Fill(bytes, (byte)0x41, 0, 128);
        using (await _client.StoreAsync(new MemoryStream(bytes), null, partition, Ct))
        {
        }

        using var response = await _client.RetrieveInstanceStreamAsync(
            file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct);
        await using var stream = await response.GetValueAsync();
        var buffer = new byte[132];
        stream.ReadExactly(buffer);
        Assert.All(buffer[..128], b => Assert.Equal(0, b));
        Assert.Equal("DICM"u8.ToArray(), buffer[128..]);
    }

    [Theory]
    [InlineData("/v2/partitions/bad%20name/studies")]
    [InlineData("/v2/partitions/..%2F..%2Fetc/studies")]
    [InlineData("/v2/studies/1.2.3.abc/series")]
    public async Task InvalidIdentifiers_Return400(string path)
    {
        var http = factory.CreateClient();
        using var response = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
