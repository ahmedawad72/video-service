const $ = id => document.getElementById(id);
const maxUploadBytes = 512 * 1024 * 1024;
const pendingKeyName = 'video-service-create-attempt-v1';
const videoIdPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const pollingStates = new Set(['Uploading', 'Queued', 'Processing', 'Deleting']);
const deletableStates = new Set(['Created', 'Ready', 'Failed', 'Deleting', 'Deleted']);

let selectedId = null;
let statusTimer = null;
let hls = null;
let playingUrl = null;
let playbackLoadingFor = null;
let playbackGeneration = 0;
let actionBusy = false;
let listCursors = [null];
let pageIndex = 0;
let nextCursor = null;
let listGeneration = 0;
let pendingCreate = readPendingCreate();

async function api(url, options = {}) {
  const response = await fetch(url, options);
  // DELETE قد يرجع 204 بلا جسم، ومسارات Health قد ترجع نصًا بدل JSON.
  const raw = await response.text();
  let body = null;
  if (raw) {
    try { body = JSON.parse(raw); }
    catch { body = raw; }
  }
  if (!response.ok) {
    const code = body && typeof body === 'object' ? body.code || body.title : null;
    const trace = body && typeof body === 'object' ? body.traceId : null;
    throw new Error(`${code || `HTTP ${response.status}`}${trace ? ` (traceId: ${trace})` : ''}`);
  }
  return body;
}

function message(id, text, error = false) {
  const element = $(id);
  element.textContent = text;
  element.classList.toggle('error', error);
}

function makeKey() {
  // localhost بيئة آمنة في المتصفح، لذلك نولّد مفتاحًا عشوائيًا لكل عملية Create.
  return crypto.randomUUID();
}

function readPendingCreate() {
  try {
    const value = JSON.parse(sessionStorage.getItem(pendingKeyName));
    if (value && typeof value.key === 'string' && videoIdPattern.test(value.key)) return value;
  } catch { /* تستمر صفحة الاختبار حتى إذا تعذر الوصول إلى sessionStorage. */ }
  return { key: makeKey(), fingerprint: null };
}

function savePendingCreate() {
  $('idempotency-key').value = pendingCreate.key;
  try { sessionStorage.setItem(pendingKeyName, JSON.stringify(pendingCreate)); }
  catch { /* يظل المفتاح في الذاكرة لإعادة الطلب داخل هذه الصفحة. */ }
}

function newCreateOperation(fingerprint = null) {
  pendingCreate = { key: makeKey(), fingerprint };
  savePendingCreate();
}

function fingerprintOf(title, file) {
  return JSON.stringify([title, file.name, file.size, file.lastModified]);
}

function stopPolling() {
  clearTimeout(statusTimer);
  statusTimer = null;
}

function clearPlayback() {
  playbackGeneration++;
  playbackLoadingFor = null;
  playingUrl = null;
  if (hls) { hls.destroy(); hls = null; }
  const player = $('player');
  player.pause();
  player.removeAttribute('src');
  player.load();
  $('quality').replaceChildren(new Option('Auto', '-1'));
  $('quality').disabled = true;
  for (const id of ['seek-start', 'seek-middle', 'seek-end']) $(id).disabled = true;
  message('quality-state', '');
  message('playback-state', 'التشغيل متاح بعد أن تصبح الحالة Ready.');
}

async function loadPlayback(id) {
  if (playbackLoadingFor === id) return;
  playbackLoadingFor = id;
  const generation = playbackGeneration;
  try {
    // نطلب Playback descriptor حتى يتحقق API من جاهزية النشر قبل التشغيل.
    const descriptor = await api(`/api/v1/videos/${encodeURIComponent(id)}/playback`);
    if (id !== selectedId || generation !== playbackGeneration) return;
    if (descriptor.protocol !== 'hls' || !descriptor.url) throw new Error('Unsupported playback descriptor');
    if (playingUrl === descriptor.url) return;
    clearPlayback();
    playingUrl = descriptor.url;
    const video = $('player');
    for (const name of ['seek-start', 'seek-middle', 'seek-end']) $(name).disabled = false;

    if (window.Hls && Hls.isSupported()) {
      hls = new Hls({ maxBufferLength: 30 });
      hls.on(Hls.Events.MANIFEST_PARSED, () => {
        $('quality').replaceChildren(new Option('Auto', '-1'), ...hls.levels.map((level, index) =>
          new Option(`${level.width}×${level.height}`, String(index))));
        $('quality').value = '-1';
        $('quality').disabled = false;
      });
      hls.on(Hls.Events.LEVEL_SWITCHED, (_, data) => {
        const level = hls.levels[data.level];
        if (level) message('quality-state', `Active: ${level.width}×${level.height}${hls.autoLevelEnabled ? ' / Auto' : ' / Manual'}`);
      });
      hls.on(Hls.Events.ERROR, (_, data) => {
        if (data.fatal) message('playback-state', `Playback error: ${data.details}`, true);
      });
      hls.loadSource(descriptor.url);
      hls.attachMedia(video);
    } else if (video.canPlayType('application/vnd.apple.mpegurl')) {
      video.src = descriptor.url;
      message('quality-state', 'Native HLS: المتصفح يتحكم في الجودة.');
    } else {
      message('playback-state', 'المتصفح لا يدعم HLS أو MediaSource.', true);
    }
  } catch (error) {
    if (id === selectedId && generation === playbackGeneration)
      message('playback-state', error.message, true);
  } finally {
    if (playbackLoadingFor === id) playbackLoadingFor = null;
  }
}

