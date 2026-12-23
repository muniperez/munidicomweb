using System.Net;
using System.Text;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using Microsoft.Health.Dicom.Client.Models;
using Microsoft.Health.Operations;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

/// <summary>Bulk update, operations and change feed run against a dedicated host so sequence numbers are predictable.</summary>
public sealed class UpdateAndChangeFeedTests : IAsyncLifetime
{
    private readonly MuniDicomFactory _factory = new();
    private DicomWebClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _client = _factory.CreateDicomClient();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task BulkUpdate_RewritesInstances_KeepsOriginal_AndRecordsChangeFeed()
    {
        const string partition = "tenant-update";
        var study = TestDicom.NewUid();
        var a = TestDicom.Create(study, patientName: "Old^Name", patientId: "OLD-ID");
        var b = TestDicom.Create(study, patientName: "Old^Name", patientId: "OLD-ID");
        using (await _client.StoreAsync([a, b], null, partition, Ct))
        {
        }

        var change = new DicomDataset { { DicomTag.PatientName, "New^Name" }, { DicomTag.PatientID, "NEW-ID" }, { DicomTag.PatientSpeciesDescription, "Canine" } };
        using var started = await _client.UpdateStudyAsync([study], change, partition, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var reference = await started.GetValueAsync();
        Assert.EndsWith($"/v2/operations/{reference.Id:N}", reference.Href.ToString(), StringComparison.Ordinal);

        var state = await Polling.WaitForOperationAsync(_client, reference.Id, Ct);
        Assert.Equal(OperationStatus.Succeeded, state.Status);
        Assert.Equal(DicomOperation.Update, state.Type);
        var results = Assert.IsType<UpdateResults>(state.Results);
        Assert.Equal(1, results.StudyUpdated);
        Assert.Equal(2, results.InstanceUpdated);

        using var metadata = await _client.RetrieveStudyMetadataAsync(study, partitionName: partition, cancellationToken: Ct);
        Assert.All(await metadata.ToListAsync(Ct), d =>
        {
            Assert.Equal("New^Name", d.GetString(DicomTag.PatientName));
            Assert.Equal("Canine", d.GetString(DicomTag.PatientSpeciesDescription));
        });

        using var latest = await _client.RetrieveInstanceAsync(study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), partitionName: partition, cancellationToken: Ct);
        Assert.Equal("NEW-ID", (await latest.GetValueAsync()).Dataset.GetString(DicomTag.PatientID));

        using var original = await _client.RetrieveInstanceAsync(study, a.Uid(DicomTag.SeriesInstanceUID), a.Uid(DicomTag.SOPInstanceUID), partitionName: partition, requestOriginalVersion: true, cancellationToken: Ct);
        Assert.Equal("OLD-ID", (await original.GetValueAsync()).Dataset.GetString(DicomTag.PatientID));

        using var originalMetadata = await _client.RetrieveStudyMetadataAsync(study, partitionName: partition, requestOriginalVersion: true, cancellationToken: Ct);
        Assert.All(await originalMetadata.ToListAsync(Ct), d => Assert.Equal("OLD-ID", d.GetString(DicomTag.PatientID)));

        using (var byNewId = await _client.QueryStudyAsync("PatientID=NEW-ID", partition, Ct))
        {
            Assert.Single(await byNewId.ToListAsync(Ct));
        }

        using (var byOldId = await _client.QueryStudyAsync("PatientID=OLD-ID", partition, Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, byOldId.StatusCode);
        }

        using var feed = await _client.GetChangeFeed("?offset=0&limit=10&includeMetadata=true", Ct);
        var entries = await feed.ToListAsync(Ct);
        Assert.Equal(4, entries.Count);
        Assert.Equal([1L, 2, 3, 4], entries.Select(e => e.Sequence));
        Assert.Equal(2, entries.Count(e => e.Action == ChangeFeedAction.Create && e.State == ChangeFeedState.Replaced));
        var updates = entries.Where(e => e.Action == ChangeFeedAction.Update).ToList();
        Assert.Equal(2, updates.Count);
        Assert.All(updates, e =>
        {
            Assert.Equal(ChangeFeedState.Current, e.State);
            Assert.Equal(partition, e.PartitionName);
            Assert.Equal("New^Name", e.Metadata.GetString(DicomTag.PatientName));
        });
    }

