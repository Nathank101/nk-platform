import { CustomerPicker } from "@/components/customer-picker";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Sites" };

export default async function SitesPage({ searchParams }: { searchParams: Promise<{ customer?: string }> }) {
  const context = await controlApi.context();
  const requested = (await searchParams).customer;
  const customer = context.customers.find((item) => item.id === requested) ?? context.customers[0];
  const sites = customer ? await controlApi.sites(customer.id) : [];
  return <><PageHeader eyebrow="Customer topology" title="Sites" detail="Logical customer locations prepared for future inventory and gateway relationships. No network configuration exists in Stage 1." actions={context.customers.length ? <CustomerPicker customers={context.customers} selected={customer?.id} action="/sites" /> : undefined} />
    <section className="panel">{sites.length === 0 ? <EmptyState title="No sites in this scope" detail="The selected customer has no visible sites, or this identity has no authorised customer scope." /> : <div className="table-wrap"><table><thead><tr><th>Site</th><th>Time zone</th><th>Created</th><th>Identifier</th></tr></thead><tbody>{sites.map((site) => <tr key={site.id}><td className="primary-cell">{site.name}</td><td>{site.timeZone}</td><td className="secondary-cell">{new Date(site.createdAt).toLocaleDateString("en-GB")}</td><td className="mono">{site.id}</td></tr>)}</tbody></table></div>}</section></>;
}
