import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { createWriteStream, writeFileSync } from 'node:fs';
import { copyFile, mkdir, writeFile } from 'node:fs/promises';
import { createServer } from 'node:net';
import { availableParallelism, cpus, release, totalmem, version } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { DatabaseSync } from 'node:sqlite';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { makeFixtures, mediaTools, runTool } from './M4-Fixtures.mjs';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const evidenceRoot = join(root, 'artifacts', 'evaluation');
const fixtureDirectory = join(root, 'tests', 'fixtures', 'generated', 'm4');
const configuredPort = process.env.VIDEO_SERVICE_PORT ?? '5187';
const port = Number(configuredPort);
if (!/^[0-9]+$/.test(configuredPort) || !Number.isInteger(port) || port < 1 || port > 65535)
  throw new Error('VIDEO_SERVICE_PORT must be between 1 and 65535.');
const base = `http://127.0.0.1:${port}`;
const databaseFile = 'data/metadata/video-service.db';
const profile = process.argv[2] ?? 'benchmark';
if (!['benchmark', 'recovery', 'demo', 'integration'].includes(profile))
  throw new Error('Usage: node tools/Test-M4.mjs [benchmark|recovery|demo|integration]');
const runFolder = 'm4-' + new Date().toISOString().replace(/[:.]/g, '-');
const output = join(evidenceRoot, runFolder);
const isolated = join(output, 'service');
const activeProcessFile = join(output, 'active-media-processes.txt');
const { assertAvSync } = await import('./M4-AvSync.mjs');
const harnessBinary = join(root, 'tools', 'M4Harness', 'bin', 'Release', 'net10.0', 'M4Harness.dll');
let sendInProcess;
const integration = profile === 'integration' ? {
  VIDEO_SERVICE_MANAGEMENT_KEY: randomBytes(32).toString('hex'),
  VIDEO_SERVICE_PLAYBACK_KEY: randomBytes(32).toString('hex'),
  VIDEO_SERVICE_PLAYBACK_ORIGINS: 'https://aldar.example.invalid',
  VIDEO_SERVICE_PLAYBACK_TTL_SECONDS: '15',
  VIDEO_SERVICE_MAX_UPLOAD_MIB: '24',
  VIDEO_SERVICE_UPLOAD_TIMEOUT_SECONDS: '120',
  VIDEO_SERVICE_PROCESSING_TIMEOUT_SECONDS: '180',
} : null;
const interrupt = new AbortController();
process.on('SIGINT', () => interrupt.abort());
process.on('SIGTERM', () => interrupt.abort());

async function save(name, data) {
  await writeFile(join(output, name), JSON.stringify(data, null, 2) + '\n');
}

async function confirmPortIsFree() {
  const server = createServer();
  await new Promise((resolve, reject) => {
    server.once('error', error => reject(new Error(`Loopback port ${port} must be available to the M4 run.`, { cause: error })));
    server.listen(port, '127.0.0.1', () => server.close(resolve));
  });
}

async function request(path, options = {}, status = 200, timeout = 15_000) {
  interrupt.signal.throwIfAborted();
  if (integration && path.startsWith('/api/') && !Object.hasOwn(options.headers ?? {}, 'Authorization')) {
    options = { ...options, headers: { ...options.headers, Authorization: `Bearer ${integration.VIDEO_SERVICE_MANAGEMENT_KEY}` } };
  }
  const data = await sendInProcess(path, options, timeout);
  const response = { status: data.status, headers: new Headers(data.headers), arrayBuffer: () => data.bytes,
    text: () => data.bytes.toString('utf8'), json: () => JSON.parse(data.bytes) };
  if (response.status !== status) {
    throw new Error(`${options.method ?? 'GET'} ${path}: expected ${status}, got ${response.status} ${await response.text()}`);
  }
  return response;
}

function startHost(name, args, onLine = () => {}, allowInput = false, extraEnvironment = {}) {
  const program = name === 'process-samples' ? 'pwsh' : 'dotnet';
  const env = { ...process.env, VIDEO_SERVICE_ROOT: isolated, VIDEO_SERVICE_WORKER_MODE: 'external',
    VIDEO_SERVICE_MODE: integration ? 'integration' : 'local', ...integration, ...extraEnvironment };
  const child = spawn(program, args, {
    cwd: isolated, windowsHide: true, stdio: [allowInput ? 'pipe' : 'ignore', 'pipe', 'pipe'],
    env,
  });
  const stdout = createWriteStream(join(output, `${name}.jsonl`));
  const stderr = createWriteStream(join(output, `${name}.stderr`));
  child.stdout.pipe(stdout);
  child.stderr.pipe(stderr);
  const lines = createInterface({ input: child.stdout });
  lines.on('line', onLine);
  const closed = new Promise((resolve, reject) => {
    child.once('error', reject);
    child.once('close', resolve);
  });
  void closed.catch(() => {});
  return { child, closed, async stop() {
    if (child.pid && child.exitCode === null && !child.killed) child.kill();
    await closed;
  } };
}

