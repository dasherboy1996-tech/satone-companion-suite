'use strict';

const http = require('node:http');
const { createHash, createHmac, randomBytes, timingSafeEqual } = require('node:crypto');
const { mkdirSync, readFileSync, writeFileSync } = require('node:fs');
const { lstat, readFile, readdir } = require('node:fs/promises');
const { createRequire } = require('node:module');
const { extname, join, resolve } = require('node:path');
const { gzipSync } = require('node:zlib');
const { createDirectChat } = require('./direct-chat.cjs');
const { createSatoneChat, serveSatoneAudio } = require('./satone-phone.cjs');
const { createXingxi } = require('./satone-xingxi.cjs');
const { createCompanion } = require('./satone-companion.cjs');
const { createLife } = require('./satone-life.cjs');
const { startLifeDesktop } = require('./satone-life-desktop.cjs');

const CORE_CHAT = '/ws/providers/world%3Adesktop-pet/panels/chat?language=zh';
const PRIMARY_MEMBER = { id: 'primary', label: '主桌宠', names: ['主桌宠'] };
const GROUP_MEMBERS = new Map([
  { id: 'xiaobai', label: '桌宠甲', names: ['桌宠甲'], ports: [17888, 17889] },
  { id: 'wenzhao', label: '桌宠乙', names: ['桌宠乙'], ports: [17988, 17989] },
  { id: 'jimi', label: '桌宠丙', names: ['桌宠丙'], ports: [17848, 17849] },
].map(member => [member.id, member]));
const AVATAR_MEMBERS = new Map([[PRIMARY_MEMBER.id, PRIMARY_MEMBER], ...GROUP_MEMBERS]);
const SATONE_PAGE = '/private/satone';
const SATONE_CHAT = '/chat/private/satone';
const AVATAR_MIMES = new Map([
  ['.png', 'image/png'], ['.jpg', 'image/jpeg'], ['.jpeg', 'image/jpeg'], ['.webp', 'image/webp'],
]);
const SESSION = '__Host-coop-phone';
const TOKEN = /^[A-Za-z0-9_-]{32}$/;
const MONTH = 30 * 24 * 60 * 60;
const MAX_TEXT = 4000;
const MAX_IMAGES = 4;
const IMAGE_BYTES = 1024 * 1024;
const IMAGE_MIMES = new Set(['image/jpeg', 'image/png', 'image/webp', 'image/gif']);
const AVAILABLE_FRAMES = new Set([
  'init', 'older', 'item', 'sent', 'rejected', 'settled', 'withdrawn', 'ask', 'paused', 'phase', 'bot', 'draft',
]);

function checkOrigin(value) {
  const url = new URL(value);
  if (url.protocol !== 'https:' || url.username || url.password ||
      url.pathname !== '/' || url.search || url.hash || !url.hostname.endsWith('.ts.net')) {
    throw new Error('请填写 Tailscale Serve 给出的 .ts.net HTTPS 地址。');
  }
  return url;
}

function tokenIn(folder) {
  mkdirSync(folder, { recursive: true });
  const file = join(folder, 'pairing-token.txt');
  try {
    writeFileSync(file, randomBytes(24).toString('base64url') + '\n', { mode: 0o600, flag: 'wx' });
  } catch (error) {
    if (error.code !== 'EEXIST') throw error;
  }
  const token = readFileSync(file, 'utf8').trim();
  if (!TOKEN.test(token)) throw new Error('本机配对令牌文件损坏，请移走该文件后重新启动。');
  return token;
}

function secureEqual(left, right) {
  return typeof left === 'string' && left.length === right.length &&
    /^[A-Za-z0-9_-]+$/.test(left) && timingSafeEqual(Buffer.from(left), Buffer.from(right));
}

function sessionAuth(token) {
  function signature(timestamp) {
    return createHmac('sha256', token).update('coop-phone-session:' + timestamp).digest('base64url');
  }
  return {
    issue() {
      const expiry = Math.floor(Date.now() / 1000) + MONTH;
      return SESSION + '=' + expiry + '.' + signature(expiry) +
        '; Path=/; Secure; HttpOnly; SameSite=Strict; Max-Age=' + MONTH;
    },
    valid(req) {
      const cookie = req.headers.cookie?.split(/;\s*/).find(part => part.startsWith(SESSION + '='));
      if (!cookie) return false;
      const [expiry, signed, extra] = cookie.slice(SESSION.length + 1).split('.');
      return !extra && /^\d{10}$/.test(expiry) && Number(expiry) > Date.now() / 1000 &&
        secureEqual(signed, signature(expiry));
    },
    accepts(value) {
      return secureEqual(value, token);
    },
  };
}

