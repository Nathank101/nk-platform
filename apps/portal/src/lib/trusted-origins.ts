type NormalizedOrigin = {
  value: string;
  protocol: "http:" | "https:";
};

function normalizeOrigin(candidate: string): NormalizedOrigin | null {
  if (!candidate || candidate.trim() !== candidate) return null;

  try {
    const url = new URL(candidate);
    if (
      (url.protocol !== "http:" && url.protocol !== "https:") ||
      url.username ||
      url.password ||
      url.pathname !== "/" ||
      url.search ||
      url.hash ||
      url.origin === "null"
    ) {
      return null;
    }

    return { value: url.origin, protocol: url.protocol };
  } catch {
    return null;
  }
}

function configuredTrustedOrigins(): ReadonlySet<string> {
  const configured = process.env.NK_PORTAL_TRUSTED_ORIGINS;
  if (!configured) return new Set();

  const production = process.env.NODE_ENV === "production";
  const origins = new Set<string>();
  for (const candidate of configured.split(",")) {
    const normalized = normalizeOrigin(candidate);
    if (!normalized || (production && normalized.protocol !== "https:")) {
      return new Set();
    }
    origins.add(normalized.value);
  }

  return origins;
}

export function isTrustedPortalOrigin(originHeader: string | null): boolean {
  if (originHeader === null) return false;
  const normalized = normalizeOrigin(originHeader);
  return normalized !== null && configuredTrustedOrigins().has(normalized.value);
}