function startInProcessApi(name = 'in-process-api', serviceRoot = isolated) {
  const waiting = new Map();
  let nextId = 0;
  const host = startHost(name, [harnessBinary, 'api', serviceRoot, fixtureDirectory], line => {
    const reply = JSON.parse(line);
    const pending = waiting.get(reply.id);
    if (!pending) return;
    if (reply.error) pending.reject(new Error(reply.error));
    else pending.resolve({ status: reply.status, headers: reply.headers, bytes: Buffer.from(reply.body, 'base64') });
  }, true);
  void host.closed.then(code => {
    for (const pending of waiting.values()) pending.reject(new Error(`In-process API exited with code ${code}.`));
  }, error => { for (const pending of waiting.values()) pending.reject(error); });
  sendInProcess = (path, options, timeout) => {
    const id = ++nextId;
    let timer;
    return new Promise((resolve, reject) => {
      waiting.set(id, { resolve, reject });
      timer = setTimeout(() => reject(new Error(`In-process API timed out for ${path}.`)), timeout);
      host.child.stdin.write(JSON.stringify({ id, path, method: 'GET', ...options }) + '\n', error => {
        if (error) reject(error);
      });
    }).finally(() => { clearTimeout(timer); waiting.delete(id); });
  };
  return host;
}

function binary(role) {
  return join(root, 'src', 'VideoService.' + role, 'bin', 'Release', 'net10.0', 'VideoService.' + role + '.dll');
}

async function poll(check, timeout) {
  const deadline = Date.now() + timeout;
  do {
    interrupt.signal.throwIfAborted();
    const value = await check();
    if (value) return value;
    await delay(125, null, { signal: interrupt.signal });
  } while (Date.now() < deadline);
  throw new Error('Timed out waiting for M4 condition.');
}

function readPublication(videoId) {
  const db = new DatabaseSync(join(isolated, databaseFile), { readOnly: true });
  try {
    const entry = db.prepare(`
      SELECT v.SourceByteCount, v.SourceSha256, a.SettingsSnapshotJson, a.OutputPrefix,
             a.StartedAtUnixMs, a.CompletedAtUnixMs, j.AvailableAtUnixMs, j.AttemptCount
      FROM Videos v JOIN ProcessingAttempts a ON a.Id = v.PublishedAttemptId
      JOIN ProcessingJobs j ON j.Id = a.JobId WHERE lower(v.Id) = ?
    `).get(videoId.toLowerCase());
    if (!entry) throw new Error('Ready response has no persisted publication.');
    const renditions = db.prepare(`
      SELECT r.Width, r.Height, r.OutputBytes, r.PlaylistKey, r.AudioPresent
      FROM VideoRenditions r JOIN Videos v ON v.PublishedAttemptId = r.AttemptId
      WHERE lower(v.Id) = ? ORDER BY r.Height
    `).all(videoId.toLowerCase());
    return { entry, renditions };
  } finally {
    db.close();
  }
}

async function inspectAssets(video, renditions) {
  async function playlist(path) {
    const reply = await request(path);
    const bytes = Buffer.from(await reply.arrayBuffer());
    const content = bytes.toString();
    if (!content.startsWith('#EXTM3U')) throw new Error(`Invalid playlist ${path}`);
    return { bytes: bytes.length, entries: content.split(/\r?\n/).map(line => line.trim()).filter(line => line && !line.startsWith('#')) };
  }
  const master = await playlist(video.playbackUrl);
  if (master.entries.length !== renditions.length) throw new Error('Rendition count differs from Master.');
  let outputBytes = master.bytes;
  for (const rendition of renditions) {
    const name = basename(dirname(rendition.PlaylistKey));
    const variantPath = `${video.playbackUrl.slice(0, video.playbackUrl.lastIndexOf('/'))}/${name}/index.m3u8`;
    if (!master.entries.includes(`${name}/index.m3u8`)) throw new Error(`Missing ${name} in Master.`);
    const variant = await playlist(variantPath);
    if (!variant.entries.length) throw new Error(`Empty variant ${name}`);
    let segmentBytes = 0;
    for (const segment of variant.entries) {
      if (!/^segment_\d+\.ts$/.test(segment)) throw new Error(`Unexpected segment ${segment}`);
      const asset = await request(`${variantPath.slice(0, variantPath.lastIndexOf('/'))}/${segment}`, { method: 'HEAD' });
      const bytes = Number(asset.headers.get('content-length'));
      if (!(bytes > 0)) throw new Error(`Missing Content-Length for ${segment}`);
      segmentBytes += bytes;
    }
    if (segmentBytes !== rendition.OutputBytes) throw new Error(`Segment bytes differ from publication for ${name}.`);
    Object.assign(rendition, { name, segmentCount: variant.entries.length, outputBytesIncludingPlaylist: segmentBytes + variant.bytes });
    outputBytes += rendition.outputBytesIncludingPlaylist;
  }
  return outputBytes;
}

