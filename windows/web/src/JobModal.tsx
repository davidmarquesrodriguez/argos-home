import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { api, type JobSnapshot } from "./api";

const POLL_MS = 400;

/** The console of a change, shown in a popup in front of the app while it runs. */
export function JobModal({
  jobId,
  title,
  doneTitle = "Cambios aplicados",
  onClose,
}: {
  jobId: string;
  title: string;
  doneTitle?: string;
  onClose: () => void;
}) {
  const [snap, setSnap] = useState<JobSnapshot | null>(null);
  const [lines, setLines] = useState<JobSnapshot["lines"]>([]);
  const [lost, setLost] = useState(false);
  const next = useRef(0);
  const logRef = useRef<HTMLDivElement>(null);
  const closeRef = useRef<HTMLButtonElement>(null);
  const finished = snap !== null && snap.state !== "running";

  useEffect(() => {
    let stop = false;
    let timer = 0;
    let failures = 0;
    const tick = async () => {
      try {
        const s = await api.job(jobId, next.current);
        if (stop) return;
        failures = 0;
        next.current = s.next;
        setSnap(s);
        if (s.lines.length) setLines((l) => [...l, ...s.lines]);
        if (s.state === "running") timer = window.setTimeout(tick, POLL_MS);
      } catch {
        if (stop) return;
        // A few failed reads in a row mean the app lost track of the change.
        if (++failures >= 10) setLost(true);
        else timer = window.setTimeout(tick, POLL_MS * 2);
      }
    };
    void tick();
    return () => {
      stop = true;
      window.clearTimeout(timer);
    };
  }, [jobId]);

  useEffect(() => {
    if (logRef.current) logRef.current.scrollTop = logRef.current.scrollHeight;
  }, [lines]);

  useEffect(() => {
    if (finished || lost) closeRef.current?.focus();
  }, [finished, lost]);

  // Focus goes into the popup while it is open and back to the button that opened it afterwards.
  const boxRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    boxRef.current?.focus();
    return () => {
      if (opener?.isConnected) opener.focus();
    };
  }, []);

  const trapTab = (e: KeyboardEvent) => {
    if (e.key !== "Tab" || !boxRef.current) return;
    const items = [...boxRef.current.querySelectorAll<HTMLElement>("button:not(:disabled), [tabindex]:not([tabindex='-1'])")];
    if (items.length === 0) {
      e.preventDefault();
      return;
    }
    const first = items[0];
    const last = items[items.length - 1];
    if (e.shiftKey && document.activeElement === first) {
      e.preventDefault();
      last.focus();
    } else if (!e.shiftKey && document.activeElement === last) {
      e.preventDefault();
      first.focus();
    } else if (!boxRef.current.contains(document.activeElement)) {
      e.preventDefault();
      first.focus();
    }
  };

  const canClose = finished || lost;
  const heading = !snap ? title : snap.state === "running" ? `${title}…` : snap.state === "done" ? doneTitle : "No se ha podido terminar";

  return (
    <div
      className="modal"
      role="dialog"
      aria-modal="true"
      aria-labelledby="job-title"
      onKeyDown={(e) => {
        if (e.key === "Escape" && canClose) onClose();
        trapTab(e);
      }}
    >
      <div className="box" ref={boxRef} tabIndex={-1}>
        <h3 id="job-title">
          {heading}
          {snap?.state === "done" && <span className="pill ok">Listo</span>}
          {snap?.state === "failed" && <span className="pill warn">Error</span>}
        </h3>
        <p className="sub" style={{ margin: "0 0 10px" }}>
          {lost
            ? "Se ha perdido la conexión con el cambio en marcha. Vuelve a leer el Fire Stick para ver cómo ha quedado."
            : canClose
              ? snap?.summary
              : "No apagues el Fire Stick mientras tanto."}
        </p>
        <div className="progress">
          <div className="bar" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={snap?.progress ?? 0} aria-label="Progreso">
            <i style={{ width: `${snap?.progress ?? 0}%` }} />
          </div>
          <small>{snap?.progress ?? 0}%</small>
        </div>
        <div className="log" ref={logRef} aria-live="polite">
          {lines.map((l, i) => (
            <div key={i} className={l.kind}>
              {formatTime(l.at)}  {l.text}
            </div>
          ))}
        </div>
        <div className="foot">
          <button ref={closeRef} className="btn primary" disabled={!canClose} onClick={onClose}>
            {canClose ? "Cerrar" : "Aplicando…"}
          </button>
        </div>
      </div>
    </div>
  );
}

function formatTime(iso: string) {
  return new Date(iso).toLocaleTimeString("es-ES", { hour: "2-digit", minute: "2-digit", second: "2-digit" });
}
