/**
 * LaboMax Load Test
 * Simulates normal production load patterns
 * Run: k6 run tests/load/load.js
 */

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Rate, Trend, Counter } from 'k6/metrics';
import { randomItem, randomIntBetween } from 'https://jslib.k6.io/k6-utils/1.2.0/index.js';

// Custom metrics
const errorRate = new Rate('errors');
const jobsSubmitted = new Counter('jobs_submitted');
const llmRequestDuration = new Trend('llm_request_duration');
const ragQueryDuration = new Trend('rag_query_duration');

// Test configuration - Ramp up pattern
export const options = {
  stages: [
    { duration: '2m', target: 10 },  // Ramp up to 10 users
    { duration: '5m', target: 10 },  // Stay at 10 users
    { duration: '2m', target: 20 },  // Ramp up to 20 users
    { duration: '5m', target: 20 },  // Stay at 20 users
    { duration: '2m', target: 0 },   // Ramp down
  ],
  thresholds: {
    http_req_duration: ['p(95)<2000', 'p(99)<5000'], // 95% < 2s, 99% < 5s
    http_req_failed: ['rate<0.05'], // < 5% failure rate
    errors: ['rate<0.05'],
    jobs_submitted: ['count>50'], // At least 50 jobs during test
  },
};

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';

// Test data pools
const goalDescriptions = [
  'Summarize the key points from the latest quarterly report',
  'Find all TODO comments in the codebase and create a summary',
  'Generate a weekly status report for the team',
  'Analyze the sentiment of customer feedback emails',
  'Create a draft response to the support ticket #12345',
  'Compare pricing data between competitors',
  'Extract key metrics from the sales dashboard',
  'Prepare meeting notes from the last standup',
  'Review and summarize the pull request changes',
  'Generate test cases for the new feature',
];

const priorities = ['Low', 'Normal', 'High', 'Critical'];

function createRandomGoal() {
  return {
    description: randomItem(goalDescriptions),
    priority: randomItem(priorities),
    metadata: {
      test: true,
      source: 'k6-load-test',
      timestamp: new Date().toISOString(),
      iteration: __ITER,
    },
  };
}

export default function () {
  group('Health Checks', function () {
    const res = http.get(`${BASE_URL}/health`);
    check(res, {
      'health check OK': (r) => r.status === 200,
    }) || errorRate.add(1);
  });

  group('Job Operations', function () {
    // Submit a job
    const goal = createRandomGoal();
    const submitRes = http.post(
      `${BASE_URL}/api/jobs`,
      JSON.stringify(goal),
      {
        headers: { 'Content-Type': 'application/json' },
        tags: { name: 'SubmitJob' },
      }
    );

    const submitSuccess = check(submitRes, {
      'job submitted': (r) => r.status === 200 || r.status === 201,
    });

    if (submitSuccess) {
      jobsSubmitted.add(1);

      try {
        const job = JSON.parse(submitRes.body);
        const jobId = job.id;

        // Poll job status
        sleep(randomIntBetween(1, 3));

        const statusRes = http.get(`${BASE_URL}/api/jobs/${jobId}`, {
          tags: { name: 'GetJobStatus' },
        });

        check(statusRes, {
          'job status retrieved': (r) => r.status === 200,
        }) || errorRate.add(1);
      } catch (e) {
        console.log(`Failed to parse job response: ${e}`);
      }
    } else {
      errorRate.add(1);
    }

    // List jobs with pagination
    const listRes = http.get(`${BASE_URL}/api/jobs?page=1&pageSize=10`, {
      tags: { name: 'ListJobs' },
    });

    check(listRes, {
      'jobs listed': (r) => r.status === 200,
    }) || errorRate.add(1);
  });

  group('Plugin Discovery', function () {
    const res = http.get(`${BASE_URL}/api/plugins`, {
      tags: { name: 'ListPlugins' },
    });

    check(res, {
      'plugins listed': (r) => r.status === 200,
    }) || errorRate.add(1);
  });

  group('Safety Budget', function () {
    const res = http.get(`${BASE_URL}/api/safety/budget`, {
      tags: { name: 'GetSafetyBudget' },
    });

    check(res, {
      'safety budget retrieved': (r) => r.status === 200 || r.status === 404,
    }) || errorRate.add(1);
  });

  sleep(randomIntBetween(1, 5));
}

export function handleSummary(data) {
  const summary = {
    timestamp: new Date().toISOString(),
    totalRequests: data.metrics.http_reqs?.values?.count || 0,
    failedRequests: data.metrics.http_req_failed?.values?.rate || 0,
    avgDuration: data.metrics.http_req_duration?.values?.avg || 0,
    p95Duration: data.metrics.http_req_duration?.values?.['p(95)'] || 0,
    p99Duration: data.metrics.http_req_duration?.values?.['p(99)'] || 0,
    jobsSubmitted: data.metrics.jobs_submitted?.values?.count || 0,
    errorRate: data.metrics.errors?.values?.rate || 0,
  };

  console.log('\n========== LOAD TEST SUMMARY ==========');
  console.log(`Total Requests: ${summary.totalRequests}`);
  console.log(`Failed Requests: ${(summary.failedRequests * 100).toFixed(2)}%`);
  console.log(`Avg Duration: ${summary.avgDuration.toFixed(2)}ms`);
  console.log(`P95 Duration: ${summary.p95Duration.toFixed(2)}ms`);
  console.log(`P99 Duration: ${summary.p99Duration.toFixed(2)}ms`);
  console.log(`Jobs Submitted: ${summary.jobsSubmitted}`);
  console.log(`Error Rate: ${(summary.errorRate * 100).toFixed(2)}%`);
  console.log('========================================\n');

  return {
    'tests/load/load-summary.json': JSON.stringify(data, null, 2),
    stdout: JSON.stringify(summary, null, 2),
  };
}
