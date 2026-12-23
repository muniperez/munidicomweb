using System.Net;
using FellowOakDicom;
using Microsoft.Health.Dicom.Client;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Api;

/// <summary>QIDO-RS matching rules.</summary>
public sealed class QueryTests : IClassFixture<QueryTests.Fixture>
{
    private readonly Fixture _fixture;
    private readonly DicomWebClient _client;

    public QueryTests(Fixture fixture)
    {
        _fixture = fixture;
        _client = fixture.Client;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string P => _fixture.Partition;

    public sealed class Fixture : IAsyncLifetime
    {
        public MuniDicomFactory Factory { get; } = new();
        public DicomWebClient Client { get; private set; } = null!;
        public string Partition { get; } = $"query-{Guid.NewGuid():N}";
        public DicomFile Snoopy { get; } = TestDicom.Create(patientName: "Brown^Snoopy^Beagle", patientId: "DOG-1", modality: "DX", studyDate: "20240110", accession: "ACC-SNOOPY", studyDescription: "Chest X-Ray");
        public DicomFile Garfield { get; } = TestDicom.Create(patientName: "Arbuckle^Garfield", patientId: "CAT-1", modality: "CT", studyDate: "20240220", accession: "ACC-GARFIELD", studyDescription: "Abdomen CT");
        public DicomFile Garfield2 { get; private set; } = null!;
        public DicomFile Jose { get; } = TestDicom.Create(patientName: "Pérez^José", patientId: "DOG-2", modality: "US", studyDate: "20231231", accession: "ACC-JOSE", studyDescription: "Ultrasound");

        public async ValueTask InitializeAsync()
        {
            Client = Factory.CreateDicomClient();
            Garfield2 = TestDicom.Create(Garfield.Uid(DicomTag.StudyInstanceUID), patientName: "Arbuckle^Garfield", patientId: "CAT-1", modality: "MR", studyDate: "20240220", accession: "ACC-GARFIELD", studyDescription: "Abdomen CT");
            using (await Client.StoreAsync([Snoopy, Garfield, Garfield2, Jose], null, Partition))
            {
            }
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }

    private async Task<List<DicomDataset>> Studies(string query)
    {
        using var response = await _client.QueryStudyAsync(query, P, Ct);
        return await response.ToListAsync(Ct);
    }

    [Theory]
    [InlineData("PatientName=Brown^Snoopy^Beagle", "DOG-1")]
    [InlineData("PatientName=brown*", "DOG-1")]
    [InlineData("PatientName=*Garf*", "CAT-1")]
    [InlineData("PatientName=Arbuckle^Garfiel?", "CAT-1")]
    [InlineData("PatientName=perez^jose", "DOG-2")]
    [InlineData("PatientID=cat-1", "CAT-1")]
    [InlineData("00100020=DOG-2", "DOG-2")]
    [InlineData("AccessionNumber=ACC-SNOOPY", "DOG-1")]
    [InlineData("StudyDescription=abdomen*", "CAT-1")]
    [InlineData("StudyDate=20240201-20240301", "CAT-1")]
    [InlineData("StudyDate=-20231231", "DOG-2")]
    [InlineData("ModalitiesInStudy=MR", "CAT-1")]
    [InlineData("ReferringPhysicianName=house^gregory&PatientID=DOG-1", "DOG-1")]
    public async Task StudyLevelMatching(string query, string expectedPatientId)
    {
        var result = Assert.Single(await Studies(query));
        Assert.Equal(expectedPatientId, result.GetString(DicomTag.PatientID));
    }

    [Theory]
    [InlineData("PatientName=gar&fuzzymatching=true", "CAT-1")]
    [InlineData("PatientName=snoo bea&fuzzymatching=true", "DOG-1")]
    [InlineData("PatientName=jos&fuzzymatching=true", "DOG-2")]
    public async Task FuzzyMatching_PrefixMatchesNameWords(string query, string expectedPatientId)
    {
        var result = Assert.Single(await Studies(query));
        Assert.Equal(expectedPatientId, result.GetString(DicomTag.PatientID));
    }

    [Fact]
    public async Task FuzzyMatching_DoesNotMatchInfix()
    {
        using var response = await _client.QueryStudyAsync("PatientName=nood&fuzzymatching=true", P, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task StudyInstanceUidList_MatchesAll()
    {
        var uids = $"{_fixture.Snoopy.Uid(DicomTag.StudyInstanceUID)},{_fixture.Jose.Uid(DicomTag.StudyInstanceUID)}";
        Assert.Equal(2, (await Studies($"StudyInstanceUID={uids}")).Count);
        var backslash = uids.Replace(',', '\\');
        Assert.Equal(2, (await Studies($"StudyInstanceUID={Uri.EscapeDataString(backslash)}")).Count);
    }

    [Fact]
    public async Task IncludeFieldAll_ReturnsAggregates()
    {
        var result = Assert.Single(await Studies("PatientID=CAT-1&includefield=all"));
        Assert.Equal("2", result.GetString(DicomTag.NumberOfStudyRelatedInstances));
        Assert.Equal("2", result.GetString(DicomTag.NumberOfStudyRelatedSeries));
        Assert.Equal(["CT", "MR"], result.GetValues<string>(DicomTag.ModalitiesInStudy));
        Assert.Equal("M", result.GetString(DicomTag.PatientSex));
    }

    [Fact]
    public async Task DefaultStudyAttributes_AreReturned()
    {
        var result = Assert.Single(await Studies("PatientID=DOG-1"));
        foreach (var tag in new[] { DicomTag.StudyDate, DicomTag.AccessionNumber, DicomTag.StudyDescription, DicomTag.ReferringPhysicianName, DicomTag.PatientName, DicomTag.PatientID, DicomTag.PatientBirthDate, DicomTag.StudyInstanceUID })
        {
            Assert.True(result.Contains(tag), $"Missing {tag}");
        }

        Assert.False(result.Contains(DicomTag.Rows));
    }

    [Fact]
    public async Task SeriesAndInstanceQueries()
    {
        using (var series = await _client.QuerySeriesAsync("Modality=CT", P, Ct))
        {
            var result = Assert.Single(await series.ToListAsync(Ct));
            Assert.Equal(_fixture.Garfield.Uid(DicomTag.SeriesInstanceUID), result.GetString(DicomTag.SeriesInstanceUID));
            Assert.Equal("CAT-1", result.GetString(DicomTag.PatientID));
        }

        using (var studySeries = await _client.QueryStudySeriesAsync(_fixture.Garfield.Uid(DicomTag.StudyInstanceUID), "", P, Ct))
        {
            Assert.Equal(2, (await studySeries.ToListAsync(Ct)).Count);
        }

        using (var instances = await _client.QueryInstancesAsync($"SOPClassUID={DicomUID.SecondaryCaptureImageStorage.UID}&PatientID=DOG-2", P, Ct))
        {
            var result = Assert.Single(await instances.ToListAsync(Ct));
            Assert.Equal(_fixture.Jose.Uid(DicomTag.SOPInstanceUID), result.GetString(DicomTag.SOPInstanceUID));
            Assert.Equal("US", result.GetString(DicomTag.Modality));
        }

        using (var studyInstances = await _client.QueryStudyInstanceAsync(_fixture.Garfield.Uid(DicomTag.StudyInstanceUID), "Modality=MR", P, Ct))
        {
            Assert.Equal(_fixture.Garfield2.Uid(DicomTag.SOPInstanceUID), Assert.Single(await studyInstances.ToListAsync(Ct)).GetString(DicomTag.SOPInstanceUID));
        }

        using (var seriesInstances = await _client.QueryStudySeriesInstanceAsync(
            _fixture.Garfield.Uid(DicomTag.StudyInstanceUID), _fixture.Garfield.Uid(DicomTag.SeriesInstanceUID), "includefield=00280010", P, Ct))
        {
            var result = Assert.Single(await seriesInstances.ToListAsync(Ct));
            Assert.Equal((ushort)64, result.GetSingleValue<ushort>(DicomTag.Rows));
        }
    }

    [Theory]
    [InlineData("UnknownKeyword=1")]
    [InlineData("Modality=CT")]
    [InlineData("limit=500")]
    [InlineData("limit=0")]
    [InlineData("StudyDate=2024")]
    [InlineData("StudyDate=-")]
    [InlineData("PatientName=")]
    [InlineData("StudyInstanceUID=abc")]
    public async Task InvalidStudyQueries_Return400(string query)
    {
        var ex = await Assert.ThrowsAsync<DicomWebException>(() => _client.QueryStudyAsync(query, P, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
    }
}
