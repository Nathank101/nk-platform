import { AppShell } from "@/components/app-shell";
import { controlApi } from "@/lib/api";
import { requirePortalSession } from "@/lib/auth";

export const dynamic = "force-dynamic";

export default async function ConsoleLayout({ children }: { children: React.ReactNode }) {
  await requirePortalSession();
  const context = await controlApi.context();
  return <AppShell context={context}>{children}</AppShell>;
}
