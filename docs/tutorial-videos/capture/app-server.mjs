// Serves the patient app's web build on http://localhost:5300 and forwards everything the
// app asks of its server (API calls, exercise videos) to the local API on :5218, so the
// browser sees one origin (the API sends no CORS headers). For the tutorial captures only.
//
// Build the app first from the physiolink-app repo (its web build skips Firebase; this repo's
// Frontend/ throws on the web), with an empty BASE_URL so it calls this server and never production:
//     cd ..\physiolink-app
//     flutter build web --release --dart-define=BASE_URL= --output <this repo>\docs\tutorial-videos\out\app-web
// Started by .claude/launch.json ("tutorial-app").

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const WEB = path.resolve(HERE, '../out/app-web');
const PORT = 5300;
const API = { host: 'localhost', port: 5218 };
const TYPES = {
  '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.json': 'application/json',
  '.wasm': 'application/wasm', '.png': 'image/png', '.jpg': 'image/jpeg', '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon', '.ttf': 'font/ttf', '.otf': 'font/otf', '.woff2': 'font/woff2',
  '.css': 'text/css', '.bin': 'application/octet-stream', '.frag': 'application/octet-stream',
};

function forward(req, res) {
  const upstream = http.request(
    { ...API, method: req.method, path: req.url, headers: { ...req.headers, host: `${API.host}:${API.port}` } },
    (r) => { res.writeHead(r.statusCode, r.headers); r.pipe(res); });
  upstream.on('error', () => { res.writeHead(502); res.end('API not running on :5218'); });
  req.pipe(upstream);
}

http.createServer((req, res) => {
  const url = new URL(req.url, `http://localhost:${PORT}`);
  const rel = decodeURIComponent(url.pathname);
  if (rel.startsWith('/api/') || rel.startsWith('/videos/') || rel.startsWith('/uploads/')) return forward(req, res);

  let file = path.join(WEB, rel);
  if (!file.startsWith(WEB)) { res.writeHead(403); return res.end(); }
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) {
    // Anything else that is not a file of the build: an API path the list above missed
    // (forward it) or an app route (serve the app).
    if (path.extname(rel)) return forward(req, res);
    file = path.join(WEB, 'index.html');
  }
  res.writeHead(200, { 'content-type': TYPES[path.extname(file)] || 'application/octet-stream', 'cache-control': 'no-store' });
  fs.createReadStream(file).pipe(res);
}).listen(PORT, () => console.log(`Patient app on http://localhost:${PORT} (API forwarded to :${API.port})`));
