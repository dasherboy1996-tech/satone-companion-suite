'use strict';

const assert = require('node:assert/strict');
const { mkdtemp, mkdir, writeFile, readFile, rm } = require('node:fs/promises');
const { tmpdir } = require('node:os');
const { dirname, join, basename, resolve } = require('node:path');
const { pathToFileURL } = require('node:url');
const { createXingxi, applyDigest } = require('./satone-xingxi.cjs');

async function test() {
  const root = await mkdtemp(join(tmpdir(), 'satone-xingxi-test-'));
  try {
    const ts = Date.parse('2026-12-02T01:59:00Z');
    const archive = join(root, 'archive');
    const harnessArchive = join(root, 'harness-archive');
    const relay = join(root, 'relay');
    const gameConfig = join(root, 'game.cfg');
    await mkdir(archive);
    await mkdir(relay);
    await writeFile(gameConfig, 'API_Key = test-key\nAPI_URL = https://api.deepseek.com/chat/completions\n');
    await mkdir(join(harnessArchive, '日记'), { recursive: true });
    const harnessCard = join(harnessArchive, '记忆卡.md');
    const harnessDiary = join(harnessArchive, '日记', '2026-12-02.md');
    await writeFile(harnessCard, '# 聪音\n\n## 三｜搭档是谁\n\n### 原有记录\n\n保留手写正文。\n');
    await writeFile(harnessDiary, '# 2026-12-02\n\n## 2026-12\n\n- **12-02**：旧日记。\n');
    await writeFile(join(archive, 'config.json'), JSON.stringify({ enabled: true, hour: 10, minute: 0, gameConfig, harnessArchive }));
    const writeHistory = rows => writeFile(join(relay, 'phone-history.json'), JSON.stringify(rows));
    await writeHistory([
      { ts: ts - 1000, kind: 'user', text: '我喜欢雨声' },
      { ts, kind: 'say', beats: [{ text: '那就听雨。' }] },
      { ts, kind: 'user', text: '图片内容', images: [{}] },
      { ts, kind: 'say', beats: [{ text: '图片分析。' }] },
      { ts, kind: 'user', text: '我的密码是123' },
    ]);
    let count = 0;
    function digest(_config, home, { prompt }) {
      assert.equal(dirname(home), join(archive, 'harness'));
      assert.ok(prompt.includes('我喜欢雨声'));
      assert.ok(!prompt.includes('图片内容') && !prompt.includes('图片分析') && !prompt.includes('123'));
      count++;
      return { note: '你说喜欢雨声。', memories: [
        { text: '喜欢雨声', kind: 'important', chapter: 3 },
        { text: '聊过窗边的灯', kind: 'ordinary', chapter: 4 },
      ] };
    }
    const app = createXingxi(archive, relay, { digest });
    await app.tick(new Date(ts));
    assert.equal(count, 0);
    await app.tick(new Date(ts + 60000));
    const firstCard = await readFile(harnessCard, 'utf8');
    const firstDiary = await readFile(harnessDiary, 'utf8');
    assert.match(firstCard, /保留手写正文/);
    assert.match(firstCard, /喜欢雨声/);
    assert.doesNotMatch(firstCard, /窗边的灯/);
    assert.match(firstDiary, /旧日记/);
    assert.match(firstDiary, /你说喜欢雨声/);
    await createXingxi(archive, relay, { digest }).tick(new Date(ts + 120000));
    assert.equal(await readFile(harnessCard, 'utf8'), firstCard);
    assert.equal(await readFile(harnessDiary, 'utf8'), firstDiary);
    assert.equal(count, 1);
    const state = JSON.parse(await readFile(join(archive, 'auto-memory.json'), 'utf8'));
    assert.equal(state.date, '2026-12-02');
    assert.equal(state.records.length, 2);
    assert.equal(applyDigest(state.records, {}, '2026-12-09').length, 1);
    assert.match(await readFile(join(archive, '记忆卡.md'), 'utf8'), /喜欢雨声/);
    assert.doesNotMatch(await readFile(join(archive, '记忆卡.md'), 'utf8'), /窗边的灯/);
    assert.equal((await app.read()).diaries[0].text, '你说喜欢雨声。');
    if (process.argv[2]) {
      process.env.DSH_HOME = join(root, 'dsh');
      const plugin = await import(pathToFileURL(process.argv[2]).href);
      assert.equal(plugin.存配置({ 绑定: { 聪音: archive } }).ok, true);
      assert.ok(plugin.列会话().some(row => row.id === '聪音'));
      assert.ok(plugin.出图('聪音').星.length >= 2);
      const graph = plugin.扫档案文件夹(harnessArchive);
      assert.ok(graph.星.some(star => star.kind === 'card' && star.chapter === 3 && star.text.includes('喜欢雨声')));
      assert.ok(graph.星.some(star => star.kind === 'diary' && star.text.includes('你说喜欢雨声') && star.text.includes('旧日记')));
    }
    console.log('PASS: schedule, day de-duplication, visual/private filtering, memory decay, and Xingxi graph.');
  } finally {
    if (dirname(resolve(root)) === resolve(tmpdir()) && /^satone-xingxi-test-[a-zA-Z0-9]+$/.test(basename(root)))
      await rm(root, { recursive: true, force: true });
  }
}

test().catch(error => { console.error(error); process.exitCode = 1; });