function summarizeSamples(samples, workerPid, transcodingId, activeMediaIds, transcodeMs) {
  const readings = samples.flatMap(sample => sample.processes);
  const peakMiB = (rows, field) => rows.length ? Math.max(...rows.map(row => row[field])) / 1048576 : null;
  const transcoder = readings.filter(row => row.id === transcodingId && row.name === 'ffmpeg');
  const encoderCpuSecondsObserved = transcoder.length ? Math.max(...transcoder.map(row => row.cpuSeconds)) : null;
  return {
    sampleCount: samples.length,
    transcoderSampleCount: transcoder.length,
    maxConcurrentFfmpegObserved: Math.max(0, ...samples.map(sample => sample.processes.filter(p => p.name === 'ffmpeg' && activeMediaIds.has(p.id)).length)),
    encoderPeakWorkingSetMiB: peakMiB(transcoder, 'processPeakBytes'),
    workerPeakSampledWorkingSetMiB: peakMiB(readings.filter(row => row.id === workerPid), 'workingSetBytes'),
    encoderCpuSecondsObserved,
    encoderCpuPercentOfMachineObserved: encoderCpuSecondsObserved === null ? null :
      100 * encoderCpuSecondsObserved / (transcodeMs / 1000) / availableParallelism(),
  };
}

async function enqueue(fixture, title, idempotencyKey) {
  const createHeaders = { 'Content-Type': 'application/json' };
  if (idempotencyKey) createHeaders['Idempotency-Key'] = idempotencyKey;
  const created = await (await request('/api/v1/videos', {
    method: 'POST', headers: createHeaders, body: JSON.stringify({ title }),
  }, 201)).json();
  const started = performance.now();
  const body = fixture ? undefined : 'synthetic invalid MP4';
  await request(created.uploadUrl, {
    method: 'PUT', body, fixture: fixture?.filename,
    headers: { 'Content-Type': 'application/octet-stream', 'Content-Length': fixture?.bytes ?? Buffer.byteLength(body) },
  }, 202, 180_000);
  const uploadMs = Math.round(performance.now() - started);
  const firstStatus = await (await request(created.statusUrl)).json();
  return { created, firstStatus, uploadMs, started };
}

async function upload(fixture, title) {
  const { created, firstStatus, uploadMs, started } = await enqueue(fixture, title);
  const video = await waitForTerminalStatus(created.statusUrl);
  return { video, uploadMs, afterUpload: firstStatus.state,
    uploadToTerminalObservedMs: Math.round(performance.now() - started) };
}

async function waitForTerminalStatus(statusUrl) {
  return poll(async () => {
    const video = await (await request(statusUrl)).json();
    return ['Ready', 'Failed'].includes(video.state) ? video : null;
  }, 1_230_000);
}

async function waitForApi(api) {
  await poll(async () => {
    if (api.child.exitCode !== null) throw new Error('API exited during startup.');
    return request('/api/v1/videos?limit=1', {}, 200, 3000).catch(() => null);
  }, 20_000);
}

