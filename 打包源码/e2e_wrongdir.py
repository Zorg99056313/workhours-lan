# -*- coding: utf-8 -*-
"""验证升级时的「装错目录」保护。

场景（就是用户担心的那条）：
  1. 老设备装在 A 目录，有历史数据
  2. 不带 /D= 再装一次 → 必须装回 A（不再默认 D:\\研发工时统计系统）
  3. 带 /D=B 装到别的目录 → 旧数据仍在 A，但会给出警告
"""
import os
import shutil
import sqlite3
import subprocess
import sys
import winreg

try:
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
except Exception:
    pass

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _paths import BUILD, find_installer  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
SETUP = sys.argv[1] if len(sys.argv) > 1 else find_installer()
ROOT = os.path.join(BUILD, 'e2e_dir')
A = os.path.join(ROOT, 'old设备', '研发工时统计系统')
B = os.path.join(ROOT, 'wrong', '研发工时统计系统')
KEY = r'Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkHoursServer'
LOG = os.path.join(os.environ.get('TEMP', '.'), 'whs_install.log')

OK = BAD = 0


def chk(c, name, extra=''):
    global OK, BAD
    if c:
        OK += 1
        print('  [OK] %s' % name)
    else:
        BAD += 1
        print('  [FAIL] %s  %s' % (name, extra))


def install(target=None, extra=()):
    args = [SETUP, '/S', '/FIREWALL=0', '/DESKTOP=0', '/AUTOSTART=0']
    if target:
        args.append('/D=' + target)
    args.extend(extra)
    if os.path.exists(LOG):
        os.remove(LOG)
    r = subprocess.run(args, capture_output=True, timeout=300)
    log = ''
    if os.path.exists(LOG):
        log = open(LOG, encoding='utf-8', errors='replace').read()
    return r.returncode, log


def read_reg():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, KEY) as k:
            return winreg.QueryValueEx(k, 'InstallLocation')[0]
    except Exception:
        return None


def seed_data(dirpath):
    """在老目录里造一份"历史数据"，模拟跑了几个月的设备"""
    data = os.path.join(dirpath, 'data')
    os.makedirs(data, exist_ok=True)
    dbp = os.path.join(data, 'timesheet.db')
    if os.path.exists(dbp):
        return
    c = sqlite3.connect(dbp)
    c.execute('CREATE TABLE entries (id INTEGER PRIMARY KEY, user_id INT,'
              ' work_date TEXT, rd_hours REAL, month TEXT)')
    for i in range(50):
        c.execute('INSERT INTO entries (user_id, work_date, rd_hours, month)'
                  ' VALUES (?,?,?,?)', (1, '2026-10-%02d' % (i % 28 + 1), 7.5, '2026-10'))
    c.commit()
    c.close()


def fp(dirpath):
    dbp = os.path.join(dirpath, 'data', 'timesheet.db')
    if not os.path.exists(dbp):
        return None
    c = sqlite3.connect(dbp)
    n = c.execute('SELECT COUNT(*) FROM entries').fetchone()[0]
    s = c.execute('SELECT COALESCE(SUM(rd_hours),0) FROM entries').fetchone()[0]
    c.close()
    return (n, round(s, 1))


def main():
    shutil.rmtree(ROOT, ignore_errors=True)
    try:
        winreg.DeleteKey(winreg.HKEY_CURRENT_USER, KEY)
    except Exception:
        pass

    print('=== 1. 老设备：装到自定义目录 A，并造历史数据 ===')
    rc, log = install(A)
    chk(rc == 0, '首次安装成功（rc=%d）' % rc)
    chk(os.path.isdir(A), 'A 目录已创建')
    seed_data(A)
    f_a = fp(A)
    chk(f_a == (50, 375.0), 'A 里有 50 条历史工时（%s）' % (f_a,))
    reg = read_reg()
    chk(reg is not None and os.path.normcase(reg).startswith(
        os.path.normcase(os.path.dirname(A))), '注册表记录了安装位置（%s）' % reg)
    print('  日志尾行:', [l for l in log.splitlines() if '全新安装' in l or '保留' in l][:2])

    print('\n=== 2. 不带 /D= 再装一次：必须装回 A，而不是默认 D 盘 ===')
    rc2, log2 = install(None)
    chk(rc2 == 0, '升级安装成功（rc=%d）' % rc2)
    f_a2 = fp(A)
    chk(f_a2 == f_a, 'A 的历史数据未被改动（%s）' % (f_a2,))
    # 关键：日志里应识别出"该目录已有历史数据库"
    hit = [l for l in log2.splitlines() if '已有历史数据库' in l]
    chk(bool(hit), '安装时明确提示「已有历史数据库，不覆盖」', hit[:1])
    # 不应出现"全新安装"
    miss = [l for l in log2.splitlines() if '全新安装' in l]
    chk(not miss, '没有被误判为全新安装', miss[:1])
    print('  日志尾行:', hit[:1])

    print('\n=== 3. 故意装到另一个目录 B：旧数据必须毫发无损 ===')
    rc3, log3 = install(B)
    chk(rc3 == 0, '装到 B 也成功（rc=%d）' % rc3)
    f_a3 = fp(A)
    chk(f_a3 == f_a, 'A 的历史数据仍然完好（%s）' % (f_a3,))
    chk(os.path.isdir(B), 'B 目录已创建')
    chk(fp(B) is None, 'B 是空系统（没有 timesheet.db）')
    warn = [l for l in log3.splitlines() if '以前装在' in l]
    chk(bool(warn), '装到不同目录时给出警告', warn[:2])
    if warn:
        print('  ' + '\n  '.join(warn[:3]))

    print('\n=== 4. 结论 ===')
    chk(fp(A) == f_a, '全程结束后，老目录数据始终一致')
    print('  老目录 A: %s  →  %s' % (A, fp(A)))
    print('  新目录 B: %s  →  %s（空）' % (B, fp(B)))

    print()
    print('=' * 52)
    print('  结果：%d 通过 / %d 失败' % (OK, BAD))
    print('=' * 52)
    return 0 if BAD == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
