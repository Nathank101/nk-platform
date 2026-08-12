export function PageHeader({ eyebrow, title, detail, actions }: {
  eyebrow: string;
  title: string;
  detail: string;
  actions?: React.ReactNode;
}) {
  return (
    <header className="page-header">
      <div><p className="eyebrow">{eyebrow}</p><h1>{title}</h1><p className="lede">{detail}</p></div>
      {actions}
    </header>
  );
}
