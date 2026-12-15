import { defineConfig } from "@playwright/test";

Object.assign(process.env, { NODE_ENV: process.env.NODE_ENV ?? "test" });

export default defineConfig({
  testDir: "./tests/unit",
  fullyParallel: false,
  workers: 1,
  reporter: "line",
});
