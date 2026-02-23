/**
 * LaboMax Load Test Suite
 *
 * Requirements:
 * - k6 (https://k6.io)
 *
 * Run:
 *   k6 run load-test.js
 *   k6 run --vus 50 --duration 5m load-test.js
 *   k6 run --out json=results.json load-test.js
 */

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

// Custom metrics
const jobCreationErrors = new Counter('job_creation_errors');
const jobCreationDuration = new Trend('job_creation_duration');
const healthCheckRate = new Rate('health_check_success');

// Test configuration
export const options = {
    scenarios: {
        // Smoke test - verify system works
        smoke: {
            executor: 'constant-vus',
            vus: 1,
            duration: '30s',
            startTime: '0s',
            tags: { test_type: 'smoke' },
        },

        // Load test - normal expected load
        load: {
            executor: 'ramping-vus',
            startVUs: 0,
            stages: [
                { duration: '2m', target: 20 },  // Ramp up
                { duration: '5m', target: 20 },  // Stay at 20 users
                { duration: '2m', target: 0 },   // Ramp down
            ],
            startTime: '30s',
            tags: { test_type: 'load' },
        },

        // Stress test - beyond normal capacity
        stress: {
            executor: 'ramping-vus',
            startVUs: 0,
            stages: [
                { duration: '2m', target: 50 },
                { duration: '5m', target: 50 },
                { duration: '2m', target: 100 },
                { duration: '5m', target: 100 },
                { duration: '2m', target: 0 },
            ],
            startTime: '10m',
            tags: { test_type: 'stress' },
        },

        // Spike test - sudden traffic spike
        spike: {
            executor: 'ramping-vus',
            startVUs: 0,
            stages: [
                { duration: '10s', target: 100 },
                { duration: '1m', target: 100 },
                { duration: '10s', target: 0 },
            ],
            startTime: '25m',
            tags: { test_type: 'spike' },
        },
    },

    thresholds: {
        // Response time thresholds
        http_req_duration: ['p(95)<500', 'p(99)<1000'],

        // Error rate thresholds
        http_req_failed: ['rate<0.01'],  // Less than 1% failure

        // Custom metric thresholds
        job_creation_duration: ['p(95)<2000'],
        health_check_success: ['rate>0.99'],
    },
};

// Configuration
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';
const API_KEY = __ENV.API_KEY || 'test-api-key';

const headers = {
    'Content-Type': 'application/json',
    'Authorization': `Bearer ${API_KEY}`,
};

// Test data generators
function generateGoal() {
    const goals = [
        'Summarize the latest sales report',
        'Create a project timeline for Q2',
        'Analyze customer feedback data',
        'Generate weekly status report',
        'Update documentation for new features',
    ];
    return goals[Math.floor(Math.random() * goals.length)];
}

function generateJobPayload() {
    return JSON.stringify({
        goal: {
            description: generateGoal(),
            context: {
                priority: 'normal',
                deadline: new Date(Date.now() + 86400000).toISOString(),
            },
        },
        options: {
            maxSteps: 10,
            timeout: 300,
        },
    });
}

// Health check endpoint
export function healthCheck() {
    const response = http.get(`${BASE_URL}/health`, { headers });

    const success = check(response, {
        'health check status is 200': (r) => r.status === 200,
        'health check response has status': (r) => {
            const body = JSON.parse(r.body);
            return body.status === 'healthy' || body.status === 'degraded';
        },
    });

    healthCheckRate.add(success);
    return success;
}

// Create job endpoint
export function createJob() {
    const payload = generateJobPayload();
    const startTime = Date.now();

    const response = http.post(`${BASE_URL}/api/v1/jobs`, payload, { headers });

    const duration = Date.now() - startTime;
    jobCreationDuration.add(duration);

    const success = check(response, {
        'job creation status is 201 or 202': (r) => r.status === 201 || r.status === 202,
        'job has id': (r) => {
            try {
                const body = JSON.parse(r.body);
                return body.id !== undefined;
            } catch {
                return false;
            }
        },
    });

    if (!success) {
        jobCreationErrors.add(1);
    }

    return response;
}

// Get job status endpoint
export function getJobStatus(jobId) {
    const response = http.get(`${BASE_URL}/api/v1/jobs/${jobId}`, { headers });

    check(response, {
        'get job status is 200': (r) => r.status === 200,
        'job has status field': (r) => {
            try {
                const body = JSON.parse(r.body);
                return body.status !== undefined;
            } catch {
                return false;
            }
        },
    });

    return response;
}

// List jobs endpoint
export function listJobs() {
    const response = http.get(`${BASE_URL}/api/v1/jobs?limit=10`, { headers });

    check(response, {
        'list jobs status is 200': (r) => r.status === 200,
        'list jobs returns array': (r) => {
            try {
                const body = JSON.parse(r.body);
                return Array.isArray(body.items);
            } catch {
                return false;
            }
        },
    });

    return response;
}

// Budget status endpoint
export function getBudgetStatus() {
    const response = http.get(`${BASE_URL}/api/v1/safety/budget`, { headers });

    check(response, {
        'budget status is 200': (r) => r.status === 200,
        'budget has remaining field': (r) => {
            try {
                const body = JSON.parse(r.body);
                return body.budgets !== undefined;
            } catch {
                return false;
            }
        },
    });

    return response;
}

