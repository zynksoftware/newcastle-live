# Headless Chrome showing the dashboard, captured with ffmpeg and pushed to YouTube Live.
FROM debian:bookworm-slim
RUN apt-get update && apt-get install -y --no-install-recommends chromium xvfb pulseaudio ffmpeg fonts-liberation fonts-noto-color-emoji ca-certificates \
    && rm -rf /var/lib/apt/lists/*
COPY stream.sh /stream.sh
RUN chmod +x /stream.sh && useradd -m streamer
USER streamer
ENTRYPOINT ["/stream.sh"]
