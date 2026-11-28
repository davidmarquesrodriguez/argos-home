import { useCallback, useEffect, useMemo, useState } from "react";
import { api, ApiError, type BackupSummary, type CleanupItem, type CleanupState, type TuningChoice } from "./api";
import { Collapse } from "./Collapse";
import { JobModal } from "./JobModal";
import { formatMb } from "./format";
import { animationsLabel, PerformanceCard, PrivacyCard, SpeedCard } from "./Phase3";

interface Props {
  connected: boolean;
  onGoConnect: () => void;
}

type Block = "clean" | "speed" | "priv" | "backup" | "perf";

const BLOCKS: Block[] = ["clean", "speed", "priv", "backup", "perf"];

const GROUPS: { id: CleanupItem["group"]; title: string; note?: string }[] = [
  { id: "safe", title: "Seguro quitar" },
  { id: "check", title: "Revisa antes" },
  { id: "keep", title: "Se mantienen", note: "No se tocan" },
];

const OPEN_KEY = "argoshome.open";

function message(e: unknown) {
  return e instanceof ApiError ? e.message : String(e);
}

/** An item counts as "off" when Argos Home already turned off what it could. */
const isOff = (i: CleanupItem) => i.disabled || i.partlyDisabled;

function loadOpen(): Record<Block, boolean> {
  try {
    const saved = JSON.parse(localStorage.getItem(OPEN_KEY) ?? "null");
    if (saved && typeof saved === "object") return Object.fromEntries(BLOCKS.map((b) => [b, saved[b] !== false])) as Record<Block, boolean>;
  } catch {
    // Storage blocked or damaged: start with everything open.
  }
  return Object.fromEntries(BLOCKS.map((b) => [b, true])) as Record<Block, boolean>;
}

