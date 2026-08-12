import { afterEach, describe, expect, it, vi } from "vitest";
import { isTrustedPortalOrigin } from "./trusted-origins";

describe("trusted portal origins", () => {
  afterEach(() => vi.unstubAllEnvs());

  it("normalizes exact origins without accepting paths or lookalikes", () => {
    vi.stubEnv("NODE_ENV", "development");
    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "http://LOCALHOST:80,http://127.0.0.1:3000");

    expect(isTrustedPortalOrigin("http://localhost")).toBe(true);
    expect(isTrustedPortalOrigin("http://127.0.0.1:3000")).toBe(true);
    expect(isTrustedPortalOrigin("http://localhost/path")).toBe(false);
    expect(isTrustedPortalOrigin("http://localhost.example")).toBe(false);
  });

  it("requires an explicit all-HTTPS production allowlist", () => {
    vi.stubEnv("NODE_ENV", "production");
    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "http://127.0.0.1:3000,http://localhost:3000");
    expect(isTrustedPortalOrigin("http://127.0.0.1:3000")).toBe(false);

    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "https://portal.example.invalid");
    expect(isTrustedPortalOrigin("https://portal.example.invalid")).toBe(true);
    expect(isTrustedPortalOrigin("http://127.0.0.1:3000")).toBe(false);

    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "");
    expect(isTrustedPortalOrigin("https://portal.example.invalid")).toBe(false);
  });
});
