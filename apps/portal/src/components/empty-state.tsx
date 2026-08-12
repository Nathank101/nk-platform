export function EmptyState({ title, detail }: { title: string; detail: string }) {
  return (
    <div className="empty">
      <div className="empty-icon" aria-hidden>+</div>
      <h2>{title}</h2>
      <p>{detail}</p>
    </div>
  );
}
