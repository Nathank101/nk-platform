import Link from "next/link";
import type { ActorContext } from "@/lib/types";

const navigation = [
  ["Overview", "/overview", "◆"],
  ["Service providers", "/service-providers", "◇"],
  ["Customers", "/customers", "▦"],
  ["Sites", "/sites", "⌂"],
  ["Users & memberships", "/users", "◎"],
  ["Audit events", "/audit-events", "≡"],
] as const;

export function AppShell({ context, children }: { context: ActorContext; children: React.ReactNode }) {
  return (
    <div className="console-grid">
      <aside className="sidebar">
        <div className="brand">
          <div className="brand-mark">NK</div>
          <div className="brand-copy"><strong>NK Platform</strong><span>Secure operations console</span></div>
        </div>
        <p className="nav-label">Control plane</p>
        <nav className="nav" aria-label="Primary navigation">
          {navigation.map(([label, href, glyph]) => (
            <Link href={href} key={href}><span className="nav-glyph" aria-hidden>{glyph}</span><span>{label}</span></Link>
          ))}
        </nav>
        <div className="sidebar-footer">
          <div className="identity-name">{context.displayName}</div>
          <div className="identity-role">{context.isPlatformAdministrator ? "Platform administrator" : "Scoped operator"}</div>
          <form action="/api/auth/sign-out" method="post"><button className="sign-out" type="submit">Sign out →</button></form>
        </div>
      </aside>
      <main className="main">
        <header className="topbar">
          <span className="environment-badge">Development</span>
          <span className="mono">{context.subject}</span>
        </header>
        <div className="content">{children}</div>
      </main>
    </div>
  );
}
