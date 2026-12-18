targetScope = 'resourceGroup'

extension microsoftGraphV1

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

output entraApiScopeUri string = '${apiIdentifierUri}/${entraApiScopeValue}'
output entraApiScopeValue string = entraApiScopeValue
output entraRequiredRole string = entraUserRoleValue
output entraUiRedirectUris array = uiRedirectUris
