import { EmptyState } from "@/components/empty-state";
import { PageHeader } from "@/components/page-header";
import { controlApi } from "@/lib/api";

export const metadata = { title: "Service providers" };

export default async function ServiceProvidersPage() {
  const context = await controlApi.context();
  return <><PageHeader eyebrow="Organisation hierarchy" title="Service providers" detail="MSP organisations available to this identity. Platform-wide visibility requires the explicit platform-administrator path." />
    <section className="panel">{context.serviceProviders.length === 0 ? <EmptyState title="No service providers available" detail="No provider membership is active for this identity." /> : <div className="table-wrap"><table><thead><tr><th>Provider</th><th>Slug</th><th>Identifier</th></tr></thead><tbody>{context.serviceProviders.map((provider) => <tr key={provider.id}><td className="primary-cell">{provider.name}</td><td><span className="pill neutral">{provider.slug}</span></td><td className="mono">{provider.id}</td></tr>)}</tbody></table></div>}</section></>;
}
