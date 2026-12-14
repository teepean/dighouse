// The map on New project, drawn with MapLibre over OpenFreeMap's tiles. The app sends what to draw, in the
// colours of the look; the page sends back where the person clicked and where the map is looking. It sends nothing
// else and asks nothing of anyone but the tile server.
import * as maplibregl from "./maplibre/maplibre-gl.mjs";

const app = window.chrome.webview;
// Zoomed out, a plain dark map reads the shading clearly; close in, one that shows the land itself (the Mac shows a
// photo there; no free photo service allows an app to use it, so this shows roads, woods and buildings instead).
const styles = { far: "https://tiles.openfreemap.org/styles/dark", near: "https://tiles.openfreemap.org/styles/liberty" };
let state = null, styleNow = "far", styleReady = false;

const map = new maplibregl.Map({
  container: "map", style: styles.far, center: [-48, 40], zoom: 1.6, attributionControl: { compact: false },
  dragRotate: false, pitchWithRotate: false, touchPitch: false,
});
map.touchZoomRotate.disableRotation();
map.addControl(new maplibregl.NavigationControl({ showCompass: false }), "bottom-right");
map.addControl(new maplibregl.ScaleControl({ unit: "metric" }), "bottom-right");

/// How much of the world is in view, in degrees of latitude, as the Mac's map reports it.
function span() { const b = map.getBounds(); return Math.max(0.0001, b.getNorth() - b.getSouth()); }

function ring(list) { const out = []; for (let i = 0; i + 1 < list.length; i += 2) out.push([list[i], list[i + 1]]); out.push(out[0]); return out; }
function box(b) { return [[b[0], b[1]], [b[2], b[1]], [b[2], b[3]], [b[0], b[3]], [b[0], b[1]]]; }
function shapes(list, props) { return { type: "FeatureCollection", features: list.map((g, i) => ({ type: "Feature", properties: props ? props(g, i) : {}, geometry: g })) }; }
function polygons(rings, props) { return shapes(rings.map(r => ({ type: "Polygon", coordinates: [r] })), props); }
function points(list, props) { return shapes(list.map(p => ({ type: "Point", coordinates: [p[0], p[1]] })), props); }

function data(s) {
  return {
    lidar: polygons(s.shaded ? s.lidar.map(ring) : []),
    registers: polygons(s.shaded ? s.registers.map(r => ring(r.ring)) : [], (_, i) => ({ full: s.registers[i].full })),
    sonar: polygons(s.shaded ? s.sonar.map(ring) : []),
    surveys: points(s.shaded ? s.surveys : [], (_, i) => ({ index: s.surveys[i][2] })),
    gaps: polygons(s.gaps.map(g => box(g.box)), (_, i) => ({ fill: s.gaps[i].fill, label: s.gaps[i].label, tip: s.gaps[i].tip })),
    gapLabels: points(s.gaps.map(g => [(g.box[0] + g.box[2]) / 2, (g.box[1] + g.box[3]) / 2]), (_, i) => ({ label: s.gaps[i].label })),
    dots: points(s.dots, (_, i) => ({ index: i, big: s.dots[i][2] })),
    searched: polygons(s.searched.map(box)),
    area: polygons(s.area ? [box(s.area)] : []),
    // Laser files on this computer (sent by the Linux app over Finland): the open 0.5 p, then the person's 5 p above it.
    fiHalf: finnish(s.finnish, "half"),
    fiFive: finnish(s.finnish, "five"),
  };
}

function finnish(f, which) {
  const list = f ? f[which] : [];
  return shapes(list.map(x => ({ type: "Polygon", coordinates: [x.ring] })), (_, i) => ({
    colour: which === "five" ? f.green : f.blue, sheet: list[i].sheet, density: list[i].density, ppm: list[i].ppm, year: list[i].year, file: list[i].file,
  }));
}

