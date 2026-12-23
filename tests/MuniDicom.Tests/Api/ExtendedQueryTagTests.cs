using System.Net;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using Microsoft.Health.Dicom.Client.Models;
using Microsoft.Health.Operations;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

public sealed class ExtendedQueryTagTests : IAsyncLifetime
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
    public async Task AddReindexQueryUpdateAndDelete()
    {
        const string partition = "tenant-eqt";
        var dog = TestDicom.Create(customize: d =>
        {
            d.Add(DicomTag.PatientSpeciesDescription, "Canine");
            d.Add(DicomTag.BodyPartExamined, "THORAX");
            d.Add(DicomTag.PatientWeight, "12.5");
        });
        var cat = TestDicom.Create(customize: d =>
        {
            d.Add(DicomTag.PatientSpeciesDescription, "Feline");
            d.Add(DicomTag.BodyPartExamined, "ABDOMEN");
            d.Add(DicomTag.PatientWeight, "4");
            d.NotValidated().AddOrUpdate(DicomTag.AcquisitionDate, "BADDATE");
        });
        using (await _client.StoreAsync([dog, cat], null, partition, Ct))
        {
        }

        var entries = new[]
        {
            new AddExtendedQueryTagEntry { Path = "PatientSpeciesDescription", Level = QueryTagLevel.Study },
            new AddExtendedQueryTagEntry { Path = "00180015", VR = "CS", Level = QueryTagLevel.Series },
            new AddExtendedQueryTagEntry { Path = "00101030", VR = "DS", Level = QueryTagLevel.Study },
            new AddExtendedQueryTagEntry { Path = "AcquisitionDate", VR = "DA", Level = QueryTagLevel.Instance },
        };
        using var added = await _client.AddExtendedQueryTagAsync(entries, Ct);
        Assert.Equal(HttpStatusCode.Accepted, added.StatusCode);
        var state = await Polling.WaitForOperationAsync(_client, (await added.GetValueAsync()).Id, Ct);
        Assert.Equal(OperationStatus.Succeeded, state.Status);
        Assert.Equal(DicomOperation.Reindex, state.Type);
        Assert.Equal(4, state.Resources!.Count);

        using (var list = await _client.GetExtendedQueryTagsAsync(10, 0, Ct))
        {
            var tags = await list.GetValueAsync();
            Assert.Equal(4, tags.Count);
            Assert.All(tags, t => Assert.Equal(ExtendedQueryTagStatus.Ready, t.Status));
            var species = Assert.Single(tags, t => t.Path == "00102201");
            Assert.Equal("LO", species.VR);
            Assert.Equal(QueryStatus.Enabled, species.QueryStatus);
            Assert.Equal(1, Assert.Single(tags, t => t.Path == "00080022").Errors.Count);
        }

        async Task<List<DicomDataset>> Query(Func<Task<DicomWebAsyncEnumerableResponse<DicomDataset>>> call)
        {
            using var response = await call();
            return await response.ToListAsync(Ct);
        }

        Assert.Equal(cat.Uid(DicomTag.StudyInstanceUID), Assert.Single(await Query(() => _client.QueryStudyAsync("PatientSpeciesDescription=feline", partition, Ct))).GetString(DicomTag.StudyInstanceUID));
        Assert.Single(await Query(() => _client.QueryStudyAsync("00102201=Can*", partition, Ct)));
        Assert.Single(await Query(() => _client.QueryStudyAsync("PatientWeight=12.5", partition, Ct)));
        var series = Assert.Single(await Query(() => _client.QuerySeriesAsync("BodyPartExamined=THORAX&includefield=BodyPartExamined", partition, Ct)));
        Assert.Equal("THORAX", series.GetString(DicomTag.BodyPartExamined));

        // New instances are indexed at store time.
        var horse = TestDicom.Create(customize: d => d.Add(DicomTag.PatientSpeciesDescription, "Equine"));
        using (await _client.StoreAsync(horse, null, partition, Ct))
        {
        }

        Assert.Single(await Query(() => _client.QueryStudyAsync("PatientSpeciesDescription=Equine", partition, Ct)));

        // Series-level extended tags cannot be used at study level.
        var wrongLevel = await Assert.ThrowsAsync<DicomWebException>(() => _client.QueryStudyAsync("BodyPartExamined=THORAX", partition, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, wrongLevel.StatusCode);

        using (var errors = await _client.GetExtendedQueryTagErrorsAsync("00080022", 10, 0, Ct))
        {
            var error = Assert.Single(await errors.GetValueAsync());
            Assert.Equal(cat.Uid(DicomTag.SOPInstanceUID), error.SopInstanceUid);
        }

        var http = _factory.CreateClient();
        using (var erroneous = await http.GetAsync($"/v2/partitions/{partition}/instances?AcquisitionDate=20240101", Ct))
        {
            Assert.Equal("00080022", erroneous.Headers.GetValues("erroneous-dicom-attributes").Single());
        }

        using (var disabled = await _client.UpdateExtendedQueryTagAsync("00102201", new UpdateExtendedQueryTagEntry { QueryStatus = QueryStatus.Disabled }, Ct))
        {
            Assert.Equal(QueryStatus.Disabled, (await disabled.GetValueAsync()).QueryStatus);
        }

        var disabledQuery = await Assert.ThrowsAsync<DicomWebException>(() => _client.QueryStudyAsync("PatientSpeciesDescription=Equine", partition, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, disabledQuery.StatusCode);

        using (var deleted = await _client.DeleteExtendedQueryTagAsync("PatientSpeciesDescription", Ct))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        var notFound = await Assert.ThrowsAsync<DicomWebException>(() => _client.GetExtendedQueryTagAsync("00102201", Ct));
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task InvalidEntries_AreRejected()
    {
        async Task<HttpStatusCode> Add(AddExtendedQueryTagEntry entry)
        {
            var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.AddExtendedQueryTagAsync([entry], Ct));
            return ex.StatusCode;
        }

        Assert.Equal(HttpStatusCode.BadRequest, await Add(new AddExtendedQueryTagEntry { Path = "PatientName", Level = QueryTagLevel.Study }));
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new AddExtendedQueryTagEntry { Path = "PixelData", Level = QueryTagLevel.Instance }));
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new AddExtendedQueryTagEntry { Path = "00191010", Level = QueryTagLevel.Instance, VR = "LO" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Add(new AddExtendedQueryTagEntry { Path = "ReferencedStudySequence", Level = QueryTagLevel.Study }));

        using (var ok = await _client.AddExtendedQueryTagAsync([new AddExtendedQueryTagEntry { Path = "00191010", VR = "LO", PrivateCreator = "MUNI", Level = QueryTagLevel.Instance }], Ct))
        {
            await Polling.WaitForOperationAsync(_client, (await ok.GetValueAsync()).Id, Ct);
        }

        Assert.Equal(HttpStatusCode.Conflict, await Add(new AddExtendedQueryTagEntry { Path = "00191010", VR = "LO", PrivateCreator = "MUNI", Level = QueryTagLevel.Instance }));
    }
}
