type Range = { start?: number; length?: number; text?: string; className?: string };

export default function Highlighted({ text, ranges, className = "bg-blue-100" }: { text: string; ranges: Range[]; className?: string }) {
  const parts = [];
  let cursor = 0;
  for (const [index, range] of [...ranges].sort((a, b) => (a.start ?? 0) - (b.start ?? 0)).entries()) {
    const start = range.start ?? 0;
    const end = start + (range.length ?? 0);
    if (start < cursor) continue;
    parts.push(text.slice(cursor, start));
    parts.push(
      <mark key={index} className={`rounded-control px-0.5 text-ink ${range.className ?? className}`}>
        {range.text ?? text.slice(start, end)}
      </mark>,
    );
    cursor = end;
  }
  parts.push(text.slice(cursor));
  return <>{parts}</>;
}
