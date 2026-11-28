import { useCallback, useEffect, useRef, useState } from "react";
import { api, ApiError, type ConnectionResult, type DeviceInfo, type Status } from "./api";
import { formatGb, freePercent } from "./format";

export type Connection =
  | { state: "idle" }
  | { state: "connecting"; host: string; auto: boolean }
  | { state: "waiting"; host: string }
  | { state: "connected"; host: string };

interface Props {
  status: Status;
  connection: Connection;
  onConnectionChange: (c: Connection) => void;
  onRecheckAdb: () => Promise<void>;
}

const CHECK_EVERY_MS = 2000;

const MESSAGES: Record<string, string> = {
  unreachable:
    "No responde nada en esa IP. Comprueba que el Fire Stick está encendido, que está en la misma Wi-Fi que el PC, que la Depuración ADB está activada y que la IP es la correcta.",
  invalidAddress: "Escribe la IP tal como aparece en la tele, por ejemplo 192.168.1.47.",
  adbMissing: "No se encuentra adb.exe en este PC.",
  failed: "No se ha podido conectar. Prueba otra vez y, si sigue fallando, reinicia el Fire Stick.",
};

export function ConnectionPage({ status, connection, onConnectionChange, onRecheckAdb }: Props) {
  const [ip, setIp] = useState(status.lastHost ?? "");
  const [error, setError] = useState<string | null>(null);
  const [scan, setScan] = useState<{ busy: boolean; hosts: string[] | null }>({ busy: false, hosts: null });
  const triedAuto = useRef(false);

  const handleResult = useCallback(
    (host: string, result: ConnectionResult, auto: boolean) => {
      if (result.status === "connected") {
        onConnectionChange({ state: "connected", host });
      } else if (result.status === "waitingForApproval") {
        onConnectionChange({ state: "waiting", host });
      } else {
        onConnectionChange({ state: "idle" });
        // A silent reconnection attempt at start-up only shows an error if the user asked for it.
        if (!auto) setError(MESSAGES[result.status] ?? MESSAGES.failed);
      }
    },
    [onConnectionChange],
  );

  const connect = useCallback(
    async (host: string, auto = false) => {
      setError(null);
      onConnectionChange({ state: "connecting", host, auto });
      try {
        handleResult(host, await api.connect(host), auto);
      } catch (e) {
        onConnectionChange({ state: "idle" });
        if (!auto) setError(e instanceof ApiError ? e.message : String(e));
      }
    },
    [handleResult, onConnectionChange],
  );

  // Reconnect on start-up to the Fire Stick used last time.
  useEffect(() => {
    if (triedAuto.current) return;
    triedAuto.current = true;
    if (status.adbFound && status.lastHost && connection.state === "idle") {
      void connect(status.lastHost, true);
    }
  }, [status, connection.state, connect]);

  // While the TV shows the "Allow USB debugging?" prompt, check every few seconds.
  useEffect(() => {
    if (connection.state !== "waiting") return;
    const host = connection.host;
    const timer = window.setInterval(async () => {
      try {
        const result = await api.check();
        if (result.status !== "waitingForApproval") handleResult(host, result, false);
      } catch {
        // Keep waiting; a single failed check is not a reason to give up.
      }
    }, CHECK_EVERY_MS);
    return () => window.clearInterval(timer);
  }, [connection, handleResult]);

  const runScan = async () => {
    setError(null);
    setScan({ busy: true, hosts: null });
    try {
      const { hosts } = await api.scan();
      setScan({ busy: false, hosts });
      if (hosts.length === 1) setIp(hosts[0]);
    } catch (e) {
      setScan({ busy: false, hosts: null });
      setError(e instanceof ApiError ? e.message : String(e));
    }
  };

  const disconnect = async () => {
    await api.disconnect().catch(() => undefined);
    onConnectionChange({ state: "idle" });
  };

  if (!status.adbFound) {
    return <AdbMissing onRecheck={onRecheckAdb} />;
  }

  if (connection.state === "connected") {
    return <Connected host={connection.host} onDisconnect={disconnect} />;
  }

  const busy = connection.state === "connecting";

  return (
    <>
      <h2>Conexión</h2>
      <p className="lead">Solo hay que prepararlo la primera vez. Después Argos Home se conecta solo a tu Fire Stick.</p>

      {connection.state === "waiting" ? (
        <div className="card accent-card" role="status">
          <h3>
            <span className="spin" aria-hidden="true" /> Mira la tele
          </h3>
          <p className="sub">
            Aparecerá el aviso <b>«¿Permitir la depuración USB?»</b>. Marca <b>«Permitir siempre desde este ordenador»</b> y pulsa{" "}
            <b>Aceptar</b> con el mando.
          </p>
          <p className="sub" style={{ margin: 0 }}>
            Si el aviso no aparece o lo has cerrado, cancela y vuelve a conectar.
          </p>
          <div className="row" style={{ marginTop: 14 }}>
            <button className="btn" onClick={() => void disconnect()}>Cancelar</button>
          </div>
        </div>
      ) : (
        <>
          <div className="card">
            <h3>Prepara el Fire Stick</h3>
            <p className="sub">Con el mando, en la tele:</p>
            <ol className="steps">
              <li>Entra en <b>Configuración → Mi Fire TV → Acerca de</b>.</li>
              <li>Pulsa <b>7 veces</b> sobre el nombre del dispositivo. Aparecerá «Ya eres desarrollador».</li>
              <li>Vuelve atrás, entra en <b>Opciones para desarrolladores</b> y activa <b>Depuración ADB</b>.</li>
              <li>En <b>Acerca de → Red</b>, apunta la <b>dirección IP</b> y escríbela aquí abajo.</li>
            </ol>
          </div>

          <div className="card">
            <h3>Conectar</h3>
            <p className="sub">El PC y el Fire Stick tienen que estar en la misma red Wi-Fi.</p>
            <form
              className="row"
              onSubmit={(e) => {
                e.preventDefault();
                void connect(ip);
              }}
            >
              <label className="sr-only" htmlFor="ip">IP del Fire Stick</label>
              <input
                id="ip"
                type="text"
                inputMode="decimal"
                placeholder="192.168.1.47"
                value={ip}
                onChange={(e) => setIp(e.target.value)}
                disabled={busy}
                autoComplete="off"
                spellCheck={false}
              />
              <button className="btn primary" type="submit" disabled={busy || ip.trim() === ""}>
                {busy ? "Conectando…" : "Conectar"}
              </button>
              <button className="btn" type="button" onClick={() => void runScan()} disabled={busy || scan.busy}>
                {scan.busy ? "Buscando…" : "Buscar en mi red"}
              </button>
            </form>

            {busy && (
              <p className="wait">
                <span className="spin" aria-hidden="true" />
                {connection.auto ? `Conectando con tu Fire Stick (${connection.host})…` : "Conectando…"}
              </p>
            )}

            {scan.busy && (
              <p className="wait">
                <span className="spin" aria-hidden="true" />
                Buscando aparatos con la Depuración ADB activada en tu red. Tarda unos segundos.
              </p>
            )}
            {scan.hosts && scan.hosts.length === 0 && (
              <p className="note">
                No he encontrado ninguno. Comprueba que la Depuración ADB está activada y escribe la IP a mano.
              </p>
            )}
            {scan.hosts && scan.hosts.length > 0 && (
              <div className="found">
                <span>Encontrados:</span>
                {scan.hosts.map((h) => (
                  <button key={h} className="chip" type="button" aria-pressed={ip === h} onClick={() => setIp(h)}>
                    {h}
                  </button>
                ))}
              </div>
            )}

            {error && (
              <p className="error" role="alert">{error}</p>
            )}
          </div>
        </>
      )}
    </>
  );
}