function renderActions(status) {
  $('refresh-status').disabled = !selectedId;
  $('retry').disabled = actionBusy || status.state !== 'Failed' || status.error?.retryable !== true;
  $('delete').disabled = actionBusy || !deletableStates.has(status.state);
}

function renderStatus(status) {
  const state = status.stage ? `${status.state} / ${status.stage}` : status.state;
  message('state', `${state}${status.error ? ` — ${status.error.code}` : ''}`, status.state === 'Failed');
  $('status').textContent = JSON.stringify(status, null, 2);
  renderActions(status);
  if (status.state === 'Ready') {
    if (!playingUrl) void loadPlayback(status.videoId);
  } else if (playingUrl || playbackLoadingFor) {
    clearPlayback();
  }
}

async function refreshStatus() {
  if (!selectedId) return;
  stopPolling();
  const id = selectedId;
  try {
    const status = await api(`/api/v1/videos/${encodeURIComponent(id)}`);
    if (id !== selectedId) return;
    renderStatus(status);
    if (pollingStates.has(status.state)) {
      statusTimer = setTimeout(() => void refreshStatus(), 1500);
    }
  } catch (error) {
    if (id === selectedId) message('state', error.message, true);
  }
}

function follow(id) {
  if (!videoIdPattern.test(id)) throw new Error('Video ID غير صحيح.');
  stopPolling();
  clearPlayback();
  selectedId = id;
  $('video-id').value = id;
  $('refresh-status').disabled = false;
  $('retry').disabled = true;
  $('delete').disabled = true;
  $('status').textContent = '';
  message('state', 'جاري تحميل حالة الفيديو...');
  history.replaceState(null, '', `/?videoId=${encodeURIComponent(id)}`);
  void refreshStatus();
}

function listParameters() {
  const limit = Number($('list-limit').value);
  if (!Number.isInteger(limit) || limit < 1 || limit > 100) throw new Error('Page size يجب أن يكون من 1 إلى 100.');
  const query = new URLSearchParams({ limit: String(limit) });
  if ($('list-state').value) query.set('state', $('list-state').value);
  if (listCursors[pageIndex]) query.set('cursor', listCursors[pageIndex]);
  return query;
}

function renderList(items) {
  const tbody = $('video-list');
  tbody.replaceChildren();
  for (const item of items) {
    const row = document.createElement('tr');
    for (const value of [item.title, item.state, item.createdAtUtc, item.videoId]) {
      const cell = document.createElement('td');
      cell.textContent = value;
      if (value === item.videoId) cell.className = 'id-cell';
      row.append(cell);
    }
    const cell = document.createElement('td');
    const button = document.createElement('button');
    button.type = 'button';
    button.className = 'secondary';
    button.textContent = 'فتح';
    button.addEventListener('click', () => follow(item.videoId));
    cell.append(button);
    row.append(cell);
    tbody.append(row);
  }
  message('list-message', items.length ? `${items.length} فيديو في هذه الصفحة.` : 'لا توجد فيديوهات في هذه الصفحة.');
}

async function refreshList(reset = false) {
  if (reset) { listCursors = [null]; pageIndex = 0; }
  const generation = ++listGeneration;
  try {
    const page = await api(`/api/v1/videos?${listParameters()}`);
    if (generation !== listGeneration) return;
    nextCursor = page.nextCursor;
    renderList(page.items);
    $('page-number').textContent = `صفحة ${pageIndex + 1}`;
    $('previous-page').disabled = pageIndex === 0;
    $('next-page').disabled = !nextCursor;
  } catch (error) {
    if (generation === listGeneration) message('list-message', error.message, true);
  }
}

