import { API } from './api'

/**
 * Everything you hear: a generative ambient bed, the "ding-dong" chime and the announcer.
 * The music is synthesised live in the browser (Web Audio), so there is no track to license.
 */
class AudioEngine {
  ctx: AudioContext | null = null
  private master!: GainNode
  private music!: GainNode
  private voiceBus!: GainNode
  private timer = 0
  private step = 0
  musicOn = true
  voiceOn = true
  speech: 'browser' | 'piper' | 'off' = 'browser'

  get running() { return this.ctx?.state === 'running' }

  /** Browsers only allow sound after a click, unless launched with --autoplay-policy=no-user-gesture-required. */
  async start() {
    if (!this.ctx) {
      const ctx = this.ctx = new AudioContext()
      this.master = ctx.createGain(); this.master.gain.value = 0.9; this.master.connect(ctx.destination)
      this.voiceBus = ctx.createGain(); this.voiceBus.connect(this.master)
      this.music = ctx.createGain(); this.music.gain.value = this.musicOn ? 1 : 0
      // soft echo so the pads blur into each other
      const delay = ctx.createDelay(2); delay.delayTime.value = 0.62
      const fb = ctx.createGain(); fb.gain.value = 0.38
      const tone = ctx.createBiquadFilter(); tone.type = 'lowpass'; tone.frequency.value = 1700
      this.music.connect(tone); tone.connect(this.master)
      tone.connect(delay); delay.connect(fb); fb.connect(delay); delay.connect(this.master)
      this.timer = window.setInterval(() => this.compose(), 1000)
    }
    try { await this.ctx.resume() } catch { /* still locked */ }
    return this.running
  }

  setMusic(on: boolean) { this.musicOn = on; if (this.ctx) this.music.gain.setTargetAtTime(on ? 1 : 0, this.ctx.currentTime, 0.5) }

  // ---- generative ambient bed -------------------------------------------------
  private chords = [[50, 57, 62, 66, 69], [47, 54, 59, 62, 66], [43, 50, 55, 59, 66], [45, 52, 57, 61, 64]] // Dmaj, Bm7, Gmaj7, A  (MIDI)
  private scale = [62, 64, 66, 69, 71, 74, 76, 78, 81]                                                        // D major pentatonic
  private compose() {
    if (!this.running || !this.musicOn) return
    const t = this.step++
    if (t % 10 === 0) {                              // a new slow chord every 10 s
      const chord = this.chords[Math.floor(t / 10) % this.chords.length]
      chord.forEach((m, i) => this.note(m, 12, i === 0 ? 0.05 : 0.028, 3.5, 'sine', (Math.random() - 0.5) * 6))
    }
    if (Math.random() < 0.3) {                      // sparse bell notes on top
      const m = this.scale[Math.floor(Math.random() * this.scale.length)]
      this.note(m + (Math.random() < 0.25 ? 12 : 0), 3.5, 0.02, 0.02, 'triangle', 0, Math.random() * 0.8)
    }
  }
  private note(midi: number, dur: number, vol: number, attack: number, type: OscillatorType, detune = 0, delay = 0) {
    const ctx = this.ctx!, t0 = ctx.currentTime + delay
    const o = ctx.createOscillator(), g = ctx.createGain()
    o.type = type; o.frequency.value = 440 * 2 ** ((midi - 69) / 12); o.detune.value = detune
    g.gain.setValueAtTime(0.0001, t0)
    g.gain.exponentialRampToValueAtTime(vol, t0 + attack)
    g.gain.exponentialRampToValueAtTime(0.0001, t0 + dur)
    o.connect(g); g.connect(this.music); o.start(t0); o.stop(t0 + dur + 0.1)
  }

  // ---- ding-dong --------------------------------------------------------------
  chime(): Promise<void> {
    if (!this.running) return Promise.resolve()
    const ctx = this.ctx!
    const strike = (freq: number, at: number) => {
      for (const [mult, vol] of [[1, 0.22], [2, 0.06], [3, 0.02]] as const) {
        const o = ctx.createOscillator(), g = ctx.createGain(), t0 = ctx.currentTime + at
        o.type = 'sine'; o.frequency.value = freq * mult
        g.gain.setValueAtTime(0.0001, t0); g.gain.exponentialRampToValueAtTime(vol, t0 + 0.015)
        g.gain.exponentialRampToValueAtTime(0.0001, t0 + 1.6)
        o.connect(g); g.connect(this.voiceBus); o.start(t0); o.stop(t0 + 1.7)
      }
    }
    strike(659.25, 0)        // ding  (E5)
    strike(523.25, 0.55)     // dong  (C5)
    return new Promise(r => setTimeout(r, 1400))
  }

  // ---- announcer --------------------------------------------------------------
  private duck(down: boolean) { if (this.ctx) this.music.gain.setTargetAtTime(!this.musicOn ? 0 : down ? 0.3 : 1, this.ctx.currentTime, 0.4) }

  async announce(text: string) {
    if (!this.voiceOn || this.speech === 'off' || !this.running) return
    this.duck(true)
    try {
      await this.chime()
      if (this.speech === 'piper') await this.sayServer(text); else await this.sayBrowser(text)
    } finally { this.duck(false) }
  }
  private async sayServer(text: string) {
    const r = await fetch(`${API}/api/speech`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) })
    if (r.status !== 200) return this.sayBrowser(text)
    const buf = await this.ctx!.decodeAudioData(await r.arrayBuffer())
    const src = this.ctx!.createBufferSource(); src.buffer = buf; src.connect(this.voiceBus); src.start()
    await new Promise(res => { src.onended = res })
  }
  private sayBrowser(text: string) {
    return new Promise<void>(res => {
      if (!('speechSynthesis' in window)) return res()
      const u = new SpeechSynthesisUtterance(text)
      const voices = speechSynthesis.getVoices()
      u.voice = voices.find(v => v.lang === 'en-GB' && /natural|neural|online/i.test(v.name)) ?? voices.find(v => v.lang === 'en-GB') ?? null
      u.lang = 'en-GB'; u.rate = 0.96
      u.onend = () => res(); u.onerror = () => res()
      setTimeout(res, 20000)            // never let a stuck voice stall the show
      speechSynthesis.cancel(); speechSynthesis.speak(u)
    })
  }
}
export const audio = new AudioEngine()
