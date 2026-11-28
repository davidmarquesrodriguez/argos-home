import type { ReactNode } from "react";

/** Block header that folds and unfolds its content; the subtitle changes with the state. */
export function Collapse({ id, open, onToggle, title, sub }: { id: string; open: boolean; onToggle: () => void; title: ReactNode; sub: string }) {
  return (
    <button className="collapse" aria-expanded={open} aria-controls={`b-${id}`} onClick={onToggle}>
      <span style={{ minWidth: 0 }}>
        <span className="ct">{title}</span>
        <span className="sub" style={{ display: "block", margin: "2px 0 0" }}>{sub}</span>
      </span>
      <svg className="chev" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
        <path d="m6 9 6 6 6-6" />
      </svg>
    </button>
  );
}