async function readJson(req, max = 1024) {
  const chunks = [];
  let length = 0;
  for await (const chunk of req) {
    length += chunk.length;
    if (length > max) throw new Error('Body too large');
    chunks.push(chunk);
  }
  return JSON.parse(Buffer.concat(chunks).toString('utf8'));
}

function json(res, status, body) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8' });
  res.end(JSON.stringify(body));
}

async function findAvatar(root, member) {
  const folder = join(root, member.label);
  try {
    if (!(await lstat(folder)).isDirectory()) return;
    const entries = await readdir(folder, { withFileTypes: true });
    const images = entries.filter(entry => entry.isFile() && AVATAR_MIMES.has(extname(entry.name).toLowerCase()));
    images.sort((a, b) => a.name.localeCompare(b.name, 'zh-CN'));
    for (const { name } of images) {
      const path = join(folder, name);
      const stat = await lstat(path).catch(() => null);
      if (!stat?.isFile() || !stat.size || stat.size > 4 * IMAGE_BYTES) continue;
      const version = createHash('sha256').update(name + ':' + stat.mtimeMs + ':' + stat.size)
        .digest('hex').slice(0, 16);
      return { path, mime: AVATAR_MIMES.get(extname(name).toLowerCase()), version };
    }
  } catch { /* the chat can run without an avatar folder */ }
}

function versionAssets(source, members) {
  const assets = new Map(source);
  const [htmlType, html] = source.get('/');
  let document = String(html);
  const scripts = ['/voice.js', '/group-chat.js', '/app.js', '/moments.js'];
  const files = new Map(source);
  if (scripts.every(path => files.has(path) && document.includes('<script src="' + path + '" defer></script>'))) {
    const bundled = Buffer.from(scripts.map(path => files.get(path)[1].toString('utf8')).join('\n;\n'));
    document = document.replace('<script src="/voice.js" defer></script>', '<script src="/chat-start.js" defer></script>');
    for (const path of scripts.slice(1)) document = document.replace('<script src="' + path + '" defer></script>', '');
    files.set('/chat-start.js', ['text/javascript; charset=utf-8', bundled]);
  }
  for (const [path, [mime, bytes]] of files) {
    if (path === '/') continue;
    const hash = createHash('sha256').update(bytes).digest('hex').slice(0, 16);
    const url = path + '?v=' + hash;
    document = document.replaceAll('"' + path + '"', '"' + url + '"');
    assets.set(url, [mime, bytes, gzipSync(bytes), true]);
  }
  const page = Buffer.from(document);
  assets.set('/', [htmlType, page, gzipSync(page), false]);
  const session = Buffer.from(JSON.stringify({ ok: true, members })).toString('base64');
  const paired = Buffer.from(document.replace('<title>', '<meta name="coopanion-paired" content="' + session + '">\n<title>'));
  assets.pairedPage = [htmlType, paired, gzipSync(paired), false];
  return assets;
}

