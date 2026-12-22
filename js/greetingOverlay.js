// 星钻圣诞树 · 左侧代码块 + 右侧祝福文字
// 右侧文字由系统托盘右键「✎ 配置右侧文字…」写入 greeting.json，页面会自动读取并更新

export const DEFAULT_GREETING = {
  showCode: true,
  showText: true,
  title: 'Merry Christmas',
  to: 'TO: 亲爱的你',
  message: '圣诞快乐！\n但愿这个冬天，爱与好运同在，\n在无法预料的未来里，\n我们平安就好。\n祝眉目舒展，顺问冬安。',
};

// starlight.js —— 按参考页的代码时间轴写法，把当前星钻圣诞树的真实开场阶段逐行写出来：
// GalaxySea 绽放 0–3.8s → GuideStar 盘旋 1.6–9.4s → DiamondPolaris 9.4s 点亮
// 节奏沿用参考页 NOEL_SCRIPT 的同一组时间点，按本页 11 秒开场做 15.10 / 11 等比例换算。
const CODE_SPEED = 15.10 / 11;
const CODE_SCRIPT = [
  { line: 1, text: '// Starlight Eve', start: 0.20, end: 0.95 },
  { line: 2, text: 'await new GalaxySea(38000).bloom(3.8);', start: 1.00, end: 1.75 },
  { line: 3, text: '', start: 1.75, end: 1.80 },
  { line: 4, text: 'const star = new GuideStar();', start: 1.85, end: 2.75 },
  { line: 5, text: 'await star.spiral(7.8);', start: 3.15, end: 4.10 },
  { line: 6, text: 'const dust = star.scatter(36000);', start: 5.35, end: 6.35 },
  { line: 7, text: 'await dust.gather();', start: 7.35, end: 8.20 },
  { line: 8, text: '', start: 8.20, end: 8.25 },
  { line: 9, text: 'tree.formFrom(dust);', start: 8.95, end: 9.85 },
  { line: 10, text: '', start: 9.85, end: 9.90 },
  { line: 11, text: 'await dust.trace(ribbon);', start: 11.35, end: 12.25 },
  { line: 12, text: 'tree.tip = diamondPolaris();', start: 12.95, end: 13.75 },
  { line: 13, text: 'write("Merry Christmas");', start: 14.25, end: 15.10 },
].map((item) => ({
  ...item,
  start: item.start / CODE_SPEED,
  end: item.end / CODE_SPEED,
}));

// 与参考页一致：等 starlight.js 敲到末尾（参考页 14.3s，同比例换算）后，标题 → 称呼 → 正文逐句浮现
// 逐句间隔用参考页原文件的 0.58s，不跟着代码一起压缩（原文：const step = Math.floor((t - revealStart) / 0.58)）
const REVEAL_START = 14.3 / CODE_SPEED;
const REVEAL_GAP = 0.58;
const CONFIG_POLL_MS = 1500;

function escapeHtml(s) {
  return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
}

function highlightCode(src) {
  if (!src) return '';
  if (src.trimStart().startsWith('//')) {
    return `<span class="tok-comment">${escapeHtml(src)}</span>`;
  }
  const tokenRe = /"[^"]*"|\b(?:const|new|await)\b|\b(?:GalaxySea|GuideStar|bloom|spiral|scatter|gather|formFrom|trace|diamondPolaris|write)\b|\b\d+(?:\.\d+)?\b/g;
  let out = '';
  let last = 0;
  let m;
  while ((m = tokenRe.exec(src)) !== null) {
    out += escapeHtml(src.slice(last, m.index));
    const tok = m[0];
    let cls = 'tok-fn';
    if (tok.charAt(0) === '"') cls = 'tok-str';
    else if (tok === 'const' || tok === 'new' || tok === 'await') cls = 'tok-kw';
    else if (/^\d/.test(tok)) cls = 'tok-num';
    out += `<span class="${cls}">${escapeHtml(tok)}</span>`;
    last = m.index + tok.length;
  }
  out += escapeHtml(src.slice(last));
  return out;
}

