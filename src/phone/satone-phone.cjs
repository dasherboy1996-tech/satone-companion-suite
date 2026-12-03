'use strict';

const { randomUUID } = require('node:crypto');
const { mkdir, readFile, rename, stat, unlink, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');

const voicePrefix = 'satone-';
const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
const maxWavBytes = 8 * 1024 * 1024;
const maxImageBytes = 1024 * 1024;
const maxStickerBytes = 2 * 1024 * 1024;
const historyPageSize = 24;
const stickerPattern = /^s[0-9]{2}$/;
const isGif = bytes => ['GIF87a', 'GIF89a'].includes(bytes.toString('ascii', 0, 6));
const stickerMoods = [
  [/害羞|脸红|不好意思|羞|照れ/, 's04'],
  [/哈哈|笑死|笑出声|好笑|呵呵|笑了|ふふ/, 's16'],
  [/哭|泪|心疼|抱抱|委屈|难过|大変|つらい/, 's32'],
  [/累了|晚安|好困|打瞌睡|睡吧|该睡|困了|眠い|おやすみ/, 's22'],
  [/叹气|可惜|唉|遗憾|不容易|太难|麻烦|糟糕|无奈|对不起/, 's14'],
  [/加油|坚持|慢慢来|稳住|别急|别担心|在你身边|頑張/, 's25'],
  [/好棒|太棒|恭喜|做到了|完成了|庆祝|真厉害|了不起|おめでとう/, 's01'],
  [/哇|惊讶|居然|竟然|没想到|吓一跳|真的呀|びっくり/, 's05'],
  [/谢谢|喜欢|想你|想念|爱你|心心|温暖|ありがとう|大好き/, 's06'],
  [/记下|记住|记得了|笔记|记好了|覚えて/, 's29'],
  [/奶茶|喝茶|喝点水|咖啡|茶杯|ひと休み/, 's15'],
  [/饿了|吃面|吃饭|晚饭|午饭|开饭|饭点|ご飯/, 's21'],
  [/期待|下次|明天见|等不及|楽しみ/, 's31'],
  [/好主意|太好了|有道理|不错|真好|可以啊|好听|いいね/, 's11'],
  [/悄悄|偷偷|看看|瞧瞧|观察|気になる/, 's13'],
];

function phoneImage(value) {
  if (!value || typeof value.base64 !== 'string' || value.base64.length > Math.ceil(maxImageBytes / 3) * 4) return null;
  const bytes = Buffer.from(value.base64, 'base64');
  if (bytes.length < 12 || bytes.length > maxImageBytes || bytes.toString('base64') !== value.base64) return null;
  const mime = value.mime;
  const jpeg = mime === 'image/jpeg' && bytes.subarray(0, 3).equals(Buffer.from([255, 216, 255]));
  const png = mime === 'image/png' && bytes.subarray(0, 8).equals(Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]));
  const webp = mime === 'image/webp' && bytes.toString('ascii', 0, 4) === 'RIFF' && bytes.toString('ascii', 8, 12) === 'WEBP';
  return jpeg || png || webp ? { mime, bytes, url: `data:${mime};base64,${value.base64}` } : null;
}

