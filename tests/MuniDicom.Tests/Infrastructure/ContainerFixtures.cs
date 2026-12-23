using DotNet.Testcontainers.Containers;
using Testcontainers.Azurite;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Testcontainers.PostgreSql;

namespace MuniDicom.Tests.Infrastructure;

/// <summary>Starts a Docker container for the test class; tests skip gracefully when Docker is unavailable.</summary>
public abstract class ContainerFixture<TContainer> : IAsyncLifetime
    where TContainer : IContainer
{
    public TContainer? Container { get; private set; }

    public string? SkipReason { get; private set; }

    protected abstract TContainer Build();

    public async ValueTask InitializeAsync()
    {
        if (TestcontainersSettings.OS.DockerEndpointAuthConfig is null)
        {
            SkipReason = "Docker is not available; container-based tests are skipped.";
            return;
        }

        var container = Build();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await container.StartAsync(timeout.Token);
        Container = container;
    }

    public TContainer Require()
    {
        if (SkipReason is not null)
        {
            Assert.Skip(SkipReason);
        }

        return Container!;
    }

    public async ValueTask DisposeAsync()
    {
        if (Container is not null)
        {
            await Container.DisposeAsync();
        }
    }
}

public sealed class AzuriteFixture : ContainerFixture<AzuriteContainer>
{
    protected override AzuriteContainer Build() =>
        new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0").WithCommand("--skipApiVersionCheck").Build();
}

/// <summary>MinIO (S3-compatible). The upstream minio/minio Docker Hub image is no longer published, so a Chainguard build is used.</summary>
public sealed class MinioFixture : ContainerFixture<IContainer>
{
    public const string AccessKey = "munidicom";
    public const string SecretKey = "munidicom-secret";
    public static string Image { get; } = Environment.GetEnvironmentVariable("MUNIDICOM_TEST_MINIO_IMAGE") ?? "chainguard/minio:latest";

    public string ServiceUrl => $"http://{Container!.Hostname}:{Container.GetMappedPublicPort(9000)}";

    protected override IContainer Build() => new ContainerBuilder(Image)
        .WithEnvironment("MINIO_ROOT_USER", AccessKey)
        .WithEnvironment("MINIO_ROOT_PASSWORD", SecretKey)
        .WithCommand("server", "/data")
        .WithPortBinding(9000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/minio/health/ready")))
        .Build();
}

public sealed class PostgresFixture : ContainerFixture<PostgreSqlContainer>
{
    protected override PostgreSqlContainer Build() => new PostgreSqlBuilder("postgres:17-alpine").Build();
}
