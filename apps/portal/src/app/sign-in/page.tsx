import { allowedDevelopmentSubjects, developmentAuthenticationEnabled } from "@/lib/auth";

const labels: Record<string, string> = {
  "platform-admin": "Priya Shah — Platform administrator",
  "northstar-admin": "Alex Morgan — Northstar MSP administrator",
  "northstar-tech": "Jordan Lee — Northstar technician",
  "alder-admin": "Morgan Reed — Alder customer administrator",
  "alder-viewer": "Sam Taylor — Alder customer viewer",
  "harbour-admin": "Robin Campbell — Harbour MSP administrator",
};

export const metadata = { title: "Sign in" };

export default function SignInPage() {
  const development = developmentAuthenticationEnabled();
  const oidcSignInUrl = process.env.NK_OIDC_SIGN_IN_URL;
  return (
    <main className="auth-page">
      <section className="auth-panel">
        <div className="brand" style={{ border: 0, padding: 0, color: "var(--ink)" }}>
          <div className="brand-mark">NK</div><div className="brand-copy"><strong>NK Platform</strong><span style={{ color: "var(--muted)" }}>Secure operations console</span></div>
        </div>
        <div style={{ marginTop: 54 }}><p className="eyebrow">Identity gateway</p><h1>Sign in to the control plane</h1><p className="lede">Access is deny-by-default and resolved from server-side memberships after authentication.</p></div>
        {development ? (
          <form className="auth-form" action="/api/auth/dev/sign-in" method="post">
            <label htmlFor="subject">Safe development identity
              <select id="subject" name="subject" required>{allowedDevelopmentSubjects().map((subject) => <option key={subject} value={subject}>{labels[subject] ?? subject}</option>)}</select>
            </label>
            <button type="submit">Continue to development console</button>
          </form>
        ) : oidcSignInUrl ? (
          <a className="action" style={{ marginTop: 28, width: "100%" }} href={oidcSignInUrl}>Continue with identity provider</a>
        ) : (
          <div className="auth-note">Production OIDC is not configured. Set the approved identity-provider integration values before external use.</div>
        )}
        {development && <div className="auth-note"><strong>Development only.</strong> This identity chooser is blocked whenever `NODE_ENV=production`. It stores no passwords and cannot assign roles.</div>}
      </section>
      <aside className="auth-art"><div className="auth-art-copy"><p className="eyebrow" style={{ color: "#6ee0d4" }}>One platform. Clear boundaries.</p><h2>Every customer is treated as a separate security tenant.</h2><p>Identity, membership and PostgreSQL row-level security work together so presentation-layer mistakes cannot silently become cross-customer access.</p></div></aside>
    </main>
  );
}
