'use strict';

const { spawn } = require('node:child_process');
const { readFileSync } = require('node:fs');
const { readFile, writeFile, rename } = require('node:fs/promises');
const { join } = require('node:path');
const { pathToFileURL } = require('node:url');

const minute = 60000;
const usableState = (state, time) => state && Math.abs(time - Number(state.at)) < 8500;
const allowsMusic = state => state?.inCall === true ? state.callMusic === true : state?.allow === true;
const scenes = { Desk: '书桌', Bed: '床边', Stairs: '楼梯' };
const clean = value => typeof value === 'string' ? value.replace(/[\u0000-\u001f]/g, ' ').trim().slice(0, 120) : '';
const read = async (file, fallback = null) => {
  try { return JSON.parse((await readFile(file, 'utf8')).replace(/^\uFEFF/, '')); }
  catch { return fallback; }
};

function createCompanion({ relay, game, pet, extension, chat, now = Date.now,
  run = spawn, load = async path => import(pathToFileURL(path).href) }) {
  const preferencePath = join(relay, 'companion-prefs.json');
  const trackPath = join(relay, 'current-song.json');
  const statePath = join(relay, 'companion-state.json');
  let enabled = true, musicEnabled = true, song, capture, captureRetry = 0, captureFrame = Buffer.alloc(640), captureUsed = 0, sceneSound;
  let running = false, delivering = false, state, songKey = '', sceneKey, sceneCandidate, songCandidate, lastAudio = 0;
  let lastTalk = now(), nextIdle = now() + 20 * minute, nextSpeech = now() + 15000, lastPublished = '';
  let manual = false, latest, changing = Promise.resolve(), quiet = false;
  let playerTrackKey = '', verifiedTrack = null;
  const config = (async () => {
    const prefs = await read(preferencePath, {});
    enabled = prefs.enabled !== false;
    musicEnabled = prefs.music !== false;
    const saved = await read(join(relay, 'companion-last.json'), {});
    if (Number.isFinite(saved.lastAttempt) && saved.lastAttempt <= now())
      nextSpeech = Math.max(nextSpeech, saved.lastAttempt + 3 * minute);
    lastPublished = clean(saved.lastPublished);
    try {
      const [{ SongWatch }, { AudioScene }] = await Promise.all([
        load(join(extension, 'music', 'song-watch.js')), load(join(extension, 'audio-scene.js')),
      ]);
      sceneSound = new AudioScene();
      song = new SongWatch({ dataDir: pet, active: () => !!state?.online && musicEnabled,
        idle: () => false, micBusy: () => true, scene: () => sceneSound.describe(), deliver: () => {},
        changed: observeTrack });
    } catch (error) { console.warn('Satone music extension unavailable: ' + (error.code || error.name)); }
  })();

  function observeTrack() {
    if (!song) return;
    const metadata = song.metadataTrack;
    const key = metadata?.title ? clean(metadata.title) + '\n' + clean(metadata.artist) : '';
    if (key !== playerTrackKey) {
      playerTrackKey = key;
      verifiedTrack = null;
      captureUsed = 0;
      lastAudio = 0;
      if (key && song.enabled && song.online && song.autoPending) {
        // Keep the new player label visible. Reuse the desktop watcher's fresh
        // buffer and cooldown, including its cancellation of the previous match.
        song.manualPending = true;
      }
    }
    const matched = song.status().track;
    if (song.online && matched?.source === 'shazam') verifiedTrack = matched;
  }

  function stopCapture() {
    const process = capture;
    capture = null;
    captureUsed = 0;
    if (process) process.kill();
  }

  function startCapture() {
    if (capture || now() < captureRetry) return;
    try {
      const process = run(join(extension, 'audio', 'Loopback.exe'), ['--parent-pid', String(global.process.pid)],
        { windowsHide: true, stdio: ['ignore', 'pipe', 'ignore'] });
      capture = process;
      let nextGateRead = 0, captureAllowed = false;
      const end = () => {
        if (capture !== process) return;
        capture = null;
        captureRetry = now() + 10000;
        captureUsed = 0;
      };
      process.on('error', end);
      process.on('exit', end);
      process.stdout.on('data', bytes => {
        if (capture !== process) return;
        const t = now();
        if (t >= nextGateRead) {
          nextGateRead = t + 250;
          try {
            const live = JSON.parse(readFileSync(statePath, 'utf8').replace(/^\uFEFF/, ''));
            captureAllowed = usableState(live, t) && allowsMusic(live);
          } catch { captureAllowed = false; }
        }
        if (!captureAllowed || chat.busy()) {
          captureUsed = 0;
          song.count = song.writeAt = 0;
          return;
        }
        for (let at = 0; at < bytes.length;) {
          const count = Math.min(bytes.length - at, captureFrame.length - captureUsed);
          bytes.copy(captureFrame, captureUsed, at, at + count);
          captureUsed += count;
          at += count;
          if (captureUsed < captureFrame.length) continue;
          const { db } = sceneSound.frame(new Int16Array(captureFrame.buffer, captureFrame.byteOffset, 320));
          song.feed(captureFrame, db);
          if (db > -45) lastAudio = now();
          captureUsed = 0;
        }
      });
    } catch { captureRetry = now() + 10000; }
  }

  async function write(path, value) {
    const tmp = path + '.companion-tmp';
    await writeFile(tmp, JSON.stringify(value), 'utf8');
    await rename(tmp, path);
  }

  async function refreshMusic() {
    if (!song) return;
    const cfg = await read(join(pet, 'music-watch.json'), {});
    const audio = await read(join(pet, 'system-audio.json'), {});
    const allowedOnline = cfg.enabled === true && cfg.online === true &&
      cfg.consent === 'shazam-fingerprint-v1' && audio.enabled === true;
    if (song.online && !allowedOnline) {
      song.abort?.abort();
      song.manualPending = false;
      song.autoPending = false;
      song.count = song.writeAt = 0;
      verifiedTrack = null;
    }
    song.online = allowedOnline;
    song.enabled = musicEnabled && !!state?.online;
    if (song.enabled) song.start();
    else if (song.timer) song.stop();
    observeTrack();
    const matched = verifiedTrack && now() - verifiedTrack.matchedAt < 2 * minute ? verifiedTrack : null;
    const raw = song.status().track;
    const track = matched || (raw?.source === 'shazam' ? null : raw) || song.metadataTrack;
    const reliable = track && (track.source !== 'windows-media' || track.mediaKind === 'Music');
    const needsFingerprint = song.online && song.enabled && (manual || song.manualPending ||
      (!reliable && (song.autoPending || now() - song.lastAttempt >= 90000)));
    if (needsFingerprint) {
      if (!reliable && !song.busy && now() - song.lastAttempt >= 90000 && !song.autoPending) song.manualPending = true;
      if (allowsMusic(state) && !chat.busy()) startCapture();
    } else stopCapture();
    manual = false;
    const fresh = track && (track.source !== 'windows-media' || track.mediaKind === 'Music') &&
      (track.source !== 'shazam' || now() - track.matchedAt < 2 * minute);
    const current = fresh ? { title: clean(track.title), artist: clean(track.artist), source: track.source } : null;
    const key = current ? playerTrackKey || current.title + '\n' + current.artist : '';
    const data = current && { ...current, ...(now() - lastAudio < 12000 ? { observation: sceneSound.describe().slice(0, 250) } : {}) };
    if (key !== songKey) {
      songKey = key;
      songCandidate = current ? { at: now(), data } : null;
    } else if (songCandidate && data) songCandidate.data = data;
    if (current || latest) await write(trackPath, current ? { ...current, at: now() } : { at: 0 });
    latest = current;
  }

  async function tick() {
    if (running) return;
    running = true;
    try {
      await config;
      const t = now();
      state = await read(statePath);
      state = usableState(state, t) ? { ...state, online: true } : null;
      const snap = await read(join(game, 'BepInEx', 'satone-game-state.json'));
      quiet = Boolean(snap?.pomodoro?.status && snap.pomodoro.status !== '未开始');
      await refreshMusic();
      if (!state) { sceneKey = null; sceneCandidate = songCandidate = null; return; }
      const activity = Math.max(Number(state.playerAt) || 0, chat.lastUser() || 0);
      if (activity > lastTalk && activity <= t) {
        lastTalk = activity;
        nextIdle = activity + 20 * minute;
      }
      const location = scenes[state.location];
      const scenery = !snap?.scenery?.partial && Array.isArray(snap?.scenery?.activeWindowLayers) ?
        snap.scenery.activeWindowLayers.map(clean).filter(Boolean).sort().slice(0, 6) : [];
      const data = location && { location, scenery };
      const key = data && JSON.stringify(data);
      if (key && key !== sceneKey) {
        if (sceneKey) sceneCandidate = { at: t, data };
        sceneKey = key;
      }
      if (sceneCandidate && t - sceneCandidate.at > 2 * minute) sceneCandidate = null;
      if (songCandidate && t - songCandidate.at > 2 * minute) songCandidate = null;
      const inCall = state.inCall === true;
      if (!enabled || delivering || quiet || !allowsMusic(state) || chat.busy() || t < nextSpeech ||
        t - lastTalk < (inCall ? 12000 : 35000)) return;
      let event;
      const checkingSong = song?.online && (song.manualPending || song.busy);
      if (songCandidate && t - songCandidate.at >= (checkingSong ? 20000 : 3500)) {
        event = { kind: 'music', data: songCandidate.data };
        songCandidate = null;
      } else if (!inCall && sceneCandidate && t - sceneCandidate.at >= 9000) {
        event = { kind: 'scene', data: sceneCandidate.data };
        sceneCandidate = null;
      } else if (!inCall && t >= nextIdle) {
        event = { kind: 'quiet', data: { minutes: Math.floor((t - lastTalk) / minute), ...data } };
        nextIdle = t + 30 * minute;
      }
      if (!event) return;
      nextSpeech = t + 3 * minute;
      delivering = true;
      const save = () => write(join(relay, 'companion-last.json'), { lastAttempt: t, lastPublished });
      await save();
      void Promise.resolve(chat.proactive({ ...event, previous: lastPublished }))
        .then(text => { if (text) { lastPublished = clean(text); nextIdle = Math.max(nextIdle, now() + 25 * minute); } return save(); })
        .catch(() => {}).finally(() => { delivering = false; });
    } catch (error) {
      delivering = false;
      console.warn('Satone companion tick failed: ' + (error.code || error.name));
    } finally { running = false; }
  }

  async function status() {
    await config;
    return { ok: true, enabled, music: musicEnabled, online: !!song?.online, track: latest,
      phase: song?.status().phase || 'off', available: !!song, game: !!state };
  }

  async function change(input) {
    const apply = async () => {
      await config;
      if (typeof input?.enabled === 'boolean') enabled = input.enabled;
      if (typeof input?.music === 'boolean') musicEnabled = input.music;
      if (typeof input?.enabled === 'boolean' || typeof input?.music === 'boolean')
        await write(preferencePath, { enabled, music: musicEnabled });
      if (input?.recognize === true && song?.enabled && song.online && state?.online) {
        manual = true;
        song.requestFresh();
      }
      await tick();
      return status();
    };
    const next = changing.then(apply);
    changing = next.catch(() => {});
    return next;
  }

  return { tick, status, change };
}

module.exports = { createCompanion };
