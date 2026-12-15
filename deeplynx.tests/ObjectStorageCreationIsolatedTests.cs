using System.Reflection;
using Azure;
using deeplynx.business;
using deeplynx.datalayer.Models;
using deeplynx.helpers;
using deeplynx.interfaces;
using deeplynx.models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace deeplynx.tests;

[Collection("Azure Blob environment")]
public class ObjectStorageCreationIsolatedTests
{
    private sealed class TestContext(DbContextOptions<DeeplynxContext> options) : DeeplynxContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            Type[] included = [typeof(ObjectStorage), typeof(Organization), typeof(Project), typeof(deeplynx.datalayer.Models.Record)];
            foreach (var property in typeof(DeeplynxContext).GetProperties())
            {
                if (property.PropertyType.IsGenericType &&
                    property.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
                {
                    var type = property.PropertyType.GenericTypeArguments[0];
                    if (!included.Contains(type)) builder.Ignore(type);
                }
            }
            foreach (var type in included)
            {
                var entity = builder.Entity(type);
                foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                             .Where(p => p.GetMethod?.IsVirtual == true))
                    entity.Ignore(property.Name);
                entity.Property(nameof(ObjectStorage.LastUpdatedAt)).HasColumnType("TEXT");
            }
        }
    }

    private sealed class EnvironmentScope : IDisposable
    {
        private readonly Dictionary<string, string?> _old = new();

        public EnvironmentScope()
        {
            Set("ENCRYPTION_KEY", Convert.ToBase64String(new byte[32]));
            Set("ENCRYPTION_IV", Convert.ToBase64String(new byte[16]));
            Set(AzureBlobClientFactory.EndpointEnvironmentVariable, "https://account.blob.core.windows.net");
            Set("CACHE_PROVIDER_TYPE", "memory");
            Set("RECOMMENDED_CHUNK_SIZE", "4194304");
            CacheService.ResetCacheService();
        }

        private void Set(string key, string value)
        {
            _old[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }

        public void Dispose()
        {
            foreach (var item in _old) Environment.SetEnvironmentVariable(item.Key, item.Value);
        }
    }

    private static async Task<TestContext> OpenContext(SqliteConnection connection)
    {
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<DeeplynxContext>().UseSqlite(connection).Options;
        var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        return context;
    }

    private static AzureObjectConfigDto Config(bool workload) => new()
    {
        AzureContainerName = "requested-container",
        AuthenticationMode = workload ? AzureBlobClientFactory.WorkloadIdentity : null,
        AzureConnectionString = workload ? null : "UseDevelopmentStorage=true"
    };

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PersistsExactlyTheNamePassedToContainerCreation(bool workload, bool projectScoped)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        var names = new List<string>();
        var file = new Mock<IFileBusiness>();
        file.Setup(x => x.CreateContainer(1, It.IsAny<string>(), It.IsAny<string?>(), false, false,
                It.IsAny<AzureObjectConfigDto?>()))
            .Returns((long _, string name, string? _, bool _, bool _, AzureObjectConfigDto? config) =>
            {
                var written = context.ObjectStorages.AsNoTracking().OrderBy(x => x.Id).Last();
                var saved = encryption.DeserializeAndDecrypt<ObjectStorageConfigDto>(written.ConfigEncrypted);
                Assert.Equal(name, saved.AzureObjectConfig!.AzureContainerName);
                Assert.Equal(name, config!.AzureContainerName);
                names.Add(name);
                return Task.FromResult(new CreateObjectStorageRequestDto());
            });
        var business = new ObjectStorageBusiness(context, encryption, file.Object);
        if (workload)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => business.CreateObjectStorage(1, 1, projectScoped ? 2 : null,
                new CreateObjectStorageRequestDto
                {
                    Name = "disabled",
                    Config = new ObjectStorageConfigDto { AzureObjectConfig = Config(true) }
                }));
            Assert.Empty(await context.ObjectStorages.AsNoTracking().ToListAsync());
            file.VerifyNoOtherCalls();
            return;
        }
        var count = !projectScoped ? 2 : 1;
        for (var i = 0; i < count; i++)
        {
            var dto = new CreateObjectStorageRequestDto
            {
                Name = $"storage-{i}",
                Config = new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) }
            };
            var result = await business.CreateObjectStorage(1, 1, projectScoped ? 2 : null, dto);
            var written = await context.ObjectStorages.AsNoTracking().SingleAsync(x => x.Id == result.Id);
            var saved = encryption.DeserializeAndDecrypt<ObjectStorageConfigDto>(written.ConfigEncrypted);
            Assert.Equal(names[^1], saved.AzureObjectConfig!.AzureContainerName);
            Assert.Equal(workload ? AzureBlobClientFactory.WorkloadIdentity : null, saved.AzureObjectConfig.AuthenticationMode);
            if (workload || !projectScoped) Assert.NotEqual("requested-container", names[^1]);
            else Assert.Equal("requested-container", names[^1]);
        }
        Assert.Equal(count, names.Distinct().Count());
    }

    [Fact]
    public async Task ContainerFailureRollsBackAndPreservesException()
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var file = new Mock<IFileBusiness>();
        var expected = new RequestFailedException(403, "test container failure");
        file.Setup(x => x.CreateContainer(1, It.IsAny<string>(), It.IsAny<string?>(), false, false,
                It.IsAny<AzureObjectConfigDto?>()))
            .ThrowsAsync(expected);
        var business = new ObjectStorageBusiness(context, new EncryptionHelper(), file.Object);
        var dto = new CreateObjectStorageRequestDto
        {
            Name = "rollback",
            Config = new ObjectStorageConfigDto { AzureObjectConfig = Config(false) }
        };
        var actual = await Assert.ThrowsAsync<RequestFailedException>(() =>
            business.CreateObjectStorage(1, 1, null, dto));
        Assert.Same(expected, actual);
        Assert.Empty(await context.ObjectStorages.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ContainerCreationReadsTheOrganizationDefaultConfig(bool workload)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.Organizations.Add(new Organization { Id = 1, Name = "org", DefaultObjectStorageId = 7 });
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7,
            Name = "default",
            Type = "azure_object",
            OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) })
        });
        await context.SaveChangesAsync();
        var business = new FileAzureBusiness(context, encryption, new EphemeralDataProtectionProvider());

        if (workload)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                business.CreateContainer(1, "container", null, existingContainer: true));
        }
        else
        {
            var result = await business.CreateContainer(1, "container", null, existingContainer: true);
            Assert.Equal("container", result.Config.AzureObjectConfig!.AzureContainerName);
            Assert.Equal("UseDevelopmentStorage=true", result.Config.AzureObjectConfig.AzureConnectionString);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StorageResponseDoesNotReturnConfig(bool workload)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "storage", Type = "azure_object", OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) })
        });
        await context.SaveChangesAsync();
        var business = new ObjectStorageBusiness(context, encryption, Mock.Of<IFileBusiness>());
        var response = await business.GetObjectStorage(1, null, 7, true);
        Assert.DoesNotContain("AzureConnectionString", System.Text.Json.JsonSerializer.Serialize(response));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnonymousDirectLinkCannotDownloadWorkloadStorage(bool workload)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        context.Records.Add(new deeplynx.datalayer.Models.Record
        {
            Id = 4, OrganizationId = 1, ProjectId = 2, DataSourceId = 3, ObjectStorageId = 7,
            Name = "file", Uri = "file", OriginalId = "id", Properties = "{}", Description = ""
        });
        await context.SaveChangesAsync();
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) };
        var storage = new Mock<IObjectStorageBusiness>();
        storage.Setup(x => x.GetDecryptedObjectStorage(7))
            .ReturnsAsync(new ObjectStorageDecryptedDto { Type = "azure_object", Config = config });
        var file = new Mock<IFileBusiness>();
        file.Setup(x => x.DownloadFile(It.IsAny<RecordResponseDto>(), config))
            .ReturnsAsync(new FileStreamResult(new MemoryStream(), "application/octet-stream"));
        var factory = new Mock<IFileBusinessFactory>();
        factory.Setup(x => x.CreateFileBusiness("azure_object")).Returns(file.Object);
        var protector = new EphemeralDataProtectionProvider();
        var token = protector.CreateProtector(RecordUrlHelper.DownloadProtector)
            .ToTimeLimitedDataProtector().Protect("4", TimeSpan.FromMinutes(5));
        var business = new FileBusiness(context, factory.Object, Mock.Of<IDataSourceBusiness>(),
            Mock.Of<IClassBusiness>(), Mock.Of<IRecordBusiness>(), Mock.Of<IInsightBusiness>(),
            Mock.Of<IOlapBusiness>(), storage.Object, NullLogger<FileBusiness>.Instance,
            Mock.Of<IEventBusiness>(), protector);

        if (workload)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => business.DownloadFileDirect(1, 2, 4, token));
            file.Verify(x => x.DownloadFile(It.IsAny<RecordResponseDto>(), config), Times.Never);
        }
        else
        {
            await business.DownloadFileDirect(1, 2, 4, token);
            file.Verify(x => x.DownloadFile(It.IsAny<RecordResponseDto>(), config), Times.Once);
        }
    }

    [Fact]
    public async Task AuthenticatedDownloadChecksRecordAccessBeforeStorage()
    {
        using var env = new EnvironmentScope();
        var record = new Mock<IRecordBusiness>();
        record.Setup(x => x.GetRecord(1, 2, 3, 4, true, false, false, false))
            .ThrowsAsync(new UnauthorizedAccessException("denied"));
        var storage = new Mock<IObjectStorageBusiness>();
        var business = new FileBusiness(null!, Mock.Of<IFileBusinessFactory>(), Mock.Of<IDataSourceBusiness>(),
            Mock.Of<IClassBusiness>(), record.Object, Mock.Of<IInsightBusiness>(), Mock.Of<IOlapBusiness>(),
            storage.Object, NullLogger<FileBusiness>.Instance, Mock.Of<IEventBusiness>(),
            new EphemeralDataProtectionProvider());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => business.DownloadFile(1, 2, 3, 4));
        storage.Verify(x => x.GetDecryptedObjectStorage(It.IsAny<long>()), Times.Never);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RecordMutationRejectsWorkloadBeforeStorageOrDatabaseChanges(bool workload, bool delete)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "storage", Type = "azure_object", OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) })
        });
        context.Records.Add(new deeplynx.datalayer.Models.Record
        {
            Id = 4, OrganizationId = 1, ProjectId = 2, DataSourceId = 3,
            Name = "record", Uri = "another-records-blob", ObjectStorageId = 7,
            OriginalId = "id", Properties = "{}", Description = ""
        });
        await context.SaveChangesAsync();
        var record = new Mock<IRecordBusiness>();
        record.Setup(x => x.GetRecord(5, 1, 2, 4, true, false, false, false))
            .ReturnsAsync(new RecordResponseDto { Id = 4, ObjectStorageId = 7, Uri = "another-records-blob" });
        var stop = new InvalidOperationException("legacy operation reached");
        var file = new Mock<IFileBusiness>();
        file.Setup(x => x.CalculateFileContentHash(It.IsAny<Microsoft.AspNetCore.Http.IFormFile>()))
            .ReturnsAsync("hash");
        file.Setup(x => x.UpdateFile(It.IsAny<RecordResponseDto>(), It.IsAny<ObjectStorageConfigDto>(),
                It.IsAny<Microsoft.AspNetCore.Http.IFormFile>(), It.IsAny<Guid>())).ThrowsAsync(stop);
        file.Setup(x => x.DeleteFile(It.IsAny<RecordResponseDto>(), It.IsAny<ObjectStorageConfigDto>()))
            .ThrowsAsync(stop);
        var factory = new Mock<IFileBusinessFactory>();
        factory.Setup(x => x.CreateFileBusiness("azure_object")).Returns(file.Object);
        var storage = new ObjectStorageBusiness(context, encryption, file.Object);
        var business = new FileBusiness(context, factory.Object, Mock.Of<IDataSourceBusiness>(),
            Mock.Of<IClassBusiness>(), record.Object, Mock.Of<IInsightBusiness>(), Mock.Of<IOlapBusiness>(),
            storage, NullLogger<FileBusiness>.Instance, Mock.Of<IEventBusiness>(), new EphemeralDataProtectionProvider());
        using var contents = new MemoryStream([1]);
        var form = new Microsoft.AspNetCore.Http.FormFile(contents, 0, 1, "file", "replace.txt");
        async Task Mutate()
        {
            if (delete) await business.DeleteFile(5, 1, 2, 4);
            else await business.UpdateFile(5, 1, 2, 4, form);
        }

        if (workload)
            await Assert.ThrowsAsync<NotSupportedException>(Mutate);
        else
            Assert.Same(stop, await Assert.ThrowsAsync<InvalidOperationException>(Mutate));
        factory.Verify(x => x.CreateFileBusiness("azure_object"), workload ? Times.Never : Times.Once);
        var saved = await context.Records.AsNoTracking().SingleAsync();
        Assert.Equal("another-records-blob", saved.Uri);
        Assert.False(saved.IsArchived);
    }

    [Fact]
    public async Task WorkloadUploadSessionIsRejectedBeforeStorageOrDatabaseChanges()
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "storage", Type = "azure_object", OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(true) })
        });
        await context.SaveChangesAsync();
        var source = new Mock<IDataSourceBusiness>();
        source.Setup(x => x.GetDefaultDataSource(1, 2)).ReturnsAsync(new DataSourceResponseDto { Id = 3 });
        var factory = new Mock<IFileBusinessFactory>();
        var storage = new ObjectStorageBusiness(context, encryption, Mock.Of<IFileBusiness>());
        var business = new FileBusiness(context, factory.Object, source.Object, Mock.Of<IClassBusiness>(),
            Mock.Of<IRecordBusiness>(), Mock.Of<IInsightBusiness>(), Mock.Of<IOlapBusiness>(), storage,
            NullLogger<FileBusiness>.Instance, Mock.Of<IEventBusiness>(), new EphemeralDataProtectionProvider());

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.StartUpload(1, 2, null, 7, new FileUploadInitRequestDto { FileName = "file.txt", FileSize = 1 }));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.CreateUploadTus(1, 2, null, 7, new FileUploadInitRequestDto { FileName = "file.txt", FileSize = 1 }));
        using var contents = new MemoryStream([1]);
        var chunk = new Microsoft.AspNetCore.Http.FormFile(contents, 0, 1, "file", "chunk.txt");
        await Assert.ThrowsAsync<NotSupportedException>(() => business.UploadChunk(1, 2, null, 7, chunk, "session", 0));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.CompleteUpload(5, 1, 2, null, 7, new FileUploadCompleteRequestDto
            { FileName = "file.txt", UploadId = "session", TotalChunks = 1 }));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.CancelUpload(5, 1, 2, null, 7, "session"));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.GetUploadOffsetTus(1, 2, null, 7, "session"));
        await Assert.ThrowsAsync<NotSupportedException>(() => business.UploadPartTus(1, 2, null, 7, "session", 0, 5, contents));
        factory.VerifyNoOtherCalls();
        Assert.Empty(await context.Records.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task WorkloadAppendAndMetadataQueryAreRejectedBeforeMutation()
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Config(true) };
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "storage", Type = "azure_object", OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(config)
        });
        context.Records.Add(new deeplynx.datalayer.Models.Record
        {
            Id = 4, OrganizationId = 1, ProjectId = 2, DataSourceId = 3, Name = "record",
            Uri = "another-record.csv", FileType = "csv", ObjectStorageId = 7,
            OriginalId = "id", Properties = "{}", Description = ""
        });
        await context.SaveChangesAsync();
        var storage = new ObjectStorageBusiness(context, encryption, Mock.Of<IFileBusiness>());
        var olap = new OlapBusiness(context, Mock.Of<IRecordBusiness>(), storage, NullLogger<OlapBusiness>.Instance);
        using var contents = new MemoryStream([1]);
        var form = new Microsoft.AspNetCore.Http.FormFile(contents, 0, 1, "file", "part.csv");
        await Assert.ThrowsAsync<NotSupportedException>(() => olap.AppendTabularBlob(5, 1, 2, 4, 1, form));
        await Assert.ThrowsAsync<NotSupportedException>(() => olap.ExtractTabularColumns("azure_object", config, "another-record.csv"));
        await Assert.ThrowsAsync<NotSupportedException>(() => olap.ExtractTabularColumns("azure_object", config, "another-record.parquet"));
        Assert.Equal("another-record.csv", (await context.Records.AsNoTracking().SingleAsync()).Uri);
    }

    [Fact]
    public async Task WorkloadDefaultBlocksProjectCreationBeforeDatabaseWrite()
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.Organizations.Add(new Organization { Id = 1, Name = "org", CreateContainerPerProject = true, DefaultObjectStorageId = 7 });
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "storage", Type = "azure_object", OrganizationId = 1,
            ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(true) })
        });
        await context.SaveChangesAsync();
        var file = new Mock<IFileBusiness>();
        var storage = new ObjectStorageBusiness(context, encryption, file.Object);
        var business = new ProjectBusiness(context, NullLogger<ProjectBusiness>.Instance,
            Mock.Of<IClassBusiness>(), Mock.Of<IRoleBusiness>(), Mock.Of<IDataSourceBusiness>(), storage,
            Mock.Of<IEventBusiness>(), Mock.Of<IOrganizationBusiness>(), Mock.Of<INotificationBusiness>(),
            file.Object, Mock.Of<IFileBusinessFactory>());
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            business.CreateProject(1, 1, new CreateProjectRequestDto { Name = "project" }));
        Assert.Empty(await context.Projects.AsNoTracking().ToListAsync());
        file.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task MigrationRejectsWorkloadTargetBeforeCopyOrDatabaseMutation()
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        var encryption = new EncryptionHelper();
        context.ObjectStorages.AddRange(
            new ObjectStorage
            {
                Id = 6, Name = "source", Type = "filesystem", OrganizationId = 1,
                ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { MountPath = "unused" })
            },
            new ObjectStorage
            {
                Id = 7, Name = "target", Type = "azure_object", OrganizationId = 1,
                ConfigEncrypted = encryption.SerializeAndEncrypt(new ObjectStorageConfigDto { AzureObjectConfig = Config(true) })
            });
        await context.SaveChangesAsync();
        var factory = new Mock<IFileBusinessFactory>();
        var storage = new ObjectStorageBusiness(context, encryption, Mock.Of<IFileBusiness>());
        var business = new MaintenanceBusiness(context, null!, factory.Object, storage,
            Mock.Of<IRecordBusiness>(), Mock.Of<IDataSourceBusiness>());
        await Assert.ThrowsAsync<NotSupportedException>(() => business.MigrateFilesystemRecordsToAzure(
            new FileStorageMigrationRequestDto
            { OrganizationId = 1, SourceObjectStorageId = 6, TargetObjectStorageId = 7, DryRun = false }));
        Assert.Empty(await context.Records.AsNoTracking().ToListAsync());
        factory.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AuthenticatedDownloadFailsClosedForWorkloadStorage(bool workload)
    {
        using var env = new EnvironmentScope();
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Config(workload) };
        var record = new Mock<IRecordBusiness>();
        record.Setup(x => x.GetRecord(1, 2, 3, 4, true, false, false, false))
            .ReturnsAsync(new RecordResponseDto { ObjectStorageId = 7 });
        var storage = new Mock<IObjectStorageBusiness>();
        storage.Setup(x => x.GetDecryptedObjectStorage(7))
            .ReturnsAsync(new ObjectStorageDecryptedDto { Type = "azure_object", Config = config });
        var file = new Mock<IFileBusiness>();
        file.Setup(x => x.DownloadFile(It.IsAny<RecordResponseDto>(), config))
            .ReturnsAsync(new FileStreamResult(new MemoryStream(), "application/octet-stream"));
        var factory = new Mock<IFileBusinessFactory>();
        factory.Setup(x => x.CreateFileBusiness("azure_object")).Returns(file.Object);
        var business = new FileBusiness(null!, factory.Object, Mock.Of<IDataSourceBusiness>(),
            Mock.Of<IClassBusiness>(), record.Object, Mock.Of<IInsightBusiness>(), Mock.Of<IOlapBusiness>(),
            storage.Object, NullLogger<FileBusiness>.Instance, Mock.Of<IEventBusiness>(),
            new EphemeralDataProtectionProvider());

        if (workload)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() => business.DownloadFile(1, 2, 3, 4));
            await Assert.ThrowsAsync<NotSupportedException>(() => business.DownloadAppendedFile(1, 2, 3, 4));
        }
        else
            await business.DownloadFile(1, 2, 3, 4);
        file.Verify(x => x.DownloadFile(It.IsAny<RecordResponseDto>(), config), workload ? Times.Never : Times.Once);
    }

    [Theory]
    [InlineData(1, null, true)]
    [InlineData(1, 2L, true)]
    [InlineData(1, 9L, false)]
    [InlineData(9, null, false)]
    public async Task UploadSessionOnlyUsesStorageInItsScope(long storageOrg, long? storageProject, bool allowed)
    {
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        context.ObjectStorages.Add(new ObjectStorage
        {
            Id = 7, Name = "test", Type = "azure_object", OrganizationId = storageOrg,
            ProjectId = storageProject, ConfigEncrypted = "unused"
        });
        await context.SaveChangesAsync();
        var config = new ObjectStorageConfigDto { AzureObjectConfig = Config(false) };
        var storage = new Mock<IObjectStorageBusiness>();
        storage.Setup(x => x.GetDecryptedObjectStorage(7))
            .ReturnsAsync(new ObjectStorageDecryptedDto { Type = "azure_object", Config = config });
        var source = new Mock<IDataSourceBusiness>();
        source.Setup(x => x.GetDefaultDataSource(1, 2)).ReturnsAsync(new DataSourceResponseDto { Id = 3 });
        var file = new Mock<IFileBusiness>();
        file.Setup(x => x.StartUpload(1, 2, 3, config)).ReturnsAsync(Guid.NewGuid());
        var factory = new Mock<IFileBusinessFactory>();
        factory.Setup(x => x.CreateFileBusiness("azure_object")).Returns(file.Object);
        var business = new FileBusiness(context, factory.Object, source.Object, Mock.Of<IClassBusiness>(),
            Mock.Of<IRecordBusiness>(), Mock.Of<IInsightBusiness>(), Mock.Of<IOlapBusiness>(), storage.Object,
            NullLogger<FileBusiness>.Instance, Mock.Of<IEventBusiness>(), new EphemeralDataProtectionProvider());
        var request = new FileUploadInitRequestDto { FileName = "data.txt", FileSize = 1 };

        if (allowed)
            await business.StartUpload(1, 2, null, 7, request);
        else
            await Assert.ThrowsAsync<KeyNotFoundException>(() => business.StartUpload(1, 2, null, 7, request));
        storage.Verify(x => x.GetDecryptedObjectStorage(7), allowed ? Times.Once : Times.Never);
        if (allowed)
        {
            config.AzureObjectConfig = Config(true);
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                business.StartUpload(1, 2, null, 7, new FileUploadInitRequestDto { FileName = "data.CSV", FileSize = 1 }));
            using var contents = new MemoryStream([1]);
            var formFile = new Microsoft.AspNetCore.Http.FormFile(contents, 0, 1, "file", "data.csv");
            await Assert.ThrowsAsync<NotSupportedException>(() => business.UploadFile(5, 1, 2, null, 7, formFile));
            file.Verify(x => x.StartUpload(1, 2, 3, config), Times.Once);
            factory.Verify(x => x.CreateFileBusiness("azure_object"), Times.Once);
        }
    }

    [Theory]
    [InlineData(typeof(deeplynx.api.Controllers.V1.FileController))]
    [InlineData(typeof(deeplynx.api.Controllers.V2.FileController))]
    public void StreamingDownloadRetainsFileAuthorizationAndSensitivity(Type controller)
    {
        var method = controller.GetMethod("DownloadFile")!;
        Assert.Contains(method.GetCustomAttributes<AuthAttribute>(), x => x.Action == "read" && x.Resource == "file");
        Assert.Equal("download file", method.GetCustomAttribute<SensitivityAttribute>()?.Action);
        Assert.NotNull(controller.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>());
    }

    [Fact]
    public async Task ProjectCreationPersistsContainerConfigWithoutCreatingTwice()
    {
        const bool workload = false;
        using var env = new EnvironmentScope();
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var context = await OpenContext(connection);
        context.Organizations.Add(new Organization { Id = 1, Name = "organization", CreateContainerPerProject = true });
        await context.SaveChangesAsync();
        var file = new Mock<IFileBusiness>();
        string? created = null;
        file.Setup(x => x.CreateContainer(1, It.IsAny<string>(), null, true, false, null))
            .Returns((long _, string name, string? _, bool _, bool _, AzureObjectConfigDto? _) =>
            {
                created = name;
                var config = Config(workload);
                config.AzureContainerName = name;
                return Task.FromResult(new CreateObjectStorageRequestDto
                {
                    Name = "storage",
                    Default = true,
                    Config = new ObjectStorageConfigDto { AzureObjectConfig = config }
                });
            });
        var encryption = new EncryptionHelper();
        var storage = new ObjectStorageBusiness(context, encryption, file.Object);
        var events = new Mock<IEventBusiness>();
        var stop = new InvalidOperationException("stop after storage creation");
        events.Setup(x => x.CreateEvent(1, 1, It.IsAny<long?>(), It.IsAny<CreateEventRequestDto>(), 1))
            .ThrowsAsync(stop);
        var business = new ProjectBusiness(context, NullLogger<ProjectBusiness>.Instance,
            Mock.Of<IClassBusiness>(), Mock.Of<IRoleBusiness>(), Mock.Of<IDataSourceBusiness>(), storage,
            events.Object, Mock.Of<IOrganizationBusiness>(), Mock.Of<INotificationBusiness>(),
            file.Object, Mock.Of<IFileBusinessFactory>());
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            business.CreateProject(1, 1, new CreateProjectRequestDto { Name = "project" }));
        Assert.Same(stop, actual);
        var project = await context.Projects.AsNoTracking().SingleAsync();
        var saved = await context.ObjectStorages.AsNoTracking().SingleAsync(x => x.Id == project.DefaultObjectStorageId);
        var configSaved = encryption.DeserializeAndDecrypt<ObjectStorageConfigDto>(saved.ConfigEncrypted).AzureObjectConfig!;
        Assert.Equal(created, configSaved.AzureContainerName);
        Assert.Equal(workload ? AzureBlobClientFactory.WorkloadIdentity : null, configSaved.AuthenticationMode);
        Assert.Equal(workload ? null : "UseDevelopmentStorage=true", configSaved.AzureConnectionString);
        file.Verify(x => x.CreateContainer(1, It.IsAny<string>(), null, true, false, null), Times.Once);
        file.VerifyNoOtherCalls();
    }
}
