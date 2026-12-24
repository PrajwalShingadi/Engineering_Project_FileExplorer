// Draws the app icon: src/App/App.ico (all Windows sizes) and docs/images/logo.png.
//   node tools/icon.mjs            needs Playwright with Chromium, only on the machine that draws it
//   node tools/icon.mjs sheet.png  also saves every size on dark and light, to judge it by eye
// One drawing does not fit all sizes: 48 and up share one, 24 to 40 have a bolder map, 16 and 20 only the folder.
import { createRequire } from 'module';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';
const { chromium } = createRequire(import.meta.url)('playwright');
const repo = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');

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
const fade = (id, from, to) => `<linearGradient id="${id}" x1="0" y1="0" x2="0.2" y2="1"><stop offset="0" stop-color="${from}"/><stop offset="1" stop-color="${to}"/></linearGradient>`;
const colours = `<defs>${fade('back', '#F0480F', '#C9340A')}${fade('front', '#FF8447', '#FF5517')}</defs>`;
const bar = (x, y, w, h) => `<rect x="${x}" y="${y}" width="${w}" height="${h}" fill="#fff"/>`;
const node = (x, y, w, h, r) => `<path d="${box(x, y, w, h, r)}" fill="#fff"/>`;

/** The folder: the back with its tab, a sheet of paper, the front. All numbers are places on the icon's own grid. */
const folder = (left, right, tab, top, sheet, front, bottom, r) => {
  const middle = left + Math.round((right - left) * 0.37), inset = Math.round((right - left) * 0.1);
  return colours
    + `<path d="${soft([[left, tab, r * 0.8], [middle, tab, r * 0.55], [middle + (top - tab) * 0.9, top, r * 0.5], [right, top, r * 0.85], [right, bottom, r], [left, bottom, r]])}" fill="url(#back)"/>`
    + `<path d="${box(left + inset, sheet, right - left - 2 * inset, bottom - sheet - r, r * 0.4)}" fill="#fff"/>`
    + `<path d="${box(left, front, right - left, bottom - front, r)}" fill="url(#front)"/>`;
};

const big = () => folder(12, 244, 18, 48, 66, 100, 238, 34)
  + `<path d="M56 85H142" stroke="#C6C6CE" stroke-width="8" stroke-linecap="round"/>`
  + `<path d="M88 169H110C134 169 124 142 150 142H162M110 169C134 169 124 196 150 196H162" fill="none" stroke="#fff" stroke-width="11"/>`
  + node(52, 150, 42, 38, 13) + node(152, 126, 54, 32, 12) + node(152, 180, 54, 32, 12);

// The small ones are placed pixel by pixel, so that every straight edge is sharp.
const small = {
  16: () => folder(1, 15, 1, 3, 5, 7, 15, 2.2),
  20: () => folder(1, 19, 2, 4, 6, 9, 19, 2.8),
  24: () => folder(1, 23, 2, 5, 7, 10, 22, 3.3)
    + bar(8, 15, 4, 2) + bar(11, 13, 1, 6) + bar(11, 13, 4, 1) + bar(11, 18, 4, 1)
    + node(5, 14, 4, 4, 0.8) + node(14, 12, 5, 3, 0.7) + node(14, 17, 5, 3, 0.7),
  32: () => folder(1, 31, 2, 6, 8, 12, 30, 4.4)
    + bar(11, 20, 5, 2) + bar(15, 16, 2, 10) + bar(16, 16, 4, 2) + bar(16, 24, 4, 2)
    + node(6, 18, 6, 6, 1.6) + node(19, 15, 7, 4, 1.3) + node(19, 23, 7, 4, 1.3),
  40: () => folder(2, 38, 3, 8, 10, 15, 37, 5.4)
    + bar(14, 25, 6, 2) + bar(19, 20, 2, 12) + bar(20, 20, 5, 2) + bar(20, 30, 5, 2)
    + node(8, 22, 7, 8, 2) + node(24, 19, 9, 4, 1.4) + node(24, 29, 9, 4, 1.4)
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
  await page.setViewportSize({ width: 902, height: 1160 });
  await page.setContent(`<body style="margin:0">${side('#1c1c1e')}${side('#f3f3f3')}</body>`);
  await page.screenshot({ path: process.argv[2] });
}
await browser.close();
