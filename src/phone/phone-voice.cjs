'use strict';

const { createHmac, randomBytes } = require('node:crypto');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');

const MAX_WAV = 16 * 1024 * 1024;
const KEY_PATTERN = /^[A-Za-z0-9_-]{43}$/;

function voiceError(message, status = 503) {
  return Object.assign(new Error(message), { status });
}

function readSettings(appDir) {
  const root = process.env.CORTICO_COMPANION_DATA || join(appDir, 'data');
  const path = join(root, 'home', 'companion', 'config.json');
  try {
    const config = JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''));
    return config.worlds?.['gpt-sovits'];
  } catch {
    throw voiceError('读取 Coopanion 的 GPT-SoVITS 配置失败。');
  }
}

async function synthesize(text, settings) {
  if (!settings?.enabled || !settings.httpApi) {
    throw voiceError('请在电脑的 GPT-SoVITS 扩展中开启本地 HTTP 接口。');
  }
  const port = settings.httpPort ?? 9880;
  if (!Number.isInteger(port) || port < 1 || port > 65535) throw voiceError('GPT-SoVITS 端口配置无效。');
  const headers = { 'Content-Type': 'application/json' };
  if (typeof settings.httpToken === 'string' && settings.httpToken) {
    headers.Authorization = 'Bearer ' + settings.httpToken;
  }
  const response = await fetch('http://127.0.0.1:' + port + '/tts', {
    method: 'POST', headers, body: JSON.stringify({ text }), redirect: 'error',
    signal: AbortSignal.timeout(125000),
  });
  const type = response.headers.get('content-type')?.split(';')[0].trim().toLowerCase();
  if (!response.ok || type !== 'audio/wav' || !response.body) {
    await response.body?.cancel();
    throw voiceError('语音暂时不可用，请确认电脑上的 GPT-SoVITS 已启动。', 502);
  }
  const reader = response.body.getReader();
  const chunks = [];
  let length = 0;
  for (;;) {
    const part = await reader.read();
    if (part.done) break;
    length += part.value.length;
    if (length > MAX_WAV) {
      await reader.cancel();
      throw voiceError('这段语音超过播放大小限制。', 413);
    }
    chunks.push(part.value);
  }
  const wav = Buffer.concat(chunks, length);
  if (length < 44 || wav.toString('ascii', 0, 4) !== 'RIFF' || wav.toString('ascii', 8, 12) !== 'WAVE') {
    throw voiceError('语音服务返回了无法播放的数据。', 502);
  }
  return wav;
}

function createPhoneVoice(appDir, settings = () => readSettings(appDir)) {
  const secret = randomBytes(32);
  const lines = new Map();
  let active;
  let recent;
  return {
    reference(key, value) {
      const text = typeof value === 'string' ? value.trim() : '';
      if (!text || text.length > 3000) return undefined;
      const id = createHmac('sha256', secret).update(JSON.stringify([key, text])).digest('base64url');
      lines.delete(id);
      lines.set(id, text);
      if (lines.size > 3000) lines.delete(lines.keys().next().value);
      return id;
    },
    async audio(id) {
      const text = KEY_PATTERN.test(id) && lines.get(id);
      if (!text) throw voiceError('语音已失效，请刷新页面后再试。', 404);
      if (recent?.id === id) return recent.wav;
      if (active) {
        if (active.id === id) return active.pending;
        throw voiceError('语音正在合成，请等这一段完成。', 429);
      }
      const pending = Promise.resolve().then(() => synthesize(text, settings())).then(wav => {
        recent = { id, wav };
        return wav;
      }).finally(() => { active = undefined; });
      active = { id, pending };
      return pending;
    },
  };
}

module.exports = { createPhoneVoice };
