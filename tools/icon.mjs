// Draws the app icon: src/App/App.ico (all Windows sizes) and docs/images/logo.png.
//   node tools/icon.mjs            needs Playwright with Chromium, only on the machine that draws it
//   node tools/icon.mjs sheet.png  also saves every size on dark and light, to judge it by eye
// One drawing does not fit all sizes: 48 and up share one, 32 and 40 have a bolder map, 24 and below only the folder.
import { createRequire } from 'module';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';
const { chromium } = createRequire(import.meta.url)('playwright');
const repo = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');

const Ink = '#18181B', Orange = '#FF5B1F', White = '#FAFAFA', Rim = '#46464E';

/** A closed shape with soft corners, like Squircle.cs: the curve starts early and has no visible join. Points are [x, y, radius]. */
function soft(points) {
  const n = points.length, f = v => v.toFixed(3);
  return points.map(([x, y, r], i) => {
    const [ax, ay] = points[(i + n - 1) % n], [bx, by] = points[(i + 1) % n];
    const la = Math.hypot(ax - x, ay - y), lb = Math.hypot(bx - x, by - y);
    const a = Math.min(r * 1.45, la / 2), b = Math.min(r * 1.45, lb / 2), k = 0.26;
    const on = (px, py, l, d) => `${f(x + (px - x) / l * d)} ${f(y + (py - y) / l * d)}`;
    return `${i ? 'L' : 'M'}${on(ax, ay, la, a)}C${on(ax, ay, la, a * k)} ${on(bx, by, lb, b * k)} ${on(bx, by, lb, b)}`;
  }).join('') + 'Z';
}
const box = (x, y, w, h, r) => soft([[x, y, r], [x + w, y, r], [x + w, y + h, r], [x, y + h, r]]);
const fill = (d, colour) => `<path d="${d}" fill="${colour}"/>`;

/** The tile is one flat colour with an even, thin edge, so that it does not vanish on a dark taskbar. No bevel, no shine. */
const tile = (size, edge) => fill(box(0, 0, size, size, size * 0.27), Rim) + fill(box(edge, edge, size - 2 * edge, size - 2 * edge, size * 0.27 - edge * 0.8), Ink);

const big = () => tile(256, 3)
  + fill(soft([[38, 60, 20], [103, 60, 15], [124, 83, 13], [218, 83, 20], [218, 160, 8], [38, 160, 8]]), Orange)
  + fill(box(38, 104, 180, 94, 21), White)
  + `<path d="M88 151H108C130 151 122 129 146 129H156M108 151C130 151 122 173 146 173H156" fill="none" stroke="${Ink}" stroke-width="9"/>`
  + fill(box(58, 136, 36, 30, 10), Ink) + fill(box(150, 116, 50, 26, 10), Ink) + fill(box(150, 160, 50, 26, 10), Orange);

// The small ones are drawn pixel by pixel on their own grid, so that every straight edge is sharp.
const folder = (left, right, tab, top, front, bottom, r) => {
  const step = top - tab, middle = left + Math.round((right - left) * 0.36);
  return fill(soft([[left, tab, r], [middle, tab, r * 0.7], [middle + step, top, r * 0.6], [right, top, r], [right, front + r * 2, 0.5], [left, front + r * 2, 0.5]]), Orange)
    + fill(box(left, front, right - left, bottom - front, r * 1.1), White);
};
const bar = (x, y, w, h) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" fill="${Ink}"/>`;
const small = {
  16: () => tile(16, 0.35) + folder(2, 14, 3, 5, 7, 13, 1.3),
  20: () => tile(20, 0.4) + folder(3, 17, 4, 6, 8, 16, 1.6),
  24: () => tile(24, 0.45) + folder(3, 21, 5, 7, 10, 19, 1.9),
  32: () => tile(32, 0.5) + folder(4, 28, 7, 10, 12, 24, 2.6)
    + bar(10, 17, 4, 2) + bar(13, 15, 2, 6) + bar(14, 15, 4, 1) + bar(14, 20, 4, 1)
    + fill(box(7, 16, 4, 4, 1), Ink) + fill(box(17, 14, 8, 3, 1), Ink) + fill(box(17, 19, 8, 3, 1), Orange),
  40: () => tile(40, 0.6) + folder(5, 35, 9, 12, 15, 31, 3.2)
    + bar(13, 22, 5, 2) + bar(17, 18, 2, 10) + bar(18, 18, 4, 2) + bar(18, 26, 4, 2)
    + fill(box(9, 20, 6, 6, 1.5), Ink) + fill(box(21, 17, 11, 4, 1.4), Ink) + fill(box(21, 25, 11, 4, 1.4), Orange)
};

