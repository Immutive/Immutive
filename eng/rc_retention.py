"""GitHub Packages の完全な版一覧から RC の削除候補を計算する。通信や削除は行わない。

呼び出し側が全ページの取得と対象組織・パッケージの照合を行う。
全パッケージから同じ版が欠落した一覧は、一覧だけでは欠落を検出できない。
"""
from datetime import datetime
import re

# GitHub Release の対象を追加しても、非公開 RC の予行範囲を拡大しない。
if __package__:
    from .route import IMM, INV, SV, VC, manifest
else:
    from route import IMM, INV, SV, VC, manifest

GROUPS = {name: tuple(item["packages"]) for name, item in manifest().items() if name in (SV, INV, VC, IMM)}
_KEEP = 10
RC = re.compile(r"[1-9][0-9]*(?:\.(?:0|[1-9][0-9]*)){2}-rc\.[1-9][0-9]*")
_TIMESTAMP = re.compile(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}"
                        r"(?:\.[0-9]{1,6})?(?:Z|\+00:00)")
_Listings = dict[str, list[dict]]
_Key = tuple[str, int, str]
_Snapshot = dict[_Key, datetime]


def _read(product: str, listings: _Listings) -> _Snapshot:
    if not isinstance(product, str) or product not in GROUPS:
        raise ValueError("未知の製品です")
    if not isinstance(listings, dict) or set(listings) != set(GROUPS[product]):
        raise ValueError("製品の全パッケージだけを指定してください")
    snapshot = {}
    for package, records in listings.items():
        if not isinstance(records, list):
            raise ValueError("パッケージごとに版の配列が必要です")
        ids, names = set(), set()
        for record in records:
            if not isinstance(record, dict):
                raise ValueError("版の記録が不正です")
            version_id, name, timestamp = (record.get(k) for k in ("id", "name", "created_at"))
            if type(version_id) is not int or version_id <= 0 or version_id in ids:
                raise ValueError("版 ID が不正または重複しています")
            if not isinstance(name, str) or not name.strip() or name.casefold() in names:
                raise ValueError("版名が不正または重複しています")
            if not isinstance(timestamp, str) or not _TIMESTAMP.fullmatch(timestamp):
                raise ValueError("作成時刻には UTC の日時が必要です")
            snapshot[package, version_id, name] = datetime.fromisoformat(timestamp)
            ids.add(version_id)
            names.add(name.casefold())
    return snapshot


def _plan(product: str, snapshot: _Snapshot, protected: str | None) -> list[_Key]:
    packages = GROUPS[product]
    releases = {}
    for key in snapshot:
        package, _, name = key
        if RC.fullmatch(name):
            releases.setdefault(name, {})[package] = key
    if any(len(members) != len(packages) for members in releases.values()):
        raise ValueError("構成パッケージが揃っていない RC があります")
    # 最後のパッケージが登録された時刻を、その製品の RC が成立した時刻とする。
    completed = {name: max(snapshot[k] for k in members.values())
                 for name, members in releases.items()}
    newest = sorted(completed, key=lambda name: (completed[name], name), reverse=True)
    if len(newest) > _KEEP and completed[newest[_KEEP - 1]] == completed[newest[_KEEP]]:
        raise ValueError("保持境界に同時刻の RC があるため選別できません")
    if protected is not None and protected not in newest[:_KEEP]:
        raise ValueError("保護対象が最新 10 世代に含まれていません")
    # 古い世代から、同じ世代では依存するパッケージを先に扱う。
    return [releases[name][package] for name in reversed(newest[_KEEP:])
            for package in reversed(packages)]


def plan(product: str, listings: dict[str, list[dict]],
         protected: str | None = None) -> list[tuple[str, int, str]]:
    """保持する最新 10 世代を除き、(パッケージ ID, 版 ID, 版名) を返す。"""
    return _plan(product, _read(product, listings), protected)


def resume(product: str, approved_listings: dict[str, list[dict]],
           current_listings: dict[str, list[dict]],
           protected: str | None = None) -> list[tuple[str, int, str]]:
    """承認時の候補のうち、未処理分だけを返す。

    呼び出し側は承認済みの製品・保護対象・完全な一覧を改ざん防止した記録から
    復元する。候補以外の欠落、版の追加・再登録、作成時刻の変更では再審査する。
    """
    approved = _read(product, approved_listings)
    candidates = _plan(product, approved, protected)
    current = _read(product, current_listings)
    if (any(approved.get(k) != at for k, at in current.items())
            or not (approved.keys() - current.keys()).issubset(candidates)):
        raise ValueError("承認した削除以外の差分があります")
    return [k for k in candidates if k in current]
