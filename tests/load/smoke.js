import http from 'k6/http';
import { check, sleep } from 'k6';
import { Rate } from 'k6/metrics';

// Smoke Test: Quick sanity check proving endpoints are up and healthy before larger runs.
const serverErrorRate = new Rate('server_error_rate');
const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5089';

export const options = {
  vus: 5,
  duration: '20s',
  thresholds: {
    http_req_duration: ['p(95)<500'],
    server_error_rate: ['rate==0'],
  },
};

export default function () {
  const liveRes = http.get(`${BASE_URL}/health/live`);
  serverErrorRate.add(liveRes.status >= 500 || liveRes.status === 0);
  check(liveRes, {
    'health/live returns 200': (r) => r.status === 200,
  });

  const readyRes = http.get(`${BASE_URL}/health`);
  serverErrorRate.add(readyRes.status >= 500 || readyRes.status === 0);
  check(readyRes, {
    'health readiness returns 200': (r) => r.status === 200,
  });

  const deptRes = http.get(`${BASE_URL}/api/public/departments`);
  serverErrorRate.add(deptRes.status >= 500 || deptRes.status === 0);
  const deptOk = check(deptRes, {
    'departments returns 200 or 429': (r) => r.status === 200 || r.status === 429,
  });

  if (deptOk && deptRes.status === 200) {
    try {
      const departments = deptRes.json();
      if (Array.isArray(departments) && departments.length > 0 && departments[0].id) {
        const docRes = http.get(`${BASE_URL}/api/public/departments/${departments[0].id}/doctors`);
        serverErrorRate.add(docRes.status >= 500 || docRes.status === 0);
        check(docRes, {
          'doctors returns 200 or 429': (r) => r.status === 200 || r.status === 429,
        });
      }
    } catch (_) {
      // Non-JSON responses are already counted by check/serverErrorRate
    }
  }

  sleep(2);
}
