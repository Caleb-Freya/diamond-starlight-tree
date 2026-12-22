// 星钻圣诞树 · 交互控制、照片 360° 旋飞出入、钻石银河雨、音乐律动与精准手势对接
import { createStarlightScene } from './scene.js?v=20261221e';
import { createGestureController } from './gestures.js?v=20261220s';
import { loadPhotoNotes, savePhotoNote, loadWishes, saveWish } from './config.js';
import { loadAllPhotos, saveUploadedFiles, clearUploadedPhotos } from './photoStore.js?v=20261221c';
import { createGreetingOverlay } from './greetingOverlay.js?v=20261220c';

const $ = (id) => document.getElementById(id);
const container = $('canvas-container');
const toastEl = $('toast');
let toastTimer = null;

function showToast(msg) {
  toastEl.textContent = msg;
  toastEl.classList.add('show');
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toastEl.classList.remove('show'), 2300);
}

let currentPhotoIdx = -1;
let photoOpen = false;
let photoAnimTimer = null;

// 手机端把整页锁在视口里：页面不滚动，控制台保持 fixed（控制台内部仍可独立上下滑）
(function lockMobilePageScroll() {
  const isPhone = () => window.matchMedia('(max-width: 720px)').matches;
  const reset = () => { if (isPhone() && (window.scrollX || window.scrollY)) window.scrollTo(0, 0); };
  window.addEventListener('scroll', reset, { passive: true });
  window.addEventListener('resize', reset, { passive: true });
  window.visualViewport?.addEventListener('resize', reset, { passive: true });
  window.addEventListener('orientationchange', () => setTimeout(reset, 200));
})();

// 控制台仅记忆主题；粒子形态、银河雨、烟花、记忆星片、面板展开状态每次进入都回到默认（开 / 圣诞树）
const CONSOLE_SETTINGS_KEY = 'xinzuan_console_settings_v1';
const CONSOLE_SETTINGS_DEFAULT = { theme: 'silver' };
function loadConsoleSettings() {
  try {
    const raw = JSON.parse(localStorage.getItem(CONSOLE_SETTINGS_KEY) || '{}') || {};
    return {
      theme: ['silver', 'champagne', 'rose', 'emerald'].includes(raw.theme) ? raw.theme : CONSOLE_SETTINGS_DEFAULT.theme,
    };
  } catch {
    return { ...CONSOLE_SETTINGS_DEFAULT };
  }
}
const consoleSettings = loadConsoleSettings();
function saveConsoleSettings() {
  try { localStorage.setItem(CONSOLE_SETTINGS_KEY, JSON.stringify(consoleSettings)); } catch {}
}

const app = createStarlightScene(container, (idx) => openPolaroid(idx));
app.setTheme(consoleSettings.theme);
document.querySelectorAll('#themeGroup .pill').forEach((b) => b.classList.toggle('active', b.dataset.theme === consoleSettings.theme));
const greetingOverlay = createGreetingOverlay(() => app.getIntroTime());

// 开场点击遮罩：未点击前不自动播放，点击「点亮这颗星」才开始
const startOverlay = $('startOverlay');
$('btnStartShow').addEventListener('click', async () => {
  if (startOverlay.classList.contains('dismissed')) return;
  startOverlay.classList.add('dismissed');
  document.body.classList.remove('start-pending');
  // click 事件本身就是最稳妥的移动端用户手势：先同步触发播放；
  // 手机端若音频还没就绪，等它真正开始（或最多等 1.2 秒）再启动画面，避免先动画面后出音乐
  const boxStarted = startBoxMusic(false);
  await Promise.race([boxStarted, new Promise((resolve) => setTimeout(resolve, 1200))]);
  app.startShow();
  greetingOverlay.replay();
  // 音频已开始、开场动画已启动后再预热手势模型，让首次点「手势控制」不用再等下载
  gestureController.warmGestureAssets();
});

// 启动时自动加载 photos/ 文件夹 + 浏览器本地导入的回忆照片（空相册也能优雅运行）
async function syncPhotos(silent = true) {
  const list = await loadAllPhotos();
  app.rebuildPhotos(list);
  const hasUploads = list.some((p) => p.source === 'upload');
  $('clearPhotosBtn').hidden = !hasUploads;
  if (!silent) showToast(`已挂上 ${list.length} 张回忆照片 ✦`);
}
syncPhotos(true);

