using System.Security.Claims;
using deeplynx.datalayer.Models;
using deeplynx.helpers;
using deeplynx.models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace deeplynx.tests.Middleware;

[Collection("Test Suite Collection")]
public class EntraUserProvisioningTests : IntegrationTestBase
{
    private readonly Guid _tenant = Guid.NewGuid();
    private readonly Guid _objectId = Guid.NewGuid();
    private EntraAuthenticationSettings Settings => new(_tenant, "test-api", "Pilot.User", "access", _objectId);

    public EntraUserProvisioningTests(TestSuiteFixture fixture) : base(fixture) { }

    private ClaimsPrincipal Principal(string email) => new(new ClaimsIdentity(new[]
    {
        new Claim("tid", _tenant.ToString()),
        new Claim("oid", _objectId.ToString()),
        new Claim("email", email),
        new Claim("name", "Pilot user")
    }, EntraTokenValidator.AuthenticationType));

    [Fact]
    public async Task EmailCollision_FailsWithoutLinkingLegacyIdentity()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var legacy = new User
        {
            Email = email, Name = "Existing", Username = Guid.NewGuid().ToString(),
            SsoId = "legacy-id", AccountType = AccountType.Standard, IsActive = true, IsSysAdmin = true
        };
        Context.Users.Add(legacy);
        await Context.SaveChangesAsync();

        await Assert.ThrowsAsync<SecurityTokenValidationException>(() =>
            EntraUserProvisioner.EnsureUserAsync(Context, Principal(email), Settings));

        await Context.Entry(legacy).ReloadAsync();
        Assert.Equal("legacy-id", legacy.SsoId);
        Assert.True(legacy.IsSysAdmin);
        Assert.Single(await Context.Users.Where(u => u.Email == email).ToListAsync());
    }

    [Fact]
    public async Task BootstrapAndEmailChange_PreserveIdentityWithoutDefaultOrgOrReelevation()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var user = await EntraUserProvisioner.EnsureUserAsync(Context, Principal(email), Settings);
        Assert.True(user.IsSysAdmin);
        Assert.Equal(EntraTokenValidator.IdentityKey(Principal(email)), user.SsoId);
        Assert.False(await Context.OrganizationUsers.AnyAsync(ou => ou.UserId == user.Id));

        user.IsSysAdmin = false;
        await Context.SaveChangesAsync();
        var changedEmail = $"{Guid.NewGuid():N}@example.test";
        var again = await EntraUserProvisioner.EnsureUserAsync(Context, Principal(changedEmail), Settings);
        Assert.Equal(user.Id, again.Id);
        Assert.Equal(changedEmail, again.Email);
        Assert.False(again.IsSysAdmin);
    }

    [Fact]
    public async Task DisabledIdentity_IsNotReactivated()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var user = await EntraUserProvisioner.EnsureUserAsync(Context, Principal(email), Settings);
        user.IsActive = false;
        await Context.SaveChangesAsync();
        await Assert.ThrowsAsync<SecurityTokenValidationException>(() =>
            EntraUserProvisioner.EnsureUserAsync(Context, Principal(email), Settings));
        Assert.False(user.IsActive);
    }
}
