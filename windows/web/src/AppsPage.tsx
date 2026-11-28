import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError, type ApkCheck, type ArgosTvStatus, type UserApp } from "./api";
import { JobModal } from "./JobModal";
import { formatMb } from "./format";

interface Props {
  connected: boolean;
  onGoConnect: () => void;
}

function message(e: unknown) {
  return e instanceof ApiError ? e.message : String(e);
}

const LEAD = "Instala, actualiza y quita apps del Fire Stick. Nunca se baja de versión.";

export function AppsPage({ connected, onGoConnect }: Props) {
  const [apps, setApps] = useState<UserApp[] | null>(null);
  const [argos, setArgos] = useState<ArgosTvStatus | null>(null);
  const [argosError, setArgosError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [job, setJob] = useState<{ id: string; title: string; doneTitle: string } | null>(null);
  const [confirm, setConfirm] = useState<string | null>(null);
  const [apk, setApk] = useState<ApkCheck | null>(null);
  const [apkState, setApkState] = useState<"idle" | "reading" | "error">("idle");
  const [apkError, setApkError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);
    setArgosError(null);
    api.argosTv().then(setArgos, (e) => setArgosError(message(e)));
    try {
      setApps(await api.apps());
    } catch (e) {
      setError(message(e));
    }
  }, []);

  useEffect(() => {
    if (connected) void load();
  }, [connected, load]);

  const startJob = async (title: string, doneTitle: string, start: () => Promise<{ jobId: string }>) => {
    setError(null);
    try {
      const { jobId } = await start();
      setConfirm(null);
      setJob({ id: jobId, title, doneTitle });
    } catch (e) {
      setError(message(e));
    }
  };

  const readApk = async (file: File) => {
    if (!file.name.toLowerCase().endsWith(".apk")) {
      setApk(null);
      setApkState("error");
      setApkError("Ese archivo no es un .apk.");
      return;
    }
    setApk(null);
    setApkError(null);
    setApkState("reading");
    try {
      setApk(await api.checkApk(file));
      setApkState("idle");
    } catch (e) {
      setApkState("error");
      setApkError(message(e));
    }
  };

  if (!connected) {
    return (
      <>
        <h2>Aplicaciones</h2>
        <p className="lead">{LEAD}</p>
        <div className="card">
          <h3>Conecta primero el Fire Stick</h3>
          <p className="sub">Esta sección necesita la conexión con la tele.</p>
          <button className="btn primary" onClick={onGoConnect}>Ir a Conexión</button>
        </div>
      </>
    );
  }

  const busy = !!job;
  const total = apps?.reduce((sum, a) => sum + (a.sizeBytes ?? 0), 0) ?? 0;

  return (
    <>
      <h2>Aplicaciones</h2>
      <p className="lead">{LEAD}</p>

      {error && (
        <div className="card error-card" role="alert">
          <h3>Algo ha fallado</h3>
          <p className="sub">{error}</p>
          <button className="btn" onClick={() => void load()}>Reintentar</button>
        </div>
      )}

      <div className="apps-top">
        <ArgosTvCard status={argos} error={argosError} busy={busy} onInstall={() => void startJob("Instalando ARGOS TV", "ARGOS TV lista", api.installArgosTv)} />

        <div className="card apk-card">
          <h3>Instalar un APK</h3>
          {apk ? (
            <ApkSummary
              check={apk}
              busy={busy}
              onInstall={() => void startJob(`Instalando ${apk.label}`, `${apk.label} lista`, () => api.installApk(apk.token))}
              onCancel={() => setApk(null)}
            />
          ) : (
            <DropZone reading={apkState === "reading"} onFile={(f) => void readApk(f)} disabled={busy} />
          )}
          {apkState === "error" && apkError && (
            <p className="error" role="alert">{apkError}</p>
          )}
        </div>
      </div>

      <div className="card">
        <h3 className="apps-title">
          Instaladas por ti
          {apps && (
            <span className="muted">
              {apps.length} app{apps.length === 1 ? "" : "s"}
              {total > 0 && <> · {formatMb(total)}</>}
            </span>
          )}
        </h3>
        {!apps && !error && (
          <p className="wait" style={{ margin: 0 }}>
            <span className="spin" aria-hidden="true" /> Leyendo las apps del Fire Stick…
          </p>
        )}
        {apps?.length === 0 && <p className="sub" style={{ margin: 0 }}>No has instalado ninguna app aparte de las de Amazon.</p>}
        {apps?.map((a) => (
          <div className="app-row" key={a.package}>
            <AppIcon label={a.label} />
            <div style={{ minWidth: 0 }}>
              <div className="an">{a.label}</div>
              <div className="ap mono">{a.package}</div>
            </div>
            {confirm === a.package ? (
              <span className="row confirm-row">
                <span className="confirm">¿Desinstalar {a.label}? Se borran sus datos.</span>
                <button
                  className="btn danger"
                  disabled={busy}
                  onClick={() => void startJob(`Desinstalando ${a.label}`, `${a.label} desinstalada`, () => api.uninstallApp(a.package))}
                >
                  Sí, desinstalar
                </button>
                <button className="btn" onClick={() => setConfirm(null)}>No</button>
              </span>
            ) : (
              <>
                <span className="num" title={a.versionName ?? undefined}>{shortVersion(a.versionName)}</span>
                <span className="num">{a.sizeBytes ? formatMb(a.sizeBytes) : ""}</span>
                <button className="btn sm" disabled={busy} onClick={() => setConfirm(a.package)}>
                  Desinstalar
                </button>
              </>
            )}
          </div>
        ))}
      </div>

      {apps && (
        <div className="row">
          <button className="btn" onClick={() => void load()} disabled={busy}>Volver a leer el Fire Stick</button>
        </div>
      )}

      {job && (
        <JobModal
          jobId={job.id}
          title={job.title}
          doneTitle={job.doneTitle}
          onClose={() => {
            setJob(null);
            setApk(null);
            void load();
          }}
        />
      )}
    </>
  );
}

