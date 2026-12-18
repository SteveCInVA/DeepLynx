targetScope = 'resourceGroup'

@description('Name of the existing Azure Container Registry. Use registry public network access for this phase.')
param registryName string

@description('Public Git repository URL containing the DeepLynx source. Use the HTTPS .git URL.')
param sourceRepositoryUrl string = 'https://github.com/SteveCInVA/DeepLynx.git'

@description('Git branch, tag, or commit to build.')
param sourceGitRef string = 'main'

@description('Immutable tag applied to all DeepLynx images from this source revision.')
@minLength(1)
param imageTag string

@description('Browser-visible API base URL baked into the UI image.')
param uiPublicApiUrl string

@description('API version baked into the UI image.')
param uiPublicApiVersion string = 'v2'

@description('Server-side API URL baked into the UI image.')
param uiBackendBaseUrl string

@description('Visualization URL baked into the UI image.')
param uiVisualizeUrl string

@description('Hosted documentation link baked into the docs image.')
param docsHostedLink string

param location string = resourceGroup().location

resource registry 'Microsoft.ContainerRegistry/registries@2025-11-01' existing = {
  name: registryName
}

resource buildIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${registryName}-image-builder'
  location: location
}

resource acrBuildContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(registry.id, buildIdentity.id, 'acr-build-contributor')
  scope: registry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'b24988ac-6180-42a0-ab88-20f7382dd24c')
    principalId: buildIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

var sourceContext = '${sourceRepositoryUrl}#${sourceGitRef}'
var buildScript = '''
set -euo pipefail

az login --identity --username "$BUILD_IDENTITY_CLIENT_ID"
for attempt in $(seq 1 12); do
  if az acr show --name "$REGISTRY_NAME" --output none 2>/dev/null; then
    break
  fi
  if [ "$attempt" -eq 12 ]; then
    echo "Timed out waiting for ACR build RBAC propagation." >&2
    exit 1
  fi
  sleep 30
done

az acr build --registry "$REGISTRY_NAME" --image "deeplynx-api:$IMAGE_TAG" \
  --file Dockerfiles/server/Dockerfile.public "$SOURCE_CONTEXT"
az acr build --registry "$REGISTRY_NAME" --image "deeplynx-ui:$IMAGE_TAG" \
  --build-arg NEXT_PUBLIC_API_URL="$UI_PUBLIC_API_URL" \
  --build-arg NEXT_PUBLIC_API_VERSION="$UI_PUBLIC_API_VERSION" \
  --build-arg BACKEND_BASE_URL="$UI_BACKEND_BASE_URL" \
  --build-arg NEXT_PUBLIC_VISUALIZE_URL="$UI_VISUALIZE_URL" \
  --file Dockerfiles/ui/Dockerfile.public "$SOURCE_CONTEXT"
az acr build --registry "$REGISTRY_NAME" --image "deeplynx-docs:$IMAGE_TAG" \
  --build-arg HOSTED_LINK="$DOCS_HOSTED_LINK" \
  --file Dockerfiles/docs/Dockerfile.public "$SOURCE_CONTEXT"
az acr build --registry "$REGISTRY_NAME" --image "deeplynx-mcp:$IMAGE_TAG" \
  --file Dockerfiles/mcp/Dockerfile.public "$SOURCE_CONTEXT"
az acr build --registry "$REGISTRY_NAME" --image "deeplynx-rabbitmq:$IMAGE_TAG" \
  --file Dockerfiles/rabbitmq/Dockerfile.public "$SOURCE_CONTEXT"

for repository in deeplynx-api deeplynx-ui deeplynx-docs deeplynx-mcp deeplynx-rabbitmq; do
  digest="$(az acr repository show --name "$REGISTRY_NAME" --image "${repository}:${IMAGE_TAG}" --query digest --output tsv)"
  echo "${repository}:${IMAGE_TAG}@${digest}"
done
'''

resource imageBuild 'Microsoft.Resources/deploymentScripts@2023-08-01' = {
  name: '${registryName}-build-${uniqueString(sourceGitRef, imageTag)}'
  location: location
  kind: 'AzureCLI'
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${buildIdentity.id}': {}
    }
  }
  properties: {
    azCliVersion: '2.77.0'
    cleanupPreference: 'OnSuccess'
    retentionInterval: 'P1D'
    timeout: 'PT4H'
    scriptContent: buildScript
    environmentVariables: [
      { name: 'BUILD_IDENTITY_CLIENT_ID', value: buildIdentity.properties.clientId }
      { name: 'REGISTRY_NAME', value: registryName }
      { name: 'SOURCE_CONTEXT', value: sourceContext }
      { name: 'IMAGE_TAG', value: imageTag }
      { name: 'UI_PUBLIC_API_URL', value: uiPublicApiUrl }
      { name: 'UI_PUBLIC_API_VERSION', value: uiPublicApiVersion }
      { name: 'UI_BACKEND_BASE_URL', value: uiBackendBaseUrl }
      { name: 'UI_VISUALIZE_URL', value: uiVisualizeUrl }
      { name: 'DOCS_HOSTED_LINK', value: docsHostedLink }
    ]
  }
  dependsOn: [
    acrBuildContributor
  ]
}

output registryLoginServer string = registry.properties.loginServer
output imageTag string = imageTag
