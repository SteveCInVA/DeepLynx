# Azure deployment

## Status

The subscription-scoped root `src/mainTemplate.bicep` creates the resource
group named by `resourceGroupName` and invokes the resource-group-scoped
`src/modules/resourceGroup.bicep`. That nested deployment creates Azure
infrastructure and invokes `src/entraApplications.bicep`, which declares the
pilot Entra registrations with the Microsoft Graph Bicep extension. Entra
service principals, assignments, and optional consent are deployed from the
separate Bicep templates described in [`src/README.md`](src/README.md).
This separation is required because the pinned Graph extension cannot return
generated application or service-principal IDs through ARM outputs. All three
phases are Bicep and can be submitted through the Azure Portal. Those Entra
objects are tenant directory objects and outlive the Azure resource group. See
[`src/README.md`](src/README.md) for the Bicep
deployment flow, Graph permissions, consent option, secure secret provisioning
requirements, and compute-SKU parameters.

The earlier resource-group deployment to `rg-deeplnx-05` succeeded; live Entra validation and the full
DeepLynx application deployment remain unfinished. This is not yet a verified
end-to-end or production installation guide.

The intended pilot uses a caller-selected resource group, including
`rg-deeplnx-05` for the existing pilot, and `location` is a required input. The
selected region and SKUs must be validated before deployment. `aksSystemNodeVmSize`
and `aksSystemNodeCount` configure the AKS system pool. `aksUserNodeVmSize` and
`aksUserNodeCount` configure the `user` workload pool, which autoscales from 0 to
10 nodes. `postgresSkuName` and `postgresSkuTier` configure PostgreSQL compute.
It uses a customer-owned `10.20.0.0/16` virtual network and AKS with a Free
control-plane tier, Standard load balancer, and public management endpoint
restricted to approved network ranges. It also uses private PostgreSQL, private
Blob Storage and Key Vault endpoints, and a Premium container registry. During
phase 1 the registry permits public image publication; phase 5 creates its
private endpoint and disables public access before workloads start. The system node pool carries the
`CriticalAddonsOnly=true:NoSchedule` taint so ordinary application workloads
cannot be scheduled there; future workloads must not use that pool unless they
are critical addons with an appropriate toleration. The AKS topology,
control-plane tier, and node pools require a design review before a
production-oriented deployment. The application itself is intended to be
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

## Phased image and application deployment

Use the six-phase runbook in [`src/README.md`](src/README.md):

1. Deploy infrastructure and Entra registrations with the ACR public only for
   image publication and the AKS user pool at zero nodes.
2. Complete the Entra service-principal Bicep phase.
3. Complete the Entra assignment/consent Bicep phase.
4. Deploy `src/imageBuild.bicep` to build immutable API, UI, docs, MCP, and
   RabbitMQ images from an approved source revision.
5. Redeploy `src/mainTemplate.bicep` with ACR public access disabled, its
   private endpoint enabled, and the user pool scaled to the approved starting
   count.
6. Deploy a reviewed Helm release after image digests, private DNS, identities,
   secrets, migrations, persistence, network policy, and rollback checks pass.

The repository does not yet contain the production Helm chart or trusted
Insight source/images, so phase 6 remains a release gate rather than a
claim that application workloads are deployable today.

### Runtime readiness checks

Before phase 6:

- Record each ACR image repository, tag, source revision, and digest.
- Verify the UI image has the correct baked browser API URL/version.
- Verify the UI server's `BACKEND_BASE_URL` resolves to the in-cluster API.
- Resolve ACR login and data endpoints to private addresses from the AKS VNet.
- Confirm kubelet can pull each digest through managed identity without an
  image pull secret.
- Confirm only system workloads have the toleration for
  `CriticalAddonsOnly=true:NoSchedule`.
- Validate Key Vault CSI, Blob workload identity, private PostgreSQL DNS/TLS,
  database extensions, and migration permissions.
- Provision only non-secret references in Helm values; keep credentials in
  approved secret stores.
- Resolve file-ownership/sensitivity safeguards and DuckDB isolation before
  exposing a credential-bearing application workload.

Start with one API replica, verify migrations and service health, then scale UI
and supporting workloads according to the approved Helm values. Record rollback
image digests and database recovery procedures before promotion.

## Work remaining before deployment

- Revisit the AKS cluster and node-pool design, including control-plane tier,
  pool roles, scaling, availability zones, VM SKUs, node counts, spot or
  dedicated pools, and workload placement. Validate the selected design against
  Azure availability, quota, cost, private DNS, role assignment propagation,
  and endpoint connectivity. Check for network overlap with every connected
  network.
- Implement and validate the planned Helm-based application deployment and a
  Bicep/GitOps deployment boundary for phase 6. The image-build phase already
  publishes API, UI, docs, MCP, and RabbitMQ images.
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
- Deploy the API, UI, documentation, MCP and RabbitMQ images from immutable
  digests, including their secrets and persistent storage. Insight source or
  trusted images and their dependencies are still required before Insight can
  be included.
- Verify PostgreSQL certificate and hostname validation, initialize the
  `vector` extension and schema, and test the complete application end to end.
- Complete and verify the end-to-end installation and recovery runbook after
  deploying and testing the full application.

The pilot has no high-availability guarantee. Azure resources incur charges,
including the AKS node resource group and outbound networking resources.
