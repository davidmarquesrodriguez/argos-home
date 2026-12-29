import { useCallback, useEffect, useState } from "react";
import { api, type Animations, type BenchmarkResult, type TuningChoice } from "./api";
import { Collapse } from "./Collapse";
import { formatMb } from "./format";

type StartJob = (title: string, start: () => Promise<{ jobId: string }>) => Promise<void>;

const ANIMATIONS: [Animations, string][] = [["1", "Normal"], ["0.5", "0,5×"], ["0", "No"]];

export const animationsLabel = (a: Animations) => ({ "1": "normales", "0.5": "a 0,5×", "0": "desactivadas" })[a];

export function SpeedCard(props: {
  tuning: TuningChoice;
  onChange: (t: TuningChoice) => void;
  open: boolean;
  onToggle: () => void;
  busy: boolean;
  startJob: StartJob;
}) {
  const { tuning, onChange, open, onToggle, busy, startJob } = props;
  return (
    <div className="card">
      <Collapse id="speed" open={open} onToggle={onToggle} title="Velocidad" sub={open ? "Menos espera al moverte por los menús." : `Animaciones ${animationsLabel(tuning.animations)}`} />
      {open && (
        <div id="b-speed">
          <div className="setting">
            <div>
              <div className="t">Animaciones</div>
              <div className="d">0,5× se nota más rápido y sigue siendo agradable.</div>
            </div>
            <div className="seg" role="group" aria-label="Animaciones">
              {ANIMATIONS.map(([value, label]) => (
                <button key={value} aria-pressed={tuning.animations === value} onClick={() => onChange({ ...tuning, animations: value })}>
                  {label}
                </button>
              ))}
            </div>
          </div>
          <div className="setting">
            <div>
              <div className="t">Ahora mismo</div>
              <div className="d">Se hace al momento y no necesita copia: no deja nada cambiado.</div>
            </div>
            <div className="row">
              <button className="btn" disabled={busy} onClick={() => void startJob("Cerrando apps", api.closeApps)}>Cerrar apps abiertas</button>
              <button className="btn" disabled={busy} onClick={() => void startJob("Vaciando cachés", api.clearCaches)}>Borrar cachés</button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}

const PRIVACY: { key: "limitAdTracking" | "noUsageData" | "quietNotifications"; title: string; text: string }[] = [
  { key: "limitAdTracking", title: "Bloquear el seguimiento de anuncios", text: "Amazon y las apps dejan de usar tu actividad para elegir anuncios." },
  { key: "noUsageData", title: "Desactivar la recogida de datos de uso", text: "No se envía qué apps usas ni cuánto tiempo." },
  { key: "quietNotifications", title: "Silenciar los avisos emergentes", text: "Sin avisos de promociones encima de lo que ves." },
];

export function PrivacyCard(props: { tuning: TuningChoice; onChange: (t: TuningChoice) => void; open: boolean; onToggle: () => void }) {
  const { tuning, onChange, open, onToggle } = props;
  const on = PRIVACY.filter((p) => tuning[p.key]).length;
  return (
    <div className="card">
      <Collapse id="priv" open={open} onToggle={onToggle} title="Privacidad" sub={open ? "Menos datos para Amazon." : `${on} de ${PRIVACY.length} opciones activadas`} />
      {open && (
        <div id="b-priv">
          {PRIVACY.map((p) => (
            <div className="setting" key={p.key}>
              <div>
                <div className="t">{p.title}</div>
                <div className="d">{p.text}</div>
              </div>
              <button className="sw" role="switch" aria-label={p.title} aria-checked={tuning[p.key]} onClick={() => onChange({ ...tuning, [p.key]: !tuning[p.key] })} />
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

const pct = (n: number) => `${n.toLocaleString("es-ES", { maximumFractionDigits: 1 })} %`;
const secs = (ms: number | null) => (ms == null ? "—" : `${(ms / 1000).toLocaleString("es-ES", { minimumFractionDigits: 2, maximumFractionDigits: 2 })} s`);

/** Difference with the first measurement, coloured by whether it is better. */
function Delta({ now, first, higherIsBetter, format }: { now: number; first: number; higherIsBetter: boolean; format: (n: number) => string }) {
  const diff = now - first;
  if (Math.abs(diff) < 1e-9) return null;
  const better = higherIsBetter ? diff > 0 : diff < 0;
  return <span className={`delta ${better ? "good" : "bad"}`}>{(diff > 0 ? "+" : "−") + format(Math.abs(diff))}</span>;
}

export function PerformanceCard(props: { open: boolean; onToggle: () => void; busy: boolean; startJob: StartJob; refresh: number }) {
  const { open, onToggle, busy, startJob, refresh } = props;
  const [results, setResults] = useState<BenchmarkResult[] | null>(null);

  const load = useCallback(() => {
    api.benchmarks().then(setResults, () => setResults([]));
  }, []);
  useEffect(load, [load, refresh]);

  const shown = (results ?? []).slice(-4);
  const first = shown[0];
  const apps = [...new Set(shown.flatMap((r) => r.appStarts.map((a) => a.name)))];
  const firstNav = shown.find((r) => r.navigation);
  const start = (r: BenchmarkResult, name: string) => r.appStarts.find((a) => a.name === name)?.milliseconds ?? null;

  return (
    <div className="card">
      <Collapse
        id="perf"
        open={open}
        onToggle={onToggle}
        title="Rendimiento"
        sub={open ? "Mide el Fire Stick en reposo (mediana de 5 muestras) y abre ARGOS TV, Netflix y Prime Video tres veces cada una; con Argos Home también mide la fluidez al navegar. Tarda unos 4 minutos." : `${results?.length ?? 0} mediciones`}
      />
      {open && (
        <div id="b-perf">
          {shown.length > 0 && (
            <div className="perf-wrap">
              <table className="perf">
                <thead>
                  <tr>
                    <th />
                    {shown.map((r) => (
                      <th key={r.id}>
                        {r.label}
                        <small>{new Date(r.at).toLocaleString("es-ES", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" })}</small>
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  <Row label="RAM libre" values={shown.map((r) => r.ramAvailableBytes)} first={first.ramAvailableBytes} higher format={formatMb} />
                  <Row label="Servicios de Amazon" values={shown.map((r) => r.amazonRamBytes)} first={first.amazonRamBytes} format={formatMb} />
                  <Row label="Procesos" values={shown.map((r) => r.processes)} first={first.processes} format={(n) => String(Math.round(n))} />
                  <Row label="CPU en reposo" values={shown.map((r) => r.cpuBusyPercent)} first={first.cpuBusyPercent} format={pct} />
                  <tr>
                    <th>Pantalla de inicio</th>
                    {shown.map((r) => (
                      <td key={r.id}>
                        {r.homeScreen}
                        <small>{formatMb(r.homeScreenRamBytes)}</small>
                      </td>
                    ))}
                  </tr>
                  {apps.map((name) => (
                    <tr key={name}>
                      <th>Abrir {name}</th>
                      {shown.map((r) => (
                        <td key={r.id}>
                          {secs(start(r, name))}
                          {r !== first && start(r, name) != null && start(first, name) != null && (
                            <Delta now={start(r, name)!} first={start(first, name)!} higherIsBetter={false} format={(n) => secs(n)} />
                          )}
                        </td>
                      ))}
                    </tr>
                  ))}
                  {firstNav && (
                    <tr>
                      <th>Fotogramas lentos al navegar</th>
                      {shown.map((r) => (
                        <td key={r.id}>
                          {r.navigation ? pct(r.navigation.jankyPercent) : "—"}
                          {r.navigation && <small>90 % en {r.navigation.percentile90Ms} ms</small>}
                          {r.navigation && r !== firstNav && (
                            <Delta now={r.navigation.jankyPercent} first={firstNav.navigation!.jankyPercent} higherIsBetter={false} format={pct} />
                          )}
                        </td>
                      ))}
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          )}
          <div className="row" style={{ marginTop: shown.length ? 14 : 0 }}>
            <button className="btn primary" disabled={busy} onClick={() => void startJob("Midiendo el rendimiento", () => api.runBenchmark(null))}>
              Medir ahora
            </button>
            <span className="note" style={{ margin: 0 }}>Durante la medición la tele abrirá y cerrará apps sola.</span>
          </div>
        </div>
      )}
    </div>
  );
}

function Row(props: { label: string; values: number[]; first: number; higher?: boolean; format: (n: number) => string }) {
  const { label, values, first, higher = false, format } = props;
  return (
    <tr>
      <th>{label}</th>
      {values.map((v, i) => (
        <td key={i}>
          {format(v)}
          {i > 0 && <Delta now={v} first={first} higherIsBetter={higher} format={format} />}
        </td>
      ))}
    </tr>
  );
}