function Connected({ host, onDisconnect }: { host: string; onDisconnect: () => Promise<void> }) {
  const [device, setDevice] = useState<DeviceInfo | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setDevice(await api.device());
    } catch (e) {
      setError(e instanceof ApiError ? e.message : String(e));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <>
      <h2>Conexión</h2>
      <p className="lead">El PC y el Fire Stick están conectados por Wi-Fi.</p>

      <div className="card">
        <h3>{device ? device.modelName : "Leyendo el Fire Stick…"}</h3>
        <p className="sub">
          Conectado en {host}
          {device && device.modelName !== device.modelCode && <> · modelo {device.modelCode}</>}
        </p>

        {error && <p className="error" role="alert">{error}</p>}

        {device && (
          <div className="device">
            <div className="kv">
              <div className="k">Sistema</div>
              <div className="v">{device.systemVersion}</div>
              <div className="k2">Android {device.androidVersion}</div>
            </div>
            <div className="kv">
              <div className="k">ARGOS TV</div>
              {device.argosTv ? (
                <>
                  <div className="v">
                    Instalada{device.argosTv.versionName && <> · v{device.argosTv.versionName}</>}
                  </div>
                  <div className="k2 mono">{device.argosTv.packageName}</div>
                </>
              ) : (
                <div className="v muted">No instalada</div>
              )}
            </div>
            <Meter label="Memoria RAM libre" available={device.ramAvailableBytes} total={device.ramTotalBytes} />
            <Meter label="Almacenamiento libre" available={device.storageAvailableBytes} total={device.storageTotalBytes} />
          </div>
        )}
      </div>

      <div className="row">
        <button className="btn" onClick={() => void onDisconnect()}>Desconectar</button>
        <button className="btn" onClick={() => void load()} disabled={loading}>
          {loading ? "Actualizando…" : "Actualizar datos"}
        </button>
      </div>
    </>
  );
}

function Meter({ label, available, total }: { label: string; available: number | null; total: number | null }) {
  const pct = freePercent(available, total);
  return (
    <div className="kv">
      <div className="k">{label}</div>
      <div className="v">
        {formatGb(available)} de {formatGb(total)}
      </div>
      <div className="bar" role="meter" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct} aria-label={label}>
        <i style={{ width: `${pct}%` }} />
      </div>
    </div>
  );
}

function AdbMissing({ onRecheck }: { onRecheck: () => Promise<void> }) {
  const [busy, setBusy] = useState(false);
  return (
    <>
      <h2>Conexión</h2>
      <p className="lead">Para hablar con el Fire Stick, Argos Home usa una herramienta oficial de Google llamada adb.</p>
      <div className="card">
        <h3>Falta adb en este PC</h3>
        <ol className="steps">
          <li>
            Descarga <b>SDK Platform-Tools para Windows</b> desde{" "}
            <a href="https://developer.android.com/tools/releases/platform-tools" target="_blank" rel="noreferrer">
              developer.android.com
            </a>
            .
          </li>
          <li>Descomprime el zip y copia la carpeta <b>platform-tools</b> junto a Argos Home.exe.</li>
          <li>Vuelve aquí y pulsa «Comprobar otra vez».</li>
        </ol>
        <button
          className="btn primary"
          disabled={busy}
          onClick={async () => {
            setBusy(true);
            await onRecheck();
            setBusy(false);
          }}
        >
          {busy ? "Comprobando…" : "Comprobar otra vez"}
        </button>
      </div>
    </>
  );
}
