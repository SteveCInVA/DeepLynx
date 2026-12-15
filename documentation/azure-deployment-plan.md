# DeepLynx Production Azure Deployment Plan

**Status:** Revised deployment design for review; no deployment authorized.  
**Prepared:** 2026-10-21.  
**Revised:** 2026-11-17.  
**Delivery approach:** Bicep-first infrastructure and installation orchestration, published as an Azure Marketplace Azure Application Solution Template; preserve existing application code wherever possible.

**Current direction (2026-11-17):** Minimize application changes and deploy as much as possible through Bicep. Accept customer-selected resource group, region, private-networking mode and VNet CIDR, registry tier, PostgreSQL administrator username/password, storage redundancy, permission for storage key access, and AKS node VM SKU. Commercial Azure remains the target; East US is the initial region, not a hardcoded restriction. Private networking is selectable. Standard AKS with customer-sized node pools is the proposed baseline for explicit VM SKU selection. The Marketplace model is confirmed as Solution Template: resources are customer-owned, with no Managed Application publisher-access contract. Retain Okta and support a separate Entra sign-in option through narrowly scoped work. Make installation self-contained where possible and document customer-owned URL, DNS, certificate, and identity setup. Private bootstrap selection and the first release's exact feature boundary remain under discussion; no deferral or completion of those features is assumed. Capacity and budget remain unknown.

The reverted application, Dockerfile, Helm, and installer changes are not the implementation baseline and must not be reintroduced as part of this plan refinement. The existing Kubernetes [development manifest](../kubernetes/development.yaml) is a compatibility reference, not a production template to copy unchanged.

This document records the proposed project plan. Saving or approving this plan does not authorize application changes, infrastructure generation, resource creation, image publishing, or deployment. Implementation and deployment require separate explicit approvals, including any temporary Azure validation environments.

## 1. Confirmed Scope

- Target topology: the .NET API, Next.js UI, public documentation site, MCP server, Insight FastAPI service, RabbitMQ, all Insight worker types, and public Arrow Flight/gRPC access. Section 3.6 distinguishes that target from the still-undecided first Marketplace release boundary.
- Fresh installation with an empty database and storage. No existing database, file, or user data migration.
- Change existing application code as little as possible. Prefer existing images, configuration contracts, listeners, storage clients, authentication, and migration behavior. Do not turn deployment work into a general application modernization effort.
- Bicep is the infrastructure source of truth. Use it for supported Azure resources and supported installation orchestration; retain only the small Kubernetes/data-plane steps that ARM cannot express directly. Azure Developer CLI adoption is not required.
- Publish an Azure Marketplace Azure Application **Solution Template**, confirmed by the user on 2026-11-17, using the same Bicep sources as direct installation. Deploy into the customer's selected resource group; publication does not grant the publisher ongoing access.
- Commercial Azure is selected. Region and private-networking mode are deployment inputs. Public application entry points are independent of whether management and data services use private networking.
- Retain Okta and provide a separate Entra application sign-in option. Verify provider selection, token refresh, issuer/audience restrictions, claims, account mapping, and logout through isolated changes; neither deployment to Azure nor platform Entra integration supplies application sign-in automatically.
- Automate customer-environment setup where supported and provide explicit URL, DNS, certificate, renewal, and identity-registration instructions for customer-owned steps. Documentation alone does not resolve build-time UI configuration.
- Provisional sizing and recovery targets may be used for planning, but require approval before implementation.
- Budget, workload volumes, regional capacity, and exact costs have not been established.

## 2. Proposed Architecture

Recommend AKS for the complete stateful, multi-worker production topology. The recommendation is based on RabbitMQ, worker scheduling, storage, and operational control, not on gRPC being exclusive to Kubernetes. Container Apps supports HTTP/2 and gRPC, and App Service Linux also supports gRPC.

| Component | Proposed service or hosting | Important conditions |
| --- | --- | --- |
| API | Separate AKS workload | REST on container port 5000; Arrow Flight on HTTP/2-only port 50051 |
| UI | Separate AKS workload | Next.js standalone server on port 3000; browser configuration is compiled at build time |
| Documentation | Separate AKS workload | Next.js standalone server on port 3001, `/docs` base path, Pagefind search assets |
| MCP | Separate AKS workload | HTTP transport at `/mcp`, port 43656; distinct from Arrow Flight |
| Insight | Internal AKS FastAPI workload and separate worker workloads | FastAPI port 5009; private source and all worker dependencies must be reviewed |
| Messaging | Operator-managed RabbitMQ cluster | Provisional three-node quorum-queue design with a durable Azure Disk per broker |
| Database | Azure Database for PostgreSQL Flexible Server | Approved PostgreSQL and `vector` versions; zone-redundant HA where available |
| Uploaded files and tabular objects | Azure Blob Storage | Preserve existing storage contracts initially; access mode follows the explicit key-access choice and verified client compatibility |
| Shared processing files | Azure Files only where required | Confirm Insight staging requirements; do not assume a shared DuckDB database is needed |
| Images | Azure Container Registry | Parameterized Basic/Standard/Premium tier; private endpoints require Premium; signed images, immutable digests, least-privilege pulls |
| Secrets and identities | Key Vault and workload identities | Separate identities per service; platform identity is distinct from end-user authentication |
| Monitoring | Azure Monitor, Log Analytics, application telemetry | Container and application signals, actionable alerts, retention and cost controls |

Use Standard AKS with explicitly configured node pools as the proposed baseline so the purchaser's VM SKU selection is honored. This is the cluster management model, not the VM size or control-plane pricing tier; configure those independently.

### AKS Mode and Capacity Decision

The 2026-11-17 requirement to specify AKS node VM SKUs supersedes the earlier Automatic-first evaluation. Standard permits explicit `vmSize` settings on system and workload pools. Start with one required `aksNodeVmSize` input applied to both pools; introduce separate pool-size inputs only if validated workload requirements justify them. Keep pool counts, autoscaler bounds, zones, and upgrade headroom explicit in the sizing design rather than assuming a VM SKU alone defines capacity.

