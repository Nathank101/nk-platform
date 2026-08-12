import "server-only";
import { redirect } from "next/navigation";
import { requirePortalSession } from "@/lib/auth";
import type { ActorContext, AuditEvent, Membership, Site } from "@/lib/types";

export class ApiError extends Error {
  constructor(public readonly status: number, message: string) {
    super(message);
  }
}

async function apiFetch<T>(path: string): Promise<T> {
  const session = await requirePortalSession();
  const baseUrl = process.env.NK_CONTROL_API_URL ?? "http://127.0.0.1:5080";
  const headers = new Headers({ Accept: "application/json" });

  if (session.mode === "development") {
    headers.set("X-NK-Dev-Subject", session.subject);
  }

  const response = await fetch(new URL(path, baseUrl), {
    headers,
    cache: "no-store",
    signal: AbortSignal.timeout(8_000),
  });

  if (!response.ok) {
    if (response.status === 401) redirect("/sign-in");
    if (response.status === 403) redirect("/access-denied");
    throw new ApiError(response.status, response.status === 403 ? "Access denied" : "The control API request failed");
  }

  return (await response.json()) as T;
}

export const controlApi = {
  context: () => apiFetch<ActorContext>("/api/v1/context"),
  sites: (customerId: string) => apiFetch<Site[]>(`/api/v1/customers/${encodeURIComponent(customerId)}/sites`),
  memberships: (customerId: string) => apiFetch<Membership[]>(`/api/v1/customers/${encodeURIComponent(customerId)}/memberships`),
  auditEvents: (customerId: string) => apiFetch<AuditEvent[]>(`/api/v1/customers/${encodeURIComponent(customerId)}/audit-events`),
};
