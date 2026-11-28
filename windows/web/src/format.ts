const gb = new Intl.NumberFormat("es-ES", { maximumFractionDigits: 1, minimumFractionDigits: 1 });

/** 1181116006 → "1,1 GB" */
export function formatGb(bytes: number | null): string {
  if (bytes === null) return "?";
  return `${gb.format(bytes / 1024 ** 3)} GB`;
}

/** Share of the total that is free, 0-100, for the bars. */
export function freePercent(available: number | null, total: number | null): number {
  if (available === null || total === null || total <= 0) return 0;
  return Math.max(0, Math.min(100, Math.round((available / total) * 100)));
}

const mb = new Intl.NumberFormat("es-ES", { maximumFractionDigits: 0 });

/** 27 942 912 → "27 MB" */
export function formatMb(bytes: number): string {
  return `${mb.format(bytes / 1024 ** 2)} MB`;
}
