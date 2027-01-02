![Frakeeper — a kingfisher burst with the selected frame highlighted](docs/screenshots/frakeeper.webp)

<h1 align="center">From camera to private gallery</h1>

<p align="center">
  <strong>Keep every original. Pick the best frame. Share the album.</strong><br>
  A self-hosted photo manager for photographers who shoot in bursts, work with RAW files and want control over where their photos live.
</p>

<p align="center">
  <a href="#quick-start"><strong>Quick start</strong></a> &nbsp; · &nbsp;
  <a href="#camera-uploads">Camera uploads</a> &nbsp; · &nbsp;
  <a href="#storage-options">Storage options</a> &nbsp; · &nbsp;
  <a href="#guest-galleries">Guest galleries</a> &nbsp; · &nbsp;
  <a href="#verify-the-build">Development</a>
</p>

## One shoot, one library

Send a JPEG from the camera while you are still out shooting. Give it four stars and pin it to an album. Import the card later. Frakeeper recognizes the duplicate JPEG, attaches the matching Sony ARW to the same shot and keeps your rating and album cover intact.

| **01 · Receive** | **02 · Review** | **03 · Deliver** |
| --- | --- | --- |
| Accept passive FTP uploads, watch an incoming folder or preview a card import. See duplicates and naming conflicts before copying. | Compare two frames at the same zoom. Check sharpness and clipping, protect exposure brackets and override any suggestion. | Order the photos, choose a cover and pin the version you want people to see. Send one link per album and revoke it at any time. |

### Built around the original files

- **Byte-verified imports.** Frakeeper checks length and SHA-256, preserves the camera's local day and puts undated files in a separate folder. Similar images remain distinct.
- **A timeline for photos and video.** Browse JPEG, Sony ARW, HEIF stills and MP4 together. Search by name and filter by date, camera, rating decision or tag. Link an unambiguous XMP sidecar to its photo.
- **Local burst selection.** CPU analysis suggests a lead frame and explains close calls. Use synchronized pan and zoom, keyboard shortcuts, stars and undo. Rejecting a frame never deletes it.
- **A recoverable catalogue.** SQLite tracks the queue, file locations, decisions and albums. Resume interrupted work, verify a second copy and restore a catalogue snapshot into a fresh directory.

> **Field check · Sony α7C II on Apple Silicon**
>
> 355 originals across 307 shots, including 48 RAW + JPEG pairs and 17 videos. All 355 files matched their source hashes after recovery. A second import added zero files. [Read the verification notes](docs/verification.md).

## Quick start

