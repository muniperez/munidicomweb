using System.Net;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using Microsoft.Health.Dicom.Client.Models;
using Microsoft.Health.Operations;
using MuniDicom.Tests.Infrastructure;
using Npgsql;

namespace MuniDicom.Tests.Database;

/// <summary>Runs the main flows against PostgreSQL (migrations, matching, operations, change feed, UPS).</summary>
public sealed class PostgresProviderTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> NewDatabaseAsync()
    {
        var container = fixture.Require();
        var name = "munidicom_" + Guid.NewGuid().ToString("N")[..12];
        await using (var connection = new NpgsqlConnection(container.GetConnectionString()))
        {
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection);
            await command.ExecuteNonQueryAsync(Ct);
        }

        return new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;
    }

    [Fact]
    public async Task FullFlow_OnPostgres()
    {
        var connectionString = await NewDatabaseAsync();
        await using var factory = MuniDicomFactory.WithSettings(new Dictionary<string, string?>
        {
            ["MuniDicom:Database:Provider"] = "Postgres",
            ["MuniDicom:Database:ConnectionString"] = connectionString,
        });
        var client = factory.CreateDicomClient();
        const string partition = "tenant-pg";
        var study = TestDicom.NewUid();
        var a = TestDicom.Create(study, patientName: "Muñoz^Fido", patientId: "PG-1", studyDate: "20240305", customize: d => d.Add(DicomTag.PatientSpeciesDescription, "Canine"));
        var b = TestDicom.Create(study, patientName: "Muñoz^Fido", patientId: "PG-1", studyDate: "20240305", modality: "CT", frames: 2);

        using (var stored = await client.StoreAsync([a, b], null, partition, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        }

        var duplicate = await Assert.ThrowsAsync<DicomWebException>(() => client.StoreAsync(a, null, partition, Ct));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        async Task<List<DicomDataset>> Studies(string query)
        {
            using var response = await client.QueryStudyAsync(query, partition, Ct);
            return await response.ToListAsync(Ct);
        }

        Assert.Single(await Studies("PatientName=munoz*"));
        Assert.Single(await Studies("PatientName=fid&fuzzymatching=true"));
        Assert.Single(await Studies("StudyDate=20240301-20240310&ModalitiesInStudy=CT"));
        Assert.Equal("2", Assert.Single(await Studies("PatientID=pg-1&includefield=NumberOfStudyRelatedInstances")).GetString(DicomTag.NumberOfStudyRelatedInstances));
        Assert.Empty(await Studies("StudyDate=20250101-"));

        using (var metadata = await client.RetrieveStudyMetadataAsync(study, partitionName: partition, cancellationToken: Ct))
        {
            Assert.Equal(2, (await metadata.ToListAsync(Ct)).Count);
        }

        using (var tags = await client.AddExtendedQueryTagAsync([new AddExtendedQueryTagEntry { Path = "PatientSpeciesDescription", Level = QueryTagLevel.Study }], Ct))
        {
            Assert.Equal(OperationStatus.Succeeded, (await Polling.WaitForOperationAsync(client, (await tags.GetValueAsync()).Id, Ct)).Status);
        }

        Assert.Single(await Studies("PatientSpeciesDescription=canine"));

        using (var update = await client.UpdateStudyAsync([study], new DicomDataset { { DicomTag.PatientName, "Renamed^Fido" } }, partition, Ct))
        {
            Assert.Equal(OperationStatus.Succeeded, (await Polling.WaitForOperationAsync(client, (await update.GetValueAsync()).Id, Ct)).Status);
        }

        Assert.Single(await Studies("PatientName=renamed^fido"));

        using (var workitem = await client.AddWorkitemAsync([new DicomDataset { { DicomTag.PatientName, "Fido" }, { DicomTag.ProcedureStepState, "SCHEDULED" } }], TestDicom.NewUid(), partition, Ct))
        {
            Assert.Equal(HttpStatusCode.Created, workitem.StatusCode);
        }

        using (var search = await client.QueryWorkitemAsync("PatientName=fido", partition, Ct))
        {
            Assert.Single(await search.ToListAsync(Ct));
        }

        using (await client.DeleteSeriesAsync(study, b.Uid(DicomTag.SeriesInstanceUID), partition, Ct))
        {
        }

        using (var feed = await client.GetChangeFeed("?offset=0&limit=50", Ct))
        {
            var entries = await feed.ToListAsync(Ct);
            Assert.Equal(5, entries.Count);
            Assert.Equal(ChangeFeedState.Deleted, entries.Last().State);
        }

        using (await client.DeleteStudyAsync(study, partition, Ct))
        {
        }

        using var empty = await client.QueryStudyAsync("", partition, Ct);
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);
    }

    [Fact]
    public async Task DatabaseUrl_UriFormat_IsAccepted()
    {
        var builder = new NpgsqlConnectionStringBuilder(await NewDatabaseAsync());
        var url = $"postgres://{builder.Username}:{Uri.EscapeDataString(builder.Password!)}@{builder.Host}:{builder.Port}/{builder.Database}";
        await using var factory = MuniDicomFactory.WithSettings(new Dictionary<string, string?>
        {
            ["MuniDicom:Database:Provider"] = "Postgres",
            ["DATABASE_URL"] = url,
        });
        using var health = await factory.CreateClient().GetAsync("/health", Ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        using var stored = await factory.CreateDicomClient().StoreAsync(TestDicom.Create(), null, null, Ct);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
    }
}
