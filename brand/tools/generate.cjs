// Generates the Argos Home icon and logo in the same style as ARGOS TV:
// rounded cyan gradient square with a big white "a" (Nunito Black) under a roof with a chimney.
// Usage: node generate.cjs   (writes into ../)
// Needs opentype.js and sharp; it borrows them from the ARGOS TV web project (ARGOS_TV env var to override).
const path = require("path");
const fs = require("fs");

const argosTv = process.env.ARGOS_TV || "C:/Proyectos/argos-tv";
const modules = path.join(argosTv, "server/update-proxy/node_modules");
const opentype = require(path.join(modules, "opentype.js"));
const sharp = require(path.join(modules, "sharp"));

const out = path.resolve(__dirname, "..");
const font = opentype.loadSync(path.join(argosTv, "assets/fonts/Nunito-900.ttf"));
const fontWord = opentype.loadSync(path.join(argosTv, "assets/fonts/Nunito-800.ttf"));

// Colours sampled from the ARGOS TV icon and logo.
const GRAD_FROM = "#0AABE3";
const GRAD_TO = "#3ADAFD";
const WORD_LIGHT = "#F2F4F5";

const SIZE = 1024;
const RADIUS = 225;

const xHeight = font.tables.os2.sxHeight / font.unitsPerEm; // share of the em
const bbox = (p) => p.getBoundingBox();
const round = (n) => Math.round(n * 10) / 10;
const d = (p) => p.toPathData(1);

function iconSvg() {
  // The big "a" (Nunito Black, like ARGOS TV) under a roof with a chimney: "a" for Argos, the roof for home.
  const X_HEIGHT = 370;  // px of the "a" without ascender
  const STROKE = 78;     // roof thickness
  const ROOF_WIDTH = 1.42; // roof span relative to the width of the "a"
  const RISE = 0.36;     // roof height relative to its span
  const GAP = 40;        // between the eaves and the top of the "a"

  const aSize = X_HEIGHT / xHeight;
  const a0 = bbox(font.getPath("a", 0, 0, aSize));
  const aw = a0.x2 - a0.x1;
  const ah = a0.y2 - a0.y1;
  const roofHalf = (aw * ROOF_WIDTH) / 2 + STROKE / 2;
  const rise = roofHalf * 2 * RISE;
  // Centre roof and letter as one group, a touch low like the ARGOS TV icon.
  const groupH = STROKE + rise + GAP + ah;
  const apexY = (SIZE - groupH) / 2 + 10 + STROKE / 2;
  const eaveY = apexY + rise;
  const aBottom = eaveY + STROKE / 2 + GAP + ah;
  const a = font.getPath("a", SIZE / 2 - (a0.x1 + a0.x2) / 2, aBottom - a0.y2, aSize);

  const cx = SIZE / 2;
  const left = cx - roofHalf + STROKE / 2;
  const right = cx + roofHalf - STROKE / 2;
  // Chimney on the right slope, a bit past half way down.
  const t = 0.55;
  const chX = cx + (right - cx) * t;
  const chY = apexY + (eaveY - apexY) * t;
  const chW = STROKE * 0.95;
  const chH = rise * 0.62;

  return `<svg xmlns="http://www.w3.org/2000/svg" width="${SIZE}" height="${SIZE}" viewBox="0 0 ${SIZE} ${SIZE}">
  <defs>
    <linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0" stop-color="${GRAD_FROM}"/>
      <stop offset="1" stop-color="${GRAD_TO}"/>
    </linearGradient>
  </defs>
  <rect width="${SIZE}" height="${SIZE}" rx="${RADIUS}" fill="url(#g)"/>
  <rect fill="#fff" x="${round(chX - chW / 2)}" y="${round(chY - chH)}" width="${round(chW)}" height="${round(chH)}" rx="${round(chW * 0.22)}"/>
  <path fill="none" stroke="#fff" stroke-width="${STROKE}" stroke-linecap="round" stroke-linejoin="round" d="M${round(left)} ${round(eaveY)} L${cx} ${round(apexY)} L${round(right)} ${round(eaveY)}"/>
  <path fill="#fff" d="${d(a)}"/>
</svg>
`;
}

/** The foreground alone on a transparent square, for Android adaptive icons and the TV banner. */
function foregroundSvg() {
  return iconSvg()
    .replace(/<rect width[^>]*\/>\n/, "");
}

function logoSvg(light) {
  // "argos home": "argos" plain, "home" in the cyan gradient, like "argos tv".
  const size = 150;
  const argos = fontWord.getPath("argos", 0, 0, size);
  const ab = bbox(argos);
  const space = fontWord.getAdvanceWidth(" ", size) * 0.9;
  const home = fontWord.getPath("home", ab.x2 + space, 0, size);
  const hb = bbox(home);

  const pad = 6;
  const minX = Math.min(ab.x1, hb.x1) - pad;
  const minY = Math.min(ab.y1, hb.y1) - pad;
  const w = Math.max(ab.x2, hb.x2) + pad - minX;
  const h = Math.max(ab.y2, hb.y2) + pad - minY;
  const word = light ? WORD_LIGHT : "#15171C";

  return `<svg xmlns="http://www.w3.org/2000/svg" width="${round(w)}" height="${round(h)}" viewBox="${round(minX)} ${round(minY)} ${round(w)} ${round(h)}">
  <defs>
    <linearGradient id="g" gradientUnits="userSpaceOnUse" x1="${round(hb.x1)}" y1="0" x2="${round(hb.x2)}" y2="0">
      <stop offset="0" stop-color="${GRAD_FROM}"/>
      <stop offset="1" stop-color="${GRAD_TO}"/>
    </linearGradient>
  </defs>
  <path fill="${word}" d="${d(argos)}"/>
  <path fill="url(#g)" d="${d(home)}"/>
</svg>
`;
}

