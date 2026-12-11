// The legacy Windows shortcut and loop share the same archive exporter as the phone bridge.
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const phone = join(process.env.LOCALAPPDATA, 'CoopanionPhone');
const readJson = async file => JSON.parse((await readFile(file, 'utf8')).replace(/^\uFEFF/, ''));
const relocation = await readJson(join(phone, 'satone-xingxi', 'config.json'));
if (relocation.enabled && relocation.harnessArchive) {
  const launcher = await readJson(join(phone, 'autostart.json'));
  const require = createRequire(import.meta.url);
  const { syncHarnessArchive } = require(join(launcher.BridgeDir, 'satone-harness-archive.cjs'));
  await syncHarnessArchive(join(phone, 'satone-xingxi'), dirname(fileURLToPath(import.meta.url)));
}
