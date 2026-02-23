/**
 * LaboMax Stress Test
 * Pushes the system beyond normal limits to find breaking points
 * Run: k6 run tests/load/stress.js
 */

import http from 'k6/http';
import { check, sleep, group, fail } from 'k6';
import { Rate, Trend, Counter, Gauge } from 'k6/metrics';
import { randomItem, randomIntBetween } from 'https://jslib.k6.io/k6-utils/1.2.0/index.js';

// Custom metrics
const errorRate = new Rate('errors');
const systemOverloaded = new Rate('system_overloaded');
const jobsSubmitted = new Counter('jobs_submitted');
const jobsFailed = new Counter('jobs_failed');
const responseTimeTrend = new Trend('response_time');
const concurrentJobs = new Gauge('concurrent_jobs');

// Stress test configuration - Push to limits
export const options = {
  stages: [
    { duration: '1m', target: 10 },   // Warm up
    { duration: '2m', target: 50 },   // Ramp to 50 users
    { duration: '3m', target: 50 },   // Hold at 50
    { duration: '2m', target: 100 },  // Push to 100 users
    { duration: '3m', target: 100 },  // Hold at 100
    { duration: '2m', target: 200 },  // Extreme load - 200 users
    { duration: '3m', target: 200 },  // Hold at 200
    { duration: '2m', target: 0 },    // Ramp down
  ],
  thresholds: {
    // During stress test, we expect some degradation but not complete failure
    http_req_duration: ['p(95)<10000'], // 95% < 10s during stress
    http_req_failed: ['rate<0.20'], // < 20% failure acceptable under extreme load
    system_overloaded: ['rate<0.30'], // System should handle 70%+ of requests
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';

// Large payload test data
const largeGoalDescriptions = [
  'Process and analyze the following large dataset containing over 10,000 customer records with detailed transaction history spanning the last 5 years. Extract key patterns, identify anomalies, and generate comprehensive reports with visualizations. ' + 'Additional context: '.repeat(100),
  'Review the entire codebase including all 500+ source files, analyze code quality metrics, identify potential bugs, security vulnerabilities, and technical debt. Generate a prioritized remediation plan with effort estimates. ' + 'More details: '.repeat(100),
];

const priorities = ['Low', 'Normal', 'High', 'Critical'];

function createStressGoal() {
  // Mix of normal and large payloads
  const useLargePayload = Math.random() < 0.1; // 10% large payloads

  return {
    description: useLargePayload
      ? randomItem(largeGoalDescriptions)
      : `Stress test task #${__ITER} - ${new Date().toISOString()}`,
    priority: randomItem(priorities),
    metadata: {
      test: true,
      source: 'k6-stress-test',
      timestamp: new Date().toISOString(),
      iteration: __ITER,
      vu: __VU,
      largePayload: useLargePayload,
    },
  };
}

export default function () {
  const startTime = Date.now();

  group('Stress: Concurrent Job Submission', function () {
    // Submit multiple jobs rapidly
    const batchSize = randomIntBetween(1, 5);
    const batch = [];

    for (let i = 0; i < batchSize; i++) {
      batch.push(['POST', `${BASE_URL}/api/jobs`, JSON.stringify(createStressGoal()), {
        headers: { 'Content-Type': 'application/json' },
        tags: { name: 'StressSubmit' },
      }]);
    }

    const responses = http.batch(batch);

    responses.forEach((res, idx) => {
      const success = check(res, {
        'job submitted under stress': (r) => r.status === 200 || r.status === 201,
        'response in acceptable time': (r) => r.timings.duration < 10000,
      });

      responseTimeTrend.add(res.timings.duration);

      if (success) {
        jobsSubmitted.add(1);
      } else {
        jobsFailed.add(1);
        errorRate.add(1);

        // Check if system is overloaded (429 or 503)
        if (res.status === 429 || res.status === 503) {
          systemOverloaded.add(1);
        }
      }
    });
  });

  group('Stress: Rapid Status Polling', function () {
    // Simulate aggressive polling behavior
    const pollCount = randomIntBetween(3, 10);

    for (let i = 0; i < pollCount; i++) {
      const res = http.get(`${BASE_URL}/api/jobs?page=1&pageSize=50`, {
        tags: { name: 'StressPoll' },
      });

      const success = check(res, {
        'list response OK': (r) => r.status === 200 || r.status === 429,
      });

      if (!success) {
        errorRate.add(1);
      }

      if (res.status === 429) {
        // Back off if rate limited
        sleep(randomIntBetween(1, 3));
        break;
      }
    }
  });

  group('Stress: Health Under Load', function () {
    const res = http.get(`${BASE_URL}/health`, {
      tags: { name: 'StressHealth' },
    });

    check(res, {
      'system still healthy': (r) => r.status === 200,
      'not degraded': (r) => {
        try {
          const body = JSON.parse(r.body);
          return body.status !== 'Unhealthy';
        } catch {
          return false;
        }
      },
    }) || errorRate.add(1);
  });

  // Variable think time based on load
  const thinkTime = __VU > 100 ? 0.5 : randomIntBetween(1, 3);
  sleep(thinkTime);
}

// Recovery test after stress
export function teardown(data) {
  console.log('\n========== POST-STRESS RECOVERY CHECK ==========');

  // Wait for system to stabilize
  sleep(10);

  // Check if system recovered
  const healthRes = http.get(`${BASE_URL}/health`);
  const isHealthy = healthRes.status === 200;

  console.log(`System Health After Stress: ${isHealthy ? 'RECOVERED' : 'DEGRADED'}`);

  // Submit a single job to verify functionality
  const testRes = http.post(
    `${BASE_URL}/api/jobs`,
    JSON.stringify({
      description: 'Post-stress recovery test',
      priority: 'High',
    }),
    { headers: { 'Content-Type': 'application/json' } }
  );

  const canProcess = testRes.status === 200 || testRes.status === 201;
  console.log(`Can Process Jobs: ${canProcess ? 'YES' : 'NO'}`);
  console.log('================================================\n');
}

export function handleSummary(data) {
  const metrics = data.metrics;

  const summary = {
    testType: 'Stress Test',
    timestamp: new Date().toISOString(),
    duration: `${(metrics.iteration_duration?.values?.avg || 0) / 1000}s per iteration`,
    results: {
      totalRequests: metrics.http_reqs?.values?.count || 0,
      failureRate: `${((metrics.http_req_failed?.values?.rate || 0) * 100).toFixed(2)}%`,
      avgResponseTime: `${(metrics.http_req_duration?.values?.avg || 0).toFixed(2)}ms`,
      p95ResponseTime: `${(metrics.http_req_duration?.values?.['p(95)'] || 0).toFixed(2)}ms`,
      p99ResponseTime: `${(metrics.http_req_duration?.values?.['p(99)'] || 0).toFixed(2)}ms`,
      maxResponseTime: `${(metrics.http_req_duration?.values?.max || 0).toFixed(2)}ms`,
      jobsSubmitted: metrics.jobs_submitted?.values?.count || 0,
      jobsFailed: metrics.jobs_failed?.values?.count || 0,
      systemOverloadRate: `${((metrics.system_overloaded?.values?.rate || 0) * 100).toFixed(2)}%`,
    },
    breakingPoint: {
      detected: (metrics.http_req_failed?.values?.rate || 0) > 0.1,
      atVUs: __VU,
      errorRate: `${((metrics.errors?.values?.rate || 0) * 100).toFixed(2)}%`,
    },
  };

  console.log('\n============ STRESS TEST RESULTS ============');
  console.log(`Total Requests: ${summary.results.totalRequests}`);
  console.log(`Failure Rate: ${summary.results.failureRate}`);
  console.log(`Avg Response Time: ${summary.results.avgResponseTime}`);
  console.log(`P95 Response Time: ${summary.results.p95ResponseTime}`);
  console.log(`P99 Response Time: ${summary.results.p99ResponseTime}`);
  console.log(`Max Response Time: ${summary.results.maxResponseTime}`);
  console.log(`Jobs Submitted: ${summary.results.jobsSubmitted}`);
  console.log(`Jobs Failed: ${summary.results.jobsFailed}`);
  console.log(`System Overload Rate: ${summary.results.systemOverloadRate}`);
  console.log('');
  console.log(`Breaking Point Detected: ${summary.breakingPoint.detected ? 'YES' : 'NO'}`);
  console.log('=============================================\n');

  return {
    'tests/load/stress-summary.json': JSON.stringify(data, null, 2),
    stdout: JSON.stringify(summary, null, 2),
  };
}
