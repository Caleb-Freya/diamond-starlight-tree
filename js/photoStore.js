// 星钻圣诞树 · 通用开源相册引擎（自动读取 photos/manifest.json + 浏览器 IndexedDB 持久化用户上传照片）

const DB_NAME = 'xinzuan_tree_photos_v1';
const STORE_NAME = 'uploads';

function openDB() {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open(DB_NAME, 1);
    req.onupgradeneeded = () => {
      if (!req.result.objectStoreNames.contains(STORE_NAME)) {
        req.result.createObjectStore(STORE_NAME, { keyPath: 'id' });
      }
    };
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error);
  });
}

// 把上传原图压成 1280px JPEG 缩略图。逐张 await，绝不做 Promise.all 并发解码。
async function makeUploadThumb(blob) {
  try {
    const src = URL.createObjectURL(blob);
    const img = new Image();
    await new Promise((resolve, reject) => {
      img.onload = resolve;
      img.onerror = reject;
      img.src = src;
    });
    const scale = Math.min(1, 1280 / Math.max(img.naturalWidth, img.naturalHeight));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(img.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(img.naturalHeight * scale));
    canvas.getContext('2d').drawImage(img, 0, 0, canvas.width, canvas.height);
    img.src = '';
    URL.revokeObjectURL(src);
    const out = await new Promise((resolve) => canvas.toBlob(resolve, 'image/jpeg', 0.82));
    return out || null;
  } catch { return null; }
}

export async function loadUploadedPhotos() {
  try {
    const db = await openDB();
    const rows = await new Promise((resolve) => {
      const tx = db.transaction(STORE_NAME, 'readonly');
      const req = tx.objectStore(STORE_NAME).getAll();
      req.onsuccess = () => {
        resolve((req.result || []).sort((a, b) => (a.addedAt || 0) - (b.addedAt || 0)));
      };
      req.onerror = () => resolve([]);
    });
    // 老数据（以及刚上传的原图）逐张压缩后写回 IndexedDB；以后加载直接是小图。
    const list = [];
    for (const r of rows) {
      let blob = r.blob;
      if (!r.thumb) {
        const small = await makeUploadThumb(r.blob);
        if (small) {
          blob = small;
          try {
            await new Promise((resolve) => {
              const tx = db.transaction(STORE_NAME, 'readwrite');
              tx.objectStore(STORE_NAME).put({ ...r, blob: small, thumb: true });
              tx.oncomplete = resolve;
              tx.onerror = resolve;
            });
          } catch {}
        }
      }
      list.push({ id: r.id, title: r.title, url: URL.createObjectURL(blob), source: 'upload' });
    }
    return list;
  } catch {
    return [];
  }
}

export async function saveUploadedFiles(fileList) {
  const files = Array.from(fileList || []).filter((f) => f.type.startsWith('image/'));
  if (!files.length) return [];
  const db = await openDB();
  const now = Date.now();
  const added = [];
  await new Promise((resolve, reject) => {
    const tx = db.transaction(STORE_NAME, 'readwrite');
    const store = tx.objectStore(STORE_NAME);
    files.forEach((file, i) => {
      const id = `up-${now}-${i}-${Math.random().toString(36).slice(2, 6)}`;
      const cleanName = file.name.replace(/\.[^.]+$/, '').slice(0, 18) || `回忆`;
      const record = { id, title: cleanName, blob: file, addedAt: now + i };
      store.put(record);
      added.push({ id, title: cleanName, url: URL.createObjectURL(file), source: 'upload' });
    });
    tx.oncomplete = resolve;
    tx.onerror = () => reject(tx.error);
  });
  return added;
}

export async function clearUploadedPhotos() {
  try {
    const db = await openDB();
    await new Promise((resolve) => {
      const tx = db.transaction(STORE_NAME, 'readwrite');
      tx.objectStore(STORE_NAME).clear();
      tx.oncomplete = resolve;
      tx.onerror = resolve;
    });
  } catch {}
}

// 优先读取启动脚本自动生成的 ./photos/manifest.json；完全没有也不报错，兼容任何开源空仓库
export async function loadFolderPhotos() {
  try {
    const res = await fetch(`./photos/manifest.json?t=${Date.now()}`, { cache: 'no-store' });
    if (!res.ok) return [];
    const arr = await res.json();
    if (!Array.isArray(arr)) return [];
    return arr.map((filename, idx) => ({
      id: `folder-${filename}`,
      title: `回忆 #${idx + 1}`,
      url: `./photos/${encodeURIComponent(filename)}`,
      source: 'folder',
    }));
  } catch {
    return [];
  }
}

export async function loadAllPhotos() {
  const [folderList, uploadList] = await Promise.all([loadFolderPhotos(), loadUploadedPhotos()]);
  const all = [...folderList, ...uploadList];
  return all.map((item, idx) => ({
    ...item,
    index: idx,
    title: item.source === 'folder' ? `回忆 #${idx + 1}` : item.title,
  }));
}
