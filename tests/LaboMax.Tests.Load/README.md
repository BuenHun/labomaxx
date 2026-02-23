# LaboMax Load Tests

Load testing suite using [k6](https://k6.io) for performance validation.

## Prerequisites

Install k6:

```powershell
# Windows (Chocolatey)
choco install k6

# Windows (winget)
winget install k6

# Or download from https://k6.io/docs/getting-started/installation/
```

## Running Tests

### Quick Smoke Test

```powershell
k6 run --vus 1 --duration 30s load-test.js
```

### Standard Load Test

```powershell
k6 run load-test.js
```

### Custom Configuration

```powershell
# High load
k6 run --vus 100 --duration 10m load-test.js

# With environment variables
k6 run -e BASE_URL=http://localhost:5000 -e API_KEY=my-key load-test.js

# Output to JSON
k6 run --out json=results.json load-test.js
```

## Test Scenarios

| Scenario | Description | Duration |
|----------|-------------|----------|
| Smoke | Verify system works | 30s |
| Load | Normal expected load (20 VUs) | 9m |
| Stress | Beyond normal capacity (100 VUs) | 16m |
| Spike | Sudden traffic spike | 1m 20s |

## Thresholds

| Metric | Threshold |
|--------|-----------|
| p95 Response Time | < 500ms |
| p99 Response Time | < 1000ms |
| Error Rate | < 1% |
| Job Creation p95 | < 2000ms |
| Health Check Success | > 99% |

## Output

Tests generate:
- `summary.json` - Raw metrics data
- `summary.html` - Visual HTML report
- Console output - Real-time progress

## Interpreting Results

### Good Results
- Error rate < 1%
- p95 < 500ms
- All thresholds pass

### Warning Signs
- Error rate 1-5%
- p95 500ms-1000ms
- Some thresholds fail

### Critical Issues
- Error rate > 5%
- p95 > 2000ms
- Multiple threshold failures

## Integration with CI/CD

```yaml
# GitHub Actions example
- name: Run Load Tests
  run: |
    k6 run --out json=results.json tests/LaboMax.Tests.Load/load-test.js
    # Fail if thresholds not met
    exit $?
```