$('photoFileInput').addEventListener('change', async (e) => {
  const added = await saveUploadedFiles(e.target.files);
  e.target.value = '';
  if (!added.length) return;
  await syncPhotos(true);
  showToast(`已添加 ${added.length} 张照片并保存在本机浏览器 ✦`);
});

$('clearPhotosBtn').addEventListener('click', async () => {
  if (photoOpen) closePolaroid();
  await clearUploadedPhotos();
  await syncPhotos(true);
  showToast('已清空网页导入的照片');
});

// 1. 鼠标/触控拖拽旋转与滚轮缩放（触屏横向快滑不触发点击）
let dragging = false, moved = false, lastX = 0, lastY = 0;
let dragStartX = 0, dragStartY = 0, dragPointerType = 'mouse', dragMode = '';
container.addEventListener('pointerdown', (e) => {
  dragging = true; moved = false; lastX = e.clientX; lastY = e.clientY;
  dragStartX = e.clientX; dragStartY = e.clientY;
  dragPointerType = e.pointerType || 'mouse'; dragMode = 'pending';
});
window.addEventListener('pointermove', (e) => {
  if (!dragging) return;
  const dx = e.clientX - lastX, dy = e.clientY - lastY;
  if (Math.abs(dx) + Math.abs(dy) > 4) moved = true;
  if (dragPointerType === 'touch') {
    if (dragMode === 'pending') {
      const tx = e.clientX - dragStartX, ty = e.clientY - dragStartY;
      if (Math.abs(tx) > 12 || Math.abs(ty) > 12) dragMode = Math.abs(tx) > Math.abs(ty) * 1.15 ? 'swipe' : 'rotate';
    }
    if (dragMode === 'pending' || dragMode === 'swipe') { lastX = e.clientX; lastY = e.clientY; return; }
  }
  app.ctrl.targetRotY += dx * 0.0065;
  app.ctrl.targetRotX = Math.max(-0.42, Math.min(0.55, app.ctrl.targetRotX + dy * 0.0045));
  lastX = e.clientX; lastY = e.clientY;
});
window.addEventListener('pointerup', (e) => {
  if (dragging) {
    if (dragPointerType === 'touch') {
      const tx = e.clientX - dragStartX, ty = e.clientY - dragStartY;
      const isHorizontal = Math.abs(tx) > Math.abs(ty) * 1.15;
      if (dragMode === 'swipe' || (isHorizontal && Math.abs(tx) > 50)) {
        // 触屏横向滑动不再触发钻石银河雨 / 五彩烟花：这两个手势已移除
      } else if (!moved) {
        app.hitTestPhoto(e.clientX, e.clientY);
      }
    } else if (!moved) {
      app.hitTestPhoto(e.clientX, e.clientY);
    }
  }
  dragging = false; dragMode = '';
});
window.addEventListener('pointercancel', () => { dragging = false; dragMode = ''; });
container.addEventListener('wheel', (e) => {
  e.preventDefault();
  app.ctrl.targetZoom = Math.max(15, Math.min(65, app.ctrl.targetZoom + e.deltaY * 0.016));
}, { passive: false });

// 2. 四大主题、四大形态、重播点亮与自动特效开关
function syncShapeUi(shapeKey) {
  document.querySelectorAll('#shapeGroup .pill').forEach((b) => b.classList.toggle('active', b.dataset.shape === shapeKey));
  document.querySelectorAll('[data-shape-quick]').forEach((b) => b.classList.toggle('active', b.dataset.shapeQuick === shapeKey));
}
function selectShape(shapeKey, label) {
  syncShapeUi(shapeKey);
  app.setShape(shapeKey);
  if (label) showToast(`形态变换：${label}`);
}
syncShapeUi('tree');

