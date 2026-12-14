"""Finland: the TM35 map-sheet grid, the National Land Survey's open ground model and laser points (through the Kapsi
mirror), Museovirasto's register, who to tell, and the Finnish blind test. Offline: no network."""

from dighouse import finland, national

KAPSI_DEM = "https://kartat.kapsi.fi/files/korkeusmalli/hila_2m/etrs-tm35fin-n2000"


def test_tm35_round_trip():
    assert finland.sheet_name(243500, 6715500) == "L3413C1"
    assert finland.sheet_bounds("L3413C1") == (242000, 6714000, 245000, 6717000)
    for name in ("L3413C1", "L3142E1", "L3144F4", "L3324D2", "Q5243A3"):
        x0, y0, x1, y1 = finland.sheet_bounds(name)
        assert finland.sheet_name(x0 + 1, y0 + 1) == name
        assert finland.sheet_name(x1 - 1, y1 - 1) == name
    assert finland.sheet_name(243500, 6715500, 10000) == "L3413C"
    assert finland.sheet_bounds("L3413C") == (242000, 6714000, 248000, 6720000)


def test_sheets_for_box_at_both_levels():
    assert finland.sheets_for_box(242100, 6714100, 248500, 6716000, 10000) == ["L3413C", "L3413E"]
    assert finland.sheets_for_box(242100, 6714100, 244900, 6716900) == ["L3413C1"]
    assert finland.sheets_for_box(242100, 6714100, 245100, 6716900) == ["L3413C1", "L3413C3"]


def test_dem_sheets_cover_box():
    urls = national.NATIONAL["fi:mml-dem-2m"]["sheets"](242100, 6714100, 248500, 6716000)
    assert urls == [f"{KAPSI_DEM}/L3/L34/L3413C.tif", f"{KAPSI_DEM}/L3/L34/L3413E.tif"]


def test_finland_is_found():
    ids = [d["id"] for d in national.find([22.27, 60.44, 22.30, 60.46])]
    assert "fi:mml-dem-2m" in ids


def test_aland_is_told_apart():
    assert finland.in_aland(19.95, 60.10)        # Mariehamn
    assert not finland.in_aland(22.28, 60.45)    # Turku
    assert not finland.in_aland(21.45, 60.85)    # Uusikaupunki, on the mainland coast


# ------------------------------------------------------------------ laser points

LASER = "https://kartat.kapsi.fi/files/laser/automaattinen"
SMALL_INDEX = {   # sheet L3413C1 flown in 2019 and 2022, its eastern neighbour L3413C3 in 2023 only
    "L3413C1": [{"year": 2019, "project": "2019/A_kesa/1", "url": f"{LASER}/2019/A_kesa/1/L3413C1.laz", "size": 5},
                {"year": 2022, "project": "2022/B_kesa/Harvennettu", "url": f"{LASER}/2022/B_kesa/Harvennettu/L3413C1.laz", "size": 3}],
    "L3413C3": [{"year": 2023, "project": "2023/C_kesa/Harvennettu", "url": f"{LASER}/2023/C_kesa/Harvennettu/L3413C3.laz", "size": 3}],
}
ACROSS = (244000, 6715000, 246000, 6716000)     # half on L3413C1, half on L3413C3
HALF_OUT = (245500, 6716500, 246500, 6717500)   # half on L3413C3, half on L3413C4, which is not in the index


def test_box_across_campaigns_merges_newest(monkeypatch):
    monkeypatch.setattr(finland, "laser_index", lambda: SMALL_INDEX)
    assert finland.laser_urls("fi:mml-laser", *ACROSS) == [SMALL_INDEX["L3413C1"][1]["url"], SMALL_INDEX["L3413C1"][0]["url"],
                                                          SMALL_INDEX["L3413C3"][0]["url"]]
    choices = finland.laser_choices(*ACROSS)
    assert choices[0]["id"] == "fi:mml-laser" and choices[0]["covered_share"] == 1.0
    assert choices[0]["years"] == [2022, 2023]
    assert "fi:mml-laser:2019" in [c["id"] for c in choices]
    assert finland.laser_choices(*HALF_OUT)[0]["covered_share"] == 0.5


def test_year_choice_only_that_year(monkeypatch):
    monkeypatch.setattr(finland, "laser_index", lambda: SMALL_INDEX)
    assert finland.laser_urls("fi:mml-laser:2019", *ACROSS) == [SMALL_INDEX["L3413C1"][0]["url"]]
    assert finland.laser_choices(4_000_000, 6715000, 4_001_000, 6716000) == []


