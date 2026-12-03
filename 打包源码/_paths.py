# -*- coding: utf-8 -*-
"""打包脚本共用的路径解析。

  REPO  = 仓库根（本文件所在目录的上一级）
  BUILD = 构建产物目录：默认仓库的上一级 _build，可用环境变量 WH_BUILD 覆盖

这样源码可以放在仓库里（进版本库），而 34MB 的便携运行时、payload、
安装包等大文件仍然留在仓库外，不污染 git。
"""
import glob
import os

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(HERE)
BUILD = os.environ.get('WH_BUILD') or os.path.join(
    os.path.dirname(REPO), '_build')


def ensure_build():
    if not os.path.isdir(BUILD):
        os.makedirs(BUILD)
    return BUILD


def find_installer():
    """在 BUILD 里找最新的安装包（不写死版本号，避免每次发版都要改脚本）"""
    pats = ['研发工时统计系统_安装包*.exe', 'setup*.exe']
    hits = []
    for p in pats:
        hits.extend(glob.glob(os.path.join(BUILD, p)))
    if not hits:
        raise SystemExit(
            '在 %s 里找不到安装包，请先运行 build_all.py' % BUILD)
    hits.sort(key=os.path.getmtime, reverse=True)
    return hits[0]
