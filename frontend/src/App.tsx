import { useEffect, useMemo, useRef, useState } from 'react'
import { cameraImage, useConfig, useLive } from './api'
import { audio } from './audio'
import { MapView } from './MapView'
import { makeNarrator } from './narrator'
import type { Snapshot, StationBoard } from './types'

const params = new URLSearchParams(location.search)
const BOARD_ORDER = ['MTS', 'CEN', 'HAY', 'SGF', 'MTW', 'HTH', 'GHD', 'SUN', 'JES', 'APT']

function useClock() {
  const [now, setNow] = useState(new Date())
  useEffect(() => { const t = setInterval(() => setNow(new Date()), 1000); return () => clearInterval(t) }, [])
  return now
}
/** Steps through a list every `seconds`, e.g. cameras and departure boards. */
function useRotate(length: number, seconds: number) {
  const [i, setI] = useState(0)
  useEffect(() => { const t = setInterval(() => setI(x => x + 1), seconds * 1000); return () => clearInterval(t) }, [seconds])
  return length ? i % length : 0
}

function Tile({ label, value, sub, tone }: { label: string; value: string | number; sub?: string; tone?: string }) {
  return <div className="tile"><div className="label">{label}</div><div className={`value ${tone ?? ''}`}>{value}</div><div className="sub">{sub}</div></div>
}

function Board({ board }: { board?: StationBoard }) {
  const rows = (board?.platforms ?? []).flatMap(p => p.departures.map(d => ({ ...d, platform: p.number })))
    .sort((a, b) => a.dueIn - b.dueIn).slice(0, 6)
  return (
    <section className="card board">
      <h2><span className="metro-m">M</span>{board?.name ?? 'Metro'} <small>Departures</small></h2>
      {rows.length === 0 && <div className="empty">No departures reported</div>}
      {rows.map((d, i) => (
        <div className="row" key={i}>
          <span className="plat">P{d.platform}</span>
          <span className="dest">{d.destination.toUpperCase()}</span>
          <span className={`due ${d.dueIn <= 1 ? 'soon' : ''}`}>{d.dueIn <= 0 ? 'DUE' : `${d.dueIn} MIN`}</span>
        </div>
      ))}
    </section>
  )
}