$('themeGroup').addEventListener('click', (e) => {
  const btn = e.target.closest('[data-theme]');
  if (!btn) return;
  document.querySelectorAll('#themeGroup .pill').forEach((b) => b.classList.remove('active'));
  btn.classList.add('active');
  app.setTheme(btn.dataset.theme);
  consoleSettings.theme = btn.dataset.theme;
  saveConsoleSettings();
  showToast(`已切换星海主题：${btn.textContent}`);
});
function switchThemeByGesture(dir) {
  const order = ['silver', 'champagne', 'rose', 'emerald'];
  const i = order.indexOf(consoleSettings.theme);
  const next = order[(i + dir + order.length) % order.length];
  const btn = document.querySelector(`#themeGroup .pill[data-theme="${next}"]`);
  if (btn) btn.click();
}
$('shapeGroup').addEventListener('click', (e) => {
  const btn = e.target.closest('[data-shape]');
  if (btn) selectShape(btn.dataset.shape, btn.textContent);
});
$('bottomBar').addEventListener('click', (e) => {
  const btn = e.target.closest('[data-shape-quick]');
  if (btn) selectShape(btn.dataset.shapeQuick, btn.title);
});

function triggerReplay() {
  if (photoOpen) closePolaroid();
  selectShape('tree');
  app.replayIntro();
  greetingOverlay.replay();
  showToast('银河缓缓绽开，领航星盘旋点亮圣诞树 ✦');
}
$('replayBtn').addEventListener('click', triggerReplay);
$('replayDockBtn').addEventListener('click', triggerReplay);

$('santaBtn').addEventListener('click', () => {
  const launched = app.triggerSanta();
  showToast(launched
    ? '圣诞老人驾着星光雪橇飞来洒礼物啦 🎅'
    : '圣诞老人已经在路上啦，抬头看树后的夜空 🎅');
});

let autoRainOn = true;
let autoFireworkOn = true;
function syncAutoRainUi() {
  $('rainBtn').textContent = `☄ 钻石银河雨：${autoRainOn ? '开' : '关'}`;
  $('rainBtn').classList.toggle('active', autoRainOn);
}
function syncAutoFireworkUi() {
  $('fireworkBtn').textContent = `✺ 盛大五彩烟花：${autoFireworkOn ? '开' : '关'}`;
  $('fireworkBtn').classList.toggle('active', autoFireworkOn);
}
app.setAutoRain(autoRainOn);
app.setAutoFirework(autoFireworkOn);
syncAutoRainUi();
syncAutoFireworkUi();
$('rainBtn').addEventListener('click', () => {
  autoRainOn = !autoRainOn;
  app.setAutoRain(autoRainOn);
  syncAutoRainUi();
  showToast(autoRainOn ? '钻石银河雨自动播放：开 ☄' : '已关闭自动钻石银河雨');
});
$('fireworkBtn').addEventListener('click', () => {
  autoFireworkOn = !autoFireworkOn;
  app.setAutoFirework(autoFireworkOn);
  syncAutoFireworkUi();
  showToast(autoFireworkOn ? '盛大五彩烟花自动播放：开 ✺' : '已关闭自动盛大五彩烟花');
});
let photosShown = true;
function syncPhotosShownUi() {
  $('togglePhotosBtn').textContent = photosShown ? '◈ 记忆星片：开' : '◈ 记忆星片：关';
  $('togglePhotosBtn').classList.toggle('active', photosShown);
}
app.setPhotosVisible(photosShown);
syncPhotosShownUi();
$('togglePhotosBtn').addEventListener('click', () => {
  photosShown = !photosShown;
  app.setPhotosVisible(photosShown);
  syncPhotosShownUi();
  showToast(photosShown ? '记忆星片已挂上树梢' : '已收起照片，静赏星钻圣诞树');
});

function setDockOpen(open) {
  $('controlDock').classList.toggle('ui-hidden', !open);
  $('toggleUiBtn').classList.toggle('hidden-tab', open);
}
$('toggleUiBtn').addEventListener('click', () => setDockOpen(true));
$('closeDockBtn').addEventListener('click', () => setDockOpen(false));
function toggleUi() {
  const isClosed = $('controlDock').classList.contains('ui-hidden');
  setDockOpen(isClosed);
}

// 3. 无反光拍立得双面浮层：正转 360° 飞到眼前 / 反转 360° 挂回树梢 / 顺切不卡死
const photoModal = $('photoModal');
const polaroidStage = $('polaroidStage');
const polaroidCard = $('polaroidCard');
const polaroidImg = $('polaroidImg');
const polaroidBgImg = $('polaroidBgImg');
const noteInput = $('photoNoteInput');

