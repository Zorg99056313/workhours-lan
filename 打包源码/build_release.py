# -*- coding: utf-8 -*-
"""构建发布物：payload 目录 → payload.zip（给安装包内嵌）→ 绿色版 zip

用法：python build_release.py
"""
import os
import shutil
import sys
import zipfile

try:
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
except Exception:
    pass

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _paths import BUILD, REPO  # noqa: E402


def _read_version():
    """从 app/__init__.py 读版本号，避免每个脚本各写一份"""
    try:
        import io as _io
        import re as _re
        t = _io.open(os.path.join(REPO, 'app', '__init__.py'),
                     encoding='utf-8').read()
        return _re.search(r"__version__\s*=\s*['\"]([^'\"]+)", t).group(1)
    except Exception:
        return '0.0.0'


VERSION = _read_version()

HERE = os.path.dirname(os.path.abspath(__file__))
SRC = REPO
PAYLOAD_ROOT = os.path.join(BUILD, 'payload')
APP_DIR_NAME = '研发工时统计系统'
PAYLOAD = os.path.join(PAYLOAD_ROOT, APP_DIR_NAME)
RUNTIME = os.path.join(BUILD, 'runtime')
EXE = os.path.join(BUILD, 'WorkHours.exe')

# 源目录里不打包的东西
SKIP_TOP = {
    'data', '输出', '备份', '__pycache__',
    '.git', '.github', '.gitignore',        # 版本库自身不进安装包
    '.vscode', '.idea', '.dsh-vision-toolkit',
    '打包源码',                              # 打包/构建源码不该下发到客户机器
}
DATA_DIRS = {'data', '输出', '备份'}
SKIP_FILES = {'启动日志.txt', 'timesheet.db', 'timesheet.db-wal',
              'timesheet.db-shm', '_boot.log', 'e2e_report.xlsx'}
# 安装包 / 绿色版 / 压缩包不进 payload（用 Releases 或网盘发布）
SKIP_EXT = {'.zip', '.rar', '.7z', '.tar', '.gz'}
# 交付成品目录、草稿目录不进 payload（否则安装包里会套一个安装包）
SKIP_PREFIX = ('交付_', '交付', 'dist', 'release')


def _is_release_binary(name):
    """安装包 exe 之类的东西不该被塞进 payload"""
    low = name.lower()
    if low in ('workhours.exe',):
        return False
    if low.endswith('.exe') and ('安装包' in name or 'setup' in low):
        return True
    return False


def log(s):
    print(s)


def build_payload():
    shutil.rmtree(PAYLOAD_ROOT, ignore_errors=True)
    os.makedirs(PAYLOAD, exist_ok=True)

    for name in sorted(os.listdir(SRC)):
        if name in SKIP_TOP or name.startswith('_'):
            continue
        if name.startswith(SKIP_PREFIX):
            continue
        if _is_release_binary(name) or os.path.splitext(name)[1].lower() in SKIP_EXT:
            continue
        sp = os.path.join(SRC, name)
        dp = os.path.join(PAYLOAD, name)
        if os.path.isdir(sp):
            shutil.copytree(sp, dp)
        else:
            shutil.copy2(sp, dp)

    # 便携运行时
    rt_dst = os.path.join(PAYLOAD, 'runtime')
    shutil.copytree(RUNTIME, rt_dst)
    # 启动器
    shutil.copy2(EXE, os.path.join(PAYLOAD, 'WorkHours.exe'))
    # 数据目录占位
    for d in DATA_DIRS:
        os.makedirs(os.path.join(PAYLOAD, d), exist_ok=True)

    # 清缓存与残留
    for dirpath, dirnames, filenames in os.walk(PAYLOAD):
        for d in list(dirnames):
            if d == '__pycache__':
                shutil.rmtree(os.path.join(dirpath, d), ignore_errors=True)
                dirnames.remove(d)
        for fn in filenames:
            if fn.endswith('.pyc') or fn in SKIP_FILES:
                try:
                    os.remove(os.path.join(dirpath, fn))
                except OSError:
                    pass

    n = sum(len(f) for _, _, f in os.walk(PAYLOAD))
    sz = sum(os.path.getsize(os.path.join(dp, f))
             for dp, _, fs in os.walk(PAYLOAD) for f in fs)
    log('payload: %.1f MB / %d 个文件' % (sz / 1024.0 / 1024.0, n))
    return PAYLOAD


def iter_payload(base):
    """(绝对路径, zip 内相对路径)"""
    for dirpath, dirnames, filenames in os.walk(base):
        dirnames[:] = [d for d in dirnames if d != '__pycache__']
        rel_dir = os.path.relpath(dirpath, base).replace('\\', '/')
        if rel_dir == '.':
            rel_dir = ''
        top = rel_dir.split('/')[0] if rel_dir else ''
        if top in DATA_DIRS:
            continue
        for fn in filenames:
            if fn.endswith('.pyc') or fn in SKIP_FILES:
                continue
            full = os.path.join(dirpath, fn)
            arc = (rel_dir + '/' + fn) if rel_dir else fn
            yield full, arc


def write_zip(path, base, prefix=''):
    if os.path.exists(path):
        os.remove(path)
    n = 0
    zf = zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED, compresslevel=9)
    try:
        for d in DATA_DIRS:
            zf.writestr(zipfile.ZipInfo((prefix + d + '/') if prefix else (d + '/')), b'')
        for full, arc in iter_payload(base):
            zf.write(full, (prefix + arc) if prefix else arc)
            n += 1
    finally:
        zf.close()
    size = os.path.getsize(path)
    log('%s: %.1f MB（%d 个文件）' % (os.path.basename(path),
                                   size / 1024.0 / 1024.0, n))
    return path


def verify(path, must):
    zf = zipfile.ZipFile(path)
    names = set(zf.namelist())
    zf.close()
    miss = [m for m in must if m not in names]
    if miss:
        log('  [失败] 缺少：%s' % miss)
        return False
    return True


def main():
    base = build_payload()

    log('')
    log('--- 安装包内嵌数据 ---')
    z1 = write_zip(os.path.join(BUILD, 'payload.zip'), base)
    ok1 = verify(z1, ['WorkHours.exe', 'launcher.py', 'server.py',
                      'runtime/python.exe', 'app/config.py', '卸载.bat',
                      'uninstall.py', '使用说明（先看我）.txt',
                      '样例/2026年10月研发工时统计表.xlsx'])

    log('')
    log('--- 绿色版 ---')
    z2 = write_zip(os.path.join(BUILD,
                                 '研发工时统计系统_绿色版_v%s.zip' % VERSION),
                   base, prefix=APP_DIR_NAME + '/')
    ok2 = verify(z2, [APP_DIR_NAME + '/WorkHours.exe',
                      APP_DIR_NAME + '/runtime/python.exe',
                      APP_DIR_NAME + '/启动服务.bat'])

    log('')
    log('自检：内嵌数据 %s，绿色版 %s' % ('OK' if ok1 else '失败',
                                        'OK' if ok2 else '失败'))
    return 0 if (ok1 and ok2) else 1


if __name__ == '__main__':
    sys.exit(main())
