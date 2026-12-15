targetScope = 'resourceGroup'

extension microsoftGraphV1

@description('Object IDs of native member users in the approved home tenant who may use the pilot. Include every approved pilot user and the initial administrator; do not include guests.')
@minLength(1)
param entraPilotUserObjectIds string[]

@description('Explicitly grant tenant-wide admin consent for only the UI application to the DeepLynx API delegated scope. Requires an appropriately authorized deployment identity. Defaults to no consent.')
param grantApiAdminConsent bool = false

@description('Optional additional exact HTTPS Auth.js callback URI for a future deployed UI. Leave empty for the localhost-only pilot.')
@maxLength(2048)
param entraAdditionalHttpsRedirectUri string = ''

@description('Delegated permission value exposed by the API.')
param entraApiScopeValue string = 'DeepLynx.Access'

@description('User app-role value required on both the UI ID token and API access token.')
param entraUserRoleValue string = 'DeepLynx.User'

var uiUniqueName = 'deeplnx-entra-ui-pilot-v1'
var apiUniqueName = 'deeplnx-entra-api-pilot-v1'
var uiPilotRedirectUri = 'http://localhost:3000/api/auth/callback/microsoft-entra-id'
var uiRedirectUris = empty(entraAdditionalHttpsRedirectUri)
  ? [uiPilotRedirectUri]
  : [
      uiPilotRedirectUri
      entraAdditionalHttpsRedirectUri
    ]
var apiScopeId = guid(apiUniqueName, entraApiScopeValue)
var apiUserRoleId = guid(apiUniqueName, entraUserRoleValue)
var uiUserRoleId = guid(uiUniqueName, entraUserRoleValue)
var apiIdentifierUri = 'api://${tenant().tenantId}/deeplnx-api-pilot-v1'

resource apiRegistration 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: apiUniqueName
  displayName: 'DeepLynx API (pilot)'
  description: 'Single-tenant DeepLynx API registration for the assigned-user pilot.'
  signInAudience: 'AzureADMyOrg'
  identifierUris: [
    apiIdentifierUri
  ]
  api: {
    requestedAccessTokenVersion: 2
    oauth2PermissionScopes: [
      {
        id: apiScopeId
        isEnabled: true
        type: 'Admin'
        value: entraApiScopeValue
        adminConsentDisplayName: 'Access DeepLynx'
        adminConsentDescription: 'Allow the DeepLynx UI to call the DeepLynx API as the signed-in user.'
        userConsentDisplayName: 'Access DeepLynx'
        userConsentDescription: 'Allow the DeepLynx UI to call the DeepLynx API as you.'
      }
    ]
  }
  appRoles: [
    {
      id: apiUserRoleId
      allowedMemberTypes: [
        'User'
      ]
      displayName: 'DeepLynx User'
      description: 'Assigned users authorized to call the DeepLynx API.'
      isEnabled: true
      value: entraUserRoleValue
    }
  ]
}

resource uiRegistration 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uiUniqueName
  displayName: 'DeepLynx UI (pilot)'
  description: 'Single-tenant confidential web application registration for the assigned-user pilot.'
  signInAudience: 'AzureADMyOrg'
  web: {
    redirectUris: uiRedirectUris
    implicitGrantSettings: {
      enableAccessTokenIssuance: false
      enableIdTokenIssuance: false
    }
  }
  requiredResourceAccess: [
    {
      resourceAppId: apiRegistration.appId
      resourceAccess: [
        {
          id: apiScopeId
          type: 'Scope'
        }
      ]
    }
  ]
  appRoles: [
    {
      id: uiUserRoleId
      allowedMemberTypes: [
        'User'
      ]
      displayName: 'DeepLynx User'
      description: 'Assigned users authorized to sign in to the DeepLynx UI.'
      isEnabled: true
      value: entraUserRoleValue
    }
  ]
}

resource apiServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: apiRegistration.appId
  accountEnabled: true
  appRoleAssignmentRequired: true
}

resource uiServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: uiRegistration.appId
  accountEnabled: true
  appRoleAssignmentRequired: true
}

resource apiUserAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for userObjectId in entraPilotUserObjectIds: {
  appRoleId: apiUserRoleId
  principalId: userObjectId
  resourceDisplayName: apiServicePrincipal.displayName
  resourceId: apiServicePrincipal.id
}]

resource uiUserAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for userObjectId in entraPilotUserObjectIds: {
  appRoleId: uiUserRoleId
  principalId: userObjectId
  resourceDisplayName: uiServicePrincipal.displayName
  resourceId: uiServicePrincipal.id
}]

resource uiApiAdminConsent 'Microsoft.Graph/oauth2PermissionGrants@v1.0' = if (grantApiAdminConsent) {
  clientId: uiServicePrincipal.id
  consentType: 'AllPrincipals'
  resourceId: apiServicePrincipal.id
  scope: entraApiScopeValue
}

output entraTenantId string = tenant().tenantId
output entraUiClientId string = uiRegistration.appId
output entraApiClientId string = apiRegistration.appId
output entraApiAudience string = apiRegistration.appId
output entraApiScopeUri string = '${apiIdentifierUri}/${entraApiScopeValue}'
output entraApiScopeValue string = entraApiScopeValue
output entraRequiredRole string = entraUserRoleValue
output entraUiRedirectUris array = uiRedirectUris
