'use strict';

// ─────────────────────────────────────────────────────────────
// Flow 폰
//
// PC의 Flow와 구글 드라이브의 'Flow 폰' 폴더로 이어진다. 파일은 둘뿐이다.
//   phone-view.json  — PC가 쓴다. 오늘 화면 그대로. 폰은 읽기만.
//   phone-inbox.json — 폰이 쓴다. 체크·추가한 '일'을 쌓아 둔다. PC는 읽기만.
// 한 파일을 두 쪽이 같이 쓰면 나중에 쓴 쪽이 앞의 것을 덮는다.
// 쓰는 쪽을 하나로 못박아 그런 일이 구조적으로 안 생기게 했다.
//
// 계산(날짜 넘김·연속 기록·"내일 3시" 읽기)은 전부 PC가 한다.
// 폰은 받은 화면에 아직 PC가 못 받은 일을 얹어 보여 줄 뿐이다.
// ─────────────────────────────────────────────────────────────

// 구글 클라우드 콘솔에서 만든 '웹 애플리케이션' 클라이언트 ID. 원래 공개되는 값이다.
const CLIENT_ID = '909779692688-a8k32ia40o527lkeilt712d9nt6nr09s.apps.googleusercontent.com';

// 구글이 심사 없이 내주는 가장 좁은 권한. 이 앱이 직접 만든 파일만 만질 수 있다.
const SCOPE = 'https://www.googleapis.com/auth/drive.file';

// PC 쪽 PhoneLinkStore 와 반드시 같아야 한다.
const FOLDER_NAME = 'Flow 폰';
const INBOX_NAME = 'phone-inbox.json';
const VIEW_NAME = 'phone-view.json';

const DEMO = new URLSearchParams(location.search).has('demo');

/** 화면 맨 아래 진단 줄에 보이는 판. 고칠 때마다 index.html 의 ?v= 와 함께 올린다. */
const APP_VERSION = 'v19';

/** 켜져 있는 동안 이만큼마다 PC 쪽 변경을 가져온다. */
const REFRESH_EVERY_MS = 30_000;

/** 연달아 체크하면 모아서 한 번에 보낸다. 체크마다 올리면 드라이브가 그만큼 일한다. */
const FLUSH_DELAY_MS = 700;

// ───────── 이 폰에만 남는 것
//
// 보기용(?demo) 화면은 아무것도 남기지 않는다. 같은 주소라 저장소를 같이 쓰는데,
// 거기서 누른 가짜 체크가 남으면 나중에 진짜로 연결할 때 PC로 넘어가 버린다.

function isQuotaError(error) {
  return error?.name === 'QuotaExceededError' || error?.name === 'NS_ERROR_DOM_QUOTA_REACHED' || error?.code === 22 || error?.code === 1014;
}

const local = DEMO ? {
  get(key, fallback) { return fallback; },
  set() { return true; },
  remove() {}
} : {
  get(key, fallback) {
    try {
      const raw = localStorage.getItem('flow.' + key);
      return raw == null ? fallback : JSON.parse(raw);
    } catch { return fallback; }
  },
  /**
   * 남겼으면 true. 자리가 모자라면(큰 메모 글·임시 글) 다시 받으면 되는 PC 화면(view)을 비우고 한 번 더 해 본다.
   * 그래도 못 남기면(사생활 모드 등) false — 부른 쪽이 '남겼다'고 믿고 글을 버리지 않게.
   */
  set(key, value) {
    const raw = JSON.stringify(value);
    try {
      localStorage.setItem('flow.' + key, raw);
      return true;
    } catch (error) {
      if (key === 'view' || !isQuotaError(error)) return false;
      try {
        localStorage.removeItem('flow.view');
        localStorage.setItem('flow.' + key, raw);
        return true;
      } catch { return false; }
    }
  },
  remove(key) {
    try { localStorage.removeItem('flow.' + key); } catch { /* */ }
  }
};

const state = {
  phase: 'boot',                       // signin · today · waiting-pc
  view: local.get('view', null),       // 마지막으로 받은 PC 화면
  pending: local.get('pending', []),   // 아직 PC가 반영 안 한 일 = inbox 내용
  dirty: local.get('dirty', false),    // inbox 에 아직 못 올린 것이 있는지
  rev: 0,                              // 일을 쌓을 때마다 1씩. 보내는 사이 새로 누른 게 있는지 가린다
  sent: new Set(local.get('sent', [])),// 드라이브에 올라간 것이 확인된 일
  authStuck: false,                    // 구글 창이 결과를 안 돌려줬다
  errorDetail: '',
  ids: local.get('ids', null),         // 드라이브 안의 폴더·파일 번호
  token: null,
  tokenExpires: 0,
  busy: false,
  error: null,
  showDone: false,
  showUpcoming: local.get('showUpcoming', false),
  relay: DEMO ? null : local.get('relay', null), // 로그인 없이 쓰기: { url, key }
  editing: null,                       // 고치기 창에 띄운 항목의 Id
  memoMenu: null,                      // … 메뉴를 띄운 메모의 Id
  confirmDelete: false,                // 삭제를 한 번 눌렀다
  fetchedAt: local.get('fetchedAt', 0),
  tab: local.get('tab', 'today') === 'memo' ? 'memo' : 'today', // 바닥 탭(오늘 · 메모). 연 메모는 기억하지 않는다
  memoOpen: null,                      // 읽기 화면에 띄운 메모의 Id
  memoFrom: 'memo',                    // 메모를 연 탭(오늘 줄의 메모 아이콘 · 메모 목록). ‹ 가 그리로 돌아간다
  draft: '',                           // 빠른 추가 칸에 적던 글. 탭을 바꾸거나 메모를 열었다 와도 남는다
  memoSearch: '',                      // 메모 탭 검색칸
  memoTag: null,                       // 메모 탭에서 고른 태그 칩
  memoListScroll: 0                    // 메모를 열 때 연 화면이 내려가 있던 자리. 돌아오면 그 자리로
};

// ───────── 날짜

const WEEKDAYS = ['일요일', '월요일', '화요일', '수요일', '목요일', '금요일', '토요일'];

function pad(n) { return String(n).padStart(2, '0'); }

function isoDate(d) { return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`; }

/** PC가 읽는 꼴(시간대 표시 없는 로컬 시각). PC와 폰이 같은 시간대라는 전제다. */
function localIso(d) {
  return `${isoDate(d)}T${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
}

function dayStartHour() { return state.view?.DayStartHour ?? 4; }

/** 새벽 4시 기준 '오늘'. PC의 DayEngine.LogicalDate 와 같은 계산. */
function logicalToday(now = new Date()) {
  return isoDate(new Date(now.getTime() - dayStartHour() * 3600_000));
}

function parseDate(iso) {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(y, m - 1, d);
}

/** "2026-10-06" 에서 n일 뒤. 달력으로 세므로 서머타임과 상관없다. */
function addDays(iso, n) {
  const d = parseDate(iso);
  d.setDate(d.getDate() + n);
  return isoDate(d);
}

function agoText(iso) {
  if (!iso) return '';
  const then = new Date(iso);
  const minutes = Math.round((Date.now() - then.getTime()) / 60000);
  if (minutes < 1) return '방금';
  if (minutes < 60) return `${minutes}분 전`;
  if (isoDate(then) === isoDate(new Date())) return `${then.getHours()}:${pad(then.getMinutes())}`;
  return `${then.getMonth() + 1}/${then.getDate()} ${then.getHours()}:${pad(then.getMinutes())}`;
}

function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, c => {
    const r = crypto.getRandomValues(new Uint8Array(1))[0] & 15;
    return (c === 'x' ? r : (r & 3) | 8).toString(16);
  });
}

function esc(s) {
  return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
}

// ───────── 구글 로그인
//
// 브라우저만으로는 오래 가는 열쇠(refresh token)를 받을 수 없다. 1시간짜리 열쇠를 쓰고,
// 다 되면 다시 받는다. 다시 받을 때 구글이 작은 창을 띄우는데, 창은 사람이 누른 그 순간에만
// 열 수 있다 — 그래서 열쇠가 없을 때는 저절로 받지 않고, 다음에 무언가를 누를 때 받는다.

let tokenClient = null;

function waitForGoogle(timeoutMs = 6000) {
  return new Promise(resolve => {
    const started = Date.now();
    (function poll() {
      if (window.google?.accounts?.oauth2) return resolve(true);
      if (Date.now() - started > timeoutMs) return resolve(false);
      setTimeout(poll, 100);
    })();
  });
}

/** 드라이브와 주고받을 수 있는지. 중계를 쓰면 열쇠가 필요 없으니 언제나 그렇다. */
function hasToken() {
  return DEMO || !!state.relay || (state.token && Date.now() < state.tokenExpires - 60_000);
}

function restoreToken() {
  const saved = local.get('token', null);
  if (saved && Date.now() < saved.expires - 60_000) {
    state.token = saved.value;
    state.tokenExpires = saved.expires;
  }
}

/** 반드시 사람이 누른 처리 안에서 부를 것. 그렇지 않으면 브라우저가 창을 막는다. */
async function requestToken() {
  if (hasToken()) return true;
  if (!CLIENT_ID) { toast('아직 구글 연결을 준비하고 있어요'); return false; }
  if (!await waitForGoogle()) { toast('구글 로그인을 불러오지 못했어요'); return false; }

  // 지난번 계정을 알려 주면 구글이 계정 고르는 화면을 건너뛰고 창을 바로 닫는다.
  // 열쇠를 다시 받는 일이 '번쩍 하고 끝'이 된다.
  tokenClient ??= google.accounts.oauth2.initTokenClient({
    client_id: CLIENT_ID,
    scope: SCOPE,
    hint: local.get('hint', undefined),
    callback: () => {}
  });

  return new Promise(resolve => {
    // 설치한 앱으로 띄우면 구글 창이 끝나도 결과가 안 돌아오는 경우가 있다. 무작정 기다리지 않는다.
    const giveUp = setTimeout(() => {
      state.authStuck = true;
      toast('구글 연결 창이 돌아오지 않았어요');
      render();
      resolve(false);
    }, 60_000);

    tokenClient.callback = response => {
      clearTimeout(giveUp);
      if (response.error || !response.access_token) return resolve(false);
      state.token = response.access_token;
      state.tokenExpires = Date.now() + Number(response.expires_in || 3600) * 1000;
      state.authStuck = false;
      local.set('token', { value: state.token, expires: state.tokenExpires });
      local.set('connected', true);
      rememberAccount();
      resolve(true);
    };
    tokenClient.error_callback = () => { clearTimeout(giveUp); resolve(false); };
    tokenClient.requestAccessToken({ prompt: local.get('connected', false) ? '' : 'consent' });
  });
}

/** 연결한 계정의 메일 주소를 적어 둔다. 다음에 열쇠를 받을 때 계정 고르기를 건너뛰는 데만 쓴다. */
async function rememberAccount() {
  if (local.get('hint', null)) return;
  try {
    const json = await (await drive('/drive/v3/about?fields=user(emailAddress)')).json();
    if (json?.user?.emailAddress) local.set('hint', json.user.emailAddress);
  } catch { /* 없어도 계정 고르기 화면이 한 번 더 뜰 뿐이다 */ }
}

// ───────── 드라이브

class AuthError extends Error {}
class GoneError extends Error {}

/** 요청 하나의 시간 제한. 멈춘 요청이 refreshing 을 잡고 있으면 뒤의 새로고침이 다 같이 기다린다. */
const REQUEST_TIMEOUT_MS = 20_000;

/** 화면을 떠나는 중(숨겨짐 · 닫힘)인지. 그때 보내는 요청은 keepalive — 페이지가 멈춰도 끝까지 간다. */
let leaving = false;

async function timedFetch(url, init = {}) {
  const ctrl = typeof AbortController === 'function' ? new AbortController() : null;
  const timer = ctrl ? setTimeout(() => ctrl.abort(), REQUEST_TIMEOUT_MS) : 0;
  // keepalive 는 본문 64KB 까지만 된다.
  const keepalive = leaving && typeof init.body === 'string' && utf8Bytes(init.body) < 60_000;
  try {
    return await fetch(url, { ...init, ...(ctrl ? { signal: ctrl.signal } : {}), ...(keepalive ? { keepalive: true } : {}) });
  } catch (error) {
    if (error?.name === 'AbortError') throw new Error('응답이 20초 넘게 없어요');
    throw error;
  } finally {
    clearTimeout(timer);
  }
}

async function drive(path, options = {}) {
  const response = await timedFetch('https://www.googleapis.com' + path, {
    ...options,
    cache: 'no-store',
    headers: { Authorization: 'Bearer ' + state.token, ...(options.headers || {}) }
  });

  if (response.status === 401) {
    state.token = null;
    local.remove('token');
    throw new AuthError();
  }
  if (response.status === 404) throw new GoneError();
  if (!response.ok) throw new Error('drive ' + response.status);
  return response;
}

async function findOne(query) {
  const params = new URLSearchParams({ q: query, fields: 'files(id,name)', spaces: 'drive', pageSize: '10' });
  const json = await (await drive('/drive/v3/files?' + params)).json();
  return json.files?.[0] ?? null;
}

async function createFolder(name) {
  const response = await drive('/drive/v3/files?fields=id', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ name, mimeType: 'application/vnd.google-apps.folder' })
  });
  return response.json();
}

async function createFile(name, parent, content) {
  const boundary = 'flow' + Math.random().toString(16).slice(2);
  const meta = { name, parents: [parent], mimeType: 'application/json' };
  const body =
    `--${boundary}\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n${JSON.stringify(meta)}\r\n` +
    `--${boundary}\r\nContent-Type: application/json\r\n\r\n${content}\r\n` +
    `--${boundary}--`;

  const response = await drive('/upload/drive/v3/files?uploadType=multipart&fields=id', {
    method: 'POST',
    headers: { 'Content-Type': `multipart/related; boundary=${boundary}` },
    body
  });
  return response.json();
}

/**
 * 'Flow 폰' 폴더와 두 파일을 찾고, 없으면 만든다.
 * 이 앱이 만든 것만 보이는 권한이라, 찾으면 그건 언제나 우리가 만든 것이다.
 */
async function ensureLink() {
  if (state.relay) return null;        // 중계가 폴더와 파일을 찾는다
  if (state.ids) return state.ids;

  const folderQuery = `name='${FOLDER_NAME}' and mimeType='application/vnd.google-apps.folder' and trashed=false`;
  const folder = await findOne(folderQuery) ?? await createFolder(FOLDER_NAME);

  const inside = name => `name='${name}' and '${folder.id}' in parents and trashed=false`;
  const inbox = await findOne(inside(INBOX_NAME)) ??
    await createFile(INBOX_NAME, folder.id, JSON.stringify({ Version: 1, Ops: state.pending }));
  const view = await findOne(inside(VIEW_NAME)) ??
    await createFile(VIEW_NAME, folder.id, '{}');

  state.ids = { folder: folder.id, inbox: inbox.id, view: view.id };
  local.set('ids', state.ids);
  return state.ids;
}

async function readView() {
  const text = await (await drive(`/drive/v3/files/${state.ids.view}?alt=media`)).text();
  try { return JSON.parse(text); } catch { return null; }   // PC가 쓰는 도중이면 다음에 다시
}

async function readInbox() {
  const text = await (await drive(`/drive/v3/files/${state.ids.inbox}?alt=media`)).text();
  try {
    const json = JSON.parse(text);
    return Array.isArray(json?.Ops) ? json.Ops : [];
  } catch {
    return [];
  }
}

// ───────── 중계 (로그인 없이 쓰기)
//
// 내 구글 계정에 둔 Apps Script(docs/relay.gs)가 '나'로 돌며 드라이브 파일을 대신 읽고 쓴다.
// 폰은 그 주소와 KEY 만 알면 된다. 구글 로그인 창이 뜰 일이 없다.

const RELAY_ERRORS = {
  key: '중계 열쇠가 맞지 않아요',
  parse: '중계 응답을 읽지 못했어요 — 배포의 액세스 권한이 \'모든 사용자\'인지 확인해 주세요'
};

/**
 * 중계에 못 닿았거나 엉뚱한 답(JSON 아님)이 왔을 때의 말. 그냥 오프라인이거나, 전에 잘 되던 중계가 잠깐 막힌 것(잠금 시간 초과 ·
 * 드라이브 오류)을 권한 문제로 말하지 않는다. 권한 안내는 한 번도 된 적이 없을 때만.
 */
function relayDownMessage(firstTime) {
  if (navigator.onLine === false) return '오프라인 · 연결되면 보내요';
  if (local.get('relayOk', false)) return '중계가 잠시 응답하지 않아요';
  return firstTime;
}

async function relayCall(relay, body) {
  let response;
  try {
    response = body
      ? await timedFetch(relay.url, {
          method: 'POST',
          // text/plain 이어야 브라우저가 사전 확인(CORS preflight) 없이 보낸다. Apps Script 는 그걸 못 받는다.
          headers: { 'Content-Type': 'text/plain;charset=utf-8' },
          body: JSON.stringify({ key: relay.key, ...body }),
          cache: 'no-store'
        })
      : await timedFetch(`${relay.url}?key=${encodeURIComponent(relay.key)}&t=${Date.now()}`, { cache: 'no-store' });
  } catch (error) {
    const timedOut = String(error?.message || '').startsWith('응답이');
    throw new Error(relayDownMessage(timedOut ? error.message
      : '중계에 닿지 못했어요 — 액세스 권한이 \'모든 사용자\'인지, 권한 승인을 끝냈는지 확인해 주세요'));
  }

  if (!response.ok) throw new Error('중계 ' + response.status + (response.status === 404 ? ' — 주소가 틀렸거나 배포가 지워졌어요' : ''));
  let json;
  try { json = await response.json(); } catch { throw new Error(relayDownMessage(RELAY_ERRORS.parse)); }
  if (!json?.ok) throw new Error(RELAY_ERRORS[json?.error] ?? ('중계: ' + (json?.error || '알 수 없음')));
  if (!local.get('relayOk', false)) local.set('relayOk', true);
  return json;
}

/**
 * 받은 화면을 들인다. PC 가 바꾼 것이 없으면(GeneratedAt 이 같음 — PC 는 내용이 바뀔 때만 파일을 쓴다)
 * 받은 때만 적고 false: 큰 화면을 이 폰에 다시 남기거나 다시 그리지 않는다.
 */
function applyView(view) {
  if (!view?.Today) return false;
  state.fetchedAt = Date.now();
  local.set('fetchedAt', state.fetchedAt);
  if (state.view?.GeneratedAt && view.GeneratedAt === state.view.GeneratedAt && view.Today === state.view.Today) return false;
  state.view = view;
  local.set('view', view);
  return true;
}

/**
 * 여러 곳에서 모은 일을 번호로 합친다. 사람이 일을 '취소해서 지우는' 경우는 없으므로
 * 합집합이 언제나 맞다. PC가 이미 받아 간 것만 뺀다.
 */
function mergeOps(lists, applied) {
  const byId = new Map();
  for (const list of lists) {
    for (const op of list ?? []) {
      if (op?.Id && !applied.has(op.Id) && !byId.has(op.Id)) byId.set(op.Id, op);
    }
  }
  return [...byId.values()].sort((a, b) => a.At.localeCompare(b.At) || a.Id.localeCompare(b.Id));
}

function sameIds(a, b) {
  if (a.length !== b.length) return false;
  const ids = new Set(a.map(op => op.Id));
  return b.every(op => ids.has(op.Id));
}

/**
 * inbox 를 맞춘다: 드라이브에 있는 것 + 이 폰이 들고 있는 것 − PC가 받아 간 것.
 *
 * 덮어쓰지 않고 합치는 이유: 폰에서 Flow가 두 군데 열려 있으면(크롬 탭과 홈 화면 아이콘)
 * 각자 자기가 아는 것만 써서 서로의 체크를 지웠다. 실제로 체크 하나가 그렇게 사라졌다.
 *
 * 보내는 사이에 새로 누른 것이 있으면 '다 보냈음'으로 치지 않고 한 번 더 보낸다.
 * 예전에는 그 사이 누른 체크가 '보냈음' 표시에 묻혀 영영 안 갔다.
 */
/** inbox 를 올리는 중인지. 올리는 중인 일은 이미 저쪽에 닿았을 수 있어 합치지(queueMemoSave) 않는다. */
let uploading = 0;

/** 일이 드라이브에 간 것을 이 폰이 처음 안 때(메모리에만). 'PC 가 너무 오래 안 받음'을 보낸 때부터 잰다. */
const sentAt = new Map();

async function syncInbox(remoteGiven) {
  const rev = state.rev;
  const applied = new Set(state.view?.AppliedOps ?? []);
  // 중계는 받은 것을 저쪽에서 합치므로 먼저 읽어 올 필요가 없다. 보내기만 하면 된다.
  const remote = remoteGiven ?? (state.relay ? null : await readInbox());

  const merged = mergeOps([remote ?? [], local.get('pending', []), state.pending], applied);
  state.pending = merged;
  local.set('pending', merged);

  let onDrive = merged.map(op => op.Id);
  const upload = !remote || !sameIds(remote, merged);
  if (upload) {
    uploading++;
    try {
      if (state.relay) {
        const json = await relayCall(state.relay, { ops: merged });
        onDrive = (json.inbox ?? []).map(op => op.Id);
      } else {
        await drive(`/upload/drive/v3/files/${state.ids.inbox}?uploadType=media`, {
          method: 'PATCH',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ Version: 1, Ops: merged })
        });
      }
    } finally {
      uploading--;
    }
  }

  // 여기까지 왔으면 이 일들은 드라이브에 있다. '아직 폰에만 있음'과 'PC가 받기를 기다림'을 가르는 표시.
  state.sent = new Set(onDrive);
  local.set('sent', [...state.sent]);
  for (const id of onDrive) if (!sentAt.has(id)) sentAt.set(id, Date.now());
  pruneMemoDrafts();   // 자리가 모자라 남겨 둔 저장 글이 이제 드라이브에 갔으면 버린다

  if (state.rev === rev) {
    state.dirty = false;
    local.set('dirty', false);
  } else {
    scheduleFlush();
  }
  return upload && merged.length > 0;   // 보낼 일이 있어 올렸는지(뒤따라 받기를 할지)
}

/** 폴더나 파일을 사람이 지웠다. 번호를 잊고 처음부터 다시 찾거나 만든다. */
async function withLink(work) {
  await ensureLink();
  try {
    return await work();
  } catch (error) {
    if (!(error instanceof GoneError)) throw error;
    state.ids = null;
    local.remove('ids');
    await ensureLink();
    return work();
  }
}

