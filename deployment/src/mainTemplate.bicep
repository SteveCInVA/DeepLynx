targetScope = 'subscription'

@description('Name of the resource group to create and use for the deployment.')
@minLength(1)
@maxLength(90)
param resourceGroupName string

@description('Azure region selected for the resource group and deployment.')
param location string

@description('Lowercase alphanumeric resource-name prefix for Azure resources.')
@minLength(3)
@maxLength(10)
param namePrefix string = 'deeplnx'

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

@description('Externally validated, approved stable public IPv4 CIDRs for team, VPN, and CI access.')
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

@description('Azure Database for PostgreSQL Flexible Server compute SKU name.')
@minLength(1)
param postgresSkuName string = 'Standard_D2ds_v5'

@description('Azure Database for PostgreSQL Flexible Server compute SKU tier.')
@allowed([
  'Burstable'
  'GeneralPurpose'
  'MemoryOptimized'
])
param postgresSkuTier string = 'GeneralPurpose'

@description('Allow storage account key authorization. Enable only when explicitly approved; store and rotate keys securely.')
param allowStorageSharedKeyAccess bool = false

@description('ACR public data-plane access. Enable during image builds, then disable for the private runtime phase.')
@allowed([
  'Enabled'
  'Disabled'
])
param acrPublicNetworkAccess string = 'Enabled'

@description('Create the ACR private endpoint and private DNS zone link. Enable for the private runtime phase.')
param enableAcrPrivateEndpoint bool = false

@description('VM SKU for the AKS system node pool; check regional availability and quota.')
param aksSystemNodeVmSize string = 'Standard_D4ds_v7'

@description('Initial AKS system node count.')
@minValue(1)
@maxValue(5)
param aksSystemNodeCount int = 2

@description('VM SKU for the AKS user node pool; check regional availability and quota.')
param aksUserNodeVmSize string

@description('Initial AKS user node count. Autoscaling is configured from 0 to 10 nodes.')
@minValue(0)
@maxValue(10)
param aksUserNodeCount int = 0

@description('Kubernetes namespace to bind to the Blob workload identity; create it separately.')
param blobWorkloadNamespace string = 'deeplnx'
@description('Kubernetes service account to bind to the Blob workload identity; create it separately.')
param blobServiceAccount string = 'blob'
@description('Kubernetes namespace to bind to the Key Vault workload identity; create it separately.')
param vaultWorkloadNamespace string = 'deeplnx'
@description('Kubernetes service account to bind to the Key Vault workload identity; create it separately.')
param vaultServiceAccount string = 'vault'

@description('Optional additional exact HTTPS Auth.js callback URI for a future deployed UI.')
@maxLength(2048)
param entraAdditionalHttpsRedirectUri string = ''

resource targetResourceGroup 'Microsoft.Resources/resourceGroups@2024-03-01' = {
  name: resourceGroupName
  location: location
}

module deployment './modules/resourceGroup.bicep' = {
  scope: targetResourceGroup
  params: {
    location: location
    namePrefix: namePrefix
    aksAdminObjectId: aksAdminObjectId
    aksAdminPrincipalType: aksAdminPrincipalType
    aksTenantId: aksTenantId
    aksAdminAuthorizedCidrs: aksAdminAuthorizedCidrs
    postgresAdministratorLogin: postgresAdministratorLogin
    postgresAdministratorPassword: postgresAdministratorPassword
    postgresSkuName: postgresSkuName
    postgresSkuTier: postgresSkuTier
    allowStorageSharedKeyAccess: allowStorageSharedKeyAccess
    acrPublicNetworkAccess: acrPublicNetworkAccess
    enableAcrPrivateEndpoint: enableAcrPrivateEndpoint
    aksSystemNodeVmSize: aksSystemNodeVmSize
    aksSystemNodeCount: aksSystemNodeCount
    aksUserNodeVmSize: aksUserNodeVmSize
    aksUserNodeCount: aksUserNodeCount
    blobWorkloadNamespace: blobWorkloadNamespace
    blobServiceAccount: blobServiceAccount
    vaultWorkloadNamespace: vaultWorkloadNamespace
    vaultServiceAccount: vaultServiceAccount
    entraAdditionalHttpsRedirectUri: entraAdditionalHttpsRedirectUri
  }
}

output resourceGroupName string = targetResourceGroup.name
output clusterName string = deployment.outputs.clusterName
output clusterApiFqdn string = deployment.outputs.clusterApiFqdn
output registryLoginServer string = deployment.outputs.registryLoginServer
output storageBlobEndpoint string = deployment.outputs.storageBlobEndpoint
output vaultUri string = deployment.outputs.vaultUri
output postgresFqdn string = deployment.outputs.postgresFqdn
output blobWorkloadClientId string = deployment.outputs.blobWorkloadClientId
output blobWorkloadNamespace string = deployment.outputs.blobWorkloadNamespace
output blobWorkloadServiceAccount string = deployment.outputs.blobWorkloadServiceAccount
output vaultWorkloadClientId string = deployment.outputs.vaultWorkloadClientId
output workloadIdentityIssuer string = deployment.outputs.workloadIdentityIssuer
output registryName string = deployment.outputs.registryName
output entraApiScopeUri string = deployment.outputs.entraApiScopeUri
output entraApiScopeValue string = deployment.outputs.entraApiScopeValue
output entraRequiredRole string = deployment.outputs.entraRequiredRole
output entraUiRedirectUris array = deployment.outputs.entraUiRedirectUris
