export interface Train { trn: string; line: 'green' | 'yellow'; destination: string; lastEvent: string; location: string
  lat: number; lon: number; nextLat: number | null; nextLon: number | null; eventTime: number }
export interface Departure { trn: string; destination: string; dueIn: number }
export interface PlatformBoard { number: number; towards: string; departures: Departure[] }
export interface StationBoard { code: string; name: string; platforms: PlatformBoard[]; updated: number }
/** id, lat, lon, bearing, line, operator, destination */
export type Bus = [string, number, number, number | null, string, string, string]
export interface Camera { id: string; name: string; lat: number; lon: number; updated: number }
export interface TrafficItem { id: string; kind: 'incident' | 'accident' | 'roadwork' | 'event'; type: string; title: string
  detail: string; location: string; lat: number; lon: number; severity: string; start: number | null; end: number | null }
export interface CarPark { id: string; name: string; lat: number; lon: number; capacity: number | null; occupancy: number | null; state: string }
export interface JourneyTime { id: string; name: string; seconds: number; bestSeconds: number }
export interface Weather { tempC: number; feelsC: number; windMph: number; windDir: number; precipMm: number; code: number; summary: string }
export interface SourceStatus { mode: 'live' | 'demo' | 'error' | 'off'; message: string; updated: number }

export interface Snapshot {
  now: number; trains: Train[]; boards: StationBoard[]; buses: Bus[]; cameras: Camera[]; traffic: TrafficItem[]
  carParks: CarPark[]; journeyTimes: JourneyTime[]; weather: Weather | null; sources: Record<string, SourceStatus>
}
export interface MetroStation { code: string; name: string; lat: number; lon: number }
export interface Config {
  title: string; footer: string; centre: [number, number]; zoom: number; speech: 'browser' | 'piper' | 'off'
  metro: { stations: MetroStation[]; lines: Record<string, string[]> }
}
