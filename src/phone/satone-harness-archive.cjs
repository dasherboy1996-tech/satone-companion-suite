'use strict';

const { randomUUID } = require('node:crypto');
const { mkdir, readFile, readdir, rename, unlink, writeFile } = require('node:fs/promises');
const { dirname, join, resolve } = require('node:path');

const chapters = '一二三四五六七八';
const chapterNames = ['我是谁', '我们怎么走到今天', '搭档是谁', '平常的日子', '说好的事', '我的世界', '变化', '原句'];
const diaryName = /^\d{4}-\d{2}-\d{2}\.md$/;
const datePattern = /^\d{4}-\d{2}-\d{2}$/;
const heading = /^(## ([一二三四五六七八])[、.．｜|·:：—-][^\r\n]*\r?\n)/gm;

async function optionalRead(file) {
  try { return await readFile(file, 'utf8'); }
  catch (error) { if (error.code !== 'ENOENT') throw error; return ''; }
}

async function writeChanged(file, previous, next) {
  if (previous === next) return false;
  const temporary = file + '.' + randomUUID() + '.tmp';
  await mkdir(dirname(file), { recursive: true });
  try {
    await writeFile(temporary, next, 'utf8');
    await rename(temporary, file);
  } finally {
    await unlink(temporary).catch(error => { if (error.code !== 'ENOENT') throw error; });
  }
  return true;
}

function markers(section) {
  return ['<!-- satone-auto:' + section + ' -->', '<!-- /satone-auto:' + section + ' -->'];
}

function withoutBlock(body, section) {
  const [start, end] = markers(section);
  const a = body.indexOf(start);
  if (a === -1) return body;
  const b = body.indexOf(end, a + start.length);
  if (b === -1) throw new Error('Satone archive section is incomplete');
  const after = body.slice(b + end.length).replace(/^\r?\n/, '');
  return body.slice(0, a) + after;
}

function withBlock(body, section, content) {
  if (!content) return body;
  const newline = body.includes('\r\n') ? '\r\n' : '\n';
  const separator = body.endsWith(newline + newline) || !body ? '' : body.endsWith(newline) ? newline : newline + newline;
  return body + separator + [markers(section)[0], content, markers(section)[1], ''].join(newline);
}

function markdown(text) {
  return text.replace(/[\u0000-\u001f\u007f]+/g, ' ').trim().replace(/([\\`*_\[\]<>])/g, '\\$1');
}

function mergeCard(previous, records) {
  const card = previous || '# 聪音的记忆卡\n\n';
  const parts = card.split(heading);
  const found = new Set();
  for (let i = 1; i < parts.length; i += 3) {
    const number = chapters.indexOf(parts[i + 1]) + 1;
    found.add(number);
    parts[i + 2] = mergeChapter(parts[i + 2], number, records);
  }
  let result = parts.filter((_, index) => index % 3 !== 2).join('');
  for (let number = 2; number <= chapters.length; number++) {
    if (found.has(number)) continue;
    const chapter = mergeChapter('', number, records);
    if (chapter) result += '\n## ' + chapters[number - 1] + '｜' + chapterNames[number - 1] + '\n\n' + chapter;
  }
  return result;
}

function mergeChapter(body, number, records) {
  const section = 'card-' + number;
  const manual = withoutBlock(body, section);
  const newline = body.includes('\r\n') ? '\r\n' : '\n';
  const entries = records.filter(row => row.chapter === number && row.kind === 'important' &&
    typeof row.text === 'string' && row.text.trim() && datePattern.test(row.date) && !manual.includes(markdown(row.text)));
  return withBlock(manual, section, entries.map(row =>
    '### ' + row.date + ' · ' + markdown(row.text.slice(0, 32)) + (row.text.length > 32 ? '…' : '') +
      newline + newline + row.date + ' · ' + markdown(row.text)
  ).join(newline + newline));
}

function mergeDiary(previous, name, note) {
  if (!note) return previous;
  const date = name.slice(0, 10);
  const month = date.slice(0, 7);
  const source = previous || '# ' + date + '\n\n## ' + month + '\n\n';
  const manual = withoutBlock(source, 'diary');
  const monthly = new RegExp('^##[ \\t]+' + month + '[ \\t]*\\r?$', 'm').test(manual);
  const content = monthly ? '- **' + date.slice(5) + '**：' + note : note;
  return withBlock(manual, 'diary', content);
}

async function syncHarnessArchive(source, archive) {
  if (resolve(source).toLowerCase() === resolve(archive).toLowerCase())
    throw new Error('Satone phone and Harness archives must use different paths');
  const raw = await optionalRead(join(source, 'auto-memory.json'));
  if (!raw) return null;
  const { records } = JSON.parse(raw.replace(/^\uFEFF/, ''));
  if (!Array.isArray(records)) throw new Error('Satone memory is invalid');
  const cardFile = join(archive, '记忆卡.md');
  const existingCard = await optionalRead(cardFile);
  const cardChanged = await writeChanged(cardFile, existingCard, mergeCard(existingCard, records));
  const sourceDiary = join(source, '日记');
  const names = await readdir(sourceDiary).catch(error => { if (error.code === 'ENOENT') return []; throw error; });
  let diariesChanged = 0;
  for (const name of names.filter(name => diaryName.test(name))) {
    const canonical = await optionalRead(join(sourceDiary, name));
    const note = canonical.replace(/^\uFEFF/, '').split(/\r?\n/).slice(1).join(' ').trim();
    if (!note) continue;
    const file = join(archive, '日记', name);
    const previous = await optionalRead(file);
    if (await writeChanged(file, previous, mergeDiary(previous, name, note))) diariesChanged++;
  }
  return { cardChanged, diariesChanged, important: records.filter(row => row.kind === 'important').length };
}

if (require.main === module) {
  const [source, archive] = process.argv.slice(2);
  if (!source || !archive) process.exitCode = 2;
  else syncHarnessArchive(source, archive).then(result => console.log(JSON.stringify(result))).catch(error => {
    console.error('Satone archive sync failed: ' + (error.code || error.name));
    process.exitCode = 1;
  });
}

module.exports = { syncHarnessArchive };