export default function App() {
  const config = useConfig()
  const { snap, connected } = useLive()
  const clock = useClock()
  const [sound, setSound] = useState(false)
  const [now, setNow] = useState('Connecting to live feeds…')

  const cams = snap?.cameras ?? []
  const camIdx = useRotate(cams.length, 12)
  const cam = cams[camIdx]
  const boards = useMemo(() => BOARD_ORDER.map(c => snap?.boards.find(b => b.code === c)).filter((b): b is StationBoard => !!b), [snap])
  const board = boards[useRotate(boards.length, 15)]

  // ---- sound: music, chime and announcer --------------------------------------
  useEffect(() => {
    if (!config) return
    audio.speech = params.get('voice') === '0' ? 'off' : config.speech
    audio.musicOn = params.get('music') !== '0'
    const tryStart = () => audio.start().then(setSound)
    tryStart()                                             // works straight away in kiosk mode
    window.addEventListener('pointerdown', tryStart)
    return () => window.removeEventListener('pointerdown', tryStart)
  }, [config])

  const latest = useRef<{ snap: Snapshot | null; cam?: string }>({ snap: null })
  latest.current = { snap, cam: cam?.name }
  const ready = !!snap
  useEffect(() => {
    if (!ready) return
    const next = makeNarrator()
    let stop = false
    const every = Math.max(10, Number(params.get('every') ?? 30)) * 1000
    const loop = async () => {
      while (!stop) {
        const line = latest.current.snap && next(latest.current.snap, latest.current.cam)
        const started = Date.now()
        if (line) await audio.announce(line.spoken, () => setNow(line.text))   // text appears as the chime starts
        await new Promise(r => setTimeout(r, Math.max(4000, every - (Date.now() - started))))
      }
    }
    loop()
    return () => { stop = true }
  }, [ready])

  if (!config) return <div className="boot">Newcastle Live — waiting for the API…</div>

  const incidents = snap?.traffic.filter(t => t.kind === 'incident' || t.kind === 'accident') ?? []
  const roadworks = snap?.traffic.filter(t => t.kind === 'roadwork') ?? []
  const free = snap?.carParks.reduce((n, p) => n + Math.max(0, (p.capacity ?? 0) - (p.occupancy ?? 0)), 0) ?? 0
  const routes = [...(snap?.journeyTimes ?? [])].sort((a, b) => (b.seconds - b.bestSeconds) - (a.seconds - a.bestSeconds)).slice(0, 5)
  const demo = Object.entries(snap?.sources ?? {}).filter(([, s]) => s.mode === 'demo').map(([k]) => k)
  const errors = Object.entries(snap?.sources ?? {}).filter(([, s]) => s.mode === 'error').map(([k]) => k)
  const list = [...incidents, ...(snap?.traffic.filter(t => t.kind === 'event') ?? []), ...roadworks].slice(0, 5)

  return (
    <div className="screen">
      <header>
        <span className={`live ${connected ? '' : 'off'}`}>● {connected ? 'LIVE' : 'OFFLINE'}</span>
        <h1>{config.title}</h1>
        <span className="strap">Metro · buses · traffic cameras · roads</span>
        {demo.length > 0 && <span className="chip demo">DEMO DATA: {demo.join(', ')}</span>}
        {errors.length > 0 && <span className="chip err">FEED DOWN: {errors.join(', ')}</span>}
        {!sound && <button className="chip sound" onClick={() => audio.start().then(setSound)}>🔈 Click for sound</button>}
        <span className="spacer" />
        {snap?.weather && <span className="wx">{Math.round(snap.weather.tempC)}°C · {snap.weather.summary} · {Math.round(snap.weather.windMph)} mph</span>}
        <span className="date">{clock.toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'Europe/London' })}</span>
        <span className="clock">{clock.toLocaleTimeString('en-GB', { timeZone: 'Europe/London' })}</span>
      </header>

      <main>
        <div className="mapwrap">
          <MapView config={config} snap={snap} focusCamera={cam?.id} />
          <div className="legend">
            <span><i style={{ background: '#3ecf7a' }} />Green line</span><span><i style={{ background: '#ffd23f' }} />Yellow line</span>
            <span><i style={{ background: '#ff7a45' }} />Bus</span><span><i className="o" />Camera</span>
            <span><i style={{ background: '#ff4d5e' }} />Incident</span><span><i style={{ background: '#ffa931' }} />Roadworks</span>
          </div>
        </div>

        <aside>
          <div className="tiles">
            <Tile label="Metro trains running" value={snap?.trains.length ?? '–'} sub={`${snap?.trains.filter(t => t.lastEvent === 'DEPARTED').length ?? 0} between stations`} tone="green" />
            <Tile label="Buses on the road" value={snap?.buses.length ?? '–'} sub={`${new Set(snap?.buses.map(b => b[4])).size} routes`} tone="orange" />
            <Tile label="Incidents now" value={incidents.length} sub={`${roadworks.length} roadworks`} tone={incidents.length ? 'red' : ''} />
            <Tile label="Car park spaces" value={free.toLocaleString('en-GB')} sub={`${snap?.carParks.length ?? 0} city car parks`} />
          </div>

          <Board board={board} />

          <section className="card cam">
            <h2>Traffic camera <small>{cams.length ? `${camIdx + 1} of ${cams.length}` : ''}</small></h2>
            {cam ? <>
              <img key={cam.id} src={cameraImage(cam.id, Math.floor(Date.now() / 30000))} alt="" />
              <div className="camname">{cam.name}</div>
            </> : <div className="empty">No cameras available</div>}
          </section>

          <section className="card two">
            <div>
              <h2>Roads now</h2>
              {list.length === 0 && <div className="empty">No incidents reported</div>}
              {list.map(t => <div className={`item ${t.kind}`} key={t.kind + t.id}><b />{t.title || t.type}</div>)}
            </div>
            <div>
              <h2>Journey times</h2>
              {routes.map(j => {
                const late = Math.round((j.seconds - j.bestSeconds) / 60)
                return <div className="jt" key={j.id}><span>{j.name}</span><em className={late >= 5 ? 'red' : late >= 2 ? 'amber' : 'green'}>{Math.round(j.seconds / 60)} min</em></div>
              })}
            </div>
          </section>
        </aside>
      </main>

      <footer>
        <span className="nowtag">Now</span>
        <span className="nowtext" key={now}>{now}</span>
        <span className="credit">{config.footer}</span>
      </footer>
    </div>
  )
}
