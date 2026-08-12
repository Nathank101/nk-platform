import { CustomerPicker } from "@/components/customer-picker";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Audit events" };

export default async function AuditEventsPage({ searchParams }: { searchParams: Promise<{ customer?: string }> }) {
  const context = await controlApi.context();
  const requested = (await searchParams).customer;
  const customer = context.customers.find((item) => item.id === requested) ?? context.customers[0];
  const events = customer ? await controlApi.auditEvents(customer.id) : [];
  return <><PageHeader eyebrow="Security evidence" title="Audit events" detail="Append-only records of authenticated control-plane requests. Tokens, credentials and request bodies are deliberately excluded." actions={context.customers.length ? <CustomerPicker customers={context.customers} selected={customer?.id} action="/audit-events" /> : undefined} />
    <section className="panel">{events.length === 0 ? <EmptyState title="No audit events in scope" detail="Activity will appear here after authenticated actions occur for this customer." /> : <div className="table-wrap"><table><thead><tr><th>Time</th><th>Actor</th><th>Action</th><th>Outcome</th><th>Correlation</th></tr></thead><tbody>{events.map((event) => <tr key={event.id}><td className="secondary-cell">{new Date(event.occurredAt).toLocaleString("en-GB")}</td><td className="primary-cell">{event.actorSubject}</td><td>{event.action}</td><td><span className={`pill ${event.outcome === "success" ? "" : "neutral"}`}>{event.outcome}</span></td><td className="mono">{event.correlationId}</td></tr>)}</tbody></table></div>}</section></>;
}