// ───────── 주고받기

let refreshing = null;

async function refresh() {
  if (DEMO || !hasToken()) { render(); return; }
  if (refreshing) return refreshing;

  refreshing = (async () => {
    // 바쁨은 아이콘 · 상태 줄만 바꾼다. 화면을 통째로 다시 그리면 그 순간 누른 체크가 씹힐 수 있다.
    setBusy(true);
    const before = { view: state.view, pending: state.pending, error: state.error, detail: state.errorDetail, phase: state.phase };

    try {
      if (state.relay) {
        // 한 번에 화면과 inbox 를 같이 받는다.
        const json = await relayCall(state.relay, null);
        applyView(json.view);
        await syncInbox(json.inbox ?? []);
      } else {
        await withLink(async () => {
          applyView(await readView());

          // 새로고침할 때마다 inbox 를 맞춘다. PC가 받아 간 것은 빠지고,
          // 이 폰에 남아 있는데 드라이브에 없는 것(전에 못 보낸 것)은 이때 다시 간다.
          await syncInbox();
        });
      }

      state.error = null;
      // 설정 화면에서 주소를 붙여넣는 중이면 그대로 둔다.
      if (state.phase !== 'setup') state.phase = state.view?.Today ? 'today' : 'waiting-pc';
    } catch (error) {
      state.error = error instanceof AuthError ? 'auth' : 'net';
      state.errorDetail = error instanceof AuthError ? '' : String(error?.message || error);
    } finally {
      state.busy = false;
      refreshing = null;
      // 바뀐 게 있을 때만 다시 그린다. PC 화면이 그대로면(대부분의 30초) 상태 줄만.
      const changed = state.view !== before.view || !sameIds(state.pending, before.pending)
        || state.error !== before.error || state.errorDetail !== before.detail || state.phase !== before.phase
        || logicalToday() !== renderedDay || ringSignature() !== renderedRings;
      if (changed) render();
      else setBusy(false);
    }
  })();

  return refreshing;
}

/** 새로고침 아이콘을 돌리고 상태 줄만 다시 쓴다(다시 그리지 않는다). 기다리는 화면은 단추 글이 바뀌어 그냥 그린다. */
function setBusy(busy) {
  state.busy = busy;
  if (state.phase === 'waiting-pc' && !state.view?.Today) { render(); return; }
  for (const el of app.querySelectorAll('.icon-btn[data-act="refresh"]')) el.classList.toggle('spinning', busy);
  updateStatus();
}

/** 화면 안의 상태 줄을 지금 상태로 바꿔 쓴다. */
function updateStatus() {
  if (pressing) { renderWanted = true; return; }   // 상태 줄을 누르는 중이면 그 단추를 갈아 끼우지 않는다
  const html = statusLine();
  for (const el of app.querySelectorAll('.status')) el.outerHTML = html;
  for (const el of app.querySelectorAll('.band-slot')) setHtml(el, bandHtml());
  for (const el of app.querySelectorAll('.status-sub')) el.textContent = statusInfo().sub;
}

let flushTimer = 0;

function scheduleFlush() {
  clearTimeout(flushTimer);
  flushTimer = setTimeout(flush, FLUSH_DELAY_MS);
}

/** 보낸 뒤 이만큼 지나 한 번 더 받는다 — PC 는 10초마다 inbox 를 보고 2초 뒤 화면을 쓴다. 30초를 기다리지 않게. */
const FOLLOW_UP_MS = 14_000;
let followTimer = 0;

async function flush() {
  if (DEMO || !state.dirty) return;
  if (!hasToken()) { render(); return; }

  let sent = false;
  try {
    sent = state.relay ? await syncInbox() : await withLink(() => syncInbox());
    state.error = null;
  } catch (error) {
    state.error = error instanceof AuthError ? 'auth' : 'net';
    state.errorDetail = error instanceof AuthError ? '' : String(error?.message || error);
  }
  render();
  if (sent) {
    clearTimeout(followTimer);
    followTimer = setTimeout(() => { if (document.visibilityState === 'visible') refresh(); }, FOLLOW_UP_MS);
  }
}

/** 지금 바로 보낸다(숨겨질 때 · 다시 연결될 때). 앱이 뒤로 가면 타이머가 멈춰 일이 묶이지 않게. */
function flushNow() {
  if (DEMO || !state.dirty || !hasToken()) return;
  clearTimeout(flushTimer);
  flush();
}

/**
 * 폰에서 한 일 하나를 쌓는다. 화면에는 바로 반영하고, 드라이브에는 모아서 보낸다.
 * extra 는 갈래마다 더 붙는 칸(메모 체크의 Line · Checked).
 */
function pushOp(kind, target, text, extra) {
  const now = new Date();
  let at = localIso(now);

  // 1초 안에 여럿이 생긴다(끝냈다가 바로 되돌리기, 둘을 이어 적기, 새 메모를 만들고 바로 연결).
  // PC 는 At 순으로 넣고 같은 초면 번호 순이라 거꾸로 들어갈 수 있다. 언제나 앞의 일보다 뒤의 시각을 쓴다.
  const last = state.pending.map(op => op.At).sort().pop();
  if (last && last >= at) at = localIso(new Date(new Date(last).getTime() + 1000));

  const op = {
    Id: uuid(),
    Kind: kind,
    Target: target ?? null,
    Text: text ?? null,
    At: at,
    Day: logicalToday(now),
    ...(extra ?? {})
  };
  state.pending.push(op);
  return { op, saved: commitPending() };
}

/** 쌓인 일을 이 폰에 남기고 보낼 차례로 둔다. 남기지 못했으면(자리 모자람) false — 일은 메모리에 있어 연결되면 간다. */
function commitPending() {
  state.rev++;
  state.dirty = true;
  const saved = local.set('pending', state.pending);
  local.set('dirty', true);
  render();
  scheduleFlush();
  return saved;
}

// ───────── 반복 말이 든 글

// PC 의 문장 읽기(QuickAddParser)와 같은 낱말 · 같은 경계. 앞은 줄 처음이나 공백, 뒤는 공백이나 줄 끝 —
// "매월당 방문" · "격주간지 읽기" 는 걸리지 않는다.
const REPEAT_WORDS = /(^|\s)(매월|매달|격주|\d+주마다|\d+일마다|\d+개월마다|분기마다|반기마다|매년)(?=\s|$)/;

/**
 * 빠른 추가를 어느 갈래로 보낼지. 새 반복 말이 있으면 'add-repeat' —
 * 옛 버전 PC 가 "매월 25일 정산"을 25일 마감의 할 일로 만들지 않게, 모르는 갈래로 보내 건드리지 못하게 한다.
 * 매일 · 매주 · 평일 · 주말은 옛 PC 도 똑같이 읽으므로 지금처럼 'add'.
 */
function addKindOf(text) {
  return REPEAT_WORDS.test(text) ? 'add-repeat' : 'add';
}

// ───────── 화면에 보일 것 = PC 화면 + 아직 못 받은 일

function composeView() {
  const view = state.view;
  if (!view?.Today) return null;

  const today = logicalToday();
  const stale = view.Today < today;   // PC가 아직 어제에 머물러 있다(밤새 꺼져 있었다)

  let routines = view.Routines.map(r => ({ ...r, kind: 'routine' }));
  let tasks = view.Tasks.map(t => ({ ...t, kind: 'task' }));
  let upcoming = (view.Upcoming ?? []).map(t => ({ ...t, kind: 'task' }));

  if (stale) {
    // 새 하루다. PC가 켜지면 체크가 풀릴 것들을 미리 풀어 보여 준다.
    // '남는' 루틴(매월 · 격주 …)은 어제 끝냈으면 오늘은 없고, 못 끝냈으면 하루 더 밀린 채 남는다.
    const late = Math.round((Date.parse(today) - Date.parse(view.Today)) / 86400000) || 0;
    routines = routines
      .filter(r => !(r.Sticky && r.Done))
      .map(r => ({ ...r, Done: false, Overdue: r.Sticky ? (r.Overdue ?? 0) + late : r.Overdue }));
    tasks = tasks.filter(t => !t.Done);

    // 예정이던 것 중 날이 온 것은 오늘로 내려온다. PC의 예정 탭이 하는 일과 같다.
    tasks.push(...upcoming.filter(t => t.Due <= today));
    upcoming = upcoming.filter(t => t.Due > today);
  }

  const applied = new Set(view.AppliedOps ?? []);
  const byId = new Map([...routines, ...tasks, ...upcoming].map(item => [item.Id, item]));
  const deleted = new Set();

  for (const op of [...state.pending].sort((a, b) => a.At.localeCompare(b.At))) {
    if (applied.has(op.Id)) continue;

    // add-repeat 은 반복 말(매월 · 격주 …)이 든 글. PC 가 받아 반복 루틴으로 만들 때까지 대기 줄로 보인다.
    if (op.Kind === 'add' || op.Kind === 'add-repeat') {
      const item = { Id: op.Id, Title: op.Text, Done: false, kind: 'task', waiting: true, Priority: 'None' };
      tasks.push(item);
      byId.set(op.Id, item);
    } else {
      const item = byId.get(op.Target);
      if (!item) continue;

      if (op.Kind === 'done' || op.Kind === 'undone') item.Done = op.Kind === 'done';
      else if (op.Kind === 'repeat-done' || op.Kind === 'repeat-undone') item.Done = op.Kind === 'repeat-done';
      else if (op.Kind === 'rename') item.Title = op.Text;
      else if (op.Kind === 'priority') item.Priority = op.Text;
      else if (op.Kind === 'delete') deleted.add(item.Id);
      else if (op.Kind === 'memo-link') item.MemoId = op.Text || null;   // 빈 글은 끊기
      else continue;

      item.waiting = true;
    }
  }

  if (deleted.size) {
    const keep = item => !deleted.has(item.Id);
    routines = routines.filter(keep);
    tasks = tasks.filter(keep);
    upcoming = upcoming.filter(keep);
  }

  // 예정에서 체크한 것은 오늘 끝낸 것이 되므로 오늘 쪽 '완료됨'으로 옮긴다.
  tasks.push(...upcoming.filter(t => t.Done));
  upcoming = upcoming.filter(t => !t.Done);

  return { today: stale ? today : view.Today, stale, routines, tasks, upcoming };
}

// ───────── 메모
//
// 글은 PC 가 phone-view.json 의 Memos 에 통째로 넣어 준다. 폰은 쓰고 고친 것을 '일'로 보낸다:
//   memo-save(본문 전체, Base = 보고 고친 판) · memo-check · memo-pin · memo-daily · memo-uncheck-all · memo-delete · memo-link
// 줄 나누기·검색·태그·판·서식 단추는 PC 의 MemoFormat · MemoQuery · MemoEditing 과 같은 규칙이어야 한다. 한쪽을 바꾸면 여기도 맞출 것.