    [Fact]
    public async Task BulkUpdate_RejectsUnsupportedAttributesAndMissingStudies()
    {
        using (await _client.StoreAsync(TestDicom.Create(), null, null, Ct))
        {
        }

        var notAllowed = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.UpdateStudyAsync([TestDicom.NewUid()], new DicomDataset { { DicomTag.Modality, "CT" } }, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.BadRequest, notAllowed.StatusCode);

        var uidChange = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.UpdateStudyAsync([TestDicom.NewUid()], new DicomDataset { { DicomTag.StudyInstanceUID, TestDicom.NewUid() } }, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.BadRequest, uidChange.StatusCode);

        using var started = await _client.UpdateStudyAsync([TestDicom.NewUid()], new DicomDataset { { DicomTag.PatientName, "X" } }, cancellationToken: Ct);
        var state = await Polling.WaitForOperationAsync(_client, (await started.GetValueAsync()).Id, Ct);
        Assert.Equal(OperationStatus.Failed, state.Status);
        var results = Assert.IsType<UpdateResults>(state.Results);
        Assert.Equal(1, results.StudyFailed);
        Assert.Single(results.Errors);

        var http = _factory.CreateClient();
        using var missing = await http.GetAsync($"/v2/operations/{Guid.NewGuid():N}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task ChangeFeed_ReportsDeletes_Latest_AndTimeWindow()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var file = TestDicom.Create();
        using (await _client.StoreAsync(file, null, "tenant-feed", Ct))
        {
        }

        using (await _client.DeleteStudyAsync(file.Uid(DicomTag.StudyInstanceUID), "tenant-feed", Ct))
        {
        }

        using var latest = await _client.GetChangeFeedLatest("", Ct);
        var entry = await latest.GetValueAsync();
        Assert.Equal(ChangeFeedAction.Delete, entry.Action);
        Assert.Equal(ChangeFeedState.Deleted, entry.State);
        Assert.Equal(file.Uid(DicomTag.SOPInstanceUID), entry.SopInstanceUid);

        var window = $"?startTime={Uri.EscapeDataString(before.ToString("o"))}&endTime={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(1).ToString("o"))}&includeMetadata=false";
        using var feed = await _client.GetChangeFeed(window, Ct);
        var entries = await feed.ToListAsync(Ct);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Null(e.Metadata));
        Assert.All(entries, e => Assert.Equal(ChangeFeedState.Deleted, e.State));

        using var skipped = await _client.GetChangeFeed(window + "&offset=1", Ct);
        Assert.Single(await skipped.ToListAsync(Ct));

        // v1 semantics: offset is the sequence number to start after.
        var v1 = _factory.CreateDicomClient("v1");
        using var v1Feed = await v1.GetChangeFeed($"?offset={entry.Sequence - 1}", Ct);
        Assert.Equal(entry.Sequence, Assert.Single(await v1Feed.ToListAsync(Ct)).Sequence);
    }

    [Fact]
    public async Task ChangeFeedLatest_WhenEmpty_Returns204()
    {
        var http = _factory.CreateClient();
        using var response = await http.GetAsync("/v2/changefeed/latest", Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var list = await http.GetAsync("/v2/changefeed", Ct);
        Assert.Equal("[]", await list.Content.ReadAsStringAsync(Ct));
        using var bad = await http.GetAsync("/v2/changefeed?limit=1000", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using var raw = await http.PostAsync("/v2/studies/$bulkUpdate", new StringContent("{\"studyInstanceUids\":[]}", Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, raw.StatusCode);
    }
}