async function serveDemo(seedApi, hosts, fixture) {
  const worker = startHost('worker', [binary('Worker')]);
  hosts.push(worker);
  console.log(`Preparing demo video: ${fixture.id}`);
  const { video } = await upload(fixture, 'M4 browser demo');
  if (video.state !== 'Ready') throw new Error(`Demo processing failed: ${JSON.stringify(video.error)}`);
  const { entry, renditions } = readPublication(video.videoId);
  const descriptor = await (await request(`/api/v1/videos/${video.videoId}/playback`)).json();
  const expected = [[640, 360], [852, 480], [1280, 720]];
  if (entry.SourceSha256.toLowerCase() !== fixture.sha256 || descriptor.protocol !== 'hls' ||
      descriptor.url !== video.playbackUrl ||
      JSON.stringify(renditions.map(r => [r.Width, r.Height])) !== JSON.stringify(expected)) {
    throw new Error('Demo publication differs from the expected source and rendition ladder.');
  }
  const outputBytes = await inspectAssets(video, renditions);
  await seedApi.stop();

  // تجهيز الفيديو يتم محليًا قبل تشغيل Kestrel. اتصال المتصفح يبدأ بعد تأكيد الـListener.
  let listenerBound = false;
  const api = startHost('api', [binary('Api')], line => {
    if (line.startsWith('{')) {
      const event = JSON.parse(line);
      if (event.Category === 'Microsoft.Hosting.Lifetime' && event.EventId === 14 && event.State?.address === base)
        listenerBound = true;
    }
  });
  hosts.push(api);
  await poll(() => {
    if (api.child.exitCode !== null) throw new Error('Demo API exited before binding its loopback listener.');
    return listenerBound;
  }, 20_000);

  const url = `${base}/?videoId=${video.videoId}`;
  await save('demo-videos.json', { [fixture.id]: { videoId: video.videoId, url } });
  await save('demo-startup.json', { state: video.state, url, listenerBound, outputBytes, renditions,
    fixtureTransport: 'ASP.NET Core MVC in process', browserTransport: 'HTTP/1.1 on loopback' });
  console.log(`Demo: ${url}\nPress Ctrl+C to stop. The session also stops after 20 minutes.`);
  const stopWaiting = new AbortController();
  const lifetime = AbortSignal.any([interrupt.signal, stopWaiting.signal]);
  try {
    await Promise.race([
      delay(20 * 60 * 1000, null, { signal: lifetime }).catch(error => {
        if (!lifetime.aborted) throw error;
      }),
      api.closed.then(code => { if (!lifetime.aborted) throw new Error(`Demo API exited (code ${code}).`); }),
      worker.closed.then(code => { if (!lifetime.aborted) throw new Error(`Demo Worker exited (code ${code}).`); }),
    ]);
  } finally {
    stopWaiting.abort();
  }
}