function ArgosTvCard({ status, error, busy, onInstall }: { status: ArgosTvStatus | null; error: string | null; busy: boolean; onInstall: () => void }) {
  const upToDate = status && (status.installedIsNewer || (status.installed && !status.canInstall && !status.error));
  return (
    <div className="card argos-card">
      <h3>
        <img className="argos-ico" src="/argostv.png" alt="" />
        ARGOS TV
        {status?.installedIsNewer && status.installed !== status.latest && <span className="pill">Más nueva que la publicada</span>}
      </h3>
      <p className="sub">
        {!status
          ? "Mirando ARGOS TV…"
          : status.installed
            ? status.installedIsNewer && status.latest && status.installed !== status.latest
              ? `Tienes la ${status.installed}. La publicada en argostv.es es la ${status.latest}, así que no se toca.`
              : `Tienes la ${status.installed}${status.latest ? `. La última publicada es la ${status.latest}.` : "."}`
            : "Reproductor IPTV gratuito y sin anuncios. Añades tu lista M3U o tu cuenta Xtream Codes; no incluye canales."}
      </p>
      {(error || status?.error) && <p className="error">{error ?? status?.error}</p>}
      <div className="row">
        {!status ? (
          <span className="spin" aria-hidden="true" />
        ) : upToDate ? (
          <span className="pill ok">Al día</span>
        ) : (
          <button className="btn primary" disabled={busy || !status.canInstall} onClick={onInstall}>
            {status.installed ? `Actualizar a la ${status.latest}` : "Instalar"}
          </button>
        )}
      </div>
    </div>
  );
}

function DropZone({ reading, disabled, onFile }: { reading: boolean; disabled: boolean; onFile: (f: File) => void }) {
  const [over, setOver] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  return (
    <label
      className={`drop ${over ? "over" : ""}`}
      onDragOver={(e) => {
        e.preventDefault();
        if (!disabled) setOver(true);
      }}
      onDragLeave={() => setOver(false)}
      onDrop={(e) => {
        e.preventDefault();
        setOver(false);
        const file = e.dataTransfer.files[0];
        if (file && !disabled && !reading) onFile(file);
      }}
    >
      <input
        ref={input}
        id="apk-file"
        type="file"
        accept=".apk,application/vnd.android.package-archive"
        className="sr-only"
        disabled={disabled || reading}
        onChange={(e) => {
          const file = e.target.files?.[0];
          if (file) onFile(file);
          e.target.value = "";
        }}
      />
      {reading ? (
        <>
          <span className="spin" aria-hidden="true" />
          <b>Leyendo el APK…</b>
        </>
      ) : (
        <>
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
            <path d="M12 15V3M7 8l5-5 5 5" />
            <path d="M4 17v2a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-2" />
          </svg>
          <b>Arrastra aquí un .apk</b>
          <span>o pulsa para elegirlo</span>
        </>
      )}
    </label>
  );
}

function ApkSummary({ check, busy, onInstall, onCancel }: { check: ApkCheck; busy: boolean; onInstall: () => void; onCancel: () => void }) {
  return (
    <div className="apk-sum">
      <div className="apk-head">
        <AppIcon label={check.label} />
        <div style={{ minWidth: 0 }}>
          <div className="an">
            {check.label} {check.versionName && <span className="muted">{check.versionName}</span>}
          </div>
          <div className="ap mono">{check.package}</div>
        </div>
      </div>
      <p className={check.canInstall ? "sub" : "note warn-text"} role={check.canInstall ? undefined : "status"}>{check.message}</p>
      <div className="row">
        {check.canInstall && (
          <button className="btn primary" disabled={busy} onClick={onInstall}>
            {check.verdict === "update" ? "Actualizar" : "Instalar"}
          </button>
        )}
        <button className="btn" onClick={onCancel}>{check.canInstall ? "Cancelar" : "Elegir otro"}</button>
      </div>
    </div>
  );
}

/** "26.21.0+rc3-2026.11.17" → "26.21.0"; the full version shows on hover. */
function shortVersion(v: string | null) {
  if (!v) return "—";
  return v.match(/^\d+(\.\d+)*/)?.[0] ?? v;
}

/** Apps have no icon over adb, so each gets its initial on a colour taken from its name. */
function AppIcon({ label }: { label: string }) {
  let hash = 0;
  for (const ch of label) hash = (hash * 31 + ch.charCodeAt(0)) | 0;
  const hue = Math.abs(hash) % 360;
  const initial = label.replace(/[^\p{L}\p{N}]/gu, "").slice(0, 2) || "?";
  return (
    <span className="app-ico" style={{ background: `hsl(${hue} 45% 40%)` }} aria-hidden="true">
      {initial.length > 1 && /\p{N}/u.test(initial[0]) ? initial : initial[0].toUpperCase()}
    </span>
  );
}
