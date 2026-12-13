"""Finland: the person's own folder of 5 p laser files, and the 0.5 p sheets already downloaded, listed by extent.

The files here are made up and lie at sea, south-west of Åland (EPSG 3067), so no real place is named."""

from pathlib import Path

import laspy
import numpy as np
import pytest

from dighouse import finland, sources, system

SEA_E, SEA_N = 200_000.0, 6_600_000.0


def laz(path: Path, x0=SEA_E, y0=SEA_N, side=1000.0, count=5000, crs=True, north=None):
    """A small LAZ file of `count` points over a square, with EPSG 3067 unless crs is False."""
    header = laspy.LasHeader(point_format=1, version="1.2")
    header.offsets = [x0, north or y0, 0]
    header.scales = [0.01, 0.01, 0.01]
    if crs:
        from pyproj import CRS
        header.add_crs(CRS.from_epsg(3067))
    data = laspy.LasData(header)
    rng = np.random.default_rng(1)
    data.x = x0 + rng.uniform(0, side, count)
    data.y = (north or y0) + rng.uniform(0, side, count)
    data.z = rng.uniform(0, 5, count)
    data.classification = np.full(count, 2, np.uint8)
    path.parent.mkdir(parents=True, exist_ok=True)
    data.write(path)
    return path


@pytest.fixture
def home(monkeypatch, tmp_path):
    monkeypatch.setattr(system, "support_dir", lambda: tmp_path / "support")
    (tmp_path / "support").mkdir()
    return tmp_path


def test_set_and_read_the_folder(home):
    assert finland.own_folder() is None
    finland.set_own_folder(str(home / "fivep"))
    assert finland.own_folder() == home / "fivep"
    finland.set_own_folder(None)
    assert finland.own_folder() is None


def test_own_files_list_each_file_with_its_sheet_and_density(home):
    laz(home / "fivep" / "a.laz", side=100, count=50_000)   # 5 points a square metre
    finland.set_own_folder(str(home / "fivep"))
    listed = finland.own_files()
    assert listed["folder_missing"] is False and listed["skipped"] == 0
    (f,) = listed["files"]
    assert f["kind"] == "5p"
    assert f["sheet"] == finland.sheet_name(SEA_E + 50, SEA_N + 50)
    assert f["points_per_m2"] == pytest.approx(5.0, rel=0.05)
    assert f["box"][0] == pytest.approx(SEA_E, abs=2) and f["box"][3] == pytest.approx(SEA_N + 100, abs=2)


def test_own_index_reads_each_file_once(home, monkeypatch):
    for i in range(3):
        laz(home / "fivep" / f"{i}.laz", x0=SEA_E + i * 1000)
    finland.set_own_folder(str(home / "fivep"))
    assert len(finland.own_files()["files"]) == 3
    opened = []
    real = laspy.open
    monkeypatch.setattr(laspy, "open", lambda *a, **k: opened.append(a) or real(*a, **k))
    assert len(finland.own_files()["files"]) == 3
    assert opened == []


def test_own_files_skip_what_they_cannot_read(home):
    (home / "fivep").mkdir()
    (home / "fivep" / "notes.laz").write_text("not a laser file")
    laz(home / "fivep" / "nocrs.laz", crs=False)
    laz(home / "fivep" / "good.laz")
    finland.set_own_folder(str(home / "fivep"))
    listed = finland.own_files()
    assert listed["skipped"] == 2
    assert [Path(f["file"]).name for f in listed["files"]] == ["good.laz"]


def test_a_missing_folder_falls_back(home):
    finland.set_own_folder(str(home / "gone"))
    listed = finland.own_files()
    assert listed["folder_missing"] is True and listed["files"] == []


def test_files_off_the_grid_are_left_out(home):
    laz(home / "fivep" / "far.laz", north=9_000_000)
    finland.set_own_folder(str(home / "fivep"))
    listed = finland.own_files()
    assert listed["files"] == [] and listed["skipped"] == 1


def test_downloaded_sheets_are_named_from_the_cache(home):
    files = sources.cache_dir() / "files"
    for folder, name in (("abc", "L3344A3.laz"), ("def", "x4332h2.laz"), ("ghi", "foo.laz")):
        (files / folder).mkdir(parents=True, exist_ok=True)
        (files / folder / name).write_bytes(b"")
    got = sorted(finland.downloaded_files(), key=lambda f: f["sheet"])
    assert [f["sheet"] for f in got] == ["L3344A3", "X4332H2"]
    assert all(f["kind"] == "0.5p" for f in got)
    assert got[0]["box"] == list(finland.sheet_bounds("L3344A3"))
