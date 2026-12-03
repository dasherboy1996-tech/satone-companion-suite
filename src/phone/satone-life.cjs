'use strict';

const { mkdir, readFile, rename, unlink, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { randomUUID } = require('node:crypto');

const clock = new Intl.DateTimeFormat('en-CA', {
  timeZone: 'Asia/Shanghai', year: 'numeric', month: '2-digit', day: '2-digit',
  hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});
const cutoff = 23 * 60;
const start = 8 * 60;
const text = (value, max) => typeof value === 'string'
  ? value.replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, max) : '';

function storyExcerpt(value, max) {
  if (typeof value !== 'string') return '';
  if (value.length <= max) return text(value, max);
  const lead = Math.floor((max - 3) * 0.65);
  return text(value.slice(0, lead), lead) + '…' + text(value.slice(-max + lead + 3), max - lead - 3);
}

function beijing(now) {
  const parts = Object.fromEntries(clock.formatToParts(now).map(x => [x.type, x.value]));
  return { day: parts.year + '-' + parts.month + '-' + parts.day, minute: Number(parts.hour) * 60 + Number(parts.minute) };
}

async function localFile(path, initial) {
  try { return JSON.parse(await readFile(path, 'utf8')); }
  catch (error) { if (error.code !== 'ENOENT') throw error; return initial; }
}

async function atomic(path, data) {
  const temp = path + '.' + randomUUID() + '.tmp';
  await writeFile(temp, JSON.stringify(data), { flag: 'wx' });
  try { await rename(temp, path); }
  catch (error) {
    await unlink(temp).catch(() => {});
    throw error;
  }
}

async function complete(configPath, system, data) {
  const file = await readFile(configPath, 'utf8');
  const setting = name => new RegExp('^' + name + '[ \\t]*=[ \\t]*([^\\r\\n]*)', 'm').exec(file)?.[1].trim();
  const endpoint = new URL(setting('API_URL'));
  const key = setting('API_Key'), model = setting('ModelName');
  if (!model || !key || setting('Use_Ollama_API')?.toLowerCase() === 'true' || endpoint.username || endpoint.password ||
      !(endpoint.protocol === 'https:' || (endpoint.protocol === 'http:' && ['127.0.0.1', 'localhost', '[::1]'].includes(endpoint.hostname))))
    throw new Error('AIChat endpoint is unavailable for the daily story');
  if (endpoint.hostname === 'api.deepseek.com' && endpoint.pathname === '/') endpoint.pathname = '/chat/completions';
  const body = { model, messages: [{ role: 'system', content: system },
    { role: 'user', content: JSON.stringify(data) }], max_tokens: 800, stream: false,
    response_format: { type: 'json_object' } };
  if (endpoint.hostname === 'api.deepseek.com') body.thinking = { type: 'disabled' };
  const response = await fetch(endpoint, { method: 'POST', headers: {
    Authorization: 'Bearer ' + key, 'Content-Type': 'application/json',
  }, body: JSON.stringify(body), signal: AbortSignal.timeout(45000), redirect: 'error' });
  if (!response.ok) throw new Error('Story API HTTP ' + response.status);
  const json = await response.json();
  const raw = json.choices?.[0]?.message?.content;
  if (typeof raw !== 'string') throw new Error('Missing story AI output');
  return JSON.parse(raw.trim().replace(/^`{3}(?:json)?\s*|\s*`{3}$/gi, ''));
}

const generatePrompt = [
  '为虚构角色聪音生成今天的虚拟日常。聪音喜欢写小说，有自己的生活。以下只有虚构事件和线索，没有真实玩家聊天。',
  '写 2 到 4 个有时间的先后事件，至少一个是朴素日常，偶尔延续已保留的旧线索。不要每天制造大事，不编造玩家参加过的事情。',
  '每个事件给分钟数 minute（北京时间 08:00 至 22:50，因此 480 至 1370）、简短 title、自然中文 detail，细节最多 120 字。',
  '只输出 JSON 对象 {"events":[{"minute":780,"title":"主题","detail":"发生的事及她的感受"}]}。',
].join('\n');
const reviewPrompt = [
  '现在回顾聪音今天发生的虚构生活事件，筛出几天后仍值得记住的事。',
  '优先选择让她印象深刻、改变计划、关系或作品、有明确后续的事情。普通吃饭、发呆、重复琐事和无后续的小插曲直接遗忘。',
  '只可从当天输入的 id 选择零至两个，最重要的排在前面。不要虚构、不必凑满，也不要选择旧条目。',
  '只输出 JSON 对象 {"keep":["YYYY-MM-DD-1"]}，没有值得记住的事件时输出 {"keep":[]}。',
].join('\n');

function readDay(result, day) {
  if (!Array.isArray(result?.events) || result.events.length < 2 || result.events.length > 4)
    throw new Error('Invalid daily story');
  const events = result.events.map(({ minute, title, detail } = {}, index) => {
    if (!Number.isInteger(minute) || minute < start || minute > cutoff - 10 || !text(title, 32) || !text(detail, 120))
      throw new Error('Invalid daily story event');
    return { id: day + '-' + (index + 1), minute, title: text(title, 32), detail: text(detail, 120) };
  });
  return { day, events: events.sort((left, right) => left.minute - right.minute) };
}

function pickMemories(result, pending) {
  const byId = new Map(pending.events.map(event => [event.id, event]));
  const keep = result?.keep;
  if (!Array.isArray(keep) || keep.length > 2 || new Set(keep).size !== keep.length ||
      keep.some(id => typeof id !== 'string' || !byId.has(id))) throw new Error('Invalid nightly review');
  return keep.map(id => {
    const event = byId.get(id);
    return { day: pending.day, title: event.title, detail: event.detail };
  });
}

