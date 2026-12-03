# -*- coding: utf-8 -*-
"""升级验收：模拟「老设备已跑一段时间 → 装新版本」，验证数据不丢。

流程：
  1) 全新安装到目标目录
  2) 用 API 灌入「历史数据」（多用户、跨月、已提交）
  3) 记录全部业务数据的 SHA-256 指纹
  4) 再次运行安装包（= 现实中的升级覆盖安装）
  5) 对比指纹，并验证老账号能登录、报表是 4 位小数占比

用法：python e2e_upgrade.py <安装包路径> [安装目录]
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
import time
import urllib.error
import urllib.request

try:
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
except Exception:
    pass

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _paths import BUILD, REPO, find_installer  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
SETUP = sys.argv[1] if len(sys.argv) > 1 else find_installer()
TARGET = sys.argv[2] if len(sys.argv) > 2 else os.path.join(
    BUILD, 'e2e_up', '研发工时统计系统')

OK = BAD = 0
FAILED = []


def chk(cond, name, extra=''):
    global OK, BAD
    if cond:
        OK += 1
        print('  [OK] %s' % name)
    else:
        BAD += 1
        FAILED.append(name)
        print('  [FAIL] %s  %s' % (name, extra))


def install():
    r = subprocess.run([SETUP, '/S', '/D=' + TARGET, '/FIREWALL=0',
                        '/DESKTOP=0', '/AUTOSTART=0'],
                       capture_output=True, timeout=300)
    return r.returncode


def call(method, path, body=None, token=None, base='http://127.0.0.1:8000'):
    data = None
    headers = {}
    if body is not None:
        data = json.dumps(body).encode('utf-8')
        headers['Content-Type'] = 'application/json'
    if token:
        headers['X-Token'] = token
    req = urllib.request.Request(base + path, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=40) as r:
            p = r.read()
            if 'application/json' in r.headers.get('Content-Type', ''):
                return r.status, json.loads(p.decode('utf-8'))
            return r.status, p
    except urllib.error.HTTPError as e:
        try:
            return e.code, json.loads(e.read().decode('utf-8'))
        except Exception:
            return e.code, {}


def start_server():
    rt = os.path.join(TARGET, 'runtime', 'python.exe')
    env = dict(os.environ)
    env['PYTHONIOENCODING'] = 'utf-8'
    env['PYTHONUTF8'] = '1'
    logf = open(os.path.join(BUILD, 'e2e_up.log'), 'wb')
    p = subprocess.Popen([rt, 'launcher.py'], cwd=TARGET, stdout=logf,
                         stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL, env=env)
    for _ in range(60):
        time.sleep(0.5)
        try:
            c, j = call('GET', '/api/ping')
            if c == 200 and j.get('ok'):
                return p, logf
        except Exception:
            pass
    return p, logf


def stop(p, logf):
    try:
        p.terminate()
        p.wait(timeout=10)
    except Exception:
        try:
            p.kill()
        except Exception:
            pass
    try:
        logf.close()
    except Exception:
        pass
    time.sleep(1.0)


def fingerprint_db():
    """直接读 SQLite，算业务数据指纹（不启服务也能查）"""
    import sqlite3
    dbp = os.path.join(TARGET, 'data', 'timesheet.db')
    if not os.path.exists(dbp):
        return None
    c = sqlite3.connect(dbp)
    c.row_factory = sqlite3.Row
    out = {}
    for tbl in ('users', 'projects', 'entries'):
        try:
            rows = [dict(r) for r in c.execute('SELECT * FROM %s ORDER BY id' % tbl)]
        except sqlite3.Error:
            rows = []
        blob = json.dumps(rows, ensure_ascii=False, sort_keys=True, default=str)
        out[tbl] = (len(rows), hashlib.sha256(blob.encode('utf-8')).hexdigest()[:24])
    c.close()
    return out


def main():
    t0 = time.time()
    print('=== 1. 全新安装（模拟老设备初始状态）===')
    shutil.rmtree(os.path.dirname(TARGET), ignore_errors=True)
    os.makedirs(os.path.dirname(TARGET), exist_ok=True)
    rc = install()
    chk(rc == 0, '首次安装成功（退出码 %d）' % rc)
    print('  耗时 %.1f 秒' % (time.time() - t0))

    print('\n=== 2. 灌入「历史数据」（模拟已用了一段时间）===')
    proc, logf = start_server()
    c, j = call('GET', '/api/ping')
    chk(c == 200, '服务已启动')
    print('  版本: %s' % j.get('version'))

    c, r = call('POST', '/api/login',
                {'username': 'admin', 'password': 'admin123456'})
    chk(c == 200, '管理员登录')
    admin = r['token']
    # 首次登录强制改密，先改掉，否则后续接口可能受限
    call('POST', '/api/admin/user/save',
         {'id': r['user']['id'], 'username': 'admin', 'name': '考勤管理员',
          'jobTitle': '考勤管理员', 'dept': '', 'role': 'admin',
          'personType': '研发人员', 'weekQuota': 10, 'active': True,
          'trackHours': False}, admin)

    call('POST', '/api/admin/project/import',
         {'text': 'RD-2026-01\t控制器固件优化\t研发\n'
                  'RD-2026-02\t低功耗通信协议\t研发'}, admin)
    projs = call('GET', '/api/projects', token=admin)[1]['projects']
    pid = projs[0]['id']

    people = [('e_lina', '李娜', '研发人员'), ('e_wang', '王强', '研发人员'),
              ('e_sun', '孙丽', '辅助人员'), ('e_zhou', '周伟', '研发人员')]
    toks = {}
    for un, nm, ptype in people:
        call('POST', '/api/admin/user/save',
             {'username': un, 'name': nm, 'jobTitle': '工程师', 'dept': '技术中心',
              'role': 'member', 'personType': ptype, 'weekQuota': 10,
              'password': 'oldpass123'}, admin)
        c, r = call('POST', '/api/login', {'username': un, 'password': 'oldpass123'})
        toks[un] = r.get('token')

    # 填 3 个月的历史（用 admin 覆盖限制：管理员不受已提交锁定影响）
    n_items = 0
    for month in ('2026-08', '2026-09', '2026-10'):
        st = call('GET', '/api/my-status?month=' + month, token=toks['e_lina'])[1]['data']
        for p in st.get('periods', []):
            ps = p['periodStart']
            for un, nm, ptype in people:
                d = call('GET', '/api/period?periodStart=' + ps, token=toks[un])[1]['data']
                items = []
                for x in d['days']:
                    if not x['isWorkday']:
                        items.append({'date': x['date'], 'work_type': '休假', 'hours': 0,
                                      'content': '周末休息', 'project_id': '', 'kind': '正常'})
                    elif ptype == '辅助人员':
                        items.append({'date': x['date'], 'work_type': '非研发', 'hours': 8,
                                      'content': '部门行政管理事务', 'project_id': '',
                                      'kind': '正常'})
                    else:
                        items.append({'date': x['date'], 'work_type': '研发', 'hours': 7.5,
                                      'project_id': pid,
                                      'content': '调试ADC采样滤波参数完成对比测试',
                                      'kind': '正常'})
                c, r = call('POST', '/api/period/save',
                            {'periodStart': ps, 'items': items, 'submit': True},
                            toks[un] if c is None else toks[un])
                if c == 200:
                    n_items += r['data']['items']
    chk(n_items > 300, '已灌入 %d 条历史工时' % n_items)

    # 记录指纹（服务停掉后再读，避免 WAL 未落盘）
    stop(proc, logf)
    before = fingerprint_db()
    chk(before is not None, '升级前数据库可读')
    for k, v in before.items():
        print('    升级前 %-9s %5d 行  sha=%s' % (k, v[0], v[1]))

    print('\n=== 3. 再次运行安装包（= 升级覆盖安装）===')
    t1 = time.time()
    rc2 = install()
    chk(rc2 == 0, '升级安装成功（退出码 %d）' % rc2)
    print('  耗时 %.1f 秒' % (time.time() - t1))

    after = fingerprint_db()
    chk(after is not None, '升级后数据库可读')

    print('\n=== 4. 数据比对 ===')
    for k in before:
        chk(before[k][0] == after[k][0], '%s 行数不变（%d）' % (k, before[k][0]),
            (before[k][0], after[k][0]))
        chk(before[k][1] == after[k][1], '%s 内容逐字节一致' % k)

    print('\n=== 5. 升级后功能验证 ===')
    proc2, logf2 = start_server()
    c, j2 = call('GET', '/api/ping')
    chk(c == 200, '升级后服务能正常启动')
    import re as _re
    _src = open(os.path.join(REPO, 'app', '__init__.py'),
               encoding='utf-8').read()
    _want = _re.search(r"__version__\s*=\s*['\"]([^'\"]+)", _src).group(1)
    chk(j2.get('version') == _want, '版本号已是 %s（%s）' % (_want, j2.get('version')))

    c, r = call('POST', '/api/login',
                {'username': 'e_lina', 'password': 'oldpass123'})
    chk(c == 200 and r.get('token'), '老成员用原密码登录成功')
    tok = r['token']
    c, r = call('POST', '/api/login',
                {'username': 'admin', 'password': 'admin123456'})
    chk(c == 200, '老管理员用原密码登录成功')
    admin2 = r['token']
    c, ru = call('GET', '/api/admin/users', token=admin2)
    uu = {u['username']: u for u in ru.get('users', [])}
    chk(len(uu) >= 5, '用户都在（%d 个）' % len(uu))
    chk(uu.get('e_sun', {}).get('personType') == '辅助人员',
        '辅助人员性质保留', uu.get('e_sun', {}).get('personType'))

    # 报表：4 位小数占比
    c, rp = call('GET', '/api/admin/preview?month=2026-10', token=admin2)
    chk(c == 200, '老月份预览正常')
    pj = rp['data']['perProject']
    vals = [p['ratioOfMonthTotal'] for p in pj]
    print('  2026-10 项目占全月比例: %s' % vals)
    chk(any(abs(v * 100 - round(v * 100, 4)) < 1e-9 and len(repr(v).split('.')[-1]) >= 2
            for v in vals),
        '占比已是 4 位精度')
    chk(all(len(repr(v).split('.')[-1]) <= 4 for v in vals if '.' in repr(v)),
        '占比不超过 4 位小数')

    c, r = call('POST', '/api/admin/report', {'month': '2026-10'}, token=admin2)
    chk(c == 200, '老月份仍能一键出表')
    if c == 200:
        c, data = call('GET', r['data']['downloadUrl'], token=admin2)
        xp = os.path.join(BUILD, 'e2e_up_report.xlsx')
        open(xp, 'wb').write(data)
        sys.path.insert(0, os.path.join(TARGET, 'vendor'))
        import openpyxl
        wb = openpyxl.load_workbook(xp)
        ws2 = wb['人员汇总']
        chk(ws2.cell(3, 6).number_format == '0.0000%',
            '人员汇总占比格式 0.0000%%（%s）' % ws2.cell(3, 6).number_format)
        chk(ws2.cell(3, 9).number_format == '0%',
            '填写率格式仍为 0%%')

    stop(proc2, logf2)

    print()
    print('=' * 54)
    print('  结果：%d 通过 / %d 失败' % (OK, BAD))
    for n in FAILED:
        print('    - %s' % n)
    print('=' * 54)
    return 0 if BAD == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
