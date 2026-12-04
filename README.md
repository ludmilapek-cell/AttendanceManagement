# AttendanceManagement

Multi-tenant time clock (clock in / clock out) built with ASP.NET Core, EF Core, SQL Server and React.
Design documents live in [docs/plans](docs/plans).

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (pinned in `global.json`)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/). On Apple Silicon, SQL Server only ships an
  amd64 image and crashes under the default emulation. In *Settings → General → Virtual Machine Options*:
  - set **Virtual Machine Manager** to **Apple Virtualization framework**
  - enable **Use Rosetta for x86_64/amd64 emulation on Apple Silicon**
  - click **Apply & restart**

## Local database

```sh
docker compose up -d     # starts SQL Server 2022 on localhost:1433
docker compose ps        # wait until the status is "healthy"
```

- Login: `sa`, password `Attendance_Dev_2026!`. This is a development-only default. To override it, put
  `MSSQL_SA_PASSWORD=...` in an untracked `.env` file next to `docker-compose.yml`, and update the connection string
  in `src/AttendanceManagement.Api/appsettings.Development.json`.
- `docker compose down` stops the server and keeps the data. `docker compose down -v` also deletes it.

### Schema and demo data

In the `Development` environment the API creates and migrates the `AttendanceManagement` database on startup,
and seeds demo data if there are no tenants yet (`Database:MigrateOnStartup` / `Database:SeedDemoData` in
`appsettings.Development.json`; both are off by default in other environments):

```sh
dotnet run --project src/AttendanceManagement.Api
```

Demo users (password **`Demo-Password-2026`** for all; development only):

| Tenant | Email | Roles |
|---|---|---|
| Alpenblick AG | `admin@alpenblick.test` | TenantAdmin, Employee |
| Alpenblick AG | `anna.muster@alpenblick.test`, `beat.keller@alpenblick.test` | Employee |
| Seeblick GmbH | `admin@seeblick.test` | TenantAdmin, Employee |
| Seeblick GmbH | `claudia.meier@seeblick.test`, `daniel.weber@seeblick.test` | Employee |

No shifts are seeded: every punch time must come from the external time API.

Migrations without starting the API (the EF tool is a local tool, see `dotnet-tools.json`):

```sh
dotnet tool restore
dotnet ef database update -p src/AttendanceManagement.Infrastructure -s src/AttendanceManagement.Infrastructure
dotnet ef migrations add <Name> -p src/AttendanceManagement.Infrastructure -s src/AttendanceManagement.Infrastructure -o Persistence/Migrations
```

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
dotnet test     # integration tests need the SQL Server container to be running
```

Integration tests create a throw-away database (`AttendanceManagement_IT_<guid>`) with the real migrations and drop it
afterwards; they never touch the development database. Set `ATTENDANCE_TEST_SQL` to use another SQL Server.
