param location string
param registryName string
param storageName string
param vaultName string
param postgresName string
param postgresAdministratorLogin string
@secure()
param postgresAdministratorPassword string
param postgresSkuName string
param postgresSkuTier string
param allowStorageSharedKeyAccess bool
param acrPublicNetworkAccess string
param enableAcrPrivateEndpoint bool
param vnetId string
param privateEndpointSubnetId string
param postgresSubnetId string

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' = {
  name: registryName
  location: location
  sku: {
    name: 'Premium'
  }
  properties: {
    adminUserEnabled: false
    anonymousPullEnabled: false
    publicNetworkAccess: acrPublicNetworkAccess
    roleAssignmentMode: 'LegacyRegistryPermissions'
  }
}

module registryEndpoint './privateEndpoint.bicep' = if (enableAcrPrivateEndpoint) {
  name: 'registry-endpoint'
  params: {
    location: location
    endpointName: '${registryName}-pe'
    targetId: registry.id
    groupId: 'registry'
    zoneName: 'privatelink.azurecr.io'
    vnetId: vnetId
    subnetId: privateEndpointSubnetId
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  tags: {
    SecurityControl: 'Ignore'
  }
  kind: 'StorageV2'
  sku: {
    name: 'Standard_LRS'
  }
  properties: {
    allowBlobPublicAccess: false
    allowSharedKeyAccess: allowStorageSharedKeyAccess
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    publicNetworkAccess: 'Disabled'
    networkAcls: {
      bypass: 'None'
      defaultAction: 'Deny'
    }
  }
}

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: vaultName
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: {
      family: 'A'
      name: 'standard'
    }
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    publicNetworkAccess: 'Disabled'
    networkAcls: {
      bypass: 'None'
      defaultAction: 'Deny'
    }
  }
}

module blobEndpoint './privateEndpoint.bicep' = {
  name: 'blob-endpoint'
  params: {
    location: location
    endpointName: '${storageName}-blob-pe'
    targetId: storage.id
    groupId: 'blob'
    zoneName: 'privatelink.blob.${environment().suffixes.storage}'
    vnetId: vnetId
    subnetId: privateEndpointSubnetId
  }
}

module vaultEndpoint './privateEndpoint.bicep' = {
  name: 'vault-endpoint'
  params: {
    location: location
    endpointName: '${vaultName}-pe'
    targetId: vault.id
    groupId: 'vault'
    zoneName: 'privatelink.vaultcore.azure.net'
    vnetId: vnetId
    subnetId: privateEndpointSubnetId
  }
}

resource postgresDns 'Microsoft.Network/privateDnsZones@2024-06-01' = {
  name: 'private.postgres.database.azure.com'
  location: 'global'
}
resource postgresDnsLink 'Microsoft.Network/privateDnsZones/virtualNetworkLinks@2024-06-01' = {
  parent: postgresDns
  name: 'vnet-link'
  location: 'global'
  properties: {
    registrationEnabled: false
    virtualNetwork: {
      id: vnetId
    }
  }
}
resource postgres 'Microsoft.DBforPostgreSQL/flexibleServers@2024-08-01' = {
  name: postgresName
  location: location
  sku: {
    name: postgresSkuName
    tier: postgresSkuTier
  }
  properties: {
    version: '16'
    administratorLogin: postgresAdministratorLogin
    administratorLoginPassword: postgresAdministratorPassword
    network: {
      delegatedSubnetResourceId: postgresSubnetId
      privateDnsZoneArmResourceId: postgresDns.id
      publicNetworkAccess: 'Disabled'
    }
    storage: {
      storageSizeGB: 32
    }
    backup: {
      backupRetentionDays: 7
      geoRedundantBackup: 'Disabled'
    }
    highAvailability: {
      mode: 'Disabled'
    }
  }
  dependsOn: [
    postgresDnsLink
  ]
}
resource database 'Microsoft.DBforPostgreSQL/flexibleServers/databases@2024-08-01' = {
  parent: postgres
  name: 'deeplynx'
  properties: {
    charset: 'UTF8'
    collation: 'en_US.UTF8'
  }
}
resource postgresExtensions 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2024-08-01' = {
  parent: postgres
  name: 'azure.extensions'
  properties: {
    source: 'user-override'
    value: 'VECTOR'
  }
  dependsOn: [
    database
  ]
}
resource postgresTls 'Microsoft.DBforPostgreSQL/flexibleServers/configurations@2024-08-01' = {
  parent: postgres
  name: 'require_secure_transport'
  properties: {
    source: 'user-override'
    value: 'ON'
  }
  dependsOn: [
    postgresExtensions
  ]
}

output registryName string = registry.name
output registryLoginServer string = registry.properties.loginServer
output storageName string = storage.name
output storageBlobEndpoint string = storage.properties.primaryEndpoints.blob
output vaultName string = vault.name
output vaultUri string = vault.properties.vaultUri
output postgresFqdn string = postgres.properties.fullyQualifiedDomainName
