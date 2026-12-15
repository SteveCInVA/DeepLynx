using Microsoft.Extensions.Configuration;
using Npgsql;

[CollectionDefinition("Postgres environment", DisableParallelization = true)]
public class PostgresEnvironmentCollection;

[Collection("Postgres environment")]
public class ConnectionStringsProviderTests : IDisposable
{
    private readonly Dictionary<string, string?> _originalEnvironment = new();
    private readonly IConfiguration _configuration = new ConfigurationBuilder().Build();

    public ConnectionStringsProviderTests()
    {
        SetEnvironment("POSTGRES_USER", "test-user");
        SetEnvironment("POSTGRES_PASSWORD", "test;password");
        SetEnvironment("POSTGRES_DB_NAME", "test-db");
        SetEnvironment("POSTGRES_DB_HOST", "test.postgres.database.azure.com");
        SetEnvironment("POSTGRES_PORT", "5432");
        SetEnvironment("POSTGRES_SSL_MODE", null);
    }

    [Fact]
    public void UsesCertificateVerificationAndEscapesCredentials()
    {
        Environment.SetEnvironmentVariable("POSTGRES_SSL_MODE", "VerifyFull");

        var result = new NpgsqlConnectionStringBuilder(
            ConnectionStringsProvider.GetPostgresConnectionString(_configuration));

        Assert.Equal(SslMode.VerifyFull, result.SslMode);
        Assert.Equal("test;password", result.Password);
    }

    [Fact]
    public void LeavesDefaultSslModeUnchangedWhenNotConfigured()
    {
        var result = new NpgsqlConnectionStringBuilder(
            ConnectionStringsProvider.GetPostgresConnectionString(_configuration));

        Assert.Equal(new NpgsqlConnectionStringBuilder().SslMode, result.SslMode);
    }

    [Fact]
    public void RejectsUnknownSslMode()
    {
        Environment.SetEnvironmentVariable("POSTGRES_SSL_MODE", "not-a-mode");

        Assert.Throws<InvalidOperationException>(
            () => ConnectionStringsProvider.GetPostgresConnectionString(_configuration));
    }

    private void SetEnvironment(string name, string? value)
    {
        _originalEnvironment[name] = Environment.GetEnvironmentVariable(name);
        Environment.SetEnvironmentVariable(name, value);
    }

    public void Dispose()
    {
        foreach (var (name, value) in _originalEnvironment)
            Environment.SetEnvironmentVariable(name, value);
    }
}
