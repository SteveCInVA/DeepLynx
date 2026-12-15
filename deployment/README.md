# Azure deployment

## Status

The resource-group-scoped root `src/mainTemplate.bicep` deploys Azure
infrastructure and invokes `src/entraApplications.bicep`, which declares the
pilot Entra registrations and assignments with the Microsoft Graph Bicep
extension. Those Entra objects are tenant directory objects and outlive the
Azure resource group. See [`src/README.md`](src/README.md) for the Bicep
deployment flow, Graph permissions, consent option, and secure secret
provisioning requirements.

The deployment to `rg-deeplnx-05` succeeded; live Entra validation and the full
DeepLynx application deployment remain unfinished. This is not yet a verified
end-to-end or production installation guide.

The intended pilot is in `rg-deeplnx-05` in `westus3`; `location` is a required
input, and the selected region and SKUs must be validated before deployment.
It uses a customer-owned `10.20.0.0/16` virtual network, Standard AKS with a
public management endpoint restricted to approved network ranges, private
PostgreSQL, private Blob Storage and Key Vault endpoints, and an authenticated
public Basic container registry. The application itself is intended to be
private and initially accessed through local port forwarding.

`aksAdminAuthorizedCidrs` is a required array of 1–200 stable, approved public
IPv4 CIDRs for team, VPN and CI egress. Validate the CIDR syntax, network
addresses and approval policy externally; Bicep does not validate the contents
or enforce `/32` ranges. The public AKS API allowlist controls network
reachability, not Microsoft Entra or Kubernetes authorization. AKS may also
authorize its Standard load balancer outbound IP when the cluster is created;
review access if egress changes.

`173.66.57.199/32` may be supplied as a temporary pilot deployment input only;
do not hardcode it in Bicep or application source. Before a broader team
rollout, replace it or add approved shared corporate/VPN and controlled CI
egress CIDRs. All supplied egress IPs must be stable.

## Blob authentication

The pilot uses the existing connection-string path with Shared Key access
explicitly enabled. Set `allowStorageSharedKeyAccess` to `true` for the pilot
in every Bicep deployment; its default is `false`, which disables key
authorization on a subsequent deployment. Store connection strings in Key
Vault, limit key access, and plan rotation. Account keys grant broad access to
the storage account; do not put them in source control, deployment parameters,
logs, or command-line arguments. Public storage access remains disabled.

The template also enables AKS workload identity and provisions a dedicated
user-assigned identity for future Blob access. It grants the identity
**Storage Blob Data Contributor** at storage-account scope, including container
create/delete, blob operations and user-delegation-key generation. This is a
workload identity, not the AKS control-plane or kubelet identity. The
application's workload-identity mode is disabled pending ownership and
sensitivity safeguards; do not bind this identity to an application pod until
those safeguards and DuckDB isolation have been validated.

The `blobWorkloadClientId`, `blobWorkloadNamespace`, and
`blobWorkloadServiceAccount` deployment outputs define the future Kubernetes binding.
The defaults are namespace `deeplnx` and service account `blob`. The
application deployment must create that namespace and service account, annotate
the service account with `azure.workload.identity/client-id` set to the
`blobWorkloadClientId` output, set the pod's `serviceAccountName` to that service
account and label the pod `azure.workload.identity/use: "true"`. A pod using a
different namespace or service account will not match the federated credential.
Restrict Kubernetes permissions to create pods or use that service account to
trusted operators and workloads.

The template does not deploy the application or its Kubernetes service
account. A private Blob endpoint is reachable only from networks with the
appropriate route and DNS; a signed URL alone does not give a browser outside
those networks connectivity. Validate application and browser transfer behavior
before declaring file operations ready. See
[`azure-blob-workload-identity.md`](../documentation/azure-blob-workload-identity.md)
for application configuration and current limitations.

## Application deployment using the Azure pilot manifest

[`kubernetes/azure-pilot.yaml`](../kubernetes/azure-pilot.yaml) adapts the UI
and API resources from [`sandbox.yaml`](../kubernetes/sandbox.yaml). It keeps
the original sandbox file unchanged and omits docs, MCP, Insight, RabbitMQ,
and ingress. It is not a complete, verified installation.

