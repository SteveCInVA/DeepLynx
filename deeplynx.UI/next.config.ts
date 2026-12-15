// next.config.ts
import type { NextConfig } from "next";

if (process.env.NODE_ENV === "production" &&
    process.env.NEXT_PUBLIC_DISABLE_FRONTEND_AUTHENTICATION === "true") {
  throw new Error("Frontend authentication bypass is restricted to local development/test");
}

const nextConfig: NextConfig = {
  output: "standalone"
};

export default nextConfig;