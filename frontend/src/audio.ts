import { API } from './api'

/**
 * Everything you hear: a generative ambient score, the "ding-dong" chime and the announcer.
 * The music works like Brian Eno's tape loops (Music for Airports): each voice repeats one note on its own
 * loop length, and because the lengths never line up the notes keep meeting in new combinations.
 * Synthesised live in the browser (Web Audio), so there is no track to license.
 */

// Mix levels: the calibration knobs. Turn one down if it pokes out on your speakers.
const MIX = { piano: 0.09, choir: 0.018, drone: 0.01, reverb: 0.9, echo: 0.25 }

// [MIDI note, loop length in seconds, sound]. Ab major pentatonic, so whatever meets sounds consonant.
const LOOPS: [number, number, 'piano' | 'choir'][] = [
  [53, 19.7, 'choir'],   // F3
  [56, 17.3, 'piano'],   // Ab3
  [60, 23.1, 'piano'],   // C4
  [63, 29.9, 'choir'],   // Eb4
  [65, 21.7, 'piano'],   // F4
  [68, 31.3, 'piano'],   // Ab4
  [70, 37.1, 'choir'],   // Bb4
  [72, 27.7, 'piano'],   // C5
  [77, 43.9, 'piano'],   // F5
]

const mtof = (m: number) => 440 * 2 ** ((m - 69) / 12)
const rand = (a: number, b: number) => a + Math.random() * (b - a)

class AudioEngine {
  ctx: AudioContext | null = null
  private master!: GainNode
  private music!: GainNode      // everything musical; muted/ducked here
  private bus!: GainNode        // instruments, feeding the reverb and tape echo
  private padFilter!: BiquadFilterNode
  private voiceBus!: GainNode
  musicOn = true
  voiceOn = true
  speech: 'browser' | 'piper' | 'off' = 'browser'
  /** Kokoro voice. British: bf_emma (default), bf_isabella. American: af_heart, af_bella. Override with ?speaker= */
  speaker = new URLSearchParams(location.search).get('speaker') ?? 'bf_emma'

  get running() { return this.ctx?.state === 'running' }

  /** Browsers only allow sound after a click, unless launched with --autoplay-policy=no-user-gesture-required. */
  async start() {
    if (!this.ctx) {
      const ctx = this.ctx = new AudioContext()
      const gain = (v: number, to: AudioNode) => { const g = ctx.createGain(); g.gain.value = v; g.connect(to); return g }
      this.master = gain(0.9, ctx.destination)
      this.voiceBus = gain(1, this.master)
      const glue = ctx.createDynamicsCompressor(); glue.threshold.value = -20; glue.ratio.value = 3; glue.connect(this.master)
      this.music = gain(this.musicOn ? 1 : 0, glue)
      this.bus = gain(1, this.music)
      // a big, soft room
      const verb = ctx.createConvolver(); verb.buffer = this.impulse(6); verb.connect(this.music)
      this.bus.connect(gain(MIX.reverb, verb))
      // slow tape echo, darker on every repeat
      const echo = ctx.createDelay(4), tape = ctx.createBiquadFilter(); echo.delayTime.value = 2.3; tape.frequency.value = 1800
      echo.connect(tape); tape.connect(gain(0.4, echo)); tape.connect(this.music)
      this.bus.connect(gain(MIX.echo, echo))
      // choir filter that slowly opens and closes
      this.padFilter = ctx.createBiquadFilter(); this.padFilter.frequency.value = 800; this.padFilter.Q.value = 0.5; this.padFilter.connect(this.bus)
      this.breathe(this.padFilter.frequency, 0.03, 300)
      // faint drone on F, swelling very slowly
      for (const [m, hz] of [[41, 0.021], [48, 0.017]]) {
        const o = ctx.createOscillator(), g = gain(MIX.drone, this.bus); o.frequency.value = mtof(m); o.connect(g); o.start()
        this.breathe(g.gain, hz, MIX.drone * 0.9)
      }
      window.setInterval(() => this.schedule(), 250)
      if (this.voiceOn && this.speech === 'browser') this.neuralWorker()   // start loading the voice model now
    }
    try { await this.ctx.resume() } catch { /* still locked */ }
    return this.running
  }

