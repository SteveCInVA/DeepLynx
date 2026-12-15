namespace deeplynx.helpers;

public sealed record EntraAuthenticationSettings(
    Guid TenantId, string Audience, string RequiredRole, string RequiredScope, Guid? InitialAdminObjectId)
{
    public string Issuer => $"https://login.microsoftonline.com/{TenantId:D}/v2.0";
    public string MetadataAddress => $"{Issuer}/.well-known/openid-configuration";

    public static EntraAuthenticationSettings? FromEnvironment()
    {
        if (Environment.GetEnvironmentVariable("ENTRA_ENABLED") != "true")
            return null;

        string Required(string name) =>
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))
                ? Environment.GetEnvironmentVariable(name)!.Trim()
                : throw new InvalidOperationException($"{name} must be configured when Entra is enabled");

        var tenant = Guid.Parse(Required("ENTRA_TENANT_ID"));
        var adminValue = Environment.GetEnvironmentVariable("ENTRA_INITIAL_ADMIN_OBJECT_ID");
        Guid? admin = string.IsNullOrWhiteSpace(adminValue) ? null : Guid.Parse(adminValue);
        if (tenant == Guid.Empty || admin == Guid.Empty)
            throw new InvalidOperationException("Entra identity configuration cannot use empty GUIDs");

        return new EntraAuthenticationSettings(tenant, Required("ENTRA_API_AUDIENCE"),
            Required("ENTRA_REQUIRED_ROLE"), Required("ENTRA_REQUIRED_SCOPE"), admin);
    }
}