async function verifyIntegration(api, hosts, manifest) {
  const failedConfiguration = startHost('missing-integration-key', [binary('Api'), '--migrate'],
    undefined, false, { VIDEO_SERVICE_MANAGEMENT_KEY: '' });
  hosts.push(failedConfiguration);
  if (await failedConfiguration.closed === 0) throw new Error('Protected host accepted a missing management key.');

  const anonymous = await request('/api/v1/videos', { headers: { Authorization: '' } }, 401);
  if (anonymous.headers.get('www-authenticate') !== 'Bearer') throw new Error('Missing management challenge.');
  await request('/api/v1/videos', { headers: { Authorization: `Bearer ${'0'.repeat(64)}` } }, 401);
  await request('/api/v1/operations', { headers: { Authorization: '' } }, 401);
  const oversized = manifest.find(fixture => fixture.id === 'sync-1080p-120s');
  const other = await (await request('/api/v1/videos', { method: 'POST',
    headers: { 'Content-Type': 'application/json' }, body: '{"title":"oversize integration test"}' }, 201)).json();
  await request(other.uploadUrl, { method: 'PUT', fixture: oversized.filename,
    headers: { 'Content-Type': 'application/octet-stream' } }, 413);
  if ((await (await request(other.statusUrl)).json()).state !== 'Created') throw new Error('Oversized upload changed the video state.');

  const fixture = manifest.find(item => item.id.startsWith('unspecified-sar'));
  const { created } = await enqueue(fixture, 'Protected playback integration test');
  const queued = await (await request('/api/v1/operations')).json();
  if (queued.workerResponsive || queued.queuedTranscodes !== 1 || queued.runningTranscodes !== 0 ||
      queued.oldestDueTranscodeAgeSeconds === null || !(queued.mediaVolumeFreeBytes > 0)) {
    throw new Error(`The operations response does not show the queued job and missing Worker: ${JSON.stringify(queued)}`);
  }
  await request(`/api/v1/videos/${created.videoId}/playback`, {}, 409);
  const worker = startHost('worker', [binary('Worker')]);
  hosts.push(worker);
  const video = await waitForTerminalStatus(created.statusUrl);
  if (video.state !== 'Ready' || video.playbackUrl !== null) throw new Error('Protected Ready response exposed an unsigned route or processing failed.');
  const masterPath = `/media/${video.videoId}/master.m3u8`;
  await request(masterPath, {}, 403);
  const descriptor = await (await request(`/api/v1/videos/${video.videoId}/playback`)).json();
  if (descriptor.protocol !== 'hls' || !descriptor.expiresAtUtc || descriptor.renditions.length !== 3)
    throw new Error('Invalid protected playback descriptor.');
  const published = readPublication(video.videoId);
  if (JSON.parse(published.entry.SettingsSnapshotJson).totalAttemptTimeoutSeconds !== 180)
    throw new Error('Worker did not use the configured time budget.');
  const outputBytes = await inspectAssets({ ...video, playbackUrl: descriptor.url }, published.renditions);
  const segment = descriptor.url.replace('master.m3u8', 'r720/segment_00000.ts');
  const origin = integration.VIDEO_SERVICE_PLAYBACK_ORIGINS;
  const response = await request(segment, { headers: { Range: 'bytes=0-187', Origin: origin } }, 206);
  const bytes = await response.arrayBuffer();
  if (bytes.length !== 188 || bytes[0] !== 0x47 || response.headers.get('access-control-allow-origin') !== origin ||
      !response.headers.get('content-range')?.startsWith('bytes 0-187/') ||
      !response.headers.get('cache-control')?.includes('no-store'))
    throw new Error('Protected Segment Range, cache or CORS response failed.');
  const preflight = await request(segment, { method: 'OPTIONS', headers: {
    Origin: origin, 'Access-Control-Request-Method': 'GET', 'Access-Control-Request-Headers': 'Range',
  } }, 204);
  if (preflight.headers.get('access-control-allow-origin') !== origin) throw new Error('Playback CORS preflight failed.');
  const otherOrigin = await request(descriptor.url, { headers: { Origin: 'https://another.example.invalid' } });
  if (otherOrigin.headers.has('access-control-allow-origin')) throw new Error('Unexpected CORS origin.');
  const mismatchedVideo = descriptor.url.replace(video.videoId, other.videoId);
  await request(mismatchedVideo, {}, 403);
  const tokenEnd = descriptor.url.lastIndexOf('/');
  const changed = descriptor.url[tokenEnd - 2] === 'a' ? 'b' : 'a';
  await request(descriptor.url.slice(0, tokenEnd - 2) + changed + descriptor.url.slice(tokenEnd - 1), {}, 403);
  const masterContents = (await request(descriptor.url)).text();
  const running = await (await request('/api/v1/operations')).json();
  if (!running.workerResponsive || running.queuedTranscodes !== 0 || running.runningTranscodes !== 0)
    throw new Error('Operations did not observe the active Worker after processing.');
  await worker.stop();
  await delay(Math.max(0, Date.parse(descriptor.expiresAtUtc) - Date.now()) + 150, null, { signal: interrupt.signal });
  await request(descriptor.url, {}, 403);
  const stale = await poll(async () => {
    const operations = await (await request('/api/v1/operations')).json();
    return !operations.workerResponsive && operations;
  }, 25_000);
  if (!stale.lastWorkerPulseAtUtc) throw new Error('Worker pulse was lost instead of reporting that it expired.');

  await api.stop();
  const snapshotRoot = join(output, 'snapshot');
  const restoreRoot = join(output, 'restored-service');
  const snapshotScript = join(root, 'tools', 'Copy-VideoServiceSnapshot.ps1');
  const copySnapshot = (source, destination) => JSON.parse(runTool('pwsh', ['-NoProfile', '-File', snapshotScript,
    '-SourceRoot', source, '-DestinationRoot', destination], { cwd: root }));
  const snapshot = copySnapshot(isolated, snapshotRoot);
  const restoredFiles = copySnapshot(snapshotRoot, restoreRoot);
  if (snapshot.mediaFiles === 0 || snapshot.mediaFiles !== restoredFiles.mediaFiles || snapshot.mediaBytes !== restoredFiles.mediaBytes)
    throw new Error('The snapshot did not preserve the media inventory.');

  const restoredApi = startInProcessApi('restored-api', restoreRoot);
  hosts.push(restoredApi);
  await waitForApi(restoredApi);
  const restoredVideo = await (await request(created.statusUrl)).json();
  const restoredPlayback = await (await request(`/api/v1/videos/${video.videoId}/playback`)).json();
  if (restoredVideo.state !== 'Ready' || (await request(restoredPlayback.url)).text() !== masterContents ||
      await inspectAssets({ ...restoredVideo, playbackUrl: restoredPlayback.url }, published.renditions) !== outputBytes) {
    throw new Error('Restored service did not reconcile metadata and published HLS.');
  }
  await save('integration.json', { passed: true, managementKeyRequired: true, missingKeyBlocksStartup: true,
    oversizedUploadRejected: true, unspecifiedSarAccepted: true, outputBytes, renditions: published.renditions,
    signedPlayback: true, byteRange: true, cors: true, signatureAndVideoBinding: true, expiredPlaybackRejected: true,
    configuredProcessingTimeoutSeconds: 180, operations: { queued, running, stale }, restoredPublishedMedia: true, snapshot });
  console.log('Protected integration, Worker liveness and snapshot restore passed.');
}

