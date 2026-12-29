import { useCallback, useEffect, useState, type ReactNode } from "react";
import { api, ApiError, type Status } from "./api";
import { ConnectionPage, type Connection } from "./ConnectionPage";
import { AppsPage } from "./AppsPage";
import { LauncherPage } from "./LauncherPage";
import { OptimizationPage } from "./OptimizationPage";

type Section = "conn" | "launcher" | "apps" | "opt";

const SECTIONS: { id: Section; label: string; icon: ReactNode }[] = [
  {
    id: "conn",
    label: "Conexión",
    icon: (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
        <path d="M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0M2 9a15 15 0 0 1 20 0" />
        <circle cx="12" cy="19.5" r="1" />
      </svg>
    ),
  },
  {
    id: "launcher",
    label: "Launcher",
    icon: (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
        <rect x="3" y="3" width="7" height="7" rx="1.5" />
        <rect x="14" y="3" width="7" height="7" rx="1.5" />
        <rect x="3" y="14" width="7" height="7" rx="1.5" />
        <rect x="14" y="14" width="7" height="7" rx="1.5" />
      </svg>
    ),
  },
  {
    id: "apps",
    label: "Aplicaciones",
    icon: (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
        <path d="M12 3v12M7 10l5 5 5-5" />
        <path d="M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
      </svg>
    ),
  },
  {
    id: "opt",
    label: "Optimización",
    icon: (
      <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
        <path d="M13 2 4 14h7l-1 8 9-12h-7z" />
      </svg>
    ),
  },
];

export function App() {
  const [section, setSection] = useState<Section>("conn");
  // A section is created on its first visit, so connecting does not read everything from the Fire Stick at once.
  const [visited, setVisited] = useState<ReadonlySet<Section>>(new Set(["conn"]));
  const go = useCallback((s: Section) => {
    setVisited((v) => (v.has(s) ? v : new Set(v).add(s)));
    setSection(s);
  }, []);
  const [status, setStatus] = useState<Status | null>(null);
  const [statusError, setStatusError] = useState<string | null>(null);
  const [connection, setConnection] = useState<Connection>({ state: "idle" });

  const loadStatus = useCallback(async () => {
    try {
      setStatusError(null);
      setStatus(await api.status());
    } catch (e) {
      setStatusError(e instanceof ApiError ? e.message : String(e));
    }
  }, []);

  useEffect(() => {
    void loadStatus();
  }, [loadStatus]);

  // A file dropped outside the APK box must not make the window open it.
  useEffect(() => {
    const block = (e: DragEvent) => e.preventDefault();
    window.addEventListener("dragover", block);
    window.addEventListener("drop", block);
    return () => {
      window.removeEventListener("dragover", block);
      window.removeEventListener("drop", block);
    };
  }, []);

  const connected = connection.state === "connected";

  return (
    <div className="app">
      <nav className="side" aria-label="Secciones">
        <div className="brand">
          <img className="brand-mark" src="/icon.svg" alt="" />
          <span>
            argos <span className="brand-home">home</span>
          </span>
        </div>
        {SECTIONS.map((s) => (
          <button
            key={s.id}
            className="navbtn"
            aria-current={section === s.id}
            onClick={() => go(s.id)}
          >
            {s.icon}
            {s.label}
          </button>
        ))}
        <div className="status" title={connected ? connection.host : undefined}>
          <span className="st">
            <span className={`dot ${connected ? "on" : ""}`} />
            {connected ? `Conectado · ${connection.host}` : "Sin conexión"}
          </span>
          {status && <small>Argos Home {status.appVersion}</small>}
        </div>
      </nav>

      <main>
        <div className="content">
          {statusError && (
            <div className="card error-card" role="alert">
              <h3>Algo ha fallado</h3>
              <p className="sub">{statusError}</p>
              <button className="btn" onClick={() => void loadStatus()}>Reintentar</button>
            </div>
          )}
          {/* Once visited, pages stay mounted and are only hidden, so switching sections does not read the Fire Stick again. */}
          <div className="page" hidden={section !== "conn"}>
            {status && (
              <ConnectionPage
                status={status}
                connection={connection}
                onConnectionChange={setConnection}
                onRecheckAdb={loadStatus}
              />
            )}
          </div>
          <div className="page" hidden={section !== "launcher"}>
            {visited.has("launcher") && <LauncherPage key={connected ? connection.host : "off"} connected={connected} onGoConnect={() => go("conn")} />}
          </div>
          <div className="page" hidden={section !== "apps"}>
            {visited.has("apps") && <AppsPage key={connected ? connection.host : "off"} connected={connected} onGoConnect={() => go("conn")} />}
          </div>
          <div className="page" hidden={section !== "opt"}>
            {visited.has("opt") && <OptimizationPage key={connected ? connection.host : "off"} connected={connected} onGoConnect={() => go("conn")} />}
          </div>
        </div>
      </main>
    </div>
  );
}
