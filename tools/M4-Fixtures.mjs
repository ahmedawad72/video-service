import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { mkdir, rename, stat, writeFile } from 'node:fs/promises';
import { join } from 'node:path';

export const mediaTools = 'tools/ffmpeg/ffmpeg-9.1-essentials_build/bin';

export function runTool(file, args, options = {}) {
  const result = spawnSync(file, args, { encoding: 'utf8', windowsHide: true, ...options });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${file} failed (${result.status}): ${result.stderr}`);
  return result.stdout;
}

export async function makeFixtures(root, output, profile) {
  const definitions = [
    ['warmup-360p-12s', 640, 360, 12],
    ['landscape-360p-30s', 640, 360, 30],
    ['landscape-1080p-30s', 1920, 1080, 30],
    ['sync-1080p-120s', 1920, 1080, 120],
    ['landscape-360p-600s', 640, 360, 600],
    ['portrait-360p-12s', 360, 640, 12],
    ['unspecified-sar-1080p-30s', 1920, 1080, 30],
  ];
  const fixtures = [];
  const ffmpeg = join(root, mediaTools, 'ffmpeg.exe');
  const ffprobe = join(root, mediaTools, 'ffprobe.exe');
  await mkdir(output, { recursive: true });
  for (const [id, width, height, seconds] of definitions) {
    const unspecifiedSar = id.startsWith('unspecified-sar');
    if (unspecifiedSar ? profile !== 'integration' : profile !== 'benchmark' && id !== 'sync-1080p-120s') continue;
    const sync = id.startsWith('sync-');
    const audio = id.startsWith('portrait-') ? null : sync
      ? "aevalsrc='if(between(mod(t,2),0.5,0.66),0.7*sin(2*PI*1000*t),0)':s=48000"
      : 'sine=frequency=440:sample_rate=48000';
    const args = ['-hide_banner', '-v', 'error', '-nostdin', '-n', '-f', 'lavfi', '-i',
      `testsrc2=size=${width}x${height}:rate=30`];
    if (audio) args.push('-f', 'lavfi', '-i', audio);
    if (sync) args.push('-vf', "drawbox=x=0:y=0:w=220:h=220:color=black:t=fill,drawbox=x=0:y=0:w=220:h=220:color=white:t=fill:enable='between(mod(t,2),0.5,0.66)'");
    if (unspecifiedSar) args.push('-vf', 'setsar=0');
    args.push('-t', String(seconds), '-c:v', 'libx264', '-threads:v', '4', '-preset', 'ultrafast',
      '-crf', '30', '-maxrate', '4500k', '-bufsize', '9000k', '-pix_fmt', 'yuv420p');
    if (audio) args.push('-c:a', 'aac', '-b:a', '96k');
    const filename = `${id}.mp4`;
    const file = join(output, filename);
    if (!(await stat(file).catch(error => { if (error.code !== 'ENOENT') throw error; }))) {
      console.log(`Generating ${id}`);
      const temporary = join(output, `${id}.generating.mp4`);
      runTool(ffmpeg, [...args, temporary]);
      await rename(temporary, file);
    }
    const probe = JSON.parse(runTool(ffprobe, ['-v', 'error', '-show_format', '-show_streams', '-of', 'json', file]));
    const video = probe.streams.find(stream => stream.codec_type === 'video');
    const audioStream = probe.streams.find(stream => stream.codec_type === 'audio');
    if (video?.width !== width || video.height !== height || Number(probe.format.duration) !== seconds ||
        video.codec_name !== 'h264' || (audioStream?.codec_name ?? null) !== (audio ? 'aac' : null) ||
        (unspecifiedSar && video.sample_aspect_ratio && video.sample_aspect_ratio !== 'N/A')) {
      throw new Error(`Unexpected generated fixture ${id}`);
    }
    const hash = createHash('sha256');
    for await (const chunk of createReadStream(file)) hash.update(chunk);
    fixtures.push({ id, filename, width, height, seconds, bytes: Number(probe.format.size), sha256: hash.digest('hex'),
      videoCodec: video.codec_name, audioCodec: audioStream?.codec_name ?? null, sampleAspectRatio: video.sample_aspect_ratio ?? null,
      generatorArgs: [...args, filename], provenance: 'Locally generated FFmpeg lavfi test patterns and tones. No third-party media.' });
  }
  await writeFile(join(output, 'fixture-manifest.json'), JSON.stringify(fixtures, null, 2) + '\n');
  return fixtures;
}
