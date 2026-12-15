# Entra home-tenant pilot authentication

Entra is **off by default**. The resource-group deployment root calls the
Microsoft Graph Bicep module
[`deployment/src/entraApplications.bicep`](../deployment/src/entraApplications.bicep)
to define the two pilot registrations, service principals, role assignments,
API scope, and optional consent; it has **not** been deployed by this change. Follow
[`deployment/src/README.md`](../deployment/src/README.md) for the single
resource-group deployment, Graph prerequisites, and secure credential
provisioning. The deployment scope does not change the fact that the Entra
objects live in the tenant directory and outlast resource-group deletion.
Supply settings through deployment runtime configuration and the secret store,
not checked-in files. Keep both authentication bypass flags false in deployment.
Backend bypass throws outside Development/Test/Testing; production Next.js
builds/startup reject frontend bypass and client/server bypass branches only
operate in development/test. Use `next dev` for local bypass.

## Required operator setup (before enabling)

1. Deploy the existing `mainTemplate.bicep` once at resource-group scope as
   documented in [`deployment/src/README.md`](../deployment/src/README.md). Its
   Entra module uses the active subscription's tenant and requires
   `entraPilotUserObjectIds` from that approved home tenant, including the
   initial administrator; provide no guest or external-user IDs. The template
   sets `AzureADMyOrg` and does not support `common`, `organizations`, or
   multitenant sign-in.
2. The Bicep defaults expose the API's v2 access tokens, delegated
   `DeepLynx.Access` scope, and `DeepLynx.User` role on both applications.
   Configure API `ENTRA_REQUIRED_SCOPE` with the short scope value and UI
   `ENTRA_API_SCOPE` with the full scope URI returned by Bicep. The UI registration
   requests only this API scope; it does not request Microsoft Graph as an API
   credential. Tenant-wide consent is a separate, explicit parameter in the
   same deployment, off by default, and scoped to this UI, this API, and this
   one scope.
3. Both enterprise app service principals require assignment. Bicep assigns the
   user-only `DeepLynx.User` role to each supplied user object ID on **both**
   registrations. The administrator must be among those IDs; bootstrap does not
   bypass assignments. Removing a user ID from a later deployment does not revoke
   an existing assignment; revoke it explicitly in Entra. Verify native-member
   status and role assignments in the approved tenant.
4. The pilot callback is
   `http://localhost:3000/api/auth/callback/microsoft-entra-id`. For a future
   deployed UI, pass its exact HTTPS callback through
   `entraAdditionalHttpsRedirectUri`; do not use wildcard URIs. Set server-only
   UI `ENTRA_CLIENT_ID`, `ENTRA_CLIENT_SECRET` from the web registration and
   secret store, and the normal `NEXTAUTH_URL` and `NEXTAUTH_SECRET`. The secret
   must be provisioned separately into Key Vault; never place it in Bicep
   parameters, outputs, or source control. The provider requests
   `openid profile email offline_access` plus the API scope. Ensure contact email
   or an email-like `preferred_username` is emitted.
5. Set `ENTRA_TENANT_ID` on both services to the approved home directory GUID
   supplied by the pilot owner. Set API `ENTRA_API_AUDIENCE` to the exact `aud`
   issued for that API (normally its application/client GUID for v2 tokens).
   Do not substitute the web client ID, Graph audience, or a wildcard.
6. On the backend only, optionally set `ENTRA_INITIAL_ADMIN_OBJECT_ID` to the
   approved initial administrator's **user object GUID in that home directory**.
   The tenant/object pair, never email, controls initial sysadmin creation.
   No identifiers supplied for this pilot are embedded in the repository.
7. After assignments/consent are verified, set `ENTRA_ENABLED=true` on both
   services. Required missing/invalid settings fail startup/sign-in closed.
   Leave existing Okta and HS256/API-token configuration in place.

## Validation and identity behavior

The API retrieves cached signing metadata only from the configured public-cloud
home tenant's v2 endpoint. It requires RS256 signature, expiration/lifetime, exact
issuer and API audience (including trailing slash), one valid `tid` and `oid`,
v2 token version, the configured role, and delegated scope. App-only tokens,
ID tokens, unassigned users and all other tenant issuers are rejected.
Sovereign cloud and v1 issuers are not supported by this pilot.

The UI validates home-tenant OIDC sign-in and requires its assigned app role.
Its refresh requests use only the configured tenant endpoint and request the API
scope. The API independently enforces its assignment/scope policy on every call,
including calls made with refreshed access tokens. Role/assignment revocation is
effective for already-issued tokens at token expiry, not instantaneously.

Entra identity is stored in existing `users.sso_id` as
`entra:<tenant-guid>:<object-guid>`; no schema migration is necessary. Email is
contact data, not an account lookup/linking or elevation mechanism. A conflicting
email fails authentication; an operator must explicitly review/migrate the existing
account, memberships and API keys rather than silently linking it. Legacy Okta
provisioning cannot overwrite an Entra mapping. Existing valid API keys belonging
to an Entra user continue working without changing that mapping or bootstrapping
privileges from `SUPERUSER_EMAIL`.

Entra creates no default-organization membership. Existing inactive/archived or
ambiguous identity mappings are rejected. Only newly created configured bootstrap
identity receives initial sysadmin; existing users are not re-elevated on login.
After first login, the administrator must explicitly grant organization/project
memberships. Remove the bootstrap setting after successful creation if desired.
Okta's existing email/bootstrap/default-organization behavior remains unchanged
except cross-provider collisions are refused.

## Pilot acceptance checks

Run focused `EntraAuthenticationTests` and UI `entra-auth.spec.ts`. With real
registrations, manually verify assigned home-user sign-in, API calls and refresh;
unassigned home-user rejection; external-tenant rejection; wrong-resource/Graph
and ID-token rejection; email collision rejection; administrator bootstrap; and
existing Okta and issued HS256 API-token login. No live Entra end-to-end validation
is possible until registrations, secrets, consent and assignments are supplied.
