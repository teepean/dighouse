"""Finland: the person's own folder of 5 p laser files, and the 0.5 p sheets already downloaded, listed by extent.

The files here are made up and lie in the open sea south of Utö (EPSG 3067), so no real place is named."""

from pathlib import Path

import laspy
import numpy as np
import pytest

from dighouse import finland, sources, system

SEA_E, SEA_N = 200_000.0, 6_600_000.0


def laz(path: Path, x0=SEA_E, y0=SEA_N, side=1000.0, count=5000, crs=True, north=None, epsg=3067, width=None):
    """A small LAZ file of `count` points over a square (or `width` by `side`), with EPSG 3067 unless told otherwise."""
    header = laspy.LasHeader(point_format=1, version="1.2")
    header.offsets = [x0, north or y0, 0]
    header.scales = [0.01, 0.01, 0.01]
    if crs:
        from pyproj import CRS
        header.add_crs(CRS.from_epsg(epsg))
    data = laspy.LasData(header)
    rng = np.random.default_rng(1)
    data.x = x0 + rng.uniform(0, width or side, count)
    data.y = (north or y0) + rng.uniform(0, side, count)
    data.z = rng.uniform(0, 5, count)
    data.classification = np.full(count, 2, np.uint8)
    path.parent.mkdir(parents=True, exist_ok=True)
    data.write(path)
    return path


@pytest.fixture
def home(monkeypatch, tmp_path):
    monkeypatch.setattr(system, "support_dir", lambda: tmp_path / "support")
    monkeypatch.setenv("DIGHOUSE_CACHE", str(tmp_path / "cache"))   # each test its own download cache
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


# ----------------------------------------------------------------- using them

def lonlat_box(x0, y0, x1, y1):
    from pyproj import Transformer
    t = Transformer.from_crs(3067, 4326, always_xy=True)
    (w, e), (s, n) = t.transform([x0, x1], [y0, y1])
    return [w, s, e, n]


@pytest.fixture
def own(home):
    """A 5 p file over the western half of a 200 m box, and the box in lon/lat."""
    laz(home / "fivep" / "west.laz", side=100, count=50_000)
    laz(home / "fivep" / "west2.laz", y0=SEA_N + 100, side=100, count=50_000)
    finland.set_own_folder(str(home / "fivep"))
    return lonlat_box(SEA_E + 5, SEA_N + 5, SEA_E + 195, SEA_N + 195)


def test_own_5p_is_offered_first_where_it_overlaps(own):
    rows = [r for r in sources.find_data(own) if r.get("id")]
    assert rows[0]["id"] == "fi:own-5p"
    assert 0.4 < rows[0]["covered_share"] < 0.6
    far = lonlat_box(SEA_E + 5000, SEA_N + 5000, SEA_E + 5200, SEA_N + 5200)
    assert all(r.get("id") != "fi:own-5p" for r in sources.find_data(far))


def test_own_5p_is_filled_with_half(own, home, monkeypatch):
    half = laz(home / "kapsi" / "L1111A1.laz", side=200, count=20_000)   # 0.5 p over the whole box
    monkeypatch.setattr(finland, "laser_files", lambda dataset, *box: [{"url": "https://x/L1111A1.laz", "year": 2020}])
    monkeypatch.setattr(sources, "_download", lambda url: half)
    pts, info = sources.fetch_points("fi:own-5p", own)
    assert info["densities"]["5p"] == ["west.laz", "west2.laz"] and info["densities"]["0.5p"] == ["L1111A1.laz"]
    east = pts.x > SEA_E + 110
    assert east.any() and (~east).sum() > 10 * east.sum()   # the dense half is the west


def test_no_half_download_when_own_covers_all(own, monkeypatch):
    monkeypatch.setattr(sources, "_download", lambda url: pytest.fail("downloaded 0.5 p under 5 p"))
    inside = lonlat_box(SEA_E + 10, SEA_N + 10, SEA_E + 90, SEA_N + 190)
    pts, info = sources.fetch_points("fi:own-5p", inside)
    assert len(pts.x) > 1000 and info["densities"]["0.5p"] == []


def test_own_5p_is_read_again_when_the_folder_changes(own, home):
    inside = lonlat_box(SEA_E + 10, SEA_N + 10, SEA_E + 90, SEA_N + 90)
    first, _ = sources.fetch_points("fi:own-5p", inside)
    laz(home / "fivep" / "west.laz", side=100, count=10_000)
    again, _ = sources.fetch_points("fi:own-5p", inside)
    assert len(again.x) < len(first.x)


def test_local_laser_tool_gives_rings_in_lonlat(own, monkeypatch):
    from dighouse import server
    got = server.finnish_local_laser()
    assert len(got["five"]) == 2 and got["half"] == []
    ring = got["five"][0]["ring"]
    assert len(ring) == 5 and ring[0] == ring[-1]
    assert 21 < ring[0][0] < 22 and 59 < ring[0][1] < 60   # open sea south of Utö


def test_folder_tool_sets_reads_and_forgets(home):
    from dighouse import server
    laz(home / "fivep" / "a.laz")
    assert server.finnish_laser_folder()["folder"] is None
    got = server.finnish_laser_folder(str(home / "fivep"))
    assert got["files"] == 1 and got["sheets"] == 1 and got["skipped"] == 0
    assert server.finnish_laser_folder()["folder"] == str(home / "fivep")
    assert server.finnish_laser_folder("-")["folder"] is None


def test_files_in_another_grid_are_left_out(home):
    """UTM 34 numbers can look like Finnish ones; read as EPSG 3067 they would land tens of kilometres off."""
    laz(home / "fivep" / "utm34.laz", epsg=25834)
    laz(home / "fivep" / "good.laz")
    finland.set_own_folder(str(home / "fivep"))
    listed = finland.own_files()
    assert [Path(f["file"]).name for f in listed["files"]] == ["good.laz"] and listed["skipped"] == 1


def test_a_file_whose_points_do_not_fill_its_box_is_filled_with_half(home, monkeypatch):
    """The header's box can be wider than its points (a file clipped to a flight block): 0.5 p fills where it has none."""
    path = home / "fivep" / "ragged.laz"
    laz(path, side=200, width=100, count=100_000)          # points over the western half only
    import laspy as lp
    data = lp.read(path)                                    # one point at the far east stretches the header's box
    data.x[0], data.y[0] = SEA_E + 199.5, SEA_N + 199.5
    data.write(path)
    finland.set_own_folder(str(home / "fivep"))
    half = laz(home / "kapsi" / "L1111A1.laz", side=200, count=20_000)
    monkeypatch.setattr(finland, "laser_files", lambda dataset, *box: [{"url": "https://x/L1111A1.laz", "year": 2020}])
    monkeypatch.setattr(sources, "_download", lambda url: half)
    box = lonlat_box(SEA_E + 20, SEA_N + 20, SEA_E + 180, SEA_N + 180)   # inside the header's box, even projected
    assert finland.covered_share([finland.own_files()["files"][0]["box"]], *sources.project_bbox(box, 3067)) > 0.999
    pts, info = sources.fetch_points("fi:own-5p", box)
    assert info["densities"]["0.5p"] == ["L1111A1.laz"]
    assert (pts.x > SEA_E + 120).sum() > 100
