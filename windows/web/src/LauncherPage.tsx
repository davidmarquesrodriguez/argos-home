import { useCallback, useEffect, useState } from "react";
import { api, ApiError, type LauncherStatus } from "./api";
import { JobModal } from "./JobModal";

interface Props {
  connected: boolean;
  onGoConnect: () => void;
}

function message(e: unknown) {
  return e instanceof ApiError ? e.message : String(e);
}

export function LauncherPage({ connected, onGoConnect }: Props) {
  const [status, setStatus] = useState<LauncherStatus | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [job, setJob] = useState<string | null>(null);
  const [switching, setSwitching] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      setStatus(await api.launcher());
    } catch (e) {
      setError(message(e));
    }
  }, []);

  useEffect(() => {
    if (connected) void load();
  }, [connected, load]);

  const install = async () => {
    setError(null);
    try {
      setJob((await api.installLauncher()).jobId);
    } catch (e) {
      setError(message(e));
    }
  };

  const toggleHome = async () => {
    if (!status) return;
    setSwitching(true);
    setError(null);
    try {
      setStatus(await api.setHomeButton(!status.homeButton));
    } catch (e) {
      setError(message(e));
    } finally {
      setSwitching(false);
    }
  };

  const lead = "Tu pantalla de inicio: la hora, tus apps favoritas, lo que suena y fondos dibujados.";

  if (!connected) {
    return (
      <>
        <h2>Launcher</h2>
        <p className="lead">{lead}</p>
        <div className="card">
          <h3>Conecta primero el Fire Stick</h3>
          <p className="sub">Esta sección necesita la conexión con la tele.</p>
          <button className="btn primary" onClick={onGoConnect}>Ir a Conexión</button>
        </div>
      </>
    );
  }

  const installed = status?.installed;
  const bundled = status?.bundled;

  return (
    <>
      <h2>Launcher</h2>
      <p className="lead">{lead}</p>

      {error && (
        <div className="card error-card" role="alert">
          <h3>Algo ha fallado</h3>
          <p className="sub">{error}</p>
          <button className="btn" onClick={() => void load()}>Reintentar</button>
        </div>
      )}

      {!status && !error && (
        <div className="card">
          <p className="wait" style={{ margin: 0 }}>
            <span className="spin" aria-hidden="true" /> Mirando el Fire Stick…
          </p>
        </div>
      )}

      {status && (
        <div className="card">
          <h3>
            Estado{" "}
            {installed ? (
              <span className="pill ok">Instalado · v{installed.versionName ?? installed.versionCode}</span>
            ) : (
              <span className="pill">No instalado</span>
            )}
          </h3>
          <p className="sub">
            {!bundled
              ? "Esta versión de Argos Home no incluye el launcher."
              : !installed
                ? "Se instala en el Fire Stick en unos segundos. No borra nada."
                : status.updateAvailable
                  ? `Hay una versión nueva: ${bundled.versionName}.`
                  : installed.versionCode > bundled.versionCode
                    ? "Tienes una versión más nueva que la que trae esta app. No se toca."
                    : "Tienes la última versión."}
          </p>
          {bundled && (!installed || status.updateAvailable) && (
            <button className="btn primary" onClick={() => void install()} disabled={!!job}>
              {installed ? `Actualizar a ${bundled.versionName}` : "Instalar launcher"}
            </button>
          )}
        </div>
      )}

      {status && installed && (
        <div className="card">
          <div className="setting">
            <div>
              <div className="t">Abrir mi launcher al pulsar Inicio</div>
              <div className="d">
                Usa un servicio de accesibilidad que solo mira si se abre el inicio de Amazon. Al pulsar Inicio en el mando
                puede verse un momento el inicio de Amazon.
              </div>
            </div>
            <button
              className="sw"
              role="switch"
              aria-label="Abrir mi launcher al pulsar Inicio"
              aria-checked={status.homeButton}
              disabled={switching}
              onClick={() => void toggleHome()}
            />
          </div>
          <div className="setting">
            <div>
              <div className="t">«Lo que suena»</div>
              <div className="d">
                {status.nowPlayingAccess
                  ? "Permiso concedido: el launcher muestra la canción de Spotify u otra app de música."
                  : "Falta el permiso. Vuelve a instalar el launcher para concederlo."}
              </div>
            </div>
            <span className={`pill ${status.nowPlayingAccess ? "ok" : "warn"}`}>{status.nowPlayingAccess ? "Activo" : "Sin permiso"}</span>
          </div>
        </div>
      )}

      {status && installed && (
        <div className="card">
          <h3>Favoritas, salvapantallas y estilo</h3>
          <p className="sub" style={{ margin: 0 }}>
            Se cambian en la tele. Pon el foco en una favorita y pulsa <b>☰</b> en el mando para moverla o quitarla; en{" "}
            <b>Todas las apps</b>, <b>☰</b> la añade. El resto está en el icono de ajustes, arriba a la derecha. Las fotos y el
            tiempo se cambian desde el móvil: en la tele, Ajustes → Configurar desde el móvil.
          </p>
        </div>
      )}

      {job && (
        <JobModal
          jobId={job}
          title="Instalando el launcher"
          doneTitle="Launcher listo"
          onClose={() => {
            setJob(null);
            void load();
          }}
        />
      )}
    </>
  );
}