function requestHandler({ publicUrl, webPort, auth, assets, images, moments, voice, satone, xingxi, companion, avatarRoot }) {
  const group = publicUrl.port === '8443' ?
    { members: [...GROUP_MEMBERS].map(([id, member]) => ({ id, name: member.label })) } : {};
  const avatarsEnabled = avatarRoot && group.members;
  async function pairedSession() {
    if (!avatarsEnabled) return { ok: true, ...group };
    const avatars = await Promise.all([...AVATAR_MEMBERS].map(async ([id, member]) => {
      const image = await findAvatar(avatarRoot, member);
      return image ? [id, '/avatar/' + id + '?v=' + image.version] : null;
    }));
    return { ok: true, ...group, avatars: Object.fromEntries(avatars.filter(Boolean)) };
  }
  return async (req, res) => {
    res.setHeader('Cache-Control', 'no-store');
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Referrer-Policy', 'no-referrer');
    res.setHeader('Content-Security-Policy',
      "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self' " +
      "wss://" + publicUrl.host + "; base-uri 'none'; frame-ancestors 'none'; form-action 'self'");
    const host = req.headers.host;
    if (host !== publicUrl.host && host !== '127.0.0.1:' + webPort) {
      return json(res, 421, { ok: false, error: '请使用配置的访问地址。' });
    }
    const privatePage = group.members && (req.url === SATONE_PAGE ||
      (req.url.startsWith('/private/') && AVATAR_MEMBERS.has(req.url.slice(9))));
    const path = privatePage ? '/' : req.url;
    const asset = req.method === 'GET' && (path === '/' && assets.pairedPage && auth.valid(req)
      ? assets.pairedPage : assets.get(path));
    if (asset) {
      const acceptsGzip = asset[2] && (req.headers['accept-encoding'] ?? '').split(',').some(value =>
        /^\s*gzip(?:\s*;\s*q=(?!0(?:\.0*)?\s*$)[01](?:\.\d+)?)?\s*$/i.test(value));
      const headers = { 'Content-Type': asset[0] };
      if (asset[2]) headers.Vary = 'Accept-Encoding';
      if (acceptsGzip) headers['Content-Encoding'] = 'gzip';
      if (asset[3]) headers['Cache-Control'] = 'private, max-age=31536000, immutable';
      res.writeHead(200, headers);
      return res.end(acceptsGzip ? asset[2] : asset[1]);
    }
    if (req.method === 'GET' && req.url === '/session') {
      return json(res, 200, auth.valid(req) ? await pairedSession() : { ok: false });
    }
    if (xingxi && req.method === 'GET' && req.url === '/satone-xingxi') {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      if (req.headers['sec-fetch-site'] === 'cross-site') return json(res, 403, { ok: false });
      try { return json(res, 200, await xingxi.read()); }
      catch { return json(res, 503, { ok: false }); }
    }
    if (companion && req.url === '/satone-companion' && ['GET', 'POST'].includes(req.method)) {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      if (req.headers['sec-fetch-site'] === 'cross-site' ||
          (req.method === 'POST' && req.headers.origin !== publicUrl.origin)) return json(res, 403, { ok: false });
      try { return json(res, 200, req.method === 'GET' ? await companion.status() : await companion.change(await readJson(req))); }
      catch { return json(res, 503, { ok: false }); }
    }
    if (avatarsEnabled && req.method === 'GET' && req.url.startsWith('/avatar/')) {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      const route = req.url.match(/^\/avatar\/([a-z]+)\?v=([a-f0-9]{16})$/);
      const member = route && AVATAR_MEMBERS.get(route[1]);
      const image = member && await findAvatar(avatarRoot, member);
      if (!image || image.version !== route[2]) return json(res, 404, { ok: false });
      const bytes = await readFile(image.path).catch(() => null);
      if (!bytes?.length || bytes.length > 4 * IMAGE_BYTES) return json(res, 404, { ok: false });
      res.writeHead(200, { 'Content-Type': image.mime, 'Cache-Control': 'private, max-age=300' });
      return res.end(bytes);
    }
    if (req.method === 'GET' && req.url === '/group-members' && publicUrl.port === '8443') {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      return json(res, 200, group);
    }
    if (satone && req.method === 'GET' && req.url.startsWith('/satone-voice/')) {
      if (!auth.valid(req)) return json(res, 401, { ok: false, error: '请重新配对。' });
      if (req.headers['sec-fetch-site'] === 'cross-site') return json(res, 403, { ok: false });
      const wav = await satone.audio(req.url.slice('/satone-voice/'.length)).catch(() => null);
      if (!wav) return json(res, 404, { ok: false, error: '这段语音暂时不可用。' });
      if (!res.destroyed) return serveSatoneAudio(req, res, wav);
      return;
    }
    if (satone && req.method === 'GET' && req.url.startsWith('/satone-image/')) {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      if (req.headers['sec-fetch-site'] === 'cross-site') return json(res, 403, { ok: false });
      const image = await satone.image(req.url.slice('/satone-image/'.length)).catch(() => null);
      if (!image) return json(res, 404, { ok: false });
      if (res.destroyed) return;
      res.writeHead(200, { 'Content-Type': image.mime, 'Content-Length': image.bytes.length, 'Cache-Control': 'private, no-store' });
      return res.end(image.bytes);
    }
    if (voice && req.method === 'POST' && req.url.startsWith('/voice/')) {
      if (!auth.valid(req)) return json(res, 401, { ok: false, error: '请重新配对。' });
      if (req.headers.origin !== publicUrl.origin) return json(res, 403, { ok: false, error: '请从手机页面播放语音。' });
      try {
        const wav = await voice.audio(req.url.slice('/voice/'.length));
        if (res.destroyed) return;
        res.writeHead(200, { 'Content-Type': 'audio/wav', 'Content-Length': wav.length });
        return res.end(wav);
      } catch (error) {
        if (!res.destroyed) return json(res, error.status ?? 502, {
          ok: false, error: error.status ? error.message : '连接电脑上的语音服务失败。',
        });
        return;
      }
    }
    if (moments && (req.url === '/moments' || req.url.startsWith('/moments?') || req.url.startsWith('/moments/image/'))) {
      if (!auth.valid(req)) return json(res, 401, { ok: false, error: '请重新配对。' });
      return serveMoments(req, res, publicUrl.origin, moments, voice);
    }
    if (req.method === 'GET' && req.url.startsWith('/image/')) {
      if (!auth.valid(req)) return json(res, 401, { ok: false });
      const image = images?.get(req.url.slice(7));
      if (!image) return json(res, 404, { ok: false });
      return serveImage(res, image);
    }
    if (req.method === 'POST' && req.url === '/session') {
      if (req.headers.origin !== publicUrl.origin ||
          req.headers['content-type']?.split(';')[0] !== 'application/json') {
        return json(res, 403, { ok: false, error: '请从聊天页面提交令牌。' });
      }
      try {
        const body = await readJson(req);
        if (!auth.accepts(body?.token)) {
          return json(res, 401, { ok: false, error: '配对令牌不匹配。' });
        }
        res.setHeader('Set-Cookie', auth.issue());
        return json(res, 200, await pairedSession());
      } catch {
        if (!res.destroyed) return json(res, 400, { ok: false, error: '令牌请求格式无效。' });
      }
      return;
    }
    json(res, 404, { ok: false });
  };
}

