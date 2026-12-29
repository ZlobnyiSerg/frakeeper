# Frakeeper

A self-hosted photo manager for organizing originals, skipping exact duplicates, and picking the best shots from each burst.

**Status — initial scaffold.** The ASP.NET Core API exposes a health check. The Svelte client displays the connection status. Photo import, storage, ranking, and albums are on the [roadmap](docs/ROADMAP.md). Starting this version does not scan your filesystem.

## Run locally

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Node.js 24 LTS](https://nodejs.org/) with npm. From the repository root, start the API in one terminal.

~~~sh
dotnet run --project backend/src/Frakeeper.Api
~~~

Start the client in a second terminal.

~~~sh
npm --prefix frontend ci
npm --prefix frontend run dev
~~~

Open [Frakeeper](http://127.0.0.1:5173/). Vite proxies API requests to [Kestrel](http://127.0.0.1:5180/api/health). The [OpenAPI document](http://127.0.0.1:5180/openapi/v1.json) is available in Development.

## Verify the build

~~~sh
dotnet build Frakeeper.slnx -c Release
dotnet test Frakeeper.slnx -c Release --no-build
npm --prefix frontend run check
npm --prefix frontend test
npm --prefix frontend run build
~~~

## Run the combined package

Build the frontend first. Publishing copies `frontend/dist` into the package's `wwwroot`. Stop the development API if it is using port 5180.

~~~sh
dotnet publish backend/src/Frakeeper.Api -c Release -o artifacts/smoke
cd artifacts/smoke
dotnet Frakeeper.Api.dll --urls http://127.0.0.1:5180
~~~

Open [the combined application](http://127.0.0.1:5180/). The package uses the ASP.NET Core 10 runtime. Node.js is only needed for development, building the client and running the smoke tests. Run the tests from the repository root in another terminal.

~~~sh
node --test tests/smoke/published.test.mjs
~~~

## Repository map

| Path | Responsibility |
|---|---|
| [Domain](backend/src/Frakeeper.Domain) | Photo identity, grouping and selection rules |
| [Application](backend/src/Frakeeper.Application) | Use cases and interfaces for external services |
| [Infrastructure](backend/src/Frakeeper.Infrastructure) | Storage, media tools and background jobs |
| [API](backend/src/Frakeeper.Api) | HTTP endpoints, composition and delivery of the built client |
| [Frontend](frontend/src) | Svelte 5, TypeScript and the API client |
| [Backend tests](backend/tests) | Project boundaries and HTTP integration tests |
| [Frontend tests](frontend/tests) | Vitest tests for client behavior |
| [Smoke tests](tests/smoke) | HTTP checks against the published application |

The domain, application and infrastructure projects establish dependency boundaries. The photo features described above are planned work.

## Project notes

The design documents are in Russian. Start with the [product brief](docs/PRD.md), [MVP acceptance criteria](docs/MVP.md) and [architecture](docs/ARCHITECTURE.md). The [implementation plan](docs/tasks/plan.md) links to the [task checklist](docs/tasks/todo.md).

The [phase 0 comparison](bench/comparison.md) and [reuse decision](docs/decisions/001-reuse.md) describe the import and ranking experiments. Run `python bench/verify.py` with Python 3.11+ to check the published observations without any personal media. See the [fixture guide](testdata/README.md) for byte-level verification.

See [AGENTS.md](AGENTS.md) for development conventions and [project skills](.agents/README.md) for upstream sources and licenses.
