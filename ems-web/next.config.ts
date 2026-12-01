import type { NextConfig } from "next";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const svgrLoader = require.resolve("@svgr/webpack");

/**
 * The largest request body Next.js forwards through the `/api/*` rewrite. The default is 10 MB, and a larger body
 * is cut off, so it is set above the API's 16 MiB limit for document and leave uploads (15 MB file + form fields).
 */
const PROXY_CLIENT_MAX_BODY_SIZE = "16mb";

/**
 * When `NEXT_PUBLIC_EMS_API_BASE_URL` is unset, the browser uses same-origin paths and these rewrites forward
 * `/api/*` and `/attachments/*` to EMS.API at `EMS_API_INTERNAL_URL` (default `http://127.0.0.1:5246`; Docker builds
 * use `http://ems-api:8080`). EMS.API also serves auth, users, roles and invitations. With `output: "standalone"`
 * the rewrites are fixed when `next build` runs.
 */
const nextConfig: NextConfig = {
  /* Enables Docker image using standalone output (see ems-web/Dockerfile). */
  output: "standalone",
  experimental: {
    proxyClientMaxBodySize: PROXY_CLIENT_MAX_BODY_SIZE,
  },
  webpack(config) {
    config.module.rules.push({
      test: /\.svg$/,
      use: [svgrLoader],
    });
    return config;
  },
  turbopack: {
    rules: {
      "*.svg": {
        loaders: [svgrLoader],
        as: "*.js",
      },
    },
  },
  async rewrites() {
    const publicBase =
      process.env.NEXT_PUBLIC_EMS_API_BASE_URL?.trim() ||
      process.env.NEXT_PUBLIC_API_BASE_URL?.trim();
    if (publicBase) {
      return [];
    }
    const internal =
      process.env.EMS_API_INTERNAL_URL?.replace(/\/$/, "") ?? "http://127.0.0.1:5246";
    return [
      {
        source: "/api/:path*",
        destination: `${internal}/api/:path*`,
      },
      {
        source: "/attachments/:path*",
        destination: `${internal}/attachments/:path*`,
      },
    ];
  },
};

export default nextConfig;