function refreshNotePreview(id) {
  const notes = loadPhotoNotes();
  const txt = (notes[id] || '').trim();
  const hintEl = document.querySelector('.polaroid-hint');
  if (hintEl) {
    hintEl.textContent = txt ? `✎ 「${txt.slice(0, 14)}${txt.length > 14 ? '…' : ''}」` : '轻点照片翻面写手记';
  }
}

function fillPolaroidContent(idx) {
  const item = app.photos[idx];
  const displayUrl = item.previewUrl || item.url;
  polaroidCard.classList.remove('flipped');
  polaroidImg.onerror = () => {
    polaroidImg.onerror = null;
    if (item.fallbackUrl) {
      polaroidImg.src = item.fallbackUrl;
      if (polaroidBgImg && $('polaroidWindow').classList.contains('fit-contain')) polaroidBgImg.src = item.fallbackUrl;
    }
  };
  polaroidImg.decoding = 'async';
  polaroidImg.src = displayUrl;
  // 模糊底图默认 opacity:0；不要一开始就把原图再解码一份（手机内存容易爆，开照片会整页重载）
  // 只有切到「完整图」模式时才加载它
  if (polaroidBgImg) {
    if ($('polaroidWindow').classList.contains('fit-contain')) polaroidBgImg.src = displayUrl;
    else polaroidBgImg.removeAttribute('src');
  }
  $('polaroidTitle').textContent = `✦ ${item.title}`;
  $('polaroidBackTitle').textContent = `✦ ${item.title} 手记`;
  const notes = loadPhotoNotes();
  noteInput.value = notes[item.id] || '';
  $('noteSavedTip').textContent = notes[item.id] ? '已从本机读取 ✓' : '写完自动保存在本机';
  refreshNotePreview(item.id);
}

function setFlyOrigin(idx) {
  const { dx, dy } = app.getPhotoScreenOffset(idx);
  polaroidStage.style.setProperty('--fly-x', `${dx.toFixed(1)}px`);
  polaroidStage.style.setProperty('--fly-y', `${dy.toFixed(1)}px`);
}

function openPolaroid(idx) {
  if (!app.photos.length) {
    setDockOpen(true);
    showToast('树上还没有照片，点右侧「＋ 添加回忆照片」马上挂上去 ✦');
    return;
  }
  clearTimeout(photoAnimTimer);
  const nextIdx = (idx + app.photos.length) % app.photos.length;

  // 若已在看照片，丝滑 360° 旋出再旋入下一张（绝不卡死）
  if (photoOpen && !photoModal.hidden) {
    currentPhotoIdx = nextIdx;
    app.setPhotoHiddenIndex(nextIdx);
    polaroidStage.classList.remove('entering', 'leaving');
    polaroidStage.classList.add('switching');
    photoAnimTimer = setTimeout(() => {
      fillPolaroidContent(nextIdx);
      polaroidStage.classList.remove('switching');
      polaroidStage.classList.add('entering');
      setFlyOrigin(nextIdx);
      void polaroidStage.offsetWidth;
      requestAnimationFrame(() => polaroidStage.classList.remove('entering'));
    }, 240);
    return;
  }

  currentPhotoIdx = nextIdx;
  photoOpen = true;
  app.setRenderPaused?.(true);
  fillPolaroidContent(nextIdx);
  setFlyOrigin(nextIdx);
  app.setPhotoHiddenIndex(nextIdx);

  polaroidStage.classList.remove('leaving', 'switching');
  polaroidStage.classList.add('entering');
  photoModal.hidden = false;
  photoModal.classList.remove('open');
  void polaroidStage.offsetWidth;

  requestAnimationFrame(() => {
    photoModal.classList.add('open');
    polaroidStage.classList.remove('entering');
  });
}

function closePolaroid() {
  if (!photoOpen) return;
  clearTimeout(photoAnimTimer);
  photoOpen = false;
  polaroidCard.classList.remove('flipped');
  // 实时追踪此刻树上对应星片的最新屏幕位置，反方向 360° 精准挂回原位
  setFlyOrigin(currentPhotoIdx);
  polaroidStage.classList.remove('entering', 'switching');
  polaroidStage.classList.add('leaving');
  photoModal.classList.remove('open');

  photoAnimTimer = setTimeout(() => {
    photoModal.hidden = true;
    polaroidStage.classList.remove('leaving');
    app.setPhotoHiddenIndex(-1);
    app.setRenderPaused?.(false);
  }, 600);
}

