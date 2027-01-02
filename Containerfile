# syntax=docker/dockerfile:1
ARG BUILDPLATFORM
FROM --platform=$BUILDPLATFORM docker.io/library/node:24-bookworm-slim AS web
WORKDIR /work/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/index.html frontend/vite.config.ts frontend/tsconfig.json frontend/svelte.config.js ./
COPY frontend/src ./src
COPY frontend/public ./public
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG TARGETARCH
WORKDIR /work
COPY Directory.Packages.props Directory.Build.props global.json ./
COPY backend/src/Frakeeper.Api/*.csproj backend/src/Frakeeper.Api/
COPY backend/src/Frakeeper.Application/*.csproj backend/src/Frakeeper.Application/
COPY backend/src/Frakeeper.Domain/*.csproj backend/src/Frakeeper.Domain/
COPY backend/src/Frakeeper.Infrastructure/*.csproj backend/src/Frakeeper.Infrastructure/
ARG NUGET_SOURCE=https://api.nuget.org/v3/index.json
RUN dotnet restore backend/src/Frakeeper.Api -a "$TARGETARCH" -p:UseAppHost=false --source "$NUGET_SOURCE"
COPY backend/src ./backend/src
COPY --from=web /work/frontend/dist ./frontend/dist
RUN dotnet publish backend/src/Frakeeper.Api -c Release -a "$TARGETARCH" --no-self-contained --no-restore -p:UseAppHost=false -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS runtime
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
    libvips42t64 libheif-plugin-libde265 libimage-exiftool-perl ffmpeg && \
    rm -rf /var/lib/apt/lists/* && \
    install -d -o app -g app -m 0700 /state /cache /library /sources/ftp /sources/card
WORKDIR /app
COPY --from=build /publish ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Frakeeper__Home=/srv/frakeeper Frakeeper__State=/state Frakeeper__Cache=/cache Frakeeper__Library=/library \
    Frakeeper__Sources__0__Id=ftp Frakeeper__Sources__0__Name=Incoming Frakeeper__Sources__0__Path=/sources/ftp \
    Frakeeper__Sources__1__Id=card Frakeeper__Sources__1__Name=Card Frakeeper__Sources__1__Path=/sources/card \
    VIPS_CONCURRENCY=2 DOTNET_EnableDiagnostics=0
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "Frakeeper.Api.dll"]
