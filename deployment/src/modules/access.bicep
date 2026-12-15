param location string
param namePrefix string
param storageName string
param vaultName string
param registryName string
param kubeletPrincipalId string
param oidcIssuer string
param blobSubject string
param vaultSubject string

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' existing = {
  name: storageName
}
resource vault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: vaultName
}
resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = {
  name: registryName
}
resource blobIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${namePrefix}-blob-workload'
  location: location
}
resource vaultIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${namePrefix}-vault-workload'
  location: location
}
resource blobFederation 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: blobIdentity
  name: 'aks'
  properties: {
    issuer: oidcIssuer
    subject: blobSubject
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}
resource vaultFederation 'Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials@2023-01-31' = {
  parent: vaultIdentity
  name: 'aks'
  properties: {
    issuer: oidcIssuer
    subject: vaultSubject
    audiences: [
      'api://AzureADTokenExchange'
    ]
  }
}
// Account scope permits container lifecycle operations and user delegation keys.
resource blobRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, blobIdentity.id, 'blob-contributor')
  scope: storage
  properties: {
    principalId: blobIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
  }
}
resource vaultRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, vaultIdentity.id, 'secrets-user')
  scope: vault
  properties: {
    principalId: vaultIdentity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
  }
}
resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, kubeletPrincipalId, 'acr-pull')
  scope: registry
  properties: {
    principalId: kubeletPrincipalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

output blobClientId string = blobIdentity.properties.clientId
output vaultClientId string = vaultIdentity.properties.clientId
