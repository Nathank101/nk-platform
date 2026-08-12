import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Overview" };

export default async function OverviewPage() {
  const context = await controlApi.context();
  return (
    <>
      <PageHeader eyebrow="Platform overview" title="Security operations, clearly scoped." detail="A live view of the organisations this authenticated identity is authorised to manage. Stage 1 contains no endpoint or network operations." />
      <section className="metrics" aria-label="Platform metrics">
        <Metric label="Service providers" value={context.serviceProviders.length} note="Authorised scope" />
        <Metric label="Customers" value={context.customers.length} note="RLS-protected tenants" />
        <Metric label="Control plane" value="Ready" note="Identity foundation" />
        <Metric label="Operational jobs" value="Off" note="Stage 1 boundary" />
      </section>
      <section className="split">
        <div className="panel">
          <div className="panel-head"><div><div className="panel-title">Authorised customers</div><div className="panel-subtitle">Derived from memberships on the server</div></div></div>
          <div className="table-wrap"><table><thead><tr><th>Customer</th><th>Provider</th><th>Tenant ID</th></tr></thead><tbody>
            {context.customers.map((customer) => <tr key={customer.id}><td className="primary-cell">{customer.name}</td><td className="secondary-cell">{context.serviceProviders.find((provider) => provider.id === customer.serviceProviderId)?.name ?? "Scoped provider"}</td><td className="mono">{customer.id}</td></tr>)}
          </tbody></table></div>
        </div>
        <div className="panel">
          <div className="panel-head"><div><div className="panel-title">Foundation status</div><div className="panel-subtitle">Stage 1 security controls</div></div></div>
          <div className="panel-body status-list">
            {['Server-side authorization','PostgreSQL row-level security','Append-only audit events','Production development-auth guard'].map((item) => <div className="status-row" key={item}><span><span className="dot" />{item}</span><span className="pill">Enabled</span></div>)}
          </div>
        </div>
      </section>
    </>
  );
}

function Metric({ label, value, note }: { label: string; value: string | number; note: string }) {
  return <div className="metric"><span className="metric-label">{label}</span><strong className="metric-value">{value}</strong><span className="metric-note">● {note}</span></div>;
}