function nextSequentialPhoto() {
  if (!app.photos.length) {
    setDockOpen(true);
    showToast('树上还没有照片，点右侧「＋ 添加回忆照片」就能挂满圣诞树 ✦');
    return;
  }
  const next = currentPhotoIdx < 0 ? 0 : (currentPhotoIdx + 1) % app.photos.length;
  openPolaroid(next);
}

// 手势触发时不打开控制台（否则 👌「没有照片」会突然弹开整个侧栏，看起来像页面刷新）
function gestureNextPhoto() {
  if (!app.photos.length) {
    showToast('树上还没有照片，点右侧「＋ 添加回忆照片」就能挂满圣诞树 ✦');
    return;
  }
  nextSequentialPhoto();
}

$('randomPhotoBtn').addEventListener('click', nextSequentialPhoto);
$('quickPhotoBtn').addEventListener('click', nextSequentialPhoto);
function flipToBack() {
  polaroidCard.classList.add('flipped');
  setTimeout(() => noteInput.focus(), 380);
}
function flipToFront() {
  polaroidCard.classList.remove('flipped');
  noteInput.blur();
}

$('prevPhotoBtn').addEventListener('click', () => openPolaroid(currentPhotoIdx - 1));
$('nextPhotoBtn').addEventListener('click', () => openPolaroid(currentPhotoIdx + 1));
$('flipPhotoBtn').addEventListener('click', () => {
  if (polaroidCard.classList.contains('flipped')) flipToFront();
  else flipToBack();
});
$('fitPhotoBtn').addEventListener('click', () => {
  const isContain = $('polaroidWindow').classList.toggle('fit-contain');
  $('fitPhotoBtn').textContent = isContain ? '⤢ 满框铺满' : '⤢ 完整图';
  if (polaroidBgImg) {
    if (isContain && currentPhotoIdx >= 0 && app.photos[currentPhotoIdx]) {
      const item = app.photos[currentPhotoIdx];
      polaroidBgImg.src = item.previewUrl || item.url;
    }
    else if (!isContain) polaroidBgImg.removeAttribute('src');
  }
});
$('flipBackBtn').addEventListener('click', (e) => { e.stopPropagation(); flipToFront(); });
$('polaroidWindow').addEventListener('click', flipToBack);
$('closePhotoBtn').addEventListener('click', closePolaroid);
photoModal.addEventListener('click', (e) => { if (e.target === photoModal) closePolaroid(); });

noteInput.addEventListener('input', () => {
  if (currentPhotoIdx < 0) return;
  const item = app.photos[currentPhotoIdx];
  savePhotoNote(item.id, noteInput.value);
  $('noteSavedTip').textContent = '已自动保存 ✓';
  refreshNotePreview(item.id);
});

window.addEventListener('keydown', (e) => {
  if (e.target.tagName === 'TEXTAREA' || e.target.tagName === 'INPUT') return;
  const k = e.key.toLowerCase();
  if (k === 'h') toggleUi();
  if (k === 'r') triggerReplay();
  if (e.key === 'Escape') { closePolaroid(); $('wishModal').hidden = true; }
  if (photoOpen && e.key === 'ArrowRight') openPolaroid(currentPhotoIdx + 1);
  if (photoOpen && e.key === 'ArrowLeft') openPolaroid(currentPhotoIdx - 1);
});