Automatic remains a future alternative only if its node provisioning controls can satisfy an explicitly approved VM-selection contract. It must not be chosen while silently ignoring the purchaser's SKU. RabbitMQ and persistent disks alone are not reasons to reject Automatic. See Microsoft's [Automatic and Standard comparison](https://learn.microsoft.com/en-us/azure/aks/intro-aks-automatic).

Capacity is unknown. The provisional Standard envelope below is not an approved purchase or a validated minimum: three system nodes plus three application/worker nodes, each with at least four vCPUs, with at least 16 GiB RAM per application/worker node. RabbitMQ and processing may require additional capacity. Validate the selected VM SKU for Linux system pools, selected-region/zone availability, disk support, allocatable resources, subscription restrictions, and quota before installation.

Before approving sizing, establish peak concurrent users/requests, simultaneous processing jobs, typical/maximum dataset and upload sizes, worker memory/temp-disk usage, queue throughput/retention, and monthly budget. Include Kubernetes overhead and capacity for node/zone disruption and rolling upgrades; node autoscaling is not a substitute for application replicas or workload scaling. Benchmark these assumptions before claiming production capacity. No GPU capacity is selected.

Use a currently supported ingress/Gateway API implementation with proven HTTP and gRPC routes, TLS, streaming behavior, and request limits. Evaluate the WAF-protected web path separately; do not assume that every proxy, CDN, or gateway supports Arrow Flight end to end.

Offer the two networking profiles defined in section 3.2. The private profile preserves the previously requested private AKS management and data services; the non-private profile uses explicitly controlled public service access, not anonymous or unrestricted access. Public UI, docs, REST, MCP, and Flight endpoints still require domain, TLS, gateway, and application release gates. RabbitMQ and workers remain internal in either profile.

Retain RabbitMQ for compatibility. Service Bus is not a drop-in replacement. An externally managed RabbitMQ service is an alternative only after availability, private connectivity, security, ownership, and cost review.

Do not provision model hosting or GPU capacity by default. Review Insight model providers, data residency, and egress first. Airflow remains an external dependency unless source review establishes an approved requirement to host it.

### 2.1 Key Azure Resources for Bicep

The following is the proposed infrastructure inventory for the AKS architecture, not authorization to generate templates or deploy. "Core" means needed by the proposed design, subject to approval; existing landing-zone services should be referenced instead of duplicated. Counts, SKUs, API versions, cloud-specific DNS suffixes, and resource-group boundaries remain implementation decisions.

| Resource group | Key Azure resource types | Purpose and deployment boundary |
| --- | --- | --- |
| Environment foundation (core) | `Microsoft.Resources/resourceGroups` for an optional direct-deployment wrapper | Deploy the resource-group-scoped core into the customer's selected deployment group through the Solution Template Basics contract. Do not introduce a Managed Application resource group or pass a group name while deploying elsewhere. AKS owns its separate node resource group. |
| Network (core for AKS; customer-managed private topology conditional) | `Microsoft.Network/virtualNetworks`, `Microsoft.Network/virtualNetworks/subnets`, `Microsoft.Network/networkSecurityGroups`, `Microsoft.Network/routeTables` | In private mode, create the VNet from the requested CIDR and a validated subnet plan. AKS still needs node networking in non-private mode. Create NSGs/routes only where required; avoid duplicating AKS-managed resources. |
| Private DNS (private profile) | `Microsoft.Network/privateDnsZones`, `Microsoft.Network/privateDnsZones/virtualNetworkLinks` | Resolve private service endpoints from workloads, corporate clients, and the installer. Reference centrally owned zones only through an explicit reuse contract; choose AKS-managed or customer-managed cluster DNS explicitly. |
| Private service connectivity (private profile) | `Microsoft.Network/privateEndpoints`, `Microsoft.Network/privateEndpoints/privateDnsZoneGroups` | Private access to ACR, Key Vault, Blob, and any selected Azure Files account. PostgreSQL uses approved delegated-subnet integration or compatible Private Link, not both by default. Configure private AKS management through the cluster, not a duplicate endpoint. |
| AKS compute (core) | `Microsoft.ContainerService/managedClusters`, `Microsoft.ContainerService/managedClusters/agentPools` | Host the existing components with explicitly sized Standard node pools. Apply the selected VM SKU, management-access profile, Entra RBAC, OIDC/workload identity, CSI drivers, and monitoring. |
| Container images (core) | `Microsoft.ContainerRegistry/registries` | Accept Basic, Standard, or Premium. Reject Basic/Standard with private endpoints; never silently upgrade the selection. Bicep owns the registry and access; release tooling owns reviewed image publication/import and provenance. |
| PostgreSQL (core) | `Microsoft.DBforPostgreSQL/flexibleServers`, `Microsoft.DBforPostgreSQL/flexibleServers/databases`, `Microsoft.DBforPostgreSQL/flexibleServers/configurations`; `Microsoft.DBforPostgreSQL/flexibleServers/administrators` if separately selected | Accept administrator login and secure password; preserve password-compatible clients initially. Provision empty databases, approved HA/backup/storage settings, networking, and extension allowlist. SQL roles, grants, extension creation, and schema setup require controlled data-plane execution. HA is a server setting, not an independently managed standby. |
| Blob storage (core) | `Microsoft.Storage/storageAccounts`, `Microsoft.Storage/storageAccounts/blobServices`, `Microsoft.Storage/storageAccounts/blobServices/containers`, `Microsoft.Storage/storageAccounts/managementPolicies` | Map the requested redundancy to a supported account SKU and apply the explicit Shared Key permission. Anonymous blob access stays disabled in both access modes. Preserve application storage contracts; validate separate Azure Files account/protocol requirements if staging needs them. |
| Secrets (core) | `Microsoft.KeyVault/vaults`, `Microsoft.KeyVault/vaults/secrets` where secure parameter delivery is selected | Use RBAC and purge protection. Bicep may deliver secure parameter values to vault secrets; never embed literal credentials, expose them in outputs, or log them. Certificate import/renewal and runtime secret delivery require an approved process. |
| Managed identities and federation (core) | `Microsoft.ManagedIdentity/userAssignedIdentities`, `Microsoft.ManagedIdentity/userAssignedIdentities/federatedIdentityCredentials` | Separate platform, workload, bootstrap, and delivery identities as needed. Bind workload identities to exact AKS namespace/service-account subjects; bind CI federation to approved repository/environment subjects. These do not replace end-user sign-in. The pilot UI/API registrations and assignments are separately modeled with Microsoft Graph Bicep resources in `deployment/src/entraApplications.bicep`. |
| Authorization and protection (core) | `Microsoft.Authorization/roleAssignments`, `Microsoft.Authorization/locks` | Grant scoped registry pulls, data access, vault access, and deployment permissions. Apply approved deletion protection to critical data resources with documented maintenance/recovery exceptions. Azure RBAC does not replace PostgreSQL SQL grants or application authorization. |
| Logs and application telemetry (core) | `Microsoft.OperationalInsights/workspaces`, `Microsoft.Insights/components`, `Microsoft.Insights/diagnosticSettings`, `Microsoft.Insights/dataCollectionRules`, `Microsoft.Insights/dataCollectionRuleAssociations` | Provide Log Analytics, workspace-based Application Insights, and service/container telemetry collection as applicable. Reuse approved shared workspaces; application instrumentation and collector configuration are separate work. |
| Alerts and cost controls (core) | `Microsoft.Insights/actionGroups`, `Microsoft.Insights/metricAlerts`, `Microsoft.Insights/scheduledQueryRules`, `Microsoft.Consumption/budgets` | Route actionable platform/application alerts and budget notifications to named owners. Budgets notify; they do not impose a spending cap. |

### 2.2 Conditional Azure Resources

These are decision-dependent additions, not a requirement to provision every listed alternative.

| Capability | Candidate Azure resources | Include only when |
| --- | --- | --- |
| Public entry points and WAF | `Microsoft.Network/publicIPAddresses`; selected regional application gateway/WAF or edge service resources | The exposure matrix and HTTP/gRPC compatibility tests select an implementation. Bicep provisions customer-owned Azure gateway resources; Kubernetes owns routes and controller-managed load balancer configuration. Do not assume the web WAF path can carry Flight. |
| Egress and hub connectivity | `Microsoft.Network/natGateways`, `Microsoft.Network/azureFirewalls`, `Microsoft.Network/firewallPolicies`, `Microsoft.Network/virtualNetworks/virtualNetworkPeerings` | Required by the approved egress and landing-zone design. Prefer existing hub firewall/NAT services; do not deploy competing egress paths. |
| Corporate access and DNS forwarding | `Microsoft.Network/virtualNetworkGateways`, `Microsoft.Network/connections`, `Microsoft.Network/dnsResolvers` and associated endpoints/rulesets | Existing VPN/ExpressRoute and DNS forwarding cannot meet the private-access contract. These normally belong to the network team's shared infrastructure. |
| Public DNS | `Microsoft.Network/dnsZones` and approved record sets | Azure DNS is selected and zone ownership/delegation is approved. Otherwise consume the existing external DNS service. Certificate issuance/renewal remains separately owned. |
| Shared Insight staging | `Microsoft.Storage/storageAccounts/fileServices`, `Microsoft.Storage/storageAccounts/fileServices/shares` and a compatible storage account | Source review confirms shared files are required. Choose SMB/NFS, capacity, private endpoints, authentication, and retention explicitly; do not share a multi-writer DuckDB database. |
| Managed metrics and dashboards | `Microsoft.Monitor/accounts`, `Microsoft.Dashboard/grafana`, associated collection rules and access assignments | Managed Prometheus/Grafana is chosen for Kubernetes, broker, and worker metrics instead of an approved existing platform. |
| Backup vaults and additional recovery | `Microsoft.DataProtection/backupVaults` or `Microsoft.RecoveryServices/vaults` with workload-specific policies/protection resources; secondary-region resources if approved | The selected disk/file/AKS recovery design requires them and cloud/region support is verified. PostgreSQL native PITR and storage retention settings do not inherently require a separate vault. |
| Notification scale-out and email | `Microsoft.SignalRService/signalR` or an approved Redis service; `Microsoft.Communication/communicationServices`, `Microsoft.Communication/emailServices` and domain resources if Azure email is selected | Notifications require a managed backplane, or Azure Communication Services is selected over an existing approved mail provider. Both require application compatibility work; neither is a default dependency. |
| Private delivery runners | Approved VM/scale-set or other runner-hosting resources | The CI provider cannot supply runners with the required private connectivity. CI selection and runner lifecycle/security ownership must be agreed first. |

### 2.3 Bicep Ownership and Installation Boundary

- **Bicep-first orchestration:** Own every supported Azure control-plane resource declaratively, including supported AKS extensions and any approved `Microsoft.Resources/deploymentScripts` installation step. Do not require the purchaser to assemble the infrastructure manually or run a separate interactive Helm command as the intended Marketplace installation experience.
- **Kubernetes release:** Deployments/services, the RabbitMQ operator and cluster, routes, service accounts, secret-provider objects, PVCs, and jobs remain Kubernetes objects, not native Azure resource declarations. Reuse reviewed manifests through the smallest supported noninteractive installation mechanism orchestrated by Bicep. A supported extension or tightly scoped deployment script may run those steps; that does not make arbitrary Kubernetes resources native Bicep resources. Do not mandate a new Helm chart unless the chosen packaging mechanism requires it.
- **AKS/CSI-managed Azure resources:** Node VMs/scale sets, NICs, controller-managed load balancers, and dynamically provisioned Azure Disks are real Azure resources to cost and monitor, but must not also be independently declared in Bicep. RabbitMQ's proposed three durable disks are normally created through PVCs; declare `Microsoft.Compute/disks` only if static disks are explicitly selected, with one owner per resource.
- **Data-plane and identity setup:** SQL roles/grants, extension creation, schema setup, and application bootstrap need data-plane commands. Orchestrate them through a bounded, idempotent job/script where supported, with failures propagated to installation status. The approved Entra pilot registrations, API scope, direct user-role assignments, and optional explicitly enabled consent are declared through Microsoft Graph Bicep and invoked by the resource-group root. They still require separately authorized delegated Graph permissions and Entra roles; the UI client secret remains a separate Key Vault provisioning step. Image distribution remains separately owned.
- **Private installer access:** Any extension, job, or deployment script must have verified network/DNS access to the private API server, database, registry, and vault. Validate its identity, script storage, and key-access requirements; do not silently enable storage keys or public access just to make bootstrap work.
- **Excluded defaults:** No Service Bus replacement, model hosting, GPUs, Airflow, App Service, Container Apps, or secondary-region stack is added to the AKS bill of materials without a separate architecture decision.

Resource references: [AKS Bicep resource](https://learn.microsoft.com/en-us/azure/templates/microsoft.containerservice/managedclusters) and [PostgreSQL Flexible Server Bicep resource](https://learn.microsoft.com/en-us/azure/templates/microsoft.dbforpostgresql/flexibleservers). Select supported API versions for the approved cloud at implementation time; the reference's latest version is not automatically the production choice.

## 3. Decisions Required Before Implementation

| Decision | Proposed owner | Current status |
| --- | --- | --- |
| Commercial Azure or Azure Government | Cloud owner and security | Commercial Azure confirmed by user on 2026-11-16; do not copy Government endpoints from examples |
| Primary region and any recovery region | User and cloud owner | Region is purchaser-selected; East US is the initial target. Recovery region remains undecided |
| Subscription, landing zone, resource groups, existing services | Cloud owner | Solution Template deploys customer-owned resources into the purchaser's selected group; confirm any landing-zone reuse contracts |
| Public/private exposure, VPN, private DNS, egress, deployment access | Network and security | Parameterized private/non-private profiles; public application access is a separate exposure decision. Confirm CIDR, allowlists, DNS, egress, and installer connectivity |
| Identity provider and application registrations | Identity and application teams | Pilot UI/API registrations, scope, user roles, and direct assignments are modeled in the resource-group Bicep deployment; Graph delegated permissions and Entra admin-role approval, secure client-secret provisioning, and runtime validation remain required |
| Custom domains, certificates, DNS ownership | Network and application teams | Self-contained Azure setup where possible plus customer instructions confirmed; hostname strategy, DNS delegation, certificate delivery and renewal still need design |
| Insight source access, supported models, processing contracts | Insight team | Private submodule is not populated locally |
| SLO, recovery objectives, capacity, and budget | Product, operations, and finance | Capacity and budget explicitly unknown; provisional targets below still require approval |
| Compute mode, broker ownership, gateway, database versions | Architecture and platform | Standard with explicit node VM SKU is the revised proposal; counts, broker ownership, gateway, and database versions remain open |
| Marketplace offer and lifecycle | Product, publisher, and platform | Solution Template confirmed on 2026-11-17; customer-owned operation. Licensing, update/uninstall behavior, and support arrangements remain to be defined; no automatic publisher access |
| Private installation mechanism | Platform and delivery | Explore section 3.4 before user selection; no bootstrap mechanism has been approved |
| First Marketplace release boundary | Product and application teams | Explain section 3.6 before user selection; no approval to defer requested features or undertake broad feature completion |
| Storage key access and compatibility | Application, storage, and security | Purchaser must explicitly permit or deny Shared Key access; validate the selected setting against unchanged storage/CSI clients |

### 3.1 Required Deployment Inputs

The direct installer and Marketplace UI must use one documented parameter contract. Names below are proposed implementation names, not claims that templates already exist. Validate in the portal and deployment/preflight path; CLI deployment must not bypass cross-parameter checks.

| Input | Proposed parameter / type | Required behavior |
| --- | --- | --- |
| Deployment resource group | `resourceGroupName` / deployment-scope selection | Customer selects the group through Solution Template Basics. For direct use, an optional subscription-scoped wrapper accepts the name and creates/targets the approved group. The resource-group-scoped core uses its actual deployment scope; do not add a misleading duplicate core parameter or Managed Application group. |
| Deployment region | `location` / string | Customer-selectable supported Commercial Azure region; East US may be the initial UI default. Validate the complete service/SKU/zone combination, not AKS alone. Group metadata location need not equal every resource's selected region. |
| Private networking | `enablePrivateNetworking` / boolean | Explicit private or non-private profile. Recommend private as the initial UI default; the choice governs AKS management and data-service connectivity, not whether application endpoints may be public. |
| New VNet address space | `vnetAddressPrefix` / IPv4 CIDR string | Prompt and require a CIDR when private networking is selected. Reject malformed, overlapping, or insufficient ranges; show the derived subnet layout. Do not copy a fixed development address space or silently enlarge the customer's selection. Hide/ignore this input when the non-private profile does not create a customer-specified VNet. |
| Container registry tier | `containerRegistrySku` / string enum | Accept `Basic`, `Standard`, or `Premium`. Private ACR connectivity requires `Premium`; reject incompatible combinations with a clear message, not an automatic tier upgrade. |
| PostgreSQL administrator login | `postgresAdministratorLogin` / string | Required input validated against current Flexible Server username restrictions. Use for provisioning/bootstrap, not automatically as the application's permanent runtime login. |
| PostgreSQL administrator password | `postgresAdministratorPassword` / secure string | Required secure entry with confirmation and service password-policy validation. Use Bicep `@secure()`/ARM `secureString`; no sample/default password, source-controlled parameter value, plain-text output, command-line argument, or deployment-script log. |
| Storage redundancy | `storageRedundancy` / string enum | Offer supported `LRS`, `ZRS`, `GRS`, `RAGRS`, `GZRS`, `RAGZRS`; map to `Standard_*` SKUs for the general-purpose Blob account. Filter/reject unsupported region/account/protocol combinations. Geo-redundancy is not a second application deployment or a tested recovery process. |
| Permission for storage key access | `allowStorageSharedKeyAccess` / boolean | Explicit customer choice mapped to storage `allowSharedKeyAccess`. This means Storage Shared Key/account-key-based authorization, not ACR admin credentials, AKS local admin, or PostgreSQL password authentication. Keep anonymous blob access disabled regardless. Explain compatibility and key-handling implications before accepting the choice. |
| AKS node VM SKU | `aksNodeVmSize` / string | Required customer-selected VM size applied to the initial system and workload pools. Filter/validate by region, zones, Linux/system-pool support, resources, disk support, restrictions, and quota. Do not confuse it with the AKS control-plane pricing tier. |

Actual values are not requested or stored in this plan. Additional application inputs still include domains/certificates, Okta registration, runtime secrets, model/SMTP endpoints, initial administrator, and approved node counts/scaling bounds. Do not substitute development defaults for them.

**VNet sizing:** Derive the minimum acceptable address space from the approved network model, maximum system/workload node counts, upgrade surge, and subnet requirements. Reserve separate space for nodes, private endpoints, and delegated PostgreSQL if selected; reserve an API-server subnet only if the selected AKS networking mode needs it. With Azure CNI Overlay, pod and service CIDRs remain separate non-overlapping ranges rather than automatically consuming the customer's node subnet. The plan does not yet establish a universally correct `/16`, `/20`, or other minimum. The UI must request the CIDR and reject an undersized range against the documented subnet calculation.

**Storage key compatibility:** The unchanged Azure Blob clients and SAS generation currently use connection strings/Shared Key. Allowing keys is a deliberate compatibility option, not an implicit security bypass; deliver credentials securely, limit their consumers, and document rotation. If keys are denied, first prove a supported existing storage/CSI path works without them, or obtain approval for the smallest necessary identity-compatible change. Reject an unsupported full-install parameter combination before provisioning; never deploy a known-broken application, silently re-enable keys, or automatically refactor every storage consumer. A separate Azure Files account must also satisfy the explicit key policy and its own redundancy/protocol support; premium file shares do not inherit all general-purpose Blob redundancy options.

### 3.2 Networking Profiles

| Behavior | Private networking enabled | Private networking disabled |
| --- | --- | --- |
| VNet | Create the requested, validated CIDR and derived subnets | AKS still has node networking; use supported AKS-managed networking unless an explicit custom-network contract is later approved. This option does not mean "no VNet anywhere." |
| AKS API server | Private management endpoint | Authenticated public management endpoint restricted to approved administrator/installer source CIDRs; do not default to unrestricted administration |
| PostgreSQL | Selected delegated-subnet or Private Link topology | TLS-protected public endpoint with explicit approved firewall rules; no blanket "all Azure services" rule |
| Registry, storage, vault | Private service connectivity/DNS and public network access disabled; ACR must be Premium | Authenticated public service endpoints, with supported firewall/IP restrictions where available; registry admin and anonymous data access remain disabled |
| Application ingress | Public HTTPS and approved gRPC access can coexist with private backends, subject to release gates | Same explicit application exposure and TLS gates |
| Broker and workers | Internal only | Internal only |
| Installer and bootstrap | Must reach private management/data endpoints and resolve private DNS | Must be covered by the selected public endpoint allowlists |

Public/non-private deployment therefore also needs explicit management/database source allowlists. Validate tier-specific capabilities: do not promise Basic/Standard ACR supports Premium networking controls. Endpoint authorization, TLS, and secret protection are mandatory in both profiles.

### 3.3 Marketplace Packaging and Minimal-Change Rules

1. **Keep one Bicep infrastructure implementation.** Build a resource-group-scoped core and reusable modules. Add a thin direct-deployment wrapper only where resource-group creation is needed; do not force a subscription-scoped template into a resource-group Marketplace package.
2. **Compile the publishing artifact.** Marketplace consumes the supported ARM JSON deployment package, not raw Bicep source. Generate `mainTemplate.json` from Bicep and author `createUiDefinition.json` for the customer-facing controls. Keep the contracts in sync and package the required files and approved supporting artifacts. Validate the generated ARM language/features against Solution Template publishing requirements; do not apply a Managed Application-only restriction to this selected offer model.
3. **Use the confirmed Solution Template ownership model.** Customers own and operate the deployed resources. Do not introduce a Managed Application wrapper, managed resource group, publisher authorizations, or deny-assignment model. Define optional support access separately and explicitly, together with licensing, upgrades, and data-preserving uninstall behavior. Hosting on AKS does not change this into the distinct Kubernetes Application offer model.
4. **Install noninteractively.** Use Bicep for the Azure infrastructure and supported orchestration. Select a Marketplace-supported extension or bounded deployment-script/job mechanism for existing Kubernetes resources and bootstrap. Verify private-network reachability, secure credential delivery, idempotency, retries, upgrade semantics, and failure propagation. Do not assume a customer workstation, publisher developer credentials, or an external interactive Helm step.
5. **Preserve application behavior first.** Reuse the current service separation, ports, environment variables, storage authentication when explicitly allowed, and reviewed images. Isolate unavoidable changes with a concrete incompatibility, smallest proposed patch, focused tests, and explicit approval. Dependency fixes and genuine release blockers remain visible; broad authentication, storage, migration, or telemetry rewrites are not automatically authorized deployment work.
6. **Resolve image/configuration distribution.** Define how Marketplace installations obtain reviewed immutable images and how a selected customer ACR is populated. Existing UI browser configuration is build-time; prove a customer-specific URL/configuration strategy that works with the publishing model. Do not assume pod environment variables change an already-built browser bundle or run a hidden per-customer source build during ARM deployment. Any required small configuration change needs separate justification.
7. **Validate the customer experience.** Test the compiled template with Marketplace ARM-template tooling, the portal UI definition, and parameter-to-resource mappings. Exercise both network profiles and all supported tier/redundancy/key-access combinations, including intentionally rejected combinations, in authorized environments. Compilation alone does not establish Marketplace certification.

### 3.4 Private Installation Mechanism: Options Under Review

The private profile creates an additional problem beyond provisioning Azure resources: something must reach the private Kubernetes API and data services to install workloads, configure secrets, and bootstrap the database. The customer's browser does not need that connectivity if installation runs inside the customer's Azure environment. Bicep can orchestrate that execution, but does not itself execute arbitrary Kubernetes or SQL operations.

| Candidate | How it works | Benefits | Tradeoffs and required proof |
| --- | --- | --- | --- |
| VNet-connected deployment script | Bicep declares `Microsoft.Resources/deploymentScripts`; its temporary Azure Container Instance runs in a delegated subnet with a scoped managed identity | Fits Bicep-first installation; no permanent installer VM or customer workstation required | Adds installer subnet, script storage/private DNS, permissions and cleanup requirements. Verify tools, AKS Entra authentication, database access, image delivery, outbound dependencies, and script-storage behavior when Shared Key access is denied. Current private-script documentation is not proof that every runtime/key-policy combination works. |
| Bicep-managed Flux GitOps extension | Bicep provisions the supported cluster extension and configuration; in-cluster controllers pull versioned deployment artifacts and apply manifests/jobs | Can support installation, reconciliation, and later upgrades without inbound access from a customer workstation | Adds a persistent controller and artifact-source/authentication/egress contract. Verify regional support, bootstrap ordering, secrets, customer ownership of reconciliation, and how application readiness/failures are reflected in the Marketplace deployment result. Does not require a new application Helm chart merely to use GitOps. |
| Customer-network runner or bootstrap host | An authorized host inside/connected to the VNet runs the reviewed installation steps | Familiar tooling and direct private connectivity; possible fallback for restrictive customer environments | An existing runner creates a customer prerequisite; provisioning a new host adds cost, patching and cleanup. Less self-contained unless its lifecycle is also included. Not assumed to be the default Marketplace flow. |

**Exploration order, not a selection:** Assess the temporary VNet-connected deployment script first for minimal persistent infrastructure, and compare Flux if ongoing reconciliation is wanted. Neither is approved yet. In an explicitly authorized test environment, prove private API authentication without local admin, least-privilege RBAC and propagation handling, private DNS/service access, permitted-key and denied-key behavior, image acquisition, bounded retries, failure reporting, rerun safety, and cleanup.

AKS Run Command is not the proposed automation backbone. Microsoft documents it as not intended for programmatic access, with scheduling and output limits; retain it as an optional operator troubleshooting tool rather than assuming it solves reliable Marketplace installation.

### 3.5 Customer URLs, Certificates, DNS, and Sign-In

- **Self-contained where possible:** Parameterize the application origin/hostnames and configure supported Azure ingress, endpoint outputs, and Azure DNS records when the customer supplies an authorized zone. Creating a DNS zone does not delegate a domain the customer owns at an external registrar.
- **Document customer-owned steps:** Provide the exact records/targets, domain-delegation procedure, certificate acquisition/import or supported automated-issuance path, Key Vault permissions, renewal ownership, and verification steps. Do not promise trusted HTTPS on an arbitrary generated hostname before verifying the selected ingress/certificate mechanism.
- **Avoid an image-per-customer assumption:** Prefer a verified same-origin routing or runtime public-configuration approach if the current UI permits it. Otherwise document and approve the smallest required configuration patch. Instructions for DNS/certificates do not change the browser settings already compiled into a published image.
- **Keep identity setup explicit:** Retain Okta support and add the requested independent Entra sign-in option. Define which providers can be enabled for an installation, registrations, callback/logout URLs, API scopes/audience, tenant restrictions, consent, refresh, claims, and account/role mapping. Validate an Entra-only installation if that is offered; do not require Okta credentials unintentionally just because the original configuration did.
- **Separate application and platform Entra:** AKS administrator/workload identity integration is different from users signing in to DeepLynx. Existing backend Entra token handling is not proof of working browser sign-in. The Graph Bicep module runs from the resource-group root but requires delegated Graph permissions and Entra directory roles beyond Azure RBAC; tenant-wide API consent is an explicit opt-in, not silently granted.
- **Define the order:** Establish the hostname/configuration contract, prepare identity registrations and certificate/DNS prerequisites, run infrastructure/bootstrap, configure ingress and runtime values, then validate browser/API login and certificate renewal. List any unavoidable customer action before promising one-click installation.

### 3.6 Meaning of the First Release Boundary

"First release" means the capabilities that the first published Marketplace package promises to install and support. It is not a request to drop components, replace working application behavior, or broaden deployment work into a general rewrite.

| Capability | Deployment work versus application work | Decision status |
| --- | --- | --- |
| API, UI, documentation, storage and database | Provision, configure, bootstrap, and validate existing behavior with minimal changes | Target topology retained; detailed acceptance evidence still required |
| MCP and Insight processing | Package and validate the existing transports/workers, private source, models, queues and storage contracts | Target topology retained; readiness is not established by Azure resource creation |
| Additional Entra sign-in | A requested, bounded application enhancement: UI provider/selection and refresh plus verified API token/claims handling | Desired capability confirmed; exact inclusion/acceptance in the first package remains for discussion |
| Public Arrow Flight/gRPC | Network routing alone is insufficient: current uploads acknowledge `not_persisted`, and downloads use a placeholder ticket and payload-supplied user ID | Public functionality requires separate feature completion and acceptance; do not expose it as production-ready meanwhile |

The choice to discuss is whether the first package installs the validated existing feature set plus specifically approved small enhancements, leaving unfinished public Flight unavailable, or whether publication must wait for all target capabilities, including completed Flight, to pass acceptance. Completing missing Flight behavior is materially different from configuring an ingress port. No choice has been made, and no requested feature is silently removed by this explanation.

## 4. Provisional Targets

These are planning assumptions, not validated capacity, contractual SLAs, or approved recovery commitments.

| Area | Proposed starting target | Validation needed |
| --- | --- | --- |
| Availability | 99.9% monthly user-facing availability | Define dependency coverage, maintenance treatment, and measurement |
| Topology | One primary region, three availability zones where supported | Verify selected-cloud services, SKUs, and quotas |
| Recovery | RPO <= 15 minutes; RTO <= 4 hours for recoverable critical-data failures | Measure database, storage, queue, and encryption-key recovery separately |
| Regional disaster | Separate decision | Whole-region recovery may require secondary-region resources and different targets |
| Web replicas | At least two API, UI, MCP, and Insight FastAPI replicas where state permits; redundant docs hosting | Prove sessions, keys, caches, transport behavior, and failure recovery |
| RabbitMQ | Three brokers distributed across failure domains | Validate quorum queues, disk placement, redelivery, and restore |
| AKS Standard starting envelope | Three system nodes with at least four vCPUs each; three application/worker nodes with at least four vCPUs and 16 GiB each | Purchaser supplies the VM SKU; validate allocatable capacity, counts, autoscaler bounds, quota, and upgrade headroom. These counts are not yet approved defaults |
| PostgreSQL | General Purpose starting envelope: four vCPUs, 16 GiB, 128 GiB storage with growth and HA | Validate vector index memory, connection budgets, IOPS, supported SKUs, and cost |
| Processing capacity | Queue-driven worker concurrency and scaling | Agree dataset sizes, latency, throughput, temporary disk, and memory targets |
| Request sizes and streams | Agreed end-to-end upload and stream limits | API permits up to 2 GiB request bodies, but clients and every proxy must be tested |

Do not use Spot capacity for critical web services or brokers. Consider it later only for retry-safe batch processing. Disk and file-share capacity, throughput, and IOPS require measurement rather than copying development defaults.

## 5. Task Plan

Architecture decisions are in progress; the confirmed direction is recorded above. Implementation tasks below remain incomplete until their full acceptance criteria are met. Proposed owners identify responsibilities, not assigned individuals.

### Phase 1: Decisions and Readiness

1. [ ] **Confirm the remaining parameter and Marketplace contract.** Owner: product, publisher, and cloud owner. Retain the confirmed Solution Template/customer-ownership model. Approve section 3.1, supported regions, naming/tags, lifecycle/support arrangements, policy, and data classification. Separate required purchaser inputs from optional advanced sizing. Inventory existing services only when needed and authorized; reference rather than recreate them.
2. [ ] **Approve both network and exposure profiles.** Owner: network and security. Document access to UI, docs, REST, MCP, Flight, AKS management, and data services. Specify CIDR sizing/subnet derivation, overlap checks, public-mode allowlists, domains, certificates, private DNS, corporate access, egress, and noninteractive installer connectivity. Verify private mode requires Premium ACR and unsupported combinations fail clearly.
3. [ ] **Preserve authentication and scope additions.** Owner: identity and application teams. Define supported Okta/Entra selections and registrations, issuer/audience restrictions, claims, groups, redirects/logout, scopes, tokens, service accounts, and MCP clients. Specify the requested separate Entra sign-in option, including refresh, account mapping, focused changes, and first-release acceptance. Keep platform Entra/workload identity separate from user authentication; do not make Okta registration an unconditional prerequisite for an offered Entra-only installation.
4. [ ] **Approve capacity, cost, and recovery targets.** Owner: product, operations, and finance. Supply expected concurrency, data sizes, file sizes, processing latency, and budget. Price nodes/control plane, HA PostgreSQL, private ACR, storage/disks/backups, gateways/WAF, egress/firewall, DNS, monitoring, CI runners, and model usage. Verify regional service support, policies, quotas, and Government-cloud differences. No current pricing or quota checks have been performed.
5. [ ] **Obtain and assess Insight source.** Owner: engineering and Insight team. Obtain authorized access to the private submodule, pin a reviewed commit, and establish build-runner connectivity. Review dependencies, health checks, models, native libraries, credentials, queue topology, storage, and worker idempotency. Its empty local folder prevents a complete readiness assessment today.
6. [ ] **Approve the minimal-change architecture.** Owner: architecture and platform. Record explicit Standard AKS node sizing, PostgreSQL versions and password-compatible bootstrap, storage redundancy/key-access behavior, broker operation, ingress, Marketplace model, ownership, costs, and residual risks. List each unavoidable application change separately with its justification. Do not equate infrastructure implementation approval with permission for broad application refactoring.

**Exit criteria:** Cloud, region, access requirements, authentication approach, source access, ownership, cost envelope, and architecture are approved. Unresolved items remain tracked blockers, not implicit defaults.

### Phase 2: Application and Container Readiness

7. [ ] **Resolve dependency findings.** Owner: backend and security. Address vulnerable `System.Security.Cryptography.Xml` 8.0.4 and `System.Security.Cryptography.Pkcs` 8.0.1 dependency chains, the EF Core Relational 10.0.0 versus 10.0.2 conflict, and the redundant old Cookies reference. Choose compatible patched versions and test them. Scan .NET, npm, Python, and base images; reject unaccepted high/critical findings. The earlier solution build completed with zero errors and 33 warnings; this is not a production certification.
8. [ ] **Produce hardened component images.** Owner: build and application teams. Build API, UI, docs, MCP, Insight, and worker images separately with supported pinned bases, SBOMs, signatures, and provenance. Publish the API and migration artifact deliberately rather than publishing the entire solution into one directory. Remove or parameterize internal certificate downloads, prohibit TLS-verification bypasses, run non-root, restrict capabilities, and verify writable temporary/cache locations and native DuckDB/PDF/OCR dependencies. Keep secrets out of build arguments, image layers, and public bundles. Prepackage DuckDB extensions or approve limited artifact egress for runtime installation.
9. [ ] **Configure compatible database access.** Owner: backend and database teams. Accept the secure administrator credentials, provision the server, and deliver bootstrap/runtime credentials through the approved secret process. Prefer existing configuration for certificate-validating TLS and prevent development fallback; verify the effective connection string rather than assuming environment variables preserve TLS settings. Separate admin/bootstrap and runtime roles as current startup behavior permits. Passwordless database clients are a later, separately approved change, not the initial deployment prerequisite.
10. [ ] **Validate storage access choices without a blanket rewrite.** Owner: storage and application teams. Map redundancy and `allowStorageSharedKeyAccess` to Bicep settings and check file operations, validation, SAS generation, DuckDB, maintenance, logos, Insight, and CSI mounts. Preserve existing key-based clients when the customer explicitly permits them, with secure delivery and rotation. If keys are denied, prove a supported alternative or propose the smallest necessary change; reject unsupported installations before provisioning. Private storage still needs a browser/network access design; SAS does not bypass network isolation.
11. [ ] **Define production configuration and secrets.** Owner: application and identity teams. Create a per-service configuration matrix covering Nexus `POSTGRES_*`, Insight `PG_*`, JWT/session secrets, encryption key/IV, endpoints, SMTP, invitation URLs, initial administrator, and API version. Deliver runtime secrets through Key Vault integration. The internal Nexus JWT signing secret is not an IdP client secret. Disable development authentication bypasses, remove sample credentials, sanitize logs, and configure exact CORS origins, forwarded-header trust, HTTPS, and secure cookies. A non-Okta choice requires provider, refresh, and claims work in the UI.
12. [ ] **Validate persistence and replica-safe operation.** Owner: application and platform teams. First test existing configuration/mounts for durable Data Protection keys, encryption keys, UI sessions, MCP behavior, permission caches, and object writes. Choose conservative replicas/rollout behavior until proven. Request a narrow code change only where configuration cannot provide required correctness or recovery. Notification scale-out/backplanes require a separate need; memory caching alone does not justify Redis. Keep temporary files, staging, durable objects, and database files distinct.
13. [ ] **Orchestrate existing bootstrap and verify probes.** Owner: backend and database teams. Reuse current extension checks and both-context migration sequencing where safe, with serialized installation/startup and clear failure reporting. Use a bounded job/script for database roles, extensions, empty schemas, administrator and storage setup where existing tooling supports it. A migration-only artifact or disabling startup migrations is a separately justified change, not an automatic rewrite. Validate existing health endpoints; never claim dependency readiness from an unconditional health response or cause liveness restart storms.
14. [ ] **Gate public Arrow Flight against the approved release scope.** Owner: product, API, and security teams. The inspected implementation reports uploads as `not_persisted`; downloads use placeholder tickets and a caller-supplied user ID. If public Flight is included, separately approve and implement durable uploads, authenticated subject-to-resource authorization, ticket integrity/expiry/replay rules, quotas, cancellation, backpressure, and safe logging. Reject unauthenticated and cross-tenant access. Do not expose public Flight until functional and security tests pass. If deferred by explicit decision, document its unavailability rather than claiming support. Bicep cannot supply missing application behavior.
15. [ ] **Validate Insight, MCP, and email integrations.** Owner: Insight, application, and security teams. Review every Compose worker type, broker TLS/vhosts, durable queues, acknowledgments, retries, dead-letter handling, deduplication, concurrency, and temporary storage. Verify model endpoint access and residency and internal-only Insight authorization. Test MCP ingress authentication, tool authorization, API-version compatibility, and streaming. Replace the internal SMTP dependency with an approved TLS-authenticated relay/provider and verified sender domain. Do not silently add Airflow or hosted models to scope.

**Exit criteria:** Reviewed images/configuration, controlled schema setup, verified selected credential/storage modes, safe persistence/replica behavior, and functional/security checks. Separate minimal required patches from optional modernization. Insight readiness and public Flight completion remain release blockers for those capabilities; do not claim infrastructure work implements missing application features.

### Phase 3: Bicep, Workloads, and Delivery

16. [ ] **Author the parameterized Bicep core and publishing UI.** Owner: infrastructure and publisher teams. Implement section 3.1 with a resource-group-scoped core, conditional network resources, explicit node VM SKU, selected ACR tier, secure PostgreSQL credentials, storage redundancy/key permission, identities, monitoring, and RBAC. Add an optional direct-deployment scope wrapper and Marketplace UI/build packaging. Use stable role-assignment identifiers, verified APIs, and explicit reuse contracts. Compile the same source to the Marketplace `mainTemplate.json`; never store/output credentials or hand-maintain a divergent ARM template.
17. [ ] **Implement the selected networking/security profile.** Owner: platform, network, and security teams. Derive and validate subnets from the supplied CIDR for private mode; configure DNS/private connectivity and installer reachability. For non-private mode, apply explicit management/database allowlists and supported endpoint controls. Keep AKS local admin, registry admin, and anonymous storage access disabled in both modes. Apply RBAC, Key Vault purge protection, TLS, retention, and approved data protection. Storage Shared Key permission follows the explicit customer choice and compatibility checks, not an unconditional toggle.
18. [ ] **Provision parameterized data and storage services.** Owner: infrastructure and database teams. Set the secure PostgreSQL administrator login/password, approved version/SKU, empty database, extension allowlist, HA/PITR/backup settings, and selected network mode. Map Blob redundancy to supported SKUs; validate any separate Files account/protocol and shared-key policy. Orchestrate roles/extensions/schema through controlled data-plane steps. Configure retained broker/staging volumes with measured capacity and recovery requirements. Do not move PostgreSQL into AKS or confuse storage replication with database HA.
19. [ ] **Package the smallest Kubernetes installation layer.** Owner: platform and application teams. Adapt the existing development manifest's component/configuration contracts into parameterized production artifacts while preserving the original example. Separate workloads/services and operator/CRD/job ordering; apply required secrets, volumes, routes, resource/security settings, and safe rollout policies. Select the smallest supported noninteractive mechanism that Bicep/Marketplace can orchestrate; a new Helm chart is not assumed. Verify idempotent install/update and explicit failure reporting without granting broad cluster permissions.
20. [ ] **Build and validate the Marketplace release package.** Owner: delivery, publisher, and security teams. Confirm CI ownership and implement the selected Solution Template contract. Produce versioned `mainTemplate.json`, `createUiDefinition.json`, supporting installation artifacts, and the offer ZIP from reviewed sources. Test secure parameter handling, UI mappings, supported ARM language/features, direct install parity, image distribution, and customer-specific UI configuration. Include Bicep lint/build/security checks, Marketplace ARM-template tests, portal UI tests, Kubernetes validation, and relevant application/image tests. Use scoped OIDC identities for CI and a separately authorized disposable environment for live installation tests.
21. [ ] **Implement observability and operational controls.** Owner: operations and application teams. Correlate API/UI/MCP/Insight/job telemetry, make database logging optional with retention, and avoid relying solely on the application database for monitoring. Alert on availability, latency, errors, auth failures, queue depth/age/dead letters, worker failures, database capacity/connections, vector failures, storage capacity/IOPS, pod/node failures, certificates, and spend. Define retention, sampling, action groups, on-call ownership, and dashboards. Exclude tokens, claims, sensitive document content, and SAS URLs. Document key backup and rotation without losing encrypted configuration or invalidating recoverability; never regenerate encryption keys on redeployment.

**Exit criteria:** Versioned infrastructure and workload artifacts, least-privilege delivery identities, a reviewed resource-change preview, reproducible builds, and operational monitoring/runbooks. No resource creation is authorized by completing these artifacts alone.

### Phase 4: Verification, Approval, and Future Rollout

22. [ ] **Complete parameter/profile preflight validation.** Owner: delivery and platform teams. Verify source access, builds, selected-region service/VM/storage support, quotas, policy, RBAC, certificates, identity, models, SMTP, and costs. Test CIDR sizing/overlap, private mode plus non-Premium ACR rejection, unsupported storage combinations, key-disabled client incompatibility, and invalid admin credentials without exposing secrets. Compile/lint Bicep, validate Marketplace UI/ARM mappings, and run authorized validation/what-if with no unapproved deletes or exposure outside the selected profile. Validate rendered Kubernetes configuration. These checks are planned, not already passed.
23. [ ] **Run functional and security acceptance tests.** Owner: QA, application, and security teams. In the approved disposable environment, test login/refresh/logout, administrator bootstrap, roles and cross-organization denials, UI REST version and MCP contract compatibility, docs routing/search assets, MCP initialization/tools/streaming, Flight TLS/persistence/tickets, Blob operations from actual client networks, logos, OLAP CSV/parquet, DuckDB extension availability, every Insight stage, model selection, and invitations. Verify internal endpoints are not publicly reachable and expired/missing/incorrectly scoped tokens fail safely.
24. [ ] **Prove performance and recovery.** Owner: QA, operations, and platform teams. Exercise concurrency, agreed file/stream sizes, memory/temp storage pressure, worker backpressure, and database pool budgets. Test pod replacement, node drains, zone-disruption scenarios, broker leader failure, redelivery, and network faults. Verify durable links/sessions survive restarts and no shared-file corruption occurs. Restore database, Blob/files, broker definitions/queued work, and matching keys into isolated targets and measure RPO/RTO. Enabling backups is not evidence of a successful restore.
25. [ ] **Obtain explicit deployment authorization.** Owner: product, cloud owner, security, operations, and finance. Review the final cloud/subscription/resource groups/region, resource/SKU/cost and exposure matrix, what-if output, acceptance evidence, unresolved risks, named owners, and rollback procedures. Obtain separate approval before creating resources in production or any test environment. Temporary validation resources require their own earlier authorization; they must not wait for final production sign-off.
26. [ ] **Execute the future staged rollout only after authorization.** Owner: delivery and operations. Apply foundation/network/DNS/identities/vault/registry, publish approved images, provision data services and AKS, configure workload identity/secrets/platform components, run database bootstrap and both migrations, then release broker and application workloads. Respect per-service dependencies; Insight must not receive work before its database/broker and API dependencies are ready. Keep public traffic closed until smoke tests pass, then enable approved DNS/routes and observe a staged release. Roll back application images by digest; use expand/contract schema changes and tested forward fixes/restore instead of automatic destructive down migrations. Pause/drain jobs safely and account for writes made after a restore point.
27. [ ] **Complete production handoff.** Owner: application, platform, security, identity, operations, and finance. Deliver resource inventory/endpoints without secrets, cost/limit reporting, SLO dashboards, and procedures for incidents, restore, rotation, patching, certificate renewal, upgrades, scaling, and approved decommissioning. Assign ongoing support and schedule recovery exercises. Obtain production acceptance sign-off.

**Exit criteria:** All required acceptance evidence and approvals exist, the authorized release is observed, and operational owners accept the system. No zero-downtime or recovery guarantee is assumed without evidence.

## 6. Dependencies and Approval Gates

- Tasks 1-6 establish the architecture. Insight access can proceed while network and identity teams resolve their decisions.
- Tasks 7-15 can proceed in parallel once interfaces and ownership are agreed. Flight functionality/security and private Insight assessment remain mandatory gates.
- Tasks 16-21 can proceed alongside application readiness after implementation approval.
- Verification design can begin early; actual cloud testing requires implemented artifacts and explicit environment authorization.
- Task 25 is the production deployment gate. Any earlier validation-environment provisioning requires separate authorization, not implied permission.
- Task 26 depends on both application readiness and verified infrastructure; task 27 completes operational acceptance.
- Cloud, region, networking, and identity decisions must not be filled in with assumed production values.
- Customer choices are inputs, not permission to accept invalid combinations. Enforce the parameter matrix before creating resources; never silently upgrade tiers, enlarge CIDRs, enable keys, or weaken endpoint controls.
- Minimal application change is a design constraint. Record and approve each unavoidable patch separately; Marketplace packaging does not imply a broad modernization project.

## 7. Planned Deliverables

The approved direction is being recorded in this plan first. The paths below are proposed future artifacts, not generated infrastructure or claims that those files already exist.

```text
infra/
  main.bicep                 # resource-group-scoped infrastructure core
  deploy.bicep               # optional direct-install resource-group wrapper
  bicepconfig.json
  modules/
    network.bicep
    private-dns.bicep
    identity.bicep
    registry.bicep
    key-vault.bicep
    postgresql.bicep
    storage.bicep
    aks.bicep
    ingress.bicep
    observability.bicep
    rbac.bicep
    budgets.bicep
    bootstrap.bicep          # approved extension/script orchestration only
  parameters/
    production.bicepparam
kubernetes/
  production/                # minimal parameterized workload artifacts
marketplace/
  createUiDefinition.json
  <build-generated package: mainTemplate.json + UI + approved artifacts>
documentation/
  azure-deployment-plan.md
  <approved operational runbooks>
<CI definitions after provider confirmation>
```

Finalize module boundaries during implementation review. Do not add resources merely to populate this proposed structure. Compile publishing JSON/ZIP from Bicep rather than creating a second infrastructure implementation. Parameter examples must not contain passwords or other secret values. No replacement Helm chart or interactive installer is implied by these paths.

## 8. Repository Evidence and Reuse Points

Observations reflect the code reviewed on 2026-10-21 and must be revalidated before implementation.

| Existing source | Planning relevance |
| --- | --- |
| [README](../README.md) | Insight profile, database setup, model configuration, and browser build-time settings |
| [Docker Compose](../docker-compose.yaml) | Full service/worker inventory, ports, staging volumes, and development configuration; not production secrets |
| [Submodule configuration](../.gitmodules) | Private Insight source dependency; its local directory was empty during review |
| [API startup](../deeplynx.api/Program.cs) | CORS, logging, Data Protection, SignalR, Npgsql, automatic migrations, and health response |
| [Production listeners](../deeplynx.api/appsettings.Production.json) | Separate HTTP/1 REST and HTTP/2 gRPC ports |
| [Connection provider](../deeplynx.api/ConnectionStringsProvider.cs) | Current environment/fallback connection-string construction |
| [Flight server](../deeplynx.api/Services/NexusFlightServer.cs) | Upload persistence and download-ticket release blockers |
| [Migration runner](../deeplynx.datalayer/MigrationRunner/MigrationRunner.cs) | Existing sequencing for both database contexts |
| [Vector validator](../deeplynx.datalayer/Validators/PgvectorExtensionValidator.cs) | Runtime extension validation and automatic enablement to separate from privileged bootstrap |
| [Azure files](../deeplynx.business/FileAzureBusiness.cs) | Connection-string clients and Shared Key-dependent SAS generation |
| [Storage configuration](../deeplynx.business/ObjectStorageBusiness.cs) | Storage validation and encrypted configuration contracts |
| [OLAP](../deeplynx.business/OlapBusiness.cs) | In-memory DuckDB, runtime Azure extension loading, and connection-string authentication |
| [Maintenance](../deeplynx.business/MaintenanceBusiness.cs) | Storage consumers and local-path maintenance |
| [Organizations](../deeplynx.business/OrganizationBusiness.cs) and [projects](../deeplynx.business/ProjectBusiness.cs) | Additional storage/logo paths requiring review |
| [Encryption helper](../deeplynx.helpers/EncryptionHelper.cs) | Persistent encryption-key/IV lifetime and recovery requirements |
| [Authentication middleware](../deeplynx.helpers/Middleware/NexusAuthenticationMiddleware.cs) | Separate internal symmetric-token and OIDC RSA paths |
| [User context middleware](../deeplynx.helpers/Middleware/UserContextMiddleware.cs) | Context, permission-cache behavior, and claims logging |
| [UI authentication](../deeplynx.UI/auth.ts) | Okta-specific provider, token refresh, and session behavior |
| [UI configuration](../deeplynx.UI/next.config.ts) and [package scripts](../deeplynx.UI/package.json) | Standalone hosting and Playwright tests |
| [Docs configuration](../deeplynx.docs/next.config.mjs) and [package scripts](../deeplynx.docs/package.json) | `/docs` base path, standalone hosting, and Pagefind postbuild |
| [MCP startup](../deeplynx.mcp/Program.cs) and [client factory](../deeplynx.mcp/helpers/AuthenticatedHttpClientFactory.cs) | HTTP transport, forwarded bearer token, and API-version pinning |
| [Public API Dockerfile](../Dockerfiles/server/Dockerfile.public) and [UI Dockerfile](../Dockerfiles/ui/Dockerfile.local) | Build/publish scope, secret arguments, execution user, and certificate dependencies to harden |
| [Sandbox Kubernetes example](../kubernetes/sandbox.yaml) and [development example](../kubernetes/development.yaml) | Existing topology references, not approved production templates |
| [Test project](../deeplynx.tests/deeplynx.tests.csproj) | PostgreSQL, Redis, and Azurite Testcontainers dependencies and package warnings |

## 9. Verification Boundaries and References

The earlier planning snapshot reported a local solution build with zero errors and 33 warnings; that is historical evidence, not validation of the current deployment design. This 2026-11-17 revision is documentation-only. No application/infrastructure tests, Insight assessment, Azure inventory, pricing/quota checks, Marketplace validation, deployment, or workload compatibility proof was performed for this revision.

Microsoft documentation consulted for the proposal:

- [PostgreSQL Flexible Server vector support](https://learn.microsoft.com/en-us/azure/postgresql/extensions/how-to-use-pgvector): `vector` must be allowlisted and enabled per database.
- [PostgreSQL extension allowlisting](https://learn.microsoft.com/en-us/azure/postgresql/extensions/how-to-allow-extensions): server configuration is separate from database-level extension creation.
- [Container Apps ingress](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview): native HTTP/2/gRPC support and ingress/protocol limits.
- [App Service gRPC](https://learn.microsoft.com/en-us/azure/app-service/configure-grpc): Linux support with HTTP/2 configuration and a dedicated port.
- [AKS reliability practices](https://learn.microsoft.com/en-us/azure/aks/best-practices-app-cluster-reliability): topology, replicas, probes, disruption budgets, and capacity controls.
- [Marketplace Solution Template configuration](https://learn.microsoft.com/en-us/partner-center/marketplace-offers/azure-app-solution): versioned deployment package and Marketplace ARM-template testing.
- [Marketplace portal UI definition](https://learn.microsoft.com/en-us/azure/azure-resource-manager/managed-applications/create-uidefinition-overview): Basics resource-group/location selection and mapping customer controls to ARM parameters.
- [Private VNet deployment scripts](https://learn.microsoft.com/en-us/azure/azure-resource-manager/bicep/deployment-script-vnet-private-endpoint): delegated ACI subnet, private script storage/DNS, managed identity, and runtime dependencies; key-disabled compatibility still requires verification.
- [Private AKS access and Run Command](https://learn.microsoft.com/en-us/azure/aks/access-private-cluster): private connectivity options and Run Command's documented programmatic-use and execution limitations.
- [Flux GitOps installation](https://learn.microsoft.com/en-us/azure/azure-arc/kubernetes/tutorial-use-gitops-flux2): supported AKS extension/configuration resources, Bicep support, artifact sources, regional support and outbound access requirements.
- [ACR private endpoints](https://learn.microsoft.com/en-us/azure/container-registry/container-registry-private-endpoints): Premium-tier requirement and private deployment access.
- [Storage account types and redundancy](https://learn.microsoft.com/en-us/azure/storage/common/storage-account-overview): account/protocol/region-specific redundancy support.
- [Storage Shared Key controls](https://learn.microsoft.com/en-us/azure/storage/common/shared-key-authorization-prevent): explicit `allowSharedKeyAccess` behavior, SAS implications, and client/service compatibility checks.

Recheck documentation, supported versions, regional/cloud availability, security advisories, and pricing when implementation begins.

## 10. Explicit Exclusions

- This document alone does not authorize deployment. Implementation was separately authorized on 2026-11-16, subject to the unresolved architecture and approval gates recorded above.
- No existing-data migration is planned; empty-environment bootstrap is still required.
- No automatic identity-provider change or RabbitMQ-to-Service-Bus replacement.
- No default hosted models, GPUs, Airflow deployment, or multi-region active-active design.
- No assumption that infrastructure automation fixes missing Flight functionality, application authorization, identity compatibility, or replica-safe state.
- No broad application refactor, mandatory passwordless conversion, reintroduction of reverted changes, or new Helm-based delivery architecture without separate justification and approval.
- No silent recreation of existing landing-zone resources, destructive database rollback, encryption-key regeneration, or decommissioning.

Implementation authorization does not resolve unspecified architecture decisions or authorize resource creation. Production readiness remains unverified until the required evidence and approvals are recorded.