The gallery kit includes the web app, a private [SeaweedFS](https://github.com/seaweedfs/seaweedfs) S3 bucket and a camera FTP receiver built with [pyftpdlib](https://github.com/giampaolo/pyftpdlib). It runs on one host. No cloud account, GPU or model download is required.

Install Podman with a Compose provider, OpenSSL and a POSIX shell. Start the Podman machine first on macOS. Run from the repository root.

~~~sh
./deploy/gallery.sh
./deploy/gallery.sh exec -T archive cat /state/owner-password.txt
~~~

Open **[Frakeeper on localhost](http://127.0.0.1:5180/)** and sign in with the generated owner password. The second command displays a secret. Keep it out of logs and screenshots.

1. Put a few test copies in `deploy/sources/card`. Select the card source, review the plan and start a **Copy** import. The card mount is read-only.
2. Open the timeline, select two shots and compare them. Use `0`–`5` for stars, `P` to pick, `X` to reject and Ctrl+Z to undo.
3. Add your picks to an album. Choose the cover, arrange the shots and open the sharing dialog when you are ready.

The kit starts on loopback. Keep the generated files in `deploy/.private/` private and backed up. Stop with `./deploy/gallery.sh stop` and resume with `./deploy/gallery.sh start`. Preserve the named volumes. Removing them can destroy your library.

**Project status** · Working single-owner prototype. The current interface is in Russian. Review the [platform matrix](docs/verification.md) before relying on a deployment for irreplaceable originals.

### Take the kit to another host

After a successful Podman build, run `./deploy/package-gallery.sh` to export the app, FTP receiver and SeaweedFS images with the launcher and checksum. The archive is specific to the build machine's Linux container architecture. Extract it on a matching Podman host and run `./start.sh` in the extracted folder. The launcher loads the images and generates fresh credentials. Data volumes and existing credentials stay on the original host.

## Camera uploads

The kit creates a dedicated inbox. See the [Sony setup guide](deploy/README.md#sony-α7c-ii-ilce-7cm2). Only the receiver can write to it. Frakeeper monitors it automatically in a new catalogue, recognizes completed uploads and copies them into the archive. Keep enough space for incoming files. Copy leaves them in place.

On a **trusted private network**, set the host's LAN address before starting the kit. Use a fixed address that the camera can reach. The example below uses a documentation address.

~~~sh
export FRAKEEPER_FTP_HOST=192.0.2.10
./deploy/gallery.sh
~~~

| Camera setting | Value |
| --- | --- |
| Host name and port | Your server's LAN address and `2121` |
| User name | `camera` |
| Password | The value of `CAMERA_PASSWORD` in `deploy/.private/camera.env` |
| Passive mode | On. Allow TCP ports `30000–30004` from the camera |
| Destination | `/` |

On a Sony α7C II, [register the server](https://helpguide.sony.net/di/ftp_2360/v1/en/contents/FTP_server_registration.html), then enable [automatic transfer](https://helpguide.sony.net/di/ftp_2360/v1/en/contents/auto_transfer.html). Start with one JPEG. The receiver speaks plain FTP. Credentials and media travel unencrypted. Restrict the ports to the camera network and keep them off the public internet.

## Storage options

| Deployment | Original files | How to start |
| --- | --- | --- |
| **Gallery kit** | Private S3 objects on a persistent SeaweedFS volume | `./deploy/gallery.sh` |
| **External S3** | A private bucket in Yandex Object Storage or a compatible service | Point `FRAKEEPER_S3_CONFIG` at a private environment file |
| **Local disk** | Date-based folders under `/library/Originals` | [Standalone Compose](#start-with-docker-compose) or the [native Mac package](packaging/macos/README.md) |
| **Index in place** | Existing external files stay where they are | Choose Index for a source in the app |

### Connect an external bucket

Use a fresh deployment with a dedicated bucket or prefix. Create the bucket first. The app uses the AWS SDK with path-style requests and checks every uploaded object by reading it back. Allow object reads, writes and multipart operations. See [Yandex's .NET setup](https://yandex.cloud/en/docs/storage/tools/aws-sdk-net).

Save the following settings in a file outside the repository, readable only by the service operator. Replace the sample values with your own.

~~~dotenv
Frakeeper__S3__Endpoint=https://storage.yandexcloud.net
Frakeeper__S3__Region=ru-central1
Frakeeper__S3__Bucket=your-private-bucket
Frakeeper__S3__Prefix=frakeeper
Frakeeper__S3__AccessKey=your-access-key
Frakeeper__S3__SecretKey=your-secret-key
~~~

~~~sh
export FRAKEEPER_S3_CONFIG="$HOME/.config/frakeeper/storage.env"
./deploy/gallery.sh
~~~

With that variable set, the kit starts the app and FTP receiver without the local object server. Keep the same configuration for subsequent commands. Switching endpoints does not migrate existing originals. S3 keys use content hashes. The catalogue retains readable names, capture days and associations. The S3 integration was exercised against SeaweedFS in Podman. A live Yandex bucket has not been tested.

Keep SQLite and its keys on local disk in `/state`. The app uses `/cache` for previews and temporary transfers. Allow space for the largest concurrent files. Full read-back verification and media requests can incur S3 transfer costs. Back up the catalogue **and** originals independently. A bucket on the same host is not an independent backup. [Recovery guide](docs/restore.md).

## Guest galleries

Every album starts private. The owner chooses when to create a unique `/a/{guid}` address.

| Access | What a visitor needs |
| --- | --- |
| Private | No guest page is available |
| Link | The unlisted URL |
| Password | The URL and a separate album password |

Guests see a responsive cover, two grid sizes and a full-screen viewer with swipe and keyboard navigation. The gallery follows the album's current order and pinned versions. It serves resized JPEGs without EXIF and video posters. Original MP4 playback is a separate opt-in that can expose audio and metadata. Original photos, file paths and owner ratings stay private.

Changing access replaces the link and invalidates earlier guest sessions. Revocation prevents new requests. A visitor can retain anything already downloaded.

For remote guests, set `FRAKEEPER_PUBLIC_URL` to a dedicated HTTPS origin and configure a reverse proxy that preserves the host header and serves only guest routes and client assets. Keep the owner app on loopback and disable request-path logging for guest links. [Deployment instructions](deploy/README.md#publish-a-gallery-on-a-dedicated-host).

## Start with Docker Compose

For a local filesystem archive with an existing inbox, use the smaller standalone stack. It starts with monitoring disabled.

~~~sh
docker compose -f deploy/compose.yaml up -d --build
docker compose -f deploy/compose.yaml exec archive cat /state/owner-password.txt
~~~

Set `FRAKEEPER_INBOX` and `FRAKEEPER_CARD` to absolute host paths before starting. The default mounts are read-only. `FRAKEEPER_PORT` changes the loopback port. If the NuGet v3 endpoint is unreachable, use `FRAKEEPER_NUGET_SOURCE=https://www.nuget.org/api/v2/` for the build.

Move is disabled by default and unavailable in S3 mode. On local storage it requires an explicitly writable temporary source, `AllowMove` and an explicit choice in the UI. Never enable it for a camera card.

## Run locally

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Node.js 24 LTS. Put ExifTool, FFmpeg and FFprobe on PATH for RAW extraction, HEIF previews and video support. Linux also needs libvips. NuGet supplies the native libvips binary for Windows x64 and macOS arm64.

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

For the opt-in media tests, follow the [fixture guide](testdata/README.md) and set `FRAKEEPER_BENCH` to the directory containing `controls` and `sequences`. Install Chromium for Playwright or set `PLAYWRIGHT_CHANNEL=chrome` to use Chrome. Run `npm --prefix frontend run test:browser` for local UI tests with a simulated API. The [verification guide](docs/verification.md) also covers the real server workflow. The [FTP smoke test](tests/smoke/camera.py) and [guest gallery test](tests/smoke/gallery.mjs) require an isolated test library. Run `python3 tests/smoke/test_macos_pack.py` to exercise the package download cache without fetching binaries.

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
