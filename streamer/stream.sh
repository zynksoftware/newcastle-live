#!/bin/sh
# Env: PAGE_URL (dashboard address), YOUTUBE_KEY (stream key from YouTube Studio), optional WIDTH/HEIGHT/FPS/BITRATE
set -eu
: "${PAGE_URL:=http://web/}" "${WIDTH:=1920}" "${HEIGHT:=1080}" "${FPS:=30}" "${BITRATE:=4500k}"
: "${YOUTUBE_KEY:?Set YOUTUBE_KEY to your YouTube stream key}"
export DISPLAY=:99 XDG_RUNTIME_DIR=/tmp/run; mkdir -p "$XDG_RUNTIME_DIR"

Xvfb :99 -screen 0 "${WIDTH}x${HEIGHT}x24" -nolisten tcp &
pulseaudio -D --exit-idle-time=-1
pactl load-module module-null-sink sink_name=live >/dev/null
pactl set-default-sink live
sleep 2

chromium --no-sandbox --kiosk --no-first-run --disable-infobars --hide-scrollbars \
  --autoplay-policy=no-user-gesture-required --window-position=0,0 --window-size="${WIDTH},${HEIGHT}" \
  --user-data-dir=/tmp/chrome "$PAGE_URL" &
sleep 8

exec ffmpeg -loglevel warning -thread_queue_size 1024 -f x11grab -draw_mouse 0 -framerate "$FPS" -video_size "${WIDTH}x${HEIGHT}" -i :99 \
  -thread_queue_size 1024 -f pulse -i live.monitor \
  -c:v libx264 -preset veryfast -pix_fmt yuv420p -b:v "$BITRATE" -maxrate "$BITRATE" -bufsize 9000k -g $((FPS * 2)) \
  -c:a aac -b:a 128k -ar 44100 \
  -f flv "rtmp://a.rtmp.youtube.com/live2/${YOUTUBE_KEY}"
