// Draws the panel's logo mark (an SVG) as a transparent PNG the video builder can import:
//     node docs/tutorial-videos/capture/logo-png.mjs  ->  docs/tutorial-videos/out/logo.png
import { createRequire } from 'node:module';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const here = path.dirname(fileURLToPath(import.meta.url));
const require = createRequire(import.meta.url);
const { chromium } = require('playwright-core');

const svg = readFileSync(path.join(here, '../../../Backend/PhysioLink.AdminPanel/wwwroot/images/physiolink_logo.svg'), 'utf8');
const SIZE = 600;
const browser = await chromium.launch({ channel: 'msedge', headless: true });
const page = await browser.newPage({ viewport: { width: SIZE, height: SIZE } });
await page.setContent(`<html><body style="margin:0;background:transparent">
  <img src="data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}" width="${SIZE}" height="${SIZE}"></body></html>`);
await page.locator('img').screenshot({ path: path.join(here, '../out/logo.png'), omitBackground: true });
await browser.close();
console.log('logo.png written');
