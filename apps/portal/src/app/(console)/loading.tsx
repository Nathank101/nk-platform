export default function Loading() {
  return (
    <div aria-label="Loading platform data">
      <div className="skeleton" style={{ width: 110, marginBottom: 12 }} />
      <div className="skeleton" style={{ width: "42%", height: 34, marginBottom: 32 }} />
      <div className="metrics">{[1,2,3,4].map((item) => <div className="metric" key={item}><div className="skeleton" /><div className="skeleton" style={{ marginTop: 16, height: 30 }} /></div>)}</div>
    </div>
  );
}
