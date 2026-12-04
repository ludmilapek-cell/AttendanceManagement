# AttendanceManagement

Multi-tenant time clock (clock in / clock out) built with ASP.NET Core, EF Core, SQL Server and React.
Design documents live in [docs/plans](docs/plans).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (pinned in `global.json`)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/). On Apple Silicon, enable
  *Settings → General → Use Rosetta for x86_64/amd64 emulation*: SQL Server only ships an amd64 image.

## Local database

```sh
docker compose up -d     # starts SQL Server 2022 on localhost:1433
docker compose ps        # wait until the status is "healthy"
```

- Login: `sa`, password `Attendance_Dev_2026!`. This is a development-only default. To override it, put
  `MSSQL_SA_PASSWORD=...` in an untracked `.env` file next to `docker-compose.yml`.
- `docker compose down` stops the server and keeps the data. `docker compose down -v` also deletes it.

The schema (EF Core migrations) and seed data are added in a later step.

## Layout

| Project | Role |
|---|---|
| `src/AttendanceManagement.Domain` | Entities, value objects, invariants. No dependencies. |
| `src/AttendanceManagement.Application` | Use cases and ports. Depends on Domain only. |
| `src/AttendanceManagement.Infrastructure` | EF Core, Identity, external time client. |
| `src/AttendanceManagement.Api` | ASP.NET Core host: endpoints, authentication, composition root. |
| `tests/AttendanceManagement.UnitTests` | Unit tests and architecture rules. |
| `tests/AttendanceManagement.IntegrationTests` | API tests with `WebApplicationFactory`. |

The system clock is banned at build time in Domain, Application and Infrastructure. Punch times come only from
the external Europe/Zurich time API (see [CLAUDE.md](CLAUDE.md)).

## Build and test

```sh
dotnet build
dotnet test
```
