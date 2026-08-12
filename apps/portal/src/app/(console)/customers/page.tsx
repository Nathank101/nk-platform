import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Customers" };

export default async function CustomersPage() {
  const context = await controlApi.context();
  return <><PageHeader eyebrow="Tenant directory" title="Customers" detail="Each customer is an independent tenant boundary; names and slugs are presentation data, never authorization inputs." />
    <section className="panel">{context.customers.length === 0 ? <EmptyState title="No customer access" detail="Add an active provider or customer membership before customer data becomes visible." /> : <div className="table-wrap"><table><thead><tr><th>Customer</th><th>Service provider</th><th>Tenant identifier</th></tr></thead><tbody>{context.customers.map((customer) => <tr key={customer.id}><td className="primary-cell">{customer.name}<div className="secondary-cell">{customer.slug}</div></td><td>{context.serviceProviders.find((provider) => provider.id === customer.serviceProviderId)?.name ?? "Authorised provider"}</td><td className="mono">{customer.id}</td></tr>)}</tbody></table></div>}</section></>;
}