**Do not start its workloads yet.** Both deployments intentionally have
`replicas: 0`. The file contains explicit `REPLACE_` placeholders, including
Key Vault secret *names*, not values. `kubectl` does not resolve placeholders.
Do not substitute secrets into the manifest or put secret values in source
control, command arguments, or logs.

**Security gate:** File ownership/sensitivity enforcement and DuckDB SQL
isolation remain unresolved, including when using the connection-string path.
Do not expose a credential-bearing application workload until those issues have
been addressed and reviewed. Disabling workload-identity mode does not remove
risks from a storage account key or other credentials available to the process.
See [`azure-blob-workload-identity.md`](../documentation/azure-blob-workload-identity.md).
The steps below identify the required adaptations and validation; they are not
a verified, complete installation procedure yet.

### 1. Confirm images and endpoint layout

From PowerShell:

```powershell
az account set --subscription 57e7da55-fa2f-4724-96b6-2a751502c5aa
$resourceGroup = 'rg-deeplnx-05'
$registry = 'deeplnxacrz44negcmj7efe'
az acr repository list --name $registry --output table
az acr repository show-tags --name $registry --repository '<repository>' --output table
```

Repeat the second command for each repository. Record the verified tags for the
API and UI and, if used, docs and MCP. Publishing only `deeplynx-api` does not
provide a UI image. Insight requires separate trusted images and dependencies.
Confirm the images contain the intended source changes.

The initial pilot uses `http://localhost:3000` for the UI and port 5000 for
the browser-facing API. Check the UI image's build settings:
`NEXT_PUBLIC_API_URL` and `NEXT_PUBLIC_API_VERSION` are build-time values;
for this layout the former should be `http://localhost:5000/api`. The UI
server's runtime `BACKEND_BASE_URL` should instead resolve to the Kubernetes
API service, for example `http://deeplynx-backend-service/api`. The application
adds the API version to these base URLs. Rebuild the UI when its public values
are wrong.

Before any build, audit the Docker context and `.dockerignore`, including the
root `.env`, parameter files, and any other sensitive files. Investigate prior
builds for exposure and rotate credentials if exposure is established. Do not
pass secrets as build arguments.

### 2. Connect to AKS

From an authorized client with Azure CLI, `kubectl`, and `kubelogin`:

```powershell
$resourceGroup = 'rg-deeplnx-05'
$cluster = 'deeplnx-aks-z44negcm'
$env:KUBECONFIG = "$env:USERPROFILE\.kube\deeplnx-pilot-config"
az aks get-credentials --resource-group $resourceGroup --name $cluster --file $env:KUBECONFIG
kubelogin convert-kubeconfig -l azurecli
kubectl get nodes
```

The management endpoint's authorized network ranges and Entra/Kubernetes
permissions both apply. The private application and data endpoints require
their own network routes and DNS. Do not use `--admin`; local accounts are
disabled.

### 3. Configure `azure-pilot.yaml`

The file includes namespace `deeplnx`, the `vault` service account, separate
Key Vault CSI definitions for UI and API, `ClusterIP` services, and a
single-writer managed-disk claim for `/data/duckdb`. It uses the Entra and
vault identity outputs observed for this pilot. Confirm the Bicep federation
still matches `system:serviceaccount:deeplnx:vault`.

1. Replace the UI image and tag with the image actually published. The
   currently published API tag is `pilot-1`; verify its source and suitability
   and update the reference if needed.
2. Replace every `REPLACE_` placeholder with the appropriate **non-secret**
   value. These include the PostgreSQL login, JWT issuer and audience,
   bootstrap administrator object ID, Blob container name, and Key Vault
   secret names. Use the actual names already provisioned in the vault.
3. Confirm the selected database user has migration permissions during
   initialization; use appropriately restricted runtime permissions afterwards.
4. The `managed-csi` storage class was observed in the pilot cluster. The
   60-GiB disk is a single-writer choice, not a high-availability design:
   validate cost, capacity, backup, filesystem permissions, DuckDB semantics,
   and recovery before use. `Recreate` avoids overlapping API pods during a
   rollout; do not scale the API above one replica without a storage and
   migration design.