  setMusic(on: boolean) { this.musicOn = on; if (this.ctx) this.music.gain.setTargetAtTime(on ? 1 : 0, this.ctx.currentTime, 0.5) }

  // ---- generative score ---------------------------------------------------------
  private due: number[] = []    // when each loop next sounds, on the audio clock

  /** Books notes a little ahead on the audio clock, so timing holds even when the tab is busy. */
  private schedule() {
    const now = this.ctx!.currentTime
    if (!this.running || !this.musicOn) { this.due = []; return }
    if (!this.due.length) this.due = LOOPS.map(() => now + rand(0.5, 14))      // loops drift in one by one
    LOOPS.forEach(([note, every, sound], i) => {
      if (this.due[i] < now - 1) this.due[i] = now + rand(0.1, every)          // tab was asleep: don't bunch up
      for (; this.due[i] < now + 1.5; this.due[i] += every) sound === 'piano' ? this.piano(note, this.due[i]) : this.choir(note, this.due[i])
    })
  }

  private breathe(p: AudioParam, hz: number, depth: number) {
    const ctx = this.ctx!, lfo = ctx.createOscillator(), g = ctx.createGain()
    lfo.frequency.value = hz; g.gain.value = depth; lfo.connect(g); g.connect(p); lfo.start()
  }

  /** Soft felt-piano tone: gentle attack, long natural decay. */
  private piano(m: number, t: number) {
    const ctx = this.ctx!, f = mtof(m), v = MIX.piano * rand(0.6, 1)
    const car = ctx.createOscillator(), mod = ctx.createOscillator(), depth = ctx.createGain(), g = ctx.createGain()
    car.frequency.value = f; mod.frequency.value = f * 2
    depth.gain.setValueAtTime(f * 0.7, t); depth.gain.exponentialRampToValueAtTime(f * 0.01, t + 2.5)
    mod.connect(depth); depth.connect(car.frequency)
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(v, t + 0.04); g.gain.exponentialRampToValueAtTime(0.0001, t + 9)
    car.connect(g); g.connect(this.bus)
    car.start(t); mod.start(t); car.stop(t + 9.1); mod.stop(t + 9.1)
  }

  /** Breathy "aah": two detuned saws through the slowly moving filter, fading in and out over ~11 s. */
  private choir(m: number, t: number) {
    const ctx = this.ctx!, g = ctx.createGain()
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(MIX.choir, t + 3)
    g.gain.setValueAtTime(MIX.choir, t + 5); g.gain.exponentialRampToValueAtTime(0.0001, t + 11)
    g.connect(this.padFilter)
    for (const cents of [-7, 7]) {
      const o = ctx.createOscillator(); o.type = 'sawtooth'; o.frequency.value = mtof(m); o.detune.value = cents
      o.connect(g); o.start(t); o.stop(t + 11.1)
    }
  }

