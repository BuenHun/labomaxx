/**
 * LaboMax Smoke Test
 * Quick sanity check to verify basic functionality
 * Run: k6 run tests/load/smoke.js
 */

import http from 'k6/http';
import { check, sleep } from 'k6';
import { Rate, Trend } from 'k6/metrics';

// Custom metrics
const errorRate = new Rate('errors');
const jobSubmitDuration = new Trend('job_submit_duration');
const healthCheckDuration = new Trend('health_check_duration');

// Test configuration
export const options = {
  vus: 1, // Single virtual user
  duration: '30s',
  thresholds: {
    http_req_duration: ['p(95)<500'], // 95% of requests should be < 500ms
    errors: ['rate<0.01'], // Error rate < 1%
    health_check_duration: ['p(95)<100'], // Health checks should be fast
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';

// Test data
const testGoal = {
  description: 'Calculate the sum of numbers from 1 to 100',
  priority: 'Normal',
  metadata: {
    test: true,
    source: 'k6-smoke-test',
  },
};

export default function () {
  // 1. Health Check
  const healthStart = Date.now();
  const healthRes = http.get(`${BASE_URL}/health`);
  healthCheckDuration.add(Date.now() - healthStart);

  check(healthRes, {
    'health check status is 200': (r) => r.status === 200,
    'health check returns healthy': (r) => {
      try {
        const body = JSON.parse(r.body);
        return body.status === 'Healthy';
      } catch {
        return false;
      }
    },
  }) || errorRate.add(1);

  sleep(1);

  // 2. Submit a Job
  const jobStart = Date.now();
  const jobRes = http.post(
    `${BASE_URL}/api/jobs`,
    JSON.stringify(testGoal),
    {
      headers: {
        'Content-Type': 'application/json',
      },
    }
  );
  jobSubmitDuration.add(Date.now() - jobStart);

  const jobSuccess = check(jobRes, {
    'job submit status is 200 or 201': (r) => r.status === 200 || r.status === 201,
    'job submit returns job id': (r) => {
      try {
        const body = JSON.parse(r.body);
        return body.id !== undefined;
      } catch {
        return false;
      }
    },
  });

  if (!jobSuccess) {
    errorRate.add(1);
    console.log(`Job submit failed: ${jobRes.status} - ${jobRes.body}`);
  }

  sleep(1);

  // 3. List Jobs
  const listRes = http.get(`${BASE_URL}/api/jobs`);

  check(listRes, {
    'list jobs status is 200': (r) => r.status === 200,
    'list jobs returns array': (r) => {
      try {
        const body = JSON.parse(r.body);
        return Array.isArray(body) || Array.isArray(body.jobs);
      } catch {
        return false;
      }
    },
  }) || errorRate.add(1);

  sleep(1);

  // 4. Get Metrics
  const metricsRes = http.get(`${BASE_URL}/metrics`);

  check(metricsRes, {
    'metrics endpoint responds': (r) => r.status === 200,
  }) || errorRate.add(1);

  sleep(1);
}

export function handleSummary(data) {
  return {
    'tests/load/smoke-summary.json': JSON.stringify(data, null, 2),
  };
}
