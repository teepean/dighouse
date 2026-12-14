"""Finland against the real services: MML's ground model and laser points on the Kapsi mirror, and Museovirasto's register,
at Koroinen (Turku), a published medieval bishop's seat. Run with: uv run pytest -m live tests/test_finland_live.py"""

import numpy as np
import pytest

from dighouse import discover, national, sources

pytestmark = pytest.mark.live

KOROINEN = [22.2865, 60.4652, 22.2915, 60.4677]   # about 280 m across


def test_the_2m_model_reads_koroinen():
    dtm, outside, *_, epsg, how = national.fetch_dtm("fi:mml-dem-2m", KOROINEN)
    assert epsg == 3067 and not outside.any()
    assert -1 < np.nanmin(dtm) and 5 < np.nanmax(dtm) < 30   # the Aurajoki at about 0 m, the point at 10 to 13 m
    assert "National Land Survey of Finland" in how["citation"]


def test_the_laser_points_read_koroinen():
    pts, info = sources.fetch_points("fi:mml-laser", KOROINEN)
    assert pts.epsg == 3067 and len(pts) > 10_000
    assert pts.ground.sum() > 5_000
    assert info["files"] and info["collected"]


def test_the_register_knows_koroinen():
    names = [s["name"] for s in discover._finnish_sites(KOROINEN)]
    assert any(n.startswith("Koroistenniemi") for n in names)
