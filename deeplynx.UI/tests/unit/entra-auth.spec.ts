import { expect, test } from "@playwright/test";
import { getEntraConfig, isAssignedHomeUser } from "@/app/lib/entra-auth";
import { randomUUID } from "node:crypto";

const tenant = randomUUID();
const env = {
  ENTRA_ENABLED: "true",
  ENTRA_TENANT_ID: tenant,
  ENTRA_CLIENT_ID: "test-client",
  ENTRA_CLIENT_SECRET: "test-only-placeholder",
  ENTRA_API_SCOPE: "test-api/access",
  ENTRA_REQUIRED_ROLE: "Pilot.User",
};

test("Entra is opt-in and incomplete enabled configuration fails closed", () => {
  expect(getEntraConfig({})).toBeNull();
  for (const key of Object.keys(env).filter((key) => key !== "ENTRA_ENABLED")) {
    expect(() => getEntraConfig({ ...env, [key]: "" })).toThrow();
  }
  expect(() => getEntraConfig({ ...env, ENTRA_TENANT_ID: "common" })).toThrow();
});

test("only assigned home tenant identities pass the sign-in policy", () => {
  const config = getEntraConfig(env)!;
  const profile = { tid: tenant, oid: randomUUID(), roles: ["Pilot.User"] };
  expect(isAssignedHomeUser(profile, config)).toBe(true);
  expect(isAssignedHomeUser({ ...profile, tid: randomUUID() }, config)).toBe(false);
  expect(isAssignedHomeUser({ ...profile, roles: [] }, config)).toBe(false);
  expect(isAssignedHomeUser({ ...profile, roles: ["Other.Role"] }, config)).toBe(false);
  expect(isAssignedHomeUser({ ...profile, oid: undefined }, config)).toBe(false);
});
