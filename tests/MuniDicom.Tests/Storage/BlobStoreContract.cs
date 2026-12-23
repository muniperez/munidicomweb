using System.Net;
using FellowOakDicom;
using MuniDicom.Core.Storage;
using MuniDicom.Tests.Infrastructure;

namespace MuniDicom.Tests.Storage;

/// <summary>Behaviour every <see cref="IBlobStore"/> provider must satisfy.</summary>
public static class BlobStoreContract
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task VerifyAsync(IBlobStore store)
    {
        await store.InitializeAsync(Ct);
        await store.InitializeAsync(Ct);
        var key = $"contract/{Guid.NewGuid():N}/1.2.3/1.dcm";
        var payload = new byte[300_000];
        Random.Shared.NextBytes(payload);

        Assert.Null(await store.OpenReadAsync(key, Ct));
        await store.PutAsync(key, new MemoryStream(payload), Ct);
        await using (var read = await store.OpenReadAsync(key, Ct))
        {
            Assert.NotNull(read);
            using var copy = new MemoryStream();
            await read.CopyToAsync(copy, Ct);
            Assert.Equal(payload, copy.ToArray());
        }

        var replacement = new byte[] { 1, 2, 3 };
        await store.PutAsync(key, new MemoryStream(replacement), Ct);
        await using (var read = await store.OpenReadAsync(key, Ct))
        {
            using var copy = new MemoryStream();
            await read!.CopyToAsync(copy, Ct);
            Assert.Equal(replacement, copy.ToArray());
        }

        await store.DeleteAsync(key, Ct);
        await store.DeleteAsync(key, Ct);
        Assert.Null(await store.OpenReadAsync(key, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync("../escape.dcm", new MemoryStream(replacement), Ct));
    }

    /// <summary>End-to-end through the HTTP API and the real client with the given settings.</summary>
    public static async Task VerifyServerAsync(IDictionary<string, string?> settings)
    {
        await using var factory = MuniDicomFactory.WithSettings(settings);
        var client = factory.CreateDicomClient();
        var file = TestDicom.Create(frames: 2);
        var (study, series, sop) = (file.Uid(DicomTag.StudyInstanceUID), file.Uid(DicomTag.SeriesInstanceUID), file.Uid(DicomTag.SOPInstanceUID));
        const string partition = "tenant-provider";

        using (var stored = await client.StoreAsync(file, null, partition, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        }

        using (var retrieved = await client.RetrieveInstanceAsync(study, series, sop, partitionName: partition, cancellationToken: Ct))
        {
            Assert.Equal(sop, (await retrieved.GetValueAsync()).Dataset.GetString(DicomTag.SOPInstanceUID));
        }

        using (var studyFiles = await client.RetrieveStudyAsync(study, partitionName: partition, cancellationToken: Ct))
        {
            Assert.Single(await studyFiles.ToListAsync(Ct));
        }

        using (var rendered = await client.RetrieveRenderedFrameAsync(study, series, sop, 2, 80, "image/jpeg", partition, Ct))
        {
            Assert.True((await rendered.GetValueAsync()).Length > 100);
        }

        using (var frames = await client.RetrieveFramesAsync(study, series, sop, [2], partitionName: partition, cancellationToken: Ct))
        {
            Assert.Single(await frames.ToListAsync(Ct));
        }

        using (await client.DeleteStudyAsync(study, partition, Ct))
        {
        }

        var gone = await Assert.ThrowsAsync<Microsoft.Health.Dicom.Client.DicomWebException>(() =>
            client.RetrieveInstanceAsync(study, series, sop, partitionName: partition, cancellationToken: Ct));
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }
}
