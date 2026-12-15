using System.Security.Claims;
using deeplynx.datalayer.Models;
using deeplynx.models;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace deeplynx.helpers;

public static class EntraUserProvisioner
{
    public static async Task<User> EnsureUserAsync(DeeplynxContext db, ClaimsPrincipal principal,
        EntraAuthenticationSettings settings)
    {
        var key = EntraTokenValidator.IdentityKey(principal);
        var matches = await db.Users.Where(u => u.SsoId == key).Take(2).ToListAsync();
        var user = ResolveIdentity(matches, key);
        var email = (principal.FindFirst("email")?.Value ?? principal.FindFirst("preferred_username")?.Value)
            ?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw new SecurityTokenValidationException("An email contact claim is required");

        // Email is unique in the existing schema. Conflicts require an explicit operator migration, never linking.
        var existingId = user?.Id ?? 0;
        if (await db.Users.AnyAsync(u => u.Email.ToLower() == email && u.Id != existingId))
            throw new SecurityTokenValidationException("Email is already attached to another identity");

        if (user == null)
        {
            user = CreateUser(principal, settings, email);
            db.Users.Add(user);
        }
        else
        {
            user.Email = email;
            user.Name = principal.FindFirst("name")?.Value ?? email;
        }

        user.LastLogin = DateTime.SpecifyKind(DateTime.UtcNow, DateTimeKind.Unspecified);
        await db.SaveChangesAsync();
        // Organization access is granted separately by an administrator.
        return user;
    }

    public static User? ResolveIdentity(IEnumerable<User> matches, string key)
    {
        var users = matches.Where(u => u.SsoId == key).ToArray();
        if (users.Length > 1)
            throw new SecurityTokenValidationException("Ambiguous Entra identity mapping");
        var user = users.SingleOrDefault();
        if (user != null && (!user.IsActive || user.IsArchived))
            throw new SecurityTokenValidationException("User is disabled");
        return user;
    }

    public static User CreateUser(ClaimsPrincipal principal, EntraAuthenticationSettings settings, string email)
    {
        if (EntraTokenValidator.SingleGuid(principal, "tid") != settings.TenantId)
            throw new SecurityTokenValidationException("Wrong tenant");
        var key = EntraTokenValidator.IdentityKey(principal);
        return new User
        {
            Name = principal.FindFirst("name")?.Value ?? email,
            Email = email,
            Username = key,
            SsoId = key,
            AccountType = AccountType.Standard,
            IsActive = true,
            IsArchived = false,
            IsSysAdmin = EntraTokenValidator.SingleGuid(principal, "oid") == settings.InitialAdminObjectId
        };
    }
}
