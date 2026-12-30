import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

// Stress / Breakpoint Test: Steps up load 50 -> 150 -> 300 -> 500 VUs
// to measure how latency, throughput, and rate-limit shielding behave as concurrency climbs.
const serverErrorRate = new Rate('server_error_rate');
const rateLimitedCount = new Counter('rate_limited_429');
const liveLatency = new Trend('health_live_ms', true);
const readyLatency = new Trend('health_ready_ms', true);
const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5089';

export const options = {
  stages: [
    { duration: '20s', target: 50 },
    { duration: '20s', target: 150 },
    { duration: '20s', target: 300 },
    { duration: '20s', target: 500 },
    { duration: '20s', target: 0 },
  ],
  thresholds: {
    server_error_rate: ['rate<0.05'],
    health_live_ms: ['p(95)<500'],
  },
};

export default function () {
  const liveRes = http.get(`${BASE_URL}/health/live`, { tags: { endpoint: 'health_live' } });
  const liveErr = liveRes.status >= 500 || liveRes.status === 0;
  serverErrorRate.add(liveErr);
  if (!liveErr) liveLatency.add(liveRes.timings.duration);
  check(liveRes, { 'health/live is 200': (r) => r.status === 200 });

  const readyRes = http.get(`${BASE_URL}/health`, { tags: { endpoint: 'health_ready' } });
  const readyErr = readyRes.status >= 500 || readyRes.status === 0;
  serverErrorRate.add(readyErr);
  if (!readyErr) readyLatency.add(readyRes.timings.duration);
  check(readyRes, { 'health ready is 200': (r) => r.status === 200 });

  const trackRes = http.get(`${BASE_URL}/api/public/track/CARD-000000-000`, {
    tags: { endpoint: 'public_track' },
  });
  const trackErr = trackRes.status >= 500 || trackRes.status === 0;
  serverErrorRate.add(trackErr);
  if (trackRes.status === 429) rateLimitedCount.add(1);
  check(trackRes, { 'track is 200/404/429': (r) => r.status === 200 || r.status === 404 || r.status === 429 });

  sleep(0.3);
}
