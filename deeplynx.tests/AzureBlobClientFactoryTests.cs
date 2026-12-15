using deeplynx.business;
using deeplynx.models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;

namespace deeplynx.tests;

[CollectionDefinition("Azure Blob environment", DisableParallelization = true)]
public class AzureBlobEnvironmentCollection;

[Collection("Azure Blob environment")]
public class AzureBlobClientFactoryTests
{
    private static AzureObjectConfigDto Workload() => new()
    {
        AuthenticationMode = AzureBlobClientFactory.WorkloadIdentity,
        AzureContainerName = "container"
    };

    [Fact]
    public void LegacyConnectionStringRemainsSupported()
    {
        var config = new AzureObjectConfigDto
        {
            AzureConnectionString = "UseDevelopmentStorage=true",
            AzureContainerName = "container"
        };
        var client = AzureBlobClientFactory.CreateContainerClient(config);
        Assert.True(client.CanGenerateSasUri);
        Assert.Equal("container", client.Name);
    }

    [Fact]
    public void WorkloadRequestsDoNotRequireConnectionString()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMvcCore();
        using var provider = services.BuildServiceProvider();
        var metadata = provider.GetRequiredService<IModelMetadataProvider>()
            .GetMetadataForType(typeof(AzureObjectConfigDto));
        Assert.False(metadata.Properties[nameof(AzureObjectConfigDto.AzureConnectionString)]!.IsRequired);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://account.blob.core.windows.net")]
    [InlineData("https://account.blob.core.windows.net.evil.example")]
    [InlineData("https://account.blob.core.windows.net/container")]
    [InlineData("https://account.blob.core.windows.net/?sig=secret")]
    [InlineData("https://account.blob.core.windows.net:444/")]
    [InlineData("https://user@account.blob.core.windows.net/")]
    public void WorkloadRejectsUntrustedOrMalformedEndpoint(string? endpoint)
    {
        Assert.Throws<InvalidOperationException>(() =>
            AzureBlobClientFactory.ValidateConfiguration(Workload(), endpoint));
    }

    [Fact]
    public void WorkloadRejectsConnectionStringAndUnknownMode()
    {
        var config = Workload();
        config.AzureConnectionString = "UseDevelopmentStorage=true";
        Assert.Throws<ArgumentException>(() =>
            AzureBlobClientFactory.ValidateConfiguration(config, "https://account.blob.core.windows.net"));
        config.AuthenticationMode = "typo";
        Assert.Throws<ArgumentException>(() => AzureBlobClientFactory.IsWorkloadIdentity(config));
    }

    [Fact]
    public void WorkloadClientCreationIsDisabledEvenWithValidConfiguration()
    {
        var values = new Dictionary<string, string?>
        {
            ["AZURE_BLOB_SERVICE_ENDPOINT"] = "https://account.blob.core.windows.net",
            ["AZURE_TENANT_ID"] = "00000000-0000-0000-0000-000000000001",
            ["AZURE_CLIENT_ID"] = "00000000-0000-0000-0000-000000000002",
            ["AZURE_FEDERATED_TOKEN_FILE"] = "not-read-by-this-test"
        };
        var old = values.Keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var pair in values)
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            Assert.Throws<NotSupportedException>(() => AzureBlobClientFactory.CreateContainerClient(Workload()));
        }
        finally
        {
            foreach (var pair in old)
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }

    [Fact]
    public async Task WorkloadDirectUrlsFailBeforeNetworkAccess()
    {
        var business = new FileAzureBusiness(null!, null!, new EphemeralDataProtectionProvider());
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Workload() };
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.GenerateUploadUrl(1, 2, 3, config, "file.txt", Guid.NewGuid()));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.GenerateDownloadUrl(new RecordResponseDto { Uri = "file.txt" }, config));
    }

    [Fact]
    public async Task DirectAzureMutationsAndSessionsRejectWorkloadBeforeNetworkAccess()
    {
        var business = new FileAzureBusiness(null!, null!, new EphemeralDataProtectionProvider());
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Workload() };
        var record = new RecordResponseDto { Uri = "another-records-blob" };
        using var contents = new MemoryStream([1]);
        var file = new Microsoft.AspNetCore.Http.FormFile(contents, 0, 1, "file", "replace.txt");
        await Assert.ThrowsAsync<NotSupportedException>(() => business.DeleteFile(record, config));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.UpdateFile(record, config, file, Guid.NewGuid()));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.StartUpload(1, 2, 3, config));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.GetFileSize(record.Uri, config));
    }

    [Fact]
    public async Task WorkloadCannotAttachAnExistingContainer()
    {
        var old = Environment.GetEnvironmentVariable(AzureBlobClientFactory.EndpointEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(AzureBlobClientFactory.EndpointEnvironmentVariable,
                "https://account.blob.core.windows.net");
            var business = new FileAzureBusiness(null!, null!, new EphemeralDataProtectionProvider());
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                business.CreateContainer(1, "container", null, existingContainer: true, azureConfig: Workload()));
        }
        finally
        {
            Environment.SetEnvironmentVariable(AzureBlobClientFactory.EndpointEnvironmentVariable, old);
        }
    }
}
