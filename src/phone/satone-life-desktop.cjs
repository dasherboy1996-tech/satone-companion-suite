'use strict';

const { createServer } = require('node:http');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');

function startLifeDesktop(life, port = 18978) {
  const files = new Map([
    ['/', ['satone-life-desktop.html', 'text/html; charset=utf-8']],
    ['/style.css', ['satone-life-desktop.css', 'text/css; charset=utf-8']],
    ['/app.js', ['satone-life-desktop.js', 'text/javascript; charset=utf-8']],
  ].map(([path, [file, mime]]) => [path, [mime, readFileSync(join(__dirname, file))]]));
  const server = createServer({ requestTimeout: 10000, headersTimeout: 5000 }, async (req, res) => {
    const host = '127.0.0.1:' + server.address().port;
    const origin = 'http://' + host;
    const json = (code, value) => {
      res.writeHead(code, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify(value));
    };
    res.setHeader('Cache-Control', 'no-store');
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Content-Security-Policy',
      "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'");
    res.setHeader('Referrer-Policy', 'no-referrer');
    if (req.socket.remoteAddress !== '127.0.0.1' || req.headers.host !== host ||
        ['cross-site', 'same-site'].includes(req.headers['sec-fetch-site']) ||
        (req.headers.origin && req.headers.origin !== origin)) return json(403, { ok: false });
    const file = req.method === 'GET' && files.get(req.url);
    if (file) {
      res.writeHead(200, { 'Content-Type': file[0] });
      return res.end(file[1]);
    }
    if (req.url !== '/api/plan') return json(404, { ok: false });
    try {
      if (req.method === 'GET') return json(200, await life.status());
      if (req.method !== 'POST' || req.headers.origin !== origin ||
          req.headers['content-type']?.split(';')[0] !== 'application/json') return json(403, { ok: false });
      let size = 0;
      const chunks = [];
      for await (const part of req) {
        size += part.length;
        if (size > 16 * 1024 * 1024) return json(413, { ok: false });
        chunks.push(part);
      }
      const result = await life.change(JSON.parse(Buffer.concat(chunks).toString('utf8')));
      return json(result.conflict ? 409 : 200, result);
    } catch (error) {
      return json(error instanceof TypeError || error instanceof SyntaxError ? 400 : 503, { ok: false });
    }
  });
  server.on('error', error => console.warn('Satone desktop life editor unavailable: ' + error.code));
  server.listen(port, '127.0.0.1');
  return server;
}

module.exports = { startLifeDesktop };