const MOMENTS_PANEL = '/api/webui/providers/world%3Aprivate-moments/panels/timeline/';
const POST_ID = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/;

function createMomentsGateway(ports) {
  let preferred;
  return async (method, data) => {
    const candidates = preferred ? [preferred, ...ports.filter(port => port !== preferred)] : ports;
    for (const port of candidates) {
      const isWrite = method === 'write';
      const query = isWrite ? '' : '?args=' + encodeURIComponent(JSON.stringify([data]));
      try {
        const response = await fetch('http://127.0.0.1:' + port + MOMENTS_PANEL + method + query, {
          method: isWrite ? 'POST' : 'GET', redirect: 'error',
          signal: AbortSignal.timeout(4500),
          ...(isWrite ? { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ args: [data] }) } : {}),
        });
        if (!response.ok) { await response.body?.cancel(); continue; }
        const mime = response.headers.get('content-type')?.split(';')[0].toLowerCase();
        if (method === 'image' && IMAGE_MIMES.has(mime)) {
          return { mime, bytes: Buffer.from(await response.arrayBuffer()) };
        }
        if (mime !== 'application/json') { await response.body?.cancel(); continue; }
        const body = await response.json();
        if (body?.surface === 'private-moments-v1') {
          preferred = port;
          return body;
        }
      } catch {
        if (method === 'write' && port === preferred) break;
      }
    }
    return null;
  };
}

function withMomentVoices(post, voice) {
  if (!voice || !post) return post;
  const addVoice = entry => entry.author === 'companion' ?
    { ...entry, voiceId: voice.reference('moments:' + entry.id, entry.text) } : entry;
  return { ...addVoice(post), comments: (post.comments ?? []).map(addVoice) };
}

async function serveMoments(req, res, origin, moments, voice) {
  if (req.method === 'POST' && req.url === '/moments') {
    if (req.headers.origin !== origin || req.headers['content-type']?.split(';')[0] !== 'application/json') {
      return json(res, 403, { ok: false, error: '请从朋友圈页面提交。' });
    }
    try {
      const body = await readJson(req, MAX_IMAGES * Math.ceil(IMAGE_BYTES / 3) * 4 + 65536);
      if (!['post', 'comment', 'automatic'].includes(body?.action)) {
        return json(res, 400, { ok: false, error: '未知朋友圈操作。' });
      }
      const result = await moments('write', body);
      if (result?.post) result.post = withMomentVoices(result.post, voice);
      return json(res, result ? (result.ok ? 200 : 400) : 503, result ?? {
        ok: false, error: '朋友圈扩展未连接。请在电脑上安装扩展并重启 Coopanion。',
      });
    } catch {
      if (!res.destroyed) return json(res, 400, { ok: false, error: '朋友圈请求太大或格式无效。' });
      return;
    }
  }
  if (req.method === 'GET' && req.url.startsWith('/moments/image/')) {
    const id = req.url.slice('/moments/image/'.length);
    if (!/^[a-f0-9-]{36}-[0-3]$/.test(id)) return json(res, 404, { ok: false });
    const image = await moments('image', id);
    if (!image?.bytes || image.bytes.length > IMAGE_BYTES) return json(res, 404, { ok: false });
    res.writeHead(200, { 'Content-Type': image.mime, 'Content-Security-Policy': 'sandbox', 'Cache-Control': 'private, max-age=300' });
    return res.end(image.bytes);
  }
  if (req.method === 'GET') {
    const params = new URL(req.url, origin).searchParams;
    const before = params.get('before');
    const revision = params.get('revision');
    if (before && !POST_ID.test(before)) return json(res, 400, { ok: false, error: '分页编号无效。' });
    const result = await moments('list', { before, ...(revision === 'legacy' || POST_ID.test(revision ?? '') ? { revision } : {}) });
    if (Array.isArray(result?.posts)) result.posts = result.posts.map(post => withMomentVoices(post, voice));
    return json(res, result ? 200 : 503, result ?? {
      ok: false, error: '朋友圈扩展未连接。请在电脑上安装扩展并重启 Coopanion。',
    });
  }
  return json(res, 405, { ok: false });
}

