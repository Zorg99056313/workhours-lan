# -*- coding: utf-8 -*-
"""一键构建：便携运行时 → 启动器 → payload/绿色版 → 安装包。

用法（在 打包源码 目录下）：
    python build_all.py

产物输出到环境变量 WH_BUILD 指定的目录（默认仓库上一级的 _build）。
"""
import io
import os
import re
import shutil
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _paths import BUILD, HERE, REPO  # noqa: E402

try:
    sys.stdout.reconfigure(encoding='utf-8', errors='replace')
except Exception:
    pass

CSC = os.path.join(os.environ.get('WINDIR', r'C:\Windows'),
                   r'Microsoft.NET\Framework64\v4.0.30319\csc.exe')
FW = os.path.dirname(CSC)


def version():
    t = io.open(os.path.join(REPO, 'app', '__init__.py'), encoding='utf-8').read()
    return re.search(r"__version__\s*=\s*['\"]([^'\"]+)", t).group(1)


def run(cmd, desc):
    print('\n--- %s ---' % desc)
    r = subprocess.run(cmd, cwd=HERE)
    if r.returncode != 0:
        raise SystemExit('%s 失败（退出码 %d）' % (desc, r.returncode))


def compile_cs(out, sources, extra=()):
    cmd = [CSC, '/nologo', '/target:winexe', '/codepage:65001', '/optimize+',
           '/platform:anycpu', '/out:' + out,
           '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
           '/r:System.Windows.Forms.dll',
           '/r:' + os.path.join(FW, 'System.IO.Compression.dll'),
           '/r:' + os.path.join(FW, 'System.IO.Compression.FileSystem.dll'),
           '/r:' + os.path.join(FW, 'Microsoft.CSharp.dll'),
           '/win32icon:AppIcon.ico', '/resource:AppIcon.ico,AppIcon.ico']
    cmd.extend(extra)
    cmd.extend(sources)
    return cmd


def main():
    ver = version()
    print('=' * 56)
    print('  构建 研发工时统计系统 v%s' % ver)
    print('  源码：%s' % HERE)
    print('  产物：%s' % BUILD)
    print('=' * 56)

    if not os.path.isdir(BUILD):
        os.makedirs(BUILD)
    if not os.path.isfile(CSC):
        raise SystemExit('找不到 csc.exe：%s' % CSC)

    # 打包前先确认仓库内容齐全：缺文件就直接失败，
    # 不要让"少了一个文档的安装包"悄悄被生产出来
    must = [
        'server.py', 'launcher.py', 'stop.py', 'backup.py', 'diagnose.py',
        'uninstall.py', '本地自检.py',
        'app/config.py', 'app/service.py', 'app/report.py', 'app/api.py',
        'app/static/app.js', 'vendor/openpyxl/__init__.py',
        'README.md', '01_部署说明.md', '02_使用手册.md',
        '03_运维与安全须知.md', '04_版本管理说明.md', '05_升级说明.md',
        '使用说明（先看我）.txt',
        '启动服务.bat', '停止服务.bat', '卸载.bat',
        '样例/2026年10月研发工时统计表.xlsx',
    ]
    missing = [f for f in must if not os.path.exists(os.path.join(REPO, f))]
    if missing:
        print('\n!! 仓库里缺少以下必需文件，已中止构建：')
        for f in missing:
            print('     %s' % f)
        raise SystemExit(1)
    print('\n--- 必需文件齐全（%d 项）---' % len(must))

    # 版本一致性检查（installer.cs 里是硬编码的，容易忘改）
    src = io.open(os.path.join(HERE, 'installer.cs'), encoding='utf-8').read()
    m = re.search(r'DisplayVersion", "([^"]+)"', src)
    if m and m.group(1) != ver:
        print('\n!! 警告：installer.cs 里 DisplayVersion = %s，'
              '但 app 版本是 %s' % (m.group(1), ver))
        print('!! 请先把 installer.cs 的版本号改成 %s 再打包' % ver)

    # 1. 便携运行时
    rt_py = os.path.join(BUILD, 'runtime', 'python.exe')
    if not os.path.isfile(rt_py):
        run([sys.executable, 'make_runtime.py'], '生成便携运行时')
    else:
        print('\n--- 便携运行时已存在，跳过 ---')

    # 2. 启动器
    out_exe = os.path.join(BUILD, 'WorkHours.exe')
    run(compile_cs(out_exe, ['launcher_gui.cs', 'Resources.cs',
                             'AssemblyInfo.cs']), '编译启动器 WorkHours.exe')

    # 3. payload + 绿色版
    run([sys.executable, 'build_release.py'], '构建 payload 与绿色版')

    # 4. 安装包
    payload_zip = os.path.join(BUILD, 'payload.zip')
    if not os.path.isfile(payload_zip):
        raise SystemExit('缺少 %s' % payload_zip)
    setup = os.path.join(BUILD, '研发工时统计系统_安装包_v%s.exe' % ver)
    run(compile_cs(setup, ['installer.cs', 'Resources.cs', 'AssemblyInfo.cs'],
                   extra=['/resource:%s,payload.zip' % payload_zip]),
        '编译安装包')

    print('\n' + '=' * 56)
    print('  构建完成')
    for f in ('WorkHours.exe', 'payload.zip',
              '研发工时统计系统_绿色版_v%s.zip' % ver,
              '研发工时统计系统_安装包_v%s.exe' % ver):
        p = os.path.join(BUILD, f)
        if os.path.isfile(p):
            print('  %-46s %8.2f MB' % (f, os.path.getsize(p) / 1024.0 / 1024.0))
        else:
            print('  %-46s 缺失！' % f)
    print('=' * 56)
    return 0


if __name__ == '__main__':
    sys.exit(main())
