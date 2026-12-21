# App Rack container image. Build: docker build -t app-rack .
# Run:   docker run -p 127.0.0.1:8888:8080 -v ./data:/data app-rack   (or ./run.sh)

# The SDK always runs natively on the build machine and publishes for the target architecture (amd64 or arm64),
# so a multi-platform build needs no emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY src/AppRack/AppRack.csproj src/AppRack/
RUN dotnet restore src/AppRack/AppRack.csproj -a $TARGETARCH
COPY src/AppRack/ src/AppRack/
RUN dotnet publish src/AppRack/AppRack.csproj -c Release -a $TARGETARCH -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The database, token signing key and cookie keys live here; mount a volume to keep them.
ENV APP_DATA_DIR=/data
VOLUME /data
EXPOSE 8080
# Runs as root so a bind-mounted ./data folder is writable on any host. For a non-root container add
# "USER app" and make the volume writable for UID 1654.
ENTRYPOINT ["dotnet", "AppRack.dll"]
