using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using deeplynx.datalayer.Models;
using deeplynx.helpers;
using Microsoft.IdentityModel.Tokens;

namespace deeplynx.tests.Middleware;

public class EntraAuthenticationTests : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _objectId = Guid.NewGuid();
    private EntraAuthenticationSettings Settings => new(_tenant, "test-api", "Pilot.User", "access", _objectId);
    private RsaSecurityKey Key => new(_rsa) { KeyId = "test-key" };

    private string Token(string? issuer = null, string? audience = null, Guid? tenant = null,
        bool assigned = true, bool delegated = true, bool includeOid = true, bool expired = false)
    {
        var claims = new List<Claim>
        {
            new("tid", (tenant ?? _tenant).ToString()),
            new("ver", "2.0"),
            new("email", "contact@example.test")
        };
        if (includeOid) claims.Add(new Claim("oid", _objectId.ToString()));
        if (assigned) claims.Add(new Claim("roles", "Pilot.User"));
        if (delegated) claims.Add(new Claim("scp", "other access"));
        var jwt = new JwtSecurityToken(issuer ?? Settings.Issuer, audience ?? Settings.Audience, claims,
            DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddMinutes(expired ? -10 : 10),
            new SigningCredentials(Key, SecurityAlgorithms.RsaSha256));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    private ClaimsPrincipal Validate(string token) => EntraTokenValidator.Validate(token, Settings, new[] { Key });

    [Fact]
    public void AssignedHomeUser_IsAuthenticatedWithImmutableIdentity()
    {
        var user = Validate(Token());
        Assert.True(user.Identity!.IsAuthenticated);
        Assert.Equal($"entra:{_tenant:D}:{_objectId:D}", EntraTokenValidator.IdentityKey(user));
    }

    [Fact]
    public void WrongTenantClaim_IsRejectedEvenWithHomeIssuer()
    {
        Assert.Throws<SecurityTokenValidationException>(() => Validate(Token(tenant: Guid.NewGuid())));
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/organizations/v2.0")]
    [InlineData("https://login.microsoftonline.com.evil.example/v2.0")]
    [InlineData("https://attacker.example")]
    public void WrongIssuer_IsRejected(string issuer)
    {
        Assert.Throws<SecurityTokenInvalidIssuerException>(() => Validate(Token(issuer: issuer)));
    }

    [Fact]
    public void OtherTenantIssuer_IsRejected()
    {
        Assert.Throws<SecurityTokenInvalidIssuerException>(() =>
            Validate(Token(issuer: $"https://login.microsoftonline.com/{Guid.NewGuid():D}/v2.0")));
    }

    [Theory]
    [InlineData("other-api")]
    [InlineData("test-api/")]
    public void WrongAudience_IsRejected(string audience)
    {
        Assert.Throws<SecurityTokenInvalidAudienceException>(() => Validate(Token(audience: audience)));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void MissingAssignmentScopeOrObjectId_IsRejected(bool assigned, bool delegated, bool oid)
    {
        Assert.Throws<SecurityTokenValidationException>(() =>
            Validate(Token(assigned: assigned, delegated: delegated, includeOid: oid)));
    }

    [Fact]
    public void ExpiredToken_IsRejected()
    {
        Assert.Throws<SecurityTokenExpiredException>(() => Validate(Token(expired: true)));
    }

    [Fact]
    public void WrongSignature_IsRejected()
    {
        using var otherRsa = RSA.Create(2048);
        Assert.ThrowsAny<SecurityTokenException>(() => EntraTokenValidator.Validate(Token(), Settings,
            new[] { new RsaSecurityKey(otherRsa) { KeyId = "test-key" } }));
    }

    [Fact]
    public void EmailCollision_DoesNotResolveOrElevateExistingAccount()
    {
        var principal = Validate(Token());
        var legacy = new User { Email = "contact@example.test", SsoId = "okta-id", IsSysAdmin = true };
        var key = EntraTokenValidator.IdentityKey(principal);
        Assert.Null(EntraUserProvisioner.ResolveIdentity(new[] { legacy }, key));
        Assert.Equal("okta-id", legacy.SsoId);
    }

    [Fact]
    public void ChangedContactEmail_StillResolvesOnlyByTenantAndObject()
    {
        var key = EntraTokenValidator.IdentityKey(Validate(Token()));
        var user = new User { Email = "old@example.test", SsoId = key, IsActive = true };
        Assert.Same(user, EntraUserProvisioner.ResolveIdentity(new[] { user }, key));
    }

    [Fact]
    public void DisabledOrAmbiguousIdentity_IsRejected()
    {
        var key = EntraTokenValidator.IdentityKey(Validate(Token()));
        Assert.Throws<SecurityTokenValidationException>(() =>
            EntraUserProvisioner.ResolveIdentity(new[] { new User { SsoId = key } }, key));
        var user = new User { SsoId = key, IsActive = true };
        Assert.Throws<SecurityTokenValidationException>(() =>
            EntraUserProvisioner.ResolveIdentity(new[] { user, user }, key));
    }

    [Fact]
    public void BootstrapAdmin_RequiresConfiguredObjectAndTenant_NotEmail()
    {
        var principal = Validate(Token());
        Assert.True(EntraUserProvisioner.CreateUser(principal, Settings, "any@example.test").IsSysAdmin);
        Assert.False(EntraUserProvisioner.CreateUser(principal,
            Settings with { InitialAdminObjectId = Guid.NewGuid() }, "contact@example.test").IsSysAdmin);
        Assert.False(EntraUserProvisioner.CreateUser(principal,
            Settings with { InitialAdminObjectId = null }, "contact@example.test").IsSysAdmin);
        Assert.Throws<SecurityTokenValidationException>(() => EntraUserProvisioner.CreateUser(principal,
            Settings with { TenantId = Guid.NewGuid() }, "contact@example.test"));
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Test", true)]
    [InlineData("Testing", true)]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("", false)]
    public void Bypass_IsRestrictedToLocalEnvironments(string environment, bool allowed)
    {
        if (allowed) LocalAuthenticationPolicy.Validate(true, environment);
        else Assert.Throws<InvalidOperationException>(() => LocalAuthenticationPolicy.Validate(true, environment));
        LocalAuthenticationPolicy.Validate(false, environment);
    }

    public void Dispose() => _rsa.Dispose();
}
