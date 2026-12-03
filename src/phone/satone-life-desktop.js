'use strict';

const byId = id => document.getElementById(id);
const form = byId('plan'), auto = byId('automatic'), days = byId('days');
const probability = byId('probability');
const status = byId('status'), save = byId('save');
const formatted = new Intl.DateTimeFormat('zh-CN', { timeZone: 'Asia/Shanghai', month: 'long', day: 'numeric', weekday: 'long' });
let version = null, loading = false;

function lock(value) {
  auto.disabled = probability.disabled = save.disabled = value;
  for (const field of days.querySelectorAll('textarea')) field.disabled = value;
}

async function load() {
  try {
    const response = await fetch('/api/plan', { cache: 'no-store' });
    if (!response.ok) throw new Error();
    const model = await response.json();
    version = model.version;
    auto.checked = model.autoGenerate;
    probability.value = model.shareProbability ?? 5;
    for (const day of model.days) {
      const label = document.createElement('label');
      const field = document.createElement('textarea');
      field.name = day.date;
      field.value = day.note;
      field.placeholder = '留空，或写下当天的故事，可分段';
      label.append(formatted.format(new Date(day.date + 'T12:00:00+08:00')), field);
      days.append(label);
    }
    status.textContent = '';
    lock(false);
  } catch { status.textContent = '暂时无法读取日常计划，请检查电脑上的聪音服务。'; }
  finally { days.setAttribute('aria-busy', 'false'); }
}

form.addEventListener('submit', async event => {
  event.preventDefault();
  if (loading || version == null) return;
  const notes = Object.fromEntries(Array.from(days.querySelectorAll('textarea'), field => [field.name, field.value]));
  const shareProbability = probability.valueAsNumber;
  loading = true;
  lock(true);
  status.textContent = '正在保存…';
  try {
    const response = await fetch('/api/plan', { method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ version, autoGenerate: auto.checked, shareProbability, notes }) });
    if (response.status === 409) {
      status.textContent = '计划已有更新。当前草稿仍在，请复制后刷新再保存。';
    } else if (!response.ok) throw new Error();
    else {
      version = (await response.json()).version;
      status.textContent = '计划已保存。';
    }
  } catch { status.textContent = '保存失败。输入内容仍在，可以重试。'; }
  finally { loading = false; lock(false); }
});

void load();
