# Azure Blob workload identity (disabled)

**Workload-identity mode is disabled, without a configuration override.** New
workload storage configurations are rejected before insertion, and existing
ones are rejected when their configuration is loaded for use. The shared Blob
client factory independently rejects the mode before creating a client. This is
not end-to-end file support and has not been validated against AKS or Azure.

The experimental configuration and trusted server-controlled endpoint validation
remain in the code for future work, but setting `AZURE_BLOB_AUTH_MODE` to
`WorkloadIdentity` does not enable access. There is no fallback to a connection
string or other credential. Existing connection-string and S3 modes remain
available. Explicit storage IDs on file session paths must be scoped to the
requested organization and project (or organization-wide storage).

## Disabled operations and remaining risks

* All Blob operations using this application mode are disabled: container
  creation/attachment, uploads and replacements, deletes, downloads and URLs,
  chunked and TUS session create/read/write/complete/cancel, append/copy,
  metadata and size reads, OLAP queries and maintenance migrations, and
  organization/project Blob consumers. Existing configurations remain
  stored but cannot be used. The UI displays an error rather than silently
  retrying another download path.
* Generic record create/update can associate a user-supplied URI with an
  accessible storage configuration. Possession of that record does not prove
  ownership of the blob or entitlement to its original sensitivity labels.
  Project/container scope alone is insufficient. A trusted blob-to-record
  ownership and sensitivity model, including existing records and custom paths,
  must be designed and tested before re-enabling any workload access.
* DuckDB's [Azure extension documentation](https://duckdb.org/docs/1.4/core_extensions/azure.html)
  supports `credential_chain` with `workload_identity`, but it is not enabled:
  arbitrary user SQL is guarded by a string blocklist rather than isolated
  execution. Account-wide credentials could let a query read unrelated blobs
  without record checks. User-delegation SAS is not implemented.
* Existing upload-session ownership and other legacy file operations still need
  a separate security review. Disabling this application mode does not revoke
  Azure RBAC or prevent other services, old deployed versions, separately issued
  credentials, or external Insight integrations from accessing Blob Storage.
  In particular, untrusted DuckDB SQL may be able to exploit credentials
  already available in the process even when this application mode is disabled.
  Do not expose it in a credential-bearing workload until it is isolated;
  review identity injection and RBAC separately.
  Existing in-progress sessions may require cleanup through an authorized
  operational procedure.
* An eventual authenticated API-to-browser download would require private
  connectivity from the API to Blob Storage. The existing browser Blob-based
  download buffers the complete response in browser memory; it is not
  end-to-end streaming and may be unsuitable for large files.
* A SAS URL alone would not give a browser network access to a private Blob
  endpoint. No public networking is enabled by this change.
* Container deletion is not exposed by the application. In legacy modes,
  container creation and database updates are not atomic; failures can leave
  an orphaned container or incomplete project.
* Workload identity operation, migrations, UI flows, and private networking
  require integration testing in the target environment before production use.
* The isolated storage-creation tests use in-memory SQLite and a mocked Blob
  operation; the project test stops after storage creation, before project
  defaults. PostgreSQL integration tests for these flows have not been run
  here: the existing fixture requires Docker and loads the repository's local
  environment file. Test with disposable infrastructure and configuration.
* Storage creation rethrows the original error after rollback. Existing API
  exception handlers can expose exception details in responses and logs; review
  and sanitize those boundaries before handling sensitive connection strings.
