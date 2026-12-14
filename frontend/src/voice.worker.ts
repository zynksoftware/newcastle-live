// Natural announcer voice: the Kokoro neural TTS model (Apache-2.0), run entirely in the browser.
// Lives in a worker so the map never stutters while a sentence is being rendered.
// First use downloads the model (~90 MB) once; the browser caches it after that.
import { KokoroTTS } from 'kokoro-js'

const tts = KokoroTTS.from_pretrained('onnx-community/Kokoro-82M-v1.0-ONNX', { dtype: 'q8', device: 'wasm' })
tts.catch(() => { /* reported per request below */ })

self.onmessage = async (e: MessageEvent<{ id: number; text: string; voice: string }>) => {
  const { id, text, voice } = e.data
  try {
    const { audio, sampling_rate } = await (await tts).generate(text, { voice: voice as never })
    postMessage({ id, audio, rate: sampling_rate }, { transfer: [audio.buffer as ArrayBuffer] })
  } catch (err) {
    postMessage({ id, error: String(err) })
  }
}
