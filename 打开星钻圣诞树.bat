@echo off
chcp 65001 >nul
cd /d "%~dp0"

set PY_CMD=python
where python >nul 2>nul
if errorlevel 1 (
  where py >nul 2>nul
  if errorlevel 1 (
    echo 未检测到 Python，请先安装 Python 3 或使用 VS Code Live Server 打开 index.html。
    pause
    exit /b 1
  ) else (
    set PY_CMD=py
  )
)

%PY_CMD% -c "import json,os; os.makedirs('photos',exist_ok=True); exts=('.jpg','.jpeg','.png','.webp','.gif'); files=sorted(f for f in os.listdir('photos') if not f.startswith('.') and f.lower().endswith(exts)); open('photos/manifest.json','w',encoding='utf-8').write(json.dumps(files,ensure_ascii=False,indent=2)); print('已扫描 photos 文件夹：共',len(files),'张照片')"

set PORT=8932
echo ✨ 正在点亮星钻圣诞树：http://127.0.0.1:%PORT%/
echo 玩完后直接关闭此窗口即可停止服务。
start "" "http://127.0.0.1:%PORT%/"
%PY_CMD% -m http.server %PORT% --bind 127.0.0.1