// 4. 放飞许愿星与碎钻烟花
const wishModal = $('wishModal');
function renderWishes() {
  const list = loadWishes();
  $('wishWall').innerHTML = list.length
    ? list.map((w) => `<div class="wish-item">★ ${w.text.replace(/</g, '&lt;')} <span style="opacity:.5">· ${w.at}</span></div>`).join('')
    : '<div class="wish-item" style="opacity:.55">还没有心愿，写下第一颗许愿星吧</div>';
}
$('wishBtn').addEventListener('click', () => { renderWishes(); wishModal.hidden = false; $('wishInput').focus(); });
$('wishCancelBtn').addEventListener('click', () => { wishModal.hidden = true; });
wishModal.addEventListener('click', (e) => { if (e.target === wishModal) wishModal.hidden = true; });
$('wishSendBtn').addEventListener('click', () => {
  const txt = $('wishInput').value.trim();
  if (!txt) { showToast('先写一句小心愿呀'); return; }
  saveWish(txt);
  $('wishInput').value = '';
  wishModal.hidden = true;
  app.launchWishStar();
  showToast('许愿星已放飞，正盘旋飞向树顶 ★');
});
// 5. 音乐律动（八音盒=music1.mp3 / 联动网易云外放实时收音 / 捕获网页内录音频 / 本地音频）
let audioCtx = null, analyser = null, audioEl = null, liveStream = null, liveSource = null;
let audioMode = 'off'; // 'off' | 'box' | 'file' | 'mic' | 'tab'

// 八音盒音乐：backgroundMusic/music1.mp3
const boxAudioEl = document.getElementById('boxAudio') || new Audio('./backgroundMusic/music1.mp3');
boxAudioEl.loop = true;
boxAudioEl.preload = 'auto';
const boxAudioSrc = (window.matchMedia && window.matchMedia('(max-width: 720px)').matches)
  ? './backgroundMusic/music1.mobile.mp3'
  : './backgroundMusic/music1.mp3';
let boxSourceNode = null;
let boxAnalyser = null;

// 仅 iOS Safari 可能忽略 <audio preload>：head 里已尽早 fetch 预热 mp3（见 index.html），
// 这里拿到 Blob 后改成 object URL，点击时从本地直接播放；桌面端/Android 不受影响
let boxAudioBlobUrl = null;
const boxAudioWarm = window.__boxAudioWarm || (/iP(hone|ad|od)/.test(navigator.userAgent || '')
  ? fetch(boxAudioSrc, { cache: 'force-cache' }).then((res) => {
      if (!res.ok) throw new Error('HTTP ' + res.status);
      return res.blob();
    }).catch(() => null)
  : null);
if (boxAudioWarm && boxAudioWarm.then) {
  boxAudioWarm.then((blob) => {
    if (!blob || boxAudioBlobUrl) return;
    boxAudioBlobUrl = URL.createObjectURL(blob);
    if (audioMode !== 'box' && boxAudioEl.paused && boxAudioEl.currentTime === 0 && boxAudioEl.readyState < 4) {
      boxAudioEl.src = boxAudioBlobUrl;
      boxAudioEl.load();
    }
  }).catch(() => {});
}

function ensureBoxAnalyser() {
  if (!boxAnalyser) {
    boxAnalyser = audioCtx.createAnalyser();
    boxAnalyser.fftSize = 256;
    boxAnalyser.smoothingTimeConstant = 0.72;
    boxAnalyser.connect(audioCtx.destination);
  }
  if (!boxSourceNode) {
    boxSourceNode = audioCtx.createMediaElementSource(boxAudioEl);
    boxSourceNode.connect(boxAnalyser);
  }
  analyser = boxAnalyser;
}

// 手机端音频延迟优化：首次触屏/点击就提前创建 AudioContext 并接好分析器，点击开始后直接 play
function primeBoxAudio() {
  try {
    if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
    if (audioCtx.state === 'suspended') audioCtx.resume();
    ensureBoxAnalyser();
  } catch {}
}
window.addEventListener('pointerdown', primeBoxAudio, { once: true, capture: true, passive: true });
boxAudioEl.load();

async function ensureAudioCtx() {
  if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
  if (audioCtx.state === 'suspended') await audioCtx.resume();
}

function stopAllAudio() {
  boxAudioEl.pause();
  if (audioEl) audioEl.pause();
  if (liveSource) { try { liveSource.disconnect(); } catch {} liveSource = null; }
  if (liveStream) { liveStream.getTracks().forEach((t) => t.stop()); liveStream = null; }
  audioMode = 'off';
  $('musicBtn').textContent = '♪ 八音盒律动：关';
  $('musicBtn').classList.remove('active');
  $('liveListenBtn').textContent = '🎙 联动网易云/外放：关';
  $('liveListenBtn').classList.remove('active');
  $('tabAudioBtn').textContent = '🖥 捕获网页音频（耳机）';
  $('tabAudioBtn').classList.remove('active');
}

