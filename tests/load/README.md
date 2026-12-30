# VitalQ Load, Spike, Stress & SignalR Tests (`k6`)

This suite benchmarks VitalQ using **[k6](https://k6.io/)** against a **real containerized stack** (ASP.NET Core 8 Web API + SQL Server 2022 + Redis + SignalR). **Never** point these scripts at your live production Azure site.

## Plain-English Guide to the Metrics

| Metric | Meaning | Good Target |
| :--- | :--- | :--- |
| **Virtual User (VU)** | One simulated person using VitalQ at the same second | Depends on test profile |
| **Requests/sec (RPS)** | Total HTTP requests completed every second | Higher is better |
| **`p50` latency** | Typical wait time (half of users are faster) | Under `50 ms` locally |
| **`p95` latency** | 95 out of 100 users are faster than this (key SLO metric) | Under `500 ms` |
| **`p99` latency** | Worst 1% of requests (catches rare spikes or locks) | Watch for big jumps |
| **`server_error_rate`** | Real server crashes (`HTTP 5xx` or network failures) | `0%` (strictly `< 1%` under surge) |
| **`rate_limited_429`** | Requests safely blocked by built-in IP rate limiters | Expected under high single-IP load |

> **Important Honesty Note**: Local / GitHub Actions benchmarks run over loopback (`~0.1 ms` network) without real internet WAN/TLS hops or Azure Container Apps ingress scaling. Always label benchmark numbers with the exact hardware/runner used. For true cloud capacity, run the exact same scripts against an isolated **staging** mirror matching production SKUs.

## Available Test Profiles

| File | Pattern | What It Tests |
| :--- | :--- | :--- |
| `smoke.js` | `5` VUs for `20s` | Sanity check on `/health/live`, `/health`, departments, doctors |
| `load.js` | `50 -> 100` VUs for `1m40s` | Normal busy OPD mix + `429` vs `5xx` separation |
| `spike.js` | `10 -> 300 -> 10` VUs | Sudden 8:00 AM morning rush burst & recovery |
| `stress.js` | `50 -> 150 -> 300 -> 500` VUs | Progressive ramp measuring throughput, latency, & rate-limit shield |
| `signalr.js` | `20 -> 50` concurrent sockets | Real SignalR negotiate + WebSocket upgrade (`101`) + JSON handshake |

## Option 1: Run Free on GitHub Actions (No Local Docker Needed)

1. Open your repository on GitHub -> **Actions** -> **VitalQ Load & Stress Benchmark (k6)**.
2. Click **Run workflow** and select a profile (`smoke`, `load`, `spike`, `stress`, `signalr`, or `all`).
3. View the real printed scorecard inside the run's **Summary** tab and download the raw JSON report artifact.

## Option 2: Run Locally on Windows

Install `k6` (in normal PowerShell):
```powershell
winget install GrafanaLabs.k6 --source winget
```

Start your local API (`http://localhost:5089`, using local SQL Server Express or `docker compose up --build`), then run:
```powershell
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/smoke.js
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/load.js
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/spike.js
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/stress.js
k6 run -e BASE_URL=http://127.0.0.1:5089 tests/load/signalr.js
```

## Real Measured Results (GitHub Actions Run [`52688020440`](https://github.com/muxdaslam-sys/VitalQ/actions/runs/52688020440))

Environment: `ubuntu-latest` (Docker SQL Server 2022 + Redis Alpine + `.NET 8` Release API, loopback network).

| Date | Profile | Peak VUs | Total Requests | RPS | p50 | p95 | 5xx Error % | Notes |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| 2026-12-30 | `smoke` | 5 | 200 | 9.9 | 0.68 ms | 35.62 ms | 0% | 0 rate-limited |
| 2026-12-30 | `load` | 100 | 18,061 | 179.6 | 0.16 ms | 0.29 ms | 0% | 11,964 `HTTP 429` shielded |
| 2026-12-30 | `spike` | 300 | 49,134 | 611.7 | 0.70 ms | 1.52 ms | 0% | 24,367 `HTTP 429` shielded |
| 2026-12-30 | `stress` | 500 | 198,789 | 1,983.8 | 0.42 ms | 1.95 ms | 0% | 66,203 `HTTP 429` shielded |
| 2026-12-30 | `signalr` | 50 | 1,424 | 21.9 | 0.23 ms | 0.40 ms | 0% | 34 WS handshakes verified |

All 3 real SQL Server 2022 integration tests (migrations + idempotent seed, 20-way atomic `TokenGenerator`, and `ExecuteUpdateAsync` expiry sweep sparing active `Called` visits) passed on the same run. Total requests processed: **267,608** (`0%` `5xx`).