export function OptimizationPage({ connected, onGoConnect }: Props) {
  const [state, setState] = useState<CleanupState | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [backups, setBackups] = useState<BackupSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [reviewing, setReviewing] = useState(false);
  const [job, setJob] = useState<{ id: string; title: string } | null>(null);
  const [confirmUndo, setConfirmUndo] = useState<string | null>(null);
  const [open, setOpen] = useState<Record<Block, boolean>>(loadOpen);
  const [tuning, setTuning] = useState<TuningChoice | null>(null);
  // Bumped when a change finishes, so the blocks that read the Fire Stick on their own read it again.
  const [refresh, setRefresh] = useState(0);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [cleanup, list] = await Promise.all([api.cleanup(), api.backups()]);
      setState(cleanup);
      setSelected(new Set(cleanup.items.filter((i) => i.selected).map((i) => i.id)));
      setTuning(cleanup.tuning);
      setBackups(list);
    } catch (e) {
      setError(message(e));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (connected) void load();
  }, [connected, load]);

  const toggleBlock = (b: Block) =>
    setOpen((o) => {
      const next = { ...o, [b]: !o[b] };
      try {
        localStorage.setItem(OPEN_KEY, JSON.stringify(next));
      } catch {
        // Not saving which blocks are open is harmless.
      }
      return next;
    });

  const changes = useMemo(() => {
    const items = state?.items.filter((i) => i.group !== "keep") ?? [];
    const off = items.filter((i) => selected.has(i.id) && (!isOff(i) || i.reactivated));
    const on = items.filter((i) => !selected.has(i.id) && isOff(i));
    // Turned back on by an update and now unticked: nothing to run, but the warning goes away.
    const keep = items.filter((i) => !selected.has(i.id) && !isOff(i) && i.reactivated);
    const settings = state && tuning ? describeTuning(state.tuning, tuning) : [];
    return {
      off,
      on,
      keep,
      settings,
      count: off.length + on.length + keep.length + settings.length,
      ram: off.reduce((sum, i) => sum + i.ramBytes, 0),
    };
  }, [state, selected, tuning]);

  const reactivated = state?.items.filter((i) => i.reactivated) ?? [];

  const startJob = async (title: string, start: () => Promise<{ jobId: string }>) => {
    setError(null);
    try {
      const { jobId } = await start();
      setReviewing(false);
      setConfirmUndo(null);
      setJob({ id: jobId, title });
    } catch (e) {
      setError(message(e));
    }
  };

  const apply = (ids: string[]) => startJob("Aplicando cambios", () => api.applyCleanup(ids, tuning ?? state!.tuning));

  if (!connected) {
    return (
      <>
        <h2>Optimización</h2>
        <p className="lead">Quita lo que no usas y haz que el Fire Stick vaya más rápido. Todo se puede deshacer.</p>
        <div className="card">
          <h3>Conecta primero el Fire Stick</h3>
          <p className="sub">Esta sección necesita la conexión con la tele.</p>
          <button className="btn primary" onClick={onGoConnect}>Ir a Conexión</button>
        </div>
      </>
    );
  }

  return (
    <>
      <h2>Optimización</h2>
      <p className="lead">Quita lo que no usas y haz que el Fire Stick vaya más rápido. Todo se puede deshacer.</p>

      {error && (
        <div className="card error-card" role="alert">
          <h3>Algo ha fallado</h3>
          <p className="sub">{error}</p>
          <button className="btn" onClick={() => void load()}>Reintentar</button>
        </div>
      )}

      {!state && !error && (
        <div className="card">
          <p className="wait" style={{ margin: 0 }}>
            <span className="spin" aria-hidden="true" /> Leyendo las apps del Fire Stick…
          </p>
        </div>
      )}

      {reactivated.length > 0 && (
        <div className="card accent-card" role="status">
          <h3>Amazon ha vuelto a activar {reactivated.length === 1 ? "1 app" : `${reactivated.length} apps`}</h3>
          <p className="sub">
            Suele pasar tras una actualización de Fire OS: {reactivated.map((i) => i.name).join(", ")}.
          </p>
          <button className="btn primary" onClick={() => void apply([...selected])} disabled={!!job}>
            Volver a desactivarlas
          </button>
        </div>
      )}

      {state && (
        <div className="card">
          <Collapse
            id="clean"
            open={open.clean}
            onToggle={() => toggleBlock("clean")}
            title="Limpieza"
            sub={
              open.clean
                ? "Apps y servicios de Amazon que puedes quitar. Se desactivan, no se borran. Lo dudoso está sin marcar."
                : `${selected.size} marcada${selected.size === 1 ? "" : "s"} · ${changes.count} cambio${changes.count === 1 ? "" : "s"} sin aplicar`
            }
          />
          {open.clean && (
            <div id="b-clean">
              {GROUPS.map((g) => {
                const items = state.items.filter((i) => i.group === g.id);
                if (items.length === 0) return null;
                return (
                  <div key={g.id}>
                    <div className="group-title">
                      <span>{g.title}</span>
                      {g.note && <span>{g.note}</span>}
                    </div>
                    {items.map((item) => (
                      <PackageRow
                        key={item.id}
                        item={item}
                        checked={item.group === "keep" ? false : selected.has(item.id)}
                        onChange={(on) =>
                          setSelected((s) => {
                            const next = new Set(s);
                            if (on) next.add(item.id);
                            else next.delete(item.id);
                            return next;
                          })
                        }
                      />
                    ))}
                  </div>
                );
              })}
              <div className="gain">
                {changes.ram > 0 ? (
                  <>
                    <b>{formatMb(changes.ram)}</b> de RAM que usan ahora mismo las apps que vas a quitar
                  </>
                ) : (
                  <>Las apps marcadas no están usando RAM ahora mismo; aun así dejan de arrancar solas.</>
                )}
              </div>
            </div>
          )}
        </div>
      )}

      {state &&
        (reviewing && changes.count > 0 ? (
          <div className="card review">
            <h3>Revisa los cambios</h3>
            <p className="sub" style={{ margin: 0 }}>
              Antes de aplicarlos se guarda una copia en el PC para poder deshacerlos.
            </p>
            <ul>
              {changes.off.map((i) => (
                <li key={i.id}>Quitar <b>{i.name}</b></li>
              ))}
              {changes.on.map((i) => (
                <li key={i.id}>Volver a activar <b>{i.name}</b></li>
              ))}
              {changes.keep.map((i) => (
                <li key={i.id}>Dejar activada <b>{i.name}</b></li>
              ))}
              {changes.settings.map((s) => (
                <li key={s}>{s}</li>
              ))}
            </ul>
            <div className="row">
              <button className="btn primary" onClick={() => void apply([...selected])} disabled={!!job}>
                Crear copia y aplicar
              </button>
              <button className="btn" onClick={() => setReviewing(false)}>Volver</button>
            </div>
          </div>
        ) : (
          <div className="applybar">
            <span className="sum">
              {changes.count === 0 ? (
                "No hay cambios sin aplicar."
              ) : (
                <>
                  <b>{changes.count} cambio{changes.count === 1 ? "" : "s"}</b> preparado{changes.count === 1 ? "" : "s"}
                  {changes.off.length > 0 && <> · quitar {changes.off.length}</>}
                  {changes.on.length > 0 && <> · volver a activar {changes.on.length}</>}
                  {changes.keep.length > 0 && <> · dejar activada{changes.keep.length === 1 ? "" : "s"} {changes.keep.length}</>}
                  {changes.settings.length > 0 && <> · {changes.settings.length} ajuste{changes.settings.length === 1 ? "" : "s"}</>}
                </>
              )}
            </span>
            <button className="btn primary" disabled={changes.count === 0 || !!job} onClick={() => setReviewing(true)}>
              Aplicar cambios
            </button>
          </div>
        ))}

      {tuning && (
        <div className="grid2">
          <SpeedCard tuning={tuning} onChange={setTuning} open={open.speed} onToggle={() => toggleBlock("speed")} busy={!!job} startJob={startJob} />
          <PrivacyCard tuning={tuning} onChange={setTuning} open={open.priv} onToggle={() => toggleBlock("priv")} />
        </div>
      )}

      {backups && (
        <div className="card">
          <Collapse
            id="backup"
            open={open.backup}
            onToggle={() => toggleBlock("backup")}
            title="Copias de seguridad"
            sub={
              open.backup
                ? "Cada vez que aplicas cambios se guarda en el PC cómo estaba el Fire Stick."
                : backups.length === 0
                  ? "Todavía no hay copias"
                  : `${backups.length} copia${backups.length === 1 ? "" : "s"} · la última del ${formatWhen(backups[0].createdAt)}`
            }
          />
          {open.backup && (
            <div id="b-backup">
              {backups.length === 0 && (
                <p className="sub" style={{ margin: 0 }}>
                  Se crea la primera al aplicar cambios: guarda el estado original del Fire Stick.
                </p>
              )}
              {backups.map((b) => (
                <div className="backup" key={b.id}>
                  <div>
                    <div className="when">{formatWhen(b.createdAt)}</div>
                    <div className="what">{b.description}</div>
                  </div>
                  {confirmUndo === b.id ? (
                    <span className="row">
                      <span className="confirm">¿Volver a este punto?</span>
                      <button
                        className="btn primary"
                        disabled={!!job}
                        onClick={() => void startJob("Deshaciendo cambios", () => api.restore(b.id))}
                      >
                        Sí, deshacer
                      </button>
                      <button className="btn" onClick={() => setConfirmUndo(null)}>No</button>
                    </span>
                  ) : (
                    <button className="btn" onClick={() => setConfirmUndo(b.id)} disabled={!!job}>
                      Deshacer
                    </button>
                  )}
                </div>
              ))}
            </div>
          )}
        </div>
      )}

      {state && (
        <>
          <PerformanceCard open={open.perf} onToggle={() => toggleBlock("perf")} busy={!!job} startJob={startJob} refresh={refresh} />
        </>
      )}

      {state && (
        <div className="row">
          <button className="btn" onClick={() => void load()} disabled={loading || !!job}>
            {loading ? "Actualizando…" : "Volver a leer el Fire Stick"}
          </button>
        </div>
      )}

      {job && (
        <JobModal
          jobId={job.id}
          title={job.title}
          onClose={() => {
            setJob(null);
            setRefresh((r) => r + 1);
            void load();
          }}
        />
      )}
    </>
  );
}


