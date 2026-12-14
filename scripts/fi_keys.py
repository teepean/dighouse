"""Build a Finnish blind-test answer key from Museovirasto's register (Muinaisjäännösrekisteri).

A test area is a box about 0.8 km across around a place where the register lists earthworks one by one (burial cairns,
clearance cairns, charcoal kilns, pits, walls). Every register record inside the box goes into the key; those a lidar
search can see are counted, the rest (dwelling sites, find spots, cup stones, wrecks) are kept and not counted.

    uv run python scripts/fi_keys.py fi-paltta "Paltta cairns" "Salo, Finland" 23.14612 60.40738

The register lists a cemetery of many cairns as one record at some sites (Sammallahdenmäki), so choose places where it
lists the cairns one by one. The key holds coordinates, so it lives with the tools' own data, never in a project.
"""

from __future__ import annotations

import datetime as dt
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "src"))
sys.path.insert(0, str(HERE))
from dighouse import discover  # noqa: E402
from register_keys import box_around, inside_box, OUT  # noqa: E402

# Kinds a lidar ground model can show: raised or sunken stone and earth works.
SEEN = re.compile(r"röykkiö|roykkio|raunio|kiviaita|kiviaidat|hiilimiil|tervahaud|pyyntikuop|kuopat|linnavuor|"
                  r"vallit|valli|asumuspohj|talonpohj|kellari|latomu|kivikeh|hautakump|kummel", re.I)
SIZE_M = {"hautaröykkiö": 10, "röykkiö": 8, "hiilimiil": 12, "tervahaud": 15, "kuop": 6}


def feature(i: int, site: dict) -> dict:
    words = site["name"]
    counted = bool(SEEN.search(words))
    size = next((v for k, v in SIZE_M.items() if k in words.lower()), 15)
    f = {"id": f"FI-{i:02d}", "what": site["name"][:80], "expect": counted, "source": f"{site['source']}: {site.get('record', '')}"}
    if site.get("ring"):
        return {**f, "kind": "work", "area": True, "lines": [[[round(x, 6), round(y, 6)] for x, y in site["ring"]]]}
    return {**f, "kind": "point", "lon": round(site["lon"], 6), "lat": round(site["lat"], 6), "size_m": size,
            "note": f"The register gives no size; {size} m is assumed, usual for this kind here."}


def build(kid: str, name: str, place: str, lon: float, lat: float) -> dict:
    box = box_around(lon, lat)
    sites = [x for x in (inside_box(s, box) for s in discover._finnish_sites(box)) if x]
    feats = [feature(i, s) for i, s in enumerate(sorted(sites, key=lambda s: (-s["lat"], s["lon"])), 1)]
    return {"id": kid, "name": name, "place": place, "data": "MML lidar, Finland (open 0.5 points per square metre, or the 2 m model)",
            "prefix": "fi", "box": box, "coverage": "register",
            "published": ("Museovirasto's register of ancient monuments (Muinaisjäännösrekisteri): every record in the area. "
                          "It lists these cairns one by one but gives no sizes. Built "
                          f"{dt.date.today().isoformat()} by scripts/fi_keys.py."),
            "sources": [{"cite": "Finnish Heritage Agency (Museovirasto), Muinaisjäännösrekisteri, CC BY 4.0",
                         "link": "https://www.kyppi.fi"}],
            "features": feats}


def main() -> None:
    kid, name, place, lon, lat = sys.argv[1], sys.argv[2], sys.argv[3], float(sys.argv[4]), float(sys.argv[5])
    k = build(kid, name, place, lon, lat)
    counted = sum(f["expect"] for f in k["features"])
    print(f"{kid}: {len(k['features'])} records, {counted} counted")
    for f in k["features"]:
        print(" ", f["id"], "counted" if f["expect"] else "kept   ", f["what"])
    if counted < 5:
        print("Fewer than 5 counted features: not written.")
        return
    (OUT / f"{kid}.json").write_text(json.dumps(k, ensure_ascii=False, indent=1) + "\n", encoding="utf-8")
    print("written", OUT / f"{kid}.json")


if __name__ == "__main__":
    main()