def test_packaged_index_loads():
    index = finland.laser_index()
    assert len(index) > 30_000
    assert all(x["url"].startswith(LASER) and x["url"].lower().endswith("l3324d2.laz") for x in index["L3324D2"])
    assert any(x["url"].endswith("/x4332h2.laz") for x in index["X4332H2"])   # a sheet whose file name is lower case


def test_finnish_laser_is_listed_in_find_data(monkeypatch):
    from dighouse import sources
    monkeypatch.setattr(finland, "laser_index", lambda: SMALL_INDEX)
    lon0, lat0 = sources.to_lonlat(3067, ACROSS[0], ACROSS[1])
    lon1, lat1 = sources.to_lonlat(3067, ACROSS[2], ACROSS[3])
    found = sources._find_finland([float(lon0), float(lat0), float(lon1), float(lat1)])
    assert found[0]["id"] == "fi:mml-laser" and "MML" in found[0]["source"]
    assert sources._find_finland([-89.5, 18.5, -89.4, 18.6]) == []


def test_thin_points_warn_resolution():
    from dighouse import terrain
    note = terrain.resolution_note(0.44)
    assert "0.44" in note and "not resolved" in note and "3 m" in note
    assert terrain.resolution_note(6.0) is None
    assert terrain.resolution_note(None) is None


def test_thin_fetch_says_what_it_cannot_show(tmp_path, monkeypatch):
    import numpy as np
    from dighouse import server, sources
    box = [22.2750, 60.4400, 22.2790, 60.4420]
    x0, y0, x1, y1 = sources.project_bbox(box, 3067)
    rng = np.random.default_rng(2)
    n = int((x1 - x0) * (y1 - y0) * 0.44)
    pts = sources.Points(rng.uniform(x0, x1, n), rng.uniform(y0, y1, n), np.full(n, 20.0, np.float32), np.full(n, 2, np.uint8), 3067)
    monkeypatch.setattr(sources, "fetch_points", lambda dataset, bbox, spacing=0.35: (pts, {"files": ["thin"]}))
    root = str(tmp_path / "thin")
    server.init_project(root, "Thin", "How thin?", *box)
    got = server.fetch_terrain(root, "fi:mml-laser", *box)
    assert any("not resolved" in w for w in got["warnings"])


def test_index_rebuild_reads_a_kapsi_listing():
    import importlib.util
    from pathlib import Path
    spec = importlib.util.spec_from_file_location("fi_laser_index", Path(__file__).parents[1] / "scripts" / "fi_laser_index.py")
    script = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(script)
    page = ('<a href="../">../</a>\n<a href="Harvennettu/">Harvennettu/</a>      15-Dec-2025 00:07       -\n'
            '<a href="L3413C1.laz">L3413C1.laz</a>      21-Jun-2023 00:57   31446720\n'
            '<a href="x4332h2.laz">x4332h2.laz</a>      26-Jun-2023 21:45   548761\n')
    assert script.listing(page) == (["Harvennettu/"], [("L3413C1", 31446720), ("x4332h2", 548761)])


# ------------------------------------------------------------------ the register and who to tell

SAMPLE_BOX = [19.98, 61.995, 20.02, 62.01]   # the sample sites moved out to sea by a fixed offset (no real places)


def _serve_fixture(monkeypatch):
    import json
    from pathlib import Path
    from dighouse import discover
    sample = json.loads((Path(__file__).parent / "fixtures" / "museovirasto_sample.json").read_text(encoding="utf-8"))
    asked = []

    def fake(url, layer, bbox, kinds=("Point",)):
        asked.append(layer)
        return [f for f in sample[layer] if f["geometry"]["type"] in kinds]
    monkeypatch.setattr(discover, "_wfs_points", fake)
    return asked


def test_finnish_register_dedups_layers(monkeypatch):
    from dighouse import discover
    asked = _serve_fixture(monkeypatch)
    sites = discover._finnish_sites(SAMPLE_BOX)
    assert len(asked) == 4
    names = sorted(s["name"] for s in sites)
    # Vartiovuoren hautausmaa is in both the point and the area layer: counted once, as its point
    assert [n.split(" (")[0] for n in names] == ["Ryssänmäki", "Vartiovuoren hautausmaa"]
    cemetery = next(s for s in sites if s["name"].startswith("Vartiovuoren"))
    assert "hautausmaat" in cemetery["name"] and "ring" in cemetery   # its area outline is kept on the point
    assert cemetery["record"] == "https://www.kyppi.fi/to.aspx?id=112.1000019563"
    assert "ring" in next(s for s in sites if s["name"].startswith("Ryssänmäki"))
    assert all(s["source"] == "Muinaisjäännösrekisteri (Museovirasto)" for s in sites)


