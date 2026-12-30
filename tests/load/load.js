import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

// Normal OPD Load Test: Simulates steady hospital traffic (50 -> 100 concurrent users).
// Separates real server crashes (5xx / network failure) from intentional rate-limit blocks (429).
const serverErrorRate = new Rate('server_error_rate');
const rateLimitedCount = new Counter('rate_limited_429');
const okLatency = new Trend('ok_response_ms', true);
const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5089';

export const options = {
  stages: [
    { duration: '20s', target: 50 },
    { duration: '1m', target: 100 },
    { duration: '20s', target: 0 },
  ],
  thresholds: {
    server_error_rate: ['rate<0.01'],
    ok_response_ms: ['p(95)<500'],
  },
};

export function setup() {
  const deptRes = http.get(`${BASE_URL}/api/public/departments`);
  let firstDeptId = null;
  if (deptRes.status === 200) {
    try {
      const departments = deptRes.json();
      if (Array.isArray(departments) && departments.length > 0) {
        firstDeptId = departments[0].id;
      }
    } catch (_) {}
  }
  return { firstDeptId };
}

export default function (data) {
  // 1. Unthrottled liveness probe measures raw Kestrel + ASP.NET Core responsiveness under load
  const liveRes = http.get(`${BASE_URL}/health/live`, { tags: { endpoint: 'health_live' } });
  recordMetrics(liveRes, [200]);

  // 2. Public departments (Redis + MemoryCache + SQL Server)
  const deptRes = http.get(`${BASE_URL}/api/public/departments`, { tags: { endpoint: 'public_departments' } });
  recordMetrics(deptRes, [200, 429]);

  // 3. Public doctors by department
  if (data.firstDeptId) {
    const docRes = http.get(`${BASE_URL}/api/public/departments/${data.firstDeptId}/doctors`, {
      tags: { endpoint: 'public_doctors' },
    });
    recordMetrics(docRes, [200, 429]);
  }

  // 4. Public slip tracker lookup (non-existent token returns 404 or 429 when anti-scraping kicks in)
  const trackRes = http.get(`${BASE_URL}/api/public/track/CARD-000000-000`, {
    tags: { endpoint: 'public_track' },
  });
  recordMetrics(trackRes, [200, 404, 429]);

  sleep(1);
}

function recordMetrics(res, allowedStatuses) {
  const isServerError = res.status >= 500 || res.status === 0;
  serverErrorRate.add(isServerError);
  if (res.status === 429) {
    rateLimitedCount.add(1);
  } else if (!isServerError) {
    okLatency.add(res.timings.duration);
  }
  check(res, {
    'no 5xx or network error': (r) => r.status > 0 && r.status < 500,
    'expected status code': (r) => allowedStatuses.includes(r.status),
  });
}