let boxStarting = false;
async function startBoxMusic(showHint = true) {
  if (audioMode === 'box' || boxStarting) return true;
  boxStarting = true;
  if (!audioCtx) audioCtx = new (window.AudioContext || window.webkitAudioContext)();
  const resumePromise = audioCtx.state === 'suspended' ? audioCtx.resume() : Promise.resolve();
  stopAllAudio();
  try {
    ensureBoxAnalyser();
    await Promise.all([resumePromise, boxAudioEl.play()]);
  } catch {
    boxStarting = false;
    stopAllAudio();
    showToast('music1.mp3 播放失败，请检查 backgroundMusic 文件夹');
    return false;
  }
  boxStarting = false;
  audioMode = 'box';
  $('musicBtn').textContent = '♪ 八音盒律动：开';
  $('musicBtn').classList.add('active');
  if (showHint) showToast('八音盒已开启，正在播放 music1.mp3 ♪');
  return true;
}

$('musicBtn').addEventListener('click', async () => {
  if (audioMode === 'box' || audioMode === 'file') { stopAllAudio(); return; }
  if (audioEl) {
    await ensureAudioCtx();
    stopAllAudio();
    audioMode = 'file';
    await audioEl.play();
    $('musicBtn').textContent = '♪ 本地音乐律动：开';
    $('musicBtn').classList.add('active');
    showToast('外围银河海浪正随本地音乐律动 ♪');
  } else {
    await startBoxMusic();
  }
});

// 联动网易云 / QQ音乐等任意正在外放的播放器（高保真关闭降噪收音）
$('liveListenBtn').addEventListener('click', async () => {
  if (audioMode === 'mic') { stopAllAudio(); showToast('已关闭外放听歌律动'); return; }
  try {
    await ensureAudioCtx();
    const stream = await navigator.mediaDevices.getUserMedia({
      audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false },
    });
    stopAllAudio();
    liveStream = stream;
    liveSource = audioCtx.createMediaStreamSource(stream);
    analyser = audioCtx.createAnalyser();
    analyser.fftSize = 256;
    analyser.smoothingTimeConstant = 0.72;
    liveSource.connect(analyser);
    audioMode = 'mic';
    $('liveListenBtn').textContent = '🎙 联动网易云/外放：开';
    $('liveListenBtn').classList.add('active');
    showToast('正在听你电脑外放的歌，放网易云就能一起律动 🎙');
  } catch {
    showToast('未获麦克风授权，请在浏览器弹窗点允许');
  }
});

// 戴耳机听网页版网易云/歌厅音乐时：纯数字捕获浏览器标签页音频
$('tabAudioBtn').addEventListener('click', async () => {
  if (audioMode === 'tab') { stopAllAudio(); showToast('已停止捕获网页音频'); return; }
  try {
    await ensureAudioCtx();
    const stream = await navigator.mediaDevices.getDisplayMedia({ video: true, audio: true });
    stream.getVideoTracks().forEach((t) => t.stop());
    if (!stream.getAudioTracks().length) {
      showToast('请在弹窗里勾选「共享音频」，或改用外放联动 🎙');
      return;
    }
    stopAllAudio();
    liveStream = stream;
    liveSource = audioCtx.createMediaStreamSource(stream);
    analyser = audioCtx.createAnalyser();
    analyser.fftSize = 256;
    analyser.smoothingTimeConstant = 0.72;
    liveSource.connect(analyser);
    audioMode = 'tab';
    $('tabAudioBtn').textContent = '🖥 网页音频捕获：开';
    $('tabAudioBtn').classList.add('active');
    stream.getAudioTracks()[0].addEventListener('ended', stopAllAudio);
    showToast('已直连音乐标签页，戴耳机也能精准律动 🖥');
  } catch {
    showToast('已取消捕获，外放听网易云可直接点上方 🎙 按钮');
  }
});