async function serveImage(res, { port, ref }) {
  try {
    const url = 'http://127.0.0.1:' + port + '/api/blob?handle=' + encodeURIComponent(ref);
    const upstream = await fetch(url, { signal: AbortSignal.timeout(8000), redirect: 'error' });
    const mime = upstream.headers.get('content-type')?.split(';')[0].toLowerCase();
    if (!upstream.ok || !IMAGE_MIMES.has(mime) || !upstream.body) {
      await upstream.body?.cancel();
      return json(res, 404, { ok: false });
    }
    const reader = upstream.body.getReader();
    const parts = [];
    let size = 0;
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      size += value.length;
      if (size > 12 * IMAGE_BYTES) {
        await reader.cancel();
        return json(res, 413, { ok: false });
      }
      parts.push(value);
    }
    res.writeHead(200, {
      'Content-Type': mime, 'Content-Security-Policy': 'sandbox', 'Cache-Control': 'private, max-age=300',
    });
    res.end(Buffer.concat(parts, size));
  } catch {
    if (!res.headersSent && !res.destroyed) json(res, 502, { ok: false });
  }
}

function parseFrame(raw) {
  try {
    const frame = JSON.parse(raw.toString());
    return frame && typeof frame.t === 'string' ? frame : null;
  } catch {
    return null;
  }
}

function cleanCommand(frame) {
  if (!frame) return null;
  const text = typeof frame.text === 'string' ? frame.text.trim() : '';
  const positive = value => Number.isSafeInteger(value) && value > 0;
  if (frame.t === 'send' && positive(frame.id) && text.length <= MAX_TEXT) {
    const images = frame.images ?? [];
    if (!Array.isArray(images) || images.length > MAX_IMAGES || (!text && !images.length)) return null;
    const attachments = [];
    for (const img of images) {
      if (!IMAGE_MIMES.has(img?.mime) || typeof img.base64 !== 'string' ||
          img.base64.length > Math.ceil(IMAGE_BYTES / 3) * 4 ||
          !/^[A-Za-z0-9+/]+={0,2}$/.test(img.base64)) return null;
      const bytes = Buffer.from(img.base64, 'base64');
      if (!bytes.length || bytes.length > IMAGE_BYTES || bytes.toString('base64') !== img.base64) return null;
      const label = typeof img.name === 'string' ? img.name.trim().replace(/^\[手机表情包\]\s*/, '') : 'image';
      const name = ((img.sticker === true ? '[手机表情包] ' : '') + label).slice(0, 120);
      attachments.push({ mime: img.mime, base64: img.base64, name });
    }
    return { t: 'send', id: frame.id, text, ...(attachments.length ? { images: attachments } : {}) };
  }
  if (frame.t === 'more' && positive(frame.before)) return { t: 'more', before: frame.before };
  if (frame.t !== 'answer' || typeof frame.askId !== 'string' ||
      !frame.askId || frame.askId.length > 128) return null;
  if (Number.isInteger(frame.index) && frame.index >= 0 && frame.index <= 63) {
    return { t: 'answer', askId: frame.askId, index: frame.index };
  }
  return text && text.length <= MAX_TEXT ? { t: 'answer', askId: frame.askId, text } : null;
}

function toPhone(raw, images, port, voice, role) {
  const frame = parseFrame(raw);
  if (!frame || !AVAILABLE_FRAMES.has(frame.t)) return null;
  if (role && (frame.t === 'init' || frame.t === 'bot')) frame.bot = role.label;
  const decorate = item => {
    if (role && (item?.kind === 'say' || item?.kind === 'ask')) {
      item.authorName = role.label;
      item.authorId = role.id;
    }
    if (voice && item?.kind === 'say' && Number.isSafeInteger(item.cursor) && Array.isArray(item.beats)) {
      item.voiceId = voice.reference('chat:' + port + ':' + item.cursor,
        item.beats.map(beat => typeof beat?.text === 'string' ? beat.text : '').filter(Boolean).join('\n'));
    }
  };
  decorate(frame.item);
  if (Array.isArray(frame.items)) frame.items.forEach(decorate);
  return JSON.stringify(frame, (key, value) => {
    if (key !== 'images') return value;
    if (!images || !Array.isArray(value)) return undefined;
    return value.flatMap(image => {
      if (typeof image?.ref !== 'string' || !image.ref || image.ref.length > 2048 ||
          !IMAGE_MIMES.has(image.mime)) return [];
      const id = createHmac('sha256', images.secret).update(port + ':' + image.ref).digest('base64url');
      if (images.has(id)) images.delete(id);
      images.set(id, { port, ref: image.ref });
      if (images.size > 10000) images.delete(images.keys().next().value);
      return [{ url: '/image/' + id, name: typeof image.name === 'string' ? image.name : '图片' }];
    });
  });
}

