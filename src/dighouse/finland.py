"""Finland: the National Land Survey's (MML) map-sheet grid, and where its open lidar lies.

MML publishes its lidar and the ground model built from it as one file per map sheet of the ETRS-TM35FIN grid
(JHS 197), in EPSG 3067 with N2000 heights, free under CC BY 4.0. The Kapsi mirror (kartat.kapsi.fi) serves them
without an account.

Sheets, east by north:
  1:200 000  192 x 96 km   L3       a row letter and a column digit
  1:100 000   96 x 48 km   L34      quarters numbered 1 SW, 2 NW, 3 SE, 4 NE
  1:50 000    48 x 24 km   L341     the same quarters
  1:25 000    24 x 12 km   L3413    the same quarters
  1:10 000     6 x 6 km    L3413C   A to H, column by column from the west, the southern one first
  1:5 000      3 x 3 km    L3413C1  quarters again
Rows K to X (no O) start at N 6 570 000; column 2 starts at E -76 000.
"""

from __future__ import annotations

import gzip
import json
import math
import re
from pathlib import Path

EPSG = 3067
ROWS = "KLMNPQRSTUVWX"
N0, E0 = 6_570_000, -76_000
_QUAD = {(0, 0): "1", (0, 1): "2", (1, 0): "3", (1, 1): "4"}  # (east, north) -> digit
_QUAD_BACK = {v: k for k, v in _QUAD.items()}
_LETTERS = "ABCDEFGH"
_SIDE = {10000: 6000, 5000: 3000}

# Rough outlines as lon/lat, like the other countries' in national.py. Finland's includes Åland, whose lidar MML flies;
# Åland's own outline keeps it apart where its heritage register and authority differ from the mainland's.
OUTLINE = [(19.0, 59.6), (23.0, 59.6), (27.8, 60.3), (29.7, 61.2), (31.6, 62.9), (30.0, 64.0), (30.6, 65.5), (29.1, 66.9),
           (29.9, 67.7), (28.7, 68.9), (28.9, 69.5), (27.9, 70.1), (26.0, 69.9), (24.9, 68.6), (23.5, 68.8), (21.0, 69.3),
           (20.5, 69.0), (23.6, 67.9), (23.9, 66.0), (25.0, 65.2), (24.5, 64.5), (21.5, 63.3), (21.0, 62.5), (20.9, 61.0),
           (19.0, 60.7), (19.0, 59.6)]
ALAND = [(19.2, 59.7), (20.95, 59.7), (21.15, 60.2), (21.1, 60.55), (20.75, 60.75), (19.2, 60.75), (19.2, 59.7)]


def _inside(lon: float, lat: float, ring: list[tuple[float, float]]) -> bool:
    inside = False
    for (x1, y1), (x2, y2) in zip(ring, ring[1:]):
        if (y1 > lat) != (y2 > lat) and lon < x1 + (lat - y1) * (x2 - x1) / (y2 - y1):
            inside = not inside
    return inside


def in_aland(lon: float, lat: float) -> bool:
    """Whether a place is in Åland, which keeps its own heritage register and authority."""
    return _inside(lon, lat, ALAND)


