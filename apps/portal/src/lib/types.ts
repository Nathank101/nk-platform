export type ServiceProvider = { id: string; name: string; slug: string };
export type Customer = { id: string; serviceProviderId: string; name: string; slug: string };
export type Site = { id: string; customerId: string; name: string; timeZone: string; createdAt: string };
export type Membership = {
  id: string;
  userIdentityId: string;
  displayName: string;
  email: string | null;
  isActive: boolean;
  roles: string[];
  createdAt: string;
  removedAt: string | null;
};
export type AuditEvent = {
  id: string;
  occurredAt: string;
  actorSubject: string;
  action: string;
  resourceType: string;
  resourceId: string | null;
  outcome: "success" | "denied" | "failure";
  correlationId: string;
  metadata: Record<string, unknown>;
  integrityHash: string;
};
export type ActorContext = {
  identityId: string;
  subject: string;
  displayName: string;
  email: string | null;
  isPlatformAdministrator: boolean;
  serviceProviders: ServiceProvider[];
  customers: Customer[];
};
