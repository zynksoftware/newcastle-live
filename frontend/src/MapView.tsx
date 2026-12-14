import { useEffect, useRef } from 'react'
import L from 'leaflet'
import 'leaflet/dist/leaflet.css'
import type { Config, Snapshot, Train } from './types'

const LINE = { green: '#3ecf7a', yellow: '#ffd23f' } as const
const trainPos = (t: Train, now: number): [number, number] => {
  if (t.lastEvent !== 'DEPARTED' || t.nextLat == null || t.nextLon == null) return [t.lat, t.lon]
  const f = Math.min(0.92, Math.max(0, (now - t.eventTime) / 110_000))      // ~110 s between stations
  return [t.lat + (t.nextLat - t.lat) * f, t.lon + (t.nextLon - t.lon) * f]
}

/** The map is driven imperatively: hundreds of markers move every few seconds, which is cheaper than re-rendering React nodes. */
export function MapView({ config, snap, focusCamera }: { config: Config; snap: Snapshot | null; focusCamera?: string }) {
  const el = useRef<HTMLDivElement>(null)
  const m = useRef<{ map: L.Map; buses: L.LayerGroup; trains: Map<string, L.CircleMarker>; trainLayer: L.LayerGroup
    static: L.LayerGroup; ring: L.CircleMarker; latest: Train[]; skew: number } | null>(null)

  useEffect(() => {
    const map = L.map(el.current!, { zoomControl: false, attributionControl: false, zoomSnap: 0.1, preferCanvas: true })
      .setView(config.centre, config.zoom)
    // CARTO needs a free API key (carto.com/basemaps/apikey), set as VITE_CARTO_KEY in frontend/.env.local
    const tiles = (style: string) => `https://basemaps.cartocdn.com/rastertiles/${style}/{z}/{x}/{y}{r}.png?key=${import.meta.env.VITE_CARTO_KEY ?? ''}`
    L.tileLayer(tiles('dark_nolabels'), { maxZoom: 19 }).addTo(map)
    map.createPane('labels').style.zIndex = '350'
    L.tileLayer(tiles('dark_only_labels'), { pane: 'labels', opacity: 0.55 }).addTo(map)

    const st = new Map(config.metro.stations.map(s => [s.code, s]))
    for (const [line, codes] of Object.entries(config.metro.lines)) {
      const pts = codes.map(c => [st.get(c)!.lat, st.get(c)!.lon] as [number, number])
      L.polyline(pts, { color: LINE[line as keyof typeof LINE], weight: 7, opacity: 0.13 }).addTo(map)
      L.polyline(pts, { color: LINE[line as keyof typeof LINE], weight: 2.2, opacity: 0.75 }).addTo(map)
    }
    config.metro.stations.forEach(s => L.circleMarker([s.lat, s.lon], { radius: 2.4, color: '#0b0f1a', weight: 1, fillColor: '#dfe6f5', fillOpacity: 1 }).addTo(map))

    const ring = L.circleMarker(config.centre, { radius: 16, color: '#6cb6ff', weight: 2, fill: false, opacity: 0, className: 'cam-ring' }).addTo(map)
    m.current = { map, buses: L.layerGroup().addTo(map), static: L.layerGroup().addTo(map), trainLayer: L.layerGroup().addTo(map),
      trains: new Map(), ring, latest: [], skew: 0 }

    // trains glide between stations once a second, between data pushes
    const tick = window.setInterval(() => {
      const s = m.current!; const now = Date.now() + s.skew
      s.latest.forEach(t => s.trains.get(t.trn)?.setLatLng(trainPos(t, now)))
    }, 1000)
    const ro = new ResizeObserver(() => map.invalidateSize()); ro.observe(el.current!)
    return () => { clearInterval(tick); ro.disconnect(); map.remove(); m.current = null }
  }, [config])

  useEffect(() => {
    const s = m.current; if (!s || !snap) return
    s.skew = snap.now - Date.now()

    s.buses.clearLayers()
    snap.buses.forEach(b => L.circleMarker([b[1], b[2]], { radius: 1.9, stroke: false, fillColor: '#ff7a45', fillOpacity: 0.85, interactive: false }).addTo(s.buses))

    s.static.clearLayers()
    snap.carParks.forEach(p => L.marker([p.lat, p.lon], { interactive: false, icon: L.divIcon({ className: 'pin park', html: 'P', iconSize: [16, 16] }) }).addTo(s.static))
    snap.cameras.forEach(c => L.circleMarker([c.lat, c.lon], { radius: 3.2, color: '#6cb6ff', weight: 1.2, fillColor: '#0b0f1a', fillOpacity: 1, interactive: false }).addTo(s.static))
    snap.traffic.slice(0, 150).forEach(t => L.marker([t.lat, t.lon], { interactive: false,
      icon: L.divIcon({ className: `pin ${t.kind}`, html: t.kind === 'roadwork' ? '' : '!', iconSize: t.kind === 'roadwork' ? [9, 9] : [18, 18] }) }).addTo(s.static))

    const seen = new Set<string>()
    snap.trains.forEach(t => {
      seen.add(t.trn)
      let mk = s.trains.get(t.trn)
      if (!mk) { mk = L.circleMarker(trainPos(t, snap.now), { radius: 6, weight: 2, color: '#0b0f1a', fillOpacity: 1, interactive: false }).addTo(s.trainLayer); s.trains.set(t.trn, mk) }
      mk.setStyle({ fillColor: LINE[t.line] ?? '#fff' })
    })
    for (const [k, mk] of s.trains) if (!seen.has(k)) { mk.remove(); s.trains.delete(k) }
    s.latest = snap.trains
  }, [snap])

  useEffect(() => {
    const s = m.current; const cam = snap?.cameras.find(c => c.id === focusCamera); if (!s) return
    if (cam) s.ring.setLatLng([cam.lat, cam.lon]).setStyle({ opacity: 0.95 }); else s.ring.setStyle({ opacity: 0 })
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [focusCamera])

  return <div ref={el} className="map" />
}
