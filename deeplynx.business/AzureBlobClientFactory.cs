using System.Text.RegularExpressions;
using Azure.Identity;
using Azure.Storage.Blobs;
using deeplynx.models;

namespace deeplynx.business;

/// <summary>Creates Blob clients using the explicitly configured authentication mode.</summary>
public static class AzureBlobClientFactory
{
    public const string WorkloadIdentity = "WorkloadIdentity";
    public const string ConnectionString = "ConnectionString";
    public const string EndpointEnvironmentVariable = "AZURE_BLOB_SERVICE_ENDPOINT";

    public static bool IsWorkloadIdentity(AzureObjectConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (config.AuthenticationMode == null ||
            string.Equals(config.AuthenticationMode, ConnectionString, StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.Equals(config.AuthenticationMode, WorkloadIdentity, StringComparison.OrdinalIgnoreCase))
            return true;
        throw new ArgumentException("Unsupported Azure Blob authentication mode.");
    }

    public static void EnsureEnabled(AzureObjectConfigDto config)
    {
        if (IsWorkloadIdentity(config))
            throw new NotSupportedException(
                "Azure Blob workload identity is disabled until blob ownership and sensitivity can be verified.");
    }

    public static void ValidateConfiguration(AzureObjectConfigDto config, string? trustedEndpoint)
    {
        if (IsWorkloadIdentity(config))
        {
            if (!string.IsNullOrWhiteSpace(config.AzureConnectionString))
                throw new ArgumentException("Workload identity cannot be combined with a connection string.");
            GetTrustedEndpoint(trustedEndpoint);
        }
        else if (string.IsNullOrWhiteSpace(config.AzureConnectionString))
        {
            throw new ArgumentException("Azure connection string is null or empty.");
        }
    }

    public static BlobServiceClient CreateServiceClient(AzureObjectConfigDto config)
    {
        EnsureEnabled(config);
        var endpoint = Environment.GetEnvironmentVariable(EndpointEnvironmentVariable);
        ValidateConfiguration(config, endpoint);
        return IsWorkloadIdentity(config)
            ? new BlobServiceClient(GetTrustedEndpoint(endpoint), new WorkloadIdentityCredential())
            : new BlobServiceClient(config.AzureConnectionString!);
    }

    public static BlobContainerClient CreateContainerClient(AzureObjectConfigDto config)
    {
        if (string.IsNullOrWhiteSpace(config.AzureContainerName))
            throw new ArgumentException("Azure container name is null or empty.");
        return CreateServiceClient(config).GetBlobContainerClient(config.AzureContainerName);
    }

    private static Uri GetTrustedEndpoint(string? endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/" ||
            !Regex.IsMatch(uri.Host, @"^[a-z0-9]{3,24}\.blob\.core\.windows\.net$",
                RegexOptions.CultureInvariant))
            throw new InvalidOperationException("AZURE_BLOB_SERVICE_ENDPOINT must be an HTTPS Azure Blob account root endpoint.");
        return uri;
    }
}
