"""Rebuild the index of the National Land Survey of Finland's laser files on the Kapsi mirror.

Dighouse ships an index (src/dighouse/data/fi_laser_index.json.gz). New flights appear on Kapsi every year; this crawls
laser/automaattinen/<year>/<campaign>/<subfolder>/ for 2008 to this year and writes a fresh index to Dighouse's cache,
where it takes the place of the shipped one. It reads a few hundred directory listings, two at a time.

    uv run python scripts/fi_laser_index.py            # into the cache
    uv run python scripts/fi_laser_index.py --ship     # over the shipped copy, for a release
"""

from __future__ import annotations

import datetime as dt
import gzip
import json
import re
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import httpx

ROOT = "https://kartat.kapsi.fi/files/laser/automaattinen/"
# One listing row: a link, then the date and the size. The size is "-" for a folder.
_ROW = re.compile(r'<a href="([^"?]+)">[^<]*</a>[^\S\r\n]+\S+[^\S\r\n]+\S+[^\S\r\n]+(\d+|-)')
_LAZ = re.compile(r"([A-Za-z]\d[\dA-Ha-h]+)\.laz$")


def listing(page: str) -> tuple[list[str], list[tuple[str, int]]]:
    """The folders and the .laz files (name without .laz, size in bytes) of one Kapsi directory listing."""
    folders, files = [], []
    for href, size in _ROW.findall(page):
        if href.startswith(".."):
            continue
        if href.endswith("/"):
            folders.append(href)
        elif m := _LAZ.match(href):
            files.append((m.group(1), int(size) if size.isdigit() else 0))
    return folders, files


def crawl(client: httpx.Client) -> dict:
    def get(path: str) -> str:
        r = client.get(ROOT + path)
        return r.text if r.status_code == 200 else ""

    projects, sheets = [], {}

    def walk(path: str, depth: int) -> list[tuple[str, list[tuple[str, int]]]]:
        folders, files = listing(get(path))
        found = [(path.rstrip("/"), files)] if files else []
        if depth:
            for f in folders:
                found += walk(path + f, depth - 1)
        return found

    years = [f"{y}/" for y in range(2008, dt.date.today().year + 1)]
    with ThreadPoolExecutor(2) as pool:
        campaigns = [y + c for y, (cs, _) in zip(years, pool.map(lambda y: listing(get(y)), years)) for c in cs]
        for found in pool.map(lambda c: walk(c, 2), campaigns):
            for project, files in found:
                projects.append(project)
                for name, size in files:
                    row = [len(projects) - 1, size] + ([name] if name != name.upper() else [])
                    sheets.setdefault(name.upper(), []).append(row)
    return {"source": ROOT, "built": f"{dt.date.today()}, from a crawl of kartat.kapsi.fi", "projects": projects, "sheets": sheets}


def main() -> None:
    sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "src"))
    from dighouse import finland
    out = finland._PACKAGED_INDEX if "--ship" in sys.argv else finland.index_path()
    with httpx.Client(timeout=120, follow_redirects=True, headers={"User-Agent": "dighouse/0.1"}) as client:
        index = crawl(client)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_bytes(gzip.compress(json.dumps(index, separators=(",", ":")).encode()))
    print(f"{len(index['sheets'])} sheets in {len(index['projects'])} folders -> {out}")


if __name__ == "__main__":
    main()