function PackageRow({ item, checked, onChange }: { item: CleanupItem; checked: boolean; onChange: (on: boolean) => void }) {
  const locked = item.group === "keep";
  return (
    <label className={`pkg ${locked ? "locked" : ""}`}>
      <input
        type="checkbox"
        checked={locked ? true : checked}
        disabled={locked}
        onChange={(e) => onChange(e.target.checked)}
      />
      <span>
        <span className="n">
          {item.name}
          {!locked && item.disabled && !item.reactivated && <span className="pill ok">Quitada</span>}
          {!locked && item.partlyDisabled && !item.reactivated && <span className="pill">Quitada en parte</span>}
          {item.reactivated && <span className="pill warn">Reactivada</span>}
        </span>
        <span className="d">{item.description}</span>
      </span>
      <span className="mb" title="RAM que usa ahora mismo">{item.ramBytes > 0 ? formatMb(item.ramBytes) : ""}</span>
    </label>
  );
}

function formatWhen(iso: string) {
  return new Date(iso).toLocaleString("es-ES", { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit" });
}

/** The speed and privacy changes between what the Fire Stick has and what the page asks for. */
function describeTuning(from: TuningChoice, to: TuningChoice): string[] {
  const out: string[] = [];
  if (from.animations !== to.animations) out.push(`Animaciones ${animationsLabel(to.animations)}`);
  if (from.limitAdTracking !== to.limitAdTracking) out.push(to.limitAdTracking ? "Bloquear el seguimiento de anuncios" : "Permitir el seguimiento de anuncios");
  if (from.noUsageData !== to.noUsageData) out.push(to.noUsageData ? "Desactivar la recogida de datos de uso" : "Activar la recogida de datos de uso");
  if (from.quietNotifications !== to.quietNotifications) out.push(to.quietNotifications ? "Silenciar los avisos emergentes" : "Volver a mostrar los avisos emergentes");
  return out;
}
