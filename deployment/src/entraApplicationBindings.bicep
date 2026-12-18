targetScope = 'resourceGroup'

extension microsoftGraphV1

@description('Object IDs of native member users in the approved home tenant who may use the pilot.')
@minLength(1)
param entraPilotUserObjectIds string[]

@description('Explicitly grant tenant-wide admin consent for only the UI application to the DeepLynx API delegated scope.')
param grantApiAdminConsent bool = false

var uiUniqueName = 'deeplnx-entra-ui-pilot-v1'
var apiUniqueName = 'deeplnx-entra-api-pilot-v1'
var apiUserRoleId = guid(apiUniqueName, 'DeepLynx.User')
var uiUserRoleId = guid(uiUniqueName, 'DeepLynx.User')

@description('Application/client ID of the DeepLynx API registration.')
@minLength(36)
@maxLength(36)
param entraApiClientId string

@description('Application/client ID of the DeepLynx UI registration.')
@minLength(36)
@maxLength(36)
param entraUiClientId string

@description('Object ID of the DeepLynx API service principal.')
@minLength(36)
@maxLength(36)
param apiServicePrincipalId string

@description('Object ID of the DeepLynx UI service principal.')
@minLength(36)
@maxLength(36)
param uiServicePrincipalId string

resource apiUserAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for userObjectId in entraPilotUserObjectIds: {
  appRoleId: apiUserRoleId
  principalId: userObjectId
  resourceDisplayName: 'DeepLynx API (pilot)'
  resourceId: apiServicePrincipalId
}]

resource uiUserAssignments 'Microsoft.Graph/appRoleAssignedTo@v1.0' = [for userObjectId in entraPilotUserObjectIds: {
  appRoleId: uiUserRoleId
  principalId: userObjectId
  resourceDisplayName: 'DeepLynx UI (pilot)'
  resourceId: uiServicePrincipalId
}]

resource uiApiAdminConsent 'Microsoft.Graph/oauth2PermissionGrants@v1.0' = if (grantApiAdminConsent) {
  clientId: uiServicePrincipalId
  consentType: 'AllPrincipals'
  resourceId: apiServicePrincipalId
  scope: 'DeepLynx.Access'
}

output entraTenantId string = tenant().tenantId
output entraUiClientId string = entraUiClientId
output entraApiClientId string = entraApiClientId
output entraApiAudience string = entraApiClientId