function openCore(WebSocket, port, role, signal) {
  return new Promise((resolve, reject) => {
    const origin = 'http://127.0.0.1:' + port;
    const core = new WebSocket('ws://127.0.0.1:' + port + CORE_CHAT, {
      origin, handshakeTimeout: 2500, maxPayload: 68 * 1024 * 1024, perMessageDeflate: false,
    });
    const timer = setTimeout(() => fail(new Error('No chat init')), 3500);
    const queued = [];
    let initialized = false;
    function clean() {
      clearTimeout(timer);
      signal.removeEventListener('abort', abort);
      core.off('close', onClose);
      core.off('error', fail);
    }
    function fail(error) {
      clean();
      core.off('message', onMessage);
      core.terminate();
      reject(error);
    }
    function onClose() {
      fail(new Error('Core closed'));
    }
    function abort() {
      fail(new Error('Connection cancelled'));
    }
    function onMessage(raw) {
      if (initialized) {
        if (queued.length < 32) queued.push(raw);
        return;
      }
      const frame = parseFrame(raw);
      if (frame?.t !== 'init' || !Array.isArray(frame.items)) return;
      if (role && !role.names.includes(frame.bot)) return fail(new Error('Core identity mismatch'));
      initialized = true;
      clean();
      queued.push(raw);
      resolve({ core, port, queued, stopQueue: () => core.off('message', onMessage) });
    }
    core.on('error', () => {});
    core.once('error', fail);
    core.once('close', onClose);
    core.on('message', onMessage);
    core.once('open', () => {
      if (core.readyState === WebSocket.OPEN) core.send('{"t":"hello"}');
    });
    if (signal.aborted) abort();
    else signal.addEventListener('abort', abort, { once: true });
  });
}

async function attachPhone(phone, WebSocket, ports, images, voice, member, primary, routing) {
  const role = member ?? primary;
  const attempts = new AbortController();
  let upstream;
  phone.on('error', () => {});
  phone.once('close', () => {
    attempts.abort();
    if (!routing?.scope.holds(upstream)) upstream?.terminate();
  });
  const signal = attempts.signal;
  let session;
  if (role) {
    const candidates = ports.map(port => openCore(WebSocket, port, role, signal));
    try { session = await Promise.any(candidates); } catch { /* no matching role responded */ }
    attempts.abort();
    for (const candidate of candidates) {
      void candidate.then(other => {
        if (other !== session) {
          other.stopQueue();
          other.core.terminate();
        }
      }, () => {});
    }
  } else {
    for (const port of ports) {
      if (signal.aborted) return;
      try {
        session = await openCore(WebSocket, port, undefined, signal);
        if (session.core.readyState === WebSocket.OPEN) break;
        session = undefined;
      } catch { /* preserve explicit port priority outside the group */ }
    }
  }
  if (session) {
    const { port } = session;
    upstream = session.core;
    session.stopQueue();
    if (phone.readyState !== WebSocket.OPEN) {
      upstream.terminate();
      return;
    }
    if (upstream.readyState !== WebSocket.OPEN) {
      phone.close(1013, 'Coopanion disconnected');
      return;
    }
    let includeGuestReplies = false;
    function forward(raw) {
      if (member) {
        const event = parseFrame(raw);
        if (event?.t === 'init') {
          if (phone.readyState === WebSocket.OPEN) phone.send(JSON.stringify({ t: 'init', bot: member.label }));
          return;
        }
        if (event?.t === 'sent') includeGuestReplies = true;
        if (!['sent', 'rejected'].includes(event?.t) &&
            !(includeGuestReplies && event?.t === 'item' && event.item?.kind === 'say')) return;
      }
      const frame = toPhone(raw, images, port, voice, role);
      if (phone.bufferedAmount > 2 * 1024 * 1024) return phone.terminate();
      if (frame && phone.readyState === WebSocket.OPEN) phone.send(frame);
    }
    const wire = event => {
      if (event.t === 'direct-warning') {
        if (phone.readyState === WebSocket.OPEN) phone.send(JSON.stringify(event));
      } else forward(JSON.stringify(event));
    };
    const onMessage = raw => {
      if (!routing) return forward(raw);
      const event = parseFrame(raw);
      if (event) routing.scope.forward(event, routing.direct, upstream, wire);
    };
    upstream.on('message', onMessage);
    upstream.once('close', () => {
      routing?.scope.upstreamClosed(upstream);
      phone.close(1013, 'Coopanion disconnected');
    });
    phone.on('message', (raw, binary) => {
      if (binary || upstream.readyState !== WebSocket.OPEN) return;
      const parsed = parseFrame(raw);
      if (parsed?.t === 'ping') {
        phone.send('{"t":"pong"}');
        return;
      }
      const command = cleanCommand(parsed);
      if (member && parsed?.t !== 'send') return;
      if (routing && command?.t === 'send') {
        let reason;
        if (routing.direct) {
          if (!routing.peerDisabled()) reason = '电脑上的桌宠互传尚未关闭，请重启聊天桥。';
          else if (!routing.scope.begin(upstream, command.id, wire, () => {
            if (phone.readyState !== WebSocket.OPEN) upstream.terminate();
          })) reason = '她正在处理上一条消息，请等她回复完再发送。';
        } else if (!routing.scope.groupSend()) reason = '她正在单聊，这条群消息暂时未发给她。';
        if (reason) {
          phone.send(JSON.stringify({ t: 'rejected', id: parsed.id, reason }));
          return;
        }
      }
      if (routing && command?.t === 'answer' && (routing.direct || !routing.scope.groupSend())) return;
      if (command) upstream.send(JSON.stringify(command));
      else if (parsed?.t === 'send') {
        phone.send(JSON.stringify({ t: 'rejected', id: parsed.id, reason: '图片格式无效或超过发送限制。' }));
      }
    });
    for (const frame of session.queued) onMessage(frame);
    return;
  }
  if (phone.readyState === WebSocket.OPEN) {
    phone.send('{"t":"unavailable"}');
    phone.close(1013, 'Coopanion unavailable');
  }
}

