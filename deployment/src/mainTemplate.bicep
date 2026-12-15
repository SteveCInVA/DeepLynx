targetScope = 'resourceGroup'

@description('Lowercase alphanumeric resource-name prefix for Azure resources. Deploy only to the already-created resource group rg-deeplnx-05.')
@minLength(3)
@maxLength(10)
param namePrefix string = 'deeplnx'

@description('Azure region selected for the deployment.')
param location string

@description('Object ID of the initial AKS administrator in the cluster tenant.')
@minLength(36)
@maxLength(36)
param aksAdminObjectId string

@description('Principal type of the AKS administrator object.')
@allowed([
  'User'
  'Group'
  'ServicePrincipal'
])
param aksAdminPrincipalType string

@description('Microsoft Entra tenant ID for AKS authentication; must match the subscription tenant.')
@minLength(36)
@maxLength(36)
param aksTenantId string

@description('Externally validated, approved stable public IPv4 CIDRs for team, VPN, and CI access. Network access is separate from Entra RBAC; AKS may also authorize its Standard load balancer outbound IP.')
@minLength(1)
@maxLength(200)
param aksAdminAuthorizedCidrs string[]

@description('PostgreSQL administrator login; not the application runtime user.')
@minLength(1)
param postgresAdministratorLogin string

@secure()
@minLength(8)
@description('PostgreSQL administrator password. Supply securely, never in source control.')
param postgresAdministratorPassword string

@description('Allow storage account key authorization. Enable only when explicitly approved; store and rotate keys securely.')
param allowStorageSharedKeyAccess bool = false

@description('VM SKU for the small pilot system node pool; check regional availability and quota.')
param aksNodeVmSize string = 'Standard_D4ds_v7'

@description('Initial system node count; not a production capacity recommendation.')
@minValue(1)
@maxValue(5)
param aksNodeCount int = 2

@description('Kubernetes namespace to bind to the Blob workload identity; create it separately.')
param blobWorkloadNamespace string = 'deeplnx'
@description('Kubernetes service account to bind to the Blob workload identity; create it separately.')
param blobServiceAccount string = 'blob'
@description('Kubernetes namespace to bind to the Key Vault workload identity; create it separately.')
param vaultWorkloadNamespace string = 'deeplnx'
@description('Kubernetes service account to bind to the Key Vault workload identity; create it separately.')
param vaultServiceAccount string = 'vault'

@description('Object IDs of native member users in the approved home tenant who may use the Entra pilot. Include the initial administrator; do not include guests.')
@minLength(1)
param entraPilotUserObjectIds string[]

@description('Explicitly grant tenant-wide admin consent for only the UI application to the DeepLynx API delegated scope. Defaults to no consent.')
param grantApiAdminConsent bool = false

@description('Optional additional exact HTTPS Auth.js callback URI for a future deployed UI. Leave empty for the localhost-only pilot.')
@maxLength(2048)
param entraAdditionalHttpsRedirectUri string = ''

var suffix = uniqueString(resourceGroup().id)
var compactPrefix = toLower(namePrefix)
var registryName = '${compactPrefix}acr${suffix}'
var storageName = '${compactPrefix}st${substring(suffix, 0, 11)}'
var vaultName = '${compactPrefix}-kv-${substring(suffix, 0, 8)}'
var postgresName = '${compactPrefix}-pg-${suffix}'
var aksName = '${compactPrefix}-aks-${substring(suffix, 0, 8)}'

module network './modules/network.bicep' = {
  name: 'network'
  params: {
    location: location
    namePrefix: namePrefix
  }
}

module data './modules/data.bicep' = {
  name: 'data'
  params: {
    location: location
    registryName: registryName
    storageName: storageName
    vaultName: vaultName
    postgresName: postgresName
    postgresAdministratorLogin: postgresAdministratorLogin
    postgresAdministratorPassword: postgresAdministratorPassword
    allowStorageSharedKeyAccess: allowStorageSharedKeyAccess
    vnetId: network.outputs.vnetId
    privateEndpointSubnetId: network.outputs.privateEndpointSubnetId
    postgresSubnetId: network.outputs.postgresSubnetId
  }
}

module aks './modules/aks.bicep' = {
  name: 'aks'
  params: {
    location: location
    name: aksName
    vnetName: network.outputs.vnetName
    subnetName: network.outputs.aksSubnetName
    adminObjectId: aksAdminObjectId
    adminPrincipalType: aksAdminPrincipalType
    tenantId: aksTenantId
    adminAuthorizedCidrs: aksAdminAuthorizedCidrs
    nodeVmSize: aksNodeVmSize
    nodeCount: aksNodeCount
  }
}

module access './modules/access.bicep' = {
  name: 'access'
  params: {
    location: location
    namePrefix: namePrefix
    storageName: data.outputs.storageName
    vaultName: data.outputs.vaultName
    registryName: data.outputs.registryName
    kubeletPrincipalId: aks.outputs.kubeletPrincipalId
    oidcIssuer: aks.outputs.oidcIssuer
    blobSubject: 'system:serviceaccount:${blobWorkloadNamespace}:${blobServiceAccount}'
    vaultSubject: 'system:serviceaccount:${vaultWorkloadNamespace}:${vaultServiceAccount}'
  }
}

module entraApps './entraApplications.bicep' = {
  name: 'entra-app-registrations'
  params: {
    entraPilotUserObjectIds: entraPilotUserObjectIds
    grantApiAdminConsent: grantApiAdminConsent
    entraAdditionalHttpsRedirectUri: entraAdditionalHttpsRedirectUri
  }
}

output clusterName string = aksName
output clusterApiFqdn string = aks.outputs.apiFqdn
output registryLoginServer string = data.outputs.registryLoginServer
output storageBlobEndpoint string = data.outputs.storageBlobEndpoint
output vaultUri string = data.outputs.vaultUri
output postgresFqdn string = data.outputs.postgresFqdn
output blobWorkloadClientId string = access.outputs.blobClientId
output blobWorkloadNamespace string = blobWorkloadNamespace
output blobWorkloadServiceAccount string = blobServiceAccount
output vaultWorkloadClientId string = access.outputs.vaultClientId
output workloadIdentityIssuer string = aks.outputs.oidcIssuer
output entraTenantId string = entraApps.outputs.entraTenantId
output entraUiClientId string = entraApps.outputs.entraUiClientId
output entraApiClientId string = entraApps.outputs.entraApiClientId
output entraApiAudience string = entraApps.outputs.entraApiAudience
output entraApiScopeUri string = entraApps.outputs.entraApiScopeUri
output entraApiScopeValue string = entraApps.outputs.entraApiScopeValue
output entraRequiredRole string = entraApps.outputs.entraRequiredRole
output entraUiRedirectUris array = entraApps.outputs.entraUiRedirectUris