def sheet_name(e: float, n: float, level: int = 5000) -> str:
    """The name of the sheet holding a point (EPSG 3067), at 200000, 100000, 50000, 25000, 10000 or 5000."""
    r, c = math.floor((n - N0) / 96_000), math.floor((e - E0) / 192_000)
    if not 0 <= r < len(ROWS):
        raise ValueError("The point is north or south of the Finnish map-sheet grid.")
    name = f"{ROWS[r]}{c + 2}"
    ex, ny, w, h = e - (E0 + c * 192_000), n - (N0 + r * 96_000), 192_000, 96_000
    for lvl in (100000, 50000, 25000):
        if level > lvl:
            return name
        w, h = w / 2, h / 2
        qe, qn = int(ex >= w), int(ny >= h)
        name += _QUAD[(qe, qn)]
        ex, ny = ex - qe * w, ny - qn * h
    if level > 10000:
        return name
    col, row = int(ex // 6000), int(ny // 6000)
    name += _LETTERS[col * 2 + row]
    ex, ny = ex - col * 6000, ny - row * 6000
    if level > 5000:
        return name
    return name + _QUAD[(int(ex >= 3000), int(ny >= 3000))]


def sheet_bounds(name: str) -> tuple[float, float, float, float]:
    """(west, south, east, north) of a sheet of any level, in EPSG 3067."""
    x, y = E0 + (int(name[1]) - 2) * 192_000, N0 + ROWS.index(name[0]) * 96_000
    w, h = 192_000, 96_000
    rest = name[2:]
    for ch in rest[:3]:
        w, h = w / 2, h / 2
        qe, qn = _QUAD_BACK[ch]
        x, y = x + qe * w, y + qn * h
    if len(rest) > 3:
        i = _LETTERS.index(rest[3])
        x, y, w, h = x + (i // 2) * 6000, y + (i % 2) * 6000, 6000, 6000
    if len(rest) > 4:
        qe, qn = _QUAD_BACK[rest[4]]
        x, y, w, h = x + qe * 3000, y + qn * 3000, 3000, 3000
    return (int(x), int(y), int(x + w), int(y + h))


def sheets_for_box(x0: float, y0: float, x1: float, y1: float, level: int = 5000) -> list[str]:
    """Every 6 km (level 10000) or 3 km (level 5000) sheet a box in EPSG 3067 touches, sorted."""
    side = _SIDE[level]
    out = set()
    for i in range(math.floor((x0 - E0) / side), math.ceil((x1 - E0) / side)):  # sheets line up with the grid's origin
        for j in range(math.floor((y0 - N0) / side), math.ceil((y1 - N0) / side)):
            try:
                out.add(sheet_name(E0 + i * side + 1, N0 + j * side + 1, level))
            except ValueError:  # beyond the grid's rows: no sheet
                continue
    return sorted(out)


# ------------------------------------------------------------------ the laser files on Kapsi

LASER_ROOT = "https://kartat.kapsi.fi/files/laser/automaattinen/"
_PACKAGED_INDEX = Path(__file__).with_name("data") / "fi_laser_index.json.gz"
_index: dict | None = None


def _expand(packed: dict) -> dict[str, list[dict]]:
    """The packed index ({"projects": [...], "sheets": {sheet: [[project, size, file?], ...]}}) as one list a sheet."""
    root, projects = packed.get("source", LASER_ROOT), packed["projects"]
    out = {}
    for sheet, rows in packed["sheets"].items():
        out[sheet] = [{"year": int(projects[r[0]][:4]), "project": projects[r[0]], "size": r[1],
                       "url": f"{root}{projects[r[0]]}/{r[2] if len(r) > 2 else sheet}.laz"} for r in rows]
    return out


def index_path() -> Path:
    """Where a rebuilt index is kept (scripts/fi_laser_index.py); it takes the place of the one Dighouse ships."""
    from . import sources
    return sources.cache_dir() / "fi_laser_index.json.gz"


def laser_index() -> dict[str, list[dict]]:
    """Every MML laser file on Kapsi, by 3 km sheet: [{"year", "project", "url", "size"}]."""
    global _index
    if _index is None:
        f = index_path() if index_path().exists() else _PACKAGED_INDEX
        _index = _expand(json.loads(gzip.decompress(f.read_bytes())))
    return _index


def _overlap(a: tuple, b: tuple) -> float:
    return max(0.0, min(a[2], b[2]) - max(a[0], b[0])) * max(0.0, min(a[3], b[3]) - max(a[1], b[1]))


def _flights(dataset: str, x0: float, y0: float, x1: float, y1: float) -> dict[str, list[dict]]:
    """The files of each sheet of a box, newest first: every flight for fi:mml-laser, that year's for fi:mml-laser:<year>.
    A campaign's file is cut to its own flight block, so one flight may hold only part of a sheet; the others fill it."""
    parts = dataset.split(":")
    if len(parts) == 3 and not parts[2].isdigit():
        raise ValueError(f"{dataset!r} is not a Finnish laser dataset. Use an id from find_data, such as fi:mml-laser.")
    year = int(parts[2]) if len(parts) == 3 else None
    index, out = laser_index(), {}
    for sheet in sheets_for_box(x0, y0, x1, y1):
        flights = [f for f in index.get(sheet, []) if year is None or f["year"] == year]
        if flights:
            out[sheet] = sorted(flights, key=lambda f: (f["year"], f["project"]), reverse=True)
    return out


def laser_files(dataset: str, x0: float, y0: float, x1: float, y1: float) -> list[dict]:
    """The Kapsi files to download for a dataset id and a box in EPSG 3067: by sheet, each sheet's newest flight first."""
    return [f for _, flights in sorted(_flights(dataset, x0, y0, x1, y1).items()) for f in flights]


def laser_urls(dataset: str, x0: float, y0: float, x1: float, y1: float) -> list[str]:
    return [f["url"] for f in laser_files(dataset, x0, y0, x1, y1)]


def merge_flights(parts: list[tuple], cell: float = 5.0) -> tuple:
    """Join the points of several flights, (year, x, y, z, cls) each: the newest year's points are all kept, and an older
    year's only in cells of `cell` metres that no newer year has points in. Files of the same year are kept together."""
    import numpy as np
    keep, taken = [], set()
    for year in sorted({p[0] for p in parts}, reverse=True):
        group = [p for p in parts if p[0] == year and len(p[1])]
        if not group:
            continue
        x, y, z, cls = (np.concatenate([p[i] for p in group]) for i in range(1, 5))
        cells = np.floor(x / cell).astype(np.int64) * 1_000_003 + np.floor(y / cell).astype(np.int64)
        fresh = ~np.isin(cells, np.fromiter(taken, np.int64, len(taken))) if taken else np.ones(len(x), bool)
        keep.append((x[fresh], y[fresh], z[fresh], cls[fresh]))
        taken.update(np.unique(cells).tolist())
    if not keep:
        return np.empty(0), np.empty(0), np.empty(0, np.float32), np.empty(0, np.uint8)
    return tuple(np.concatenate([k[i] for k in keep]) for i in range(4))


def laser_choices(x0: float, y0: float, x1: float, y1: float) -> list[dict]:
    """What can be fetched over a box: fi:mml-laser (each sheet from its newest flight), then fi:mml-laser:<year> for
    each year of a sheet flown more than once, newest first. Empty when no sheet of the box was flown."""
    box, area = (x0, y0, x1, y1), max((x1 - x0) * (y1 - y0), 1e-9)
    newest = _flights("fi:mml-laser", *box)
    if not newest:
        return []

    def describe(dataset: str, chosen: dict[str, list[dict]]) -> dict:
        lead = [flights[0] for flights in chosen.values()]  # the flight each sheet is mostly made of
        return {"id": dataset, "years": sorted({f["year"] for f in lead}),
                "projects": sorted({f["project"] for f in lead}), "sheets": sorted(chosen),
                "covered_share": round(sum(_overlap(box, sheet_bounds(s)) for s in chosen) / area, 2)}

    out = [describe("fi:mml-laser", newest)]
    index = laser_index()
    again = sorted({f["year"] for s in newest for f in index[s] if len(index[s]) > 1}, reverse=True)
    out += [describe(f"fi:mml-laser:{y}", _flights(f"fi:mml-laser:{y}", *box)) for y in again]
    return out


# --------------------------------------------------------------- laser files on this computer

# MML sells laser points at 5 per square metre, as files: a person keeps them in one folder, chosen once, and every
# project that overlaps them uses them. Each file is known by the extent in its own header, so a renamed file still
# counts. The open 0.5 p sheets Dighouse has downloaded are listed from its download cache by their sheet names.

_SHEET = re.compile(r"^[K-X]\d{4}[A-H][1-4]$")


def _settings_file() -> Path:
    from . import system
    return system.support_dir() / "finland.json"


def own_folder() -> Path | None:
    """The folder of the person's own 5 p laser files, if one was chosen."""
    try:
        folder = json.loads(_settings_file().read_text()).get("laser_folder")
    except (OSError, ValueError):
        return None
    return Path(folder) if folder else None


def set_own_folder(folder: str | None) -> None:
    """Choose the folder of 5 p files, or forget it (None)."""
    f = _settings_file()
    try:
        settings = json.loads(f.read_text())
    except (OSError, ValueError):
        settings = {}
    if folder:
        settings["laser_folder"] = str(Path(folder).expanduser())
    else:
        settings.pop("laser_folder", None)
    f.parent.mkdir(parents=True, exist_ok=True)
    f.write_text(json.dumps(settings, indent=1))


def _on_the_grid(box: list[float]) -> bool:
    try:
        sheet_name((box[0] + box[2]) / 2, (box[1] + box[3]) / 2)
    except ValueError:
        return False
    return -200_000 < box[0] and box[2] < 1_000_000


# The grid the files are read in: ETRS-TM35FIN, and the UTM zone 35 grids it equals. Another grid (UTM 34, the old
# KKJ zones) has numbers that can look Finnish, so a file in one is left out rather than placed kilometres off.
FINNISH_GRIDS = {3067, 25835, 32635}


def _horizontal_epsg(crs) -> int | None:
    if crs is None:
        return None
    if crs.is_compound and crs.sub_crs_list:
        crs = crs.sub_crs_list[0]
    try:
        return crs.to_epsg()
    except Exception:
        return None


def _read_header(path: Path) -> dict | None:
    """A file's entry from its header alone, or None if it cannot be used (not LAS, no coordinate system, off the
    Finnish grid)."""
    import laspy
    try:
        with laspy.open(path) as reader:
            h = reader.header
            crs = h.parse_crs()
            box = [float(h.x_min), float(h.y_min), float(h.x_max), float(h.y_max)]
            count = int(h.point_count)
            made = h.creation_date
    except Exception:  # a file that is not LAS or LAZ, or a broken one
        return None
    if _horizontal_epsg(crs) not in FINNISH_GRIDS or not _on_the_grid(box):
        return None
    area = max((box[2] - box[0]) * (box[3] - box[1]), 1.0)
    return {"kind": "5p", "file": str(path), "sheet": sheet_name((box[0] + box[2]) / 2, (box[1] + box[3]) / 2),
            "box": box, "points_per_m2": round(count / area, 2), "year": made.year if made else None}


def own_files() -> dict:
    """The person's 5 p files: each with its sheet, extent (EPSG 3067), density and year. Headers are read once and
    kept by path, size and time in the cache, so a large folder is listed quickly the next time."""
    from . import sources
    folder = own_folder()
    out = {"folder": str(folder) if folder else None, "folder_missing": False, "files": [], "skipped": 0}
    if folder is None:
        return out
    if not folder.is_dir():
        out["folder_missing"] = True
        return out
    index_file = sources.cache_dir() / "finland-own.json"
    try:
        index = json.loads(index_file.read_text())
    except (OSError, ValueError):
        index = {}
    fresh = {}
    for path in sorted(p for p in folder.rglob("*") if p.suffix.lower() in (".las", ".laz") and p.is_file()):
        st = path.stat()
        known = index.get(str(path))
        if known and known["size"] == st.st_size and known["mtime"] == st.st_mtime:
            entry = known["entry"]
        else:
            entry = _read_header(path)
        fresh[str(path)] = {"size": st.st_size, "mtime": st.st_mtime, "entry": entry}
        if entry is None:
            out["skipped"] += 1
        else:
            out["files"].append(entry)
    index_file.parent.mkdir(parents=True, exist_ok=True)
    index_file.write_text(json.dumps(fresh))
    return out


def downloaded_files() -> list[dict]:
    """The open 0.5 p sheets in Dighouse's download cache, each with its sheet's extent."""
    from . import sources
    out = []
    for path in sorted((sources.cache_dir() / "files").glob("*/*")):
        name = path.stem.upper()
        if path.suffix.lower() in (".las", ".laz") and _SHEET.match(name):
            out.append({"kind": "0.5p", "file": str(path), "sheet": name, "box": list(sheet_bounds(name)),
                        "points_per_m2": None, "year": None})
    return out


def covered_share(boxes: list[list[float]], x0: float, y0: float, x1: float, y1: float, step: float = 10.0) -> float:
    """The share of a box (EPSG 3067) that lies inside any of the given boxes, sampled every `step` metres."""
    import numpy as np
    xs = np.arange(x0 + step / 2, x1, step) if x1 - x0 > step else np.array([(x0 + x1) / 2])
    ys = np.arange(y0 + step / 2, y1, step) if y1 - y0 > step else np.array([(y0 + y1) / 2])
    gx, gy = np.meshgrid(xs, ys)
    inside = np.zeros(gx.shape, bool)
    for b in boxes:
        inside |= (gx >= b[0]) & (gx <= b[2]) & (gy >= b[1]) & (gy <= b[3])
    return float(inside.mean())


def own_overlapping(x0: float, y0: float, x1: float, y1: float) -> list[dict]:
    """The person's 5 p files that overlap a box (EPSG 3067)."""
    return [f for f in own_files()["files"] if f["box"][0] < x1 and f["box"][2] > x0 and f["box"][1] < y1 and f["box"][3] > y0]
