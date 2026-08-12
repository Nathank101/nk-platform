import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NextRequest } from "next/server";

vi.mock("server-only", () => ({}));

import { POST } from "./route";

describe("sign-out route", () => {
  beforeEach(() => {
    vi.stubEnv("NODE_ENV", "development");
    vi.stubEnv("NK_PORTAL_TRUSTED_ORIGINS", "http://127.0.0.1:3000,http://localhost:3000");
  });

  afterEach(() => vi.unstubAllEnvs());

  it("accepts the external Docker origin and keeps the redirect relative", async () => {
    const response = await POST(createRequest("http://127.0.0.1:3000"));

    expect(response.status).toBe(303);
    expect(response.headers.get("location")).toBe("/sign-in");
    expect(response.headers.get("set-cookie")).toContain("nk_dev_subject=");
  });

  it("fails closed without an approved origin", async () => {
    expect((await POST(createRequest(null))).status).toBe(403);
    expect((await POST(createRequest("http://localhost.example:3000"))).status).toBe(403);
  });
});

function createRequest(origin: string | null) {
  const headers = new Headers();
  if (origin !== null) headers.set("origin", origin);
  return new NextRequest("http://0.0.0.0:3000/api/auth/sign-out", {
    method: "POST",
    headers,
  });
}
