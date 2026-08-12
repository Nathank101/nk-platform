"use client";

export default function ErrorState({ reset }: { error: Error & { digest?: string }; reset: () => void }) {
  return (
    <div className="panel">
      <div className="empty">
        <div className="empty-icon" aria-hidden>!</div>
        <h2>Control-plane data is unavailable</h2>
        <p>The API could not complete this request. No cached or cross-tenant data has been displayed.</p>
        <button className="action" style={{ marginTop: 18 }} onClick={reset}>Try again</button>
      </div>
    </div>
  );
}
