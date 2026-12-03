# -*- coding: utf-8 -*-
"""从本机已安装的 Python 生成便携运行时（_build/runtime）

只复制运行必需的部分，去掉 site-packages / tkinter / idlelib 等，
让安装包体积可控（约 35 MB → 压缩后 12 MB）。
"""
import os
import shutil
import sys

try:
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
except Exception:
    pass

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _paths import BUILD, REPO  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
DST = os.path.join(BUILD, 'runtime')

# 本机 Python 安装目录（按顺序找第一个存在的）
CANDIDATES = [
    os.path.join(os.environ.get('LOCALAPPDATA', ''),
                 'Programs', 'Python', 'Python312'),
    r'C:\Python312',
    os.path.join(os.environ.get('PROGRAMFILES', ''), 'Python312'),
]

TOP_FILES = ['python.exe', 'pythonw.exe', 'python3.dll', 'python312.dll',
             'vcruntime140.dll', 'vcruntime140_1.dll', 'LICENSE.txt']
# Lib 下不需要的目录
PRUNE = ['site-packages', 'idlelib', 'tkinter', 'ensurepip', 'lib2to3',
         'turtledemo', 'test', 'distutils', 'unittest', 'venv',
         'asyncio', 'multiprocessing']


def find_python():
    for c in CANDIDATES:
        if c and os.path.isfile(os.path.join(c, 'python.exe')):
            return c
    raise SystemExit('找不到本机 Python 安装目录，请修改 CANDIDATES')


def main():
    src = find_python()
    print('源 Python：%s' % src)
    if os.path.isdir(DST):
        shutil.rmtree(DST)
    os.makedirs(DST)

    for f in TOP_FILES:
        sp = os.path.join(src, f)
        if os.path.isfile(sp):
            shutil.copy2(sp, os.path.join(DST, f))
        else:
            print('  [注意] 缺少 %s' % f)

    shutil.copytree(os.path.join(src, 'DLLs'), os.path.join(DST, 'DLLs'))
    shutil.copytree(os.path.join(src, 'Lib'), os.path.join(DST, 'Lib'))

    for d in PRUNE:
        p = os.path.join(DST, 'Lib', d)
        if os.path.isdir(p):
            shutil.rmtree(p, ignore_errors=True)

    # 去掉 __pycache__ 里的大件（保留反而启动更快，这里只清理 .pyc 之外的残留）
    n = sum(len(fs) for _, _, fs in os.walk(DST))
    sz = sum(os.path.getsize(os.path.join(dp, f))
             for dp, _, fs in os.walk(DST) for f in fs)
    print('运行时：%.1f MB / %d 个文件' % (sz / 1024.0 / 1024.0, n))

    # 冒烟测试
    import subprocess
    py = os.path.join(DST, 'python.exe')
    code = ('import sqlite3, http.server, socketserver, ssl, hashlib, hmac, '
            'secrets, json, csv, zipfile, urllib.request, email, mimetypes, '
            'threading, sqlite3; print("smoke-ok")')
    r = subprocess.run([py, '-c', code], capture_output=True, text=True,
                       encoding='utf-8', errors='replace')
    ok = r.returncode == 0 and 'smoke-ok' in (r.stdout or '')
    print('冒烟测试：%s' % ('OK' if ok else '失败'))
    if not ok:
        print(r.stdout, r.stderr)
        return 1

    # openpyxl（vendor 里）
    vendor = os.path.join(REPO, 'vendor')
    env = dict(os.environ)
    env['PYTHONPATH'] = vendor
    r = subprocess.run([py, '-c', 'import openpyxl;print(openpyxl.__version__)'],
                       capture_output=True, text=True, encoding='utf-8',
                       errors='replace', env=env)
    print('openpyxl：%s' % ((r.stdout or '').strip() or '失败'))
    return 0 if r.returncode == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