function createSatoneChat(folder) {
  const clients = new Set();
  const historyFile = join(folder, 'phone-history.json');
  const stickerDir = join(folder, 'stickers');
  let rows = [], cursor = 0, busy = false, turnPhase = 'model', ticker, activeState;
  const wavPath = id => join(folder, 'voice-' + id + '.wav');
  const photoPath = id => join(folder, 'photo-' + id);
  const ready = (async () => {
    await mkdir(folder, { recursive: true });
    try {
      const saved = JSON.parse(await readFile(historyFile, 'utf8'));
      if (Array.isArray(saved)) rows = saved.filter(row => Number.isSafeInteger(row?.cursor)).slice(-160);
      cursor = rows.reduce((max, row) => Math.max(row.cursor, max), 0);
      const recovered = await Promise.all(rows.map(async row => {
        if (row.voiceState !== 'pending') return row;
        return uuidPattern.test(row.voiceRequest ?? '') && await hasVoice(row.voiceRequest)
          ? voiceItem(row, row.voiceRequest) : voiceItem(row, null);
      }));
      if (recovered.some((item, index) => item !== rows[index])) await commit(recovered);
    } catch (error) {
      if (error.code !== 'ENOENT') throw error;
    }
  })();
  // Report initialization errors at connection time, including when no phone visits immediately.
  void ready.catch(() => {});

  function send(phone, frame) {
    if (phone.readyState !== 1) return;
    if (phone.bufferedAmount > 1024 * 1024) return phone.terminate();
    phone.send(JSON.stringify(frame));
  }
  function broadcast(frame) {
    for (const phone of clients) send(phone, frame);
  }
  async function online() {
    try { return Date.now() - (await stat(join(folder, 'heartbeat'))).mtimeMs < 8000; }
    catch { return false; }
  }
  async function phase() {
    return busy ? turnPhase : await online() ? 'idle' : 'offline';
  }
  async function announcePhase() {
    const state = await phase();
    if (state === activeState) return;
    activeState = state;
    broadcast({ t: 'phase', phase: { state } });
  }
  async function hasVoice(id) {
    try { const info = await stat(wavPath(id)); return info.isFile() && info.size >= 44 && info.size <= maxWavBytes; }
    catch (error) { if (error.code === 'ENOENT') return false; throw error; }
  }
  async function readTurn(path, id) {
    try {
      const result = JSON.parse(await readFile(path, 'utf8'));
      if (result.id !== id || typeof result.text !== 'string') throw Error('Invalid reply from game');
      return result;
    } catch (error) {
      if (error.code !== 'ENOENT') throw error;
      return null;
    }
  }
  async function runGameChat(text, image, onText, onVoice, proactive) {
    const id = randomUUID();
    const request = join(folder, 'request-' + id + '.json');
    const temp = request + '.tmp';
    const reply = join(folder, 'reply-' + id + '.json');
    const early = join(folder, 'text-' + id + '.json');
    const sentAt = Date.now();
    let gotText = false, gotVoice = false, until = sentAt + 125000;
    try {
      await writeFile(temp, JSON.stringify({ id, text, sentAt, ...(image && { image: image.url }),
        ...(proactive && { proactive }) }), { flag: 'wx' });
      await rename(temp, request);
      while (Date.now() < until) {
        if (!gotText) {
          const result = await readTurn(early, id);
          if (result?.text.trim()) {
            await onText(result.text, result.voicePending === true ? id : null, result.stickerId);
            gotText = true;
            until = Date.now() + 190000;
          }
        }
        if (!gotVoice && await hasVoice(id)) {
          const published = await onVoice(id);
          gotVoice = published === true;
        }
        const result = await readTurn(reply, id);
        if (result) return { ...result, id: gotVoice || (result.voiceReady && await hasVoice(id)) ? id : null };
        if (!await online()) return { ok: false, text: '游戏已离线，无法收到回复。' };
        await delay(180);
      }
      return { ok: false, text: '等待游戏回复超时。' };
    } finally {
      await Promise.allSettled([unlink(request), unlink(temp), unlink(early), unlink(reply)]);
    }
  }
  async function commit(nextRows) {
    const next = nextRows.slice(-160);
    const temp = historyFile + '.' + randomUUID() + '.tmp';
    try {
      await writeFile(temp, JSON.stringify(next), { flag: 'wx' });
      await rename(temp, historyFile);
    } finally {
      await unlink(temp).catch(() => {});
    }
    const retained = new Set(next.map(item => item.voiceId).filter(Boolean));
    const removed = rows.map(item => item.voiceId).filter(id => id?.startsWith(voicePrefix) && !retained.has(id));
    const photoKeys = new Set(next.flatMap(item => (item.images ?? []).map(photo => photo?.url)));
    const removedPhotos = rows.flatMap(item => (item.images ?? []).map(photo => photo?.url)).filter(url =>
      typeof url === 'string' && url.startsWith('/satone-image/') && !photoKeys.has(url));
    rows = next;
    for (const id of removed) {
      const key = id.slice(voicePrefix.length);
      if (uuidPattern.test(key)) void unlink(wavPath(key)).catch(() => {});
    }
    for (const url of removedPhotos) {
      const id = url.slice('/satone-image/'.length);
      if (uuidPattern.test(id)) void unlink(photoPath(id)).catch(() => {});
    }
  }
  async function storeItem(item) {
    const index = rows.findIndex(row => row.cursor === item.cursor);
    const next = [...rows];
    if (index >= 0) next[index] = item;
    else next.push(item);
    await commit(next);
    broadcast({ t: 'item', item });
  }
  function voiceItem(row, id) {
    const { voiceRequest, voiceState, ...item } = row;
    return id ? { ...item, voiceId: voicePrefix + id } : { ...item, voiceState: 'unavailable' };
  }
  async function selectSticker(id, text) {
    try {
      const catalog = JSON.parse(await readFile(join(stickerDir, 'catalog.json'), 'utf8'));
      const inferred = stickerMoods.find(([pattern]) => pattern.test(text))?.[1];
      const last = rows.findLast(row => row.kind === 'say')?.images?.find(image => image.mime === 'image/gif')?.name;
      const neutral = ['s02', 's11', 's06', 's13'];
      const varied = neutral.filter(key => catalog[key] !== last);
      for (const key of new Set([id, inferred, ...varied, ...neutral])) {
        if (typeof key !== 'string' || !stickerPattern.test(key)) continue;
        const name = catalog[key];
        if (typeof name !== 'string' || !name.trim() || name.length > 24) continue;
        const bytes = await stickerBytes(key);
        if (!bytes) continue;
        const photoId = randomUUID();
        await writeFile(photoPath(photoId), bytes, { flag: 'wx' });
        return { url: '/satone-image/' + photoId, mime: 'image/gif', name };
      }
    } catch { return null; }
    return null;
  }
  async function stickerBytes(key) {
    for (const file of [join(stickerDir, 'compact', key + '.gif'), join(stickerDir, key + '.gif')]) {
      const info = await stat(file).catch(() => null);
      if (!info?.isFile() || info.size < 14 || info.size > maxStickerBytes) continue;
      const bytes = await readFile(file).catch(() => null);
      if (bytes && bytes.length <= maxStickerBytes && isGif(bytes)) return bytes;
    }
    return null;
  }
  async function handle(phone, raw, binary) {
    if (binary || raw.length > 1450000) return;
    let frame;
    try { frame = JSON.parse(raw.toString('utf8')); } catch { return; }
    if (frame?.t === 'ping') return send(phone, { t: 'pong' });
    if (frame?.t === 'more' && Number.isSafeInteger(frame.before) && frame.before > 0) {
      let end = rows.findIndex(row => row.cursor >= frame.before);
      if (end < 0) end = rows.length;
      return send(phone, { t: 'older', ...historyPage(end) });
    }
    if (frame?.t !== 'send' || !Number.isSafeInteger(frame.id) || frame.id < 1) return;
    const reject = reason => send(phone, { t: 'rejected', id: frame.id, reason });
    const text = typeof frame.text === 'string' ? frame.text.trim() : '';
    const images = frame.images ?? [];
    const image = Array.isArray(images) && images.length === 1 ? phoneImage(images[0]) : null;
    if (!Array.isArray(images) || (images.length && !image) || (!text && !image) || text.length > 4000)
      return reject('每条消息支持一张 1 MB 以内的 JPG、PNG 或 WebP 图片。');
    if (busy) return reject('聪音正在处理上一条手机消息。');
    busy = true;
    turnPhase = 'model';
    let accepted = false, assistant;
    try {
      if (!await online()) return reject('请在电脑上打开游戏，等待 AIChat 加载。');
      if (image && (await readFile(join(folder, 'heartbeat'), 'utf8')).trim() !== 'phone-image-030')
        return reject('当前游戏尚未启用手机发图，请重启游戏后再试。');
      const user = { cursor: ++cursor, ts: Date.now(), kind: 'user', text };
      if (image) {
        const photoId = randomUUID();
        await writeFile(photoPath(photoId), image.bytes, { flag: 'wx' });
        user.images = [{ url: '/satone-image/' + photoId, mime: image.mime }];
      }
      accepted = true;
      send(phone, { t: 'sent', id: frame.id });
      await storeItem(user);
      await announcePhase();
      const onText = async (reply, id, stickerId) => {
        if (assistant) return;
        const sticker = await selectSticker(stickerId, reply);
        assistant = { cursor: ++cursor, ts: Date.now(), kind: 'say', beats: [{ text: reply }],
          authorId: 'satone', authorName: '聪音', ...(id && { voiceState: 'pending', voiceRequest: id }),
          ...(sticker && { images: [sticker] }) };
        await storeItem(assistant);
        turnPhase = id ? 'voice' : 'model';
        await announcePhase();
      };
      const onVoice = async id => {
        if (!assistant) return false;
        if (assistant.voiceId) return true;
        assistant = voiceItem(assistant, id);
        await storeItem(assistant);
        turnPhase = 'playback';
        await announcePhase();
        return true;
      };
      const result = await runGameChat(text, image, onText, onVoice);
      if (!assistant && result.ok && result.text.trim()) await onText(result.text, result.id, result.stickerId);
      if (assistant && result.id) await onVoice(result.id);
      if (assistant?.voiceState === 'pending') await storeItem(voiceItem(assistant, null));
      if (!assistant) broadcast({ t: 'direct-warning', text: result.text || '没有收到游戏回复。' });
    } catch {
      const reason = '手机桥无法完成这次游戏对话。';
      if (assistant?.voiceState === 'pending') await storeItem(voiceItem(assistant, null)).catch(() => {});
      if (!accepted) reject(reason);
      else if (!assistant) broadcast({ t: 'direct-warning', text: reason });
    } finally {
      busy = false;
      await announcePhase();
    }
  }
  function historyPage(end = rows.length) {
    const start = Math.max(0, end - historyPageSize);
    const items = rows.slice(start, end);
    return { items, more: start > 0, before: items[0]?.cursor ?? null };
  }
  const connect = async phone => {
    phone.on('error', () => {});
    try { await ready; } catch {
      send(phone, { t: 'unavailable' });
      phone.close(1013, 'Satone relay unavailable');
      return;
    }
    if (phone.readyState !== 1) return;
    clients.add(phone);
    const state = await phase();
    send(phone, { t: 'init', bot: '聪音', ...historyPage(), phase: { state } });
    phone.on('message', (raw, binary) => void handle(phone, raw, binary));
    phone.once('close', () => {
      clients.delete(phone);
      if (!clients.size) { clearInterval(ticker); ticker = undefined; activeState = undefined; }
    });
    if (!ticker) {
      ticker = setInterval(() => void announcePhase(), 1500);
      ticker.unref();
    }
  };
  connect.audio = async id => {
    await ready;
    if (!uuidPattern.test(id) || !rows.some(row => row.kind === 'say' && row.voiceId === voicePrefix + id) || !await hasVoice(id)) return null;
    const data = await readFile(wavPath(id));
    if (data.length < 44 || data.length > maxWavBytes || data.toString('ascii', 0, 4) !== 'RIFF' ||
        data.toString('ascii', 8, 12) !== 'WAVE') return null;
    return data;
  };
  connect.busy = () => busy;
  connect.lastUser = () => rows.findLast(row => row.kind === 'user')?.ts || 0;
  connect.proactive = async event => {
    await ready;
    if (busy || !await online() || busy) return '';
    busy = true;
    turnPhase = 'model';
    let assistant;
    const text = async (value, id, stickerId) => {
      if (assistant) return;
      const sticker = await selectSticker(stickerId, value);
      assistant = { cursor: ++cursor, ts: Date.now(), kind: 'say', proactive: true, beats: [{ text: value }],
        authorId: 'satone', authorName: '聪音', ...(id && { voiceState: 'pending', voiceRequest: id }),
        ...(sticker && { images: [sticker] }) };
      await storeItem(assistant);
    };
    const voice = async id => {
      if (!assistant) return false;
      if (assistant.voiceId) return true;
      assistant = voiceItem(assistant, id);
      await storeItem(assistant);
      return true;
    };
    try {
      const result = await runGameChat('陪伴事件', null, text, voice, event);
      if (!assistant && result.ok && result.text.trim()) await text(result.text, result.id, result.stickerId);
      if (assistant && result.id) await voice(result.id);
      return assistant?.beats[0].text || '';
    } finally {
      try { if (assistant?.voiceState === 'pending') await storeItem(voiceItem(assistant, null)); }
      finally { busy = false; await announcePhase(); }
    }
  };
  connect.image = async id => {
    await ready;
    if (!uuidPattern.test(id)) return null;
    const photo = rows.flatMap(item => item.images ?? []).find(value => value?.url === '/satone-image/' + id);
    if (!photo || !['image/jpeg', 'image/png', 'image/webp', 'image/gif'].includes(photo.mime)) return null;
    const info = await stat(photoPath(id));
    const gif = photo.mime === 'image/gif';
    if (!info.isFile() || info.size < 12 || info.size > (gif ? maxStickerBytes : maxImageBytes)) return null;
    const bytes = await readFile(photoPath(id));
    if (gif && !isGif(bytes)) return null;
    return { bytes, mime: photo.mime };
  };
  return connect;
}

function serveSatoneAudio(req, res, data) {
  const base = { 'Content-Type': 'audio/wav', 'Accept-Ranges': 'bytes', 'Cache-Control': 'private, no-store' };
  if (!req.headers.range) {
    res.writeHead(200, { ...base, 'Content-Length': data.length });
    return res.end(data);
  }
  const match = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range);
  const first = match?.[1] ? Number(match[1]) : null;
  const last = match?.[2] ? Number(match[2]) : null;
  let start, end;
  if (match && first != null && Number.isSafeInteger(first) && (last == null || Number.isSafeInteger(last))) {
    start = first;
    end = last == null ? data.length - 1 : Math.min(last, data.length - 1);
  } else if (match && first == null && Number.isSafeInteger(last) && last > 0) {
    start = Math.max(data.length - last, 0);
    end = data.length - 1;
  }
  if (start == null || start >= data.length || end < start) {
    res.writeHead(416, { ...base, 'Content-Range': 'bytes */' + data.length });
    return res.end();
  }
  res.writeHead(206, { ...base, 'Content-Length': end - start + 1,
    'Content-Range': `bytes ${start}-${end}/${data.length}` });
  return res.end(data.subarray(start, end + 1));
}

module.exports = { createSatoneChat, serveSatoneAudio };
