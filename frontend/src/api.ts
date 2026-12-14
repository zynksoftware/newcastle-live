import { useEffect, useState } from 'react'
import type { Config, Snapshot } from './types'

/** Where the .NET API lives. Empty = same origin (behind the reverse proxy). Set VITE_API_BASE to host it elsewhere. */
export const API = (import.meta.env.VITE_API_BASE as string | undefined)?.replace(/\/$/, '') ?? ''

export function useConfig() {
  const [config, setConfig] = useState<Config | null>(null)
  useEffect(() => {
    let stop = false
    const load = () => fetch(`${API}/api/config`).then(r => r.json()).then(c => !stop && setConfig(c))
      .catch(() => !stop && setTimeout(load, 3000))
    load()
    return () => { stop = true }
  }, [])
  return config
}

/** Live snapshot pushed by the API over Server-Sent Events. EventSource reconnects by itself. */
export function useLive() {
  const [snap, setSnap] = useState<Snapshot | null>(null)
  const [connected, setConnected] = useState(false)
  useEffect(() => {
    const es = new EventSource(`${API}/api/stream`)
    es.onmessage = e => { setSnap(JSON.parse(e.data)); setConnected(true) }
    es.onerror = () => setConnected(false)
    return () => es.close()
  }, [])
  return { snap, connected }
}

export const cameraImage = (id: string, bust: number) => `${API}/api/cameras/${encodeURIComponent(id)}/image?t=${bust}`
