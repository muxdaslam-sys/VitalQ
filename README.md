# VitalQ - Real-Time Hospital OPD Queue & CTAS Triage Platform

[![Tests](https://img.shields.io/badge/Tests-148%2F148%20Passing-brightgreen)](https://github.com/muxdaslam-sys/VitalQ/actions)
[![Release](https://img.shields.io/badge/Release-v1.7.0-blue)](https://github.com/muxdaslam-sys/VitalQ/releases/tag/v1.7.0)
[![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4)](https://dotnet.microsoft.com/)
[![Angular 19](https://img.shields.io/badge/Angular-19-DD0031)](https://angular.dev/)
[![CodeQL](https://img.shields.io/badge/Security-CodeQL%20SAST-2088FF)](https://github.com/muxdaslam-sys/VitalQ/actions/workflows/codeql.yml)

**VitalQ** is an outpatient department (OPD) queue orchestration and clinical triage application built with an **ASP.NET Core 8 Web API** and an **Angular 19 Standalone SPA**. It synchronizes patient queue positions, physician room calls, and Canadian Triage and Acuity Scale (CTAS) vital sign assessments in real time over **SignalR WebSockets** backed by **Redis** and deployed on **Azure Container Apps**.

---

## Live Deployment

- **Web Client**: [VitalQ Web App](https://ca-vitalq-web.politeisland-88851c55.centralindia.azurecontainerapps.io)
- **API Service**: [VitalQ Web API](https://ca-vitalq-api.politeisland-88851c55.centralindia.azurecontainerapps.io)
- **Liveness Probe**: [ca-vitalq-api/health/live](https://ca-vitalq-api.politeisland-88851c55.centralindia.azurecontainerapps.io/health/live)

---

## Architecture Overview

VitalQ enforces a symmetrical 1:1 mapping between domain business logic services and REST API controllers, backed by SignalR real-time synchronization and a multi-tier caching layer:

```
                       +-----------------------------------------+
                       |          SignalR Real-Time Hub          |
                       |             (/hubs/queue)               |
                       +--------------------^--------------------+
                                            | WebSocket Sync (Redis Backplane)
 +------------------------------------------+-----------------------------------------+
 |                                .NET 8 Web API Core                                 |
 |                                                                                    |
 | [AdminController]   [DoctorController]   [NurseController]   [PatientController]   |
 |        ^                   ^                    ^                    ^             |
 |        |                   |                    |                    |             |
 | [AdminService]      [DoctorService]      [NurseService]      [PatientService]      |
 |        |                   |                    |                    |             |
 |        v                   v                    v                    v             |
 | [L1/L2 Cache]      [AgingWorker (60s)]  [CTAS Evaluator]  [Atomic Token Counter]   |
 +--------+-------------------------------------------------------------+-------------+
          | L2 Distributed Cache & Pub/Sub                              | EF Core 8
          v                                                             v
 +-------------------+                         +--------------------------------------+
 |    Redis Cache    |                         |   Azure SQL Serverless / SQL Express |
 | (Internal Ingress)|                         |          (Relational Schema)         |
 +-------------------+                         +--------------------------------------+
```

### Core Clinical & Queue Engines
- **CTAS Acuity Scoring**: Dynamically evaluates urgency (`Red` Base Weight `1000`, `Yellow` Base Weight `500` capped at `999`, `Green` Base Weight `100` capped at `499`) from SpO2, systolic BP, heart rate, temperature, and pain score, with nurse override support and audit reasons.
- **Anti-Starvation Priority Aging (`AgingWorker`)**: Runs every 60 seconds (`BaseWeight + ElapsedWaitingMinutes * 2`), coordinated across scaled-out API replicas via an atomic Redis leader lock. Routine `Green` tokens waiting >= 60 minutes auto-promote base weight from `100` to `500` while enforcing a strict ceiling of `999` below `Red` emergencies (`>= 1000`).
- **Atomic Token & Collision-Proof MRN Generators**: Direct ADO.NET SQL updates generate collision-free `DEPT-YYMMDD-NNN` queue tokens; length-aware sequential MRN generation (`MRN-000001`, scaling past `MRN-1000000` within `NVARCHAR(30)`) uses optimistic database collision retry loops.

---

## Clinical Role Portals

| Clinical Role | Portal Route | Key Capabilities |
| :--- | :--- | :--- |
| **Hospital Administrator** | `/admin/dashboard` | Staff and doctor provisioning, room assignments, status toggling, directory search, and KPI overview. |
| **Consulting Physician** | `/doctor` | Real-time CTAS priority queue, pending triage (`Booked`) visibility, Web Audio chime summons, 3-strike absentee skip handling, `Expired / Cancelled` shift audit tab, longitudinal patient history drawer, and mandatory discharge notes. |
| **Triage Nurse** | `/nurse` | Station-filtered arrival queue, live CTAS vital sign calculation, emergency walk-in intake (with family matching), room queue inspection, and in-app cancellation/transfer modal. |
| **Patient & Dependents** | `/patient` | Live boarding-pass queue view, wait estimates, multi-slip switcher for family dependents, appointment booking, and visit history. |
| **Public Token Tracker** | `/track` | Anonymous lookup by token number showing current queue position, floor/desk wayfinding, room number, and completed discharge summary. |

---

## Security & Session Controls

- **Tab-Isolated Sessions & Lock Notice**: Access tokens and user metadata are stored in `sessionStorage` so credentials clear when the browser session ends, paired with a 15-minute client-side inactivity auto-lock (`IdleTimeoutService`) that displays a Session Locked banner on `/login?reason=idle`.
- **Dedicated Role & Route Error Handling**: `authGuard` directs authenticated users without required role permissions to a `403 Access Denied` view (`/unauthorized`), while unknown routes render a `404 Page Not Found` view (`**`) with role-aware return links. Cold-start gateway timeouts surface clear startup feedback on login and public tracking.
- **Silent Token Rotation**: HttpOnly refresh token cookies paired with an RxJS `shareReplay` mutex prevent concurrent 401 refresh races.
- **Two-Tier Native Rate Limiting**: Global sliding-window limiter (`100 req/min/IP`, bypassed for `/health`) plus strict fixed-window protection (`10 req/min/IP`) on `/api/auth/login`.
- **Concurrency & Exception Hardening**: SQL Server `ROWVERSION` optimistic concurrency on token updates and a global exception handler preventing raw stack traces from leaking to clients.
- **Nginx & Cloud Secret Management**: Production containers enforce `Content-Security-Policy`, `Strict-Transport-Security`, `X-Frame-Options: SAMEORIGIN`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, and `Permissions-Policy`. Azure deployments use System-Assigned Managed Identity for Azure Key Vault and passwordless Azure SQL authentication.

---

## Cloud Infrastructure & CI/CD

### Declarative Infrastructure ([`infra/main.bicep`](infra/main.bicep))
Modular Azure Bicep templates provision and configure:
- **Azure Container Apps Environment**: Hosts external Web (`ca-vitalq-web`) and API (`ca-vitalq-api`) containers with `0-5` replica autoscaling, plus internal TCP-only Redis (`redis:alpine`).
- **Azure SQL Serverless**: `GP_S_Gen5` (`0.5` - `1` vCore) with 60-minute auto-pause and Microsoft Entra authentication.
- **Azure Key Vault & Observability**: Secret storage with Log Analytics `AuditEvent` diagnostics, Application Insights distributed tracing, availability web test templates, and 4 Azure Monitor metric alert rules (`5xx` spike, API memory, API CPU, and SQL CPU).

### CI/CD Quality Gates ([`.github/workflows/`](.github/workflows/))
| Quality Gate | Tooling | Scope |
| :--- | :--- | :--- |
| **Static Security Analysis (SAST)** | GitHub CodeQL (`csharp`, `javascript-typescript`) | Scans pull requests, `main` pushes, and weekly scheduled runs for OWASP Top 10 and CWE issues. |
| **Secret Leak Scanning** | Gitleaks | Inspects commit history against [`.gitleaks.toml`](.gitleaks.toml) before build steps run. |
| **Strict Compilation & Migration Check** | `.NET 8` SDK (`--warnaserror`) + `dotnet-ef 8.0.10` | Enforces zero compiler warnings and validates non-empty `--idempotent` EF Core SQL scripts. |
| **Unified Coverage Scorecard** | Coverlet (XPlat) + Karma Lcov + ReportGenerator | Collects and summarizes backend and frontend code coverage on every CI run. |
| **Container & IaC Validation** | Docker Multi-Stage + Aquasec Trivy + Azure Bicep CLI | Builds `.NET 8` Chiseled and Nginx Alpine images, audits for container CVEs, and validates Bicep syntax. |
| **End-to-End Browser Gate** | Microsoft Playwright (Chromium) | Runs multi-role clinical journey checks in CI and inside the CD pre-deployment stop-gate (`cd.yml`). |

---

## Automated Testing (`148 / 148` Passing)

```
+----------------------------------------------------------------------------------------+
|                           148 AUTOMATED TESTS (100% PASS RATE)                         |
+------------------------------------+-------------------------+-------------------------+
| BACKEND xUNIT & INTEGRATION (102)  | FRONTEND JASMINE (39)   | PLAYWRIGHT E2E (7)      |
| - Auth, Admin, Doctor, Nurse,      | - AuthService (5)       | - Auth RBAC Gate (1)    |
|   Patient & Public Unit Tests      | - AuthGuard (3)         | - Patient Portal (1)    |
| - WebApplicationFactory HTTP &     | - ErrorPage (2)         | - Nurse Station (1)     |
|   Rate-Limiting Integration Tests  | - TokenSlip (2)         | - Doctor Chamber (1)    |
| - PriorityScore & MRN Algorithms   | - CompleteModal (4)     | - Public Tracker (1)    |
| - Concurrency & Scale Stress (4)   | - SkipModal (5)         | - Session Isolation (1) |
| - DbInitializer & Health Check (4) | - ToastService (5)      | - 404/403 & Idle (1)    |
|                                    | - IdleTimeout (5)       |                         |
|                                    | - ClinicalFormat (4)    |                         |
|                                    | - ServerStatus (4)      |                         |
+------------------------------------+-------------------------+-------------------------+
```

### Verified Concurrency & Scale Tests (`ConcurrencyStressTests.cs`)
1. **30-Worker Concurrent Registration Race**: 30 parallel workers generating MRNs simultaneously with optimistic retry loops produce 100% unique MRNs with zero collisions.
2. **100,000-Token Parallel CTAS Benchmark**: Evaluates 100,000 synthetic CTAS tokens via `Parallel.For` in `< 500ms` while validating Red firewall (`>= 1000`), Yellow ceiling (`<= 999`), and Green 60-minute SLA promotion invariants.
3. **Past-1M MRN Scaling**: Verifies sequential generation from `MRN-1000000` to `MRN-1000001` cleanly within the `NVARCHAR(30)` limit.

---

## Local Development & Running Tests

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Node.js 20+ & npm](https://nodejs.org/)
- [SQL Server](https://www.microsoft.com/sql-server) (LocalDB, Express, or Docker)

### Run Locally (CLI)
```bash
# 1. Backend API (http://localhost:5089, Swagger at /swagger)
dotnet restore api/VitalQ.sln
dotnet run --project api/VitalQ.API/VitalQ.API.csproj

# 2. Frontend SPA (http://localhost:4200)
cd web
npm ci
npm start
```

### Run Full Stack via Docker Compose
```bash
docker compose up --build
```
- **Frontend SPA**: `http://localhost:4200`
- **Backend API**: `http://localhost:5089`

### Execute Test Suites
```bash
# Backend: 102 xUnit unit, stress, and HTTP/SQL integration tests
dotnet test api/VitalQ.Tests/VitalQ.Tests.csproj --collect:"XPlat Code Coverage"

# Frontend: 39 Jasmine unit tests (headless Chrome)
npm --prefix web test -- --watch=false --browsers=ChromeHeadlessNoSandbox

# End-to-End: 7 Microsoft Playwright clinical journey tests (Chromium)
npm --prefix web run build && npm --prefix web run e2e

# Load & Stress Benchmarking (optional, requires k6 + local API/Docker)
# See tests/load/README.md or run GitHub Actions workflow "VitalQ Load & Stress Benchmark (k6)"
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/smoke.js
```

### Real `k6` Benchmark Snapshot (`ubuntu-latest`, SQL Server 2022 + Redis + `.NET 8` Release)

Measured via [GitHub Actions Run `52688020440`](https://github.com/muxdaslam-sys/VitalQ/actions/runs/52688020440) (loopback network; excludes internet WAN/TLS latency):

| Profile | Peak VUs | Total Requests | RPS | `p50` | `p95` | 5xx Errors | Rate-Limit Shield (`429`) |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `smoke` | 5 | 200 | 9.9 | 0.68 ms | 35.62 ms | **0%** | 0 |
| `load` | 100 | 18,061 | 179.6 | 0.16 ms | 0.29 ms | **0%** | 11,964 |
| `spike` | 300 | 49,134 | 611.7 | 0.70 ms | 1.52 ms | **0%** | 24,367 |
| `stress` | 500 | 198,789 | 1,983.8 | 0.42 ms | 1.95 ms | **0%** | 66,203 |
| `signalr` | 50 | 1,424 | 21.9 | 0.23 ms | 0.40 ms | **0%** | 34 WS connected |

---

## Repository Guides
- **Universal Architecture & Code Map**: [ARCHITECTURE_MAP.md](ARCHITECTURE_MAP.md)
- **Web Client Commands**: [web/README.md](web/README.md)
- **System Context & Guardrails**: [GEMINI.md](GEMINI.md)
