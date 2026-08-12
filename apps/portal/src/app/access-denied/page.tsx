import Link from "next/link";

export default function AccessDeniedPage() {
  return <main className="auth-page"><section className="auth-panel"><p className="eyebrow">Authorization</p><h1>Access denied</h1><p className="lede">Your identity is authenticated, but it has no active membership for this resource.</p><Link className="action" style={{ marginTop: 24, width: "fit-content" }} href="/overview">Return to overview</Link></section><aside className="auth-art"><div className="auth-art-copy"><h2>Tenant boundaries remain server enforced.</h2><p>Changing a route, query string or request body does not grant access to another customer.</p></div></aside></main>;
}
