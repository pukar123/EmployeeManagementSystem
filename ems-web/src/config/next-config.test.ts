import { afterEach, beforeEach, describe, expect, it } from "vitest";
import nextConfig from "../../next.config";

/** B14: the Next.js settings the Docker stack depends on (same-origin rewrites and the 16 MB proxy body limit). */

const SIXTEEN_MIB = 16 * 1024 * 1024;
const ENV_KEYS = ["NEXT_PUBLIC_EMS_API_BASE_URL", "NEXT_PUBLIC_API_BASE_URL", "EMS_API_INTERNAL_URL"] as const;

/** Bytes for a size limit given as a number or a string such as "16mb" (units b, kb, mb, gb; 1 kb = 1024 b). */
function sizeInBytes(limit: unknown): number {
  if (typeof limit === "number") return limit;
  const match = /^(\d+(?:\.\d+)?)\s*(b|kb|mb|gb)$/i.exec(String(limit).trim());
  if (!match) throw new Error(`Unrecognised size limit: ${String(limit)}`);
  const powers: Record<string, number> = { b: 0, kb: 1, mb: 2, gb: 3 };
  return Number(match[1]) * 1024 ** powers[match[2].toLowerCase()];
}

type Rewrite = { source: string; destination: string };

async function rewrites(): Promise<Rewrite[]> {
  const result = await nextConfig.rewrites?.();
  if (!Array.isArray(result)) throw new Error("rewrites() must return a plain list.");
  return result as Rewrite[];
}

describe("next.config", () => {
  const saved: Record<string, string | undefined> = {};

  beforeEach(() => {
    for (const key of ENV_KEYS) {
      saved[key] = process.env[key];
      delete process.env[key];
    }
  });

  afterEach(() => {
    for (const key of ENV_KEYS) {
      if (saved[key] === undefined) delete process.env[key];
      else process.env[key] = saved[key];
    }
  });

  it("F1: lets a request body of at least 16 MiB through the proxy", () => {
    expect(sizeInBytes(nextConfig.experimental?.proxyClientMaxBodySize)).toBeGreaterThanOrEqual(SIXTEEN_MIB);
  });

  it("F2: with no public API base, forwards /api and /attachments to EMS_API_INTERNAL_URL", async () => {
    process.env.EMS_API_INTERNAL_URL = "http://ems-api:8080";

    expect(await rewrites()).toEqual([
      { source: "/api/:path*", destination: "http://ems-api:8080/api/:path*" },
      { source: "/attachments/:path*", destination: "http://ems-api:8080/attachments/:path*" },
    ]);
  });

  it("F2: an empty public API base counts as not set", async () => {
    process.env.NEXT_PUBLIC_EMS_API_BASE_URL = "";
    process.env.EMS_API_INTERNAL_URL = "http://ems-api:8080/";

    const result = await rewrites();
    expect(result.map((r) => r.destination)).toEqual([
      "http://ems-api:8080/api/:path*",
      "http://ems-api:8080/attachments/:path*",
    ]);
  });

  it("F3: with a public API base, adds no rewrites (the browser calls the API directly)", async () => {
    process.env.NEXT_PUBLIC_EMS_API_BASE_URL = "http://127.0.0.1:5246";
    process.env.EMS_API_INTERNAL_URL = "http://ems-api:8080";

    expect(await rewrites()).toEqual([]);
  });
});
