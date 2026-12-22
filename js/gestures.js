// 星钻圣诞树 · 防误触精准手势识别引擎（手掌尺寸归一化 + 握拳/捏合彻底互斥 + 防抖稳定帧 + 星环/银河/极光/许愿星）
import { FilesetResolver, HandLandmarker } from '@mediapipe/tasks-vision';

export function createGestureController({ video, camBox, gestureBtn, gestureTag, onToast, onGestureOn, handlers }) {
  let handLandmarker = null;
  let handLandmarkerPromise = null;
  let running = false;
  let loading = false;
  let warmStarted = false;

  // 开场后由 interact.js 在后台预热：整个模型提前创建好，用户点「手势控制」时直接复用。
  function warmGestureAssets() {
    if (warmStarted) return;
    warmStarted = true;
    ensureHandLandmarker().catch(() => {});
  }

  // 单例加载：预热和用户点击共用同一个 Promise，不会重复下载/重复初始化。
  async function ensureHandLandmarker() {
    if (handLandmarker) return handLandmarker;
    if (handLandmarkerPromise) return handLandmarkerPromise;
    handLandmarkerPromise = (async () => {
      const vision = await FilesetResolver.forVisionTasks('./vendor/mediapipe/wasm');
      const opts = { runningMode: 'VIDEO', numHands: 1 };
      const createWithTimeout = (delegate) => Promise.race([
        HandLandmarker.createFromOptions(vision, {
          baseOptions: { modelAssetPath: './vendor/mediapipe/hand_landmarker.task', delegate },
          ...opts,
        }),
        new Promise((_, reject) => setTimeout(() => reject(new Error('模型加载超时')), 60000)),
      ]);
      const mobileUA = /Android|iPhone|iPad|iPod|Mobi/i.test(navigator.userAgent || '');
      if (!mobileUA) {
        try {
          handLandmarker = await createWithTimeout('GPU');
        } catch {
          // 桌面浏览器 GPU 失败时降级 CPU
        }
      }
      if (!handLandmarker) {
        // 手机浏览器 GPU delegate 容易卡住/失败：直接用 CPU，稳定优先
        handLandmarker = await createWithTimeout('CPU');
      }
      return handLandmarker;
    })().catch((err) => {
      handLandmarkerPromise = null;
      throw err;
    });
    return handLandmarkerPromise;
  }

  // 防抖与边沿触发状态
  let lastRawPose = 'NONE';
  let stableFrames = 0;
  let lastActionAt = 0;
  let wasPaused = false;
  let pinchArmed = true;     // 必须先松开再捏紧，才会切下一张，永不卡死也不狂刷
  let lastPalmX = null, lastPalmY = null;  // 上一帧掌心位置 → 与触屏拖动同款：用像素位移控制旋转
  let themeAnchorX = null, lastThemeSwitchAt = 0;  // 🤟 爱你手势：左右移动切换主题的基准位置/冷却

  const dist2 = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
  const SHAPE_POSES = new Set(['FIST', 'OPEN', 'PEACE', 'POINT']); // 四类粒子形态手势（树/星云/星环/银河）

  function classifyHand(lm) {
    const wrist = lm[0];
    const palm = Math.max(0.05, dist2(wrist, lm[9]));

    const isExt = (tip, pip) => dist2(lm[tip], wrist) > dist2(lm[pip], wrist) * 1.16;
    const isCurl = (tip, pip) => dist2(lm[tip], wrist) < dist2(lm[pip], wrist) * 1.07;

    const idxExt = isExt(8, 6), idxCurl = isCurl(8, 6);
    const midExt = isExt(12, 10), midCurl = isCurl(12, 10);
    const ringExt = isExt(16, 14), ringCurl = isCurl(16, 14);
    const pinkyExt = isExt(20, 18), pinkyCurl = isCurl(20, 18);
    const pinchRatio = dist2(lm[4], lm[8]) / palm;
    const allFingersCurl = idxCurl && midCurl && ringCurl && pinkyCurl;
    // 点赞必须拇指真的伸直：指尖离腕更远、且离小指根更远；否则握拳时拇指搭在拳头上也会被误判成点赞
    const thumbStretched = dist2(lm[4], wrist) > dist2(lm[3], wrist) * 1.15
      && dist2(lm[4], lm[17]) > dist2(lm[2], lm[17]) * 1.12;
    const thumbUp = allFingersCurl && thumbStretched && lm[4].y < lm[2].y - 0.04;

    // 1. 最高优先级：点赞（四指卷曲 + 拇指竖起来）→ 极光星潮升空
    if (thumbUp) {
      return { pose: 'THUMB_UP', pinchRatio };
    }
    // 握拳（四指全部卷曲）——彻底禁止被误判成捏合！
    if (allFingersCurl) {
      return { pose: 'FIST', pinchRatio };
    }
    // 2. 单根食指（仅食指伸直）→ 许愿星
    if (idxExt && midCurl && ringCurl && pinkyCurl) {
      return { pose: 'POINT', pinchRatio };
    }
    // 3. 标准 OK 捏合（拇指食指捏紧，且中指或无名指至少两根自然伸展，与握拳 100% 物理隔离）
    if (pinchRatio < 0.30 && midExt && (ringExt || pinkyExt)) {
      return { pose: 'PINCH', pinchRatio };
    }
    // 4. 比耶（食指中指伸直，其余卷曲）→ 璀璨星环
    if (idxExt && midExt && ringCurl && pinkyCurl && pinchRatio > 0.42) {
      return { pose: 'PEACE', pinchRatio };
    }
    // 6. 五指舒展张开
    if (idxExt && midExt && ringExt && pinkyExt && pinchRatio > 0.45) {
      return { pose: 'OPEN', pinchRatio };
    }
    // 7. 🤟 爱你手势（食指 + 小指伸出，中指无名指收起）→ 左右移动切换主题
    if (idxExt && pinkyExt && midCurl && ringCurl) {
      return { pose: 'LOVE', pinchRatio };
    }
    // 8. 六手势（小指伸出，其余三指收起，常带拇指伸出）→ 许愿星升空
    if (pinkyExt && idxCurl && midCurl && ringCurl) {
      return { pose: 'GALAXY', pinchRatio };
    }
    return { pose: 'NEUTRAL', pinchRatio };
  }

  function detectLoop() {
    if (!running) return;
    if (video.readyState >= 2 && handLandmarker) {
      const now = performance.now();

      // 正在写手记/写心愿或焦点在输入框时：手势自动静默守护，彻底不打扰敲键盘！
      const paused = handlers.isTypingPaused?.() ||
        document.activeElement?.tagName === 'TEXTAREA' ||
        document.activeElement?.tagName === 'INPUT';
      if (paused) {
        if (!wasPaused) {
          wasPaused = true;
          lastRawPose = 'NONE';
          stableFrames = 0;
          lastPalmX = null; lastPalmY = null;
          themeAnchorX = null;
          gestureTag.textContent = '✎ 写字中，手势已自动暂停';
        }
        requestAnimationFrame(detectLoop);
        return;
      } else if (wasPaused) {
        wasPaused = false;
        lastActionAt = now + 450; // 翻回照片后留 1.2 秒舒缓缓冲，不误触
        pinchArmed = false;
        gestureTag.textContent = '✊聚树 · 🖐散云 · ✌️星环 · ☝️银河 · 🤙许愿 · 👍极光';
      }

      const res = handLandmarker.detectForVideo(video, now);

      if (res.landmarks?.length) {
        const lm = res.landmarks[0];
        const { pose, pinchRatio } = classifyHand(lm);

        // 松开捏合手指后重新解锁下一次捏合切图
        if (pose !== 'PINCH' && pinchRatio > 0.44) {
          pinchArmed = true;
        }

        // 稳定帧防抖计数（连续稳定 5 帧 ≈ 150ms 才确认手势）
        if (pose === lastRawPose) stableFrames++;
        else { lastRawPose = pose; stableFrames = 1; }

        // 手势上下左右移动 → 和手指触碰屏幕拖动同款：仅粒子形态相关手势（握拳/张手/比耶/单指）可转动星海
        if (SHAPE_POSES.has(pose) && !handlers.isPhotoOpen()) {
          const px = 1.0 - lm[9].x;
          const py = lm[9].y;
          if (lastPalmX === null) {
            lastPalmX = px;
            lastPalmY = py;
          } else {
            const dxPx = (px - lastPalmX) * window.innerWidth;
            const dyPx = (py - lastPalmY) * window.innerHeight;
            if (Math.abs(dxPx) + Math.abs(dyPx) > 1.5) {
              handlers.onPalmMove(dxPx, dyPx);
              lastPalmX = px;
              lastPalmY = py;
            }
          }
        } else {
          lastPalmX = null;
          lastPalmY = null;
        }

        // 🤟 爱你手势：保持手势，左右移动切换主题（左=上一个，右=下一个）
        if (pose === 'LOVE' && !handlers.isPhotoOpen()) {
          const hx = 1.0 - lm[9].x;
          if (themeAnchorX === null) {
            themeAnchorX = hx;
            lastThemeSwitchAt = now;
            gestureTag.textContent = '🤟 爱你手势：左右移动切换主题';
          } else if (now - lastThemeSwitchAt > 500) {
            const hdx = hx - themeAnchorX;
            if (Math.abs(hdx) > 0.12) {
              const dir = hdx > 0 ? 1 : -1;
              lastThemeSwitchAt = now;
              themeAnchorX = hx;
              gestureTag.textContent = dir > 0 ? '🤟 右移：切换下一个主题' : '🤟 左移：切换上一个主题';
              handlers.onThemeSwitch(dir);
            }
          }
        } else {
          themeAnchorX = null;
        }

        // 必须稳定捏住 12 帧（约 0.4s）才算 OK，避免抬手时瞬间误判成捏合又去开照片
        if (stableFrames >= 12 && pose === 'PINCH' && pinchArmed && now - lastActionAt > 750) {
          pinchArmed = false;
          lastActionAt = now;
          gestureTag.textContent = handlers.isPhotoOpen() ? '👌 捏合：旋飞切换下一张回忆' : '👌 捏合：回忆照片 360° 飞来';
          handlers.onPinchPhoto();
        } else if (stableFrames >= (handlers.isPhotoOpen() && pose === 'FIST' ? 8 : 5) && now - lastActionAt > 1100) {
          if (pose === 'FIST') {
            lastActionAt = now;
            if (handlers.isPhotoOpen()) {
              gestureTag.textContent = '✊ 握拳：照片反旋 360° 挂回树梢';
              handlers.onClosePhoto();
            } else {
              gestureTag.textContent = '✊ 握拳：聚拢星钻圣诞树';
              handlers.onGatherTree();
            }
          } else if (pose === 'OPEN' && !handlers.isPhotoOpen()) {
            lastActionAt = now;
            gestureTag.textContent = '🖐 张手：散开梦幻星云';
            handlers.onScatterNebula();
          } else if (pose === 'PEACE') {
            lastActionAt = now;
            gestureTag.textContent = '✌️ 比耶：璀璨星环';
            handlers.onRing();
          } else if (pose === 'GALAXY' && !handlers.isPhotoOpen()) {
            lastActionAt = now;
            gestureTag.textContent = '🤙 六手势：许愿星升空！';
            handlers.onWishStar();
          } else if (pose === 'THUMB_UP') {
            lastActionAt = now;
            gestureTag.textContent = '👍 点赞：极光星潮升空！';
            handlers.onAuroraRise();
          } else if (pose === 'POINT' && !handlers.isPhotoOpen()) {
            lastActionAt = now;
            gestureTag.textContent = '☝️ 单指：银河旋涡';
            handlers.onGalaxy();
          }
        }
      } else {
        lastRawPose = 'NONE';
        stableFrames = 0;
        pinchArmed = true;
        lastPalmX = null; lastPalmY = null;
        themeAnchorX = null;
      }
    }
    requestAnimationFrame(detectLoop);
  }

  async function toggle() {
    if (loading) return;
    if (running) {
      running = false;
      gestureBtn.textContent = '✋ 手势控制：关';
      gestureBtn.classList.remove('active');
      camBox.hidden = true;
      video.srcObject?.getTracks().forEach((t) => t.stop());
      return;
    }
    if (!navigator.mediaDevices?.getUserMedia) {
      onToast('当前浏览器不支持摄像头，请用 Safari / Chrome 打开');
      return;
    }

    // 手机浏览器要求 getUserMedia 紧跟用户点击调用（不能先 await 大模型加载），否则会静默失败
    loading = true;
    gestureBtn.textContent = '✋ 打开摄像头…';
    try { onGestureOn?.(); } catch {}
    let stream = null;
    try {
      stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: 'user', width: { ideal: 480 }, height: { ideal: 360 } },
        audio: false,
      });
      video.srcObject = stream;
      camBox.hidden = false;
      try { await video.play(); } catch {}
    } catch {
      loading = false;
      gestureBtn.textContent = '✋ 手势控制：关';
      gestureBtn.classList.remove('active');
      onToast('摄像头未授权，请在浏览器弹窗点允许（需 HTTPS 打开）');
      return;
    }

    gestureBtn.textContent = '✋ 加载离线模型…';
    gestureTag.textContent = '⏳ 正在加载离线模型（首次约 10MB，请稍候）…';
    try {
      await ensureHandLandmarker();
      running = true;
      loading = false;
      pinchArmed = true;
      lastPalmX = null; lastPalmY = null;
      themeAnchorX = null;
      gestureBtn.textContent = '✋ 手势控制：开';
      gestureBtn.classList.add('active');
      gestureTag.textContent = '把手掌对准摄像头，试试上面的动作 ✋';
      onToast('手势识别已开启，把手掌对准摄像头试试 ✋');
      detectLoop();
    } catch (err) {
      loading = false;
      running = false;
      stream.getTracks().forEach((t) => t.stop());
      video.srcObject = null;
      camBox.hidden = true;
      gestureBtn.textContent = '✋ 手势控制：关';
      gestureBtn.classList.remove('active');
      gestureTag.textContent = '手势准备中…';
      onToast('手势模型加载失败：' + (err && err.message ? err.message : '请检查网络后用 Chrome / Safari 打开'));
    }
  }

  // 👌 打开照片前先释放相机 + HandLandmarker 内存（手机 Safari 同时跑 3D + 模型 + 大图时容易重载）。
  // 看完照片后再点一次「手势控制」即可重新开启。
  function suspendForPhoto() {
    if (!running) return;
    running = false;
    loading = false;
    try { video.srcObject?.getTracks().forEach((t) => t.stop()); } catch {}
    video.srcObject = null;
    camBox.hidden = true;
    gestureBtn.textContent = '✋ 手势控制：关';
    gestureBtn.classList.remove('active');
    try { handLandmarker?.close?.(); } catch {}
    handLandmarker = null;
    handLandmarkerPromise = null;
    warmStarted = false;
    themeAnchorX = null;
    lastPalmX = null; lastPalmY = null;
  }

  gestureBtn.addEventListener('click', toggle);
  return { toggle, warmGestureAssets, suspendForPhoto };
}
