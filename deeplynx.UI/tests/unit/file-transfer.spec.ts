import { expect, test } from "@playwright/test";
import { AxiosError, type AxiosAdapter } from "axios";
import api from "@/app/lib/client_service/api";
import { downloadErrorMessage, downloadFile } from "@/app/lib/client_service/file_services.client";

for (const [status, message] of [
  [403, "You do not have permission to download this file."],
  [500, "Download failed. Please try again."],
] as const) test(`failed URL request (${status}) is visible and never falls back`, async () => {
  const originalAdapter = api.defaults.adapter;
  const originalAuth = process.env.NEXT_PUBLIC_DISABLE_FRONTEND_AUTHENTICATION;
  process.env.NEXT_PUBLIC_DISABLE_FRONTEND_AUTHENTICATION = "true";
  const paths: string[] = [];
  try {
    api.defaults.adapter = (async (config) => {
      const path = config.url ?? "";
      paths.push(path);
      if (path.endsWith("/url")) throw new AxiosError("denied", "ERR_BAD_REQUEST", config, null, {
        data: "sensitive details", status, statusText: "Error", headers: {}, config,
      });
      const data = path.includes("/records/") ? { objectStorageId: 7, uri: "file.txt" } : { type: "azure_object" };
      return { data, status: 200, statusText: "OK", headers: {}, config };
    }) satisfies AxiosAdapter;
    let caught: unknown;
    try { await downloadFile(1, 2, 3); } catch (error) { caught = error; }
    expect(paths).toEqual([
      "/organizations/1/projects/2/records/3",
      "/organizations/1/projects/2/storages/7",
      "/organizations/1/projects/2/files/3/url",
    ]);
    expect(downloadErrorMessage(caught)).toBe(message);
    expect(downloadErrorMessage(new Error("sensitive details"))).toBe("Download failed. Please try again.");
  } finally {
    api.defaults.adapter = originalAdapter;
    if (originalAuth === undefined) delete process.env.NEXT_PUBLIC_DISABLE_FRONTEND_AUTHENTICATION;
    else process.env.NEXT_PUBLIC_DISABLE_FRONTEND_AUTHENTICATION = originalAuth;
  }
});
