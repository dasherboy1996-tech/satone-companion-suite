'use strict';

const get = id => document.getElementById(id);
const pair = get('pair');
const pairForm = get('pair-form');
const token = get('token');
const pairError = get('pair-error');
const state = get('state');
const chatPane = get('chat-pane');
const messages = get('messages');
const thread = get('thread');
const older = get('older');
const jumpLatest = get('jump-latest');
const restore = get('restore');
const input = get('text');
const send = get('send');
const problem = get('problem');
const pictureInput = get('image-input');
const stickerInput = get('sticker-input');
const stickerPanel = get('sticker-panel');
const MAX_IMAGES = 4;
const MAX_IMAGE_BYTES = 1024 * 1024;
const MAX_STICKER_BYTES = 100 * 1024;
const STICKER_KEY = 'coopanion.phone.stickers.v1';
const IMAGE_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp', 'image/gif']);
const clock = new Intl.DateTimeFormat('zh-CN', { hour: '2-digit', minute: '2-digit' });
const roleNames = new Map([['primary', '主桌宠'], ['xiaobai', '桌宠甲'], ['wenzhao', '桌宠乙'], ['jimi', '桌宠丙'], ['satone', '聪音']]);
const rooms = new Map();
const isGroupSite = location.port === '8443';
function roomKey(path) {
  const id = path?.match(/^\/private\/([a-z]+)$/)?.[1];
  return isGroupSite && roleNames.has(id) ? id : 'group';
}
function getRoom(key) {
  if (!rooms.has(key)) rooms.set(key, {
    key, rows: new Map(), waiting: new Set(), withdrawn: new Set(),
    delivered: new Map(), discarded: new Set(), selected: [], ready: false, failures: 0,
    bot: 'Coopanion', phase: 'idle', paused: false, before: null, draft: '',
    text: '', scrollTop: 0, followLatest: true, connectionLabel: '正在连接 Coopanion', feedback: '',
  });
  return rooms.get(key);
}
let activeRoom = getRoom(roomKey(location.pathname));
let pairingTimer, nextSend = 1, signedIn = false, roster;
let memberAvatars = new Map();
let avatarsLoaded = false, avatarRequest;
let savedStickers = [];
try {
  const stored = JSON.parse(localStorage.getItem(STICKER_KEY) ?? '[]');
  if (Array.isArray(stored)) savedStickers = stored.filter(item => IMAGE_TYPES.has(item?.mime) &&
    typeof item.base64 === 'string' && item.base64.length <= Math.ceil(MAX_STICKER_BYTES / 3) * 4).slice(0, 12);
} catch { /* The web app can run without persistent browser storage. */ }

function label(text, room = activeRoom) {
  room.connectionLabel = text;
  if (room === activeRoom) state.textContent = text;
}

function feedback(text = '', room = activeRoom) {
  room.feedback = text;
  if (room === activeRoom) {
    problem.textContent = text;
    problem.hidden = !text;
  }
}

function groupAvailable() {
  return activeRoom.key === 'group' && groupChat.hasOnline();
}

function composerState() {
  const answering = !!input.dataset.ask;
  const { ready, outstanding, choosingImage, selected } = activeRoom;
  const satone = activeRoom.key === 'satone';
  const available = (ready && !(satone && activeRoom.phase === 'offline')) || (!answering && groupAvailable());
  const locked = !available || !!outstanding || choosingImage || (satone && ['model', 'voice', 'playback'].includes(activeRoom.phase));
  input.disabled = !available;
  send.disabled = locked || (!input.value.trim() && (answering || !selected.length));
  get('pick').disabled = locked || answering || selected.length >= (satone ? 1 : MAX_IMAGES);
  get('stickers').disabled = satone || locked;
  get('add-sticker').disabled = satone || locked || savedStickers.length >= 12;
  older.disabled = !ready;
}

function asDataUrl(image) { return 'data:' + image.mime + ';base64,' + image.base64; }

function thumbnail(image, url = asDataUrl(image)) {
  const picture = document.createElement('img');
  picture.src = url;
  picture.alt = image.name || '图片';
  return picture;
}

function smallButton(text, action) {
  const button = document.createElement('button');
  button.type = 'button';
  button.textContent = text;
  button.onclick = action;
  return button;
}

function renderPreviews() {
  const room = activeRoom;
  const { selected } = room;
  const previews = get('previews');
  const fragment = document.createDocumentFragment();
  selected.forEach((image, index) => {
    const tile = document.createElement('div');
    tile.className = 'preview';
    const remove = smallButton('×', () => {
      if (room.outstanding || room.choosingImage) return;
      selected.splice(index, 1);
      renderPreviews();
    });
    remove.className = 'remove-image';
    remove.ariaLabel = '移除图片';
    tile.append(thumbnail(image));
    tile.append(remove);
    fragment.append(tile);
  });
  previews.replaceChildren(fragment);
  previews.hidden = !selected.length;
  composerState();
}

