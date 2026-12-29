// Client for the local API served by the Windows app (127.0.0.1 only).

declare global {
  interface Window {
    __ARGOS_TOKEN?: string;
  }
}

export type ConnectionStatus =
  | "connected"
  | "waitingForApproval"
  | "unreachable"
  | "invalidAddress"
  | "adbMissing"
  | "disconnected"
  | "failed";

export interface ConnectionResult {
  status: ConnectionStatus;
  serial: string | null;
  detail: string | null;
}

export interface Status {
  adbFound: boolean;
  adbPath: string | null;
  adbVersion: string | null;
  lastHost: string | null;
  connectedSerial: string | null;
  appVersion: string;
}

export interface DeviceInfo {
  serial: string;
  modelCode: string;
  modelName: string;
  manufacturer: string;
  systemVersion: string;
  androidVersion: string;
  ramTotalBytes: number | null;
  ramAvailableBytes: number | null;
  storageTotalBytes: number | null;
  storageAvailableBytes: number | null;
  argosTv: { packageName: string; versionName: string | null } | null;
}

export type CleanupGroup = "safe" | "check" | "keep";

export interface CleanupItem {
  id: string;
  group: CleanupGroup;
  name: string;
  description: string;
  packages: string[];
  disabled: boolean;
  partlyDisabled: boolean;
  ramBytes: number;
  selected: boolean;
  reactivated: boolean;
}

export type Animations = "1" | "0.5" | "0";

export interface TuningChoice {
  animations: Animations;
  limitAdTracking: boolean;
  noUsageData: boolean;
  quietNotifications: boolean;
}

export interface CleanupState {
  deviceId: string;
  hasBackups: boolean;
  items: CleanupItem[];
  tuning: TuningChoice;
}

export interface ArgosTvStatus {
  installed: string | null;
  latest: string | null;
  canInstall: boolean;
  installedIsNewer: boolean;
  error: string | null;
}

export interface UserApp {
  package: string;
  label: string;
  versionName: string | null;
  versionCode: number | null;
  sizeBytes: number | null;
}

export type ApkVerdict = "install" | "update" | "sameVersion" | "older" | "isLauncher" | "wrongProcessor" | "androidTooOld";

export interface ApkCheck {
  token: string;
  fileName: string;
  package: string;
  label: string;
  versionName: string | null;
  versionCode: number;
  installedVersionName: string | null;
  installedVersionCode: number | null;
  verdict: ApkVerdict;
  canInstall: boolean;
  message: string;
}

export interface BenchmarkResult {
  id: string;
  at: string;
  label: string;
  ramAvailableBytes: number;
  ramTotalBytes: number;
  processes: number;
  cpuBusyPercent: number;
  amazonRamBytes: number;
  homeScreen: string;
  homeScreenRamBytes: number;
  appStarts: { name: string; milliseconds: number | null }[];
  disabledApps: number;
  argosHomeActive: boolean;
  navigation?: { frames: number; jankyPercent: number; percentile90Ms: number } | null;
}

export interface BackupSummary {
  id: string;
  createdAt: string;
  description: string;
  packages: number;
}

export interface LauncherVersion {
  versionCode: number;
  versionName: string | null;
}

export interface LauncherStatus {
  bundled: LauncherVersion | null;
  installed: LauncherVersion | null;
  updateAvailable: boolean;
  homeButton: boolean;
  nowPlayingAccess: boolean;
}

export type LogKind ="info" | "ok" | "warning" | "error";

export interface JobSnapshot {
  id: string;
  title: string;
  state: "running" | "done" | "failed";
  progress: number;
  summary: string | null;
  lines: { at: string; text: string; kind: LogKind }[];
  next: number;
}

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    message: string,
  ) {
    super(message);
  }
}

async function call<T>(method: "GET" | "POST", path: string, body?: unknown): Promise<T> {
  const isFile = body instanceof Blob;
  let response: Response;
  try {
    response = await fetch(`/api${path}`, {
      method,
      headers: {
        "X-Argos-Token": window.__ARGOS_TOKEN ?? "",
        ...(body !== undefined ? { "Content-Type": isFile ? "application/octet-stream" : "application/json" } : {}),
      },
      body: body === undefined ? undefined : isFile ? body : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, "offline", "No se puede hablar con Argos Home. Cierra la app y vuelve a abrirla.");
  }

  if (response.status === 204) return undefined as T;
  const data = await response.json().catch(() => null);
  if (!response.ok) {
    throw new ApiError(response.status, data?.code ?? "error", data?.message ?? `Error ${response.status}`);
  }
  return data as T;
}

export const api = {
  status: () => call<Status>("GET", "/status"),
  scan: () => call<{ hosts: string[] }>("POST", "/scan"),
  connect: (host: string) => call<ConnectionResult>("POST", "/connect", { host }),
  check: () => call<ConnectionResult>("POST", "/connect/check"),
  disconnect: () => call<void>("POST", "/disconnect"),
  device: () => call<DeviceInfo>("GET", "/device"),
  cleanup: () => call<CleanupState>("GET", "/cleanup"),
  applyCleanup: (selected: string[], tuning: TuningChoice) => call<{ jobId: string }>("POST", "/cleanup/apply", { selected, tuning }),
  closeApps: () => call<{ jobId: string }>("POST", "/quick/close-apps"),
  clearCaches: () => call<{ jobId: string }>("POST", "/quick/clear-caches"),
  argosTv: () => call<ArgosTvStatus>("GET", "/argostv"),
  installArgosTv: () => call<{ jobId: string }>("POST", "/argostv/install"),
  apps: () => call<UserApp[]>("GET", "/apps"),
  uninstallApp: (pkg: string) => call<{ jobId: string }>("POST", `/apps/${encodeURIComponent(pkg)}/uninstall`),
  checkApk: (file: File) => call<ApkCheck>("POST", `/apps/apk?name=${encodeURIComponent(file.name)}`, file),
  installApk: (token: string) => call<{ jobId: string }>("POST", `/apps/apk/${encodeURIComponent(token)}/install`),
  benchmarks: () => call<BenchmarkResult[]>("GET", "/benchmarks"),
  runBenchmark: (label: string | null) => call<{ jobId: string }>("POST", "/benchmarks/run", { label }),
  backups: () => call<BackupSummary[]>("GET", "/backups"),
  restore: (id: string) => call<{ jobId: string }>("POST", `/backups/${encodeURIComponent(id)}/restore`),
  launcher: () => call<LauncherStatus>("GET", "/launcher"),
  installLauncher: () => call<{ jobId: string }>("POST", "/launcher/install"),
  setHomeButton: (enabled: boolean) => call<LauncherStatus>("POST", "/launcher/home-button", { enabled }),
  job: (id: string, from: number) => call<JobSnapshot>("GET", `/jobs/${encodeURIComponent(id)}?from=${from}`),
};
