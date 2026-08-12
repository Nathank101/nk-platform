import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NextRequest } from "next/server";

vi.mock("server-only", () => ({}));

import { POST } from "./route";

describe("development sign-in route", () => {
  beforeEach(() => {
    vi.stubEnv("NODE_ENV", "development");
    vi.stubEnv("NK_DEV_AUTH_ENABLED", "true");
    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "http://127.0.0.1:3000,http://localhost:3000");
  });

  afterEach(() => vi.unstubAllEnvs());

  it.each(["http://127.0.0.1:3000", "http://localhost:3000"])(
    "accepts the explicitly trusted development origin %s",
    async (origin) => {
      const request = new NextRequest("http://0.0.0.0:3000/api/auth/dev/sign-in", {
        method: "POST",
        headers: {
          "content-type": "application/x-www-form-urlencoded",
          origin,
        },
        body: "subject=northstar-admin",
      });

      const response = await POST(request);

      expect(response.status).toBe(303);
      expect(response.headers.get("location")).toBe("/overview");
      expect(response.headers.get("set-cookie")).toContain("nk_dev_subject=northstar-admin");
    },
  );

  it.each([
    "http://attacker.example:3000",
    "http://localhost.example:3000",
    "http://127.0.0.1.example:3000",
  ])("rejects the unapproved or deceptive origin %s", async (origin) => {
    const response = await POST(createRequest(origin));
    expect(response.status).toBe(403);
  });

  it.each([null, "not a URI", "http://localhost:3000/path"])(
    "fails closed for a missing or malformed origin %s",
    async (origin) => {
      const response = await POST(createRequest(origin));
      expect(response.status).toBe(403);
    },
  );

  it("does not expose development authentication in production", async () => {
    vi.stubEnv("NODE_ENV", "production");
    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "https://portal.example.invalid");

    const response = await POST(createRequest("https://portal.example.invalid"));

    expect(response.status).toBe(404);
  });
});

function createRequest(origin: string | null) {
  const headers = new Headers({ "content-type": "application/x-www-form-urlencoded" });
  if (origin !== null) headers.set("origin", origin);
  return new NextRequest("http://0.0.0.0:3000/api/auth/dev/sign-in", {
    method: "POST",
    headers,
    body: "subject=northstar-admin",
  });
}