function saveStickers(stickers) {
  try {
    localStorage.setItem(STICKER_KEY, JSON.stringify(stickers));
    savedStickers = stickers;
    renderStickers();
  } catch {
    feedback('浏览器无法保存表情包，请检查存储权限或空间。');
  }
}

function renderStickers() {
  const list = get('sticker-list');
  const fragment = document.createDocumentFragment();
  savedStickers.forEach((image, index) => {
    const tile = document.createElement('div');
    tile.className = 'sticker-tile';
    const use = smallButton('', () => {
      const { ready, outstanding, choosingImage, selected } = activeRoom;
      if ((!ready && !groupAvailable()) || outstanding || choosingImage || input.dataset.ask) return;
      if (selected.length >= MAX_IMAGES) return feedback('每条消息最多添加 4 张图片。');
      selected.push({ ...image, sticker: true });
      toggleStickers(false);
      renderPreviews();
    });
    use.append(thumbnail(image));
    const remove = smallButton('×', () => saveStickers(savedStickers.filter((_, i) => i !== index)));
    remove.className = 'remove-image';
    remove.ariaLabel = '删除表情包';
    tile.append(use);
    tile.append(remove);
    fragment.append(tile);
  });
  list.replaceChildren(fragment);
  composerState();
}

function toggleStickers(open) {
  stickerPanel.hidden = !open;
  get('stickers').setAttribute('aria-expanded', String(open));
  if (open) renderStickers();
}

function readPicture(file) {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(Error('读取图片失败。'));
    reader.readAsDataURL(file);
  });
}

function pictureFields(url, name) {
  const match = /^data:([^;]+);base64,(.+)$/.exec(url);
  if (!match || !IMAGE_TYPES.has(match[1])) return null;
  return { mime: match[1], base64: match[2], name };
}

function fits(image, limit) {
  if (!image) return false;
  const padding = image.base64.endsWith('==') ? 2 : image.base64.endsWith('=') ? 1 : 0;
  return image.base64.length / 4 * 3 - padding <= limit;
}