function createLife({ folder, gameConfig, now = Date.now, request = complete, warn = console.warn }) {
  const stateFile = join(folder, 'state.json');
  const viewFile = join(folder, 'chat-context.json');
  const plansFile = join(folder, 'plans.json');
  const defaults = { version: 0, autoGenerate: true, shareProbability: 5, notes: {} };
  let updates = Promise.resolve();
  let busy = false, retryAfter = 0, lastView;
  const futureDays = at => Array.from({ length: 7 }, (_, i) => beijing(at + (i + 1) * 86400000).day);
  const visible = (prefs, at) => ({ version: prefs.version, autoGenerate: prefs.autoGenerate, shareProbability: prefs.shareProbability,
    days: futureDays(at).map(date => ({ date, note: prefs.notes[date] ?? '' })) });
  const preferences = async () => ({ ...defaults, ...await localFile(plansFile, defaults) });
  function updatePlans(work) {
    const change = updates.then(async () => {
      await mkdir(folder, { recursive: true });
      const current = await preferences();
      return work(current);
    });
    updates = change.catch(() => {});
    return change;
  }
  async function status() { return visible(await preferences(), now()); }
  function change(input) {
    return updatePlans(async current => {
      const at = now();
      if (input?.version !== current.version) return { conflict: true };
      const days = futureDays(at);
      const shareProbability = input.shareProbability === undefined ? current.shareProbability : input.shareProbability;
      if (typeof input.autoGenerate !== 'boolean' || !input.notes || Array.isArray(input.notes) ||
          !Number.isInteger(shareProbability) || shareProbability < 0 || shareProbability > 100 ||
          typeof input.notes !== 'object' || Object.keys(input.notes).some(date => !days.includes(date) ||
            typeof input.notes[date] !== 'string'))
        throw new TypeError('Invalid daily story settings');
      const today = beijing(at).day;
      const notes = current.notes[today] ? { [today]: current.notes[today] } : {};
      for (const date of days) {
        const note = input.notes[date] ?? '';
        if (note.trim()) notes[date] = note;
      }
      if (current.autoGenerate === input.autoGenerate && current.shareProbability === shareProbability &&
          JSON.stringify(current.notes) === JSON.stringify(notes))
        return visible(current, at);
      const next = { version: current.version + 1, autoGenerate: input.autoGenerate, shareProbability, notes };
      await atomic(plansFile, next);
      return visible(next, at);
    });
  }
  async function tick() {
    const at = now();
    if (busy) return;
    busy = true;
    try {
      await mkdir(folder, { recursive: true });
      const stamp = beijing(at);
      const state = await localFile(stateFile, { generated: '', reviewed: '', pending: null, memories: [] });
      const prefs = await preferences();
      let failed = false;
      try {
        if (at >= retryAfter && state.pending && (state.pending.day < stamp.day || stamp.minute >= cutoff)) {
          const events = state.pending.events.map(event => ({ ...event, detail: storyExcerpt(event.detail, 1500) }));
          const selection = await request(gameConfig, reviewPrompt, { date: state.pending.day, events });
          const chosen = pickMemories(selection, state.pending);
          const next = { ...state, reviewed: state.pending.day, pending: null, memories: [...chosen, ...state.memories].slice(0, 12) };
          await atomic(stateFile, next);
          Object.assign(state, next);
        }
        if (at >= retryAfter && !state.pending && state.generated !== stamp.day && stamp.minute >= start && stamp.minute < cutoff) {
          const plan = prefs.notes[stamp.day];
          if (plan || prefs.autoGenerate) {
            let pending;
            if (plan) {
              const headline = plan.split(/\r?\n/).find(line => line.trim());
              pending = { day: stamp.day, events: [{
                id: stamp.day + '-1', minute: start, title: text(headline, 32), detail: plan,
              }] };
            } else {
              const remembered = state.memories.slice(0, 5).map(item => ({ ...item, detail: storyExcerpt(item.detail, 320) }));
              const result = await request(gameConfig, generatePrompt, { date: stamp.day, remembered });
              pending = readDay(result, stamp.day);
            }
            const next = { ...state, generated: stamp.day, pending };
            await atomic(stateFile, next);
            Object.assign(state, next);
          }
        }
      } catch { failed = true; }
      const context = {
        day: stamp.day,
        shareProbability: prefs.shareProbability,
        recent: state.pending?.day === stamp.day && stamp.minute < cutoff
          ? state.pending.events.filter(event => event.minute <= stamp.minute).slice(-2)
            .map(({ title, detail }) => ({ title, detail: storyExcerpt(detail, 320) })) : [],
        memories: state.memories.slice(0, 3).map(item => ({ ...item, detail: storyExcerpt(item.detail, 320) })),
      };
      const version = JSON.stringify(context);
      if (version !== lastView) { await atomic(viewFile, context); lastView = version; }
      if (Object.keys(prefs.notes).some(date => date < stamp.day || date === state.generated)) {
        await updatePlans(async current => {
          const notes = Object.fromEntries(Object.entries(current.notes)
            .filter(([date]) => date >= stamp.day && date !== state.generated));
          if (Object.keys(notes).length !== Object.keys(current.notes).length)
            await atomic(plansFile, { ...current, notes, version: current.version + 1 });
        });
      }
      if (failed) {
        retryAfter = at + 10 * 60000;
        warn('Satone daily story or nightly review will retry in ten minutes.');
      }
    } catch {
      if (at >= retryAfter) warn('Satone daily story data could not be read or written.');
      retryAfter = at + 10 * 60000;
    } finally { busy = false; }
  }
  return { tick, status, change };
}

module.exports = { createLife };