def test_finnish_register_keeps_only_the_box(monkeypatch):
    """The register's server answers a box with sites well outside it; only those inside are kept."""
    from dighouse import discover
    _serve_fixture(monkeypatch)
    for s in discover._finnish_sites(SAMPLE_BOX):
        assert SAMPLE_BOX[0] <= s["lon"] <= SAMPLE_BOX[2] and SAMPLE_BOX[1] - 0.002 <= s["lat"] <= SAMPLE_BOX[3] + 0.002


def test_turku_has_the_register():
    from dighouse import authorities, discover
    assert [r["country"] for r in discover.covering_registers(22.28, 60.45)] == ["Finland"]
    told = authorities.who_to_tell(22.28, 60.45)
    assert told["country"] == "Finland" and "vastuumuseo" in told["tell"] and "museovirasto.fi" in told["link"]


def test_aland_has_no_finnish_register():
    from dighouse import authorities, discover
    assert discover.covering_registers(19.95, 60.10) == []
    assert "Muinaisjäännösrekisteri (Museovirasto)" not in discover._answered([], [19.90, 60.08, 20.00, 60.12])
    assert "Muinaisjäännösrekisteri (Museovirasto)" in discover._answered([], SAMPLE_BOX)
    told = authorities.who_to_tell(19.95, 60.10)
    assert "Åland" in told["tell"] and "Museovirasto" not in told["tell"]


# ------------------------------------------------------------------ the Finnish blind test

def test_finnish_calibration_site():
    from dighouse import answers
    finnish = [k for k in answers.keys() if k.get("prefix") == "fi"]
    assert len(finnish) == 1 and sum(f["expect"] for f in finnish[0]["features"]) >= 5
    for dataset in ("fi:mml-laser", "fi:mml-dem-2m"):
        got = answers.calibration_site([22.27, 60.44, 22.30, 60.46], dataset)
        assert got["site"] == finnish[0]["id"] and got["same_source"] is True


def test_key_script_example_is_the_published_site():
    """The script's usage example names the published test site, never another place."""
    import json
    import re
    from pathlib import Path
    root = Path(__file__).parents[1]
    text = (root / "scripts" / "fi_keys.py").read_text(encoding="utf-8")
    w, s, e, n = json.loads((root / "src" / "dighouse" / "keys" / "fi-paltta.json").read_text(encoding="utf-8"))["box"]
    pairs = [(float(a), float(b)) for a, b in re.findall(r"\b(\d{2}\.\d{3,})\s+(\d{2}\.\d{3,})\b", text)]
    assert pairs and all(w <= lon <= e and s <= lat <= n for lon, lat in pairs)


def test_flights_fill_each_other_at_campaign_edges():
    """A sheet's newest flight may cover only part of it (campaign files are cut to their flight block): an older or
    same-year flight fills the rest, and never adds points where the newer one has them."""
    import numpy as np
    newer = (2025, np.array([0.0, 4.0, 12.0]), np.array([0.0, 4.0, 1.0]), np.zeros(3, np.float32), np.full(3, 2, np.uint8))
    older = (2019, np.array([1.0, 30.0, 31.0]), np.array([1.0, 1.0, 2.0]), np.ones(3, np.float32), np.full(3, 2, np.uint8))
    x, y, z, cls = finland.merge_flights([older, newer], cell=10.0)
    assert sorted(x.tolist()) == [0.0, 4.0, 12.0, 30.0, 31.0]   # the 2019 point at (1, 1) lies in a cell 2025 covers
    assert z[x == 30.0][0] == 1.0


def test_an_overpass_server_that_answers_with_a_page_counts_as_down(monkeypatch):
    """A broken Overpass server can answer 200 with an HTML error page (overpass.private.coffee in December 2026, its
    database missing). That is a server that is down, not a crash: the check goes on to OpenStreetMap's map service."""
    import json as _json
    from dighouse import checks

    class Page:
        status_code = 200
        text = "<html>Error: runtime error: open64: No such file or directory</html>"

        def json(self):
            return _json.loads(self.text)

    class Square:
        status_code = 200

        def json(self):
            return {"elements": [{"type": "node", "id": 1, "lon": 0.0001, "lat": 0.0001, "tags": {"man_made": "mast"}}]}

    monkeypatch.setattr(checks, "_boxes", {})
    monkeypatch.setattr(checks, "_overpass_back", 0.0)
    monkeypatch.setattr(checks._client, "post", lambda *a, **k: Page())
    monkeypatch.setattr(checks._client, "get", lambda *a, **k: Square())
    got = checks.modern_features(0.0, 0.0, 150)
    assert got["asked"] == "OpenStreetMap's map service" and got["structures"] == ["mast"]
