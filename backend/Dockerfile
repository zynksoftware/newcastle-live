FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
# Optional announcer voice rendered on the server (needed for the YouTube stream, where the
# browser has no voices of its own). Build with:  --build-arg WITH_PIPER=1
ARG WITH_PIPER=0
RUN if [ "$WITH_PIPER" = "1" ]; then \
      apt-get update && apt-get install -y --no-install-recommends curl ca-certificates && \
      curl -fsSL https://github.com/rhasspy/piper/releases/download/2023.11.14-2/piper_linux_x86_64.tar.gz | tar -xz -C /opt && \
      ln -s /opt/piper/piper /usr/local/bin/piper && mkdir -p /models && \
      curl -fsSL -o /models/en_GB-alba-medium.onnx      https://huggingface.co/rhasspy/piper-voices/resolve/main/en/en_GB/alba/medium/en_GB-alba-medium.onnx && \
      curl -fsSL -o /models/en_GB-alba-medium.onnx.json https://huggingface.co/rhasspy/piper-voices/resolve/main/en/en_GB/alba/medium/en_GB-alba-medium.onnx.json && \
      rm -rf /var/lib/apt/lists/* ; fi
COPY --from=build /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "NewcastleLive.dll"]
