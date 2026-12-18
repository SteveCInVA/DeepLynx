targetScope = 'resourceGroup'

extension microsoftGraphV1

var uiUniqueName = 'deeplnx-entra-ui-pilot-v1'
var apiScopeId = guid('deeplnx-entra-api-pilot-v1', 'DeepLynx.Access')

@description('Application/client ID of the DeepLynx API registration.')
@minLength(36)
@maxLength(36)
param entraApiClientId string

@description('Application/client ID of the DeepLynx UI registration.')
@minLength(36)
@maxLength(36)
param entraUiClientId string

resource uiRegistrationPermission 'Microsoft.Graph/applications@v1.0' = {
  uniqueName: uiUniqueName
  displayName: 'DeepLynx UI (pilot)'
  requiredResourceAccess: [
    {
      resourceAppId: entraApiClientId
      resourceAccess: [
        {
          id: apiScopeId
          type: 'Scope'
        }
      ]
    }
  ]
}

resource apiServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: entraApiClientId
  accountEnabled: true
  appRoleAssignmentRequired: true
}

resource uiServicePrincipal 'Microsoft.Graph/servicePrincipals@v1.0' = {
  appId: entraUiClientId
  accountEnabled: true
  appRoleAssignmentRequired: true
}
