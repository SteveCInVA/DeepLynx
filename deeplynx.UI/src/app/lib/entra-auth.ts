type Environment = Record<string, string | undefined>;

export function getEntraConfig(env: Environment = process.env) {
  if (env.ENTRA_ENABLED !== "true") return null;
  const required = (name: string) => {
    const value = env[name]?.trim();
    if (!value) throw new Error(`${name} is required when Entra is enabled`);
    return value;
  };
  const tenantId = required("ENTRA_TENANT_ID").toLowerCase();
  const guid = /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
  if (!guid.test(tenantId)) throw new Error("ENTRA_TENANT_ID must be a tenant GUID");
  return {
    tenantId,
    issuer: `https://login.microsoftonline.com/${tenantId}/v2.0`,
    clientId: required("ENTRA_CLIENT_ID"),
    clientSecret: required("ENTRA_CLIENT_SECRET"),
    apiScope: required("ENTRA_API_SCOPE"),
    requiredRole: required("ENTRA_REQUIRED_ROLE"),
  };
}

export function isAssignedHomeUser(
  input: unknown,
  config: NonNullable<ReturnType<typeof getEntraConfig>>,
) {
  if (!input || typeof input !== "object") return false;
  const profile = input as Record<string, unknown>;
  return typeof profile.tid === "string" &&
    profile.tid.toLowerCase() === config.tenantId &&
    typeof profile.oid === "string" &&
    /^(?!00000000-0000-0000-0000-000000000000$)[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(profile.oid) &&
    Array.isArray(profile.roles) && profile.roles.includes(config.requiredRole);
}
