import type { Snapshot } from './types'

const mins = (n: number) => n <= 0 ? 'now' : n === 1 ? 'in 1 minute' : `in ${n} minutes`
const hubs = ['MTS', 'CEN', 'HAY', 'SGF', 'HTH', 'SUN', 'GHD', 'MTW', 'JES']
const say = (s: string) => s.replace(/\bSt\.? /g, 'Saint ')

/** Builds the next "Now" line. Each call moves on to a different subject so the commentary never loops on one topic. */
export function makeNarrator() {
  let turn = 0
  const idx: Record<string, number> = {}
  const pick = <T,>(key: string, list: T[]) => list.length ? list[(idx[key] = (idx[key] ?? -1) + 1) % list.length] : undefined

  const topics: ((s: Snapshot, cam?: string) => string | undefined)[] = [
    s => {
      const live = s.traffic.filter(t => t.kind === 'incident' || t.kind === 'accident')
      const t = pick('inc', live)
      return t && `${t.title.replace(/\.$/, '')}.`
    },
    s => {
      const board = pick('board', hubs.map(h => s.boards.find(b => b.code === h)).filter(b => b?.platforms.some(p => p.departures.length)))
      const p = board?.platforms.find(p => p.departures.length); const d = p?.departures[0]
      return board && d && `The next Metro from ${board.name} to ${d.destination} is due ${mins(d.dueIn)}.`
    },
    (s, cam) => cam && `On camera now: ${cam}.`,
    s => {
      const moving = s.trains.filter(t => t.lastEvent === 'DEPARTED').length
      return s.trains.length ? `There are ${s.trains.length} Metro trains on the network, ${moving} of them between stations right now.` : undefined
    },
    s => {
      const worst = [...s.journeyTimes].filter(j => j.seconds - j.bestSeconds > 120).sort((a, b) => (b.seconds - b.bestSeconds) - (a.seconds - a.bestSeconds))
      const j = pick('jt', worst.slice(0, 4))
      return j && `${j.name} is taking ${Math.round(j.seconds / 60)} minutes, about ${Math.round((j.seconds - j.bestSeconds) / 60)} minutes slower than a clear run.`
    },
    s => {
      if (!s.buses.length) return
      const by = new Map<string, number>(); s.buses.forEach(b => by.set(b[4], (by.get(b[4]) ?? 0) + 1))
      const [line, n] = [...by].sort((a, b) => b[1] - a[1])[0]
      return `${s.buses.length} buses are on the road across Tyneside. The busiest route is the ${line}, with ${n} buses out.`
    },
    s => {
      const w = pick('rw', s.traffic.filter(t => t.kind === 'roadwork' || t.kind === 'event'))
      return w && `${w.title.replace(/\.$/, '')}.`
    },
    s => {
      const p = pick('cp', s.carParks.filter(c => c.capacity != null && c.occupancy != null))
      if (!p) return
      const free = Math.max(0, p.capacity! - p.occupancy!)
      return free < 10 ? `${p.name} car park is full.` : `${p.name} car park has ${free} spaces free.`
    },
    s => s.weather ? `In Newcastle it is ${Math.round(s.weather.tempC)} degrees and ${s.weather.summary.toLowerCase()}, with wind at ${Math.round(s.weather.windMph)} miles an hour.` : undefined,
    () => `The time is ${new Date().toLocaleTimeString('en-GB', { hour: 'numeric', minute: '2-digit', hour12: true, timeZone: 'Europe/London' })}.`,
  ]

  return (s: Snapshot, cam?: string): { text: string; spoken: string } | undefined => {
    for (let i = 0; i < topics.length; i++) {
      const text = topics[turn++ % topics.length](s, cam)
      if (text) return { text, spoken: say(text.replace(/^DEMO: /, 'Demonstration. ')) }
    }
  }
}