function start({ publicUrl, appDir, webPort, ports, token, ws }) {
  const { WebSocketServer, WebSocket } = ws;
  const auth = sessionAuth(token);
  const inbox = join(process.env.LOCALAPPDATA, 'CoopanionPhone');
  const relay = join(inbox, 'satone-relay');
  const satone = publicUrl.port === '8443' ? createSatoneChat(relay) : null;
  const xingxi = satone ? createXingxi(join(inbox, 'satone-xingxi'), relay) : null;
  const game = process.env.SATONE_GAME_DIR;
  const companion = satone && game ? createCompanion({ relay, chat: satone,
    game,
    pet: join(appDir, 'data', 'home', 'companion'),
    extension: join(appDir, 'data', 'extensions', 'packages', 'cortico-world-persistent-screen-watch') }) : null;
  const life = satone && game ? createLife({ folder: join(relay, 'daily-life'),
    gameConfig: join(game, 'BepInEx', 'config', 'com.username.chillaimod.cfg') }) : null;
  let peerDisabled = () => false;
  const scopes = new Map();
  if (publicUrl.port === '8443') {
    for (const id of AVATAR_MEMBERS.keys()) {
      scopes.set(id, createDirectChat(join(process.env.LOCALAPPDATA, 'CoopanionPhone', 'direct-' + id + '.json')));
    }
  }
  const voice = require('./phone-voice.cjs').createPhoneVoice(appDir);
  const images = new Map();
  images.secret = randomBytes(32);
  const assets = versionAssets(new Map([
    ['/', ['text/html; charset=utf-8', readFileSync(join(__dirname, 'index.html'))]],
    ['/app.js', ['text/javascript; charset=utf-8', readFileSync(join(__dirname, 'app.js'))]],
    ['/moments.js', ['text/javascript; charset=utf-8', readFileSync(join(__dirname, 'moments.js'))]],
    ['/group-chat.js', ['text/javascript; charset=utf-8', readFileSync(join(__dirname, 'group-chat.js'))]],
    ['/voice.js', ['text/javascript; charset=utf-8', readFileSync(join(__dirname, 'voice.js'))]],
    ['/style.css', ['text/css; charset=utf-8', readFileSync(join(__dirname, 'style.css'))]],
    ['/icon.svg', ['image/svg+xml', readFileSync(join(__dirname, 'icon.svg'))]],
  ]), publicUrl.port === '8443' ? [...GROUP_MEMBERS].map(([id, member]) => ({ id, name: member.label })) : undefined);
  const server = http.createServer({ requestTimeout: 10000, headersTimeout: 5000 },
    requestHandler({ publicUrl, webPort, auth, assets, images, moments: createMomentsGateway(ports), voice, satone, xingxi, companion,
      avatarRoot: join(__dirname, 'avatars') }));
  const wss = new WebSocketServer({
    noServer: true, maxPayload: MAX_IMAGES * Math.ceil(IMAGE_BYTES / 3) * 4 + 65536, perMessageDeflate: false,
  });
  server.on('upgrade', (req, socket, head) => {
    const room = req.url;
    const satoneRoom = satone && room === SATONE_CHAT;
    const member = publicUrl.port === '8443' && room?.startsWith('/chat/member/') ?
      GROUP_MEMBERS.get(room.slice('/chat/member/'.length)) : undefined;
    const privateMember = publicUrl.port === '8443' && room?.startsWith('/chat/private/') ?
      AVATAR_MEMBERS.get(room.slice('/chat/private/'.length)) : undefined;
    if ((room !== '/chat' && !member && !privateMember && !satoneRoom) || req.headers.origin !== publicUrl.origin || !auth.valid(req) ||
        [...wss.clients].filter(client => client.room === room).length >= 6) {
      socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\nContent-Length: 0\r\n\r\n');
      return;
    }
    wss.handleUpgrade(req, socket, head, phone => {
      phone.room = room;
      phone.alive = true;
      phone.on('pong', () => { phone.alive = true; });
      if (satoneRoom) void satone(phone);
      else if (member) void attachPhone(phone, WebSocket, member.ports, images, undefined, member, undefined,
        { scope: scopes.get(member.id), direct: false });
      else if (privateMember) void attachPhone(phone, WebSocket, privateMember.ports ?? ports, images,
        privateMember.id === PRIMARY_MEMBER.id ? voice : undefined, undefined, privateMember,
        { scope: scopes.get(privateMember.id), direct: true, peerDisabled });
      else void attachPhone(phone, WebSocket, ports, images, voice, undefined,
        publicUrl.port === '8443' ? PRIMARY_MEMBER : undefined,
        scopes.has(PRIMARY_MEMBER.id) ? { scope: scopes.get(PRIMARY_MEMBER.id), direct: false } : undefined);
    });
  });
  const heartbeat = setInterval(() => {
    for (const phone of wss.clients) {
      if (!phone.alive) { phone.terminate(); continue; }
      phone.alive = false;
      if (phone.readyState === WebSocket.OPEN) phone.ping();
    }
  }, 25000);
  heartbeat.unref();
  server.on('error', error => {
    console.error('无法启动手机聊天桥：' + (error.code ?? error.message));
    process.exitCode = 1;
  });
  server.listen(webPort, '127.0.0.1', () => {
    if (companion) {
      const observer = setInterval(() => void companion.tick(), 4000);
      observer.unref();
      void companion.tick();
    }
    if (xingxi) {
      const scheduler = setInterval(() => void xingxi.tick(), 60000);
      scheduler.unref();
      void xingxi.tick();
    }
    if (life) {
      try { startLifeDesktop(life); }
      catch (error) { console.warn('Satone desktop life editor unavailable: ' + error.code); }
      const scheduler = setInterval(() => void life.tick(), 30000);
      scheduler.unref();
      void life.tick();
    }
    console.log('Coopanion 安装目录：' + appDir);
    console.log('本机监听：127.0.0.1:' + webPort);
    console.log('iPhone Safari：' + publicUrl.origin);
  });
}