async function createAndUpload(event) {
  event.preventDefault();
  if (actionBusy) return;
  const file = $('file').files[0];
  const title = $('title').value.trim();
  if (!file || !title || !file.size || file.size > maxUploadBytes) {
    message('create-message', 'اختر ملفًا غير فارغ لا يتجاوز 512 MiB، واكتب عنوانًا.', true);
    return;
  }

  const fingerprint = fingerprintOf(title, file);
  // نفس المفتاح لنفس العملية فقط. لو تغيّر العنوان أو الملف نبدأ Create جديدة.
  if (pendingCreate.fingerprint && pendingCreate.fingerprint !== fingerprint) newCreateOperation(fingerprint);
  else { pendingCreate.fingerprint = fingerprint; savePendingCreate(); }
  actionBusy = true;
  $('upload').disabled = true;
  $('new-key').disabled = true;
  let created = null;
  try {
    message('create-message', 'جاري إنشاء السجل...');
    created = await api('/api/v1/videos', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'Idempotency-Key': pendingCreate.key },
      body: JSON.stringify({ title })
    });
    // قد يرجع Create السابق الفيديو نفسه؛ نفحص حالته قبل إرسال bytes مرة أخرى.
    const current = await api(created.statusUrl);
    if (current.state === 'Created') {
      message('create-message', 'جاري رفع الملف...');
      await api(created.uploadUrl, { method: 'PUT', headers: { 'Content-Type': 'application/octet-stream' }, body: file });
      message('create-message', 'تم قبول الرفع. تابع الحالة أدناه.');
      newCreateOperation();
    } else if (current.state === 'Uploading') {
      // إذا كان الرفع جاريًا، نحتفظ بالمفتاح حتى تتضح نتيجته أو يعود الفيديو إلى Created.
      message('create-message', 'يوجد Upload قيد التنفيذ لنفس الفيديو. احتفظنا بالمفتاح حتى تتضح النتيجة.');
    } else {
      message('create-message', `الطلب بنفس المفتاح أعاد فيديو موجودًا (${current.state})؛ لم يُرفع الملف مرة أخرى.`);
      newCreateOperation();
    }
  } catch (error) {
    // عند غموض نتيجة Create أو Upload نحتفظ بالمفتاح للعثور على السجل نفسه عند الإعادة.
    message('create-message', `${error.message} — احتفظنا بالمفتاح لإعادة المحاولة.`, true);
  } finally {
    actionBusy = false;
    $('upload').disabled = false;
    $('new-key').disabled = false;
    if (created?.videoId) follow(created.videoId);
    void refreshList(true);
  }
}

async function retrySelected() {
  if (!selectedId || actionBusy) return;
  const id = selectedId;
  actionBusy = true;
  $('retry').disabled = true;
  $('delete').disabled = true;
  try {
    await api(`/api/v1/videos/${encodeURIComponent(id)}/retry`, { method: 'POST' });
    if (id === selectedId) await refreshStatus();
    void refreshList(true);
  } catch (error) { message('state', error.message, true); }
  finally { actionBusy = false; if (id === selectedId) void refreshStatus(); }
}

async function deleteSelected() {
  if (!selectedId || actionBusy) return;
  const id = selectedId;
  if (!confirm(`حذف الفيديو ${id}؟ سيتم إيقاف Playback وتنظيف الملفات بواسطة Worker.`)) return;
  actionBusy = true;
  $('retry').disabled = true;
  $('delete').disabled = true;
  try {
    await api(`/api/v1/videos/${encodeURIComponent(id)}`, { method: 'DELETE' });
    if (id === selectedId) { clearPlayback(); await refreshStatus(); }
    void refreshList(true);
  } catch (error) { message('state', error.message, true); }
  finally { actionBusy = false; if (id === selectedId) void refreshStatus(); }
}

async function checkHealth() {
  const results = await Promise.all(['/health/live', '/health/ready'].map(async route => {
    try { const response = await fetch(route); return `${route}: ${response.status} ${response.ok ? 'OK' : 'Unavailable'}`; }
    catch (error) { return `${route}: ${error.message}`; }
  }));
  message('health-state', results.join(' | '));
}

$('upload-form').addEventListener('submit', event => void createAndUpload(event));
$('new-key').addEventListener('click', () => { newCreateOperation(); message('create-message', 'بدأت عملية Create جديدة بمفتاح جديد.'); });
$('load').addEventListener('click', () => { try { follow($('video-id').value.trim()); } catch (error) { message('state', error.message, true); } });
$('refresh-status').addEventListener('click', () => void refreshStatus());
$('retry').addEventListener('click', () => void retrySelected());
$('delete').addEventListener('click', () => void deleteSelected());
$('refresh-list').addEventListener('click', () => void refreshList(true));
$('list-state').addEventListener('change', () => void refreshList(true));
$('list-limit').addEventListener('change', () => void refreshList(true));
$('previous-page').addEventListener('click', () => { if (pageIndex > 0) { pageIndex--; void refreshList(); } });
$('next-page').addEventListener('click', () => { if (nextCursor) { listCursors[++pageIndex] = nextCursor; void refreshList(); } });
$('check-health').addEventListener('click', () => void checkHealth());
$('quality').addEventListener('change', () => { if (hls) hls.currentLevel = Number($('quality').value); });
for (const [name, fraction] of [['seek-start', .05], ['seek-middle', .5], ['seek-end', .9]]) {
  $(name).addEventListener('click', () => {
    const video = $('player');
    if (Number.isFinite(video.duration)) video.currentTime = video.duration * fraction;
  });
}
$('player').addEventListener('playing', () => message('playback-state', 'Playing'));
$('player').addEventListener('pause', () => { if (playingUrl) message('playback-state', 'Paused'); });
$('player').addEventListener('ended', () => message('playback-state', 'Ended'));
$('player').addEventListener('seeked', () => message('playback-state', `Seeked: ${$('player').currentTime.toFixed(2)}s`));

savePendingCreate();
void refreshList();
const savedId = new URLSearchParams(location.search).get('videoId');
if (savedId) {
  try { follow(savedId); }
  catch (error) { message('state', error.message, true); }
}