function normalizeConfig(raw) {
  const src = raw && typeof raw === 'object' ? raw : {};
  const bool = (v, d) => (typeof v === 'boolean' ? v : d);
  let message = DEFAULT_GREETING.message;
  if (typeof src.message === 'string') message = src.message;
  else if (Array.isArray(src.message)) message = src.message.join('\n');
  return {
    showCode: bool(src.showCode, DEFAULT_GREETING.showCode),
    showText: bool(src.showText, DEFAULT_GREETING.showText),
    title: typeof src.title === 'string' ? src.title.trim().slice(0, 40) : DEFAULT_GREETING.title,
    to: typeof src.to === 'string' ? src.to.trim().slice(0, 36) : DEFAULT_GREETING.to,
    message: String(message).slice(0, 320),
  };
}

// 专属链接：?name=小明 会显示成「TO：小明」；?to=... 可整行覆盖称呼；
// 也支持 ?title= / ?message= / ?showText= / ?showCode=（都放在 ? 或 # 后均可）。
function readUrlParams() {
  const merged = {};
  try {
    const search = new URLSearchParams(window.location.search);
    search.forEach((v, k) => { merged[k] = v; });
    const hash = window.location.hash ? window.location.hash.replace(/^#\/?/, '') : '';
    if (hash) {
      new URLSearchParams(hash).forEach((v, k) => { if (merged[k] === undefined) merged[k] = v; });
    }
  } catch (_) {}
  return merged;
}

function decodeUrlSafeBase64(s) {
  try {
    let b64 = String(s).replace(/-/g, '+').replace(/_/g, '/').replace(/\s+/g, '');
    while (b64.length % 4) b64 += '=';
    const bin = atob(b64);
    const bytes = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
    return new TextDecoder('utf-8').decode(bytes);
  } catch (_) {
    return '';
  }
}

function withUrlOverrides(raw, linkOverride) {
  const src = raw && typeof raw === 'object' ? raw : {};
  const next = { ...src };
  if (linkOverride && typeof linkOverride === 'object') {
    if (typeof linkOverride.name === 'string' && linkOverride.name.trim()) next.to = ('TO：' + linkOverride.name.trim()).slice(0, 36);
    if (typeof linkOverride.to === 'string' && linkOverride.to.trim()) next.to = linkOverride.to.trim().slice(0, 36);
    if (typeof linkOverride.title === 'string' && linkOverride.title.trim()) next.title = linkOverride.title.trim().slice(0, 40);
    if (typeof linkOverride.message === 'string' && linkOverride.message.trim()) next.message = linkOverride.message.replace(/\\n/g, '\n').slice(0, 320);
    if (typeof linkOverride.showText === 'boolean') next.showText = linkOverride.showText;
    if (typeof linkOverride.showCode === 'boolean') next.showCode = linkOverride.showCode;
  } else if (typeof linkOverride === 'string' && linkOverride.trim()) {
    next.to = ('TO：' + linkOverride.trim()).slice(0, 36);
  }
  const p = readUrlParams();
  const encodedName = typeof p.n === 'string' ? decodeUrlSafeBase64(p.n).trim() : '';
  const name = typeof p.name === 'string' ? p.name.trim() : encodedName;
  if (name) next.to = ('TO：' + name).slice(0, 36);
  if (typeof p.to === 'string' && p.to.trim()) next.to = p.to.trim().slice(0, 36);
  if (typeof p.title === 'string' && p.title.trim()) next.title = p.title.trim().slice(0, 40);
  if (typeof p.message === 'string' && p.message.trim()) next.message = p.message.replace(/\\n/g, '\n').slice(0, 320);
  if (p.showText === '0' || p.showText === 'false') next.showText = false;
  if (p.showText === '1' || p.showText === 'true') next.showText = true;
  if (p.showCode === '0' || p.showCode === 'false') next.showCode = false;
  if (p.showCode === '1' || p.showCode === 'true') next.showCode = true;
  return next;
}

export function createGreetingOverlay(getIntroTime) {
  const codeLayer = document.getElementById('codeLayer');
  const codeLines = document.getElementById('codeLines');
  const greetingLayer = document.getElementById('greetingLayer');
  const greetingTitle = document.getElementById('greetingTitle');
  const greetingTo = document.getElementById('greetingTo');
  const greetingMessage = document.getElementById('greetingMessage');

  let config = { ...DEFAULT_GREETING };
  let configKey = '';
  let startAt = performance.now();
  let lastCodeKey = null;
  let lastRevealStep = -2;
  let pulling = false;
  let linkOverride = null;

  function setRevealStep(step) {
    greetingTitle.classList.toggle('revealed', step >= 0);
    greetingTo.classList.toggle('revealed', step >= 1);
    const lines = greetingMessage.children;
    for (let i = 0; i < lines.length; i++) {
      lines[i].classList.toggle('revealed', step >= i + 2);
    }
  }

  function updateReveal(t) {
    const step = t < REVEAL_START ? -1 : Math.floor((t - REVEAL_START) / REVEAL_GAP);
    if (step === lastRevealStep) return;
    lastRevealStep = step;
    setRevealStep(step);
  }

  function renderCode(t) {
    const rows = [];
    let activeLine = -1;
    for (let i = 0; i < CODE_SCRIPT.length; i++) {
      const item = CODE_SCRIPT[i];
      if (t < item.start) break;
      const prog = Math.max(0, Math.min(1, (t - item.start) / (item.end - item.start)));
      const count = Math.floor(prog * item.text.length);
      activeLine = item.line;
      rows.push({ line: item.line, text: item.text.slice(0, count) });
    }
    const key = `${rows.map((r) => `${r.line}:${r.text.length}`).join('|')}@${activeLine}`;
    if (key === lastCodeKey) return;
    lastCodeKey = key;
    codeLines.innerHTML = rows.map((r) => {
      const isActive = r.line === activeLine;
      const caret = isActive ? '<span class="code-caret"></span>' : '';
      return `<div class="code-row${isActive ? ' active-line' : ''}">` +
        `<span class="line-num">${r.line}</span>` +
        `<span class="line-text">${highlightCode(r.text)}${caret}</span>` +
        '</div>';
    }).join('');
  }

  function applyConfig(raw) {
    const next = normalizeConfig(withUrlOverrides(raw, linkOverride));
    const key = JSON.stringify(next);
    if (key === configKey) return;
    configKey = key;
    config = next;

    greetingTitle.textContent = config.title;
    greetingTitle.hidden = !config.title;
    greetingTo.textContent = config.to;
    greetingTo.hidden = !config.to;

    const lines = config.message.split(/\r?\n/).map((s) => s.trim()).filter(Boolean);
    greetingMessage.innerHTML = '';
    lines.forEach((text) => {
      const div = document.createElement('div');
      div.className = 'msg-line';
      div.textContent = text;
      greetingMessage.appendChild(div);
    });

    codeLayer.classList.toggle('hidden-by-user', !config.showCode);
    greetingLayer.classList.toggle('hidden-by-user', !config.showText);
    setRevealStep(lastRevealStep);
  }

  async function pullConfig() {
    if (pulling) return;
    pulling = true;
    try {
      await pullLinkOverride();
      const res = await fetch(`./greeting.json?ts=${Date.now()}`, { cache: 'no-store' });
      if (res.ok) applyConfig(await res.json());
    } catch (_) {
      // 直接双击 index.html（file://）或用旧服务打开时，使用内置默认文字
    } finally {
      pulling = false;
    }
  }

  // 随机短码映射：?k=xxxx → 读取 ./greeting-links.json 里的 { "xxxx": "小明" }
  async function pullLinkOverride() {
    const p = readUrlParams();
    const code = typeof p.k === 'string' ? p.k.trim() : '';
    if (!code) { linkOverride = null; return; }
    try {
      const res = await fetch(`./greeting-links.json?ts=${Date.now()}`, { cache: 'no-store' });
      if (!res.ok) return;
      const map = await res.json();
      linkOverride = map && typeof map === 'object' && Object.prototype.hasOwnProperty.call(map, code) ? map[code] : null;
    } catch (_) {}
  }

  function frame(now) {
    // 直接用场景的 introTime：代码/文字与星海、领航星、北极星共享同一根时钟
    const t = typeof getIntroTime === 'function' ? getIntroTime() : (now - startAt) / 1000;
    renderCode(t);
    updateReveal(t);
    requestAnimationFrame(frame);
  }

  applyConfig(DEFAULT_GREETING);
  requestAnimationFrame(frame);
  pullConfig();
  setInterval(pullConfig, CONFIG_POLL_MS);
  window.addEventListener('focus', pullConfig);
  document.addEventListener('visibilitychange', () => { if (!document.hidden) pullConfig(); });

  return {
    replay() {
      if (typeof getIntroTime !== 'function') startAt = performance.now();
      lastCodeKey = null;
      lastRevealStep = -2;
      codeLines.innerHTML = '';
      setRevealStep(-1);
    },
  };
}