function main() {
  const [origin, install, localPort = '8877', corePort] = process.argv.slice(2);
  if (!origin) throw new Error('用法：node bridge.cjs <Tailscale HTTPS 地址> [Coopanion 安装目录] [本机端口] [Core 端口]');
  const publicUrl = checkOrigin(origin);
  const appDir = resolve(install || join(process.env.USERPROFILE, 'Coopanion'));
  const manifest = join(appDir, 'resources', 'app', 'package.json');
  const app = JSON.parse(readFileSync(manifest, 'utf8'));
  if (app.name !== 'coopanion') throw new Error('请指定包含 Coopanion.exe 的安装目录。');
  const ws = createRequire(manifest)('ws');
  const webPort = Number(localPort);
  const ports = corePort ? [Number(corePort)] : [17788, 17789, 17790, 17791, 17792];
  if (![webPort, ...ports].every(port => Number.isInteger(port) && port > 0 && port <= 65535)) {
    throw new Error('端口需要是 1 到 65535 的整数。');
  }
  const folder = join(process.env.LOCALAPPDATA, 'CoopanionPhone');
  start({ publicUrl, appDir, webPort, ports, token: tokenIn(folder), ws });
}

if (require.main === module) {
  try { main(); } catch (error) {
    console.error('无法启动手机聊天桥：' + error.message);
    process.exitCode = 1;
  }
}

module.exports = { checkOrigin, sessionAuth, requestHandler, cleanCommand, toPhone, attachPhone, createMomentsGateway, versionAssets };
