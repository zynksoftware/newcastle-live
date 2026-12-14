# Newcastle Live

Live map and dashboard for Newcastle upon Tyne: Metro trains and departures, buses, traffic cameras,
incidents and roadworks, car parks, journey times and weather - with ambient music, a ding-dong chime
and a spoken announcer. Runs on your own server; can also be streamed to YouTube 24/7.

```
backend/    .NET 8 API - polls the feeds, holds the current picture in memory, serves /api/*
frontend/   React + TypeScript (Vite) + Leaflet - the screen. Talks to the backend only over /api
streamer/   Headless Chrome + ffmpeg - films the page and pushes it to YouTube Live (optional)
```

## Run it

**Locally, one command (Mac or Windows)** - needs the .NET SDK (8 or newer) and Node.js (18 or newer)

```
./start.sh          # Mac       (brew install dotnet node)
start.cmd           # Windows   (winget install Microsoft.DotNet.SDK.8  then  winget install OpenJS.NodeJS.LTS)
```
Opens `http://localhost:5173`. When copying the folder to another machine, leave out `node_modules`, `bin` and `obj`.

The base map needs a free CARTO key (carto.com/basemaps/apikey). Put it in `frontend/.env.local`
(git-ignored, so create it on each machine):  `VITE_CARTO_KEY=your-key`

**Docker**

```
cp .env.example .env        # add keys when you have them
docker compose up -d --build
```
Open `http://<server>:8088`. Click once for sound (browsers block audio until a click).

**Without Docker (development)**

```
cd backend  && dotnet run          # API on http://localhost:8080
cd frontend && npm install && npm run dev   # screen on http://localhost:5173
```

## Data sources and keys

| Panel | Source | What you need | Config |
|---|---|---|---|
| Cameras, incidents, accidents, roadworks, events, car parks, journey times | Tyne & Wear UTMC Open Data Service, API v2 | Free account at netraveldata.co.uk (HTTP Basic auth) | `UTMC_USERNAME`, `UTMC_PASSWORD` |
| Buses | DfT Bus Open Data Service, SIRI-VM location feed | Nothing: without a key it uses DfT's public all-England download (~2.5 MB every 30 s, ~300 MB/hour). A free key from data.bus-data.dft.gov.uk cuts that to a few KB | `BODS_API_KEY` |
| Metro trains + departures | Nexus real-time arrivals feed used by the Pop app | No key - **but not a published open API**, see below | `Metro` section |
| Weather | Open-Meteo | No key (free tier is for non-commercial use) | `Weather:Url` |
| Base map | CARTO dark tiles on OpenStreetMap data | Free API key at carto.com/basemaps/apikey | `VITE_CARTO_KEY` in `frontend/.env.local` |

Any source without credentials, or that cannot be reached, shows **demo data** and the header says so
(`DEMO DATA: …`). Set `AllowDemoData` to `false` in `backend/appsettings.json` to show nothing instead.

All settings live in `backend/appsettings.json` under `NewcastleLive`; each can be overridden with an
environment variable, e.g. `NewcastleLive__Bus__ApiKey`.

### Things to check before going public

- **Metro feed.** It is the feed behind Nexus's own app, reverse-engineered by the community, with no
  published terms. The app polls a spread of 25 stations gently (one request every 1.5 s) and
  identifies itself honestly as `NewcastleLive/1.0`. It sits behind Cloudflare and may refuse
  automated clients, in which case the Metro panel falls back to demo trains. Ask Nexus for permission
  (or an official feed) before streaming it publicly.
- **Train positions are inferred**, not GPS: each train is placed at its last reported station and
  glides towards the next one. Nexus's GPS map feed needs a token this app does not have.
- **Station coordinates** in `backend/Data/metro-stations.json` were entered by hand and are
  approximate. Replace them with NaPTAN coordinates for an accurate line shape.
- **UTMC field names** follow the published v2 specification, which contradicts itself in places
  (e.g. `capacity` vs `carParkCapacity`). The parser accepts either, but check the first live run.
- **Licences/attribution** for each feed must stay on screen (footer text is `Footer` in settings).

## Sound

- **Music** - generated live in the browser, so there is nothing to license. Built like Eno's tape loops:
  nine single notes (soft piano and "aah" voices) each repeat on their own loop length (17-44 s), so they
  keep meeting in new combinations. Levels are the `MIX` constants at the top of `frontend/src/audio.ts`.
- **Chime** - two-tone ding-dong before every announcement; the music dips while the voice speaks.
- **Announcer** - reads the yellow "Now" line every 30 s, cycling through incidents, next Metro,
  camera on screen, journey times, buses, roadworks, car parks, weather and the time.
  - `Speech:Engine = browser` speaks with Kokoro, an open (Apache-2.0) neural voice that runs inside the
    browser - natural British female `bf_emma` by default, `?speaker=af_heart` etc. to change. The model
    (~90 MB) downloads once and is cached. Until it is ready, or if it can't load, the browser's own voice
    is used instead (Edge on Windows has good natural UK voices).
  - `Speech:Engine = piper` renders the voice on the server with Piper (free, offline). Use this for
    the YouTube stream: headless Chrome on Linux has no voices of its own.

URL switches: `?music=0`, `?voice=0`, `?every=45` (seconds between announcements), `?speaker=bf_isabella`.

## YouTube stream

```
# in .env:  YOUTUBE_KEY=xxxx  SPEECH_ENGINE=piper  WITH_PIPER=1
docker compose --profile stream up -d --build
```
Budget roughly 2 CPU cores and 2 GB RAM for 1080p30 software encoding.

## API

| Endpoint | Returns |
|---|---|
| `GET /api/config` | Title, map centre, Metro stations and lines |
| `GET /api/state` | Current snapshot (JSON) |
| `GET /api/stream` | Same snapshot pushed every 3 s (Server-Sent Events) |
| `GET /api/cameras/{id}/image` | Camera still, fetched server-side so the UTMC login never reaches the browser |
| `POST /api/speech` `{ "text": "…" }` | WAV audio (Piper mode only) |
| `GET /api/health` | Per-source status: live / demo / error / off |
