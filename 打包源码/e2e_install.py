# -*- coding: utf-8 -*-
"""安装包端到端验收：在全新目录安装 → 用自带运行环境启动 → 走完整业务链路。

用法：python e2e_install.py <安装包路径> [安装目录]
"""
import io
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
from _paths import BUILD, find_installer  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
SETUP = sys.argv[1] if len(sys.argv) > 1 else find_installer()
TARGET = sys.argv[2] if len(sys.argv) > 2 else os.path.join(
    BUILD, 'e2e', '研发工时统计系统')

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


def call(method, path, body=None, token=None, base='http://127.0.0.1:8000'):
    url = base + path
    data = None
    headers = {}
    if body is not None:
        data = json.dumps(body).encode('utf-8')
        headers['Content-Type'] = 'application/json'
    if token:
        headers['X-Token'] = token
    req = urllib.request.Request(url, data=data, headers=headers, method=method)
    try:
        with urllib.request.urlopen(req, timeout=40) as r:
            payload = r.read()
            if 'application/json' in r.headers.get('Content-Type', ''):
                return r.status, json.loads(payload.decode('utf-8'))
            return r.status, payload
    except urllib.error.HTTPError as e:
        try:
            return e.code, json.loads(e.read().decode('utf-8'))
        except Exception:
            return e.code, b''


