# VitalQ - Universal Architecture & Code Map

> **Single Source of Truth**: This file replaces `web/ARCHITECTURE.md` and maps both backend (`api/`) and frontend (`web/`) so any engineer or AI chat understands the entire system in 2 minutes without guessing.  
> **Last Synced**: 2026-12-30 (Release `v1.7.0`, k6 Load/Stress/SignalR Suite & Real SQL Server Integration Tests)  
> **Rule**: Always inspect the real source file linked below before proposing or editing code.

---

## 1. End-to-End System Flow

```mermaid
flowchart LR
    U["User Browser (PC / Mobile)"] --> ING1["Azure Ingress (HTTPS)"]
    ING1 --> WEB["ca-vitalq-web (Angular 19 + Nginx)"]
    WEB -->|"/api/* & /hubs/* (Same-Origin)"| ING2["Azure Ingress"]
    ING2 --> API["ca-vitalq-api (.NET 8 Web API)"]
    API --> SQL["Azure SQL Serverless (EF Core 8)"]
    API --> REDIS["Redis (Sessions, Cache, SignalR Backplane)"]
    API -->|"WebSockets /hubs/queue"| WEB
```

- **Cookies & Origin**: Frontend uses relative `apiUrl: '/api'` and `signalrUrl: '/hubs/queue'` behind Nginx ([`environment.ts`](file:///d:/Projects/VitalQ/web/src/environments/environment.ts), [`nginx.conf`](file:///d:/Projects/VitalQ/web/nginx.conf)). Refresh cookies use `HttpOnly`, `SameSite=Lax`, `Secure=Request.IsHttps`, `Path=/`, and are **never** returned in JSON bodies outside internal `AuthService`.
- **Proxy Hops**: [`Program.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Program.cs) sets `ForwardLimit = 3` so rate limiters use `Connection.RemoteIpAddress` safely without trusting spoofable client headers.
- **Passwords**: Intentionally stored in plain text so Admin can view/share forgotten logins. Do **not** add hashing unless the user explicitly asks.
- **Cost Settings**: Availability ping test (`Enabled: false`) and `minReplicas: 0` are intentional lowest-cost choices.

---

## 2. Token Lifecycle State Machine

```mermaid
stateDiagram-v2
    [*] --> Booked: Patient online or Nurse routine walk-in
    [*] --> Waiting: Nurse Code-Red emergency bypass (BaseWeight 1000)
    Booked --> Waiting: Nurse records vitals / CTAS triage
    Waiting --> Called: Doctor clicks Call Next (Serializable Tx)
    Called --> Completed: Doctor saves consultation notes (5-2000 chars)
    Called --> Skipped: Doctor skips absent patient (Strike 1 or 2)
    Called --> Expired: Doctor skips Strike 3 (auto no-show)
    Skipped --> Waiting: Doctor or Nurse requeues patient
    Skipped --> Expired: Hold window timeout (AgingWorker)
    Booked --> Cancelled: Patient or Nurse cancels
    Waiting --> Cancelled: Patient or Nurse cancels (e.g. Casualty transfer)
    Skipped --> Cancelled: Nurse cancels
    Booked --> Expired: Past clinic day (AgingWorker IST sweep)
    Waiting --> Expired: Past clinic day (AgingWorker IST sweep)
```

> **Current Safeguards (Post-Batch 2)**:
> - Duplicate booking checks in [`PatientService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Patient/PatientService.cs) and [`NurseService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Nurse/NurseService.cs) block `Booked | Waiting | Called | Skipped`.
> - Dedicated columns on `QueueTokens`: `SkipCount` (default `0`), `SkippedAtUtc` (hold timer anchor), `AgingAnchorUtc` (keeps `TriagedAtUtc` honest on requeue).
> - Dedicated column on `Patients`: `FamilyOwnerUserId` (nullable FK to `Users.Id` with fallback for legacy `NULL` rows).
> - `AgingWorker` does **not** auto-expire active `Called` consultations crossing midnight IST.

### Clinic Day Boundaries
- All database timestamps are stored in **UTC**.
- "Today" boundaries are computed in **IST (UTC+5:30)** by [`ClinicTime.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Common/ClinicTime.cs) (handles both Linux `Asia/Kolkata` and Windows `India Standard Time`).

---

## 3. Role, Privacy & Station Access Matrix

| Role / Caller | Access Scope | Key Enforcement Files |
| :--- | :--- | :--- |
| **`Admin`** | Full hospital access across all endpoints; can manage `Admin`/`Nurse` staff (cannot self-suspend/demote or disable last active Admin). | [`AdminController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/AdminController.cs), [`AdminService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Admin/AdminService.cs) |
| **`Department Nurse`** | Locked strictly to assigned station's `DepartmentId` (cannot view/triage/cancel/requeue other departments). | [`NurseController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/NurseController.cs), [`NurseService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Nurse/NurseService.cs) |
| **`Float / All-Rounder Nurse`** | Active station with `DepartmentId = NULL` (e.g. `Central Reception - Float Desk`): covers **all** departments. | [`NurseService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Nurse/NurseService.cs) (`ResolveStationScopeAsync`) |
| **Nurse w/ missing/inactive station** | **Denied (`403 Forbidden`)** - fail closed. | [`NurseController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/NurseController.cs) (`ResolveCallerStationScopeAsync`) |
| **`Doctor`** | Own room queue/actions only; patient history & triage vitals locked to patients with >= 1 token assigned to that doctor. | [`DoctorController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/DoctorController.cs), [`NurseController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/NurseController.cs) |
| **`Patient`** | Own profile and family records only (HTTP `403` on other IDs). | [`PatientController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/PatientController.cs), [`PatientService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Patient/PatientService.cs) |
| **`Public (/track)`** | Anonymous, token-number lookup only, rate-limited (30/min/IP). Returns masked name (`J*** D***`) and wayfinding only - **no** phone, vitals, or clinical notes. | [`PublicController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/PublicController.cs), [`PublicDtos.cs`](file:///d:/Projects/VitalQ/api/VitalQ.DataAccess/DTOs/PublicDtos.cs) |

### Single-Device Session & Revocation
- JWT contains a `sid` claim stored in Redis key `ActiveSession:{userId:N}`.
- New login replaces `sid` -> old device gets `X-Session-Replaced: true` and instant SignalR `SessionReplaced`.
- Logout, Admin suspend, Admin role change, or Admin password reset sets `ActiveSession:{userId:N}` to `"revoked"` (`AuthService.RevokedSessionMarker`) so existing JWTs stop working immediately without showing a false "another device" message.

---

## 4. SignalR Real-Time Groups & Payloads

Hub route: `/hubs/queue` ([`QueueHub.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Hubs/QueueHub.cs), [`QueueNotificationService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Services/QueueNotificationService.cs))

| Group Name | Who Can Join | Payload Safety |
| :--- | :--- | :--- |
| `doctor-{doctorId}` | Owning `Doctor`, `Nurse`, `Admin` | Full `QueueTokenResponse` (staff only) |
| `doctor-public-{doctorId}` | Anonymous / Any client | `{ doctorId }` only (zero PII ping) |
| `nurse-station` | `Nurse`, `Admin` | Full `QueueTokenResponse` |
| `admin-dashboard` | `Admin` | Full `QueueTokenResponse` |
| `patient-{tokenId}` | Anonymous / Patient | **Minimal `PublicTokenTrackerResponse`** (triggers chime, zero PII/vitals/notes) |
| `user-{userId}` | Matching authenticated user | `{ sessionId }` (`SessionReplaced` instant logout) |

---

## 5. Clinical Engines (Exact Current Code Values)

### CTAS Automated Thresholds ([`NurseService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Nurse/NurseService.cs))
- **Red (`BaseWeight = 1000`, uncapped)**: SpO2 `< 90`, SBP `< 90` or `> 200`, DBP `>= 130`, HR `> 140` or `< 40`, Temp `> 40.0` or `< 32.0`, Pain `== 10`.
- **Yellow (`BaseWeight = 500`, cap `999`)**: SpO2 `90-94.9`, SBP `90-99` or `160-200`, DBP `105-129`, HR `110-140` or `40-49`, Temp `38.5-40.0` or `32.0-34.9`, Pain `>= 6`.
- **Green (`BaseWeight = 100`, cap `999` after SLA)**: Default.

### Anti-Starvation Aging ([`PriorityScoreCalculator.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Common/PriorityScoreCalculator.cs), [`AgingWorker.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/BackgroundServices/AgingWorker.cs))
- Runs every 60 seconds behind an atomic Redis leader lock (120s TTL + Lua release).
- Formula: `PriorityScore = BaseWeight + (ElapsedMinutes * 2)`.
- Green promotes to `500` after 60 minutes waiting; Yellow and promoted Green are capped at `999` so Red (`1000+`) is never bypassed.
- Broadcasts `QueueScoresRecalculated` only to affected `doctor-{id}`, `doctor-public-{id}`, and `nurse-station` groups (both rescored doctors from `RecalculateQueueScoresWithDoctorsAsync()` and auto-expired hold/prior-day doctors from `ExpireStaleTokensWithDoctorsAsync()`, keeping idle doctor consoles quiet); returns empty list on `DbUpdateConcurrencyException` so rolled-back ticks do not broadcast.
- JSON API timestamps serialize as UTC ISO-8601 ending with `'Z'` via converters in [`Program.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Program.cs).

---

## 6. Frontend Architecture (Angular 19 SPA)

```text
web/src/app/
├── core/                  # Singleton services, authGuard (403/login), jwtInterceptor, serverStatusInterceptor
├── shared/                # Models (mirror backend DTOs), BrandLogo, TokenSlip, Toast, ConnectionOverlay, ErrorPage (403/404), utils
└── features/
    ├── auth/              # /login (dual-mode staff & patient + self-register)
    ├── patient/           # /patient (dashboard, book, family, history) & /track (public anonymous tracker)
    ├── doctor/            # /doctor (queue console, call next, vitals preview, history drawer, complete/skip modals)
    ├── nurse/             # /nurse (station arrivals, CTAS triage, emergency walk-in, doctor queue, chart, cancel modals)
    └── admin/             # /admin (dashboard, doctors, staff, departments, nursing-stations, patients)
```

- **Standards**: Standalone components only, Angular Signals (`signal`, `computed`), `ChangeDetectionStrategy.OnPush`, inline SVGs (zero emojis), `takeUntilDestroyed()` for RxJS cleanup.
- **Session Controls**: Access token + user profile live in `sessionStorage` (tab-isolated); `IdleTimeoutService` locks inactive sessions after 15 minutes (`/login?reason=idle`).
- **Notifications & Audio**: Non-blocking `ToastService` (never browser `alert()`); shared Web Audio chime in [`hospital-chime.util.ts`](file:///d:/Projects/VitalQ/web/src/app/shared/utils/hospital-chime.util.ts) synthesizes `D5 -> F#5 -> A5` + gentle vibration.
- **Adding a Frontend Feature (3 Steps)**:
  1. Add DTO interface in `web/src/app/shared/models/`.
  2. Add HTTP call in `web/src/app/core/services/`.
  3. Build standalone `OnPush` component in `web/src/app/features/<role>/`.

---

## 7. Fast File Pointer Index

| Area | Backend Files | Frontend Files |
| :--- | :--- | :--- |
| **Pipeline, CORS, Rate Limits** | [`Program.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Program.cs) | [`app.config.ts`](file:///d:/Projects/VitalQ/web/src/app/app.config.ts), [`nginx.conf`](file:///d:/Projects/VitalQ/web/nginx.conf) |
| **Auth & Single-Device Session** | [`AuthController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/AuthController.cs), [`AuthService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Auth/AuthService.cs) | [`auth.service.ts`](file:///d:/Projects/VitalQ/web/src/app/core/services/auth.service.ts), [`jwt.interceptor.ts`](file:///d:/Projects/VitalQ/web/src/app/core/interceptors/jwt.interceptor.ts), [`auth.guard.ts`](file:///d:/Projects/VitalQ/web/src/app/core/guards/auth.guard.ts) |
| **Public Tracker & Caching** | [`PublicController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/PublicController.cs), [`PublicService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Public/PublicService.cs), [`PublicDtos.cs`](file:///d:/Projects/VitalQ/api/VitalQ.DataAccess/DTOs/PublicDtos.cs) | [`public-tracker.component.ts`](file:///d:/Projects/VitalQ/web/src/app/features/patient/public-tracker/public-tracker.component.ts), [`booking.service.ts`](file:///d:/Projects/VitalQ/web/src/app/core/services/booking.service.ts) |
| **Patient & Family** | [`PatientController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/PatientController.cs), [`PatientService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Patient/PatientService.cs) | `web/src/app/features/patient/` |
| **Nurse, Walk-In & CTAS** | [`NurseController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/NurseController.cs), [`NurseService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Nurse/NurseService.cs) | `web/src/app/features/nurse/` |
| **Doctor Queue & Safety** | [`DoctorController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/DoctorController.cs), [`DoctorService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Doctor/DoctorService.cs) | `web/src/app/features/doctor/` |
| **Admin Suite** | [`AdminController.cs`](file:///d:/Projects/VitalQ/api/VitalQ.API/Controllers/AdminController.cs), [`AdminService.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Admin/AdminService.cs) | `web/src/app/features/admin/` |
| **DB Schema & Seeding** | [`VitalQDbContext.cs`](file:///d:/Projects/VitalQ/api/VitalQ.DataAccess/VitalQDbContext.cs), [`DbInitializer.cs`](file:///d:/Projects/VitalQ/api/VitalQ.DataAccess/DbInitializer.cs) | `web/src/app/shared/models/` |
| **Token & MRN Generators** | [`TokenGenerator.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Common/TokenGenerator.cs), [`MrnGenerator.cs`](file:///d:/Projects/VitalQ/api/VitalQ.BusinessLogic/Common/MrnGenerator.cs) | [`clinical-format.util.ts`](file:///d:/Projects/VitalQ/web/src/app/shared/utils/clinical-format.util.ts) |
| **CI/CD & Azure IaC** | [`ci.yml`](file:///d:/Projects/VitalQ/.github/workflows/ci.yml), [`cd.yml`](file:///d:/Projects/VitalQ/.github/workflows/cd.yml), [`main.bicep`](file:///d:/Projects/VitalQ/infra/main.bicep) | [`Dockerfile`](file:///d:/Projects/VitalQ/web/Dockerfile) |