$('musicFileInput').addEventListener('change', async (e) => {
  const file = e.target.files?.[0];
  if (!file) return;
  await ensureAudioCtx();
  stopAllAudio();
  if (audioEl) { audioEl.pause(); URL.revokeObjectURL(audioEl.src); }
  audioEl = new Audio(URL.createObjectURL(file));
  audioEl.loop = true;
  const src = audioCtx.createMediaElementSource(audioEl);
  analyser = audioCtx.createAnalyser();
  analyser.fftSize = 256;
  analyser.smoothingTimeConstant = 0.72;
  src.connect(analyser); analyser.connect(audioCtx.destination);
  await audioEl.play();
  audioMode = 'file';
  $('musicBtn').textContent = '♪ 本地音乐律动：开';
  $('musicBtn').classList.add('active');
  showToast(`已载入：${file.name} ♪`);
});

const freqData = new Uint8Array(128);
(function tickBeat() {
  requestAnimationFrame(tickBeat);
  let tBass = 0, tMid = 0, tTreble = 0;
  if ((audioMode === 'file' || audioMode === 'mic' || audioMode === 'tab' || audioMode === 'box') && analyser) {
    analyser.getByteFrequencyData(freqData);
    let bSum = 0, mSum = 0, hSum = 0;
    for (let i = 0; i < 7; i++) bSum += freqData[i];
    for (let i = 7; i < 28; i++) mSum += freqData[i];
    for (let i = 28; i < 68; i++) hSum += freqData[i];
    const gainBoost = audioMode === 'mic' ? 1.55 : 1.0;
    tBass = Math.min(1.25, Math.pow((bSum / (7 * 255)) * gainBoost, 1.1) * 1.7);
    tMid = Math.min(1.15, (mSum / (21 * 255)) * 1.6 * gainBoost);
    tTreble = Math.min(1.15, (hSum / (40 * 255)) * 1.8 * gainBoost);
  }
  app.ctrl.bass += (tBass - app.ctrl.bass) * 0.22;
  app.ctrl.mid += (tMid - app.ctrl.mid) * 0.2;
  app.ctrl.treble += (tTreble - app.ctrl.treble) * 0.24;
  app.ctrl.beat = Math.min(1.1, app.ctrl.bass * 0.65 + app.ctrl.treble * 0.35);
})();

// 6. 接入防误触精准手势控制器
const gestureGuide = $('gestureGuide');
const gestureGuideToggle = $('gestureGuideToggle');
function setGestureGuideOpen(open) {
  gestureGuide.hidden = !open;
  gestureGuideToggle.setAttribute('aria-expanded', String(open));
  gestureGuideToggle.textContent = open ? '▴' : '▾';
  gestureGuideToggle.title = open ? '收起手势说明' : '展开手势说明';
  gestureGuideToggle.setAttribute('aria-label', gestureGuideToggle.title);
}
gestureGuideToggle.addEventListener('click', () => setGestureGuideOpen(gestureGuide.hidden));
setGestureGuideOpen(false);

const gestureController = createGestureController({
  video: $('webcam'),
  camBox: $('camBox'),
  gestureBtn: $('gestureBtn'),
  gestureTag: $('gestureTag'),
  onToast: showToast,
  onGestureOn: () => { setDockOpen(false); setGestureGuideOpen(false); },
  handlers: {
    isPhotoOpen: () => photoOpen,
    isTypingPaused: () => polaroidCard.classList.contains('flipped') || !wishModal.hidden,
    onPalmMove: (dxPx, dyPx) => {
      // 与触屏拖动 pointermove 完全同一套：dx 控左右旋转，dy 控上下俯仰
      app.ctrl.targetRotY += dxPx * 0.0065;
      app.ctrl.targetRotX = Math.max(-0.42, Math.min(0.55, app.ctrl.targetRotX + dyPx * 0.0045));
    },
    onPinchPhoto: gestureNextPhoto,
    onClosePhoto: closePolaroid,
    onGatherTree: () => selectShape('tree', '星钻圣诞树'),
    onScatterNebula: () => selectShape('nebula', '散落星云'),
    onRing: () => selectShape('ring', '璀璨星环'),
    onGalaxy: () => selectShape('galaxy', '银河旋涡'),
    onAuroraRise: () => { app.triggerAuroraRise(); showToast('极光星潮自地升空 ✦'); },
    onWishStar: () => { app.launchWishStar(); showToast('许愿星划过夜空 ✦'); },
    onThemeSwitch: switchThemeByGesture,
  },
});