/// Lay the app's layers over the map, once for each style.
function layers() {
  if (!state || !styleReady || map.getSource("lidar")) return;
  const c = state.colours, d = data(state);
  for (const [id, value] of Object.entries(d)) map.addSource(id, { type: "geojson", data: value });
  map.addLayer({ id: "lidar-fill", type: "fill", source: "lidar", paint: { "fill-color": c.lidar, "fill-opacity": 0.4 } });
  map.addLayer({ id: "lidar-line", type: "line", source: "lidar", paint: { "line-color": c.lidar, "line-width": 1.5 } });
  map.addLayer({ id: "register-full", type: "line", source: "registers", filter: ["==", ["get", "full"], true], paint: { "line-color": "#ffffff", "line-opacity": 0.95, "line-width": 2.2 } });
  map.addLayer({ id: "register-part", type: "line", source: "registers", filter: ["==", ["get", "full"], false], paint: { "line-color": "#ffffff", "line-opacity": 0.6, "line-width": 1.4, "line-dasharray": [3.5, 2.8] } });
  map.addLayer({ id: "sonar-fill", type: "fill", source: "sonar", paint: { "fill-color": c.water, "fill-opacity": 0.35 } });
  map.addLayer({ id: "sonar-line", type: "line", source: "sonar", paint: { "line-color": c.water, "line-width": 1 } });
  map.addLayer({ id: "gaps-fill", type: "fill", source: "gaps", paint: { "fill-color": c.amber, "fill-opacity": ["get", "fill"] } });
  map.addLayer({ id: "gaps-line", type: "line", source: "gaps", paint: { "line-color": "#ffffff", "line-opacity": 0.35, "line-width": 0.6 } });
  map.addLayer({ id: "gaps-label", type: "symbol", source: "gapLabels", layout: { "text-field": ["get", "label"], "text-size": 11, "text-font": ["Noto Sans Bold"], "text-allow-overlap": true },
                 paint: { "text-color": "#ffffff", "text-halo-color": "rgba(0,0,0,0.75)", "text-halo-width": 3 } });
  map.addLayer({ id: "searched-fill", type: "fill", source: "searched", paint: { "fill-color": "#ffffff", "fill-opacity": 0.25 } });
  map.addLayer({ id: "searched-line", type: "line", source: "searched", paint: { "line-color": "#ffffff", "line-width": 1.5 } });
  for (const id of ["fi-half", "fi-five"]) {
    const source = id === "fi-half" ? "fiHalf" : "fiFive";
    map.addLayer({ id: id + "-fill", type: "fill", source, paint: { "fill-color": ["get", "colour"], "fill-opacity": 0.35 } });
    map.addLayer({ id: id + "-line", type: "line", source, paint: { "line-color": ["get", "colour"], "line-width": 1 } });
  }
  map.addLayer({ id: "area-fill", type: "fill", source: "area", paint: { "fill-color": c.accent, "fill-opacity": 0.2 } });
  map.addLayer({ id: "area-line", type: "line", source: "area", paint: { "line-color": c.accent, "line-width": 2 } });
  map.addLayer({ id: "dots", type: "circle", source: "dots", paint: { "circle-radius": ["case", ["get", "big"], 6, 4.5], "circle-color": "#ffffff", "circle-opacity": 0.92,
                 "circle-stroke-color": "#000000", "circle-stroke-opacity": 0.6, "circle-stroke-width": 0.8 } });
  map.addLayer({ id: "surveys", type: "circle", source: "surveys", paint: { "circle-radius": 6, "circle-color": c.clay, "circle-stroke-color": "#ffffff", "circle-stroke-width": 1.5 } });
}

function draw() {
  if (!state || !styleReady) return;
  if (!map.getSource("lidar")) { layers(); return; }
  for (const [id, value] of Object.entries(data(state))) map.getSource(id).setData(value);
}

map.on("style.load", () => { styleReady = true; layers(); });

map.on("moveend", () => {
  const s = span(), want = s <= 2 ? "near" : "far";
  if (want !== styleNow) { styleNow = want; styleReady = false; map.setStyle(styles[want]); }
  const middle = map.getCenter().wrap();
  app.postMessage(JSON.stringify({ kind: "camera", lon: middle.lng, lat: middle.lat, span: s }));
});

map.on("click", e => {
  const pad = 6, near = [[e.point.x - pad, e.point.y - pad], [e.point.x + pad, e.point.y + pad]];
  const hit = map.getLayer("surveys") ? map.queryRenderedFeatures(near, { layers: ["surveys", "dots"] }) : [];
  const sheet = map.getLayer("fi-five-fill") ? map.queryRenderedFeatures(e.point, { layers: ["fi-five-fill", "fi-half-fill"] }) : [];
  if (hit.length > 0) {
    const f = hit[0];
    app.postMessage(JSON.stringify({ kind: f.layer.id === "surveys" ? "survey" : "searched", index: f.properties.index }));
    return;
  }
  const at = e.lngLat.wrap();
  app.postMessage(JSON.stringify({ kind: "click", lon: at.lng, lat: at.lat }));
  // A click on a laser file still places the area; the app also says which file it is.
  if (sheet.length > 0) {
    const p = sheet[0].properties;
    app.postMessage(JSON.stringify({ kind: "sheet", sheet: p.sheet, density: p.density, ppm: p.ppm, year: p.year, file: p.file, lon: at.lng, lat: at.lat }));
  }
});

for (const layer of ["surveys", "dots"]) {
  map.on("mouseenter", layer, () => { map.getCanvas().style.cursor = "pointer"; });
  map.on("mouseleave", layer, () => { map.getCanvas().style.cursor = ""; });
}

// A cell of the record counts says what it counts while the pointer is over it.
map.on("mousemove", "gaps-fill", e => { map.getCanvas().title = e.features?.[0]?.properties?.tip || ""; });
map.on("mouseleave", "gaps-fill", () => { map.getCanvas().title = ""; });

app.addEventListener("message", e => {
  const m = e.data;
  if (!m || typeof m !== "object") return;
  if (m.kind === "state") { state = m; draw(); }
  else if (m.kind === "go") {
    const half = m.span / 2, wide = half / Math.max(Math.cos(m.lat * Math.PI / 180), 0.2);
    map.fitBounds([[m.lon - wide, m.lat - half], [m.lon + wide, m.lat + half]], { duration: m.now ? 0 : 600, padding: 0 });
  }
  else if (m.kind === "world") map.fitBounds([[-128, 12], [32, 62]], { duration: m.now ? 0 : 600, padding: 0 });
});

app.postMessage(JSON.stringify({ kind: "ready" }));