const drawing = size => size in small ? [size, small[size]()] : [256, big()];
const svg = size => { const [grid, art] = drawing(size); return `<svg xmlns="http://www.w3.org/2000/svg" width="${size}" height="${size}" viewBox="0 0 ${grid} ${grid}" style="display:block">${art}</svg>`; };

const sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
const browser = await chromium.launch();
const page = await browser.newPage({ deviceScaleFactor: 1 });
async function png(size) {
  await page.setViewportSize({ width: size, height: size });
  await page.setContent(`<body style="margin:0">${svg(size)}</body>`);
  return page.screenshot({ omitBackground: true, clip: { x: 0, y: 0, width: size, height: size } });
}

/** The old format for the small sizes (32-bit picture and an empty mask), because some Windows parts do not read PNG in them. */
async function bitmap(size) {
  const data = await page.evaluate(async ([src, s]) => {
    const image = new Image(); image.src = src; await image.decode();
    const canvas = new OffscreenCanvas(s, s), g = canvas.getContext('2d'); g.drawImage(image, 0, 0);
    return Array.from(g.getImageData(0, 0, s, s).data);
  }, ['data:image/png;base64,' + (await png(size)).toString('base64'), size]);
  const maskRow = Math.ceil(size / 32) * 4, out = Buffer.alloc(40 + size * size * 4 + maskRow * size);
  out.writeUInt32LE(40, 0); out.writeInt32LE(size, 4); out.writeInt32LE(size * 2, 8); out.writeUInt16LE(1, 12); out.writeUInt16LE(32, 14);
  out.writeUInt32LE(size * size * 4, 20);
  for (let y = 0; y < size; y++) for (let x = 0; x < size; x++) {
    const from = ((size - 1 - y) * size + x) * 4, to = 40 + (y * size + x) * 4;
    out[to] = data[from + 2]; out[to + 1] = data[from + 1]; out[to + 2] = data[from]; out[to + 3] = data[from + 3];
    if (data[from + 3] === 0) out[40 + size * size * 4 + y * maskRow + (x >> 3)] |= 0x80 >> (x & 7);
  }
  return out;
}

const pictures = [];
for (const size of sizes) pictures.push(size < 96 ? await bitmap(size) : await png(size));
const head = Buffer.alloc(6 + 16 * sizes.length);
head.writeUInt16LE(1, 2); head.writeUInt16LE(sizes.length, 4);
let offset = head.length;
sizes.forEach((size, i) => {
  const at = 6 + 16 * i;
  head[at] = head[at + 1] = size % 256; head.writeUInt16LE(1, at + 4); head.writeUInt16LE(32, at + 6);
  head.writeUInt32LE(pictures[i].length, at + 8); head.writeUInt32LE(offset, at + 12);
  offset += pictures[i].length;
});
fs.writeFileSync(path.join(repo, 'src/App/App.ico'), Buffer.concat([head, ...pictures]));
fs.writeFileSync(path.join(repo, 'docs/images/logo.png'), await png(256));

if (process.argv[2]) {
  // Every size as Windows shows it, and the small ones enlarged pixel by pixel.
  const shots = {};
  for (const size of sizes) shots[size] = 'data:image/png;base64,' + (await png(size)).toString('base64');
  const img = (size, show = size) => `<img src="${shots[size]}" width="${show}" height="${show}" style="image-rendering:pixelated">`;
  const side = bg => `<div style="background:${bg};padding:26px;width:850px"><div style="display:flex;align-items:center;gap:22px;flex-wrap:wrap">${[...sizes].reverse().map(s => img(s)).join('')}</div>`
    + `<div style="display:flex;align-items:flex-end;gap:22px;margin-top:26px">${img(16, 128)}${img(20, 140)}${img(24, 144)}${img(32, 160)}${img(40, 200)}</div></div>`;
  await page.setViewportSize({ width: 902, height: 1240 });
  await page.setContent(`<body style="margin:0">${side('#1c1c1e')}${side('#f3f3f3')}</body>`);
  await page.screenshot({ path: process.argv[2] });
}
await browser.close();