async function preparePicture(file, { dimension, limit, sticker, still }) {
  if (file.type === 'image/svg+xml' || file.size > 25 * 1024 * 1024) throw Error('请选择 25 MB 以内的照片或光栅图片。');
  const data = await readPicture(file);
  const original = pictureFields(data, file.name);
  if (fits(original, limit) && (!sticker || original.mime === 'image/gif') && (!still || original.mime !== 'image/gif')) return original;
  if (original?.mime === 'image/gif' && !still) throw Error('这张 GIF 超过大小限制，请选择更小的动图。');
  const img = new Image();
  img.src = data;
  try { await img.decode(); } catch { throw Error('无法读取这张图，请选 JPG、PNG、WebP 或 GIF。'); }
  const canvas = document.createElement('canvas');
  const ctx = canvas.getContext('2d');
  // Prefer WebP for transparent stickers. The fallback preserves alpha when WebP encoding is unavailable.
  let edge = dimension;
  for (let attempt = 0; attempt < 5; attempt++, edge = Math.floor(edge * 0.72)) {
    const scale = Math.min(1, edge / Math.max(img.naturalWidth, img.naturalHeight));
    canvas.width = Math.max(1, Math.round(img.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(img.naturalHeight * scale));
    ctx.drawImage(img, 0, 0, canvas.width, canvas.height);
    const type = sticker ? 'image/webp' : 'image/jpeg';
    const adapted = pictureFields(canvas.toDataURL(type, 0.83), file.name);
    if (fits(adapted, limit)) return adapted;
  }
  throw Error('图片压缩后仍过大，请选择更小的图片。');
}

async function selectImages(picker, sticker) {
  const room = activeRoom;
  const { ready, choosingImage, outstanding, selected } = room;
  const files = Array.from(picker.files ?? []);
  picker.value = '';
  if (!files.length || choosingImage || (!ready && !groupAvailable()) || outstanding) return;
  feedback();
  const satone = room.key === 'satone';
  const openSlots = (satone ? 1 : MAX_IMAGES) - selected.length;
  if (!sticker && files.length > openSlots) feedback(satone ? '聪音私聊每条最多添加一张图片。' : '每条消息最多添加 4 张图片。');
  room.choosingImage = true;
  composerState();
  try {
    for (const file of files.slice(0, sticker ? 1 : openSlots)) {
      const image = await preparePicture(file, sticker ?
        { dimension: 256, limit: MAX_STICKER_BYTES, sticker: true } :
        { dimension: 1600, limit: MAX_IMAGE_BYTES, sticker: false, still: satone });
      if (sticker) saveStickers([...savedStickers, image]);
      else selected.push(image);
    }
  } catch (error) {
    feedback(error.message, room);
  } finally {
    room.choosingImage = false;
    if (room === activeRoom) renderPreviews();
  }
}

function connectionState(room) {
  if (!room.ready) return;
  if (room.key === 'satone' && room.phase === 'offline') return label('请在电脑上打开游戏', room);
  if (room.key === 'satone' && room.phase === 'voice') return label('文字已到 · 语音合成中', room);
  if (room.key === 'satone' && room.phase === 'playback') return label('语音已就绪', room);
  if (room.paused) return label('Coopanion 已暂停', room);
  if (['delivering', 'model', 'tools', 'handoff'].includes(room.phase)) return label('正在回复', room);
  if (room.phase === 'backoff') return label('正在等待重试', room);
  label('已连接', room);
}

function updateName() {
  const title = activeRoom.key !== 'group' ? roleNames.get(activeRoom.key) + ' · 私聊' :
    isGroupSite ? '读作ai写作爱' : activeRoom.bot;
  get('name').textContent = title;
  get('avatar').textContent = Array.from(title.trim())[0] || 'C';
  document.title = isGroupSite ? title : title + ' · Coopanion';
}

function sendFrame(frame, payload) {
  const { ready, socket } = activeRoom;
  if (!ready || socket?.readyState !== WebSocket.OPEN) return false;
  try {
    socket.send(payload ?? JSON.stringify(frame));
    return true;
  } catch {
    feedback('连接中断，草稿已保留。');
    return false;
  }
}

function acceptRefs(refs, { withdrawn, rows, delivered }) {
  for (const cursor of refs?.withdrawn ?? []) {
    withdrawn.add(cursor);
    rows.delete(cursor);
  }
  for (const [cursor, at] of refs?.delivered ?? []) delivered.set(cursor, at);
}

function addItem({ withdrawn, waiting, rows }, item, pending = false) {
  if (!item || !Number.isSafeInteger(item.cursor) || withdrawn.has(item.cursor) ||
      !['user', 'say', 'ask', 'answer'].includes(item.kind)) return;
  if (pending) waiting.add(item.cursor);
  rows.set(item.cursor, item);
}

function optionNode(item) {
  const group = document.createElement('div');
  group.className = 'options';
  const options = (item.options ?? []).filter(text => typeof text === 'string');
  for (const [index, text] of options.entries()) {
    const button = document.createElement('button');
    button.type = 'button';
    button.disabled = item.askId === activeRoom.replyingTo;
    button.textContent = text;
    button.onclick = () => {
      if (sendFrame({ t: 'answer', askId: item.askId, index })) {
        activeRoom.replyingTo = item.askId;
        render();
      }
    };
    group.append(button);
  }
  if (item.own) {
    const button = document.createElement('button');
    button.type = 'button';
    button.textContent = '自定义回答';
    button.onclick = () => {
      input.placeholder = '输入给这条问题的回答…';
      input.dataset.ask = item.askId;
      composerState();
      input.focus();
    };
    group.append(button);
  }
  return group;
}

const renderedRows = new WeakMap();
let renderQueued = false;

function distanceFromLatest() {
  return messages.scrollHeight - messages.clientHeight - messages.scrollTop;
}

function syncLatest() {
  if (chatPane.hidden) return;
  if (activeRoom.followLatest) messages.scrollTop = Math.max(0, messages.scrollHeight - messages.clientHeight);
  jumpLatest.hidden = distanceFromLatest() <= 80;
}

messages.addEventListener('scroll', () => {
  if (chatPane.hidden) return;
  activeRoom.followLatest = distanceFromLatest() <= 80;
  jumpLatest.hidden = activeRoom.followLatest;
}, { passive: true });

jumpLatest.onclick = () => {
  activeRoom.followLatest = true;
  messages.focus({ preventScroll: true });
  syncLatest();
};

if (typeof ResizeObserver === 'function') {
  const chatSize = new ResizeObserver(syncLatest);
  chatSize.observe(messages);
  chatSize.observe(thread);
}
if (window.history && 'scrollRestoration' in window.history) window.history.scrollRestoration = 'manual';
window.addEventListener('pageshow', syncLatest);

function queueRender() {
  if (typeof window.requestAnimationFrame !== 'function') return render();
  if (renderQueued) return;
  renderQueued = true;
  window.requestAnimationFrame(() => {
    renderQueued = false;
    render();
  });
}

function chatAvatar(id, name, url) {
  const avatar = document.createElement('span');
  avatar.className = 'chat-member-avatar';
  avatar.dataset.member = id;
  avatar.setAttribute('aria-hidden', 'true');
  avatar.textContent = Array.from(name)[0];
  if (url) {
    const picture = document.createElement('img');
    picture.alt = '';
    picture.loading = 'lazy';
    picture.decoding = 'async';
    picture.onerror = () => picture.remove();
    picture.src = url;
    avatar.append(picture);
  }
  return avatar;
}

function render(scroll = 'keep') {
  const { key, rows, delivered, waiting, discarded, bot, openAsk, replyingTo, ready, before } = activeRoom;
  const nodes = [];
  const ordered = Array.from(rows.values()).sort((a, b) =>
    (delivered.get(a.cursor) ?? a.at ?? a.cursor) - (delivered.get(b.cursor) ?? b.at ?? b.cursor));
  const guestItems = key === 'group' ? groupChat.items() : [];
  const entries = [];
  let guestIndex = 0;
  for (const item of ordered) {
    while (guestIndex < guestItems.length && guestItems[guestIndex].ts <= item.ts) entries.push(guestItems[guestIndex++]);
    entries.push(item);
  }
  entries.push(...guestItems.slice(guestIndex));
  const questions = new Map(ordered.filter(item => item.kind === 'ask').map(item => [item.askId, item]));
  const recentStickers = key === 'satone' ? new Set(ordered.filter(item => item.kind === 'say' &&
    item.images?.some(image => image.mime === 'image/gif')).slice(-2).map(item => item.cursor)) : null;
  for (const item of entries) {
    const authorName = item.kind === 'say' || item.kind === 'ask' ?
      item.guestAuthor ?? item.authorName ?? (guestItems.length ? bot : '') : '';
    const authorId = item.guestId ?? item.authorId;
    const showAvatar = isGroupSite && authorName && roleNames.has(authorId);
    const avatarUrl = showAvatar ? memberAvatars.get(authorId) : undefined;
    const isWaiting = !item.guestAuthor && waiting.has(item.cursor);
    const isDiscarded = !item.guestAuthor && discarded.has(item.cursor);
    const showOptions = item.kind === 'ask' && item.askId === openAsk && ready;
    const answering = showOptions && item.askId === replyingTo;
    const answer = item.kind === 'answer' && !item.text && Number.isInteger(item.index) ?
      questions.get(item.askId)?.options?.[item.index] : undefined;
    const foldSticker = recentStickers && item.kind === 'say' && !recentStickers.has(item.cursor);
    const state = JSON.stringify([authorName, authorId, avatarUrl, isWaiting, isDiscarded, showOptions, answering, answer, foldSticker]);
    const existing = renderedRows.get(item);
    if (existing?.state === state) {
      nodes.push(existing.node);
      continue;
    }
    let text = item.text;
    if (item.kind === 'say') text = (item.beats ?? []).map(beat => beat.text).filter(Boolean).join('\n');
    if (item.kind === 'ask') text = item.question;
    if (answer !== undefined) text = answer;
    const pictures = Array.isArray(item.images) ? item.images.filter(image =>
      typeof image?.url === 'string' && (/^\/image\/[A-Za-z0-9_-]{43}$/.test(image.url) ||
        (key === 'satone' && /^\/satone-image\/[0-9a-f-]{36}$/.test(image.url)))) : [];
    if ((typeof text !== 'string' || !text) && !pictures.length) continue;
    const row = document.createElement('li');
    if (item.kind === 'user' || item.kind === 'answer') row.className = 'user';
    if (authorName) {
      const author = document.createElement('strong');
      author.className = 'chat-author';
      author.textContent = authorName;
      if (showAvatar) author.insertBefore(chatAvatar(authorId, authorName, avatarUrl), author.firstChild);
      row.append(author);
    }
    if (text) {
      const bubble = document.createElement('div');
      bubble.className = 'bubble';
      bubble.textContent = text;
      row.append(bubble);
    }
    if (pictures.length) {
      const gallery = document.createElement('div');
      gallery.className = 'chat-pictures';
      for (const image of pictures) {
        const link = document.createElement('a');
        link.href = image.url;
        link.target = '_blank';
        link.rel = 'noopener';
        const show = () => {
          const picture = thumbnail(image, image.url);
          picture.loading = 'lazy';
          picture.decoding = 'async';
          link.append(picture);
          return link;
        };
        if (foldSticker && image.mime === 'image/gif') {
          const reveal = smallButton('查看表情 · ' + (image.name || 'GIF'), () => reveal.replaceWith(show()));
          gallery.append(reveal);
        } else gallery.append(show());
      }
      row.append(gallery);
    }
    if (showOptions) row.append(optionNode(item));
    const voiceButton = typeof phoneVoiceButton === 'function' ? phoneVoiceButton(item.voiceId) : null;
    if (voiceButton) row.append(voiceButton);
    else if (key === 'satone' && (item.voiceState === 'pending' || item.voiceState === 'unavailable')) {
      const note = document.createElement('small');
      note.className = 'voice-note';
      note.textContent = item.voiceState === 'pending' ? '语音合成中…' : '本轮语音未生成';
      row.append(note);
    }
    const date = new Date(item.ts);
    const time = document.createElement('time');
    if (Number.isFinite(date.valueOf())) {
      time.dateTime = date.toISOString();
      time.textContent = clock.format(date);
    }
    if (isWaiting) time.textContent += ' · 排队中';
    if (isDiscarded) time.textContent += ' · 未送达';
    if (time.textContent) row.append(time);
    renderedRows.set(item, { state, node: row });
    nodes.push(row);
  }
  const wanted = new Set(nodes);
  for (const child of Array.from(thread.children)) {
    if (!wanted.has(child)) thread.removeChild(child);
  }
  nodes.forEach((node, index) => {
    const current = thread.children[index];
    if (current !== node) thread.insertBefore(node, current ?? null);
  });
  older.hidden = !before;
  if (scroll === 'bottom') activeRoom.followLatest = true;
  if (scroll !== 'none') syncLatest();
}

function received(frame, room) {
  const active = room === activeRoom;
  const { rows, waiting, withdrawn, delivered, discarded, selected } = room;
  const refresh = () => { if (active) queueRender(); };
  switch (frame.t) {
    case 'init':
      room.ready = true;
      room.failures = 0;
      rows.clear();
      withdrawn.clear();
      delivered.clear();
      discarded.clear();
      waiting.clear();
      for (const id of frame.pending ?? []) waiting.add(id);
      acceptRefs(frame.refs, room);
      for (const item of frame.items ?? []) addItem(room, item);
      room.openAsk = frame.askId;
      room.replyingTo = null;
      room.paused = frame.paused === true;
      room.phase = frame.phase?.state ?? 'idle';
      room.before = frame.more ? frame.before : null;
      room.bot = frame.bot || room.bot;
      room.followLatest = true;
      if (active) {
        if (input.dataset.ask !== room.openAsk) setAskInput(null);
        updateName();
        render('bottom');
        composerState();
      } else if (room.askInput !== room.openAsk) {
        room.askInput = null;
      }
      connectionState(room);
      return;
    case 'older': {
      acceptRefs(frame.refs, room);
      for (const item of frame.items ?? []) addItem(room, item);
      room.before = frame.more ? frame.before : null;
      if (active) {
        const oldHeight = messages.scrollHeight;
        render('none');
        messages.scrollTop += messages.scrollHeight - oldHeight;
        syncLatest();
        composerState();
      }
      return;
    }
    case 'item':
      addItem(room, frame.item, frame.pending === true);
      refresh();
      return;
    case 'settled':
      for (const cursor of frame.cursors ?? []) {
        waiting.delete(cursor);
        if (frame.outcome === 'discarded') discarded.add(cursor);
        if (Number.isSafeInteger(frame.at)) delivered.set(cursor, frame.at);
      }
      refresh();
      return;
    case 'withdrawn':
      waiting.delete(frame.cursor);
      withdrawn.add(frame.cursor);
      rows.delete(frame.cursor);
      refresh();
      return;
    case 'ask':
      room.openAsk = frame.askId;
      room.replyingTo = null;
      if (active) {
        if (input.dataset.ask !== room.openAsk) setAskInput(null);
        render();
        composerState();
      } else if (room.askInput !== room.openAsk) {
        room.askInput = null;
      }
      return;
    case 'sent':
    case 'rejected':
      if (room.key === 'group') groupChat.primaryReceipt(frame);
      if (frame.id !== room.outstanding?.id) return;
      clearTimeout(room.outstanding.timer);
      if (frame.t === 'sent') {
        if (active && input.value === room.outstanding.original) input.value = '';
        if (!active && room.text === room.outstanding.original) room.text = '';
        selected.length = 0;
      }
      if (frame.t === 'rejected') feedback(String(frame.reason ?? 'Coopanion 没有收下这条消息。'), room);
      room.outstanding = null;
      if (active) renderPreviews();
      return;
    case 'phase':
      room.phase = frame.phase?.state ?? 'idle';
      connectionState(room);
      if (active && room.key === 'satone') composerState();
      return;
    case 'paused':
      room.paused = frame.paused === true;
      connectionState(room);
      return;
    case 'bot':
      room.bot = frame.bot || room.bot;
      if (active) updateName();
      refresh();
      return;
    case 'draft':
      if (typeof frame.text === 'string' && frame.text) {
        room.draft = frame.text;
        if (active) restore.hidden = false;
      }
      return;
    case 'unavailable':
      label(room.key === 'satone' ? '聪音单聊暂不可用' : '请在电脑上打开 Coopanion', room);
      return;
    case 'direct-warning':
      feedback(frame.text, room);
      return;
  }
}

function selectChatView(view) {
  chatPane.hidden = view !== 'chat';
  get('dock').hidden = view !== 'chat';
  for (const tab of ['chat', 'moments']) {
    get(tab + '-tab').setAttribute('aria-pressed', String(tab === view));
    if (tab !== 'chat') get(tab + '-view').hidden = tab !== view;
  }
  if (view === 'chat') syncLatest();
}

function connect(room = activeRoom) {
  if (!signedIn || document.hidden || room.socket) return;
  clearTimeout(room.reconnectTimer);
  const path = room.key === 'group' ? '/chat' : '/chat/private/' + room.key;
  const next = new WebSocket('wss://' + location.host + path);
  room.socket = next;
  label(room.key === 'group' ? '正在连接 Coopanion' : '正在连接私聊', room);
  const watch = watchChatSocket(next, () => {
    disconnected();
    next.close();
  });
  room.socketWatch = watch;
  next.addEventListener('message', event => {
    if (room.socket !== next) return;
    try {
      const frame = JSON.parse(event.data);
      watch.received(frame.t);
      received(frame, room);
    } catch { feedback('收到无法读取的聊天数据。', room); }
  });
  function disconnected(event) {
    if (room.socket !== next) return;
    watch.clear();
    room.socket = undefined;
    room.socketWatch = undefined;
    room.ready = false;
    if (room.key === 'group') groupChat.primaryDisconnected();
    if (room.outstanding) {
      feedback('连接中断。请查看最新记录，确认该消息是否已发送。', room);
      clearTimeout(room.outstanding.timer);
      room.outstanding = null;
    }
    if (room === activeRoom) {
      queueRender();
      composerState();
    }
    if (event?.reason !== 'Coopanion unavailable') label('连接断开，正在重连', room);
    if (event?.code === 1006 && room === activeRoom) {
      void readSession().then(result => {
        if (!room.ready && signedIn && !result.ok) showPair();
      }, () => {});
    }
    if (signedIn && !document.hidden) {
      room.reconnectTimer = setTimeout(() => {
        if (room === activeRoom) connect(room);
      }, Math.min(6000, 500 * 2 ** Math.min(room.failures++, 4)));
    }
  }
  next.addEventListener('close', disconnected);
}

async function readSession() {
  const controller = new AbortController();
  const deadline = setTimeout(() => controller.abort(), 5000);
  try {
    const response = await fetch('/session', { cache: 'no-store', signal: controller.signal });
    if (!response.ok) throw Error('无法访问手机聊天桥。');
    return await response.json();
  } finally {
    clearTimeout(deadline);
  }
}

function showPair() {
  signedIn = false;
  for (const room of rooms.values()) {
    room.socketWatch?.clear();
    clearTimeout(room.reconnectTimer);
    clearTimeout(room.outstanding?.timer);
    const previous = room.socket;
    room.socket = undefined;
    previous?.close();
  }
  rooms.clear();
  avatarsLoaded = false;
  activeRoom = getRoom(roomKey(location.pathname));
  thread.replaceChildren();
  input.value = '';
  setAskInput(null);
  groupChat.stop();
  pair.hidden = false;
  selectChatView(null);
  get('views').hidden = true;
  get('conversation-tabs').hidden = true;
  label('等待配对');
}

function setAskInput(askId) {
  if (askId) input.dataset.ask = askId;
  else delete input.dataset.ask;
  input.placeholder = askId ? '输入给这条问题的回答…' : '输入消息…';
}

function selectRoom(key) {
  activeRoom.text = input.value;
  activeRoom.askInput = input.dataset.ask;
  activeRoom.scrollTop = messages.scrollTop;
  activeRoom = getRoom(key);
  input.value = activeRoom.text;
  setAskInput(activeRoom.askInput);
  restore.hidden = !activeRoom.draft;
  updateName();
  label(activeRoom.connectionLabel);
  feedback(activeRoom.feedback);
  get('views').hidden = key !== 'group';
  get('xingxi-open').hidden = key !== 'satone';
  get('companion-open').hidden = key !== 'satone';
  if (key !== 'satone' && get('xingxi-dialog').open) get('xingxi-dialog').close();
  if (key !== 'satone' && get('companion-dialog').open) get('companion-dialog').close();
  const tabs = get('conversation-tabs');
  tabs.querySelector('[aria-current="page"]')?.removeAttribute?.('aria-current');
  tabs.querySelector('[data-room="' + key + '"]')?.setAttribute('aria-current', 'page');
  selectChatView('chat');
  get('group-controls').hidden = !isGroupSite || key !== 'group';
  if (isGroupSite && key === 'group') groupChat.start(() => {
    if (activeRoom.key === 'group') queueRender();
  }, () => {
    if (activeRoom.key === 'group') composerState();
  }, roster);
  toggleStickers(false);
  renderPreviews();
  render('none');
  messages.scrollTop = activeRoom.scrollTop;
  syncLatest();
  connect();
  if (key !== 'satone') loadMemberAvatars();
}

function setMemberAvatars(avatars) {
  memberAvatars = new Map(Object.entries(avatars ?? {}).filter(([id, url]) =>
    roleNames.has(id) && typeof url === 'string' &&
    new RegExp('^/avatar/' + id + '\\?v=[a-f0-9]{16}$').test(url)));
}

function showChat({ members, avatars }) {
  setMemberAvatars(avatars);
  avatarsLoaded = avatars !== undefined;
  signedIn = true;
  roster = members;
  pair.hidden = true;
  get('conversation-tabs').hidden = !isGroupSite;
  selectRoom(roomKey(location.pathname));
}

function loadMemberAvatars() {
  if (!isGroupSite || !signedIn || avatarsLoaded || avatarRequest) return;
  avatarRequest = readSession().then(result => {
    if (!signedIn || !result.ok) return;
    setMemberAvatars(result.avatars);
    avatarsLoaded = true;
    queueRender();
  }, () => {}).finally(() => { avatarRequest = null; });
}

get('conversation-tabs').addEventListener('click', event => {
  const key = event.target.closest?.('a[data-room]')?.dataset.room;
  if (!signedIn || !isGroupSite || !key || (key !== 'group' && !roleNames.has(key)) ||
      !window.history?.pushState || event.button || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  if (key !== activeRoom.key) window.history.pushState(null, '', key === 'group' ? '/' : '/private/' + key);
  selectRoom(key);
});
window.addEventListener('popstate', () => { if (signedIn) selectRoom(roomKey(location.pathname)); });

{
  const dialog = get('companion-dialog');
  const audio = get('companion-music');
  const proactive = get('companion-proactive');
  const recognize = get('companion-recognize');
  const track = get('companion-track');
  let timer, loading = false;
  async function companionState(change) {
    if (loading || !dialog.open) return;
    loading = true;
    try {
      const res = await fetch('/satone-companion', change ? {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(change),
      } : { cache: 'no-store' });
      if (!res.ok) throw new Error();
      const value = await res.json();
      audio.checked = value.music;
      proactive.checked = value.enabled;
      recognize.disabled = !value.online || !value.music || !value.game || ['fingerprinting', 'matching'].includes(value.phase);
      track.textContent = !value.game ? '等待电脑游戏上线。' : !value.available ? '识曲组件暂不可用。' :
        value.track ? value.track.title + (value.track.artist ? ' · ' + value.track.artist : '') +
          (value.track.source === 'shazam' ? '（Shazam 声纹）' : '（播放器标签）') :
          ['fingerprinting', 'matching'].includes(value.phase) ? '正在识曲…' :
            value.phase === 'no-match' ? '这次没有匹配到歌曲。' :
              value.online ? '等待歌曲，可手动识别。' : '仅使用本机播放器信息。';
    } catch { track.textContent = '暂时无法连接陪伴设置。'; }
    finally { loading = false; }
  }
  get('companion-open').onclick = () => {
    if (!dialog.open) dialog.showModal();
    void companionState();
    clearInterval(timer);
    timer = setInterval(() => void companionState(), 3500);
  };
  dialog.addEventListener('close', () => clearInterval(timer));
  proactive.onchange = () => void companionState({ enabled: proactive.checked });
  audio.onchange = () => void companionState({ music: audio.checked });
  recognize.onclick = () => void companionState({ recognize: true });
}

get('xingxi-open').onclick = async () => {
  const dialog = get('xingxi-dialog');
  const status = get('xingxi-status');
  const body = get('xingxi-body');
  body.replaceChildren();
  status.textContent = '正在读取聪音的档案…';
  if (!dialog.open) dialog.showModal();
  try {
    const response = await fetch('/satone-xingxi', { cache: 'no-store' });
    if (!response.ok) throw new Error();
    const archive = await response.json();
    const schedule = String(archive.hour).padStart(2, '0') + ':' + String(archive.minute).padStart(2, '0');
    status.textContent = !archive.enabled ? '每日整理已暂停。' : '每天 ' + schedule + ' 整理（中国时间）。' +
      (archive.last ? '上次整理：' + archive.last : '等待首次整理。');
    for (const [title, rows] of [
      ['最近笔记', archive.diaries.map(row => row.date + ' · ' + row.text)],
      ['重要记忆', archive.memories.filter(row => row.kind === 'important').map(row => row.text)],
      ['近期记忆', archive.memories.filter(row => row.kind === 'ordinary').map(row => row.text)],
    ]) {
      const heading = document.createElement('h3');
      heading.textContent = title;
      const list = document.createElement('ul');
      for (const line of rows.length ? rows : ['暂无记录']) {
        const item = document.createElement('li');
        item.textContent = line;
        list.append(item);
      }
      body.append(heading, list);
    }
  } catch { status.textContent = '无法读取聪音的星汐，请稍后重试。'; }
};

pairForm.addEventListener('submit', async event => {
  event.preventDefault();
  const button = pairForm.querySelector('button');
  button.disabled = true;
  pairError.textContent = '';
  try {
    const response = await fetch('/session', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ token: token.value.trim() }),
    });
    const result = await response.json();
    if (!response.ok || !result.ok) throw Error(result.error ?? '配对失败。');
    token.value = '';
    showChat(result);
  } catch (error) {
    pairError.textContent = error.message;
  } finally {
    button.disabled = false;
  }
});