async function verifyRecovery(api, hosts, fixture) {
  const title = 'M4 process-loss recovery';
  const key = 'm4-process-loss';
  const { created, firstStatus } = await enqueue(fixture, title, key);
  if (firstStatus.state !== 'Queued') throw new Error('The durable job was not queued while Worker was stopped.');
  await request(`/media/${created.videoId}/master.m3u8`, {}, 409);

  await api.stop();
  const restarted = startInProcessApi('in-process-api-restarted');
  hosts.push(restarted);
  await waitForApi(restarted);
  const status = async () => (await request(created.statusUrl)).json();
  const masterPath = `/media/${created.videoId}/master.m3u8`;
  const recordAfterRestart = await status();
  if (recordAfterRestart.state !== 'Queued') throw new Error('API process restart lost the queued job.');
  const repeated = await (await request('/api/v1/videos', { method: 'POST',
    headers: { 'Content-Type': 'application/json', 'Idempotency-Key': key }, body: JSON.stringify({ title }) }, 201)).json();
  if (repeated.videoId !== created.videoId) throw new Error('Create idempotency did not survive API restart.');

  const toolPids = [];
  const worker = startHost('recovery-killed-worker', [binary('Worker')], line => {
    if (!line.startsWith('{')) return;
    const message = JSON.parse(line);
    if (message.Scopes?.some(scope => scope.videoId === created.videoId) && message.State?.ProcessId)
      toolPids.push(message.State.ProcessId);
  });
  hosts.push(worker);
  await poll(async () => toolPids.length === 2 && (await status()).stage === 'Transcoding', 30_000);
  const encoder = toolPids[1];
  await worker.stop();
  await poll(() => {
    try { process.kill(encoder, 0); return false; }
    catch (error) { if (error.code === 'ESRCH') return true; throw error; }
  }, 5000);
  await request(masterPath, {}, 409);
  const nextWorker = startHost('recovery-restarted-worker', [binary('Worker')]);
  hosts.push(nextWorker);
  const recovered = await poll(async () => {
    const video = await status();
    if (video.state === 'Failed') throw new Error(`Recovery failed: ${JSON.stringify(video.error)}`);
    return video.state === 'Ready' && video;
  }, 130_000);
  const { entry, renditions } = readPublication(recovered.videoId);
  const db = new DatabaseSync(join(isolated, databaseFile), { readOnly: true });
  let attempts;
  try {
    attempts = db.prepare(`SELECT a.AttemptNumber, a.ErrorCode, a.MasterPlaylistKey
      FROM ProcessingAttempts a JOIN ProcessingJobs j ON j.Id = a.JobId
      WHERE lower(j.VideoId) = ? ORDER BY a.AttemptNumber`).all(recovered.videoId.toLowerCase());
  } finally { db.close(); }
  if (entry.AttemptCount !== 2 || attempts[0]?.ErrorCode !== 'worker_interrupted' ||
      !attempts[1]?.MasterPlaylistKey || attempts[0].MasterPlaylistKey) throw new Error('Unexpected recovery attempt history.');
  await inspectAssets(recovered, renditions);
  await request(`/api/v1/videos/${recovered.videoId}`, { method: 'DELETE' }, 202);
  await poll(async () => (await status()).state === 'Deleted', 20_000);
  await request(`/api/v1/videos/${recovered.videoId}`, { method: 'DELETE' }, 204);
  await request(masterPath, {}, 410);
  await save('recovery.json', { passed: true, videoId: recovered.videoId, queuedAfterApiRestart: true,
    idempotencySurvivedRestart: true, killedDuringTranscoding: true, encoderExited: true,
    unpublishedDuringRecovery: true, attempts, deleted: true });
  console.log('Recovery passed: API restart, killed Worker, expired lease, publication on attempt 2 and Delete.');
}

