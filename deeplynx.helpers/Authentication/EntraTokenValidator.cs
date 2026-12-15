using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace deeplynx.helpers;

public static class EntraTokenValidator
{
    public const string AuthenticationType = "DeepLynx.Entra";

    public static ClaimsPrincipal Validate(string token, EntraAuthenticationSettings settings,
        IEnumerable<SecurityKey> signingKeys)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = settings.Issuer,
            ValidateIssuer = true,
            ValidAudience = settings.Audience,
            ValidateAudience = true,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            AudienceValidator = (audiences, _, _) => audiences != null &&
                audiences.SequenceEqual(new[] { settings.Audience }, StringComparer.Ordinal),
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            RequireSignedTokens = true,
            ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
            AuthenticationType = AuthenticationType
        }, out _);

        var tenant = SingleGuid(principal, "tid");
        _ = SingleGuid(principal, "oid");
        if (tenant != settings.TenantId || principal.FindFirst("ver")?.Value != "2.0")
            throw new SecurityTokenValidationException("Only home-tenant v2 user access tokens are allowed");
        if (!principal.FindAll("roles").Any(c => c.Value == settings.RequiredRole) ||
            !principal.FindAll("scp").SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Contains(settings.RequiredScope, StringComparer.Ordinal) ||
            principal.FindFirst("idtyp")?.Value == "app")
            throw new SecurityTokenValidationException("Assigned user role and delegated API scope required");

        return principal;
    }

    public static Guid SingleGuid(ClaimsPrincipal principal, string claim)
    {
        var values = principal.FindAll(claim).ToArray();
        if (values.Length != 1 || !Guid.TryParse(values[0].Value, out var value) || value == Guid.Empty)
            throw new SecurityTokenValidationException($"Exactly one valid {claim} is required");
        return value;
    }

    public static string IdentityKey(ClaimsPrincipal principal) =>
        $"entra:{SingleGuid(principal, "tid"):D}:{SingleGuid(principal, "oid"):D}";
}