get('composer').addEventListener('submit', event => {
  event.preventDefault();
  const room = activeRoom;
  const { selected, outstanding, choosingImage, openAsk } = room;
  const original = input.value;
  const text = original.trim();
  if (outstanding || choosingImage || (!text && !selected.length)) return;
  feedback();
  const askId = input.dataset.ask;
  if (askId && askId === openAsk && text && sendFrame({ t: 'answer', askId, text })) {
    room.replyingTo = askId;
    input.value = '';
    delete input.dataset.ask;
    input.placeholder = '输入消息…';
    render();
  } else if (!askId) {
    const id = nextSend++;
    const command = { t: 'send', id, text, ...(selected.length ? { images: selected.slice() } : {}) };
    const payload = JSON.stringify(command);
    const sentToPrimary = sendFrame(command, payload);
    if (room.key === 'group' && groupChat.wantsCopy()) {
      if (groupChat.send(command, payload, sentToPrimary)) {
        input.value = '';
        selected.length = 0;
        renderPreviews();
      } else {
        feedback('暂时没有可发送的群成员，草稿已保留。');
      }
    } else if (sentToPrimary) {
      const timer = setTimeout(() => {
        room.outstanding = null;
        feedback('暂未收到回执，草稿已保留。请先查看聊天记录再重发。', room);
        if (room === activeRoom) composerState();
      }, 10000);
      room.outstanding = { id, original, timer };
    }
  }
  composerState();
});

