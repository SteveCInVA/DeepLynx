# DeepLynx Entra pilot registrations

`mainTemplate.bicep` calls `entraApplications.bicep` as a local Bicep module,
so Azure infrastructure and the Entra registrations are submitted together by
one resource-group deployment. The module uses the same resource-group
deployment scope as its parent. This ARM deployment scope does **not** make the
Entra application objects resource-group resources: they are tenant directory
objects and will not be removed when the infrastructure resource group is
deleted.

This follows Microsoft's
[Graph Bicep quickstart](https://learn.microsoft.com/en-us/graph/templates/bicep/quickstart-create-bicep-interactive-mode),
which demonstrates Graph resources deployed with `az deployment group create`.
The separate tenant-scope method is for Graph-only templates in tenants without
an Azure subscription
([Microsoft documentation](https://learn.microsoft.com/en-us/graph/templates/bicep/how-to-deploy-without-azure-sub)).
It is not needed for this integrated deployment. A local Bicep module is used,
not a Template Spec or manually authored `templateLink`.

The template creates:

- Single-tenant (`AzureADMyOrg`) confidential web/UI and API registrations with
  stable client-generated `uniqueName` keys.
- A v2-token API exposing the delegated `DeepLynx.Access` scope and identifying
  its audience as the API application/client ID.
- The `DeepLynx.User` user-only app role on both registrations.
- A service principal for each registration with assignment required, and a
  direct assignment of that role to every supplied pilot user object ID on both
  service principals.
- The UI registration's delegated permission request for only the API scope.
- An optional tenant-wide admin-consent grant for only that UI-to-API scope.
  Consent is **off by default** and requires an explicit deployment parameter.

The only redirect URI configured by default is the Auth.js callback used by the
current UI provider: `http://localhost:3000/api/auth/callback/microsoft-entra-id`.
An optional exact HTTPS callback can be added with
`entraAdditionalHttpsRedirectUri`; leave it empty for the localhost pilot.
Do not use wildcard redirect URIs.

## Validate locally (does not deploy)

From `D:\DeepLynx`:

```powershell
az bicep build --file .\deployment\src\entraApplications.bicep
az bicep build --file .\deployment\src\mainTemplate.bicep
```

The Graph type package is pinned in `bicepconfig.json` to the documented v1.0
package `br:mcr.microsoft.com/bicep/extensions/microsoftgraph/v1.0:1.0.0`.
The root build also compiles its local modules.
Microsoft documents Bicep 0.36.1 as the minimum; the local CLI must meet that
minimum. Builds compile templates only and do not write to Azure or Microsoft
Graph.

## Single resource-group deployment

This is operator guidance, **not an authorization to deploy**. Sign in
interactively to the approved home tenant and select the subscription containing
the already-created target resource group. Verify the subscription tenant matches
the approved home tenant. No tenant-root Azure deployment permission is required
just for the Graph module.

The single `az deployment group create` submits `mainTemplate.bicep`, which in
turn deploys the Entra module and infrastructure. Existing infrastructure
parameters are required in addition to the Entra inputs.

`entraPilotUserObjectIds` is a required array of approved **native member user
object IDs** from the home tenant, including the initial administrator. This
repository contains no pilot user IDs. Do not include external users or B2B
guests. `grantApiAdminConsent` defaults to `false`; set it to `true` only after
an authorized administrator explicitly approves consent. The optional exact
HTTPS callback is passed through `entraAdditionalHttpsRedirectUri`.

Create `C:\Secure\deeplnx.parameters.json` outside the repository, first
restricting the directory and file ACLs to authorized operators. The file
contains the PostgreSQL administrator password: obtain it through an approved
protected channel, never commit the file, and securely remove it after
deployment according to your organization's policy. Do not pass the password
on the command line.

Use the following ARM parameter file as a starting point. Replace every
placeholder with an approved value; `192.0.2.0/24` is a documentation-only
CIDR and must be replaced with approved public IPv4 CIDRs. Use the approved
home tenant ID for `aksTenantId`. Other root parameters have defaults and may
be omitted.

```json
{
  "$schema": "https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#",
  "contentVersion": "1.0.0.0",
  "parameters": {
    "location": { "value": "<azure-region>" },
    "aksAdminObjectId": { "value": "<aks-admin-object-id>" },
    "aksAdminPrincipalType": { "value": "User" },
    "aksTenantId": { "value": "<approved-home-tenant-id>" },
    "aksAdminAuthorizedCidrs": { "value": ["192.0.2.0/24"] },
    "postgresAdministratorLogin": { "value": "<postgres-admin-login>" },
    "postgresAdministratorPassword": { "value": "<postgres-admin-password>" },
    "allowStorageSharedKeyAccess": { "value": false },
    "entraPilotUserObjectIds": { "value": ["<approved-native-member-user-object-id>"] }
  }
}
```

Set `aksAdminPrincipalType` to `User`, `Group`, or `ServicePrincipal` to
match the administrator object. `grantApiAdminConsent` defaults to `false`.
Only if an authorized administrator approves consent, add
`"grantApiAdminConsent": { "value": true }` to the `parameters` object,
separated from the preceding entry by a comma.

`allowStorageSharedKeyAccess` defaults to `false`. The current pilot uses the
legacy storage connection-string path, so explicitly set it to `true` for
every pilot deployment; omitting it in a later deployment disables Shared Key.
This setting does not enable public access. Keep the storage connection string
out of this file and provision it separately through Key Vault.

```powershell
$tenantId = '<approved-home-tenant-id>'
$subscription = '<subscription-in-that-tenant>'
$resourceGroup = '<existing-target-resource-group>'
$parameterFile = 'C:\Secure\deeplnx.parameters.json'

az login --tenant $tenantId
az account set --subscription $subscription
az account show --query "{tenant:tenantId, subscription:id}" --output json
# Confirm the tenant and subscription before proceeding.
az deployment group create `
  --resource-group $resourceGroup `
  --template-file .\deployment\src\mainTemplate.bicep `
  --parameters "@$parameterFile"
```

## Deployment authorization

The deployment identity needs normal Azure RBAC rights to deploy the
resource-group template, including permission to create the role assignments
declared by the infrastructure modules at their target scopes. There is **no
tenant-root `Microsoft.Resources/deployments/*` requirement just for the Graph
module**. Azure RBAC does not grant Microsoft Graph permissions.

The interactive deployment identity's Microsoft Graph delegated permissions
must be consented for the signed-in operator:

* `Application.ReadWrite.All` to create/update the registrations and service
  principals.
* `AppRoleAssignment.ReadWrite.All` plus `Application.Read.All` to assign user
  roles.
* `DelegatedPermissionGrant.ReadWrite.All` only when requesting the optional
  admin-consent grant.

The operator also needs an Entra directory role authorized to manage app
registrations/service principals and assign users (for example, Cloud
Application Administrator or Application Administrator). If requesting the
optional tenant-wide consent grant for this custom API scope, the consenting
operator must also be authorized to grant tenant-wide consent (for example,
Cloud Application Administrator, Application Administrator, Privileged Role
Administrator, or Global Administrator). The Graph delegated permissions
themselves must be admin-consented as required by tenant policy. Confirm the
tenant's current permission and role policies before deployment. Azure RBAC,
Graph permissions, and Entra directory roles are separate prerequisites;
subscription Owner alone does not grant Graph rights. Do not grant a runtime
identity broad app-only `Directory.ReadWrite.All` or `Application.ReadWrite.All`.

After deployment, verify the `entraTenantId` output matches the approved home
tenant before using any output. If explicitly enabled, consent is an
`AllPrincipals` grant scoped to the UI client, this API service principal, and
only the `DeepLynx.Access` API scope. It grants no consent to Microsoft Graph or
any other API.

Provision a confidential-client credential for the UI in a separate, approved
secret-management step. Store it directly in Key Vault through a protected
channel and configure the UI's server-only `ENTRA_CLIENT_SECRET` from that
vault. This template does not create, display, or output a client secret or
`passwordCredentials`. Prefer a certificate if the application runtime is
updated to support it.

Map the checked root-template outputs to runtime configuration:

| Runtime setting | Root-template output / value |
| --- | --- |
| `ENTRA_TENANT_ID` (UI and API) | `entraTenantId` |
| `ENTRA_CLIENT_ID` (UI) | `entraUiClientId` |
| `ENTRA_CLIENT_SECRET` (UI only) | Separately provisioned Key Vault secret |
| `ENTRA_API_SCOPE` (UI) | `entraApiScopeUri` |
| `ENTRA_API_AUDIENCE` (API) | `entraApiAudience` |
| `ENTRA_REQUIRED_SCOPE` (API) | `entraApiScopeValue` |
| `ENTRA_REQUIRED_ROLE` (UI and API) | `entraRequiredRole` |
| UI callback | `entraUiRedirectUris` |
| `ENTRA_ENABLED` (UI and API) | Set `true` only after deployment, consent, assignments, and secret are verified |

## Important lifecycle and safety limits

- The Graph extension documents `uniqueName` as the application upsert key and
  the role-assignment properties as an idempotency key. A repeat deployment
  with the same IDs and values updates/reuses these objects; API propagation
  delays can require retrying the same deployment.
- The required user-ID array is an allow-list for creation of assignments, not
  a reconciliation/deletion mechanism. Removing an ID from a later parameter
  array does **not** revoke an existing assignment. Explicitly revoke both UI
  and API app-role assignments through an authorized Entra administration
  process when removing a pilot user. Verify assignment removal in Entra.
- The template cannot validate that a supplied object ID belongs to an enabled,
  native member rather than a guest. The deployment operator must verify each
  ID in the approved home tenant and exclude guests; only assign the approved
  pilot users.
- `grantApiAdminConsent=false` leaves consent ungranted. If enabled,
  `oauth2PermissionGrants` models a tenant-wide (`AllPrincipals`) grant scoped
  to this UI client, this API service principal, and only `DeepLynx.Access`.
  Revoke consent explicitly if it is no longer approved; removing or changing
  the parameter does not guarantee deletion of a pre-existing grant.
- Deleting the Azure resource group does not delete these tenant-level
  application objects, service principals, assignments, or consent grants.
  Clean them up separately through an authorized Entra process after checking
  owners, other clients, and live dependencies.
- The Microsoft Graph Bicep extension documentation currently marks the
  extension preview. Review the current Microsoft preview terms and support
  status before production use. Bicep compilation validates local syntax and
  resource types only; it does not prove deployment permissions, tenant policy,
  consent, assignments, or Entra runtime behavior.