5. Confirm the UI image was built for the localhost URLs and API version in
   step 1. Public Next.js settings are build-time values; changing the runtime
   environment does not repair an image built for another URL.

Keep both replica counts at zero until the security and configuration gates
are cleared. Do not put secret values in the manifest.

### 4. Configure Key Vault and runtime settings

From the Linux VM with private Key Vault connectivity, list secret metadata
without printing values:

```bash
az keyvault secret list --vault-name deeplnx-kv-z44negcm \
  --query '[].{Name:name,Enabled:attributes.enabled}' --output table
```

Confirm the UI client secret and storage connection string were provisioned;
also provision the database password, UI session secret, JWT secret, and
encryption key and IV through an approved protected process. The encryption key
and IV are base64-encoded values representing 32 and 16 bytes respectively.
Use unique values, not the Compose development examples, and retain them
securely for recovery.

The AKS Key Vault CSI add-on is enabled. The pilot manifest defines the
`deeplnx` / `vault` service account and a `SecretProviderClass` per workload.
The CSI driver requests the service-account token for its mount; the provider
uses the `clientID` in each `SecretProviderClass`. The manifest disables
automatic service-account token mounting into the containers and does not
inject the identity into the application process. It syncs mounted values to
Kubernetes Secrets for the application's environment-variable references.
Limit Kubernetes access to those Secrets.
The existing vault identity has vault-scoped secret-read access; mounting
different secret lists does not itself restrict what that identity can read.
Restrict pod creation and service-account use accordingly.