input.addEventListener('input', composerState);
get('pick').onclick = () => pictureInput.click();
get('stickers').onclick = () => toggleStickers(stickerPanel.hidden);
get('add-sticker').onclick = () => stickerInput.click();
pictureInput.addEventListener('change', () => void selectImages(pictureInput, false));
stickerInput.addEventListener('change', () => void selectImages(stickerInput, true));
for (const emoji of ['😀', '🥰', '😂', '😊', '😭', '🥺', '😳', '👍', '❤️', '✨', '🎉', '💤']) {
  get('emoji-list').append(smallButton(emoji, () => {
    if (input.value.length + emoji.length <= input.maxLength) input.value += emoji;
    toggleStickers(false);
    composerState();
    input.focus();
  }));
}
older.onclick = () => {
  const { before } = activeRoom;
  if (before && sendFrame({ t: 'more', before })) older.disabled = true;
};
restore.onclick = () => {
  if (input.value.trim()) return feedback('请先发送或清空输入框，再继续编辑桌面草稿。');
  input.value = activeRoom.draft;
  activeRoom.draft = '';
  restore.hidden = true;
  composerState();
  input.focus();
};

function resumeChat() {
  if (document.hidden) return;
  if (activeRoom.socket) activeRoom.socketWatch.check();
  else connect();
}
document.addEventListener('visibilitychange', resumeChat);
window.addEventListener('online', resumeChat);
if (window.visualViewport) {
  function resize() {
    document.documentElement.style.setProperty('--usable-height', window.visualViewport.height + 'px');
  }
  window.visualViewport.addEventListener('resize', resize);
  resize();
}
function checkPairing() {
  clearTimeout(pairingTimer);
  void readSession().then(result => {
    if (result.ok) showChat(result);
    else showPair();
  }, () => {
    label('暂时无法连接电脑，正在重试');
    pairingTimer = setTimeout(checkPairing, 1500);
  });
}
function startChat() {
  const boot = document.querySelector('meta[name="coopanion-paired"]')?.content;
  if (boot) {
    try {
      const session = JSON.parse(new TextDecoder().decode(Uint8Array.from(atob(boot), char => char.charCodeAt(0))));
      if (session.ok) {
        showChat(session);
        return;
      }
    } catch { /* Fall back to the ordinary session check. */ }
  }
  checkPairing();
}
if (isGroupSite) updateName();
startChat();
