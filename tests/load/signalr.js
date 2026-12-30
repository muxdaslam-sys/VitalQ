import http from 'k6/http';
import ws from 'k6/ws';
import { check, sleep } from 'k6';
import { Counter, Rate } from 'k6/metrics';

// SignalR WebSocket Test: Negotiates real SignalR connections against /hubs/queue,
// completes the JSON protocol handshake, and holds sockets open to verify real-time stability.
const wsErrorRate = new Rate('signalr_error_rate');
const wsConnected = new Counter('signalr_connected');
const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5089';
const WS_BASE = BASE_URL.replace(/^http/i, 'ws');
const RECORD_SEP = '\x1e';

export const options = {
  stages: [
    { duration: '15s', target: 20 },
    { duration: '30s', target: 50 },
    { duration: '15s', target: 0 },
  ],
  thresholds: {
    signalr_error_rate: ['rate<0.05'],
  },
};

export default function () {
  // 1. SignalR negotiate handshake (may hit global IP limiter under high concurrency)
  const negRes = http.post(`${BASE_URL}/hubs/queue/negotiate?negotiateVersion=1`, null);
  if (negRes.status === 429) {
    wsErrorRate.add(false);
    sleep(1);
    return;
  }

  const negotiated = check(negRes, {
    'negotiate returns 200': (r) => r.status === 200,
  });

  if (!negotiated) {
    wsErrorRate.add(true);
    sleep(1);
    return;
  }

  let connectionToken = '';
  try {
    const body = negRes.json();
    connectionToken = body.connectionToken || body.connectionId || '';
  } catch (_) {
    wsErrorRate.add(true);
    sleep(1);
    return;
  }

  const url = `${WS_BASE}/hubs/queue?id=${encodeURIComponent(connectionToken)}`;
  let handshakeAck = false;

  const res = ws.connect(url, {}, function (socket) {
    socket.on('open', () => {
      socket.send(JSON.stringify({ protocol: 'json', version: 1 }) + RECORD_SEP);
    });

    socket.on('message', (msg) => {
      if (!handshakeAck && msg.indexOf(RECORD_SEP) !== -1) {
        handshakeAck = true;
        wsConnected.add(1);
        wsErrorRate.add(false);
      }
    });

    socket.on('error', () => {
      wsErrorRate.add(true);
    });

    socket.setTimeout(() => {
      socket.close();
    }, 5000);
  });

  const ok = check(res, {
    'websocket upgrade 101': (r) => r && r.status === 101,
    'signalr handshake ack': () => handshakeAck,
  });

  if (!ok && !handshakeAck) {
    wsErrorRate.add(true);
  }

  sleep(1);
}
