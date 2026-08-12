import "server-only";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";

export const DEVELOPMENT_SESSION_COOKIE = "nk_dev_subject";
const subjectPattern = /^[A-Za-z0-9][A-Za-z0-9._@-]{0,127}$/;

export type PortalSession = { subject: string; mode: "development" | "oidc" };

export function developmentAuthenticationEnabled() {
  return process.env.NODE_ENV !== "production" && process.env.NK_DEV_AUTH_ENABLED === "true";
}

export function allowedDevelopmentSubjects() {
  return (process.env.NK_DEV_IDENTITIES ?? "platform-admin,northstar-admin,northstar-tech,alder-admin,alder-viewer,harbour-admin")
    .split(",")
    .map((value) => value.trim())
    .filter((value) => subjectPattern.test(value));
}

export async function getPortalSession(): Promise<PortalSession | null> {
  if (developmentAuthenticationEnabled()) {
    const subject = (await cookies()).get(DEVELOPMENT_SESSION_COOKIE)?.value;
    if (subject && allowedDevelopmentSubjects().includes(subject)) {
      return { subject, mode: "development" };
    }
  }

  // Production OIDC session validation will be supplied by the approved identity integration.
  return null;
}

export async function requirePortalSession() {
  const session = await getPortalSession();
  if (!session) redirect("/sign-in");
  return session;
}
