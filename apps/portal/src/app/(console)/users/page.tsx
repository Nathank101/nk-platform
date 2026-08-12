import { CustomerPicker } from "@/components/customer-picker";
import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Users and memberships" };

export default async function UsersPage({ searchParams }: { searchParams: Promise<{ customer?: string }> }) {
  const context = await controlApi.context();
  const requested = (await searchParams).customer;
  const customer = context.customers.find((item) => item.id === requested) ?? context.customers[0];
  const memberships = customer ? await controlApi.memberships(customer.id) : [];
  return <><PageHeader eyebrow="Identity and access" title="Users & memberships" detail="Roles are attached to active scoped memberships. Authentication claims alone never grant tenant access." actions={context.customers.length ? <CustomerPicker customers={context.customers} selected={customer?.id} action="/users" /> : undefined} />
    <section className="panel">{memberships.length === 0 ? <EmptyState title="No memberships visible" detail="No customer memberships are available in the selected tenant scope." /> : <div className="table-wrap"><table><thead><tr><th>User</th><th>Roles</th><th>Status</th><th>Membership ID</th></tr></thead><tbody>{memberships.map((membership) => <tr key={membership.id}><td className="primary-cell">{membership.displayName}<div className="secondary-cell">{membership.email ?? "No email recorded"}</div></td><td>{membership.roles.map((role) => <span className="pill" key={role} style={{ marginRight: 5 }}>{role.replaceAll("_", " ")}</span>)}</td><td><span className={`pill ${membership.isActive ? "" : "neutral"}`}>{membership.isActive ? "Active" : "Removed"}</span></td><td className="mono">{membership.id}</td></tr>)}</tbody></table></div>}</section></>;
}
