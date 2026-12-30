import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

// Morning Rush Spike Test: Sudden surge from 10 -> 300 -> 10 concurrent users.
// Verifies the API survives burst traffic cleanly without 5xx crashes and recovers afterward.
const serverErrorRate = new Rate('server_error_rate');
const rateLimitedCount = new Counter('rate_limited_429');
const healthLatency = new Trend('health_ready_ms', true);
const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5089';

export const options = {
  stages: [
    { duration: '15s', target: 10 },
    { duration: '10s', target: 300 },
    { duration: '30s', target: 300 },
    { duration: '10s', target: 10 },
    { duration: '15s', target: 0 },
  ],
  thresholds: {
    server_error_rate: ['rate<0.02'],
    health_ready_ms: ['p(95)<1000'],
  },
};

export default function () {
  // Readiness probe checks Kestrel + SQL Server under sudden burst load
  const readyRes = http.get(`${BASE_URL}/health`, { tags: { endpoint: 'health_ready' } });
  const readyErr = readyRes.status >= 500 || readyRes.status === 0;
  serverErrorRate.add(readyErr);
  if (!readyErr) healthLatency.add(readyRes.timings.duration);
  check(readyRes, { 'health ready is 200': (r) => r.status === 200 });

  // Public directory confirms rate limiter shields the API with 429 instead of crashing
  const deptRes = http.get(`${BASE_URL}/api/public/departments`, { tags: { endpoint: 'public_departments' } });
  const deptErr = deptRes.status >= 500 || deptRes.status === 0;
  serverErrorRate.add(deptErr);
  if (deptRes.status === 429) rateLimitedCount.add(1);
  check(deptRes, { 'departments is 200 or 429': (r) => r.status === 200 || r.status === 429 });

  sleep(0.5);
}