CSI secret rotation is disabled in the current Bicep configuration. Plan
rotation and pod restarts; environment variables do not update in an already
running process. Follow Microsoft's
[CSI configuration guidance](https://learn.microsoft.com/en-us/azure/aks/csi-secrets-store-configuration-options)
and verify the identity, private DNS, and mount before deploying the application.
Do not bind the separate Blob workload identity to the pods.

Obtain the non-secret Entra outputs from the successful deployment:

```powershell
az deployment group show --resource-group rg-deeplnx-05 --name mainTemplate `
  --query properties.outputs --output json
```

Configure the UI with `ENTRA_ENABLED`, `ENTRA_TENANT_ID`, `ENTRA_CLIENT_ID`,
`ENTRA_CLIENT_SECRET`, `ENTRA_API_SCOPE`, `ENTRA_REQUIRED_ROLE`,
`NEXTAUTH_URL`, `NEXTAUTH_SECRET`, and `BACKEND_BASE_URL`. Configure the API
with `ENTRA_ENABLED`, `ENTRA_TENANT_ID`, `ENTRA_API_AUDIENCE`,
`ENTRA_REQUIRED_SCOPE`, `ENTRA_REQUIRED_ROLE`, and, for initial bootstrap if
needed, `ENTRA_INITIAL_ADMIN_OBJECT_ID`. Map the non-secret Entra settings to
the outputs documented in [`src/README.md`](src/README.md). The API also requires
its existing `JWT_ISSUER`, `JWT_AUDIENCE`, `JWT_SECRET_KEY`, encryption, and
database settings. Set `FILE_STORAGE_METHOD=azure_object` and inject
`AZURE_OBJECT_CONNECTION_STRING` only after the security gate is cleared.
Never use the local authentication-bypass settings in this pilot.

### 5. Prepare PostgreSQL and Entra

From the Linux VM, verify private DNS:

```bash
getent hosts deeplnx-pg-z44negcmj7efe.postgres.database.azure.com
```

Connect to database `deeplynx` with `psql`, `sslmode=verify-full`, the server
FQDN, and the Azure PostgreSQL CA bundle; prompt for the password rather than
placing it on the command line. Follow Microsoft's
[TLS connection guidance](https://learn.microsoft.com/en-us/azure/postgresql/security/security-tls-how-to-connect).
Check `SHOW azure.extensions` and the available versions of `vector`,
`pgcrypto`, and `pg_trgm`. Migrations reference all three; the current Bicep
allowlist specifies only `VECTOR`. Verify Azure's requirements and update the
Bicep allowlist before running migrations if necessary.

Configure `POSTGRES_USER`, `POSTGRES_PASSWORD`, `POSTGRES_DB_HOST`,
`POSTGRES_PORT=5432`, `POSTGRES_DB_NAME=deeplynx`, and
`POSTGRES_SSL_MODE=VerifyFull` for the API, and confirm the container trusts the
server certificate. Back up existing data and verify the migration principal's
permissions. API startup invokes pgvector setup and both application migration
sets; start one API replica initially and verify the migrations before scaling.

In Entra, verify pilot users are assigned to both applications, the requested
scope and approved consent exist, and the UI has the exact callback
`http://localhost:3000/api/auth/callback/microsoft-entra-id`. Configure an
approved bootstrap administrator object ID if needed.

### 6. Apply and validate only after the gates are cleared

After completing the security review, manifest configuration, secret
integration, image preparation, and database checks above, create the
namespace before validating namespaced objects and then validate the reviewed
file:

```powershell
kubectl create namespace deeplnx --dry-run=client -o yaml | kubectl apply -f -
kubectl apply --dry-run=server -f .\kubernetes\azure-pilot.yaml
```

Run these commands from the repository root. A server-side dry run checks API
acceptance; it does not prove that pods can start, retrieve secrets, reach
private endpoints, or authenticate users. Stop and fix any error. Only after
the reviewed manifest passes the gates and validation:

```powershell
kubectl apply -f .\kubernetes\azure-pilot.yaml
kubectl -n deeplnx get deployments,pods,services
```

Both deployments remain stopped while `replicas: 0`. After the security gate
is cleared and all settings and secret names are verified, set the API's
`replicas` to `1` in the manifest and reapply it. Check its rollout, migrations,
Key Vault access, persistent disk permissions, and PostgreSQL TLS before setting
the UI's `replicas` to `1` and reapplying:

```powershell
kubectl -n deeplnx rollout status deployment/deeplynxbackend
kubectl -n deeplnx rollout status deployment/deeplynx-test
```

The CSI driver syncs a Kubernetes Secret only when a pod mounts its provider
volume; synced secrets disappear when no consuming pods remain. Check pod
events and startup logs carefully without sharing secret-bearing output.

With the sandbox service names and ports retained, start these commands in two
separate PowerShell windows:

```powershell
kubectl -n deeplnx port-forward service/deeplynx-service 3000:80
```

```powershell
kubectl -n deeplnx port-forward service/deeplynx-backend-service 5000:80
```

Open `http://localhost:3000`. Test assigned-user sign-in and API calls, reject
unassigned and external users, and grant the initial user's organization and
project memberships. After storage isolation is addressed, test disposable
file operations and confirm browser access to the private Blob endpoint; a SAS
URL alone does not provide network connectivity. Record actual image digests,
configuration, and verified recovery steps.

## Work remaining before deployment

- Validate the templates and the selected SKUs against Azure, including AKS
  SSH-key requirements, quota, private DNS, role assignment propagation and
  endpoint connectivity. Check for network overlap with every connected network.
- Supply and externally validate the approved stable team, VPN and CI egress
  CIDRs and their Entra RBAC assignments. Enforce private application services
  in the workload configuration: the infrastructure template does not prevent
  someone from creating a public Kubernetes service.
- After the UI client secret is provisioned securely into Key Vault and the
  approved Bicep deployment is completed, validate live Entra sign-in,
  assignment enforcement, API scope/audience/role claims, refresh, and the
  explicitly approved admin-consent state. Confirm unassigned and external
  tenant users remain blocked. See `src/README.md`; no live Entra validation
  has yet occurred.
- Configure and validate connection-string Blob access, including private
  browser-compatible file transfers. Complete ownership safeguards and DuckDB
  isolation before enabling workload identity as a future keyless option.
- Package and deploy the API, UI, documentation, MCP and Insight components,
  including their secrets and persistent storage. Insight source or trusted
  images and its dependencies are still required.
- Verify PostgreSQL certificate and hostname validation, initialize the
  `vector` extension and schema, and test the complete application end to end.
- Complete and verify the end-to-end installation and recovery runbook after
  deploying and testing the full application.

The pilot has no high-availability guarantee. Azure resources incur charges,
including the AKS node resource group and outbound networking resources.
