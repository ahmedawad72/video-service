import { spawnSync } from 'node:child_process';
import { writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { mediaTools } from './M4-Fixtures.mjs';

export async function assertAvSync(root, output, source, isolated, renditions) {
  const ffmpeg = join(root, mediaTools, 'ffmpeg.exe');
  const limitMs = 80;
  const results = [];
  for (const [name, input] of [['source', source], ...renditions.map(r => [r.name, join(isolated, r.PlaylistKey)])]) {
    const args = ['-hide_banner', '-nostdin', '-protocol_whitelist', 'file', '-i', input, '-t', '120',
      '-vf', 'crop=16:16:16:16,blackdetect=d=0.05:pix_th=0.1:pic_th=0.98',
      '-af', 'silencedetect=n=-35dB:d=0.07', '-f', 'null', '-'];
    // FFmpeg يكتب توقيت بداية الإشارة المرئية والصوتية على stderr في نفس عملية الـdecode.
    const result = spawnSync(ffmpeg, args, { encoding: 'utf8', windowsHide: true });
    if (result.error) throw result.error;
    if (result.status !== 0) throw new Error(`A/V sync decode failed for ${name}: ${result.stderr}`);
    const flashes = [...result.stderr.matchAll(/black_end:([\d.]+)/g)].map(item => Number(item[1]))
      .filter(timestamp => timestamp < 119.9);
    const beeps = [...result.stderr.matchAll(/silence_end: ([\d.]+)/g)].map(item => Number(item[1]))
      .filter(timestamp => timestamp < 119.9);
    const pairs = flashes.map((flashSeconds, index) => ({
      flashSeconds, beepSeconds: beeps[index] ?? null,
      deltaMs: index < beeps.length ? Math.round(1000 * (beeps[index] - flashSeconds)) : null,
    }));
    const paired = flashes.length === 60 && beeps.length === 60;
    const passed = paired && pairs.every(pair => Math.abs(pair.deltaMs) <= limitMs);
    results.push({ name, passed, flashes: flashes.length, beeps: beeps.length,
      maxAbsoluteDeltaMs: paired ? Math.max(...pairs.map(pair => Math.abs(pair.deltaMs))) : null,
      pairs });
  }
  await writeFile(join(output, 'av-sync.json'), JSON.stringify({ limitMs, results }, null, 2) + '\n');
  if (results.some(result => !result.passed)) throw new Error('A/V marker alignment failed; see av-sync.json.');
  console.log('A/V sync: 60 flash/beep pairs passed in the source and each of the 3 HLS renditions.');
}