function aggregate(rows) {
  const metrics = ['uploadMs', 'queueMs', 'probeMs', 'transcodeMs', 'validationMs', 'publishMs', 'readyProcessingMs',
    'outputBytes', 'sourceAndOutputBytes', 'processingFactor', 'encoderPeakWorkingSetMiB',
    'workerPeakSampledWorkingSetMiB', 'encoderCpuPercentOfMachineObserved', 'maxConcurrentFfmpegObserved'];
  const groups = Object.groupBy(rows.filter(row => row.kind === 'benchmark'), row => row.input);
  return Object.fromEntries(Object.entries(groups).map(([input, runs]) => [input, {
    count: runs.length,
    metrics: Object.fromEntries(metrics.map(key => {
      const values = runs.map(run => run[key]).filter(Number.isFinite).sort((a, b) => a - b);
      return [key, values.length ? { count: values.length, median: (values[Math.floor((values.length - 1) / 2)] +
        values[Math.floor(values.length / 2)]) / 2, min: values[0], max: values.at(-1) } : null];
    })),
  }]));
}

async function main() {
  if (profile === 'demo') await confirmPortIsFree();
  await mkdir(evidenceRoot, { recursive: true });
  await mkdir(output);
  await mkdir(join(isolated, mediaTools), { recursive: true });
  await writeFile(join(isolated, 'VideoService.slnx'), '<Solution />\n', { flag: 'wx' });
  for (const tool of ['ffmpeg.exe', 'ffprobe.exe']) {
    await copyFile(join(root, mediaTools, tool), join(isolated, mediaTools, tool));
  }
  console.log(`M4 evidence: ${output}`);

  const hosts = [];
  try {
    await writeFile(activeProcessFile, '');
    const manifest = await makeFixtures(root, fixtureDirectory, profile);
    await save('fixture-manifest.json', manifest);
    await save('environment.json', {
        os: version(), release: release(), cpu: cpus()[0].model, logicalCpus: cpus().length,
        availableParallelism: availableParallelism(), memoryBytes: totalmem(), workers: 1,
        dotnet: runTool('dotnet', ['--version'], { cwd: root }).trim(),
        ffmpeg: runTool(join(root, mediaTools, 'ffmpeg.exe'), ['-version']).split(/\r?\n/)[0],
        ffprobe: runTool(join(root, mediaTools, 'ffprobe.exe'), ['-version']).split(/\r?\n/)[0],
        node: process.version, profile, transport: 'ASP.NET Core MVC middleware in process, streamed local fixture body',
    });
    const migrate = startHost('migrate', [binary('Api'), '--migrate']);
    hosts.push(migrate);
    if (await migrate.closed !== 0) throw new Error('M4 migration failed.');

    const api = startInProcessApi();
    hosts.push(api);
    await waitForApi(api);
    if (profile === 'integration') {
      await verifyIntegration(api, hosts, manifest);
      return;
    }
    if (profile === 'demo') {
      await serveDemo(api, hosts, manifest[0]);
      return;
    }
    if (profile === 'recovery') {
      await verifyRecovery(api, hosts, manifest[0]);
      return;
    }

    const samples = [];
    const workerEvents = new Map();
    let activeIds = new Set();
    const worker = startHost('worker', [binary('Worker')], line => {
      if (!line.startsWith('{')) return;
      const event = JSON.parse(line);
      const id = event.Scopes?.find(scope => scope.videoId)?.videoId;
      if (!id) return;
      if (!workerEvents.has(id)) workerEvents.set(id, { startedTools: [] });
      const observed = workerEvents.get(id);
      if (event.State?.ProcessId) {
        observed.startedTools.push(event.State.ProcessId);
        activeIds.add(event.State.ProcessId);
        // إتاحة الـPIDs المملوكة للمراقب بدون الاستعلام عن عمليات النظام الأخرى.
        writeFileSync(activeProcessFile, [...activeIds].join(' '));
      }
      if (event.State?.Published === true) observed.timings = JSON.parse(event.State.Timings);
    });
    hosts.push(worker);
    const sampler = startHost('process-samples', ['-NoProfile', '-File', join(root, 'tools', 'M4-SampleProcesses.ps1'),
      '-WorkerId', String(worker.child.pid), '-ActiveProcessFile', activeProcessFile], line => {
      if (line.startsWith('{')) samples.push(JSON.parse(line));
    });
    hosts.push(sampler);
    await poll(() => {
      if (sampler.child.exitCode !== null) throw new Error('The resource sampler exited; inspect process-samples.stderr.');
      return samples.length > 0;
    }, 10_000);

    const rows = [];
    const demos = {};
    for (const fixture of manifest) {
      const kind = fixture.id.startsWith('warmup') ? 'warmup' : fixture.id.startsWith('portrait') ? 'functional' : 'benchmark';
      const count = kind === 'benchmark' ? 3 : 1;
      for (let run = 1; run <= count; run++) {
        console.log(`${kind}: ${fixture.id} (${run}/${count})`);
        activeIds = new Set();
        await writeFile(activeProcessFile, '');
        const result = await upload(fixture, `M4 ${fixture.id} #${run}`);
        const { video, ...http } = result;
        if (video.state !== 'Ready') throw new Error(`${fixture.id} failed: ${JSON.stringify(video.error)}`);
        const observed = await poll(() => {
          const value = workerEvents.get(video.videoId);
          return value?.timings && value;
        }, 5000);
        const { entry, renditions } = readPublication(video.videoId);
        if (entry.SourceByteCount !== fixture.bytes || entry.SourceSha256.toLowerCase() !== fixture.sha256 ||
            renditions.some(r => r.Width > fixture.width || r.Height > fixture.height || Boolean(r.AudioPresent) !== Boolean(fixture.audioCodec))) {
          throw new Error(`Source integrity or rendition policy mismatch for ${fixture.id}`);
        }
        const expectedDimensions = fixture.height > fixture.width ? [[360, 640]] : fixture.height === 360
          ? [[640, 360]] : [[640, 360], [852, 480], [1280, 720]];
        if (JSON.stringify(renditions.map(item => [item.Width, item.Height])) !== JSON.stringify(expectedDimensions)) {
          throw new Error(`Rendition ladder mismatch for ${fixture.id}`);
        }
        const outputBytes = await inspectAssets(video, renditions);
        // أول عملية داخل Scope هي ffprobe، والثانية هي FFmpeg الذي ينتج كل الـRenditions.
        const [probeId, encoderId] = observed.startedTools;
        const runSamples = samples.filter(sample => sample.timeMs >= entry.StartedAtUnixMs && sample.timeMs <= entry.CompletedAtUnixMs);
        const resources = summarizeSamples(runSamples, worker.child.pid, encoderId, new Set(observed.startedTools), observed.timings.transcodeMs);
        if (kind === 'benchmark' && resources.transcoderSampleCount === 0) {
          throw new Error(`No FFmpeg process samples for ${fixture.id} #${run}.`);
        }
        rows.push({
          kind, videoId: video.videoId, input: fixture.id, run, sourceDurationSeconds: fixture.seconds,
          sourceBytes: fixture.bytes, outputBytes, sourceAndOutputBytes: fixture.bytes + outputBytes,
          ...http, queueMs: entry.StartedAtUnixMs - entry.AvailableAtUnixMs, attempts: entry.AttemptCount,
          ...observed.timings, processingFactor: observed.timings.readyProcessingMs / 1000 / fixture.seconds,
          ...resources, probeId, encoderId, settings: JSON.parse(entry.SettingsSnapshotJson), renditions,
        });
        demos[fixture.id] = { videoId: video.videoId, url: `${base}/?videoId=${video.videoId}` };
        console.log(`  Ready in ${observed.timings.readyProcessingMs} ms; ${renditions.length} rendition(s); ${outputBytes} output bytes`);
        await save('runs.json', rows);
        await save('demo-videos.json', demos);
      }
    }
    const invalid = await upload(null, 'M4 invalid synthetic input');
    if (invalid.video.state !== 'Failed' || invalid.video.error?.code !== 'invalid_media' || invalid.video.error.retryable) {
      throw new Error('Invalid media did not fail with a permanent invalid_media error.');
    }
    await request(`/media/${invalid.video.videoId}/master.m3u8`, {}, 409);
    await save('invalid-media.json', invalid);
    await save('statistics.json', aggregate(rows));
    const sync = rows.findLast(row => row.input === 'sync-1080p-120s');
    const syncFixture = manifest.find(fixture => fixture.id === sync.input);
    await assertAvSync(root, output, join(fixtureDirectory, syncFixture.filename), isolated, sync.renditions);
  } finally {
    const results = await Promise.allSettled(hosts.reverse().map(host => host.stop()));
    for (const result of results) {
      if (result.status === 'rejected') console.error(result.reason);
    }
  }
}

await main();