def main():
    t0 = time.time()
    print('=== 1. 静默安装到全新目录 ===')
    shutil.rmtree(os.path.dirname(TARGET), ignore_errors=True)
    os.makedirs(os.path.dirname(TARGET), exist_ok=True)
    r = subprocess.run([SETUP, '/S', '/D=' + TARGET, '/FIREWALL=0',
                        '/DESKTOP=0', '/AUTOSTART=0'],
                       capture_output=True, timeout=300)
    print('  安装耗时 %.1f 秒，退出码 %d' % (time.time() - t0, r.returncode))
    chk(r.returncode == 0, '安装程序返回成功')
    chk(os.path.isdir(TARGET), '安装目录已创建')
    for f in ('WorkHours.exe', 'runtime\\python.exe', 'launcher.py', 'server.py',
              'app\\config.py', 'vendor\\openpyxl\\__init__.py', '卸载.bat',
              '使用说明（先看我）.txt'):
        chk(os.path.isfile(os.path.join(TARGET, f)), '存在 %s' % f)
    n = sum(len(fs) for _, _, fs in os.walk(TARGET))
    chk(n > 700, '文件数 %d' % n)

    rt = os.path.join(TARGET, 'runtime', 'python.exe')
    chk(os.path.isfile(rt), '自带 Python 运行时存在')

    print('\n=== 2. 用自带运行时检查依赖（模拟目标机没装 Python）===')
    code = ('import sys; sys.path.insert(0, r"%s"); '
            'import sqlite3, http.server, ssl; '
            'import openpyxl; print("deps-ok", openpyxl.__version__)'
            % os.path.join(TARGET, 'vendor'))
    env = dict(os.environ)
    env['PYTHONPATH'] = os.path.join(TARGET, 'vendor')
    r2 = subprocess.run([rt, '-c', code], capture_output=True, text=True,
                        encoding='utf-8', errors='replace', env=env, timeout=60)
    chk(r2.returncode == 0 and 'deps-ok' in (r2.stdout or ''),
        '自带运行时能用 sqlite3/openpyxl', (r2.stdout or '') + (r2.stderr or '')[:300])

    print('\n=== 3. 启动（用安装后的目录）===')
    env2 = dict(os.environ)
    env2['PYTHONIOENCODING'] = 'utf-8'
    logf = open(os.path.join(HERE, 'e2e_boot.log'), 'wb')
    proc = subprocess.Popen([rt, 'launcher.py'], cwd=TARGET,
                            stdout=logf, stderr=subprocess.STDOUT,
                            stdin=subprocess.DEVNULL, env=env2)
    up = False
    for _ in range(60):
        time.sleep(0.5)
        try:
            c, j = call('GET', '/api/ping')
            if c == 200 and j.get('ok'):
                up = True
                break
        except Exception:
            pass
    chk(up, '服务启动并可访问')
    if not up:
        logf.close()
        return finish(proc)

    print('\n=== 4. 工资月口径 ===')
    c, j = call('GET', '/api/ping')
    chk(j.get('monthCycleStartDay') == 26, '起始日 26', j.get('monthCycleStartDay'))
    from datetime import date
    ymd = date.today()
    want = ('%04d-01' % (ymd.year + 1)) if (ymd.month == 12 and ymd.day >= 26) else (
        '%04d-%02d' % (ymd.year, ymd.month + 1) if ymd.day >= 26
        else '%04d-%02d' % (ymd.year, ymd.month))
    chk(j.get('currentMonth') == want, '当前工资月 %s' % want, j.get('currentMonth'))

    print('\n=== 5. 完整业务链路 ===')
    c, r = call('POST', '/api/login',
                {'username': 'admin', 'password': 'admin123456'})
    chk(c == 200 and r.get('token'), '管理员登录')
    admin = r['token']

    c, r = call('POST', '/api/admin/user/save',
                {'username': 'e2e', 'name': '验收员', 'jobTitle': '测试工程师',
                 'dept': '技术中心', 'role': 'member', 'weekQuota': 10,
                 'password': 'pass123456'}, token=admin)
    chk(c == 200, '建人员', r)
    c, r = call('POST', '/api/login', {'username': 'e2e', 'password': 'pass123456'})
    chk(c == 200 and r.get('token'), '新人员登录')
    tok = r['token']

    c, r = call('POST', '/api/admin/project/import',
                {'text': 'RD-2026-01\t控制器固件优化\t研发'}, token=admin)
    chk(c == 200, '导入项目', r)
    c, r = call('GET', '/api/projects', token=tok)
    pids = [p['id'] for p in r['projects']]
    chk(len(pids) >= 1, '项目列表可用')

    c, s = call('GET', '/api/my-status?month=%s' % want, token=tok)
    chk(c == 200 and s['data']['periods'], '拿到当月周期清单')
    st = s['data']
    chk(st['monthStart'][5:] == '09-26' or st['monthStart'][8:] == '26',
        '当月区间从 26 日开始（%s）' % st['monthStart'])

    # 新规则「下周填本周」：当前工资月的第一期往往还没结束，普通成员填不了。
    # 所以先证明这条拦截生效，然后挑一个「已经结束」的周期来填（这样才符合业务规则）。
    first_ps = st['periods'][0]['periodStart']
    c, p0 = call('GET', '/api/period?periodStart=' + first_ps, token=tok)
    if c == 200 and p0['data'].get('editable') is False:
        chk(True, '未结束的周期对成员只读（%s）' % p0['data'].get('lockReason', '')[:50])
        c2, r2 = call('POST', '/api/period/save',
                      {'periodStart': first_ps, 'items': [], 'submit': True}, token=tok)
        chk(c2 == 422 and isinstance(r2, dict) and r2.get('code') == 'PERIOD_LOCKED',
            '成员强行保存未结束的周期被拦截', c2)
    else:
        chk(True, '当前第一期内已结束，成员可直接填')

    ended = [x for x in st['periods'] if x.get('editable') is True]
    report_month = want
    if not ended:
        # 当前工资月还没走完（比如月初），往前找一个有已结束周期的工资月
        from datetime import date as _d
        y, m = int(want[:4]), int(want[5:7])
        for _back in range(1, 13):
            m -= 1
            if m == 0:
                m, y = 12, y - 1
            prev = '%04d-%02d' % (y, m)
            s2 = call('GET', '/api/my-status?month=' + prev, token=tok)[1]['data']
            e2 = [x for x in s2['periods'] if x.get('editable') is True]
            if e2:
                ended, report_month, st = e2, prev, s2
                print('  （当前工资月还没走完，改用 %s 验证）' % prev)
                break
    chk(bool(ended), '找到已结束的可填周期（工资月 %s，%d 个）'
        % (report_month, len(ended)))
    if not ended:
        logf.close()
        return finish(proc)
    ps = ended[-1]['periodStart']

    c, p = call('GET', '/api/period?periodStart=' + ps, token=tok)
    chk(c == 200 and p['data']['days'] and p['data'].get('editable') is True,
        '拿到可填周期的明细表（%s）' % ps)
    items = []
    for d in p['data']['days']:
        if not d['isWorkday']:
            items.append({'date': d['date'], 'work_type': '休假', 'hours': 0,
                          'content': '周末休息', 'project_id': '', 'kind': '正常'})
        else:
            items.append({'date': d['date'], 'work_type': '研发', 'hours': 6,
                          'project_id': pids[0],
                          'content': '调试固件参数并输出对比测试结论',
                          'kind': '正常'})
            items.append({'date': d['date'], 'work_type': '非研发', 'hours': 2,
                          'project_id': '',
                          'content': '参加部门周会与项目进度对齐', 'kind': '正常'})

    c, r = call('POST', '/api/period/save',
                {'periodStart': ps, 'items': items, 'submit': True}, token=tok)
    chk(c == 200, '成员提交已结束周期的工时（6h 研发 + 2h 非研发）', r)


    c, r = call('POST', '/api/admin/report', {'month': report_month}, token=admin)
    chk(c == 200 and r.get('data', {}).get('fileName'), '一键生成月度统计表', r)
    if c != 200:
        logf.close()
        return finish(proc)
    c, data = call('GET', r['data']['downloadUrl'], token=admin)

    chk(c == 200 and len(data) > 5000, '下载 Excel（%d 字节）' % len(data))
    xp = os.path.join(BUILD, 'e2e_report.xlsx')
    open(xp, 'wb').write(data)

    logf.close()
    return finish(proc, xp)


def finish(proc, xp=None):
    try:
        proc.terminate()
        proc.wait(timeout=10)
    except Exception:
        pass
    print('\n=== 6. 回读 Excel ===')
    try:
        sys.path.insert(0, os.path.join(TARGET, 'vendor'))
        import openpyxl
        wb = openpyxl.load_workbook(xp)
        chk(wb.sheetnames == ['工时明细', '人员汇总', '项目汇总', '填报周期'],
            '4 个 Sheet', wb.sheetnames)
        t = wb['人员汇总'].cell(1, 1).value or ''
        chk('（' in t and '月' in t, '标题带工资月口径：%s' % t)
        chk('验收员' in str([wb['人员汇总'].cell(r, 1).value
                            for r in range(1, wb['人员汇总'].max_row + 1)]),
            '报表里出现验收员')
    except Exception as e:
        chk(False, '回读 Excel 失败：%s' % e)

    print()
    print('=' * 54)
    print('  结果：%d 通过 / %d 失败' % (OK, BAD))
    for n in FAILED:
        print('    - %s' % n)
    print('=' * 54)
    return 0 if BAD == 0 else 1


if __name__ == '__main__':
    sys.exit(main())