  /** Reverb tail made from decaying noise - no sample files needed. */
  private impulse(seconds: number) {
    const ctx = this.ctx!, len = ctx.sampleRate * seconds, ir = ctx.createBuffer(2, len, ctx.sampleRate)
    for (let ch = 0; ch < 2; ch++) ir.getChannelData(ch).forEach((_, i, d) => { d[i] = (Math.random() * 2 - 1) * (1 - i / len) ** 3 })
    return ir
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

  /** Renders the line, then calls show() and plays chime + voice together, so screen and speech stay in step. */
  async announce(text: string, show: () => void = () => {}) {
    if (!this.voiceOn || this.speech === 'off' || !this.running) return show()
    const natural = this.speech === 'browser' ? await this.neural(text) : undefined   // takes a few seconds; the music carries on
    show()
    if (this.speech === 'browser' && !natural && !this.neuralFailed) return            // voice model still loading: stay quiet rather than use a robot voice
    this.duck(true)
    try {
      await this.chime()
      if (natural) await this.playClip(natural)
      else if (this.speech === 'piper') await this.sayServer(text)
      else await this.sayBrowser(text)
    } finally { this.duck(false) }
  }

  private worker?: Worker
  private neuralFailed = false   // only ever set if Kokoro has never worked in this browser
  private neuralWorked = false
  private jobs = new Map<number, (d: { audio?: Float32Array; rate?: number }) => void>()
  private jobId = 0
  private neuralWorker() {
    if (!this.worker) {
      this.worker = new Worker(new URL('./voice.worker.ts', import.meta.url), { type: 'module' })
      this.worker.onmessage = e => { this.jobs.get(e.data.id)?.(e.data); this.jobs.delete(e.data.id) }
      this.worker.onerror = () => { this.neuralFailed ||= !this.neuralWorked; this.jobs.forEach(done => done({})); this.jobs.clear() }
    }
    return this.worker
  }

  /** Kokoro voice from the worker. Undefined while the model is still loading or if it can't run here. */
  private neural(text: string): Promise<AudioBuffer | undefined> {
    if (this.neuralFailed) return Promise.resolve(undefined)
    const id = this.jobId++, worker = this.neuralWorker()
    return new Promise(res => {
      const late = setTimeout(() => { this.jobs.delete(id); res(undefined) }, 30000)   // model still downloading or slow PC: use the backup voice this time
      this.jobs.set(id, d => {
        clearTimeout(late)
        if (!d.audio || !d.rate) { this.neuralFailed ||= !this.neuralWorked; return res(undefined) }   // a one-off glitch just skips this line
        this.neuralWorked = true
        const buf = this.ctx!.createBuffer(1, d.audio.length, d.rate); buf.copyToChannel(d.audio as Float32Array<ArrayBuffer>, 0); res(buf)
      })
      worker.postMessage({ id, text, voice: this.speaker })
    })
  }

  private playClip(buf: AudioBuffer) {
    const src = this.ctx!.createBufferSource(); src.buffer = buf; src.connect(this.voiceBus); src.start()
    return new Promise(res => { src.onended = res })
  }

  private async sayServer(text: string) {
    const r = await fetch(`${API}/api/speech`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text }) })
    if (r.status !== 200) return this.sayBrowser(text)
    await this.playClip(await this.ctx!.decodeAudioData(await r.arrayBuffer()))
  }

  /** Backup only when Kokoro can't run at all: a natural-sounding British female system voice
   *  (Edge: Sonia/Libby/Maisie; Chrome: Google UK English Female; macOS: Serena/Kate/Stephanie Premium or Enhanced).
   *  If the system has none, stay quiet rather than use a robotic voice. */
  private sayBrowser(text: string) {
    return new Promise<void>(res => {
      if (!('speechSynthesis' in window)) return res()
      const u = new SpeechSynthesisUtterance(text)
      const ukFemale = (v: SpeechSynthesisVoice) => v.lang.replace('_', '-') === 'en-GB' && /sonia|libby|maisie|serena|kate|stephanie|female/i.test(v.name)
      u.voice = speechSynthesis.getVoices().find(v => ukFemale(v) && /natural|premium|enhanced|online|google/i.test(v.name)) ?? null
      if (!u.voice) return res()
      u.lang = 'en-GB'; u.rate = 0.96
      u.onend = () => res(); u.onerror = () => res()
      setTimeout(res, 20000)            // never let a stuck voice stall the show
      speechSynthesis.cancel(); speechSynthesis.speak(u)
    })
  }
}
export const audio = new AudioEngine()
// An AudioContext can't be swapped live: reload the page on edits instead of running two copies at once.
import.meta.hot?.accept(() => location.reload())