// Metrics endpoint
export function getMetrics() {
    const response = http.get(`${BASE_URL}/metrics`, { headers });

    check(response, {
        'metrics status is 200': (r) => r.status === 200,
    });

    return response;
}

// Main test function
export default function () {
    group('Health & Metrics', () => {
        healthCheck();
        sleep(0.5);
        getMetrics();
        sleep(0.5);
    });

    group('Job Operations', () => {
        // Create a new job
        const createResponse = createJob();
        sleep(1);

        // If job was created, check its status
        if (createResponse.status === 201 || createResponse.status === 202) {
            try {
                const jobId = JSON.parse(createResponse.body).id;
                getJobStatus(jobId);
                sleep(0.5);
            } catch (e) {
                console.error('Failed to parse job response');
            }
        }

        // List jobs
        listJobs();
        sleep(0.5);
    });

    group('Safety Budget', () => {
        getBudgetStatus();
        sleep(0.5);
    });

    // Random delay between iterations
    sleep(Math.random() * 2 + 1);
}

// Setup function - runs once per VU before test
export function setup() {
    // Verify the service is available
    const healthResponse = http.get(`${BASE_URL}/health`);

    if (healthResponse.status !== 200) {
        throw new Error(`Service not available. Health check returned: ${healthResponse.status}`);
    }

    console.log('Service is healthy. Starting load test...');

    return {
        startTime: Date.now(),
    };
}

// Teardown function - runs once after test completes
export function teardown(data) {
    const duration = (Date.now() - data.startTime) / 1000;
    console.log(`Load test completed in ${duration} seconds`);
}

// Handle summary
export function handleSummary(data) {
    return {
        'stdout': textSummary(data, { indent: ' ', enableColors: true }),
        'summary.json': JSON.stringify(data),
        'summary.html': htmlReport(data),
    };
}

// Text summary helper
function textSummary(data, options) {
    const checks = data.metrics.checks;
    const httpReqs = data.metrics.http_reqs;
    const httpDuration = data.metrics.http_req_duration;

    let summary = '\n';
    summary += '='.repeat(60) + '\n';
    summary += '  LaboMax Load Test Summary\n';
    summary += '='.repeat(60) + '\n\n';

    if (httpReqs) {
        summary += `  Total Requests:  ${httpReqs.values.count}\n`;
        summary += `  Request Rate:    ${(httpReqs.values.rate || 0).toFixed(2)}/s\n`;
    }

    if (httpDuration) {
        summary += `  Avg Duration:    ${(httpDuration.values.avg || 0).toFixed(2)}ms\n`;
        summary += `  P95 Duration:    ${(httpDuration.values['p(95)'] || 0).toFixed(2)}ms\n`;
        summary += `  P99 Duration:    ${(httpDuration.values['p(99)'] || 0).toFixed(2)}ms\n`;
    }

    if (checks) {
        const passRate = (checks.values.passes / (checks.values.passes + checks.values.fails) * 100).toFixed(2);
        summary += `  Check Pass Rate: ${passRate}%\n`;
    }

    summary += '\n' + '='.repeat(60) + '\n';

    return summary;
}

// HTML report helper
function htmlReport(data) {
    return `
<!DOCTYPE html>
<html>
<head>
    <title>LaboMax Load Test Report</title>
    <style>
        body { font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; margin: 40px; }
        h1 { color: #333; }
        .metric { margin: 20px 0; padding: 15px; background: #f5f5f5; border-radius: 8px; }
        .metric h3 { margin: 0 0 10px 0; color: #666; }
        .value { font-size: 24px; font-weight: bold; color: #2196F3; }
        .threshold-pass { color: #4CAF50; }
        .threshold-fail { color: #f44336; }
        table { width: 100%; border-collapse: collapse; margin: 20px 0; }
        th, td { padding: 12px; text-align: left; border-bottom: 1px solid #ddd; }
        th { background: #f5f5f5; }
    </style>
</head>
<body>
    <h1>LaboMax Load Test Report</h1>
    <p>Generated: ${new Date().toISOString()}</p>

    <div class="metric">
        <h3>Total Requests</h3>
        <div class="value">${data.metrics.http_reqs?.values?.count || 0}</div>
    </div>

    <div class="metric">
        <h3>Average Response Time</h3>
        <div class="value">${(data.metrics.http_req_duration?.values?.avg || 0).toFixed(2)} ms</div>
    </div>

    <div class="metric">
        <h3>P95 Response Time</h3>
        <div class="value">${(data.metrics.http_req_duration?.values?.['p(95)'] || 0).toFixed(2)} ms</div>
    </div>

    <h2>Thresholds</h2>
    <table>
        <tr>
            <th>Metric</th>
            <th>Threshold</th>
            <th>Status</th>
        </tr>
        ${Object.entries(data.thresholds || {}).map(([name, threshold]) => `
        <tr>
            <td>${name}</td>
            <td>${threshold.thresholds?.join(', ') || 'N/A'}</td>
            <td class="${threshold.ok ? 'threshold-pass' : 'threshold-fail'}">${threshold.ok ? 'PASS' : 'FAIL'}</td>
        </tr>
        `).join('')}
    </table>
</body>
</html>
    `;
}
