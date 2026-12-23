using System.Net;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

/// <summary>UPS-RS push/pull lifecycle through the real client.</summary>
public sealed class WorkitemTests(MuniDicomFactory factory) : IClassFixture<MuniDicomFactory>
{
    private readonly DicomWebClient _client = factory.CreateDicomClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DicomDataset NewWorkitem(string patientName, string accession) => new DicomDataset
    {
        { DicomTag.PatientName, patientName },
        { DicomTag.PatientID, "UPS-" + accession },
        { DicomTag.ProcedureStepLabel, "Radiograph" },
        { DicomTag.ScheduledProcedureStepStartDateTime, "20250102093000" },
        { DicomTag.ProcedureStepState, "SCHEDULED" },
        new DicomSequence(DicomTag.ReferencedRequestSequence, new DicomDataset
        {
            { DicomTag.AccessionNumber, accession },
            { DicomTag.RequestedProcedureID, "RP-" + accession },
        }),
        new DicomSequence(DicomTag.ScheduledStationNameCodeSequence, new DicomDataset
        {
            { DicomTag.CodeValue, "XRAY1" },
            { DicomTag.CodingSchemeDesignator, "99MUNI" },
            { DicomTag.CodeMeaning, "X-Ray room 1" },
        }),
    };

    [Fact]
    public async Task FullLifecycle()
    {
        const string partition = "tenant-ups";
        var uid = TestDicom.NewUid();
        using (var created = await _client.AddWorkitemAsync([NewWorkitem("Rex^Dog", "W1")], uid, partition, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.EndsWith($"/v2/partitions/{partition}/workitems/{uid}", created.ResponseHeaders.Location!.ToString(), StringComparison.Ordinal);
        }

        var duplicate = await Assert.ThrowsAsync<DicomWebException>(() => _client.AddWorkitemAsync([NewWorkitem("Rex^Dog", "W1")], uid, partition, Ct));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using (var retrieved = await _client.RetrieveWorkitemAsync(uid, partition, Ct))
        {
            var dataset = await retrieved.GetValueAsync();
            Assert.Equal("SCHEDULED", dataset.GetString(DicomTag.ProcedureStepState));
            Assert.Equal(uid, dataset.GetString(DicomTag.SOPInstanceUID));
        }

        async Task<List<DicomDataset>> Search(string query)
        {
            using var response = await _client.QueryWorkitemAsync(query, partition, Ct);
            return await response.ToListAsync(Ct);
        }

        Assert.Single(await Search("PatientName=rex*"));
        Assert.Single(await Search("0040A370.00080050=W1"));
        Assert.Single(await Search("ScheduledStationNameCodeSequence.CodeValue=XRAY1"));
        Assert.Single(await Search("ScheduledProcedureStepStartDateTime=20250101-20250102"));
        Assert.Single(await Search("ProcedureStepState=SCHEDULED&PatientName=rex&fuzzymatching=true"));
        Assert.Empty(await Search("PatientName=nobody"));

        using (await _client.UpdateWorkitemAsync([new DicomDataset { { DicomTag.ProcedureStepLabel, "Radiograph - updated" } }], uid, null, partition, Ct))
        {
        }

        var transaction = TestDicom.NewUid();
        using (await _client.ChangeWorkitemStateAsync([new DicomDataset { { DicomTag.TransactionUID, transaction }, { DicomTag.ProcedureStepState, "IN PROGRESS" } }], uid, partition, Ct))
        {
        }

        var noTransaction = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.UpdateWorkitemAsync([new DicomDataset { { DicomTag.ProcedureStepLabel, "x" } }], uid, null, partition, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, noTransaction.StatusCode);

        using (await _client.UpdateWorkitemAsync([new DicomDataset { { DicomTag.ProcedureStepLabel, "In progress label" } }], uid, transaction, partition, Ct))
        {
        }

        var cancelInProgress = await Assert.ThrowsAsync<DicomWebException>(() => _client.CancelWorkitemAsync([new DicomDataset()], uid, partition, Ct));
        Assert.Equal(HttpStatusCode.Conflict, cancelInProgress.StatusCode);

        var wrongTransaction = await Assert.ThrowsAsync<DicomWebException>(() =>
            _client.ChangeWorkitemStateAsync([new DicomDataset { { DicomTag.TransactionUID, TestDicom.NewUid() }, { DicomTag.ProcedureStepState, "COMPLETED" } }], uid, partition, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, wrongTransaction.StatusCode);

        using (await _client.ChangeWorkitemStateAsync([new DicomDataset { { DicomTag.TransactionUID, transaction }, { DicomTag.ProcedureStepState, "COMPLETED" } }], uid, partition, Ct))
        {
        }

        using (var final = await _client.RetrieveWorkitemAsync(uid, partition, Ct))
        {
            var dataset = await final.GetValueAsync();
            Assert.Equal("COMPLETED", dataset.GetString(DicomTag.ProcedureStepState));
            Assert.Equal("In progress label", dataset.GetString(DicomTag.ProcedureStepLabel));
            Assert.False(dataset.Contains(DicomTag.TransactionUID));
        }
    }

    [Fact]
    public async Task CancelScheduledWorkitem()
    {
        var uid = TestDicom.NewUid();
        using (await _client.AddWorkitemAsync([NewWorkitem("Tom^Cat", "W2")], uid, cancellationToken: Ct))
        {
        }

        using (var cancel = await _client.CancelWorkitemAsync([new DicomDataset { { DicomTag.ReasonForCancellation, "Owner cancelled" } }], uid, cancellationToken: Ct))
        {
            Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
        }

        using (var again = await _client.CancelWorkitemAsync([new DicomDataset()], uid, cancellationToken: Ct))
        {
            Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
            Assert.NotEmpty(again.ResponseHeaders.Warning);
        }

        using var retrieved = await _client.RetrieveWorkitemAsync(uid, cancellationToken: Ct);
        var dataset = await retrieved.GetValueAsync();
        Assert.Equal("CANCELED", dataset.GetString(DicomTag.ProcedureStepState));
        Assert.Equal("Owner cancelled", dataset.GetString(DicomTag.ReasonForCancellation));

        var missing = await Assert.ThrowsAsync<DicomWebException>(() => _client.RetrieveWorkitemAsync(TestDicom.NewUid(), cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task CreateWithoutUidInUrl_UsesSopInstanceUid_AndRejectsInvalidState()
    {
        var http = factory.CreateClient();
        var uid = TestDicom.NewUid();
        var body = MuniDicom.Core.Dicom.DicomJson.Serialize(new DicomDataset { { DicomTag.SOPInstanceUID, uid }, { DicomTag.PatientName, "A^B" } });
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/dicom+json");
        using var created = await http.PostAsync("/v2/workitems", content, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var bad = MuniDicom.Core.Dicom.DicomJson.Serialize(new DicomDataset { { DicomTag.ProcedureStepState, "COMPLETED" } });
        using var badContent = new StringContent(bad, System.Text.Encoding.UTF8, "application/dicom+json");
        using var rejected = await http.PostAsync($"/v2/workitems?{TestDicom.NewUid()}", badContent, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        using var subscriptions = await http.GetAsync("/v2/subscribers/MYAE", Ct);
        Assert.Equal(HttpStatusCode.NotImplemented, subscriptions.StatusCode);
    }
}
