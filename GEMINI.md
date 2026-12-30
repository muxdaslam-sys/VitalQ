# VitalQ - System Architecture & Context Memory

> **Last Updated**: 2026-12-30  
> **Repository Root**: `d:\Projects\VitalQ`  
> **Monorepo Structure**: `api/` (.NET 8 Web API & Test Suite) & `web/` (Angular 19 SPA)  
> **Backend Status**: 100% Completed, Symmetrical, Hardened & Verified (.NET 8 Web API & 102 xUnit/Integration Tests)  
> **Frontend Status**: 100% Completed, Standalone, OnPush & Verified (Angular 19, 39 Jasmine Tests & 7 Playwright E2E Tests)  
> **Database**: Microsoft SQL Server Express (Local) & Azure SQL Serverless (Private Managed Identity Connection)  
> **Cloud Status**: Modules 2, 3, 4, 5, 6, 7 & 8 Completed: Live on Azure Container Apps with Serverless Azure SQL Database (Managed Identity), Redis Distributed Cache, Application Insights APM, Azure Key Vault, Azure Bicep IaC, Azure Monitor Metric Alerting, Availability Test Templates, and Trivy CVE Scanners  
> **Live Web Client**: [ca-vitalq-web](https://ca-vitalq-web.politeisland-88851c55.centralindia.azurecontainerapps.io)  
> **Live API Service**: [ca-vitalq-api](https://ca-vitalq-api.politeisland-88851c55.centralindia.azurecontainerapps.io)  
> **Live Health Endpoint**: [ca-vitalq-api/health/live](https://ca-vitalq-api.politeisland-88851c55.centralindia.azurecontainerapps.io/health/live) (HTTP 200 Healthy)  
> **Real-Time Engine**: ASP.NET Core SignalR WebSockets (`/hubs/queue`) with Redis Scale-Out Backplane  
> **Test Coverage**: 148 Automated Tests Across the Stack (102 Backend xUnit + 39 Frontend Jasmine + 7 Playwright E2E, 100% Pass Rate)  
> **Active Branch**: `main`  
> **Release Tag**: `v1.7.0`  
> **SDLC Completeness**: 100% Completed (Phases 19-23 Enterprise SDLC Roadmap Completed)

---

## 1. Master Documentation & Knowledge Index

This central index provides direct links to all specialized documentation files across the repository:

| Document | File Path | Scope & Primary Purpose |
| :--- | :--- | :--- |
| **Project Master State** | [`PROJECT_STATE.md`](file:///d:/Projects/VitalQ/PROJECT_STATE.md) | Local-only historical log (`.gitignore`d) of all 23 completed development phases, database schema, and detailed architectural audit records. |
| **Public README** | [`README.md`](file:///d:/Projects/VitalQ/README.md) | Public repository overview, badges, clinical role feature summaries, architecture diagrams, and test scorecards. |
| **Universal Architecture Map** | [`ARCHITECTURE_MAP.md`](file:///d:/Projects/VitalQ/ARCHITECTURE_MAP.md) | Single-source-of-truth map covering backend (`api/`), frontend (`web/`), token lifecycle graph, RBAC/SBAC matrix, SignalR channels, CTAS thresholds, and file pointers. |
| **Web Client Guide** | [`web/README.md`](file:///d:/Projects/VitalQ/web/README.md) | Angular developer guide, npm commands, Karma unit test & Playwright E2E commands, and build targets. |
| **Azure Bicep IaC** | [`infra/main.bicep`](file:///d:/Projects/VitalQ/infra/main.bicep) | Declarative multi-module Azure Bicep Infrastructure as Code orchestrator for Container Apps, SQL, Key Vault, and Telemetry. |
| **CI/CD Pipelines** | [`.github/workflows/ci.yml`](file:///d:/Projects/VitalQ/.github/workflows/ci.yml) | Automated build, security scanning (CodeQL, Gitleaks, Trivy), unit/integration/E2E test gates, Azure Container Apps CD (`cd.yml`), and manual `k6` load benchmark (`load-test.yml`). |
| **Load & Stress Suite** | [`tests/load/README.md`](file:///d:/Projects/VitalQ/tests/load/README.md) | `k6` smoke, load, spike, stress, and SignalR WebSocket benchmark scripts with plain-English metric guide. |

---

## 2. Symmetrical 1:1 Architecture (Services ↔ Controllers)

VitalQ strictly enforces a 1:1 symmetrical pattern between domain services and API controllers:

```
BUSINESS LOGIC SERVICES                    API CONTROLLERS
────────────────────────                    ───────────────
1. DoctorService              ──────►       1. DoctorController  (/api/doctor)
2. NurseService               ──────►       2. NurseController   (/api/nurse)
3. PatientService             ──────►       3. PatientController (/api/patient)
4. PublicService              ──────►       4. PublicController  (/api/public)
5. AdminService               ──────►       5. AdminController   (/api/admin)
6. AuthService                ──────►       6. AuthController    (/api/auth)
```

### Solution Directory Structure
```
VitalQ/
├── .github/
│   ├── dependabot.yml                  # LTS dependency stability rules (limit 0 for NuGet/npm, actions active)
│   └── workflows/
│       ├── ci.yml                      # Parallel CI, Playwright E2E, Coverage Gate & Trivy Scans
│       ├── cd.yml                      # Pre-deployment stop-gate & Azure Container Apps CD
│       └── codeql.yml                  # DevSecOps SAST (C# & JavaScript/TypeScript)
├── .editorconfig                       # Unified formatting (UTF-8, LF, 4-space C#, 2-space web)
├── .gitleaks.toml                      # Secret leak prevention config with test allowlists
├── .dockerignore                       # Docker build context exclusions
├── docker-compose.yml                  # Root multi-container orchestrator (API + Web + SQL)
├── infra/                              # Declarative Azure Bicep IaC (main.bicep + modules)
├── api/                                # ASP.NET Core 8 Web API Solution
│   ├── VitalQ.sln
│   ├── VitalQ.API/
│   │   ├── Dockerfile                  # Multi-stage .NET 8 chiseled production image
│   │   ├── Controllers/                # Role controllers (Admin, Auth, Doctor, Nurse, Patient, Public)
│   │   ├── Health/                     # DatabaseHealthCheck.cs (/health & /health/live)
│   │   ├── Hubs/                       # QueueHub.cs (SignalR WebSocket hub)
│   │   ├── Services/                   # QueueNotificationService.cs (SignalR broadcaster)
│   │   ├── BackgroundServices/         # AgingWorker.cs (Background priority loop with Redis leader lock)
│   │   └── Program.cs                  # Pipeline, two-tier rate limiting, CORS, Managed Identity & warmup
│   │
│   ├── VitalQ.BusinessLogic/
│   │   ├── Admin/                      # IAdminService.cs & AdminService.cs
│   │   ├── Auth/                       # IAuthService.cs & AuthService.cs
│   │   ├── Common/                     # TokenGenerator, MrnGenerator, PriorityScoreCalculator
│   │   ├── Doctor/                     # IDoctorService.cs & DoctorService.cs
│   │   ├── Notifications/              # IQueueNotificationService.cs
│   │   ├── Nurse/                      # INurseService.cs & NurseService.cs
│   │   ├── Patient/                    # IPatientService.cs & PatientService.cs
│   │   └── Public/                     # IPublicService.cs & PublicService.cs
│   │
│   ├── VitalQ.DataAccess/
│   │   ├── VitalQDbContext.cs          # EF Core DbContext with model configurations
│   │   ├── DbInitializer.cs            # Idempotent non-destructive startup seeder
│   │   ├── Models/                     # Entities (User, Patient, QueueToken, NursingStation, etc.)
│   │   └── DTOs/                       # Data Transfer Objects
│   │
│   └── VitalQ.Tests/                   # 102 xUnit Unit, Concurrency & Integration Tests
│       ├── Admin/                      # AdminServiceTests.cs
│       ├── Algorithms/                 # MrnGeneratorTests.cs & PriorityScoreCalculatorTests.cs
│       ├── Auth/                       # AuthServiceTests.cs
│       ├── Concurrency/                # ConcurrencyStressTests.cs (Atomic token & MRN stress tests)
│       ├── DataAccess/                 # DbInitializerTests.cs
│       ├── Doctor/                     # DoctorServiceSafetyTests.cs
│       ├── Health/                     # DatabaseHealthCheckTests.cs
│       ├── Integration/                # WebApplicationFactory HTTP pipeline integration tests
│       ├── Nurse/                      # NurseServiceTriageTests.cs
│       ├── Patient/                    # PatientServiceTests.cs
│       ├── Public/                     # PublicServiceTests.cs
│       └── Helpers/                    # TestDbContextFactory.cs (InMemory EF Core Provider)
│
└── web/                                # Angular 19 SPA (Tailwind CSS 3.4)
    ├── Dockerfile                      # Multi-stage Angular 19 + Nginx Alpine image
    ├── nginx.conf                      # Production Nginx SPA routing, SignalR proxy & CSP/HSTS headers
    ├── package.json
    ├── angular.json
    ├── karma.conf.js                   # Karma test runner (39 Jasmine specs via ChromeHeadlessNoSandbox)
    ├── playwright.config.ts            # Microsoft Playwright E2E config
    ├── serve.js                        # Allowlist-secured SPA static server for Playwright E2E
    ├── e2e/
    │   └── clinical-journey.spec.ts    # 7 multi-role Playwright E2E browser tests
    └── src/
        ├── app/
        │   ├── core/                   # Guards, Interceptors, Global Services
        │   ├── shared/                 # Models, Directives, Brand Logo, Token Slip, Toast System, Error Pages (403/404), Utils
        │   └── features/
        │       ├── auth/               # /login - Dual-mode staff & patient login
        │       ├── patient/            # /patient - OPD dashboard, booking wizard, family, history
        │       ├── doctor/             # /doctor - Room queue console & consultation notes
        │       ├── nurse/              # /nurse - Station-filtered intake & vitals triage
        │       └── admin/              # /admin - Multi-page hospital management suite
        └── environments/               # API endpoints & environment configurations
```

---

## 3. Core Business Logic & Clinical Engines

### A. Canadian Triage and Acuity Scale (CTAS) Urgency Rules
- **Red (Resuscitation / Emergency)**: Base Weight = **1000** (Uncapped ceiling).  
  Criteria: SpO2 < 90%, SBP < 90 or > 200, DBP >= 130, HR > 140 or < 40, Temp > 40.0 or < 32.0 C, or Pain == 10/10.
- **Yellow (Urgent)**: Base Weight = **500** (Max ceiling = 999).  
  Criteria: SpO2 90-94.9%, SBP 90-99 or 160-200, DBP 105-129, HR 110-140 or 40-49, Temp 38.5-40.0 or 32.0-34.9 C, or Pain >= 6/10.
- **Green (Routine / Non-Urgent)**: Base Weight = **100** (Max ceiling = 999 after 60m SLA escalation). Default category.
- **Nurse Clinical Override**: The triage nurse can manually set any triage level with a mandatory clinical reason.

### B. Anti-Starvation Priority Aging Loop & 60-Minute Outpatient SLA
- **Class**: `PriorityScoreCalculator.cs` and `AgingWorker.cs`
- Every 60 seconds, `AgingWorker` acquires an atomic Redis leader lock (`SET NX EX`) so a single replica runs `IDoctorService.ExpireStaleTokensWithDoctorsAsync()` and `IDoctorService.RecalculateQueueScoresWithDoctorsAsync()`, broadcasting `QueueScoresRecalculated` only to affected `doctor-{id}`, `doctor-public-{id}`, and `nurse-station` groups.
- **Dynamic Formula**: `PriorityScore = BaseWeight + (ElapsedWaitingMinutes * 2)`.
- **60-Minute Outpatient Anti-Starvation SLA**: When a Green patient waits >= 60 minutes, their base weight auto-promotes from `100` to `500` (Yellow equivalent). Combined with their accrued waiting timestamp, they immediately jump ahead of newly arrived Yellow patients.
- **Red Emergency Firewall**: Yellow and SLA-escalated Green scores are strictly capped at `999`, guaranteeing that emergency Red patients (base weight `1000`) can never be bypassed under any circumstances.

### C. Collision-Proof Sequential MRN Engine (`MrnGenerator.cs`)
- Generates sequential format: `MRN-000001` (minimum 6 digits).
- Dynamically scales past 1 Million (`MRN-1000000`) without truncating within `NVARCHAR(30)`.
- Length-aware B-Tree indexing with optimistic database collision retry loops (`SaveChangesWithMrnRetryAsync`).
- Shared identically across `PatientService` (self-registration) and `NurseService` (clinic desk intake).

### D. Concurrency-Safe Atomic Token Generator (`TokenGenerator.cs`)
- Direct ADO.NET SQL update executed against the `Departments` table.
- Generates collision-free tokens: `DEPT-YYMMDD-NNN` (e.g. `CARD-261114-001`). Zero memory locks, immune to multi-threaded race conditions.

### E. SignalR Reconnection Resilience (`signalr.service.ts`)
- Client tracks `activeTokenGroupIds = new Set<string>()`.
- Upon network reconnect (`onreconnected`), automatically re-joins all active `patient-{tokenId}` rooms so mobile users never lose live position updates.

### F. Waiting Lounge Emergency Casualty Transfer & Exclusive Nurse Cancellation
- When a patient collapses or requires immediate resuscitation in the outpatient lounge, waiting for the 60-minute automatic expiry loop is clinically unacceptable.
- The Triage Nurse holds exclusive authority to cancel or transfer active tokens (`Booked`, `Waiting`, `Skipped`) with clinical notes (e.g. `"Transferred to Casualty / Emergency Ward"`).
- Doctors operate inside examination rooms on tight consultation blocks and are not burdened with administrative queue management.
- Upon cancellation, SignalR immediately pushes a `QueueUpdated` event to the assigned doctor, automatically removing the patient and sliding the queue forward in real time.

---

## 4. Complete API Route Contract Table

| Controller | Method | HTTP | Modern Route | Payload / Query | Response DTO | Real-Time SignalR Event Pushed |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **`Public`** | `GetDepartments` | `GET` | `/api/public/departments` | - | `DepartmentResponse[]` | - |
| **`Public`** | `GetDoctorsByDept` | `GET` | `/api/public/departments/{id}/doctors` | `id: Guid` | `DoctorResponse[]` | - |
| **`Public`** | `TrackToken` | `GET` | `/api/public/track/{tokenNumber}` | `tokenNumber: string` | `QueueTokenResponse` | - |
| **`Auth`** | `Login` | `POST` | `/api/auth/login` | `{ username, password }` | `AuthResponse` | - |
| **`Auth`** | `Refresh` | `POST` | `/api/auth/refresh` | Cookie / RefreshToken | `AuthResponse` | - |
| **`Auth`** | `Logout` | `POST` | `/api/auth/logout` | - | `200 OK` | - |
| **`Patient`** | `SelfRegister` | `POST` | `/api/patient/self-register` | `SelfRegisterRequest` | `AuthResponse` | - |
| **`Patient`** | `GetMyFamily` | `GET` | `/api/patient/family` | JWT claims | `PatientResponse[]` | - |
| **`Patient`** | `AddFamilyMember` | `POST` | `/api/patient/family` | `AddFamilyMemberRequest` | `PatientResponse` | - |
| **`Patient`** | `GetMyVisitHistory`| `GET` | `/api/patient/history` | JWT claims | `PatientVisitHistoryDto[]` | - |
| **`Patient`** | `GetVisitHistory` | `GET` | `/api/patient/history/{id}` | `id: Guid` | `PatientVisitHistoryDto[]` | - |
| **`Patient`** | `BookAppointment` | `POST` | `/api/patient/bookings` | `BookTokenRequest` | `QueueTokenResponse` | `TokenBooked` -> `doctor-{id}`, `nurse-station` |
| **`Patient`** | `GetActiveBookings`| `GET` | `/api/patient/bookings/active` | JWT claims | `QueueTokenResponse[]` | - |
| **`Patient`** | `GetPatientActive` | `GET` | `/api/patient/bookings/active/{id}` | `id: Guid` | `QueueTokenResponse` | - |
| **`Patient`** | `CancelBooking` | `POST` | `/api/patient/bookings/{id}/cancel` | `{ notes?: string }` | `QueueTokenResponse` | `QueueUpdated` -> `doctor-{id}` |
| **`Patient`** | `GetProfile` | `GET` | `/api/patient/profile/{id}` | `id: Guid` | `PatientResponse` | - |
| **`Patient`** | `UpdateProfile` | `PUT` | `/api/patient/profile/{id}` | `UpdatePatientRequest` | `PatientResponse` | - |
| **`Nurse`** | `SearchPatients` | `GET` | `/api/nurse/patients/search` | `?query={search}` | `PatientSearchResult[]` | - |
| **`Nurse`** | `GetPendingTriage`| `GET` | `/api/nurse/triage/pending` | `?departmentId={guid}&nursingStationId={guid}` | `QueueTokenResponse[]` | - |
| **`Nurse`** | `SubmitTriage` | `POST` | `/api/nurse/triage/{id}` | `TriageRequest` | `QueueTokenResponse` | `TriageCompleted` -> `doctor-{id}`, `nurse-station` |
| **`Nurse`** | `GetTriageAssessment`|`GET`| `/api/nurse/triage/{id}` | `id: Guid` | `TriageAssessmentResponse` | - |
| **`Nurse`** | `GetDashboardStats` | `GET` | `/api/nurse/dashboard/stats` | - | `NurseDashboardStatsDto` | - |
| **`Nurse`** | `GetDoctorQueue` | `GET` | `/api/nurse/doctors/{doctorId}/queue` | `doctorId: Guid` | `QueueTokenResponse[]` | - |
| **`Nurse`** | `GetPatientActiveTokens`|`GET`| `/api/nurse/patients/{patientId}/tokens/today` | `patientId: Guid` | `QueueTokenResponse[]` | - |
| **`Nurse`** | `GetPatientDetails`| `GET` | `/api/nurse/patients/{patientId}/details` | `patientId: Guid` | `PatientDetailResponse` | - |
| **`Nurse`** | `GetQueuePosition`| `GET` | `/api/nurse/tokens/{tokenId}/queue-position` | `tokenId: Guid` | `PatientQueuePositionDto` | - |
| **`Nurse`** | `ProcessEmergencyWalkIn`|`POST`| `/api/nurse/tokens/walk-in-emergency` | `EmergencyWalkInBookingRequest` | `QueueTokenResponse` | `TokenBooked` -> `doctor-{id}`, `nurse-station` |
| **`Nurse`** | `BookTokenForExisting`| `POST` | `/api/nurse/patients/{patientId}/book-token` | `ExistingPatientTokenBookingRequest` | `QueueTokenResponse` | `TokenBooked` -> `doctor-{id}`, `nurse-station` |
| **`Nurse`** | `CancelToken` | `POST` | `/api/nurse/tokens/{id}/cancel` | `id: Guid, [FromBody] CancelTokenRequest? { notes?: string }` | `QueueTokenResponse` | `QueueUpdated` -> `doctor-{id}` |
| **`Doctor`** | `GetCurrentDoctor` | `GET` | `/api/doctor/me` | JWT claims | `DoctorResponse` | - |
| **`Doctor`** | `UpdateStatus` | `PUT` | `/api/doctor/status` | `UpdateDoctorStatusRequest` | `DoctorResponse` | `DoctorStatusChanged` -> All clients |
| **`Doctor`** | `GetQueue` | `GET` | `/api/doctor/queue/{id}` | `id: Guid` | `QueueTokenResponse[]` | - |
| **`Doctor`** | `GetCurrentCalled` | `GET` | `/api/doctor/current/{id}` | `id: Guid` | `QueueTokenResponse` | - |
| **`Doctor`** | `CallNext` | `POST` | `/api/doctor/call-next/{id}` | `id: Guid` | `QueueTokenResponse` | `PatientCalled` -> `patient-{id}`, `doctor-{id}` |
| **`Doctor`** | `SkipPatient` | `POST` | `/api/doctor/tokens/{id}/skip` | `id: Guid` | `QueueTokenResponse` | `QueueUpdated` -> `doctor-{id}` |
| **`Doctor`** | `RequeuePatient` | `POST` | `/api/doctor/tokens/{id}/requeue` | `id: Guid` | `QueueTokenResponse` | `QueueUpdated` -> `doctor-{id}` |
| **`Doctor`** | `CompleteConsultation`|`POST`| `/api/doctor/tokens/{id}/complete` | `CompleteConsultationRequest` | `QueueTokenResponse` | `QueueUpdated` -> `doctor-{id}` |
| **`Admin`** | `GetDashboardStats`| `GET` | `/api/admin/dashboard/stats` | - | `AdminDashboardStatsDto` | - |
| **`Admin`** | `GetStaffUsers` | `GET` | `/api/admin/users` | - | `StaffUserResponse[]` | - |
| **`Admin`** | `CreateAdminUser` | `POST` | `/api/admin/users` | `CreateUserRequest` | `StaffUserResponse` | - |
| **`Admin`** | `UpdateUser` | `PUT` | `/api/admin/users/{id}` | `UpdateUserRequest` | `StaffUserResponse` | - |
| **`Admin`** | `GetDoctors` | `GET` | `/api/admin/doctors` | - | `DoctorResponse[]` | - |
| **`Admin`** | `CreateDoctor` | `POST` | `/api/admin/doctors` | `CreateDoctorRequest` | `DoctorResponse` | - |
| **`Admin`** | `ToggleDoctorStatus`| `PATCH`| `/api/admin/doctors/{id}/status` | `UpdateDoctorStatusRequest` | `DoctorResponse` | `DoctorStatusChanged` -> All clients |
| **`Admin`** | `GetPatients` | `GET` | `/api/admin/patients` | `?search={query}` | `PatientDetailResponse[]` | - |
| **`Admin`** | `GetPatientById` | `GET` | `/api/admin/patients/{id}` | `id: Guid` | `PatientDetailResponse` | - |
| **`Health`** | `LivenessProbe` | `GET` | `/health/live` | - | `200 OK` (`Healthy`) | - |
| **`Health`** | `ReadinessProbe` | `GET` | `/health` | - | JSON HealthReport | - |

---

## 5. Strict Engineering & Typography Rules (AI Agent Guardrails)

Whenever modifying or analyzing this codebase, every AI agent must strictly follow these rules:

1. **Zero Em/En Dashes**: Never use em dashes or en dashes anywhere in text, documentation, comments, commit messages, or code. Use standard hyphens `-` or colons `:`.
2. **Preserve 100% Test Pass Rate**: All 148 automated tests (102 backend xUnit, 39 frontend Jasmine, and 7 Playwright E2E) must remain green on every modification. Run tests before declaring any task complete:
   - Backend: `dotnet test api/VitalQ.Tests/VitalQ.Tests.csproj --no-restore`
   - Frontend: `npm --prefix web test -- --watch=false`
   - End-to-End: `npm --prefix web run e2e`
3. **Angular 19 Standalone Standard**:
   - Use Standalone Components only (`imports: [...]`). Never create or introduce `NgModule`.
   - Use Angular Signals (`signal()`, `computed()`, `effect()`) for reactive state management.
   - Enforce `ChangeDetectionStrategy.OnPush` on all components.
   - Clean up RxJS subscriptions using `takeUntilDestroyed()`.
4. **Pure SVGs & Zero Emojis**: All UI components must use clean inline SVGs. Zero raw platform emojis (`⚡`, `🚨`, `✓`, `✕`).
5. **Session Security Controls**:
   - Store user session data in `sessionStorage` (auto-lock on browser shutdown).
   - Use `IdleTimeoutService` to automatically terminate sessions after 15 minutes of inactivity.
   - Use HttpOnly cookies for refresh tokens.
6. **Clickable Links**: Reference all files with the `file:///` URI scheme using forward slashes (e.g. `[Program.cs](file:///d:/Projects/VitalQ/api/VitalQ.API/Program.cs)`).
7. **Cloud & Containerization Scope**: Multi-stage Dockerfiles, Nginx configuration, Docker Compose, GitHub Actions CI/CD pipelines ([`ci.yml`](file:///d:/Projects/VitalQ/.github/workflows/ci.yml), [`cd.yml`](file:///d:/Projects/VitalQ/.github/workflows/cd.yml)), and declarative Azure Bicep IaC ([`infra/main.bicep`](file:///d:/Projects/VitalQ/infra/main.bicep)) are live and deployed on Azure Container Apps. Never hardcode secrets, private Key Vault URIs, or internal Azure resource identifiers inside tracked Markdown files.
8. **Explain First & Await User Review**: Always provide a detailed explanation of proposed code or architecture changes first and allow the user to review before proceeding with execution.
9. **Automatic Documentation & Semantic Version Sync (`MAJOR.MINOR.PATCH`)**: Before opening any PR or closing any task, update **all** affected repository Markdown files - `ARCHITECTURE_MAP.md`, `GEMINI.md`, `README.md`, `web/README.md`, and local `PROJECT_STATE.md` - including top badges, architecture diagrams, routes, features, rules, and test scorecards. Keep internal billing or secret Azure settings out of public docs. Follow strict sequential Semantic Versioning (do **not** bump a version on every small PR): no version bump/tag for tiny doc or typo PRs; **PATCH (`vX.Y.Z+1`)** for bug fixes, safety/security fixes, performance tweaks, and cleanup batches; **MINOR (`vX.Y+1.0`)** for backward-compatible new features; **MAJOR (`vX+1.0.0`)** for breaking changes or major redesigns.
10. **Plain, Easy-to-Understand Explanations**: Whenever explaining anything to the user (bugs, architecture, Azure behavior, trade-offs, or plans), always use simple, everyday language with full step-by-step explanations and real-world examples so the user can understand everything clearly. Avoid unexplained technical jargon; when a technical term or file name is needed, explain in plain words what it means and why it matters.
11. **Clean Up Dead & Unused Code Safely**: Whenever modifying code, actively remove unused imports, duplicate helpers, unreachable code, obsolete comments, and truly unused files related to the change. Never guess: verify across the full codebase (templates, tests, configs, and scripts) that an item is unused before deleting it, keep database migrations and active history intact, and re-run all affected builds and tests afterward to prove zero regressions.
12. **Mandatory End-to-End Impact & Production-Quality Check**: After every code, config, or architecture change, check the entire project end-to-end before declaring the task complete - including all 4 portals (Patient, Nurse, Doctor, Admin), Public Tracker, Auth, SignalR events/groups, API contracts & DTOs, database queries/indexes/concurrency, Nginx/Azure proxy behavior (headers, cookies, CORS, rate limits, scale-to-zero), security, and performance (no N+1 queries, race conditions, or memory/subscription leaks). Hold every change to production-level quality and high performance, proactively report any risk, edge case, or potential failure in plain language to the user, and re-run all relevant builds and tests (backend, frontend, and E2E) to prove nothing broke.
13. **Branch & Pull Request Workflow Only**: Never commit or push changes directly to `main` (which triggers live Azure production deployment). Always create a `feat/...`, `fix/...`, or `perf/...` branch, commit changes there, update all Markdown docs and version tag if needed (Rule 9), push the branch to GitHub, open a Pull Request targeting `main` with an **assignee**, relevant **label(s)**, a **milestone** matching the release version (`vX.Y.Z`), and note/create the release version tag upon merge, and wait for all CI checks (tests, CodeQL, Gitleaks, Trivy, Bicep, E2E) to pass and user approval before merging.
14. **Always Read `ARCHITECTURE_MAP.md` & Real Code First**: At the start of any task in a new chat, read [`ARCHITECTURE_MAP.md`](file:///d:/Projects/VitalQ/ARCHITECTURE_MAP.md) and inspect the actual source lines in the relevant files before proposing plans or editing code. Never guess or assume existing behavior from memory or documentation alone.
15. **Production Reliability & Performance Bar**: Keep every change lean, fast, and safe without over-engineering: (a) use `.AsNoTracking()` on read-only queries, bound/paginate list queries, avoid N+1 loops, and cancel stale frontend requests (`switchMap`/debounce); (b) keep database migrations strictly additive/backward-compatible (add nullable or defaulted columns first, verify `dotnet ef migrations script --idempotent`); (c) fail closed on missing/invalid claims, IDs, or stations and never expose raw exception text to clients; (d) isolate non-critical side effects (cache/SignalR blips must never turn successful DB saves into 500 errors); and (e) keep PRs focused and reversible.

---

## 6. DevOps & Cloud CI/CD Mastery (Phase 11 & Phase 12 Deployments)

### A. Phase 11 Achievements: Multi-Stage Containers & Parallel CI
1. **Multi-Stage Container Architecture**:
   - **Backend**: Built .NET 8 SDK build stage and minimal chiseled runtime packaging (`mcr.microsoft.com/dotnet/aspnet:8.0-noble-chiseled-extra`) with non-root security hardening.
   - **Frontend**: Built Node.js 20 Alpine stage with production `ng build` and lightweight `nginx:alpine` runtime with SPA fallback routing and WebSocket reverse proxying for SignalR.
   - **Local Orchestration**: Authored `docker-compose.yml` linking SQL Server 2022 (`vitalq-db`), Redis (`vitalq-redis`), Web API (`vitalq-api`), and Angular SPA (`vitalq-web`) over an isolated bridge network (`vitalq-network`).
2. **Industry-Standard Parallel CI Pipelines**:
   - Converted sequential scripts into a 3-job parallel pipeline in `.github/workflows/ci.yml`:
     - `Backend Build (.NET 8)`: Restores, compiles, and runs 51 xUnit tests.
     - `Frontend Build (Angular 19)`: Installs dependencies, runs 13 headless Jasmine tests with Chrome, and builds production bundle.
     - `Verify Docker Container Builds`: Gated on both test jobs passing via `needs: [backend-ci, frontend-ci]`. Avoids building images when unit tests fail.

### B. Phase 12 Achievements: Azure Cloud Infrastructure & Container Apps (Module 2)
1. **Cloud Resource Group & Governance**:
   - Provisioned dedicated Azure resource group in `centralindia` (Pune) with a monthly budget guardrail and alert thresholds (50%, 75%, 90%, 100%).
2. **Azure Container Registry (ACR)**:
   - Provisioned private Azure Container Registry (Basic SKU).
   - Built production container images in the cloud via ACR Tasks (`az acr build`) without local Docker daemon dependencies.
3. **Azure Container Apps Serverless Microservices**:
   - Provisioned managed Container Apps Environment backed by Log Analytics.
   - Deployed Backend API (`ca-vitalq-api`): Running on .NET 8 chiseled runtime with HTTP 200 liveness probes.
   - Deployed Frontend SPA (`ca-vitalq-web`): Running on Nginx Alpine with dynamic DNS resolution via Azure recursive resolver (`168.63.129.16`) and runtime environment variable substitution (`BACKEND_URL`).
   - Reverse-proxied TLS traffic with SNI pass-through (`proxy_ssl_server_name on`). Verified live at `https://ca-vitalq-web.politeisland-88851c55.centralindia.azurecontainerapps.io`.

### C. Phase 13 Achievements: Azure SQL Database & Cloud Persistence (Module 3)
1. **Azure SQL Server & Serverless Database**:
   - Provisioned logical Azure SQL Server and serverless database in `centralindia` (Pune) with 60-minute auto-pause.
2. **Cloud Security & Firewall**:
   - Configured Azure services firewall rule permitting Container Apps communication over port 1433 with TLS encryption.
   - Encrypted connection details stored in Azure Key Vault / Container Apps Secret Store.
3. **Full Data & Schema Migration**:
   - Migrated the EF Core relational schema and initial clinical seed records cleanly into Azure SQL via `DbInitializer`.
4. **Runtime ICU Globalization Hardening**:
   - Upgraded .NET 8 runtime to `mcr.microsoft.com/dotnet/aspnet:8.0-noble-chiseled-extra` to supply ICU globalization libraries required by SQL Server collation.
   - Verified live `/health` returning HTTP 200 `Healthy`.

### D. Phase 14 Achievements: Module 4 Redis Distributed Caching & Scale-Out
1. **Serverless Redis Deployment**:
   - Deployed internal Redis Container App on TCP port 6379 inside the private Container Apps Environment (zero external exposure, zero extra cost).
2. **Multi-Tier L1/L2 Caching Engine**:
   - Implemented in `PublicService.cs`: L1 Memory (sub-millisecond) + L2 Redis (5-min shared cache across all replicas) + L3 Azure SQL fallback.
   - Implemented targeted cache invalidation in `AdminService.cs` and `DoctorService.cs`.
3. **SignalR WebSocket Redis Backplane**:
   - Configured `AddStackExchangeRedis` on SignalR builder with channel prefix `VitalQ_SignalR`.
   - Broadcasts real-time events (`PatientCalled`, `QueueUpdated`, `TokenBooked`) across multi-replica container instances.
4. **Test Coverage Milestone**:
   - Total test suite at 66 tests (53 backend + 13 frontend, 100% pass rate).

### E. Phase 15 Achievements: Module 6 Zero-Secret Architecture & EF Core Migrations
1. **Azure Key Vault & Managed Identity Integration**:
   - Provisioned Azure Key Vault in `centralindia` (Pune) with RBAC authorization.
   - Configured System-Assigned Managed Identity on `ca-vitalq-api`.
   - Stored JWT signing key in Key Vault via Container Apps Secret Store reference and configured Passwordless Azure SQL connection via Managed Identity.
2. **Automated In-App EF Core Migrations**:
   - Baselined initial database schema with `20261121100154_InitialBaseline`.
   - Configured non-destructive database initialization using Managed Identity privileges inside Azure Container Apps.
3. **Repository Security Sanitization**:
   - Removed cleartext credentials and redacted internal Azure resource identifiers from public documentation.
   - Sanitized local hostnames and fallback signing secrets from committed config files.
   - Verified 100% test pass rate across all 66 automated tests.

### F. Phase 16 Achievements: Module 7 Declarative Infrastructure as Code (Azure Bicep)
1. **Modular Infrastructure as Code Architecture**:
   - Authored master deployment orchestrator [`infra/main.bicep`](file:///d:/Projects/VitalQ/infra/main.bicep).
   - Authored specialized Bicep modules in `infra/modules/`:
     - `logAnalytics.bicep`: Log Analytics Workspace.
     - `appInsights.bicep`: Application Insights APM component.
     - `keyVault.bicep`: Azure Key Vault with soft-delete & RBAC permissions.
     - `sqlServer.bicep`: Azure SQL Server and Serverless Database.
     - `containerApps.bicep`: Managed Environment, internal Redis, Web client, and .NET API with System-Assigned Managed Identity.
   - Parameterized non-secret configurations cleanly in [`infra/main.parameters.json`](file:///d:/Projects/VitalQ/infra/main.parameters.json).
2. **Compiler & Linter Verification**:
   - Compiled with Azure Bicep CLI (`az bicep build --file infra/main.bicep`) with 0 errors and 0 linter warnings, validated automatically in CI.

### G. Phase 17 Achievements: Module 8 Production Metric Alerting & Action Groups
1. **Automated Azure Monitor Action Group**:
   - Authored [`infra/modules/alerts.bicep`](file:///d:/Projects/VitalQ/infra/modules/alerts.bicep) with parameterized alert action group and Common Alert Schema.
2. **Four Critical Metric Alert Rules**:
   - **HTTP 5xx Server Error Spike**: Severity 1 error triggering on > 5 failed requests in 5 minutes via Application Insights.
   - **Proactive Memory Warning**: Severity 2 warning triggering when API container working set exceeds 800 MiB (80% ceiling) before OOM termination.
   - **Container CPU Surge**: Severity 2 warning triggering when API CPU exceeds 80% allocation for 5 minutes.
   - **Azure SQL Serverless Compute Alert**: Severity 2 warning triggering when database CPU exceeds 85% for 10 minutes.
3. **Master Orchestrator Integration**:
   - Integrated `alerts.bicep` directly into [`infra/main.bicep`](file:///d:/Projects/VitalQ/infra/main.bicep).
   - Validated entire 7-module Bicep suite with zero compilation errors and zero warnings.

### H. Phase 18 Achievements: Enterprise Production Workflow & Security Auditing
1. **Automated Bicep Infrastructure Deployment in CD**:
   - Integrated `az deployment group create` directly into [`.github/workflows/cd.yml`](file:///d:/Projects/VitalQ/.github/workflows/cd.yml).
   - Added parallel Bicep syntax validation gate in [`.github/workflows/ci.yml`](file:///d:/Projects/VitalQ/.github/workflows/ci.yml) (`bicep-ci`), eliminating manual infrastructure deployments.
2. **Zero-Downtime Blue/Green Revisions with Automated Rollback**:
   - Deploys container updates using unique Git commit revision suffixes (`${{ github.sha }}`).
   - Automated synthetic smoke test probe verifies endpoint health before traffic shift.
   - Integrated emergency auto-rollback guard that reverts 100% traffic to previous healthy revision if any probe fails, guaranteeing zero patient downtime.
3. **Container Vulnerability & CVE Scanning (Aquasec Trivy)**:
   - Added automated Trivy vulnerability scanner in `ci.yml` scanning both .NET 8 Chiseled API and Angular 19 Nginx Alpine images for High/Critical CVEs before registry push.
4. **Automated Availability Web Test Template**:
   - Authored `Microsoft.Insights/webtests` in [`infra/modules/appInsights.bicep`](file:///d:/Projects/VitalQ/infra/modules/appInsights.bicep) targeting the web client across Singapore, Dublin, and Virginia regions.
5. **Key Vault Diagnostic Audit Logging**:
   - Added `Microsoft.Insights/diagnosticSettings` in [`infra/modules/keyVault.bicep`](file:///d:/Projects/VitalQ/infra/modules/keyVault.bicep) streaming `AuditEvent` and `AllMetrics` continuously to Log Analytics.

### I. Enterprise SDLC Roadmap & DevSecOps Architecture

The following 5 engineering initiatives establish the automated testing, static analysis, database safety, and E2E verification gates in GitHub Actions:

```
┌──────────────────────────────────────────────────────────────────────────────────────────────────┐
│                                 ENTERPRISE SDLC & DEVSECOPS GATES                                │
├───────────────────────┬─────────────────────────────────┬────────────────────────────────────────┤
│ Phase                 │ Scope & Focus                   │ Tooling & Safety Guarantees            │
├───────────────────────┼─────────────────────────────────┼────────────────────────────────────────┤
│ Phase 19 (Completed)  │ API Integration Test Suite      │ WebApplicationFactory, Real HTTP 429   │
│ Phase 20 (Completed)  │ Automated Code Coverage Gate    │ Coverlet, Karma Lcov, Summary Gate     │
│ Phase 21 (Completed)  │ DevSecOps Static Analysis       │ GitHub CodeQL SAST (OWASP Top 10)      │
│ Phase 22 (Completed)  │ Idempotent Zero-Data-Loss DB    │ EF Core Idempotent SQL, Schema Safety  │
│ Phase 23 (Completed)  │ End-to-End Clinical Journey     │ Microsoft Playwright, Release v1.0.0   │
└───────────────────────┴─────────────────────────────────┴────────────────────────────────────────┘
```

#### 1. Phase 19: ASP.NET Core Integration Testing (WebApplicationFactory<Program>)
* **Status**: Completed on feature branch `feat/api-integration-tests` (63/63 backend and 13/13 frontend passing, 100% pass rate).
* **Objective**: Move beyond unit tests with mocked services to verify the real ASP.NET Core HTTP hosting pipeline, routing table, dependency injection container, JWT authentication handler, role authorization policies, and anti-brute-force rate limiting middleware.
* **Component Implementation**:
  - `VitalQWebApplicationFactory.cs`: Custom factory inheriting from `WebApplicationFactory<Program>`. Replaces SQL Server DbContextPool with an isolated in-memory database per test run (`UseInMemoryDatabase`), configures test environments, and automatically seeds realistic hospital test data (Cardiology department, Admin user, Doctor entity and user, Nurse user, Patient entity and user, and active QueueToken). Provides helper `CreateAuthenticatedClientAsync(username, password)`.
  - `AuthIntegrationTests.cs`:
    - `POST /api/auth/login` with valid credentials returns HTTP 200 OK with valid JWT bearer token and role claim.
    - `POST /api/auth/login` with invalid password returns HTTP 401 Unauthorized.
    - Unauthenticated access to `GET /api/admin/users` returns HTTP 401 Unauthorized.
    - Role authorization check: Nurse JWT accessing `GET /api/admin/users` returns HTTP 403 Forbidden.
    - Doctor role check: Doctor JWT accessing `GET /api/doctor/me` returns HTTP 200 OK with doctor profile.
  - `RateLimitingIntegrationTests.cs`:
    - Simulates rapid login requests to `POST /api/auth/login` using client IP header `X-Forwarded-For`.
    - First 10 requests within 1 minute succeed/reach controller (PermitLimit = 10).
    - Request #11 is throttled by ASP.NET Core rate limiting middleware with HTTP 429 Too Many Requests.
    - Requests from an alternate IP header are not throttled, verifying IP partition isolation.
  - `DoctorQueueIntegrationTests.cs`:
    - Doctor calls `POST /api/doctor/call-next/{doctorId}`: summons waiting patient, returns HTTP 200 OK, transitions token status to "Called".
    - Clinical safety guard: `POST /api/doctor/tokens/{id}/complete` with consultation notes under 5 characters returns HTTP 400 Bad Request.
    - Consultation conclusion: `POST /api/doctor/tokens/{id}/complete` with valid clinical advice returns HTTP 200 OK, marks token "Completed", and timestamps CompletedAtUtc.
  - `PublicEndpointsIntegrationTests.cs`:
    - Probes `/health/live` liveness endpoint, asserting HTTP 200 OK.
    - Probes `/health` readiness endpoint, asserting HTTP 200 OK with database connection health check report.
    - Probes `GET /api/public/departments`, asserting HTTP 200 OK with active department list.

#### 2. Phase 20: Automated Code Coverage Quality Gate (Coverlet + Lcov + ReportGenerator)
* **Status**: Completed on feature branch `feat/code-coverage-gate`.
* **Objective**: Collect automated line and branch coverage metrics across backend and frontend in GitHub Actions CI, gating merges on upstream test and build status.
* **Implementation**:
  - **Backend Coverage (.NET 8)**:
    - Uses `coverlet.collector` in `VitalQ.Tests.csproj` with XPlat Code Coverage format (`dotnet test --collect:"XPlat Code Coverage" --results-directory ./coverage`).
  - **Frontend Coverage (Angular 19)**:
    - Uses Karma (`karma.conf.js`) with `karma-coverage` reporter producing `lcov.info` (`npm --prefix web test -- --watch=false --browsers=ChromeHeadlessNoSandbox --code-coverage`).
  - **Unified CI Reporting**:
    - Uses `danielpalme/ReportGenerator-GitHub-Action` to combine backend Cobertura and frontend Lcov artifacts into a unified markdown summary written directly to `$GITHUB_STEP_SUMMARY` and verifies generated report artifacts.

#### 3. Phase 21: DevSecOps Static Code Analysis (GitHub CodeQL SAST)
* **Status**: Completed on feature branch `feat/devsecops-codeql`.
* **Objective**: Automate continuous application security testing to detect and remediate vulnerabilities, injection flaws, and security weaknesses before deployment to Azure.
* **Implementation**:
  - **Workflow**: Authored [`.github/workflows/codeql.yml`](file:///d:/Projects/VitalQ/.github/workflows/codeql.yml).
  - **Languages Analyzed**: `csharp` (.NET 8 Web API) and `javascript-typescript` (Angular 19 SPA).
  - **Scanning Scope**:
    - OWASP Top 10 vulnerabilities (SQL Injection, Cross-Site Scripting, Broken Authentication, Sensitive Data Exposure).
    - CWE/SANS Top 25 most dangerous software errors.
    - Cryptographic key strength, path injection, and authorization checks.
  - **Quality Gate**: Blocks pull requests if any High or Critical severity security alert is detected.

#### 4. Phase 22: Safe Idempotent Database Evolution & Zero Data Loss Migration Strategy
* **Status**: Completed on feature branch `feat/idempotent-db-migrations`.
* **Objective**: Guarantee that all future schema updates (e.g. adding new tables like `Pharmacy`, adding columns, indexes, or modifying relationships) execute in Azure SQL automatically without deleting, truncating, or corrupting existing live clinical data.
* **Database Evolution Principles & Guarantees**:
  - **Idempotent Migration Scripts**:
    - Generate idempotent SQL scripts using `dotnet ef migrations script --idempotent --output migrations.sql`.
    - In SQL Server, every schema statement is wrapped in an existence check against the `[__EFMigrationsHistory]` table:
      ```sql
      IF NOT EXISTS (SELECT * FROM [__EFMigrationsHistory] WHERE [MigrationId] = '20261201_AddPharmacyTable')
      BEGIN
          CREATE TABLE [dbo].[PharmacyPrescriptions] (...);
          INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ('20261201_AddPharmacyTable', '8.0.10');
      END;
      ```
    - Running an idempotent script 1 time or 100 times produces identical safe results. Existing patient records, active queue tokens, and doctor rosters are completely untouched.
  - **Safe Seed Data Separation (`DbInitializer.cs`)**:
    - Seed data must never run destructive commands (`DROP`, `TRUNCATE`, or blind `INSERT`).
    - Every seed operation is guarded by existence checks (`if (!await context.Departments.AnyAsync())`).
  - **Fail-Fast CI/CD Pipeline Stop-Gates**:
    - Pinned `dotnet-ef` to `--version 8.0.10` in CI to eliminate .NET 10 runtime mismatches.
    - Removed error masking (`|| true`) across all verification steps.
    - Gated `coverage-gate` on all CI jobs: `needs: [backend-ci, frontend-ci, docker-ci, bicep-ci]`.
    - Added `verify-build-and-tests` gate in `cd.yml` so production Azure Container Apps deployment stops immediately if any test or migration fails.
  - **Enterprise Code Quality & Security Hardening**:
    - Authored root [`.editorconfig`](file:///d:/Projects/VitalQ/.editorconfig) enforcing UTF-8 without BOM, LF line endings, 4-space C# indent, and 2-space web indent.
    - Automated Supply-Chain Dependency Patching ([`.github/dependabot.yml`](file:///d:/Projects/VitalQ/.github/dependabot.yml)): Daily scans and weekly automated patch PRs across NuGet, npm, and GitHub Actions.
    - Automated Secret Leak Prevention: Configured Gitleaks scanning in CI with [`.gitleaks.toml`](file:///d:/Projects/VitalQ/.gitleaks.toml) allowlisting test fixtures.
    - Two-Tier Native Rate Limiting ([`Program.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Program.cs)): Tier 1 Global sliding-window shield (100 req/min/IP) + Tier 2 Login shield (10 req/min/IP) with health check bypass.
    - Multi-Replica Startup Race Defense ([`DbInitializer.cs`](file:///d:/Projects/VitalQ/api/VitalQ.DataAccess/DbInitializer.cs)): Optimistic concurrency with `DbUpdateException` absorption preventing container crash-loops.
    - Zero Compiler Warning Quality Gate: Enforced `--warnaserror` across .NET solution builds in CI/CD pipelines.
    - Production Nginx HTTP Security Headers ([`web/nginx.conf`](file:///d:/Projects/VitalQ/web/nginx.conf)): Injected `Content-Security-Policy` (CSP), `X-Frame-Options: SAMEORIGIN`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `Permissions-Policy`, and `Strict-Transport-Security` (HSTS).
    - Enforced required GitHub Actions status checks, linear history, conversation resolution, and administrator compliance on `main`.

#### 5. Phase 23: End-to-End Clinical Journey Testing (Microsoft Playwright)
* **Status**: Completed on feature branch `feat/playwright-e2e-testing`.
* **Objective**: Validate clinical workflows across multiple browser portals (Authentication Gate, Patient OPD Portal, Nurse Triage Desk, Doctor Consultation Room, Public Tracker, and Session Isolation).
* **Implementation Highlights**:
  - **Tooling**: Microsoft Playwright (`@playwright/test`) running headless Chromium locally via an allowlist-secured SPA server ([`web/serve.js`](file:///d:/Projects/VitalQ/web/serve.js) and [`web/playwright.config.ts`](file:///d:/Projects/VitalQ/web/playwright.config.ts)) and in GitHub Actions CI/CD.
  - **Automated Multi-Role Clinical Journey Suite ([`web/e2e/clinical-journey.spec.ts`](file:///d:/Projects/VitalQ/web/e2e/clinical-journey.spec.ts))**:
    1. **Authentication Gate**: Verifies unauthenticated redirects across `/patient`, `/doctor`, `/nurse`, and `/admin/dashboard` routes to `/login`.
    2. **Patient Journey**: Verifies patient login, active consultation pass rendering (`CARD-261128-001`), department details, and wait queue state.
    3. **Nurse Triage Journey**: Verifies Nurse Triage Command Desk loading, station metrics synchronization, and pending triage intake rendering in desktop queue tables.
    4. **Doctor Chamber Journey**: Verifies physician chamber console rendering (`Room 201`), duty status indicator, and prioritized CTAS patient queue display.
    5. **Public Anonymous Slip Tracker**: Verifies instant token search and live status display at `/track`.
    6. **Session Security Safeguards**: Verifies `sessionStorage` tab isolation (`vq_token` and `vq_user`) prior to authentication.
  - **CI/CD Stop-Gate Integration**:
    - Added `e2e-playwright` job to [`.github/workflows/ci.yml`](file:///d:/Projects/VitalQ/.github/workflows/ci.yml) and gated `coverage-gate` on all 5 upstream checks.
    - Enforced Playwright execution inside `verify-build-and-tests` pre-deployment gate in [`.github/workflows/cd.yml`](file:///d:/Projects/VitalQ/.github/workflows/cd.yml).
  - **Dependabot LTS Governance ([`.github/dependabot.yml`](file:///d:/Projects/VitalQ/.github/dependabot.yml))**:
    - Restricted automatic NuGet/npm bot PRs (`open-pull-requests-limit: 0` with `version-update:semver-major` and TypeScript minor ignores) so `.NET 8 LTS` and `Angular 19 LTS` remain protected while Dependabot Alerts stay enabled in GitHub Security and `github-actions` stays updated automatically.
  - **Production Release (`v1.0.0`)**:
    - Consolidated all branches to `main`, merged all CI/CD and Playwright gates, and tagged official GitHub Release `v1.0.0`.