const MEMO_RX = {
  lineBreak: /\r\n|\n|\r/,
  heading2: /^##\s+/,
  heading1: /^#\s+/,
  check: /^[ \t]*(?:-\s+)?\[([ xX]?)\]\s?/,
  numbered: /^[ \t]*(\d{1,3}\.)\s+/,
  bullet: /^[ \t]*[-*]\s+/,
  indent: /^[ \t]*/,
  // 목록에 보일 때 떼는 줄 머리 기호(MemoFormat.PlainLine)
  plainCheck: /^(?:[-*]\s+)?\[[ xX]?\](?:\s+|$)/,
  plainMark: /^(?:#{1,2}|\d{1,3}\.|[-*])(?:\s+|$)/
};

/** 줄 앞 공백·탭의 들여쓰기 단계. 2칸이 한 단계, 탭은 4칸, 많아도 6단계. */
function memoIndent(line) {
  let columns = 0;
  for (const ch of MEMO_RX.indent.exec(line)[0]) columns += ch === '\t' ? 4 : 1;
  return Math.min(Math.floor(columns / 2), 6);
}

/** 한 줄의 갈래. MemoFormat.Classify 와 같은 순서로 본다(## 를 # 보다 먼저). */
function classifyMemoLine(index, line) {
  const make = (kind, text, extra) => ({ index, kind, text, number: null, checked: false, indent: 0, ...extra });
  if (!line.trim()) return make('blank', '');

  let m = MEMO_RX.heading2.exec(line);
  if (m) return make('h2', line.slice(m[0].length));
  m = MEMO_RX.heading1.exec(line);
  if (m) return make('h1', line.slice(m[0].length));

  m = MEMO_RX.check.exec(line);
  if (m) return make('check', line.slice(m[0].length), { checked: m[1] === 'x' || m[1] === 'X', indent: memoIndent(line) });

  m = MEMO_RX.numbered.exec(line);
  if (m) return make('numbered', line.slice(m[0].length), { number: m[1], indent: memoIndent(line) });

  m = MEMO_RX.bullet.exec(line);
  if (m) return make('bullet', line.slice(m[0].length), { indent: memoIndent(line) });

  return make('text', line);
}

function memoLines(text) {
  return String(text ?? '').split(MEMO_RX.lineBreak).map((line, i) => classifyMemoLine(i, line));
}

/** 줄 머리 기호를 뗀 한 줄(MemoFormat.PlainLine). */
function plainMemoLine(line) {
  const trimmed = line.trim();
  const check = MEMO_RX.plainCheck.exec(trimmed);
  if (check) return trimmed.slice(check[0].length).trim();
  const mark = MEMO_RX.plainMark.exec(trimmed);
  return mark ? trimmed.slice(mark[0].length).trim() : trimmed;
}

/** 목록 줄 오른쪽의 고친 때. 1시간 안은 분, 오늘은 시간, 어제, 일주일 안은 n일 전, 그 밖은 날짜. */
function memoAgo(iso) {
  const at = Date.parse(iso);
  if (!at) return '';
  const minutes = Math.floor((Date.now() - at) / 60000);
  if (minutes < 1) return '방금';
  if (minutes < 60) return `${minutes}분 전`;
  const then = new Date(at);
  const today = isoDate(new Date());
  if (isoDate(then) === today) return `${Math.floor(minutes / 60)}시간 전`;
  const days = Math.round((parseDate(today) - parseDate(isoDate(then))) / 86400000);
  if (days === 1) return '어제';
  if (days < 7) return `${days}일 전`;
  if (then.getFullYear() !== new Date().getFullYear()) return `${then.getFullYear()}. ${then.getMonth() + 1}. ${then.getDate()}.`;
  return `${then.getMonth() + 1}/${then.getDate()}`;
}

/** 태그만 있는 줄(#AK넷 #업무). 태그는 칩으로 따로 보이므로 미리보기에서 뺀다. */
const TAG_ONLY_LINE = /^\s*(#[^\s#]+\s*)+$/;

/**
 * 목록의 흐린 첫머리: 제목 줄 다음 본문을 기호 떼고 한 줄로 접어 앞 80자(MemoFormat.PreviewOf).
 * PC 와 달리 태그만 있는 줄은 건너뛴다 — 휴대폰 목록에서 미리보기가 #… 로 시작하면 내용이 안 보인다.
 */
function memoPreview(text) {
  const lines = String(text ?? '').split(MEMO_RX.lineBreak);
  const first = lines.findIndex(l => l.trim());
  if (first < 0) return '';
  const folded = lines.slice(first + 1).filter(l => !TAG_ONLY_LINE.test(l))
    .map(plainMemoLine).join(' ').replace(/\s+/g, ' ').trim();
  if (folded.length <= 80) return folded;
  const cut = folded.slice(0, 80);
  return /[\uD800-\uDBFF]$/.test(cut) ? cut.slice(0, -1) : cut;
}

const lower = s => String(s ?? '').toLocaleLowerCase();
const bareTag = t => String(t ?? '').replace(/^#+/, '');

/** 고정 먼저, 최근에 고친 순, 같으면 제목 순(MemoQuery.Filter 의 정렬). */
function memoOrder(a, b) {
  return (b.Pinned ? 1 : 0) - (a.Pinned ? 1 : 0)
    || (Date.parse(b.Updated) || 0) - (Date.parse(a.Updated) || 0)
    || lower(a.Title).localeCompare(lower(b.Title), 'ko');
}

/**
 * 검색칸의 낱말이 모두 (제목 또는 본문)에 들어 있는 메모. 대소문자는 무시한다.
 * '#' 로 시작하는 낱말과 고른 태그 칩은 태그 조건이다(MemoQuery.Filter 와 같다).
 */
function filterMemos(memos, search, tag) {
  const words = [];
  const tags = [];
  for (const raw of String(search ?? '').split(/\s+/).filter(Boolean)) {
    if (raw.startsWith('#')) {
      const t = bareTag(raw);
      if (t) tags.push(lower(t));
    } else words.push(lower(raw));
  }
  const chosen = bareTag(String(tag ?? '').trim());
  if (chosen) tags.push(lower(chosen));

  return memos.filter(m => {
    const have = (m.Tags ?? []).map(t => lower(bareTag(t)));
    if (!tags.every(t => have.includes(t))) return false;
    const title = m.lowTitle ?? lower(m.Title);
    const body = m.lowText ?? lower(m.Text);
    return words.every(w => title.includes(w) || body.includes(w));
  }).sort(memoOrder);
}

/** 모든 태그(대소문자 무시로 합침). 메모 수 많은 순, 같으면 이름순(MemoQuery.AllTags). */
function allMemoTags(memos) {
  const counts = new Map();
  for (const m of memos) {
    const seen = new Set();
    for (const raw of m.Tags ?? []) {
      const name = bareTag(raw);
      const key = lower(name);
      if (!name || seen.has(key)) continue;
      seen.add(key);
      const entry = counts.get(key) ?? { name, count: 0 };
      entry.count++;
      counts.set(key, entry);
    }
  }
  return [...counts.values()]
    .sort((a, b) => b.count - a.count || lower(a.name).localeCompare(lower(b.name), 'ko'))
    .map(e => e.name);
}

/** PC 가 Memos 를 보내 주는지. 옛 PC 는 이 칸이 없다. */
function memosOfView() {
  return Array.isArray(state.view?.Memos) ? state.view.Memos : null;
}

/** 체크 일이 가리키는 줄: Line 줄이 같은 글의 체크 줄이면 그 줄, 아니면 같은 글의 첫 체크 줄(PC 와 같다). */
function findCheckLine(lines, line, text) {
  const want = String(text ?? '').trim();
  const matches = l => l.kind === 'check' && l.text.trim() === want;
  return (Number.isInteger(line) && lines[line] && matches(lines[line]) ? lines[line] : null) ?? lines.find(matches) ?? null;
}

/** 메모 갈래의 일인지(memo-check · memo-save · memo-pin · memo-daily · memo-uncheck-all · memo-delete · memo-link). */
function isMemoOp(op) {
  return String(op?.Kind ?? '').startsWith('memo-');
}

const MEMO_UNTITLED = '제목 없음';

/** 한 번에 보낼 수 있는 본문 크기(UTF-8). 본문 전체가 inbox 에 들어가 중계·드라이브를 거치므로 넉넉히 막는다. */
const MEMO_MAX_BYTES = 200 * 1024;

/** 목록·제목 줄에 보일 제목(MemoFormat.PlainTitle(TitleOf)): 첫 비어 있지 않은 줄에서 기호를 뗀 것. */
function memoTitleOf(text) {
  const first = String(text ?? '').split(MEMO_RX.lineBreak).find(l => l.trim());
  if (first == null) return MEMO_UNTITLED;
  return plainMemoLine(first) || first.trim();
}

/**
 * 본문의 #태그(MemoFormat.TagsOf): 나온 순서, 중복 없이, # 뺀 이름.
 * 앞 글자는 잡아서 버린다 — 뒤돌아보기 정규식(lookbehind)은 iOS 16.4 보다 옛 사파리가 읽지 못해 앱 전체가 안 뜬다.
 */
function memoTagsOf(text) {
  return [...new Set([...String(text ?? '').matchAll(/(^|\s)#([^\s#]+)/gm)].map(m => m[2]))];
}

/** 체크 칸 하나를 바꾼 줄(MemoFormat.SetMark). 체크 줄이 아니면 null. */
function setMemoMark(line, checked) {
  const m = /^([ \t]*(?:-\s+)?\[)([ xX]?)\]/.exec(line);
  if (!m) return null;
  if (!m[2] && !checked) return line;   // [] 는 이미 빈 칸
  return line.slice(0, m[1].length) + (checked ? 'x' : ' ') + line.slice(m[1].length + m[2].length);
}

/** 그 줄의 체크를 바꾼 본문(MemoFormat.SetChecked). 줄바꿈 문자는 그대로 둔다. */
function setMemoChecked(text, index, checked) {
  const parts = String(text ?? '').split(/(\r\n|\n|\r)/);
  const changed = index >= 0 && index * 2 < parts.length ? setMemoMark(parts[index * 2], checked) : null;
  if (changed == null) return text;
  parts[index * 2] = changed;
  return parts.join('');
}

/** 체크를 모두 푼 본문(MemoFormat.UncheckAll). */
function uncheckAllMemo(text) {
  const parts = String(text ?? '').split(/(\r\n|\n|\r)/);
  for (let i = 0; i < parts.length; i += 2) parts[i] = setMemoMark(parts[i], false) ?? parts[i];
  return parts.join('');
}

/**
 * 본문의 판(MemoFormat.RevOf): 줄바꿈을 \n 으로 맞춘 UTF-8 의 SHA-256, 16진 소문자 앞 16자.
 * 웹 암호(https 에서만 있음)가 없으면 null.
 */
async function memoRev(text) {
  if (!globalThis.crypto?.subtle) return null;
  const normalized = String(text ?? '').replace(/\r\n/g, '\n').replace(/\r/g, '\n');
  const hash = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(normalized));
  return [...new Uint8Array(hash)].slice(0, 8).map(b => b.toString(16).padStart(2, '0')).join('');
}

function utf8Bytes(text) {
  return new TextEncoder().encode(String(text ?? '')).length;
}

let memoCache = null;

/**
 * 화면에 보일 메모들 = PC 가 보낸 메모 + 아직 PC 가 못 받은 메모 일(composeView 와 같은 생각).
 * 일은 PC 가 넣는 순서(At)대로 얹는다: 새 메모는 목록에, 고친 글은 그 메모에, 체크·모두 풀기는 그 줄에,
 * 고정·매일은 표시에, 삭제는 목록에서 뺀다. PC 가 받아 간 일(AppliedOps)은 얹지 않는다 —
 * 넣었든 건너뛰었든 충돌 사본을 만들었든 PC 의 글이 맞다(충돌 사본은 따로 한 메모로 온다).
 * PC 가 꺼진 채 하루가 지났으면, 매일 초기화 메모는 PC 가 켜지면 풀릴 체크를 미리 풀어 보여 준다.
 * 메모마다: Text(얹은 글) · lines · preview · waiting(못 받은 일 수) · waitOther(그중 체크가 아닌 일 — 체크는 줄마다 따로 보인다)
 * · edited(고친 글이 기다림) · created(폰에서 만든 새 메모).
 */
function composeMemos() {
  const memos = memosOfView();
  if (!memos) return null;
  const today = logicalToday();
  const c = memoCache;
  if (c && c.view === state.view && c.pending === state.pending && c.count === state.pending.length && c.today === today) return c.list;

  const stale = !!state.view?.Today && state.view.Today < today;
  const applied = new Set(state.view?.AppliedOps ?? []);
  const byId = new Map();
  for (const memo of memos) {
    const preview = stale && !!memo.Daily && (!memo.Reset || memo.Reset < today);
    byId.set(memo.Id, {
      ...memo, Text: preview ? uncheckAllMemo(memo.Text) : memo.Text,
      preview, waiting: 0, waitOther: 0, edited: false, created: false, deleted: false, waitLines: new Set()
    });
  }

  const ops = state.pending
    .filter(op => isMemoOp(op) && op.Kind !== 'memo-link' && !applied.has(op.Id))
    .sort((a, b) => a.At.localeCompare(b.At) || a.Id.localeCompare(b.Id));

  for (const op of ops) {
    let memo = byId.get(op.Target);
    if (op.Kind === 'memo-save') {
      if (typeof op.Text !== 'string') continue;
      if (!memo) {
        memo = { Id: op.Target, Pinned: false, Daily: false, Reset: null, Tags: [], Rev: '', Text: '', preview: false,
          waiting: 0, waitOther: 0, edited: false, created: true, deleted: false, waitLines: new Set() };
        byId.set(op.Target, memo);
      }
      // 머리말 태그(본문에 없는 태그)는 그대로 두고 본문 #태그만 새 글로 바꾼다.
      const oldBody = new Set(memoTagsOf(memo.Text).map(lower));
      const front = (memo.Tags ?? []).filter(t => !oldBody.has(lower(bareTag(t))));
      const seen = new Set(front.map(t => lower(bareTag(t))));
      memo.Tags = [...front, ...memoTagsOf(op.Text).filter(t => !seen.has(lower(t)))];
      memo.Text = op.Text;
      memo.Title = memoTitleOf(op.Text);
      memo.Updated = op.At;
      memo.edited = true;
      memo.deleted = false;
      memo.waitLines.clear();
      memo.waiting++;
      memo.waitOther++;
      continue;
    }
    if (!memo || memo.deleted) continue;

    switch (op.Kind) {
      case 'memo-check': {
        if (memo.Daily) {
          // PC 는 초기화보다 앞선 날의 체크를 건너뛴다. 미리 풀어 보이는 중이면 오늘 누른 것만 남는다.
          if (memo.preview && op.Day < today) continue;
          if (memo.Reset && op.Day < memo.Reset) continue;
        }
        const line = findCheckLine(memoLines(memo.Text), op.Line, op.Text);
        if (!line) continue;
        memo.Text = setMemoChecked(memo.Text, line.index, !!op.Checked);
        memo.waitLines.add(line.index);
        break;
      }
      case 'memo-pin': memo.Pinned = op.Text === 'true'; break;
      case 'memo-daily': {
        const on = op.Text === 'true';
        if (on && !memo.Daily) memo.Reset = op.Day;   // 켠 날은 안 풀린다(PC 와 같다)
        memo.Daily = on;
        break;
      }
      case 'memo-uncheck-all': memo.Text = uncheckAllMemo(memo.Text); break;
      case 'memo-delete': memo.deleted = true; break;
      default: continue;   // 이 폰이 모르는 메모 일
    }
    memo.waiting++;
    if (op.Kind !== 'memo-check') memo.waitOther++;
  }

  const list = [];
  for (const memo of byId.values()) {
    if (memo.deleted) continue;
    lazyMemoParts(memo);
    list.push(memo);
  }
  memoCache = { view: state.view, pending: state.pending, count: state.pending.length, today, list };
  return list;
}

/**
 * 줄 분류(lines) · 목록 미리보기(previewText) · 검색용 소문자(lowTitle · lowText)는 처음 쓸 때 한 번만 만든다 —
 * 메모가 수백 개면 바뀔 때마다 모두 만들기가 체크 한 번에 수십 ms 였다(줄 분류는 보통 연 메모 하나만 쓴다).
 * 합친 목록(memoCache)이 그대로인 동안 남는다.
 */
function lazyMemoParts(memo) {
  const once = (name, make) => {
    let value;
    let made = false;
    Object.defineProperty(memo, name, {
      configurable: true,
      get() {
        if (!made) { value = make(); made = true; }
        return value;
      }
    });
  };
  once('lines', () => {
    const lines = memoLines(memo.Text);
    for (const i of memo.waitLines) if (lines[i]) lines[i].waiting = true;
    return lines;
  });
  once('previewText', () => memoPreview(memo.Text));
  once('lowTitle', () => lower(memo.Title));
  once('lowText', () => lower(memo.Text));
}

/** 화면에 보일 메모 하나(얹은 일 포함). 지웠거나 없으면 null. */
function findMemo(id) {
  return composeMemos()?.find(m => m.Id === id) ?? null;
}

/** PC 가 보낸 그대로의 메모(얹은 일 없음). */
function sentMemo(id) {
  return memosOfView()?.find(m => m.Id === id) ?? null;
}

/**
 * 고치기를 시작할 때의 판(memo-save 의 Base). 얹은 일이 없으면 PC 가 보낸 판 그대로,
 * 있으면 보이는 글(= PC 가 이 일에 닿을 때 가질 글)의 판을 계산한다 — 저장을 두 번 하면 두 번째 Base 는 첫 글의 판.
 */
async function memoBaseOf(memo) {
  const sent = sentMemo(memo.Id);
  if (sent && sent.Text === memo.Text && sent.Rev) return sent.Rev;
  // 판을 못 계산하면(웹 암호가 없는 http) 맞지 않는 판을 보낸다 — PC 는 덮지 않고 충돌 사본으로 남긴다.
  // null 을 보내면 '새 메모'로 읽혀, 이미 있는 메모라 건너뛰어 글이 사라진다.
  return await memoRev(memo.Text) ?? sent?.Rev ?? '';
}

/** PC 메모 창이 지금 쓰는 중으로 들고 있는 메모인지. 그 메모의 일은 PC 에서 쓰기를 마쳐야 들어간다. */
function isHeldMemo(id) {
  return Array.isArray(state.view?.HeldMemos) && state.view.HeldMemos.includes(id);
}

/** 대기 표시. PC 가 쓰는 중인 메모면 '1분 안에'가 아니라 쓰기를 마치면 들어간다고 알린다. */
function waitBadge(memoId) {
  return isHeldMemo(memoId)
    ? '<span class="badge wait held">PC에서 쓰는 중</span>'
    : '<span class="badge wait">PC 반영 대기</span>';
}

// ───────── 그리기

const line = (d, box = 24, width = 2) =>
  `<svg aria-hidden="true" viewBox="0 0 ${box} ${box}" fill="none" stroke="currentColor" stroke-width="${width}" stroke-linecap="round" stroke-linejoin="round">${d}</svg>`;

const ICON = {
  check: line('<path d="M3.5 8.6 6.8 11.8 12.6 4.6"/>', 16, 2.4),
  refresh: line('<path d="M21 12a9 9 0 1 1-2.6-6.4L21 8M21 3v5h-5"/>'),
  plus: line('<path d="M9 3v12M3 9h12"/>', 18, 1.8),
  more: '<svg aria-hidden="true" viewBox="0 0 24 24" fill="currentColor"><circle cx="5" cy="12" r="1.8"/><circle cx="12" cy="12" r="1.8"/><circle cx="19" cy="12" r="1.8"/></svg>',
  send: line('<path d="M12 19V5"/><path d="m5 12 7-7 7 7"/>', 24, 2.2),
  down: line('<path d="M4 6l4 4 4-4"/>', 16, 1.8),
  right: line('<path d="M6 4l4 4-4 4"/>', 16, 1.8),
  back: line('<path d="M10 4 6 8l4 4"/>', 16, 1.8),
  memo: line('<path d="M3 1.8h10v12.4H3z"/><path d="M5.6 5.2h4.8M5.6 8h4.8M5.6 10.8h2.8"/>', 16, 1.4),
  pin: line('<path d="M9.6 1.8 14.2 6.4 11.4 7.4 8.8 10 8.4 12.8 3.2 7.6 6 7.2 8.6 4.6z"/><path d="M5.6 10.4 2 14"/>', 16, 1.4),
  daily: line('<path d="M13.4 6.2A5.8 5.8 0 0 0 3 5M2.6 9.8A5.8 5.8 0 0 0 13 11"/><path d="M13.6 2.6v3.6H10M2.4 13.4V9.8H6"/>', 16, 1.4),
  uncheck: line('<rect x="2.4" y="2.4" width="11.2" height="11.2" rx="2.4"/>', 16, 1.4),
  drive: line('<path d="M8 3h8l6 10-4 7H6l-4-7z"/><path d="m8 3 6 10H2"/><path d="m16 3-6 10 4 7"/>')
};

const app = document.getElementById('app');

/** 마지막으로 그린 날. 새로고침이 바뀐 게 없어도 날이 바뀌었으면 다시 그린다. */
let renderedDay = '';

/** 마지막으로 그린 "지금 · 10분 지남"들. 시간이 흘러 말이 바뀌면 다시 그린다. */
let renderedRings = '';

// ── 누르는 동안에는 다시 그리지 않는다
//
// 손가락을 대고 있는 사이 화면을 다시 만들면 누르던 줄이 사라지거나 밀려, 누른 것이 씹히거나 다른 줄이 눌린다.
// 손을 떼고 그 누르기를 다 처리한 뒤에 그린다.

let pressing = false;
let pressedAt = 0;          // 손가락을 댄 때
let releasedAt = -1e9;      // 손을 뗀 때
let movedAt = -1e9;         // 줄이 마지막으로 자리를 옮긴 때
let renderWanted = false;
let pressTimer = 0;

/** 줄이 막 옮겨진 뒤 이만큼 안에 댄 손가락은 옮겨지기 전의 줄을 노린 것이다. */
const MOVED_GUARD_MS = 300;
/** 3초 뒤 저절로 접힐 때는 사람이 부른 움직임이 아니라 알아채는 데 더 걸린다. */
const FOLD_GUARD_MS = 600;
let foldedAt = -1e9;

function endPress() {
  clearTimeout(pressTimer);
  if (!pressing) return;
  pressing = false;
  releasedAt = performance.now();
  if (renderWanted) render();
}

app.addEventListener('pointerdown', () => {
  pressing = true;
  pressedAt = performance.now();
  clearTimeout(pressTimer);
  pressTimer = setTimeout(endPress, 5000);   // 손 뗀 것을 끝내 못 들었을 때
}, true);
window.addEventListener('pointerup', () => {
  if (!pressing) return;
  clearTimeout(pressTimer);
  pressTimer = setTimeout(endPress, 80);     // 누르기(click)는 손을 뗀 바로 뒤에 온다
}, true);
window.addEventListener('pointercancel', endPress, true);
app.addEventListener('click', () => {
  clearTimeout(pressTimer);
  pressing = false;
  releasedAt = performance.now();
  if (renderWanted) setTimeout(() => { if (renderWanted) render(); });
}, true);

function render() {
  if (pressing) { renderWanted = true; return; }
  renderWanted = false;
  renderedDay = logicalToday();
  renderedRings = ringSignature();
  // 설정 화면은 적는 칸이 있어 30초마다 다시 그리면 적던 것이 날아간다. 들어갈 때 한 번만 그린다.
  if (state.phase === 'setup') { if (!app.querySelector('.setup')) renderSetup(); return; }
  if (state.phase === 'signin' || (state.phase === 'boot' && !state.view)) return renderSignin();
  if (state.phase === 'waiting-pc' && !state.view?.Today) return renderWaiting();
  if (state.tab === 'memo') return state.memoOpen ? renderMemoView() : renderMemoList();
  renderToday();
}

const lastHtml = new WeakMap();

/** 바뀌었을 때만 갈아 끼운다. 키보드로 짚고 있던 단추는 새 화면에서도 그 단추를 짚게 한다. */
function setHtml(el, html) {
  if (!el || lastHtml.get(el) === html) return false;
  lastHtml.set(el, html);
  const focused = el.contains(document.activeElement) ? document.activeElement : null;
  const key = focused?.dataset.act ? [focused.dataset.act, focused.closest('[data-id]')?.dataset.id, focused.dataset.line, focused.dataset.memo] : null;
  el.innerHTML = html;
  if (key) {
    [...el.querySelectorAll(`[data-act="${key[0]}"]`)].find(b =>
      b.closest('[data-id]')?.dataset.id === key[1] && b.dataset.line === key[2] && b.dataset.memo === key[3])?.focus({ preventScroll: true });
  }
  return true;
}

/** 화면 맨 위의 철심 띠. */
function strapHtml(inner, busy = state.busy) {
  return `<header class="strap"><div class="strap-in">${inner}
    <button class="icon-btn${busy ? ' spinning' : ''}" data-act="refresh" aria-label="새로고침">${ICON.refresh}</button></div></header>`;
}

/** 큰 날짜. 토요일은 파랑, 일요일은 빨강. */
function dateHtml(date) {
  const color = { 0: ' sunday', 6: ' saturday' }[date.getDay()] ?? '';
  return `<h1 class="bigdate${color}" aria-label="${date.getMonth() + 1}월 ${date.getDate()}일 ${WEEKDAYS[date.getDay()]}">
    <span class="month">${date.getMonth() + 1}월</span><span class="number">${date.getDate()}</span><span class="weekday">${WEEKDAYS[date.getDay()]}</span></h1>`;
}

/**
 * 오늘 화면 아래(할 일 적는 칸 위)의 고정 메모 줄 — PC 위젯과 같다. 누르면 그 메모를 연다.
 * 고정한 메모가 없거나 PC 가 메모를 안 보내면 빈 글.
 */
function pinnedMemoStrip() {
  const pinned = (composeMemos() ?? []).filter(m => m.Pinned).sort(memoOrder);
  if (!pinned.length) return '';
  return `<div class="pin-strip" aria-label="고정 메모">${pinned.map(m =>
    `<button type="button" class="pin-chip" data-act="memo-open" data-memo="${esc(m.Id)}">${ICON.memo}<span class="pin-chip-title">${esc(m.Title)}</span></button>`).join('')}</div>`;
}

/** 바닥의 '오늘 | 메모' 탭. 고른 탭은 종이와 이어져 보인다. */
function tabsHtml(active) {
  const tab = (name, label) =>
    `<button type="button" class="tab${active === name ? ' on' : ''}" role="tab" aria-selected="${active === name}" data-act="tab" data-tab="${name}">${label}</button>`;
  return `<nav class="tabs" role="tablist">${tab('today', '오늘')}${tab('memo', '메모')}</nav>`;
}

function renderSignin() {
  app.innerHTML = `
    <header class="strap"><div class="strap-in"><b class="strap-title">Flow</b></div></header>
    <main class="page intro">
      ${dateHtml(parseDate(logicalToday()))}
      <p class="lead">PC의 Flow와 이어서 써요.</p>
      <p class="sub">오늘 할 일을 보고, 체크하고, 생각난 것을 적어 두면 PC가 받아 넣어요.</p>
      <button class="primary" data-act="connect">${ICON.drive}구글 계정으로 연결</button>
      <button class="secondary" data-act="setup">로그인 없이 쓰기 (중계 설정)</button>
      <p class="sub">내 드라이브에 <b>${esc(FOLDER_NAME)}</b> 폴더 하나만 만들고 그 안의 파일만 써요. 드라이브의 다른 파일은 볼 수 없어요.</p>
    </main>`;
}

function renderWaiting() {
  app.innerHTML = `
    ${strapHtml(statusLine())}
    <main class="page intro">
      ${dateHtml(parseDate(logicalToday()))}
      <p class="lead">연결됐어요. PC를 기다리고 있어요.</p>
      <ol class="steps-guide">
        <li>PC의 Flow 데이터가 구글 드라이브의 <code>내 드라이브\\Flow</code> 에 있어야 해요. (<code>여러 PC에서 쓰기.txt</code> 참고)</li>
        <li>PC에서 Flow를 켜 두세요. 1~2분 안에 오늘 목록이 여기에 떠요.</li>
      </ol>
      <button class="primary" data-act="refresh">${state.busy ? '확인 중…' : '다시 확인'}</button>
    </main>
    <div class="dock"><div class="band-slot">${bandHtml()}</div></div>`;
}

/**
 * 지금 상태. 일이 어디까지 갔는지를 가려서 말한다:
 *   폰에만 있음(아직 못 보냄) → 드라이브에 감(PC가 받기를 기다림) → PC가 받음(사라짐)
 * 예전에는 앞의 둘을 다 "PC 반영 대기"라고만 해서, 못 보내고 있는 걸 알 수가 없었다.
 *
 * 철심 띠에는 head · sub 두 줄만 들어간다. 까닭이 길면 note 로 두어 아래 안내 띠에 다 보인다.
 * tap 이면 누르면 새로고침한다.
 */
function statusInfo() {
  const applied = new Set(state.view?.AppliedOps ?? []);
  const open = state.pending.filter(op => !applied.has(op.Id));
  const unsent = open.filter(op => !state.sent.has(op.Id)).length;
  const waiting = open.length - unsent;
  // 받은 때(이 폰이 마지막으로 가져온 때)와 PC 가 마지막으로 바꾼 때는 다르다 — 켜져 있지만 조용한 PC 와 꺼진 PC 를 가르려면 둘 다.
  const fetched = state.fetchedAt ? `${agoText(localIso(new Date(state.fetchedAt)))} 받음` : '';
  const changedAt = state.view?.GeneratedAt ? `PC ${agoText(state.view.GeneratedAt)} 변경` : '';
  const generated = [fetched, changedAt].filter(Boolean).join(' · ');
  const offline = navigator.onLine === false;

  if (unsent > 0) {
    const head = `폰에만 있어요 ${unsent}개`;
    if (offline) return { kind: 'pending', head, sub: '오프라인 · 연결되면 보내요' };
    if (state.authStuck) {
      return { kind: 'error', head, sub: '눌러서 다시 보내기', tap: true, note: '구글 연결 창이 돌아오지 않았어요. 크롬에서 열어 주세요' };
    }
    if (!hasToken() || state.error === 'auth') return { kind: 'error', head, sub: '눌러서 보내기', tap: true };
    if (state.error === 'net') {
      return { kind: 'error', head, sub: '눌러서 다시 보내기', tap: true, note: `보내지 못했어요 · ${state.errorDetail}` };
    }
    // 곧 저절로 간다. 말과 수를 보낸 뒤와 같게 두어 몇 초 사이에 글이 바뀌지 않게 한다.
    return { kind: 'pending', head: `PC 반영 대기 ${open.length}개`, sub: '보내는 중…' };
  }

  if (offline) {
    return { kind: 'pending', head: '오프라인', sub: state.fetchedAt ? `${agoText(localIso(new Date(state.fetchedAt)))} 받은 화면` : '' };
  }
  if (state.error === 'net') {
    return { kind: 'error', head: state.relay ? '받지 못했어요' : '드라이브에 닿지 못했어요', sub: '눌러서 다시', tap: true, note: state.errorDetail };
  }
  if (!hasToken() && local.get('connected', false) && !DEMO) {
    return { kind: '', head: '눌러서 최신으로', sub: generated, tap: true };
  }
  if (waiting > 0) {
    const head = `PC 반영 대기 ${waiting}개`;
    // PC 가 그 메모를 쓰는 중이면(쓰기 모드) 1분이 지나도 안 들어간다. 왜 기다리는지 말해 준다.
    const held = open.filter(op => state.sent.has(op.Id) && isMemoOp(op) && op.Kind !== 'memo-link' && isHeldMemo(op.Target)).length;
    // 보낸 일이 3분 넘게 안 들어가면(PC 는 켜져 있으면 1분 안에 넣는다) 기다리라고만 하지 않고 까닭을 짚는다.
    const late = open.filter(op => state.sent.has(op.Id) && !(isMemoOp(op) && isHeldMemo(op.Target)))
      .map(op => Date.now() - (sentAt.get(op.Id) ?? Date.parse(op.At))).filter(ms => ms > 3 * 60_000);
    if (late.length) {
      const minutes = Math.round(Math.max(...late) / 60_000);
      return { kind: 'pending', head, sub: `${minutes}분째 기다려요`, note: 'PC가 꺼져 있거나 드라이브 동기화가 멈춘 것 같아요' };
    }
    if (held === waiting) return { kind: 'pending', head, sub: 'PC에서 쓰는 중', note: 'PC에서 메모 쓰기를 마치면 들어가요' };
    return {
      kind: 'pending', head, sub: 'PC가 켜져 있으면 1분 안에',
      note: held > 0 ? `${held}개는 PC에서 메모 쓰기를 마치면 들어가요` : ''
    };
  }
  if (!state.view?.Today) return { kind: 'live', head: '연결됐어요', sub: generated };
  return { kind: 'live', head: 'PC와 연결됨', sub: generated };
}

/** 철심 띠 안의 상태 두 줄. */
function statusLine() {
  const s = statusInfo();
  const tag = s.tap ? 'button' : 'div';
  return `<${tag} class="status ${s.kind}"${s.tap ? ' type="button" data-act="refresh"' : ''}><span class="dot"></span><span class="status-text"><b>${esc(s.head)}</b>${s.sub ? `<small>${esc(s.sub)}</small>` : ''}</span></${tag}>`;
}

/** 목록과 적는 칸 사이의 안내 띠. 띠에 다 못 적는 까닭이 있을 때만. */
function bandHtml() {
  const s = statusInfo();
  if (!s.note) return '';
  return s.tap
    ? `<button type="button" class="band error" data-act="refresh">${esc(s.note)}</button>`
    : `<div class="band" role="status">${esc(s.note)}</div>`;
}

/** 맨 아래 작은 글씨. 문제가 생겼을 때 캡처 한 장으로 사정을 알 수 있게 한다. */
function diagnostics() {
  const standalone = matchMedia('(display-mode: standalone)').matches || navigator.standalone;
  const minutes = hasToken() && !DEMO ? Math.max(0, Math.round((state.tokenExpires - Date.now()) / 60000)) : 0;
  const parts = [
    APP_VERSION,
    standalone ? '앱' : '브라우저',
    DEMO ? '보기용' : state.relay ? '중계' : (hasToken() ? `연결 ${minutes}분 남음` : '연결 끊김'),
    `대기 ${state.pending.length}`
  ];
  const relayLink = DEMO ? '' : state.relay
    ? '<button class="link" data-act="relay-off">로그인 없이 쓰는 중 · 구글 로그인으로 바꾸기</button>'
    : '<button class="link" data-act="setup">로그인 창이 번거로우면 · 로그인 없이 쓰기</button>';
  return `<p class="hint">줄을 길게 누르면 이름·중요도를 고치거나 메모를 연결하거나 지울 수 있어요</p>${relayLink}<div class="diag">${parts.join(' · ')}</div>`;
}

/** 진단 줄의 앞머리(판 · 연결 방식 · 대기 수). 메모 화면이 쓴다. */
function diagParts() {
  return [APP_VERSION, DEMO ? '보기용' : state.relay ? '중계' : (hasToken() ? '연결' : '연결 끊김'), `대기 ${state.pending.length}`];
}

/** PC가 보내 온 화면에 이미 있는 항목인지. 없으면 폰에서 적고 아직 PC가 못 받은 것이다. */
function inView(id) {
  const view = state.view;
  return !!view && [...(view.Routines ?? []), ...(view.Tasks ?? []), ...(view.Upcoming ?? [])].some(i => i.Id === id);
}

// ───────── 줄 오른쪽의 말
//
// PC 의 Services/RowWords.cs 와 같은 말이어야 한다. 한쪽을 바꾸면 여기도 맞출 것.

const FEW_DAYS = ['', '하루', '이틀', '사흘', '나흘', '닷새'];

function overdueWords(days) {
  return days <= 0 ? '' : days < 6 ? `${FEW_DAYS[days]} 밀림` : `${days}일 밀림`;
}

/** "15시" · "15:30". 새벽은 "새벽 3시" — 오후로 적으려던 사람이 잘못 들어간 것을 알아채게. */
function clockWords(time) {
  if (!time) return '';
  const [h, m] = time.split(':').map(Number);
  const text = m ? `${h}:${pad(m)}` : `${h}시`;
  return h >= 1 && h < 6 ? '새벽 ' + text : text;
}

/** 알림이 온 뒤 흐른 시간. 몇 분마다 글이 바뀌면 눈에 거슬려 10분씩 끊는다. */
function ringWords(minutes) {
  return minutes < 10 ? '지금' : minutes < 60 ? `${Math.floor(minutes / 10) * 10}분 지남` : `${Math.floor(minutes / 60)}시간 지남`;
}

/** 두 날 사이의 날 수. */
function daysBetween(from, to) {
  return Math.round((Date.parse(to) - Date.parse(from)) / 86400000);
}

/** 오늘 목록에서 "오늘"은 군말이라 시각만 쓴다. 앞날은 "내일 18:30" · "12/28 월". */
function whenWords(due, time, today) {
  let day = '';
  if (due && due > today) {
    const days = daysBetween(today, due);
    const d = parseDate(due);
    day = days === 1 ? '내일' : days === 2 ? '모레' : `${d.getMonth() + 1}/${d.getDate()} ${WEEKDAYS[d.getDay()][0]}`;
  }
  return [day, clockWords(time)].filter(Boolean).join(' ');
}

/** "8일째"는 여드레 밀린 것으로도 읽혀서 "연속"을 붙인다. 매월 · 격주 같은 루틴은 날이 아니라 번을 센다. */
function streakWords(count, everyDay) {
  return count < 2 ? '' : everyDay ? `${count}일 연속` : `${count}번 연속`;
}

/**
 * 알림이 온 줄에 적을 말. 폰은 PC 가 울렸는지 듣지 못하므로 시각으로 안다 —
 * 오늘 차례인데 그 시각이 지났고 아직 안 끝낸 것. 밀려서 남아 있는 루틴은 PC 도 다시 울리지 않는다.
 */
function ringingOf(item, today, now = Date.now()) {
  if (item.Done || !item.Time) return '';
  if (item.kind === 'task' ? item.Due !== today : item.Overdue > 0) return '';
  const [h, m] = item.Time.split(':').map(Number);
  const at = parseDate(today);
  if (h < dayStartHour()) at.setDate(at.getDate() + 1);   // 새벽 시각은 이 날의 끝이다
  at.setHours(h, m, 0, 0);
  const minutes = (now - at.getTime()) / 60000;
  return minutes < 0 ? '' : ringWords(minutes);
}

/** 밀린 날. 넘기며 센 것에, 지난 날짜로 남아 있는 만큼을 더한다. 앞날로 잡힌 것은 밀린 것이 아니다. */
function overdueOf(item, today) {
  if (item.kind === 'routine') return item.Overdue ?? 0;
  const carried = item.CarryOverCount ?? 0;
  if (!item.Due) return carried;
  return item.Due > today ? 0 : carried + daysBetween(item.Due, today);
}

/** 자리가 좁아 하나만 보인다. 앞의 것이 이긴다: 알림 → 밀림 → 시각 · 날짜 → 이어 온 날. */
function rightOf(item, today) {
  if (item.waiting && !inView(item.Id)) return { kind: 'wait', text: 'PC 반영 대기' };
  const ringing = ringingOf(item, today);
  if (ringing) return { kind: 'now', text: ringing };
  const late = overdueWords(overdueOf(item, today));
  if (late) return { kind: 'late', text: late };
  const when = whenWords(item.kind === 'task' ? item.Due : null, item.Time, today);
  if (when) return { kind: 'when', text: when };
  // 남는 항목에는 연속 기록이 없다
  const streak = item.kind === 'routine' && !item.Sticky ? streakWords(item.Streak ?? 0, !item.Ruled) : '';
  return streak ? { kind: 'when', text: streak } : { kind: '', text: '' };
}

function ringSignature() {
  if (state.tab !== 'today') return '';
  // PC 가 보낸 그대로가 아니라 화면에 그리는 것으로 본다. 새 하루라 풀린 루틴, 폰에서 되돌린 줄은 둘이 다르다.
  const composed = composeView();
  const today = logicalToday();
  return [...(composed?.routines ?? []), ...(composed?.tasks ?? [])].map(i => ringingOf(i, today)).join('|');
}

// ───────── 끝낸 뒤 제자리에 머물기
//
// 끝낸 줄을 바로 치우면 아래 줄이 올라와, 이어서 누르려던 자리에 다른 일이 온다.
// 그래서 마지막으로 끝낸 때부터 3초 뒤에 한꺼번에 접는다. 보내기는 누르는 즉시 한다 — 화면에서만 머문다.

const FOLD_DELAY_MS = 3000;
const lingering = new Set();
let lingerDay = '';
let foldTimer = 0;
let justDone = null;      // 방금 끝낸 줄. 도장이 찍히는 움직임은 그때 한 번만.

function linger(id) {
  lingering.add(id);
  justDone = id;
  clearTimeout(foldTimer);
  foldTimer = setTimeout(foldFinished, FOLD_DELAY_MS);
}

/** 손가락이 닿아 있거나 막 뗐거나 목록이 굴러가는 중이면 기다린다. 누르려는 순간 줄이 올라오면 안 된다. */
function foldFinished() {
  if (pressing || performance.now() - releasedAt < 400 || performance.now() - scrolledAt < 200) {
    foldTimer = setTimeout(foldFinished, 200);
    return;
  }
  if (!lingering.size) return;
  lingering.clear();
  if (state.tab !== 'today') return;
  render();
  foldedAt = performance.now();
}

let scrolledAt = -1e9;
window.addEventListener('scroll', () => { scrolledAt = performance.now(); }, { passive: true });

/** 마지막으로 그린 순서와 모습. 머무는 동안 새 화면이 와도 줄이 자리를 지키게 하는 데 쓴다. */
const drawn = { order: {}, steps: new Map(), signature: '', praised: null };

/** 이미 보이던 줄은 보이던 순서 그대로, 새 줄은 그 뒤에. */
function keepOrder(list, before = []) {
  const at = new Map(before.map((id, i) => [id, i]));
  return list.map((item, i) => [item, at.get(item.Id) ?? before.length + i]).sort((a, b) => a[1] - b[1]).map(pair => pair[0]);
}

/** 어느 묶음에 보일지. 머무는 줄은 끝내기 전에 있던 묶음에 그대로 둔다. */
function splitRows(composed) {
  const today = composed.today;
  if (lingerDay !== today) { lingering.clear(); lingerDay = today; }   // 어제 끝낸 것을 오늘 목록에 머물게 하지 않는다

  const rows = { routines: [], tasks: [], upcoming: [...composed.upcoming], done: [] };
  for (const item of [...composed.routines, ...composed.tasks]) {
    if (item.Done && !lingering.has(item.Id)) rows.done.push(item);
    else if (item.kind === 'routine') rows.routines.push(item);
    else if (item.Done && item.Due > today) rows.upcoming.push(item);
    else rows.tasks.push(item);
  }
  rows.upcoming.sort((a, b) => a.Due.localeCompare(b.Due) || (a.Time ?? '99').localeCompare(b.Time ?? '99'));
  if (lingering.size) for (const name of ['routines', 'tasks', 'upcoming']) rows[name] = keepOrder(rows[name], drawn.order[name]);
  return rows;
}

// ───────── 단계 (연결한 메모의 체크 줄)
//
// PC 의 Services/MemoSteps.cs 와 같은 규칙이다. 단계란 글이 있는 체크 줄이고 메모에 적힌 순서 그대로다.
// 폰은 이미 메모 본문을 받고 memo-check 를 보낼 수 있어 새로 주고받는 것은 없다.

/** 접힌 줄에서 체크한 단계가 다음 단계로 바뀌기 전에 머무는 시간. 바로 바뀌면 두 번 누른 사람이 두 단계를 체크한다. */
const STEP_DELAY_MS = 1200;
const openSteps = new Set();       // 펼쳐 둔 항목. 저장하지 않는다 — 앱을 다시 켜면 접혀 있다
const heldSteps = new Map();       // 방금 체크해 머무는 단계. 메모 → 줄 번호
const dailySwitched = new Set();   // "매일 처음부터 다시"를 켠 항목. 접을 때까지 스위치를 남겨 되돌릴 수 있게 한다
let stepTimer = 0;

function stepsOf(memo) {
  return (memo?.lines ?? []).filter(l => l.kind === 'check' && l.text.trim())
    .map(l => ({ line: l.index, text: l.text.trim(), done: l.checked, indent: l.indent, waiting: !!l.waiting }));
}

/**
 * 화면에 보이던 단계가 지금 메모의 어느 줄인지. 글이 같은 단계가 여럿이면 몇째였는지로 찾고,
 * 그 수가 달라졌으면 어느 것인지 알 수 없어 null — 짐작으로 다른 단계를 체크하지 않는다.
 */
function findStep(shown, line, now) {
  const step = shown.find(s => s.line === line);
  if (!step) return null;
  const before = shown.filter(s => s.text === step.text);
  const after = now.filter(s => s.text === step.text);
  return before.length === after.length ? after[before.indexOf(step)] : null;
}

function holdStep(memoId, line) {
  heldSteps.set(memoId, line);
  clearTimeout(stepTimer);
  stepTimer = setTimeout(passSteps, STEP_DELAY_MS);
}

/** 머물던 단계를 다음 단계로 넘긴다. 마지막 단계는 줄이 사라져 아래가 올라오므로 손가락이 닿아 있으면 기다린다. */
function passSteps() {
  if (pressing || performance.now() - scrolledAt < 200) { stepTimer = setTimeout(passSteps, 200); return; }
  heldSteps.clear();
  if (state.tab === 'today') render();
}

/** 고치는 중인 메모면 그 까닭. 쓰면 고치던 글과 엇갈려 충돌 사본이 생기거나 체크가 덮인다. */
function memoBusy(memoId, what) {
  if (isHeldMemo(memoId)) return `PC에서 메모를 고치는 중이에요 · 다 고친 뒤 ${what} 주세요`;
  if (usableDraft(memoId)) return `이 메모에 쓰다 만 글이 있어요 · 메모를 열어 저장하거나 취소한 뒤 ${what} 주세요`;
  return '';
}

function stepHtml(step, indent) {
  return `<button type="button" class="step${step.done ? ' on' : ''}${step.waiting ? ' waiting' : ''}"${indent ? ` style="--indent:${indent}"` : ''}
      role="checkbox" aria-checked="${step.done}" data-act="step" data-line="${step.line}">
      <span class="box">${step.done ? ICON.check : ''}</span><span class="step-text">${esc(step.text)}</span></button>`;
}

/** 줄 밑의 단계들. 접혀 있으면 다음 할 것 하나, 펼치면 모두. */
function stepsHtml(item, memo, steps, open) {
  if (!open) {
    const held = steps.find(s => s.done && s.line === heldSteps.get(memo.Id));
    const next = held ?? steps.find(s => !s.done);
    return next ? `<div class="step-list">${stepHtml(next, 0)}</div>` : '';
  }
  const daily = item.kind === 'routine' && (!memo.Daily || dailySwitched.has(item.Id)) ? `
      <button type="button" class="daily-switch" role="switch" aria-checked="${!!memo.Daily}" data-act="step-daily">
        <span class="daily-words">매일 처음부터 다시<small>켜면 하루가 바뀔 때 체크가 모두 풀려요</small></span><span class="switch${memo.Daily ? ' on' : ''}"></span></button>` : '';
  return `<div class="step-list">${steps.map(s => stepHtml(s, s.indent)).join('')}${daily}
      <button type="button" class="step-memo" data-act="memo-open" data-memo="${esc(memo.Id)}">${ICON.memo}<span>메모 열기 · 단계 고치기</span></button></div>`;
}

// ───────── 오늘

/** 오늘 화면의 한 줄. 루틴 · 할 일 · 예정 · 끝낸 일이 모두 이것이다. folded 는 "끝낸 일" 안의 줄. */
function rowHtml(item, today, folded) {
  const memo = item.MemoId ? findMemo(item.MemoId) : null;
  const steps = memo && !folded ? stepsOf(memo) : [];
  const open = steps.length > 0 && openSteps.has(item.Id);
  if (steps.length) drawn.steps.set(item.Id, steps);

  const right = folded ? { kind: '', text: '' } : rightOf(item.Done ? { ...item, Done: false } : item, today);
  const unfold = steps.length > 0 && !item.Done;   // 단계가 있는 줄의 제목은 펼치기. 끝낸 줄은 단계가 있어도 되돌리기다.

  const classes = ['row'];
  if (item.Done) classes.push('done');
  if (folded) classes.push('folded');
  if (item.Done && item.Id === justDone) classes.push('fresh');
  if (item.waiting) classes.push('waiting');
  if (right.kind === 'now' && !item.Done) classes.push('ringing');
  const prio = item.kind === 'task' ? { High: 'high', Medium: 'medium', Low: 'low' }[item.Priority] : '';
  if (prio) classes.push(prio);

  const title = esc(item.Title);
  return `
    <div class="${classes.join(' ')}" data-id="${esc(item.Id)}" data-kind="${item.kind}" data-done="${!!item.Done}">
      <div class="line">
        <button type="button" class="hit" data-act="toggle" aria-label="${title} ${item.Done ? '되돌리기' : '끝내기'}"${unfold ? '' : ' tabindex="-1"'}>
          <span class="ring">${item.Done ? ICON.check : ''}</span></button>
        <button type="button" class="main" data-act="${unfold ? 'steps' : 'toggle'}"${unfold ? ` aria-expanded="${open}"` : ''}>
          <span class="title">${title}</span>
          ${right.text ? `<span class="right ${right.kind}">${esc(right.text)}</span>` : ''}
          ${steps.length ? `<span class="step-count">${steps.filter(s => s.done).length}/${steps.length}<span class="chev${open ? ' open' : ''}">${ICON.down}</span></span>` : ''}
          ${item.Done ? '<span class="undo">되돌리기</span>' : ''}
        </button>
        ${memo && !steps.length ? `<button type="button" class="memo-link" data-act="memo-open" data-memo="${esc(memo.Id)}" aria-label="연결한 메모 열기">${ICON.memo}</button>` : ''}
      </div>
      ${steps.length ? stepsHtml(item, memo, steps, open) : ''}
    </div>`;
}

/** "예정 5개" 밑에 붙는 가장 가까운 날. "내일" · "10월 9일" */
function upcomingWhen(task) {
  const tomorrow = addDays(logicalToday(), 1);
  if (task.Due === tomorrow) return '내일';
  const d = parseDate(task.Due);
  return `${d.getMonth() + 1}월 ${d.getDate()}일`;
}

function groupHtml(label, items, today, folded) {
  return items.length ? `<h2 class="group">${label}</h2>${items.map(i => rowHtml(i, today, folded)).join('')}` : '';
}

/** 날짜 밑의 막대와 "8개 남았어요". 다 끝내고 접히면 도장. */
function countHtml(left, finished, praise, fresh) {
  if (!left && !finished) return '';
  if (praise) {
    return `<div class="praise"><p>오늘 할 일을<br>다 했어요</p><div class="bigstamp${fresh ? ' fresh' : ''}" aria-label="참 잘했어요"><span>참 잘<br>했어요</span></div></div>`;
  }
  const percent = Math.round(finished / (left + finished) * 100);
  return `<div class="count-line"><span class="bar" role="progressbar" aria-valuenow="${percent}" aria-valuemin="0" aria-valuemax="100" aria-label="${left + finished}개 중 ${finished}개 끝냄"><i style="width:${percent}%"></i></span>
    <span>${left ? `<b>${left}개</b> 남았어요` : '오늘 할 일을 다 했어요'}</span></div>`;
}

/**
 * 오늘 화면. 틀(철심 띠 · 적는 칸 · 탭)은 처음 한 번만 그리고 그 안만 갈아 끼운다 —
 * 통째로 다시 그리면 적는 칸에서 조합 중이던 한글이 끊긴다.
 */
function renderToday() {
  const composed = composeView() ?? { today: logicalToday(), stale: false, routines: [], tasks: [], upcoming: [] };
  drawn.steps = new Map();
  const { routines, tasks, upcoming, done } = splitRows(composed);

  const left = [...routines, ...tasks].filter(i => !i.Done).length;
  const finished = [...routines, ...tasks, ...upcoming, ...done].filter(i => i.Done).length;
  const praise = left === 0 && finished > 0 && !lingering.size;
  const total = routines.length + tasks.length + done.length;

  const fold = (act, label, note, open) =>
    `<button type="button" class="fold${open ? ' open' : ''}" data-act="${act}" aria-expanded="${open}"><span>${label}${note ? `<small>${note}</small>` : ''}</span><span class="chev${open ? ' open' : ''}">${ICON.down}</span></button>`;

  const html = `
    <div class="day${praise ? ' praised' : ''}">
      ${dateHtml(parseDate(composed.today))}
      ${countHtml(left, finished, praise, drawn.praised === false)}
    </div>
    ${composed.stale ? '<p class="stale">PC가 켜지면 새 하루로 맞춰져요</p>' : ''}
    ${groupHtml('루틴', routines, composed.today)}
    ${groupHtml('할 일', tasks, composed.today)}
    ${total ? '' : `<p class="empty">${state.view?.Today ? '오늘은 비어 있어요.<br>아래에 적으면 시작돼요.' : '아직 PC에서 받은 것이 없어요.'}</p>`}
    ${upcoming.length || done.length ? `
      <div class="tail">
        ${upcoming.length ? fold('fold-upcoming', `예정 ${upcoming.length}개`, `가장 빠른 것 ${esc(upcomingWhen(upcoming[0]))}`, state.showUpcoming) : ''}
        ${done.length ? fold('fold', `끝낸 일 ${done.length}개`, '', state.showDone) : ''}
      </div>` : ''}
    ${state.showUpcoming ? `<section id="soon-part">${groupHtml('예정', upcoming, composed.today)}</section>` : ''}
    ${state.showDone ? `<section id="done-part">${groupHtml('끝낸 일', done, composed.today, true)}</section>` : ''}
    <footer class="foot">${diagnostics()}</footer>`;

  if (!app.querySelector('.today')) {
    app.innerHTML = `
      ${strapHtml(statusLine())}
      <main class="page today" id="today-body"></main>
      <div class="dock">
        <div class="band-slot"></div>
        <div class="pin-slot"></div>
        <form class="composer" data-act="add" autocomplete="off">
          <label for="compose">${ICON.plus}</label>
          <input id="compose" enterkeyhint="send" aria-label="할 일 적기" placeholder="할 일 추가 — 내일 오후 3시 회의" value="${esc(state.draft)}">
          <button class="send" type="submit" aria-label="추가"${state.draft.trim() ? '' : ' disabled'}>${ICON.send}</button>
        </form>
        ${tabsHtml('today')}
      </div>`;
  }

  const body = document.getElementById('today-body');
  const anchor = anchorOf(body);
  if (setHtml(body, html)) { body.style.minHeight = ''; restoreAnchor(body, anchor); }
  setHtml(app.querySelector('.pin-slot'), pinnedMemoStrip());
  for (const el of app.querySelectorAll('.icon-btn[data-act="refresh"]')) el.classList.toggle('spinning', state.busy);
  updateStatus();

  drawn.order = Object.fromEntries(Object.entries({ routines, tasks, upcoming }).map(([name, list]) => [name, list.map(i => i.Id)]));
  drawn.praised = praise;
  justDone = null;
  const signature = [...body.querySelectorAll('.row, .step')].map(el => el.dataset.id ?? el.dataset.line).join(' ');
  if (drawn.signature && signature !== drawn.signature) movedAt = performance.now();
  drawn.signature = signature;
}

/** 지금 화면에 보이는 줄들의 자리. 위쪽 줄이 접혀도 보던 곳이 안 움직이게 다시 맞추는 데 쓴다. */
function anchorOf(body) {
  if (window.scrollY <= 0) return [];
  return [...body.querySelectorAll('.row')].map(el => ({ id: el.dataset.id, folded: el.classList.contains('folded'), top: el.getBoundingClientRect().top }))
    .filter(a => a.top >= 48);
}

function restoreAnchor(body, anchor) {
  if (!anchor.length) return;
  const now = new Map([...body.querySelectorAll('.row')].map(el => [el.dataset.id + el.classList.contains('folded'), el]));
  for (const a of anchor) {
    const el = now.get(a.id + a.folded);
    if (!el) continue;
    const moved = el.getBoundingClientRect().top - a.top;
    // 맨 아래를 보던 중에 줄이 접히면 더 내릴 데가 없어 위쪽 줄이 손가락 밑으로 내려온다. 모자란 만큼 아래를 비워 둔다.
    const room = document.documentElement.scrollHeight - innerHeight - window.scrollY;
    if (moved > room) body.style.minHeight = `${body.offsetHeight + moved - room}px`;
    if (Math.abs(moved) > 0.5) window.scrollBy(0, moved);
    return;
  }
}

const calmMotion = matchMedia('(prefers-reduced-motion: reduce)');

/** 펼치거나 넣은 것이 보이게 목록을 굴린다. */
function reveal(el) {
  el?.scrollIntoView({ block: 'nearest', behavior: calmMotion.matches ? 'auto' : 'smooth' });
}

// ───────── 메모 탭 · 읽기 화면

/** 메모 화면 맨 아래 작은 글씨(오늘 화면의 진단 줄과 같은 것). */
function memoDiag() {
  return `<footer class="foot"><div class="diag">${diagParts().join(' · ')}</div></footer>`;
}

/**
 * 메모 목록. 검색칸은 처음 한 번만 그리고 그 아래만 다시 그린다 —
 * 30초마다 통째로 다시 그리면 적던 검색어(한글 조합 중인 글자)가 날아간다.
 */
function renderMemoList() {
  if (!app.querySelector('.memo-page')) {
    app.innerHTML = `
      ${strapHtml(statusLine())}
      <main class="page memo-page">
        <div class="page-head"><h1>메모</h1><span id="memo-count"></span></div>
        <input id="memo-search" type="search" enterkeyhint="search" autocomplete="off" spellcheck="false"
          aria-label="메모 찾기" placeholder="제목, 본문, #태그로 찾기" value="${esc(state.memoSearch)}">
        <div class="memo-list" id="memo-body"></div>
      </main>
      <div class="dock">
        <div class="band-slot"></div>
        <button type="button" class="new-memo" data-act="memo-new"${memosOfView() ? '' : ' hidden'}>${ICON.plus}새 메모</button>
        ${tabsHtml('memo')}
      </div>`;
  }
  updateMemoList();
}

function updateMemoList() {
  const body = document.getElementById('memo-body');
  if (!body) return;
  app.querySelector('.strap [data-act="refresh"]')?.classList.toggle('spinning', state.busy);
  updateStatus();

  const memos = composeMemos();
  app.querySelector('[data-act="memo-new"]')?.toggleAttribute('hidden', !memos);
  document.getElementById('memo-search')?.toggleAttribute('hidden', !memos);
  const count = document.getElementById('memo-count');
  if (!memos) {
    count.textContent = '';
    setHtml(body, `<p class="empty">PC의 Flow를 1.8.0 이상으로 올리면<br>메모가 여기에 보여요.</p>${memoDiag()}`);
    return;
  }

  const tags = allMemoTags(memos);
  if (state.memoTag && !tags.some(t => lower(t) === lower(state.memoTag))) state.memoTag = null;
  const found = filterMemos(memos, state.memoSearch, state.memoTag);
  const searching = !!state.memoSearch.trim() || !!state.memoTag;

  const chip = (tag, label, on) =>
    `<button type="button" class="chip${on ? ' on' : ''}" aria-pressed="${on}" data-act="memo-tag" data-tag="${esc(tag)}"><span>${label}</span></button>`;
  const chips = tags.length ? `
    <div class="chips">${chip('', '전체', !state.memoTag)}${tags.map(t =>
      chip(t, `#${esc(t)}`, !!state.memoTag && lower(t) === lower(state.memoTag))).join('')}</div>` : '';

  const rows = found.map(m => {
    const preview = m.previewText ?? memoPreview(m.Text);
    return `
      <button type="button" class="memo-row" data-act="memo-open" data-memo="${esc(m.Id)}">
        <span class="memo-row-head">
          <span class="memo-row-title">${esc(m.Title)}</span>
          ${m.Pinned ? `<span class="mark" role="img" aria-label="고정">${ICON.pin}</span>` : ''}
          ${m.Daily ? `<span class="mark" role="img" aria-label="매일 처음부터 다시">${ICON.daily}</span>` : ''}
          <span class="grow"></span>
          ${m.waiting ? waitBadge(m.Id) : `<span class="memo-row-when">${memoAgo(m.Updated)}</span>`}
        </span>
        ${preview ? `<span class="memo-row-preview">${esc(preview)}</span>` : ''}
      </button>`;
  }).join('');

  count.textContent = !memos.length ? '' : searching ? `${memos.length}개 중 ${found.length}개` : `${memos.length}개`;
  const empty = !memos.length
    ? '<p class="empty">아직 메모가 없어요.<br>아래 "새 메모"를 누르거나 PC의 메모 창에서 쓰면 여기에 보여요.</p>'
    : !found.length ? '<p class="empty">찾는 메모가 없어요.</p>' : '';

  setHtml(body, `${chips}${rows}${empty}${memoDiag()}`);
}

/** 읽기 화면 한 줄. PC 읽기 모드와 같은 모양: 소제목 · 번호 · 점 · 체크 · 보통 글, 들여쓰기. */
function memoLineHtml(line, memoId) {
  const indent = line.indent ? ` style="--indent:${line.indent}"` : '';
  switch (line.kind) {
    case 'blank': return '<div class="m-blank"></div>';
    case 'h1': return `<div class="m-h1">${esc(line.text)}</div>`;
    case 'h2': return `<div class="m-h2">${esc(line.text)}</div>`;
    case 'numbered':
      return `<div class="m-item"${indent}><span class="m-mark">${esc(line.number)}</span><span class="m-body">${esc(line.text)}</span></div>`;
    case 'bullet':
      return `<div class="m-item"${indent}><span class="m-mark m-dot">•</span><span class="m-body">${esc(line.text)}</span></div>`;
    case 'check':
      return `
        <button type="button" class="m-item m-check${line.checked ? ' on' : ''}${line.waiting ? ' waiting' : ''}"${indent}
          role="checkbox" aria-checked="${line.checked}" data-act="memo-check" data-line="${line.index}">
          <span class="m-mark"><span class="box">${line.checked ? ICON.check : ''}</span></span>
          <span class="m-body">${esc(line.text)}</span>
          ${line.waiting ? waitBadge(memoId) : ''}
        </button>`;
    default: return `<div class="m-text">${esc(line.text)}</div>`;
  }
}

/** 메모 읽기 화면. 30초마다 다시 그려도 읽던 자리(스크롤)는 그대로 둔다. */
function renderMemoView() {
  const memo = findMemo(state.memoOpen);
  const y = window.scrollY;

  let main;
  if (!memo) {
    main = '<p class="empty">이 메모는 이제 PC에 없어요.<br>지워졌거나 휴지통으로 갔어요.</p>';
  } else {
    // 첫 비어 있지 않은 줄은 제목으로 위에 따로 보인다. 제목 바로 아래 빈 줄은 뺀다(PC 와 같다).
    // 태그만 있는 줄(#AK넷 #업무)은 아래 칩과 겹치니 읽기 화면에서는 숨긴다(고치기에서는 그대로 보인다).
    const titleAt = memo.lines.findIndex(l => l.kind !== 'blank');
    const lines = titleAt < 0 ? [] : memo.lines.slice(titleAt + 1)
      .filter(l => !(l.kind === 'text' && TAG_ONLY_LINE.test(l.text)));
    while (lines.length && lines[0].kind === 'blank') lines.shift();

    const meta = [];
    // 체크 말고도 기다리는 일(고친 글 · 새 메모 · 고정 · 매일 · 모두 풀기)이 있으면 위에 한 번 알린다.
    if (memo.waitOther > 0) meta.push(waitBadge(memo.Id));
    if (memo.Pinned) meta.push(`<span class="mark-word">${ICON.pin}고정</span>`);
    if (memo.Daily) meta.push(`<span class="mark-word">${ICON.daily}매일 처음부터 다시${memo.preview ? ' · 새 하루라 풀어 보여요' : ''}</span>`);
    const inTitle = memoTagsOf(memo.Title).map(lower);   // 제목에 이미 보이는 태그는 되풀이하지 않는다
    for (const t of (memo.Tags ?? []).filter(t => !inTitle.includes(lower(bareTag(t))))) meta.push(`<span>#${esc(bareTag(t))}</span>`);

    const held = memo.waiting && isHeldMemo(memo.Id)
      ? '<div class="memo-note held">PC에서 쓰는 중 · 쓰기를 마치면 들어가요</div>' : '';

    main = `
      <h1 class="memo-title">${esc(memo.Title)}</h1>
      ${meta.length ? `<div class="memo-meta">${meta.join('')}</div>` : ''}
      ${held}
      <div class="memo-lines">${lines.map(l => memoLineHtml(l, memo.Id)).join('')}</div>`;
  }

  app.innerHTML = `
    ${strapHtml(`<button class="back-btn" data-act="memo-back">${ICON.back}${state.memoFrom === 'today' ? '오늘' : '메모'}</button>
      ${statusLine()}
      ${memo ? `<button class="text-btn" data-act="memo-edit">고치기</button>
      <button class="icon-btn" data-act="memo-menu" aria-label="메모 메뉴">${ICON.more}</button>` : ''}`)}
    <main class="page memo-view" data-memo="${esc(state.memoOpen)}">${main}<footer class="foot"><div class="status-sub">${esc(statusInfo().sub)}</div><div class="diag">${diagParts().join(' · ')}</div></footer></main>
    <div class="dock"><div class="band-slot">${bandHtml()}</div></div>`;

  window.scrollTo(0, y);
}

/**
 * 메모를 연다. 안드로이드 뒤로 단추로도 닫히게 기록을 하나 쌓는다.
 * 연 탭(오늘 줄의 메모 아이콘 · 메모 목록)을 기억해 ‹ 와 뒤로 단추가 그리로 돌아간다. 다시 열 때 볼 탭도 연 탭 그대로 둔다.
 */
function openMemo(id, fromList) {
  if (!state.memoOpen) {
    state.memoFrom = fromList || state.tab === 'memo' ? 'memo' : 'today';
    state.memoListScroll = window.scrollY;
  }
  state.memoOpen = id;
  state.tab = 'memo';
  clearSheet();
  // 창에서 바로 열었으면(메모 연결 → 새 메모로) 창의 기록 자리를 메모가 이어받는다.
  if (history.state?.memo == null && !history.state?.sheet) history.pushState({ memo: id }, '');
  else history.replaceState({ memo: id }, '');
  app.innerHTML = '';
  render();
  window.scrollTo(0, 0);
}

function closeMemo() {
  if (!state.memoOpen) return;
  clearSheet();   // 메모의 … 메뉴 등이 열린 채 뒤로 가면 목록 위에 남아 누르기를 막는다
  state.memoOpen = null;
  state.tab = state.memoFrom;
  local.set('tab', state.tab);
  app.innerHTML = '';
  render();
  window.scrollTo(0, state.memoListScroll);
}


let toastTimer = 0;

/**
 * 짧은 알림. #app 바깥에 하나만 두어 다시 그리기·화면 바꾸기·글 칸 위에서도 보인다.
 * warn 이면 붉게, 화면 폭 안에서 줄을 바꿔, 더 오래 보인다(놓치면 안 되는 것).
 */
function toast(message, warn) {
  let el = document.getElementById('toast');
  if (!el) {
    el = document.createElement('div');
    el.className = 'toast';
    el.id = 'toast';
    document.body.appendChild(el);
  }
  el.textContent = message;
  el.classList.toggle('warn', !!warn);
  el.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => el.classList.remove('show'), warn ? 5000 : 2200);
}

// ───────── 로그인 없이 쓰기 설정
//
// 한 번만 한다. PC 브라우저에서 하는 게 편하다(스크립트를 붙여넣어야 하니까).
// 끝나면 '연결 링크'가 나오고, 폰에서 그 링크를 열면 폰도 같은 중계를 쓴다.

const SCRIPT_NEW_URL = 'https://script.google.com/home/projects/create';
const QR_LIB = 'https://cdn.jsdelivr.net/npm/qrcode-generator@1.4.4/qrcode.min.js';

let relayScript = null;

function draftKey() {
  let key = local.get('relayDraftKey', null);
  if (!key) {
    const bytes = crypto.getRandomValues(new Uint8Array(18));
    key = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    local.set('relayDraftKey', key);
  }
  return key;
}

function relayLink(relay) {
  return `${location.origin}${location.pathname}#relay=${encodeURIComponent(relay.url)}&key=${encodeURIComponent(relay.key)}`;
}

/** 붙여넣은 것: 연결 링크(…#relay=…&key=…) 또는 웹 앱 주소(…/exec). */
function parseRelayInput(text) {
  text = (text || '').trim();
  const hash = text.indexOf('#');
  if (hash >= 0 && text.includes('relay=')) {
    const params = new URLSearchParams(text.slice(hash + 1));
    const url = params.get('relay');
    const key = params.get('key');
    if (url && key) return { url, key };
  }
  // 회사 계정이면 …/a/macros/회사주소/s/…/exec 꼴이다. 뒤에 붙은 ?… 나 / 는 떼어 낸다.
  const match = text.match(/^https:\/\/script\.google\.com\/(?:a\/macros\/[^/\s]+|macros)\/s\/[\w-]+\/exec/);
  if (match) return { url: match[0], key: draftKey() };
  return null;
}

/** 붙여넣은 것이 왜 안 되는지 사람 말로. */
function explainRelayInput(text) {
  text = (text || '').trim();
  if (!text) return '웹 앱 URL 을 붙여넣어 주세요';
  if (/script\.google\.com\/.*\/dev\b/.test(text)) return '…/dev 주소는 시험용이에요. 배포 → 새 배포 후 나오는 …/exec 주소를 붙여넣어 주세요';
  if (/script\.google\.com\/(home|d)\//.test(text)) return '이건 편집 화면 주소예요. 배포 → 새 배포 → 배포를 누른 뒤 나오는 웹 앱 URL(…/exec)을 붙여넣어 주세요';
  if (!/^https?:\/\//.test(text)) return '배포 ID 가 아니라, 그 아래 \'웹 앱 URL\'(https://script.google.com/…/exec)을 복사해 주세요';
  return '…/exec 로 끝나는 웹 앱 URL 또는 연결 링크를 붙여넣어 주세요';
}

/** 폰에서 연결 링크로 열었을 때. 주소창에서 열쇠를 바로 지운다. */
function takeRelayFromLink() {
  if (!location.hash.includes('relay=')) return;
  const relay = parseRelayInput(location.href);
  history.replaceState(null, '', location.pathname + location.search);
  if (!relay) return;
  state.relay = relay;
  local.set('relay', relay);
  setTimeout(() => toast('로그인 없이 쓰기로 연결했어요'), 300);
}

function renderSetup() {
  const key = draftKey();
  app.innerHTML = `
    <header class="strap"><div class="strap-in"><button class="back-btn" data-act="setup-back">${ICON.back}돌아가기</button></div></header>
    <main class="page setup">
      <h1>로그인 없이 쓰기</h1>
      <p class="sub">내 구글 계정 안에 작은 중계 프로그램을 하나 두면, 폰은 로그인 없이 그걸 통해 주고받아요.
        처음 한 번만 하면 돼요. <b>PC에서 하는 게 편해요</b> — PC 브라우저로 이 주소를 열어 주세요:
        <code>${esc(location.origin + location.pathname)}</code></p>

      <ol class="steps-guide setup-steps">
        <li><button class="secondary" data-act="setup-copy">스크립트 복사</button>
          <details><summary>복사가 안 되면 여기서 직접</summary><textarea id="setup-script" readonly rows="6"></textarea></details></li>
        <li><a href="${SCRIPT_NEW_URL}" target="_blank" rel="noopener">새 Apps Script 프로젝트 열기</a> →
          원래 있던 글을 모두 지우고 붙여넣기 → 저장(디스크 그림 단추 또는 Ctrl+S)</li>
        <li>오른쪽 위 <b>배포</b> → <b>새 배포</b> → 톱니바퀴 → <b>웹 앱</b><br>
          실행: <b>나</b> · 액세스 권한: <b>모든 사용자</b> → <b>배포</b></li>
        <li><b>액세스 승인</b> → 내 계정 선택 → "확인되지 않은 앱"이 뜨면 <b>고급</b> → <b>(제목 없는 프로젝트)(으)로 이동</b> → <b>허용</b><br>
          <span class="muted">내가 방금 만든 스크립트라서 뜨는 경고예요. 이 스크립트는 'Flow 폰' 폴더의 두 파일만 써요.</span></li>
        <li>나온 <b>웹 앱 URL</b>(…/exec 로 끝남)을 아래에 붙여넣고 연결 확인</li>
      </ol>

      <input id="relay-input" class="setup-input" placeholder="https://script.google.com/macros/s/…/exec 또는 연결 링크" autocomplete="off">
      <button class="primary" data-act="setup-test">연결 확인</button>
      <div id="setup-result" class="setup-result"></div>
      <p class="sub muted">이 기기의 열쇠: <code>${esc(key.slice(0, 6))}…</code> — 스크립트에 함께 들어가요.</p>
    </main>`;

  fetch(`relay.gs?v=${APP_VERSION}`, { cache: 'no-store' })
    .then(r => r.ok ? r.text() : Promise.reject(r.status))
    .then(text => {
      relayScript = text.replace('__FLOW_KEY__', key);
      const area = document.getElementById('setup-script');
      if (area) area.value = relayScript;
    })
    .catch(() => toast('스크립트를 불러오지 못했어요. 새로고침해 주세요'));
}

async function copySetupScript() {
  if (!relayScript) { toast('스크립트를 불러오고 있어요. 잠시 뒤 다시 눌러 주세요'); return; }
  try {
    await navigator.clipboard.writeText(relayScript);
    toast('복사했어요 · 다음 단계로');
  } catch {
    const area = document.getElementById('setup-script');
    area?.closest('details')?.setAttribute('open', '');
    area?.select();
    toast('자동 복사가 막혔어요. 칸을 길게 눌러 복사해 주세요');
  }
}

async function testRelay() {
  const result = document.getElementById('setup-result');
  const typed = document.getElementById('relay-input')?.value;
  const relay = parseRelayInput(typed);
  if (!relay) {
    result.innerHTML = `<div class="result error"><span class="dot"></span>${esc(explainRelayInput(typed))}</div>`;
    return;
  }

  result.innerHTML = '<div class="result pending"><span class="dot"></span>확인 중… (처음엔 몇 초 걸려요)</div>';
  try {
    const json = await relayCall(relay, null);
    state.relay = relay;
    local.set('relay', relay);
    applyView(json.view);
    state.error = null;

    const link = relayLink(relay);
    result.innerHTML = `
      <div class="result live"><span class="dot"></span>연결됐어요. 이 기기는 이제 로그인 없이 써요.</div>
      <p class="sub">폰에서도 쓰려면 <b>이 링크를 폰에서 열어 주세요</b> — 카톡 '나와의 채팅'으로 보내거나 아래 QR을 폰 카메라로 찍으면 돼요.
        홈 화면에 추가한 Flow 앱을 쓴다면, 앱을 열고 이 설정 화면의 칸에 링크를 붙여넣어 주세요.</p>
      <div class="link-box"><code id="relay-link">${esc(link)}</code><button class="secondary" data-act="setup-copy-link">링크 복사</button></div>
      <div id="relay-qr" class="qr"></div>
      <p class="sub muted">이 링크에는 열쇠가 들어 있어요. 남에게 보내지 마세요.</p>`;
    drawQr(link);
  } catch (error) {
    result.innerHTML = `<div class="result error"><span class="dot"></span>연결 못 함 — ${esc(error?.message || error)}</div>
      <p class="sub muted">스크립트를 붙여넣은 뒤 <b>저장</b>했는지, 배포의 액세스 권한이 <b>모든 사용자</b>인지 확인해 주세요.
      이 화면에서 복사한 스크립트여야 해요(열쇠가 들어 있어요).</p>`;
  }
}

function drawQr(text) {
  const draw = () => {
    const el = document.getElementById('relay-qr');
    if (!el || !window.qrcode) return;
    const qr = window.qrcode(0, 'M');
    qr.addData(text);
    qr.make();
    el.innerHTML = qr.createSvgTag({ cellSize: 4, margin: 4, scalable: true });
  };
  if (window.qrcode) return draw();
  const script = document.createElement('script');
  script.src = QR_LIB;
  script.onload = draw;
  document.head.appendChild(script);
}

function leaveSetup() {
  state.phase = state.view?.Today ? 'today' : (local.get('connected', false) || state.relay ? 'waiting-pc' : 'signin');
  app.innerHTML = '';
  render();
  refresh();
}

// ───────── 고치기
//
// 고치기 창은 #app 바깥에 둔다. #app 은 30초마다 통째로 다시 그려지는데,
// 그 안에 두면 이름을 고치는 도중에 입력칸이 사라진다.

const PRIORITIES = [
  { value: 'High', label: '높음' },
  { value: 'Medium', label: '보통' },
  { value: 'Low', label: '낮음' },
  { value: 'None', label: '없음' }
];

const sheet = document.createElement('div');
sheet.id = 'sheet';
document.body.appendChild(sheet);

function findItem(id) {
  const composed = composeView();
  return [...(composed?.routines ?? []), ...(composed?.tasks ?? []), ...(composed?.upcoming ?? [])].find(i => i.Id === id);
}

function openEditor(id) {
  if (state.editing === id) return;
  const item = findItem(id);
  if (!item) return;

  state.editing = id;
  state.confirmDelete = false;
  if (navigator.vibrate) navigator.vibrate(15);

  const isTask = item.kind === 'task';
  // 메모 연결: PC 가 메모를 보내 주고(1.8.0 이상), PC 에 이미 있는 항목일 때만(폰에서 적고 아직 안 간 할 일은 번호가 아직 없다).
  const linked = item.MemoId ? findMemo(item.MemoId) : null;
  const linkRow = memosOfView() && inView(item.Id) ? `
      <button type="button" class="link-row" data-sheet="link">
        ${ICON.memo}<span>메모 연결</span><span class="link-now">${linked ? esc(linked.Title) : '없음'}</span>${ICON.right}
      </button>` : '';
  sheet.innerHTML = `
    <div class="sheet-backdrop" data-sheet="close"></div>
    <form class="sheet" data-sheet="save" autocomplete="off">
      <div class="sheet-head">${isTask ? '할 일 고치기' : '루틴 고치기'}</div>
      <input id="edit-title" aria-label="이름" enterkeyhint="done" value="${esc(item.Title)}">
      ${isTask ? `
        <div class="sheet-label">중요도</div>
        <div class="prio" role="radiogroup">
          ${PRIORITIES.map(p => `<button type="button" class="prio-btn ${p.value.toLowerCase()}${(item.Priority || 'None') === p.value ? ' on' : ''}" data-sheet="prio" data-value="${p.value}"><span class="ring"></span>${p.label}</button>`).join('')}
        </div>` : ''}
      ${linkRow}
      <div class="sheet-actions">
        <button type="button" class="danger" data-sheet="delete">삭제</button>
        <span class="grow"></span>
        <button type="button" class="ghost" data-sheet="close">취소</button>
        <button type="submit" class="save">저장</button>
      </div>
      <div class="sheet-note" id="sheet-note">${isTask ? '' : '루틴을 지우면 연속 기록도 함께 사라져요. '}${linkRow || !memosOfView() ? '' : 'PC에 들어간 뒤에 메모를 연결할 수 있어요.'}</div>
    </form>`;
  showSheet();
}

/** 메모 읽기 화면의 … 메뉴: 고정 · 매일 초기화 · 체크 모두 풀기 · 삭제(두 번 눌러야). */
function openMemoMenu(id) {
  const memo = findMemo(id);
  if (!memo) return;
  state.editing = null;
  state.memoMenu = id;
  state.confirmDelete = false;
  const hasChecked = memo.lines.some(l => l.kind === 'check' && l.checked);
  sheet.innerHTML = `
    <div class="sheet-backdrop" data-sheet="close"></div>
    <div class="sheet">
      <div class="sheet-head menu-head">${esc(memo.Title)}</div>
      <button type="button" class="menu-item" data-sheet="memo-pin"><span class="mi">${ICON.pin}</span>${memo.Pinned ? '고정 풀기' : '고정'}</button>
      <button type="button" class="menu-item" data-sheet="memo-daily"><span class="mi">${ICON.daily}</span>매일 처음부터 다시 ${memo.Daily ? '끄기' : '켜기'}</button>
      <button type="button" class="menu-item" data-sheet="memo-uncheck"${hasChecked ? '' : ' disabled'}><span class="mi">${ICON.uncheck}</span>체크 모두 풀기</button>
      <button type="button" class="menu-item danger" data-sheet="memo-delete"><span class="mi"></span>삭제</button>
      <div class="sheet-note" id="sheet-note">${memo.Daily ? '새 하루가 되면 체크가 모두 풀려요' : '켜 두면 새 하루가 될 때 체크가 모두 풀려요'}</div>
    </div>`;
  showSheet();
}

/** 고치기 창에서 '메모 연결'로 넘어갈 때 적던 이름과 고른 중요도. 돌아오면 다시 채우고, 연결하면 함께 넣는다. */
let sheetEdits = null;

function readSheetEdits() {
  return { title: document.getElementById('edit-title').value.trim(), priority: sheet.querySelector('.prio-btn.on')?.dataset.value };
}

/** 바뀐 것만 쌓는다. 하나라도 쌓았으면 true. */
function pushSheetEdits(item, edits) {
  if (!item || !edits) return false;
  let changed = false;
  if (edits.title && edits.title !== item.Title) { pushOp('rename', item.Id, edits.title); changed = true; }
  if (edits.priority && edits.priority !== (item.Priority || 'None')) { pushOp('priority', item.Id, edits.priority); changed = true; }
  return changed;
}

function backToEditor(id) {
  const edits = sheetEdits;
  state.editing = null;
  openEditor(id);
  if (!edits || state.editing !== id) return;
  document.getElementById('edit-title').value = edits.title;
  sheet.querySelectorAll('.prio-btn').forEach(b => b.classList.toggle('on', b.dataset.value === edits.priority));
}

/** 길게 누르기 창의 '메모 연결' → 메모 고르기(고정 먼저 · 최근 순) / 새 메모로 / 연결 끊기. */
function openLinkPicker(id) {
  const item = findItem(id);
  if (!item) return;
  const memos = [...(composeMemos() ?? [])].sort(memoOrder);
  const rows = memos.map(m => `
        <button type="button" class="menu-item pick${m.Id === item.MemoId ? ' on' : ''}" data-sheet="link-pick" data-memo="${esc(m.Id)}">
          <span class="mi">${m.Pinned ? ICON.pin : ''}</span><span class="pick-title">${esc(m.Title)}</span>${m.Id === item.MemoId ? '<span class="pick-on">연결됨</span>' : ''}
        </button>`).join('');
  sheet.innerHTML = `
    <div class="sheet-backdrop" data-sheet="link-back"></div>
    <div class="sheet">
      <div class="sheet-head menu-head">메모 연결 · ${esc(item.Title)}</div>
      <button type="button" class="menu-item accent" data-sheet="link-new"><span class="mi">${ICON.plus}</span>새 메모로</button>
      ${item.MemoId ? '<button type="button" class="menu-item" data-sheet="link-clear"><span class="mi"></span>연결 끊기</button>' : ''}
      <div class="pick-list">${rows || '<div class="sheet-note">아직 메모가 없어요</div>'}</div>
      <div class="sheet-actions"><span class="grow"></span><button type="button" class="ghost" data-sheet="link-back">취소</button></div>
    </div>`;
  showSheet();
}

/** 창을 보인다. 뒤로 단추가 앱을 나가지 않고 창만 닫게 기록을 하나 쌓는다(창 안에서 다른 창으로 넘어가면 그대로). */
function showSheet() {
  document.getElementById('toast')?.classList.remove('show');   // 앞의 알림이 창의 단추를 가리지 않게
  sheet.classList.add('open');
  if (!history.state?.sheet) history.pushState({ ...(history.state ?? {}), sheet: true }, '');
}

function clearSheet() {
  state.editing = null;
  state.memoMenu = null;
  state.confirmDelete = false;
  sheetPressed = false;
  sheet.classList.remove('open');
  sheet.innerHTML = '';
}

/** 창을 닫고, 쌓아 둔 기록도 걷는다. 그 popstate 는 우리가 부른 것이라 넘긴다. */
function closeEditor() {
  clearSheet();
  if (!history.state?.sheet) return;
  sheetPops++;
  history.back();
}
let sheetPops = 0;

// 길게 눌러 창이 뜬 뒤 손가락을 떼면 그 자리의 단추가 눌릴 수 있다. 창 안에서 새로 댄 것만 받는다(키보드로 누른 것은 detail 이 0).
let sheetPressed = false;
sheet.addEventListener('pointerdown', () => { sheetPressed = true; });
sheet.addEventListener('click', event => {
  if (event.detail && !sheetPressed) { event.preventDefault(); event.stopImmediatePropagation(); }
}, true);

/** 고친 것을 쌓고 보낸다. 사람이 누른 처리 안이라 열쇠가 없으면 이때 받는다. */
async function sendEdits() {
  if (!hasToken()) await requestToken();
  if (hasToken()) scheduleFlush();
}

sheet.addEventListener('click', async event => {
  const target = event.target.closest('[data-sheet]');
  if (!target || target.tagName === 'FORM') return;
  const id = state.editing;
  const memoId = state.memoMenu;
  const memo = memoId ? findMemo(memoId) : null;

  switch (target.dataset.sheet) {
    case 'close':
      closeEditor();
      return;

    case 'prio':
      sheet.querySelectorAll('.prio-btn').forEach(b => b.classList.toggle('on', b === target));
      return;

    case 'delete': {
      if (!state.confirmDelete) {
        state.confirmDelete = true;
        target.textContent = '한 번 더 누르면 삭제';
        target.classList.add('armed');
        return;
      }
      closeEditor();
      pushOp('delete', id);
      toast('지웠어요 · PC에서도 지워져요');
      await sendEdits();
      return;
    }

    // ── 메모 연결
    case 'link':
      sheetEdits = readSheetEdits();
      openLinkPicker(id);
      return;

    case 'link-back':
      backToEditor(id);
      return;

    case 'link-pick': {
      const item = findItem(id);
      closeEditor();
      const edited = pushSheetEdits(item, sheetEdits);
      if (!item || item.MemoId === target.dataset.memo) { if (edited) await sendEdits(); return; }
      pushOp('memo-link', id, target.dataset.memo);
      toast('메모를 연결했어요 · PC에 곧 들어가요');
      await sendEdits();
      return;
    }

    case 'link-clear':
      closeEditor();
      pushSheetEdits(findItem(id), sheetEdits);
      pushOp('memo-link', id, '');
      toast('연결을 끊었어요 · PC에 곧 들어가요');
      await sendEdits();
      return;

    case 'link-new': {
      // PC 의 '새로 만들기'와 같다: 항목 제목을 본문으로 새 메모를 만들어 잇고 연다.
      // 만드는 일(memo-save)을 먼저, 잇는 일(memo-link)을 뒤에 — PC 는 메모가 생긴 뒤에 잇는다.
      const item = findItem(id);
      if (!item) { closeEditor(); return; }
      const newId = uuid();
      const title = sheetEdits?.title || item.Title;
      pushSheetEdits(item, sheetEdits);
      pushOp('memo-save', newId, title, { Base: null });
      pushOp('memo-link', id, newId);
      openMemo(newId, false);
      toast('새 메모를 만들어 연결했어요 · PC에 곧 들어가요');
      await sendEdits();
      return;
    }

    // ── 메모 … 메뉴
    case 'memo-pin':
    case 'memo-daily': {
      closeEditor();
      if (!memo) return;
      const pin = target.dataset.sheet === 'memo-pin';
      const on = !(pin ? memo.Pinned : memo.Daily);
      pushOp(target.dataset.sheet, memo.Id, on ? 'true' : 'false');
      toast(pin ? (on ? '고정했어요' : '고정을 풀었어요') : (on ? '새 하루마다 체크를 풀게 했어요' : '이제 체크를 풀지 않아요'));
      await sendEdits();
      return;
    }

    case 'memo-uncheck':
      closeEditor();
      if (!memo) return;
      pushOp('memo-uncheck-all', memo.Id);
      toast('체크를 모두 풀었어요');
      await sendEdits();
      return;

    case 'memo-delete': {
      if (!memo) { closeEditor(); return; }
      if (!state.confirmDelete) {
        state.confirmDelete = true;
        target.innerHTML = '<span class="mi"></span>한 번 더 누르면 삭제';
        target.classList.add('armed');
        const note = document.getElementById('sheet-note');
        if (note) note.textContent = '지우면 PC의 메모 휴지통으로 가요';
        return;
      }
      clearSheet();
      pushOp('memo-delete', memo.Id);
      dropMemoDraft(memo.Id);
      if (history.state?.memo != null) history.go(history.state.sheet ? -2 : -1);   // 창과 메모의 기록을 함께 걷는다. popstate 가 메모를 닫는다
      else closeMemo();
      toast('지웠어요 · PC에서 휴지통으로 가요');
      await sendEdits();
      return;
    }
  }
});

sheet.addEventListener('submit', async event => {
  event.preventDefault();
  const id = state.editing;
  const item = findItem(id);
  if (!item) { closeEditor(); return; }

  const edits = readSheetEdits();
  closeEditor();

  const changed = pushSheetEdits(item, edits);
  if (!changed) return;

  toast('고쳤어요 · PC에 곧 들어가요');
  await sendEdits();
});

// 길게 누르기. 손가락이 움직이면(스크롤) 취소하고, 길게 누른 뒤의 클릭은 체크로 치지 않는다.
const LONG_PRESS_MS = 480;
let press = null;
let suppressClick = false;

app.addEventListener('pointerdown', event => {
  suppressClick = false;
  const row = event.target.closest('.row[data-id]');
  if (!row || event.target.closest('.memo-link')) return;   // 메모 아이콘은 길게 눌러도 고치기 창을 열지 않는다
  const id = row.dataset.id;
  press = {
    x: event.clientX,
    y: event.clientY,
    timer: setTimeout(() => { suppressClick = true; press = null; openEditor(id); }, LONG_PRESS_MS)
  };
});

function cancelPress() {
  if (press) clearTimeout(press.timer);
  press = null;
}

app.addEventListener('pointermove', event => {
  if (press && Math.hypot(event.clientX - press.x, event.clientY - press.y) > 10) cancelPress();
});
app.addEventListener('pointerup', cancelPress);
app.addEventListener('pointercancel', cancelPress);

// 안드로이드는 길게 누르면 contextmenu 도 보낸다. PC 브라우저의 우클릭도 같은 길로 온다.
app.addEventListener('contextmenu', event => {
  const row = event.target.closest('.row[data-id]');
  if (!row) return;
  event.preventDefault();
  if (event.target.closest('.memo-link')) return;
  cancelPress();
  suppressClick = true;
  openEditor(row.dataset.id);
});

// ───────── 누르기
//
// 무언가를 누를 때마다 열쇠부터 챙긴다. 구글 로그인 창은 사람이 누른 그 순간에만 열린다.

app.addEventListener('click', async event => {
  if (suppressClick) { suppressClick = false; event.preventDefault(); return; }
  const target = event.target.closest('[data-act]');
  if (!target || target.tagName === 'FORM') return;
  // 줄이 막 옮겨졌는데 그 전의 자리를 보고 누른 것이면 넘긴다(키보드로 누른 것은 detail 이 0 이다).
  if (event.detail && target.closest('.row') && (pressedAt - movedAt < MOVED_GUARD_MS || pressedAt - foldedAt < FOLD_GUARD_MS)) return;

  switch (target.dataset.act) {
    case 'connect':
      if (DEMO) { state.phase = 'today'; render(); return; }
      if (await requestToken()) {
        state.phase = 'today';
        await refresh();
      }
      return;

    case 'setup':
      state.phase = 'setup';
      app.innerHTML = '';
      render();
      window.scrollTo(0, 0);
      return;

    case 'setup-back':
      leaveSetup();
      return;

    case 'setup-copy':
      await copySetupScript();
      return;

    case 'setup-copy-link':
      try {
        await navigator.clipboard.writeText(document.getElementById('relay-link').textContent);
        toast('링크를 복사했어요');
      } catch { toast('링크를 길게 눌러 복사해 주세요'); }
      return;

    case 'setup-test':
      await testRelay();
      return;

    case 'relay-off':
      if (!confirm('로그인 없이 쓰기를 끌까요? 이 기기는 다시 구글 로그인으로 연결해요.')) return;
      state.relay = null;
      local.remove('relay');
      state.phase = state.view?.Today ? 'today' : 'signin';
      render();
      return;

    case 'refresh':
      if (!hasToken() && !await requestToken()) return;
      await refresh();
      return;

    case 'fold':
      state.showDone = !state.showDone;
      render();
      if (state.showDone) reveal(document.getElementById('done-part'));
      return;

    case 'fold-upcoming':
      state.showUpcoming = !state.showUpcoming;
      local.set('showUpcoming', state.showUpcoming);
      render();
      if (state.showUpcoming) reveal(document.getElementById('soon-part'));
      return;

    case 'tab':
      // 탭은 목록 화면(오늘 · 메모 목록)에만 있다 — 메모를 연 채로는 누를 수 없다.
      if (state.tab === target.dataset.tab) return;
      state.tab = target.dataset.tab === 'memo' ? 'memo' : 'today';
      local.set('tab', state.tab);
      app.innerHTML = '';
      render();
      window.scrollTo(0, 0);
      return;

    case 'memo-open':
      // 오늘 줄의 메모 아이콘도 여기로 온다. 가장 가까운 data-act 가 이것이라 줄 체크는 일어나지 않는다.
      if (!findMemo(target.dataset.memo)) return;
      openMemo(target.dataset.memo, !!target.closest('.memo-list'));
      return;

    case 'memo-back':
      if (history.state?.memo != null) history.back();   // popstate 가 닫는다
      else closeMemo();
      return;

    case 'memo-new':
      if (memosOfView()) await openMemoEditor(null);
      return;

    case 'memo-edit':
      await openMemoEditor(state.memoOpen);
      return;

    case 'memo-menu':
      openMemoMenu(state.memoOpen);
      return;

    case 'memo-tag':
      state.memoTag = state.memoTag && lower(state.memoTag) === lower(target.dataset.tag) ? null : target.dataset.tag || null;   // '전체'는 빈 글
      updateMemoList();
      return;

    case 'memo-check': {
      const memo = findMemo(state.memoOpen);
      if (!memo) return;
      const line = memo.lines[Number(target.dataset.line)];
      if (line?.kind !== 'check') return;

      if (navigator.vibrate) navigator.vibrate(8);
      pushOp('memo-check', memo.Id, line.text.trim(), { Line: line.index, Checked: !line.checked });
      await sendEdits();
      return;
    }

    case 'steps': {
      const id = target.closest('.row').dataset.id;
      const item = findItem(id);
      if (!openSteps.delete(id)) openSteps.add(id);
      dailySwitched.delete(id);
      if (item?.MemoId) heldSteps.delete(item.MemoId);
      render();
      if (openSteps.has(id)) reveal(app.querySelector(`.row[data-id="${CSS.escape(id)}"]`));
      return;
    }

    case 'step': {
      const id = target.closest('.row').dataset.id;
      const memo = findMemo(findItem(id)?.MemoId);
      if (!memo) { render(); return; }
      const busy = memoBusy(memo.Id, '체크해');
      if (busy) { toast(busy, true); return; }

      const checked = target.getAttribute('aria-checked') !== 'true';
      const step = findStep(drawn.steps.get(id) ?? [], Number(target.dataset.line), stepsOf(memo));
      if (!step) {
        render();
        toast('메모가 그새 바뀌어 다시 읽었어요');
        return;
      }
      if (navigator.vibrate) navigator.vibrate(8);
      if (step.done === checked) { render(); return; }   // 그새 다른 곳에서 이미 그렇게 됐다
      if (checked) holdStep(memo.Id, step.line);
      else heldSteps.delete(memo.Id);
      pushOp('memo-check', memo.Id, step.text, { Line: step.line, Checked: checked });
      await sendEdits();
      return;
    }

    case 'step-daily': {
      const id = target.closest('.row').dataset.id;
      const memo = findMemo(findItem(id)?.MemoId);
      if (!memo) { render(); return; }
      const busy = memoBusy(memo.Id, '바꿔');
      if (busy) { toast(busy, true); return; }
      const on = !memo.Daily;
      dailySwitched.add(id);
      pushOp('memo-daily', memo.Id, on ? 'true' : 'false');
      toast(on ? '새 하루마다 체크를 풀게 했어요' : '이제 체크를 풀지 않아요');
      await sendEdits();
      return;
    }

    case 'toggle': {
      const row = target.closest('.row');
      const item = findItem(row.dataset.id);
      if (!item) { render(); return; }
      // 누르는 사이 새 화면이 와서 이미 그렇게 됐으면 거꾸로 뒤집지 않는다.
      if (item.Done !== (row.dataset.done === 'true')) { render(); return; }

      if (navigator.vibrate) navigator.vibrate(8);
      // 끝냈으면 제자리에 잠깐 머문다. 머무는 동안 다시 누르면 취소다.
      if (item.Done) lingering.delete(item.Id);
      else linger(item.Id);
      // 새 반복(매월 · 격주 …) 루틴의 체크는 새 갈래로 보낸다. 옛 버전 PC 는 모르는 갈래를 건드리지 않아,
      // 새 버전 PC 가 받을 때까지 남는다 — 옛 PC 가 체크를 삼키지 않는다.
      // 지나가는 방식이어도 새 반복(매월 · 격주 …)이면 같다 — 옛 PC 는 그 루틴을 '오늘 차례 아님'으로 본다.
      if (item.Sticky || item.Ruled) pushOp(item.Done ? 'repeat-undone' : 'repeat-done', item.Id);
      else pushOp(item.Done ? 'undone' : 'done', item.Id);
      await sendEdits();
      return;
    }
  }
});

// 검색칸에서 엔터(키보드의 '검색')를 누르면 자판만 내린다.
app.addEventListener('keydown', event => {
  if (event.target.id === 'memo-search' && event.key === 'Enter' && !event.isComposing) event.target.blur();
});

// 날짜로 읽힐 만한 말. 폰은 날짜를 읽지 못해 PC 가 받을 때까지 적은 글 그대로 오늘에 보인다 — 잘못 들어간 줄 알지 않게 알린다.
const DATE_WORDS = /오늘|내일|모레|글피|다음\s*주|매일|날마다|매주|매월|매달|매년|격주|평일|주말|\d\s*(시|일|월|:|\/)|[월화수목금토일]요일/;

app.addEventListener('submit', async event => {
  event.preventDefault();
  const input = document.getElementById('compose');
  const text = input.value.trim();
  if (!text) return;

  input.value = '';
  state.draft = '';
  app.querySelector('.send').disabled = true;
  const { op } = pushOp(addKindOf(text), null, text);
  reveal(app.querySelector(`.row[data-id="${op.Id}"]`));
  toast(DATE_WORDS.test(text) ? '적어 뒀어요 · 날짜는 PC가 곧 정리해요' : '적어 뒀어요 · PC에 곧 들어가요');
  await sendEdits();
});

app.addEventListener('input', event => {
  if (event.target.id === 'memo-search') {
    state.memoSearch = event.target.value;
    updateMemoList();
    return;
  }
  if (event.target.id !== 'compose') return;
  state.draft = event.target.value;
  const send = app.querySelector('.send');
  if (send) send.disabled = !event.target.value.trim();
});

// 다른 앱 갔다가 돌아오면, 그리고 켜져 있는 동안 가끔 PC 쪽 변경을 가져온다.
// 숨겨지면 안 보낸 일을 바로 보낸다(keepalive) — 다시 열 때까지 묶이지 않게. 다시 연결되면 바로 받는다.
document.addEventListener('visibilitychange', () => {
  leaving = document.visibilityState === 'hidden';
  if (leaving) flushNow();
  else refresh();
});
window.addEventListener('pagehide', () => {
  leaving = true;
  flushNow();
});
window.addEventListener('online', () => {
  if (document.visibilityState === 'visible') refresh();
});
window.addEventListener('offline', () => updateStatus());
setInterval(() => {
  if (document.visibilityState === 'visible') refresh();
}, REFRESH_EVERY_MS);

// ───────── 메모 쓰기 · 고치기
//
// 글 칸은 #app 바깥(#memo-editor)에 둔다. #app 은 30초마다 다시 그려지는데, 그 안에 두면
// 쓰던 글 · 커서 · 한글 조합 중인 글자가 날아간다.
// 쓰는 글은 이 폰에 임시로 남긴다(memoDrafts) — 다른 앱에 갔다 와도, 앱을 닫았다 열어도 이어서 쓴다.
// 저장은 memo-save 하나: 본문 전체 + Base(고치기를 시작할 때 본 판, 새 메모면 null).
// PC 가 판을 대 보고 덮거나, 그 사이 PC 에서 고쳤으면 '(휴대폰 충돌 사본)' 새 메모로 남긴다. 어느 쪽 글도 사라지지 않는다.

// 서식 단추·Enter 이어 쓰기 — PC 의 MemoEditing 과 같은 규칙이다.
const EDIT_RX = {
  h2: /^##\s+/,
  h1: /^#\s+/,
  check: /^([ \t]*)(-\s+)?\[[ xX]?\]\s?/,
  numbered: /^([ \t]*)(\d{1,3})\.\s+/,
  bullet: /^([ \t]*)([-*])\s+/,
  indent: /^[ \t]*/
};

const LIST_KINDS = ['check', 'numbered', 'bullet'];

/** 줄 머리(MemoEditing.HeadOf). length 는 들여쓰기까지 넣은 기호 전체 길이, 기호가 없으면 들여쓰기 길이. */
function lineHead(line) {
  const indent = EDIT_RX.indent.exec(line)[0];
  const make = (kind, ind, length, number, prefix) => ({ kind, indent: ind, length, number, prefix });
  if (!line.trim()) return make('blank', indent, indent.length, 0, '');
  let m = EDIT_RX.h2.exec(line);
  if (m) return make('h2', '', m[0].length, 0, '## ');
  m = EDIT_RX.h1.exec(line);
  if (m) return make('h1', '', m[0].length, 0, '# ');
  m = EDIT_RX.check.exec(line);
  if (m) return make('check', m[1], m[0].length, 0, m[1] + (m[2] ? '- ' : '') + '[ ] ');   // 이어 쓸 때는 빈 칸
  m = EDIT_RX.numbered.exec(line);
  if (m) return make('numbered', m[1], m[0].length, parseInt(m[2], 10), m[1] + m[2] + '. ');
  m = EDIT_RX.bullet.exec(line);
  if (m) return make('bullet', m[1], m[0].length, 0, m[1] + m[2] + ' ');
  return make('text', indent, indent.length, 0, '');
}

function markerOf(kind, number) {
  return { h1: '# ', h2: '## ', numbered: Math.max(1, number) + '. ', bullet: '- ', check: '[ ] ' }[kind] ?? '';
}

/** 줄바꿈(\r\n · \n · \r)으로 나눈 줄들의 { start, length }. 글이 비어도 줄 하나는 있다. */
function lineSpans(text) {
  const list = [];
  let start = 0;
  for (let i = 0; i < text.length; i++) {
    const ch = text[i];
    if (ch !== '\r' && ch !== '\n') continue;
    list.push({ start, length: i - start });
    if (ch === '\r' && text[i + 1] === '\n') i++;
    start = i + 1;
  }
  list.push({ start, length: text.length - start });
  return list;
}

/** 그 자리가 들어 있는 줄. 줄바꿈 위의 자리는 그 앞 줄로 친다. */
function lineIndexAt(lines, pos) {
  let at = 0;
  for (let i = 0; i < lines.length && lines[i].start <= pos; i++) at = i;
  return at;
}

const spanText = (text, span) => text.substr(span.start, span.length);

/** 바로 위로 이어진 목록에서 같은 들여쓰기의 번호 줄 다음 번호. 빈 줄·글·소제목에서 끊긴다. 없으면 1. */
function nextListNumber(text, lines, index, indent) {
  for (let i = index - 1; i >= 0; i--) {
    const head = lineHead(spanText(text, lines[i]));
    if (!LIST_KINDS.includes(head.kind)) break;
    if (head.kind === 'numbered' && head.indent === indent) return Math.min(head.number + 1, 999);
  }
  return 1;
}

/**
 * 서식 단추(MemoEditing.Toggle): 커서 줄(골랐으면 걸친 줄들)에 그 기호를 켜고 끈다.
 * 고른 줄이 모두 이미 그 종류면 떼고, 아니면 다른 기호를 이 기호로 바꿔 붙인다. 여러 줄이면 빈 줄은 건너뛴다.
 * 돌려주는 것: { text, start, end } (뒤에서 앞으로 고른 방향은 그대로).
 */
function toggleMemoFormat(text, selectionStart, selectionEnd, kind) {
  const s = Math.max(0, Math.min(Math.min(selectionStart, selectionEnd), text.length));
  const e = Math.max(0, Math.min(Math.max(selectionStart, selectionEnd), text.length));
  const lines = lineSpans(text);
  const first = lineIndexAt(lines, s);
  let last = lineIndexAt(lines, e);
  if (last > first && e === lines[last].start) last--;   // 다음 줄 맨 앞까지 고른 것은 그 줄을 고른 것이 아니다

  const targets = [];
  for (let i = first; i <= last; i++) if (first === last || spanText(text, lines[i]).trim()) targets.push(i);
  if (!targets.length) targets.push(first);

  const remove = targets.every(i => lineHead(spanText(text, lines[i])).kind === kind);
  const firstHead = lineHead(spanText(text, lines[targets[0]]));
  let number = kind === 'numbered'
    ? nextListNumber(text, lines, targets[0], firstHead.kind === 'h1' || firstHead.kind === 'h2' ? '' : firstHead.indent) : 0;

  const changes = new Map();
  for (const i of targets) {
    const head = lineHead(spanText(text, lines[i]));
    const newHead = remove ? head.indent
      : kind === 'h1' || kind === 'h2' ? markerOf(kind, 0)
      : head.indent + markerOf(kind, number++);
    changes.set(i, { oldLength: head.length, newHead });
  }

  let out = '';
  const newStarts = [];
  let pos = 0;
  lines.forEach((line, i) => {
    out += text.slice(pos, line.start);
    newStarts[i] = out.length;
    const c = changes.get(i);
    out += c ? c.newHead + text.substr(line.start + c.oldLength, line.length - c.oldLength) : spanText(text, line);
    pos = line.start + line.length;
  });
  out += text.slice(pos);

  const map = (at, keepLineStart) => {
    const i = lineIndexAt(lines, at);
    const col = Math.min(at - lines[i].start, lines[i].length);
    const c = changes.get(i);
    if (!c) return newStarts[i] + col;
    if (keepLineStart && col === 0) return newStarts[i];   // 줄 맨 앞에서 시작한 선택은 새 기호까지 품는다
    if (col >= c.oldLength) return newStarts[i] + c.newHead.length + (col - c.oldLength);
    return newStarts[i] + c.newHead.length;                 // 기호 안에 있던 커서는 새 기호 뒤로
  };
  const has = s !== e;
  const newStart = map(s, has);
  const newEnd = has ? map(e, false) : newStart;
  return selectionStart <= selectionEnd
    ? { text: out, start: newStart, end: newEnd }
    : { text: out, start: newEnd, end: newStart };
}

/**
 * 들여쓰기 · 내어쓰기 단추: 커서 줄(골랐으면 걸친 줄들, 여러 줄이면 빈 줄은 건너뜀) 앞에 두 칸을 넣거나 뺀다.
 * 두 칸이 한 단계(memoIndent)이고 많아도 6단계(12칸)까지. 돌려주는 것: { text, start, end }.
 */
function indentMemoLines(text, selectionStart, selectionEnd, outdent) {
  const s = Math.max(0, Math.min(Math.min(selectionStart, selectionEnd), text.length));
  const e = Math.max(0, Math.min(Math.max(selectionStart, selectionEnd), text.length));
  const lines = lineSpans(text);
  const first = lineIndexAt(lines, s);
  let last = lineIndexAt(lines, e);
  if (last > first && e === lines[last].start) last--;

  const delta = new Map();   // 줄 → 바뀐 글자 수(+2 · -1 · -2 · 0)
  for (let i = first; i <= last; i++) {
    const line = spanText(text, lines[i]);
    if (first !== last && !line.trim()) continue;
    const lead = /^ */.exec(line)[0].length;
    if (outdent) delta.set(i, -Math.min(2, lead));
    else if (lead < 12) delta.set(i, 2);
  }

  let out = '';
  let pos = 0;
  const newStarts = [];
  lines.forEach((line, i) => {
    out += text.slice(pos, line.start);
    newStarts[i] = out.length;
    const d = delta.get(i) ?? 0;
    out += d > 0 ? '  ' + spanText(text, line) : text.substr(line.start - d, line.length + d);
    pos = line.start + line.length;
  });
  out += text.slice(pos);

  const map = at => {
    const i = lineIndexAt(lines, at);
    const col = Math.min(at - lines[i].start, lines[i].length);
    const d = delta.get(i) ?? 0;
    return newStarts[i] + Math.max(0, col + d);
  };
  const newStart = map(s);
  const newEnd = s === e ? newStart : map(e);
  return selectionStart <= selectionEnd
    ? { text: out, start: newStart, end: newEnd }
    : { text: out, start: newEnd, end: newStart };
}

/**
 * 체크·번호·점 줄에서 Enter(MemoEditing.ContinueList). 커서 뒤 글을 새 줄로 넘기며 같은 기호
 * (체크는 빈 칸, 번호는 다음 번호, 들여쓰기 그대로)를 붙인다. 기호만 있는 줄이면 기호를 지워 목록을 끝낸다.
 * 목록 줄이 아니거나 커서가 기호 앞·안이면 null(보통 줄바꿈). 돌려주는 것: { text, caret }.
 */
function continueMemoList(text, caret) {
  caret = Math.max(0, Math.min(caret, text.length));
  const lines = lineSpans(text);
  const line = lines[lineIndexAt(lines, caret)];
  const lineText = spanText(text, line);
  const head = lineHead(lineText);
  if (!LIST_KINDS.includes(head.kind)) return null;

  const col = caret - line.start;
  if (col < head.length || col > line.length) return null;

  if (!lineText.slice(head.length).trim()) {
    return { text: text.slice(0, line.start) + text.slice(line.start + line.length), caret: line.start };
  }
  const next = head.kind === 'numbered' ? head.indent + Math.min(head.number + 1, 999) + '. ' : head.prefix;
  const insert = (text.includes('\r\n') ? '\r\n' : '\n') + next;
  return { text: text.slice(0, caret) + insert + text.slice(caret), caret: caret + insert.length };
}

/** 서식 줄의 단추. name 은 기호 밑에 작게 보이는 이름(PC 메모 창의 서식 단추와 같은 말). */
const FORMATS = [
  { kind: 'h1', mark: '#', label: '큰 소제목', name: '큰 제목' },
  { kind: 'h2', mark: '##', label: '작은 소제목', name: '소제목' },
  { kind: 'numbered', mark: '1.', label: '번호', name: '번호' },
  { kind: 'bullet', mark: '-', label: '점', name: '점' },
  { kind: 'check', mark: '[ ]', label: '체크', name: '체크' },
  { kind: 'outdent', mark: '⇤', label: '내어쓰기', name: '왼쪽' },
  { kind: 'indent', mark: '⇥', label: '들여쓰기', name: '오른쪽' }
];

const editorEl = document.createElement('div');
editorEl.id = 'memo-editor';
document.body.appendChild(editorEl);

/**
 * 글 칸을 보이는 영역(visualViewport)에 맞춘다. iOS 사파리는 자판이 떠도 화면 높이를 줄이지 않아
 * 바닥에 붙은 서식 줄이 자판 뒤로 숨는다. 안드로이드(interactive-widget=resizes-content)는 화면이 같이 줄어
 * 보이는 영역 = 화면이라 전과 같다.
 */
function fitEditor() {
  const vv = window.visualViewport;
  if (!vv || !editorEl.classList.contains('open')) return;
  editorEl.style.top = Math.max(0, vv.offsetTop) + 'px';
  editorEl.style.height = vv.height + 'px';
  editorEl.style.bottom = 'auto';
}
/**
 * 자판이 올라오면 바닥의 탭을 치워 목록과 적는 칸에 자리를 준다. 안드로이드는 화면이 같이 줄어 적는 칸이
 * 자판 바로 위에 붙고, 화면이 안 줄어드는 iOS 는 가려진 만큼(--kb) 끌어 올린다.
 */
const tallest = { width: 0, height: 0 };
function fitKeyboard() {
  const vv = window.visualViewport;
  if (!vv || vv.scale > 1.01) return;   // 손가락으로 확대한 것은 자판이 아니다
  if (tallest.width !== vv.width) { tallest.width = vv.width; tallest.height = 0; }
  tallest.height = Math.max(tallest.height, vv.height);
  const typing = tallest.height - vv.height > 150 && /^(INPUT|TEXTAREA)$/.test(document.activeElement?.tagName ?? '');
  document.body.classList.toggle('keyboard', typing);
  const hidden = typing ? Math.max(0, document.documentElement.clientHeight - vv.height - vv.offsetTop) : 0;
  document.body.style.setProperty('--kb', hidden + 'px');
}
fitKeyboard();
window.visualViewport?.addEventListener('resize', fitKeyboard);
window.visualViewport?.addEventListener('scroll', fitKeyboard);
window.visualViewport?.addEventListener('resize', fitEditor);
window.visualViewport?.addEventListener('scroll', fitEditor);

let memoEdit = null;          // 쓰는 중인 글 { key, id, isNew, base, pcRev, start, startOps, text }
let draftTimer = 0;
let shiftEnter = false;       // Shift+Enter 는 이어 쓰지 않고 그냥 줄을 바꾼다
let afterEditorPop = null;    // 글 칸을 닫으며 걷어 낸 기록이 돌아오면 할 일

const memoArea = () => document.getElementById('memo-text');
const titleInput = () => document.getElementById('memo-title');

/**
 * 본문을 글 칸의 제목칸 · 본문칸으로 나눈다(PC MemoEditing.SplitTitle 과 같다). 파일은 그대로 '첫 줄이 제목'이고
 * 나누기는 화면에서만 한다. mark 는 첫 줄 앞의 큰 소제목 기호("# "), gap 은 제목과 본문 사이 줄바꿈(빈 줄을 두면 둘).
 * joinMemoTitle(splitMemoTitle(x)) === x.
 */
function splitMemoTitle(body) {
  const text = String(body ?? '').replace(/\r\n?/g, '\n');
  const at = text.indexOf('\n');
  const first = at < 0 ? text : text.slice(0, at);
  const mark = /^#[ \t]+/.exec(first)?.[0] ?? '';
  const title = first.slice(mark.length);
  if (at < 0) return { mark, title, gap: '', rest: '' };
  const after = text.slice(at + 1);
  return after.startsWith('\n')
    ? { mark, title, gap: '\n\n', rest: after.slice(1) }
    : { mark, title, gap: '\n', rest: after };
}

/** 제목칸 · 본문칸을 다시 본문 하나로. 제목은 한 줄, 제목만 있던 메모에 본문을 처음 쓰면 줄바꿈 하나로 잇는다. */
function joinMemoTitle({ mark, title, gap, rest }) {
  const oneLine = String(title ?? '').replace(/[\r\n]+/g, ' ');
  const body = String(rest ?? '').replace(/\r\n?/g, '\n');
  return (mark ?? '') + oneLine + (body && !gap ? '\n' : (gap ?? '')) + body;
}

/** 지금 글 칸의 글 = 제목칸 + 본문칸(저장 · 임시 글 · 바뀜 비교는 늘 이것으로). */
function editorText() {
  const area = memoArea();
  if (!area || !memoEdit) return memoEdit?.text ?? '';
  return joinMemoTitle({ ...(memoEdit.parts ?? { mark: '', gap: '' }), title: titleInput()?.value ?? '', rest: area.value });
}

function memoDrafts() {
  const all = local.get('memoDrafts', {});
  return all && typeof all === 'object' ? all : {};
}

/** 쓰는 글을 이 폰에 남긴다. 다시 열 때(앱을 닫았다 열어도) 이어서 쓴다. 남기지 못했으면(자리 모자람) false. */
function saveMemoDraft() {
  clearTimeout(draftTimer);
  if (!memoEdit) return false;
  const area = memoArea();
  if (area) {
    memoEdit.text = editorText();
    memoEdit.caret = area.selectionEnd;   // 본문칸 안의 자리
  }
  const all = memoDrafts();
  // 자리가 모자라 남겨 둔 저장 글(savedOp)은 그 일이 이 폰에 남거나 드라이브에 갈 때까지 덮지 않는다 —
  // 덮으면 앱이 닫혔을 때 그 저장 글이 사라진다.
  if (unpersistedSave(all[memoEdit.key])) return false;
  all[memoEdit.key] = { ...memoEdit, at: localIso(new Date()) };
  const saved = local.set('memoDrafts', all);
  local.set('memoEditing', memoEdit.key);
  return saved;
}

/**
 * 임시 글이 든 저장(savedOp)의 일이 아직 메모리에만 있는지(이 폰에도 · 드라이브에도 없고 PC 도 안 받음).
 * 일이 메모리에서도 사라졌으면(앱이 닫힘) 그 임시 글은 보통 임시 글이다 — 이어 쓰고 덮고 버릴 수 있다.
 */
function unpersistedSave(draft) {
  const id = draft?.savedOp;
  if (!id || !state.pending.some(op => op.Id === id)) return false;
  if (state.sent.has(id) || (state.view?.AppliedOps ?? []).includes(id)) return false;
  return !local.get('pending', []).some(op => op?.Id === id);
}

/**
 * 저장은 했는데 일(pending)을 이 폰에 남기지 못했을 때(자리 모자람): 일은 메모리에 있어 연결되면 가지만,
 * 그 전에 앱이 닫히면 사라진다. 그래서 임시 글을 버리지 않고 그 일의 번호(savedOp)를 붙여 둔다 —
 * 드라이브에 가거나 PC 가 받으면 버리고(pruneMemoDrafts), 일이 사라졌으면 다시 열 때 이어서 쓴다.
 */
function keepSavedDraft(ed, text, opId) {
  const all = memoDrafts();
  all[ed.key] = { ...ed, text, caret: text.length, savedOp: opId, at: localIso(new Date()) };
  local.set('memoDrafts', all);
  local.remove('memoEditing');
}

/** 저장 글(savedOp)의 일이 아직 이 폰의 메모리에 있거나 드라이브에 갔거나 PC 가 받았는지 — 그러면 임시 글은 쓸모없다. */
function draftSaved(draft) {
  const id = draft?.savedOp;
  if (!id) return false;
  return state.sent.has(id) || (state.view?.AppliedOps ?? []).includes(id) || state.pending.some(op => op.Id === id);
}

const DRAFT_KEEP_DAYS = 14;

/**
 * 쓸모없어진 임시 글을 버린다: 저장 글이 드라이브에 갔거나 PC 가 받은 것, 그리고 지금 없는 메모(지워짐)의 글 중
 * 14일 넘게 안 연 것. 새 메모('new')의 글은 메모가 없는 게 당연하니 날짜로 버리지 않는다.
 */
function pruneMemoDrafts() {
  const memos = composeMemos();
  const all = memoDrafts();
  const applied = new Set(state.view?.AppliedOps ?? []);
  const cutoff = Date.now() - DRAFT_KEEP_DAYS * 86400000;
  let changed = false;
  for (const [key, draft] of Object.entries(all)) {
    if (key === memoEdit?.key) continue;
    const sent = !!draft?.savedOp && (state.sent.has(draft.savedOp) || applied.has(draft.savedOp));
    const orphan = !!memos && key !== 'new' && !memos.some(m => m.Id === key) && !(new Date(draft?.at).getTime() > cutoff);
    if (sent || orphan) {
      delete all[key];
      changed = true;
    }
  }
  if (changed) local.set('memoDrafts', all);
}

/** 임시 글을 버린다. 아직 어디에도 안 남은 저장 글(savedOp)은 force 가 아니면 두고 간다(취소 · 뒤로 · 고친 것 없음). */
function dropMemoDraft(key, force) {
  const all = memoDrafts();
  if (key in all && (force || !unpersistedSave(all[key]))) {
    delete all[key];
    local.set('memoDrafts', all);
  }
  local.remove('memoEditing');
}

function editorNote(text, warn) {
  const el = document.getElementById('editor-note');
  if (!el) return;
  el.textContent = text;
  el.hidden = !text;
  el.classList.toggle('warn', !!warn);
}

/** 남겨 둔 글 중 이어 쓸 만한 것. 고친 것 없이 남은 것, 저장해서 일이 살아 있는 것은 버리고 지금 글로 연다. */
function usableDraft(key) {
  const draft = memoDrafts()[key];
  if (!draft || draft.text === draft.start || draftSaved(draft)) return null;
  return draft;
}

/** 그 메모의 아직 PC 가 안 받은 저장(memo-save) 번호들. 고치기 시작 글에 이미 들어 있는 저장을 기억해 둔다. */
function pendingSavesOf(id) {
  const applied = new Set(state.view?.AppliedOps ?? []);
  return state.pending.filter(op => op.Kind === 'memo-save' && op.Target === id && !applied.has(op.Id)).map(op => op.Id);
}

const HELD_NOTE = 'PC에서 이 메모를 쓰는 중이에요 · 저장하면 PC에서 쓰기를 마친 뒤 들어가요';

/**
 * 남겨 둔 글로 이어 쓸 때 Base 를 다시 본다. Base 는 고치기를 시작할 때 본 글의 판인데, 그 뒤에
 * - 그 메모에 체크 · 모두 풀기 같은 일만 더 있고(아직 PC 가 안 받은 다른 글 저장은 없음) PC 글은 그대로면
 *   (매일 초기화 메모를 새 하루라 풀어 보이는 것도 같다 — PC 는 초기화를 먼저 하고 이 저장을 넣는다):
 *   PC 가 이 저장에 닿을 때 가질 글은 지금 보이는 글이다 → 그 판으로 바꾼다(안 그러면 제 체크 때문에 충돌 사본이 생긴다).
 *   지금 보이는 글이 고치기의 시작 글이 된다 — 저장하면 이 글로 덮인다.
 * - PC 글이 바뀌었으면(PC 에서 고침 · 앞의 일을 받음): Base 는 그대로 두고 저장하면 충돌 사본이 될 수 있다고 알린다.
 * 돌려주는 것: { draft, note }. PC 가 쓰는 중이면 그것도 알린다(처음 열 때와 같다).
 */
async function resumeDraft(draft) {
  const notes = ['쓰던 글을 이어서 써요'];
  if (!draft.isNew) {
    const memo = findMemo(draft.id);
    const sent = sentMemo(draft.id);
    // PC 글이 그대로인지: 시작할 때의 PC 판이거나, 그때 얹어 계산한 판(앞의 일을 PC 가 예상대로 받음).
    const pcSame = !sent || sent.Rev === draft.pcRev || sent.Rev === draft.base;
    if (!memo) {
      notes.push('이 메모는 PC에 없어요 · 저장하면 새 메모로 남아요');
    } else if (!pcSame) {
      notes.push('그 사이 PC에서 이 메모가 바뀌었어요 · 저장하면 PC 글은 두고 충돌 사본으로 남아요');
    } else if (memo.Text !== draft.start) {
      // PC 글은 그대로인데 보이는 글이 바뀌었다. 체크 · 모두 풀기(어느 탭 · 기기에서든)나 새 하루의 매일 초기화뿐이면
      // Base 를 지금 글로 옮긴다. 아직 PC 가 안 받은 다른 글 전체(memo-save — 다른 탭 · 기기에서 고친 것)가 끼어 있으면
      // 옮기지 않는다 — 옮기면 PC 가 그 글을 넣은 뒤 이 저장이 판이 맞아 그 글을 사본 없이 덮는다.
      // 고치기를 시작할 때 이미 있던 저장(startOps — 이 폰의 앞 저장 등)은 시작 글에 들어 있어 세지 않는다.
      // 시각(At)으로 가르지 않는다: 다른 기기의 저장은 그 기기의 시각이라, 늦게 와도 시작보다 앞선 At 을 달고 있다.
      const applied = new Set(state.view?.AppliedOps ?? []);
      const known = new Set(draft.startOps ?? []);
      const otherSave = state.pending.some(op => op.Kind === 'memo-save' && op.Target === draft.id
        && !applied.has(op.Id) && op.Text !== draft.start && !known.has(op.Id));
      if (otherSave) {
        notes.push('그 사이 다른 곳에서 이 메모를 고쳤어요 · 저장하면 충돌 사본이 생길 수 있어요');
      } else {
        const startOps = pendingSavesOf(draft.id);   // 판을 재기 전에(그 사이 새로고침이 와도 시작 글과 맞게)
        draft = { ...draft, base: await memoBaseOf(memo), pcRev: sent?.Rev ?? null, start: memo.Text, startOps };
        notes.push('그 뒤 바꾼 체크 등은 저장하면 이 글대로 돼요');
      }
    }
    if (isHeldMemo(draft.id)) notes.push(HELD_NOTE);
  }
  return { draft, note: notes.join(' · ') };
}

/**
 * 글 칸을 연다. id 가 없으면 새 메모. 남겨 둔 글이 있으면 그것으로 이어 쓴다(Base 는 resumeDraft 가 다시 본다 —
 * 그 사이 PC 에서 고쳤으면 저장할 때 충돌 사본으로 남는다).
 */
async function openMemoEditor(id) {
  if (memoEdit) return;
  const key = id ?? 'new';
  // 새 메모는 모두 'new' 한 칸에 남는다. 앞서 저장한 새 메모가 아직 메모리에만 있으면(자리 모자람)
  // 새 메모를 또 저장할 때 그 칸을 덮어, 앱이 닫히면 앞 메모 글이 사라진다 — 보내질 때까지 새로 열지 않는다.
  if (!id && unpersistedSave(memoDrafts().new)) {
    toast('앞서 저장한 새 메모를 아직 휴대폰에 남기지 못했어요(저장 공간 모자람) · 연결되어 보낸 뒤 새 메모를 써 주세요', true);
    return;
  }
  let draft = usableDraft(key);
  let note = '';

  if (draft) {
    ({ draft, note } = await resumeDraft(draft));
  } else if (id) {
    const memo = findMemo(id);
    if (!memo) return;
    // 시작 글과 같은 때의 것을 판을 재기 전에 읽는다 — 재는 사이 새로고침이 오면 pcRev 만 새것이 된다.
    const pcRev = sentMemo(id)?.Rev ?? null;
    const startOps = pendingSavesOf(id);
    draft = { key, id, isNew: false, base: await memoBaseOf(memo), pcRev, start: memo.Text, startOps, text: memo.Text };
    if (isHeldMemo(id)) note = HELD_NOTE;
  } else {
    draft = { key, id: uuid(), isNew: true, base: null, pcRev: null, start: '', text: '' };
  }
  if (memoEdit) return;   // 기다리는 사이 두 번 눌렀다
  showMemoEditor(draft, note);
}

function showMemoEditor(draft, note) {
  memoEdit = { ...draft };
  delete memoEdit.savedOp;
  closeEditor();
  editorEl.innerHTML = `
    <div class="editor">
      <header class="strap"><div class="strap-in">
        <button class="text-btn" data-ed="cancel">취소</button>
        <div class="editor-title">${draft.isNew ? '새 메모' : '메모 고치기'}</div>
        <button class="save-btn" data-ed="save">저장</button>
      </div></header>
      <div class="editor-note" id="editor-note"${note ? '' : ' hidden'}>${esc(note)}</div>
      <input id="memo-title" class="memo-title-input" type="text" autocomplete="off" enterkeyhint="next" placeholder="제목">
      <textarea id="memo-text" autocomplete="off" spellcheck="false" placeholder="내용"></textarea>
      <div class="format-bar" role="toolbar" aria-label="서식">
        ${FORMATS.map(f => `<button data-fmt="${f.kind}" aria-label="${f.label}"><b>${esc(f.mark)}</b><small>${esc(f.name)}</small></button>`).join('')}
      </div>
    </div>`;
  const area = memoArea();
  const parts = splitMemoTitle(draft.text ?? '');
  memoEdit.parts = { mark: parts.mark, gap: parts.gap };
  titleInput().value = parts.title;
  area.value = parts.rest;
  document.body.classList.add('memo-editing');
  editorEl.classList.add('open');
  fitEditor();
  // 안드로이드 뒤로 단추가 글 칸을 닫게 기록을 하나 쌓는다(쓰던 글은 남는다).
  history.pushState({ ...(history.state ?? {}), editor: true }, '');
  saveMemoDraft();
  // 새 메모(제목이 비었음)는 제목칸부터, 고치기는 본문칸 쓰던 자리에서.
  if (!parts.title) {
    titleInput().focus();
    return;
  }
  const caret = Math.min(draft.caret ?? area.value.length, area.value.length);
  area.focus();
  area.setSelectionRange(caret, caret);
}

function hideMemoEditor() {
  clearTimeout(draftTimer);
  memoEdit = null;
  editorEl.classList.remove('open');
  editorEl.style.top = editorEl.style.height = editorEl.style.bottom = '';
  editorEl.innerHTML = '';
  document.body.classList.remove('memo-editing');
  local.remove('memoEditing');
}

/** 글 칸을 닫고 쌓아 둔 기록을 걷는다. then 은 기록이 돌아온 뒤에 한다(그 사이 새 기록을 쌓으면 꼬인다). */
function leaveMemoEditor(then) {
  hideMemoEditor();
  render();
  if (history.state?.editor) {
    afterEditorPop = then ?? (() => {});
    history.back();
  } else then?.();
}

/**
 * 저장 하나를 일로 쌓는다. 바로 앞의 같은 메모 일이 아직 어디에도 안 올라간 저장이고 이 글이 그 글을 이어 고친 것이면
 * (Base = 그 글의 판) 둘을 하나로 합친다 — 본문 전체가 inbox 에 들어가므로 저장을 여러 번 하면 그만큼 커진다.
 * 합친 일은 앞 일의 Base · At 그대로, 글만 새 글로, 번호는 새로 뽑는다: 앞 일이 사실은 올라갔다면(답만 못 받음 ·
 * 다른 탭이 보냄) 같은 번호의 옛 글이 이겨 새 글이 사라지지만, 새 번호면 둘 다 가서 PC 가 뒤의 것을 충돌 사본으로 남긴다.
 * 돌려주는 것: pushOp 와 같은 { op, saved }.
 */
async function queueMemoSave(ed, text) {
  const base = ed.isNew ? null : ed.base ?? '';
  const applied = new Set(state.view?.AppliedOps ?? []);
  const last = state.pending
    .filter(op => op.Target === ed.id && isMemoOp(op) && !applied.has(op.Id))
    .sort((a, b) => a.At.localeCompare(b.At) || a.Id.localeCompare(b.Id))
    .pop();
  const candidate = !!last && !ed.isNew && !!base && last.Kind === 'memo-save' && typeof last.Text === 'string';
  const continues = candidate && base === await memoRev(last.Text);
  // 판을 재는 사이 올리기가 시작됐거나 끝났을 수 있어 그 뒤에 본다.
  if (!continues || uploading || state.sent.has(last.Id) || !state.pending.includes(last)) {
    return pushOp('memo-save', ed.id, text, { Base: base });
  }

  const op = { ...last, Id: uuid(), Text: text, Day: logicalToday() };
  const before = state.pending;
  state.pending = state.pending.map(o => (o === last ? op : o));
  if (commitPending()) return { op, saved: true };
  // 합친 것을 남기지 못했다(자리 모자람): 이 폰에는 앞 일이 그대로 남아 있어 둘 다 가면 같은 Base 가 둘이 되어
  // 쓸데없는 충돌 사본이 생긴다. 앞 일을 되돌리고 이 글은 앞 글을 이어 고친 저장(Base = 앞 글의 판)으로 따로 쌓는다.
  state.pending = before;
  return pushOp('memo-save', ed.id, text, { Base: base });
}

let savingMemo = false;      // 저장 단추를 두 번 눌러도 한 번만(합치기는 판을 재느라 잠깐 기다린다)

async function saveMemoEditor() {
  const ed = memoEdit;
  const area = memoArea();
  if (!ed || !area || savingMemo) return;
  const text = editorText();

  // 고친 것이 없으면 크기와 상관없이 그냥 닫는다(큰 메모를 열었다 닫기만 해도 막히지 않게).
  if (ed.isNew ? !text.trim() : text === ed.start) {
    dropMemoDraft(ed.key);
    leaveMemoEditor(() => toast(ed.isNew ? '빈 메모는 만들지 않았어요' : '바뀐 것이 없어요'));
    return;
  }
  const bytes = utf8Bytes(text);
  if (bytes > MEMO_MAX_BYTES) {
    saveMemoDraft();
    editorNote(`글이 너무 길어요(${Math.ceil(bytes / 1024)} KB) · 한 메모는 200 KB 까지 보낼 수 있어요. 나눠서 써 주세요`, true);
    return;
  }

  savingMemo = true;
  let queued;
  try {
    queued = await queueMemoSave(ed, text);
  } finally {
    savingMemo = false;
  }
  const { op, saved } = queued;
  // 일을 이 폰에 남겼을 때만 임시 글을 버린다. 못 남겼으면(자리 모자람) 앱이 닫혀도 글이 남게 임시 글을 둔다.
  if (saved) dropMemoDraft(ed.key, true);   // 새 일이 남았다(합쳐서 옛 저장 글의 일이 없어졌어도 버린다)
  else keepSavedDraft(ed, text, op.Id);
  leaveMemoEditor(() => {
    if (ed.isNew) openMemo(ed.id, true);
    if (!saved) toast('휴대폰 저장 공간이 모자라 임시로만 들고 있어요 · 연결되면 바로 보내요', true);
    else toast(ed.isNew ? '새 메모를 적어 뒀어요 · PC에 곧 들어가요' : '저장했어요 · PC에 곧 들어가요');
  });
  await sendEdits();
}

function cancelMemoEditor() {
  const ed = memoEdit;
  const area = memoArea();
  if (!ed) return;
  if (area && editorText() !== ed.start && !confirm(ed.isNew ? '쓰던 새 메모를 버릴까요?' : '고친 것을 버릴까요?')) return;
  dropMemoDraft(ed.key);
  leaveMemoEditor();
}

editorEl.addEventListener('click', event => {
  const fmt = event.target.closest('[data-fmt]');
  if (fmt) {
    const area = memoArea();
    const kind = fmt.dataset.fmt;
    const r = kind === 'indent' || kind === 'outdent'
      ? indentMemoLines(area.value, area.selectionStart, area.selectionEnd, kind === 'outdent')
      : toggleMemoFormat(area.value, area.selectionStart, area.selectionEnd, kind);
    area.value = r.text;
    area.focus();
    area.setSelectionRange(Math.min(r.start, r.end), Math.max(r.start, r.end), r.start > r.end ? 'backward' : 'forward');
    saveMemoDraft();
    return;
  }
  const act = event.target.closest('[data-ed]')?.dataset.ed;
  if (act === 'save') saveMemoEditor();
  else if (act === 'cancel') cancelMemoEditor();
});

// 서식 단추를 눌러도 글 칸이 커서·자판을 놓지 않게 한다.
editorEl.addEventListener('pointerdown', event => {
  if (event.target.closest('[data-fmt], [data-ed]')) event.preventDefault();
});

editorEl.addEventListener('keydown', event => {
  if (event.target.id === 'memo-text' && event.key === 'Enter') shiftEnter = event.shiftKey;
  // 제목칸에서 Enter(자판의 '다음')는 본문칸 맨 앞으로 — 제목은 한 줄이다.
  if (event.target.id === 'memo-title' && event.key === 'Enter' && !event.isComposing) {
    event.preventDefault();
    const area = memoArea();
    area?.focus();
    area?.setSelectionRange(0, 0);
  }
});

/**
 * Enter 이어 쓰기. 줄바꿈이 들어간 뒤에 고친다 — 안드로이드 자판은 keydown 을 제대로 안 주는 일이 많아서다.
 * 한글을 조합하는 중(isComposing)에는 손대지 않고, Shift+Enter 는 그냥 줄바꿈이다.
 */
editorEl.addEventListener('input', event => {
  const area = event.target;
  if (area.id === 'memo-title') {
    clearTimeout(draftTimer);
    draftTimer = setTimeout(saveMemoDraft, 400);
    return;
  }
  if (area.id !== 'memo-text') return;
  const shift = shiftEnter;
  shiftEnter = false;
  const lineBreak = event.inputType === 'insertLineBreak' || event.inputType === 'insertParagraph'
    || (event.inputType === 'insertText' && event.data === '\n');
  if (lineBreak && !event.isComposing && !shift) {
    const caret = area.selectionStart;
    if (caret === area.selectionEnd && caret > 0 && area.value[caret - 1] === '\n') {
      const r = continueMemoList(area.value.slice(0, caret - 1) + area.value.slice(caret), caret - 1);
      if (r) {
        area.value = r.text;
        area.setSelectionRange(r.caret, r.caret);
      }
    }
  }
  clearTimeout(draftTimer);
  draftTimer = setTimeout(saveMemoDraft, 400);
});

// 다른 앱으로 가면 바로 남긴다(안드로이드는 뒤에 있는 앱을 말없이 닫기도 한다).
document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'hidden') saveMemoDraft();
});
window.addEventListener('pagehide', () => saveMemoDraft());

window.addEventListener('popstate', () => {
  if (sheetPops) { sheetPops--; return; }
  if (sheet.classList.contains('open')) {
    const id = state.editing;
    if (id && sheet.querySelector('.pick-list')) backToEditor(id);   // 메모 고르기에서 뒤로는 고치기 창으로
    else clearSheet();
    return;
  }
  if (afterEditorPop) {
    const then = afterEditorPop;
    afterEditorPop = null;
    then();
    return;
  }
  if (memoEdit) {
    // 안드로이드 뒤로: 글 칸만 닫는다. 고친 것이 있으면 남겨 두고 다시 열 때 이어서 쓴다.
    const area = memoArea();
    const key = memoEdit.key;
    const changed = !!area && editorText() !== memoEdit.start;
    if (changed && !saveMemoDraft()) {
      // 남기지 못했다(자리 모자람) — 닫으면 글이 사라진다. 글 칸을 그대로 두고 알린다.
      history.pushState({ ...(history.state ?? {}), editor: true }, '');
      editorNote(unpersistedSave(memoDrafts()[key])
        ? '앞서 저장한 글이 아직 남지 않았어요 · 저장하거나 취소해 주세요'
        : '휴대폰 저장 공간이 모자라 쓰던 글을 남겨 둘 수 없어요 · 저장하거나 취소해 주세요', true);
      return;
    }
    if (!changed) dropMemoDraft(key);
    hideMemoEditor();
    render();
    if (changed) toast('쓰던 글은 남겨 뒀어요 · 다시 열면 이어서 써요');
    return;
  }
  if (state.memoOpen) {
    closeMemo();
    return;
  }
  // 열린 것이 없는데 메모 · 글 칸 기록이다: 앱을 다시 열 때 맨 위만 지워 그 아래 남은 옛 기록이다.
  // 그대로 두면 뒤로 단추가 그만큼 헛돈다 — 하나 더 걷는다.
  if (history.state?.memo != null || history.state?.editor || history.state?.sheet) history.back();
});

// ───────── 시작

function loadDemo() {
  const today = logicalToday();
  const now = new Date();
  const minutesAgo = m => localIso(new Date(now.getTime() - m * 60000));
  const ids = Array.from({ length: 9 }, () => uuid());
  const memoIds = Array.from({ length: 4 }, () => uuid());

  state.view = {
    Version: 1,
    GeneratedAt: minutesAgo(3),
    Today: today,
    DayStartHour: 4,
    Routines: [
      { Id: ids[0], Title: '물 2L 마시기', Done: true, Streak: 12 },
      { Id: ids[1], Title: '스트레칭 10분', Done: false, Time: '22:00:00', Streak: 4, MemoId: memoIds[1] },
      { Id: ids[2], Title: '하루 정산 기록', Done: false, Streak: 0 },
      { Id: uuid(), Title: '카드값 정산', Done: false, Time: '15:00:00', Streak: 0, Sticky: true, Overdue: 3 }
    ],
    Tasks: [
      { Id: ids[3], Title: '분기 매출 정리해서 메일 보내기', Done: false, Priority: 'High', Due: today, Time: '15:00:00', MemoId: memoIds[2] },
      { Id: ids[4], Title: '택배 반품 접수', Done: false, Priority: 'Medium', Due: today, CarryOverCount: 2 },
      { Id: ids[5], Title: '치과 예약 전화', Done: false, Priority: 'None' },
      { Id: ids[6], Title: '은행 서류 제출', Done: true, Priority: 'None', Due: today }
    ],
    Upcoming: [
      { Id: ids[8], Title: '월말 정산 자료 준비', Done: false, Priority: 'Medium', Due: addDays(today, 2) }
    ],
    AppliedOps: [],
    Memos: [
      {
        Id: memoIds[0], Title: 'AK넷 일별 정책서 배포', Pinned: true, Daily: false, Reset: null, Tags: ['AK넷', '업무'],
        Rev: 'demo0', Updated: minutesAgo(40),
        Text: '# AK넷 일별 정책서 배포\n#AK넷 #업무\n\n## 아침\n1. 정책서 파일 받기\n2. 단가표 확인\n  - 지난주와 다른 칸 표시\n\n## 보내기\n[x] 대리점 단톡방 공지\n[ ] 본사 메일 회신\n- [ ] 정산 시트 갱신\n    [ ] 바뀐 단가만 따로 표시\n\n늦어도 10시 전에 끝낸다.'
      },
      {
        Id: memoIds[1], Title: '아침 루틴', Pinned: false, Daily: true, Reset: today, Tags: ['루틴'],
        Rev: 'demo1', Updated: minutesAgo(90),
        Text: '아침 루틴 #루틴\n[x] 물 한 컵\n[ ] 비타민\n[ ] 스트레칭 5분\n[ ] 오늘 할 일 훑기'
      },
      {
        Id: memoIds[2], Title: '정산 절차', Pinned: false, Daily: false, Reset: null, Tags: ['정산', '업무'],
        Rev: 'demo2', Updated: minutesAgo(60 * 26),
        Text: '정산 절차 #정산\n매달 말일 전에 끝낸다.\n\n1. 판매 내역 내려받기\n2. 반품 빼기\n3. 시트에 붙여넣기\n* 영수증은 따로 모아 둔다\n\n[ ] 이번 달 영수증 사진'
      },
      {
        Id: memoIds[3], Title: '읽을 책', Pinned: false, Daily: false, Reset: null, Tags: [],
        Rev: 'demo3', Updated: minutesAgo(60 * 24 * 5),
        Text: '읽을 책\n- 아주 작은 습관의 힘\n- 딥 워크\n- 몰입'
      }
    ]
  };
  state.pending = [
    { Id: ids[7], Kind: 'add', Target: null, Text: '퇴근길에 우유 사기', At: minutesAgo(1), Day: today }
  ];
  state.phase = 'today';
}

// 메모를 연 채 새로고침했으면 그 기록이 남아 있다. 열린 메모는 기억하지 않으므로 지운다.
if (history.state?.memo != null || history.state?.editor || history.state?.sheet) history.replaceState(null, '');

if (DEMO) {
  loadDemo();
} else {
  takeRelayFromLink();
  restoreToken();
  state.phase = state.view?.Today ? 'today' : (local.get('connected', false) || state.relay ? 'waiting-pc' : 'signin');
}

render();

/**
 * 쓰던 메모 글 칸을 연 채 앱이 닫혔으면 그대로 다시 연다(열 때와 같이 Base · PC 쓰는 중을 다시 본다).
 * 이어 쓸 것이 없으면(고친 것 없음 · 저장이 살아 있음 — usableDraft) 다시 열지 않는다: 옛 글로 열면
 * 그 사이 PC 가 고친 것을 모른 채 저장해 쓸데없는 충돌 사본이 생긴다. PC 화면이 아직 없으면 그냥 둔다.
 */
function reopenMemoEditor() {
  const key = DEMO ? null : local.get('memoEditing', null);
  if (!key || !state.view?.Today || memoEdit) return;
  const draft = usableDraft(key);
  if (!draft) {
    dropMemoDraft(key);
    return;
  }
  resumeDraft(draft).then(r => { if (!memoEdit) showMemoEditor(r.draft, r.note); });
}

{
  // 화면을 자리 때문에 못 남겼으면 첫 새로고침으로 받은 뒤에 다시 연다.
  const later = !state.view?.Today;
  if (!later) reopenMemoEditor();
  if (!DEMO) pruneMemoDrafts();
  const first = refresh();
  if (later) first.then(reopenMemoEditor);
}
