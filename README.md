# Frakeeper

A local photo archive and burst picker built with .NET 10, SQLite and Svelte 5. Preview a shoot, keep one copy of identical bytes, attach a late RAW to an earlier JPEG, and turn your picks into a private album.

**Working prototype.** Single owner, Russian interface, loopback access. The first release uses local CPU measurements. It runs without a cloud account or an AI model download. Camera FTP stays with your existing server, such as SFTPGo.

![Comparing two synthetic focus targets in the actual viewer](docs/screenshots/compare.png)

## Start with Docker Compose

Install Docker with Compose. Run these commands from the repository root. Start with disposable copies of photos in `deploy/sources/ftp` and `deploy/sources/card`. Compose creates those directories if missing.

~~~sh
docker compose -f deploy/compose.yaml up -d --build
docker compose -f deploy/compose.yaml exec archive cat /state/owner-password.txt
~~~

Open [Frakeeper](http://127.0.0.1:5180/). The second command reads the generated password from the private state volume. Keep it private. When you supply `Frakeeper__PasswordFile` or `Frakeeper__Password` the service uses that value instead.

1. Choose **Импортировать**. Select a source and an optional folder, then **Показать план импорта**.
2. Check names, duplicate matches and capture dates. Choose **Начать импорт** to save the batch in SQLite. Copy leaves the source intact. Index references an external library in place.
3. Open **Все кадры** or **Серии**. Select two shots, choose **Сравнить**, zoom, and set stars or a verdict. The viewer supports arrows, `0`–`5`, `P`, `X`, `I` and Ctrl+Z.
4. Select shots and choose **В альбом**. Album order, cover and pinned versions are independent of disk paths.
5. Turn on monitoring under **Источники** if the selected folder should be scanned automatically. Monitoring starts disabled. A periodic scan recovers missed events.

For an existing FTP folder, set `FRAKEEPER_INBOX` and `FRAKEEPER_CARD` to absolute host paths before starting Compose. The default mounts are read-only. `FRAKEEPER_PORT` changes the loopback port. If the NuGet v3 endpoint is unreachable, use `FRAKEEPER_NUGET_SOURCE=https://www.nuget.org/api/v2/` for the build. Stop and start with `docker compose -f deploy/compose.yaml stop` and `docker compose -f deploy/compose.yaml start`. Keep the named volumes. Removing them can destroy the catalogue and managed files.

## How storage works

| Location | Role |
|---|---|
| `/sources/ftp`, `/sources/card` | Configured input roots. The browser only sees logical IDs and relative paths |
| `/library/Originals/YYYY/YYYY-MM-DD` | Managed files grouped by the camera's local calendar day. Missing dates use `_undated` |
| `/state` | File-backed SQLite catalogue, queue, keys, generated password and local catalogue snapshots |
| `/cache` | Rebuildable previews |
| `/backup` | Optional independent replica destination, configured separately |

Keep the database on a local disk. A catalogue snapshot contains decisions and references. Protect the original files with a separate backup as well. See the [backup and recovery instructions](docs/restore.md) and [deployment guide](docs/release.md).

- File identity uses verified SHA-256 and length. Similar pictures remain distinct. JPEG, ARW and an unambiguous XMP can represent one capture. MP4 playback depends on the browser codec.
- Ranking considers sharpness and clipping. The reviewer can override a choice or undo it. Exposure brackets stay together for review. A reject rating never deletes a file.
- Move is disabled in the default configuration. Enabling it requires an explicitly writable temporary source, `AllowMove` for that root and an explicit choice in the UI. Use it only after checking recovery with copies. Never grant it to a camera card.

## Other platforms

The [Containerfile](Containerfile) builds an OCI image. Linux amd64 and emulated Linux arm64 were exercised under Docker and Podman. The Podman test used a temporary single-UID namespace. [Apple Silicon packaging](packaging/macos/README.md) includes the .NET runtime and media tools. Native execution on a Mac is still unverified. See the [verification matrix](docs/verification.md) for what was actually tested.

## Run locally

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Node.js 24 LTS. Put ExifTool, FFmpeg and FFprobe on PATH for RAW extraction and video support. Linux also needs libvips. NuGet supplies the native libvips binary for Windows x64 and macOS arm64.

From the repository root, set an absolute `Frakeeper__Home` in the API process environment. If omitted, the native app creates a `Frakeeper` folder under local application data. The default source is `Incoming` under that directory. The generated owner password is in `state/owner-password.txt`. Run the server in one terminal and the frontend in another.

~~~sh
dotnet tool restore
dotnet run --project backend/src/Frakeeper.Api
~~~

~~~sh
npm --prefix frontend ci
npm --prefix frontend run dev
~~~

Open [the Vite client](http://127.0.0.1:5173/). Vite proxies `/api` and `/hubs` to [Kestrel](http://127.0.0.1:5180/api/health). The [OpenAPI document](http://127.0.0.1:5180/openapi/v1.json) is enabled in Development. See the [HTTP examples](backend/src/Frakeeper.Api/Frakeeper.http).

## Verify the build

~~~sh
dotnet build Frakeeper.slnx -c Release
dotnet test Frakeeper.slnx -c Release --no-build
npm --prefix frontend run check
npm --prefix frontend test
npm --prefix frontend run build
~~~

For the opt-in media tests, follow the [fixture guide](testdata/README.md) and set `FRAKEEPER_BENCH` to the directory containing `controls` and `sequences`. Install Chromium for Playwright or set `PLAYWRIGHT_CHANNEL=chrome` to use Chrome. Run `npm --prefix frontend run test:browser` for local UI tests with a simulated API. The [verification guide](docs/verification.md) also covers the real server workflow.

## Run the combined package

Build the frontend first. Publishing copies `frontend/dist` into `wwwroot`. Stop the development API if it is using port 5180.

~~~sh
dotnet publish backend/src/Frakeeper.Api -c Release -o artifacts/smoke
cd artifacts/smoke
dotnet Frakeeper.Api.dll --urls http://127.0.0.1:5180
~~~

Open [the combined application](http://127.0.0.1:5180/). This framework-dependent package uses the ASP.NET Core 10 runtime. Run `node --test tests/smoke/published.test.mjs` from the repository root in another terminal.

## Repository map

| Path | Responsibility |
|---|---|
| [Domain](backend/src/Frakeeper.Domain) | Layout, compatibility, visual features, grouping and selection rules |
| [Application](backend/src/Frakeeper.Application) | Use cases, service contracts and preview registry |
| [Infrastructure](backend/src/Frakeeper.Infrastructure) | EF Core migrations, storage, media processes, data access, workers and recovery |
| [API](backend/src/Frakeeper.Api) | Endpoints, owner session, SignalR and the built client |
| [Frontend](frontend/src) | Svelte 5, TypeScript, local styles, fonts and navigation |
| [Backend tests](backend/tests) | Unit tests and integration tests against file-backed SQLite |
| [Frontend tests](frontend/tests) | Vitest and Playwright with accessibility checks |
| [Smoke tests](tests/smoke) | Published package, browser flow and cross-platform replay |

## Project notes

The design documents are in Russian. Start with the [product brief](docs/PRD.md), [MVP acceptance criteria](docs/MVP.md) and [architecture](docs/ARCHITECTURE.md). The [implementation plan](docs/tasks/plan.md) links to the [task checklist](docs/tasks/todo.md). The [phase 0 comparison](bench/comparison.md) and [reuse decision](docs/decisions/001-reuse.md) explain the choice of a local technical analyzer. See [AGENTS.md](AGENTS.md) for development conventions and [project skills](.agents/README.md) for upstream sources and licenses.