/** Fire TV banner, 16:9: the icon on the left and the wordmark next to it, on the launcher's dark background. */
function bannerSvg(icon) {
  // Both SVGs name their gradient "g"; rename the logo's so each keeps its own colours.
  const logo = logoSvg(true).replace('id="g"', 'id="gl"').replace(/url\(#g\)/g, "url(#gl)");
  const [, lw, lh] = logo.match(/width="([\d.]+)" height="([\d.]+)"/).map(Number);
  const iconSize = 84;
  const logoW = 168;
  const logoH = (logoW * lh) / lw;
  const nest = (svg, x, y, w, h) => svg.replace("<svg ", `<svg x="${x}" y="${y}" width="${w}" height="${h}" `).replace(/ width="[\d.]+" height="[\d.]+" viewBox/, " viewBox");
  return `<svg xmlns="http://www.w3.org/2000/svg" width="320" height="180" viewBox="0 0 320 180">
  <rect width="320" height="180" fill="#111216"/>
  ${nest(icon, 22, 48, iconSize, iconSize)}
  ${nest(logo, 124, round(90 - logoH / 2), logoW, round(logoH))}
</svg>`;
}

/** Windows .ico with PNG entries (supported since Vista). */
function ico(pngs) {
  const header = Buffer.alloc(6);
  header.writeUInt16LE(0, 0);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(pngs.length, 4);
  const entries = [];
  let offset = 6 + 16 * pngs.length;
  for (const { size, data } of pngs) {
    const e = Buffer.alloc(16);
    e.writeUInt8(size >= 256 ? 0 : size, 0);
    e.writeUInt8(size >= 256 ? 0 : size, 1);
    e.writeUInt8(0, 2);
    e.writeUInt8(0, 3);
    e.writeUInt16LE(1, 4);
    e.writeUInt16LE(32, 6);
    e.writeUInt32LE(data.length, 8);
    e.writeUInt32LE(offset, 12);
    offset += data.length;
    entries.push(e);
  }
  return Buffer.concat([header, ...entries, ...pngs.map((p) => p.data)]);
}

(async () => {
  const icon = iconSvg();
  fs.writeFileSync(path.join(out, "icon.svg"), icon);
  fs.writeFileSync(path.join(out, "icon-foreground.svg"), foregroundSvg());
  fs.writeFileSync(path.join(out, "logo.svg"), logoSvg(true));
  fs.writeFileSync(path.join(out, "logo-dark-text.svg"), logoSvg(false));

  const png = (svg, size) => sharp(Buffer.from(svg), { density: 72 * (size / SIZE) * 4 }).resize(size, size).png().toBuffer();
  fs.mkdirSync(path.join(out, "png"), { recursive: true });
  for (const size of [32, 48, 64, 128, 180, 192, 256, 512, 1024]) {
    fs.writeFileSync(path.join(out, "png", `icon-${size}.png`), await png(icon, size));
  }
  await sharp(Buffer.from(logoSvg(true)), { density: 288 }).png().toFile(path.join(out, "png", "logo.png"));

  const icoSizes = [16, 24, 32, 48, 64, 128, 256];
  const icoPngs = [];
  for (const size of icoSizes) icoPngs.push({ size, data: await png(icon, size) });
  fs.writeFileSync(path.join(out, "app.ico"), ico(icoPngs));

  // Android launcher: legacy icons per density, and the 320x180 banner Fire TV shows in its app rows.
  const res = path.join(__dirname, "..", "..", "android", "app", "src", "main", "res");
  const densities = { mdpi: 48, hdpi: 72, xhdpi: 96, xxhdpi: 144, xxxhdpi: 192 };
  for (const [dpi, size] of Object.entries(densities)) {
    fs.mkdirSync(path.join(res, `mipmap-${dpi}`), { recursive: true });
    fs.writeFileSync(path.join(res, `mipmap-${dpi}`, "ic_launcher.png"), await png(icon, size));
  }
  fs.mkdirSync(path.join(res, "drawable-xhdpi"), { recursive: true });
  await sharp(Buffer.from(bannerSvg(icon)), { density: 288 }).resize(320, 180).png().toFile(path.join(res, "drawable-xhdpi", "banner.png"));

  // The Windows app shows the icon in its sidebar and as favicon.
  fs.writeFileSync(path.join(__dirname, "..", "..", "windows", "web", "public", "icon.svg"), icon);

  console.log("xHeight", xHeight.toFixed(3), "→ escrito en", out, "y", res);
})();
