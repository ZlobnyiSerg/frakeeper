# Frakeeper contributor guide

Frakeeper is a self-hosted photo manager. The .NET 10 and Svelte 5 prototype covers import, local review, recovery and private albums. Check [the task list](docs/tasks/todo.md) and [verification matrix](docs/verification.md) for the limits of tested support. Keep [the plan](docs/tasks/plan.md), [MVP acceptance criteria](docs/MVP.md) and [architecture](docs/ARCHITECTURE.md) consistent with changes.

## Working in this repository

- Use English for code, API names and the public README. Maintain the design documents in Russian. When documenting the Sony α7C II (ILCE-7CM2) for Russian readers, keep camera menu labels and messages in English.
- Follow the active user request. Keep changes scoped to the current task. Preserve existing behavior and unrelated work.
- Use the repository root as the working directory for the commands below. The server and client have independent build and test paths. Read the relevant skill before editing its area.
- Keep the MVP pipeline fixed. A configurable rules engine, public sharing and external AI belong to later decisions. Do not send images to external services during tests.

## Project skills

| When | Skill |
|---|---|
| Minimal API endpoints, HTTP semantics, errors or OpenAPI | [dotnet-webapi](.agents/skills/dotnet-webapi/SKILL.md) |
| EF Core query correctness, efficiency, paging or context lifetimes | [optimizing-ef-core-queries](.agents/skills/optimizing-ef-core-queries/SKILL.md) |
| Reading or changing Svelte components and modules | [svelte-code-writer](.agents/skills/svelte-code-writer/SKILL.md) and [svelte-core-bestpractices](.agents/skills/svelte-core-bestpractices/SKILL.md) |

Keep the upstream skill files and their licenses together. See [provenance](.agents/README.md) when refreshing them.

## Dependency boundaries

- `backend/src/Frakeeper.Domain` is pure C# 14. Keep photo identity, grouping and selection rules independent of HTTP, EF Core, paths on disk, external executables and the system clock.
- `Frakeeper.Application` references Domain only. Put use cases, I/O interfaces and workflow decisions here. Depend on narrow interfaces owned by the caller.
- `Frakeeper.Infrastructure` implements those interfaces. It owns filesystem access, EF Core migrations, SQLite, media processes and job persistence. Use a short-lived context per operation. Do not hold a write transaction while reading a photo or running a decoder.
- `Frakeeper.Api` composes services and exposes Minimal APIs. Keep handlers thin. Map request and response DTOs explicitly. Never send absolute disk paths or EF entities to the client. Keep OpenAPI metadata and `Frakeeper.http` current.
- `frontend/src` uses Svelte 5 runes, TypeScript and Vite. Keep transport code in `src/lib/api`, UI in components and feature folders, and tests outside production code. Treat SignalR as a progress hint and reload canonical state over HTTP on reconnect.
- Commit source and `frontend/package-lock.json`. Build output belongs in ignored folders. Centralize .NET package versions in `Directory.Packages.props`.
- Tests belong in `backend/tests/Frakeeper.UnitTests`, `backend/tests/Frakeeper.IntegrationTests`, `frontend/tests` and `tests/smoke`. Exercise actual file-backed SQLite for persistence and recovery tests.

## Protect original media

- Use synthetic fixtures or isolated authorized copies in temporary directories. Never use a live FTP inbox, photo archive or memory card as a test fixture. Keep keys, private files, EXIF dumps and user paths out of commits, test logs and snapshots.
- Preserve capture-local time and its known offset. Treat missing timestamps explicitly. Exclude unfinished uploads and recover missed filesystem events by rescanning.
- Deduplicate individual files by verified content. A JPEG arriving first must not suppress a later RAW. Visual similarity can propose a reversible grouping. A ranking or rejection must never delete an original.
- Index and Copy preserve source bytes. Only the explicit Move policy may clean up a verified temporary source after all required copies and catalogue writes have succeeded. Recheck source identity before cleanup. Never overwrite another original.
- Use owner-authorized routes to deliver media. Only built client assets belong in the static web root. Preserve human decisions across re-analysis. Publication requires an explicit owner action.

## Verification

Run the checks for changed areas. Report anything that could not be exercised.

~~~sh
dotnet build Frakeeper.slnx -c Release
dotnet test Frakeeper.slnx -c Release --no-build
npm --prefix frontend ci
npm --prefix frontend run check
npm --prefix frontend test
npm --prefix frontend run build
~~~

For Svelte components run the autofixer from the skill on each changed component. For packaging, routing or integration changes, follow [the combined package instructions](README.md#run-the-combined-package) and run `node --test tests/smoke/published.test.mjs`. Verify with real platforms before claiming Docker, Podman or macOS support.
