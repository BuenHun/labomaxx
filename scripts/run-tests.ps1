#Requires -Version 7.0

<#
.SYNOPSIS
    LaboMax 테스트 실행 스크립트

.DESCRIPTION
    다양한 테스트 유형을 실행하고 결과를 보고합니다.
    - Unit tests
    - Integration tests
    - E2E tests (WinUI UI Automation)
    - Chaos tests
    - Load tests (k6)

.PARAMETER Type
    실행할 테스트 유형 (All, Unit, Integration, E2E, Chaos, Load)

.PARAMETER Coverage
    코드 커버리지 리포트 생성

.PARAMETER Filter
    테스트 필터 (예: "FullyQualifiedName~LlmGateway")

.EXAMPLE
    .\run-tests.ps1

.EXAMPLE
    .\run-tests.ps1 -Type Unit -Coverage

.EXAMPLE
    .\run-tests.ps1 -Type E2E

.NOTES
    Author: LaboMax Team
    Version: 1.0.0
#>

param(
    [ValidateSet("All", "Unit", "Integration", "E2E", "Chaos", "Load")]
    [string]$Type = "All",

    [switch]$Coverage,
    [string]$Filter,
    [switch]$Verbose
)

$ErrorActionPreference = "Stop"
$ScriptRoot = $PSScriptRoot
$SolutionRoot = Split-Path $ScriptRoot -Parent
$TestsRoot = Join-Path $SolutionRoot "tests"
$ReportsDir = Join-Path $SolutionRoot "artifacts" "test-reports"

# =============================================================================
# Helper Functions
# =============================================================================

function Write-Step {
    param([string]$Message)
    Write-Host "`n========================================" -ForegroundColor Cyan
    Write-Host " $Message" -ForegroundColor Cyan
    Write-Host "========================================" -ForegroundColor Cyan
}

function Write-TestResult {
    param(
        [string]$TestName,
        [int]$Passed,
        [int]$Failed,
        [int]$Skipped,
        [TimeSpan]$Duration
    )

    $color = if ($Failed -gt 0) { "Red" } else { "Green" }
    Write-Host "`n  $TestName Results:" -ForegroundColor $color
    Write-Host "    Passed:  $Passed" -ForegroundColor Green
    Write-Host "    Failed:  $Failed" -ForegroundColor $(if ($Failed -gt 0) { "Red" } else { "Gray" })
    Write-Host "    Skipped: $Skipped" -ForegroundColor Yellow
    Write-Host "    Duration: $($Duration.TotalSeconds.ToString('F2'))s" -ForegroundColor Gray
}

# =============================================================================
# Banner
# =============================================================================

Write-Host @"

  _          _           __  __
 | |    __ _| |__   ___ |  \/  | __ ___  __
 | |   / _` | '_ \ / _ \| |\/| |/ _` \ \/ /
 | |__| (_| | |_) | (_) | |  | | (_| |>  <
 |_____\__,_|_.__/ \___/|_|  |_|\__,_/_/\_\

       Test Runner v1.0.0

"@ -ForegroundColor Cyan

Write-Host "Test Type: $Type" -ForegroundColor White
if ($Filter) {
    Write-Host "Filter:    $Filter" -ForegroundColor White
}
Write-Host ""

# Create reports directory
New-Item -ItemType Directory -Path $ReportsDir -Force | Out-Null

$totalPassed = 0
$totalFailed = 0
$totalSkipped = 0
$startTime = Get-Date

# =============================================================================
# Unit Tests
# =============================================================================

if ($Type -in "All", "Unit") {
    Write-Step "Running Unit Tests..."

    $unitTestProject = Join-Path $TestsRoot "LaboMax.Tests.Unit" "LaboMax.Tests.Unit.csproj"
    if (Test-Path $unitTestProject) {
        $args = @(
            "test"
            "`"$unitTestProject`""
            "--nologo"
            "--logger `"trx;LogFileName=unit-tests.trx`""
            "--results-directory `"$ReportsDir`""
        )

        if ($Coverage) {
            $args += "--collect:`"XPlat Code Coverage`""
        }

        if ($Filter) {
            $args += "--filter `"$Filter`""
        }

        if (-not $Verbose) {
            $args += "-v q"
        }

        $result = Invoke-Expression ("dotnet " + ($args -join " ")) 2>&1
        Write-Host $result

        # Parse results
        $trxFile = Join-Path $ReportsDir "unit-tests.trx"
        if (Test-Path $trxFile) {
            $xml = [xml](Get-Content $trxFile)
            $counters = $xml.TestRun.ResultSummary.Counters
            Write-TestResult "Unit Tests" $counters.passed $counters.failed $counters.skipped ([TimeSpan]::FromSeconds(0))
            $totalPassed += [int]$counters.passed
            $totalFailed += [int]$counters.failed
            $totalSkipped += [int]$counters.skipped
        }
    } else {
        Write-Warning "Unit test project not found"
    }
}

# =============================================================================
# Integration Tests
# =============================================================================

if ($Type -in "All", "Integration") {
    Write-Step "Running Integration Tests..."

    $integrationTestProject = Join-Path $TestsRoot "LaboMax.Tests.Integration" "LaboMax.Tests.Integration.csproj"
    if (Test-Path $integrationTestProject) {
        $args = @(
            "test"
            "`"$integrationTestProject`""
            "--nologo"
            "--logger `"trx;LogFileName=integration-tests.trx`""
            "--results-directory `"$ReportsDir`""
        )

        if (-not $Verbose) {
            $args += "-v q"
        }

        $result = Invoke-Expression ("dotnet " + ($args -join " ")) 2>&1
        Write-Host $result

        $trxFile = Join-Path $ReportsDir "integration-tests.trx"
        if (Test-Path $trxFile) {
            $xml = [xml](Get-Content $trxFile)
            $counters = $xml.TestRun.ResultSummary.Counters
            Write-TestResult "Integration Tests" $counters.passed $counters.failed $counters.skipped ([TimeSpan]::FromSeconds(0))
            $totalPassed += [int]$counters.passed
            $totalFailed += [int]$counters.failed
            $totalSkipped += [int]$counters.skipped
        }
    } else {
        Write-Warning "Integration test project not found"
    }
}

# =============================================================================
# E2E Tests
# =============================================================================

if ($Type -in "All", "E2E") {
    Write-Step "Running E2E Tests (WinUI UI Automation)..."

    $e2eTestProject = Join-Path $TestsRoot "LaboMax.Tests.E2E" "LaboMax.Tests.E2E.csproj"
    if (Test-Path $e2eTestProject) {
        # Enable WinUI E2E tests when requested
        $env:LABOMAX_UI_E2E = $env:LABOMAX_UI_E2E ?? "0"
        if ($env:LABOMAX_UI_E2E -ne "1") {
            Write-Warning "LABOMAX_UI_E2E is not set to 1. WinUI E2E tests will be skipped."
        }

        $args = @(
            "test"
            "`"$e2eTestProject`""
            "--nologo"
            "--logger `"trx;LogFileName=e2e-tests.trx`""
            "--results-directory `"$ReportsDir`""
        )

        if (-not $Verbose) {
            $args += "-v q"
        }

        $result = Invoke-Expression ("dotnet " + ($args -join " ")) 2>&1
        Write-Host $result

        $trxFile = Join-Path $ReportsDir "e2e-tests.trx"
        if (Test-Path $trxFile) {
            $xml = [xml](Get-Content $trxFile)
            $counters = $xml.TestRun.ResultSummary.Counters
            Write-TestResult "E2E Tests" $counters.passed $counters.failed $counters.skipped ([TimeSpan]::FromSeconds(0))
            $totalPassed += [int]$counters.passed
            $totalFailed += [int]$counters.failed
            $totalSkipped += [int]$counters.skipped
        }
    } else {
        Write-Warning "E2E test project not found"
    }
}

# =============================================================================
# Chaos Tests
# =============================================================================

if ($Type -in "All", "Chaos") {
    Write-Step "Running Chaos Tests..."

    $chaosTestProject = Join-Path $TestsRoot "LaboMax.Tests.Chaos" "LaboMax.Tests.Chaos.csproj"
    if (Test-Path $chaosTestProject) {
        $args = @(
            "test"
            "`"$chaosTestProject`""
            "--nologo"
            "--logger `"trx;LogFileName=chaos-tests.trx`""
            "--results-directory `"$ReportsDir`""
        )

        if (-not $Verbose) {
            $args += "-v q"
        }

        $result = Invoke-Expression ("dotnet " + ($args -join " ")) 2>&1
        Write-Host $result

        $trxFile = Join-Path $ReportsDir "chaos-tests.trx"
        if (Test-Path $trxFile) {
            $xml = [xml](Get-Content $trxFile)
            $counters = $xml.TestRun.ResultSummary.Counters
            Write-TestResult "Chaos Tests" $counters.passed $counters.failed $counters.skipped ([TimeSpan]::FromSeconds(0))
            $totalPassed += [int]$counters.passed
            $totalFailed += [int]$counters.failed
            $totalSkipped += [int]$counters.skipped
        }
    } else {
        Write-Warning "Chaos test project not found"
    }
}

# =============================================================================
# Load Tests
# =============================================================================

if ($Type -in "All", "Load") {
    Write-Step "Running Load Tests (k6)..."

    $loadTestScript = Join-Path $TestsRoot "LaboMax.Tests.Load" "load-test.js"
    if ((Test-Path $loadTestScript) -and (Get-Command "k6" -ErrorAction SilentlyContinue)) {
        Write-Host "  Running smoke test..."
        k6 run --out json="$ReportsDir/load-test-results.json" $loadTestScript 2>&1
        Write-Host "  Load test completed" -ForegroundColor Green
    } else {
        if (-not (Test-Path $loadTestScript)) {
            Write-Warning "Load test script not found"
        }
        if (-not (Get-Command "k6" -ErrorAction SilentlyContinue)) {
            Write-Warning "k6 is not installed. Run dev-setup.ps1 to install."
        }
    }
}

# =============================================================================
# Summary
# =============================================================================

$endTime = Get-Date
$duration = $endTime - $startTime

Write-Host @"

============================================================
  Test Summary
============================================================
  Total Passed:  $totalPassed
  Total Failed:  $totalFailed
  Total Skipped: $totalSkipped
  Duration:      $($duration.TotalSeconds.ToString('F2'))s

  Reports: $ReportsDir
"@ -ForegroundColor $(if ($totalFailed -gt 0) { "Red" } else { "Green" })

# Generate coverage report
if ($Coverage) {
    $coverageFiles = Get-ChildItem $ReportsDir -Filter "coverage.cobertura.xml" -Recurse
    if ($coverageFiles) {
        Write-Host "`n  Coverage reports generated:" -ForegroundColor Cyan
        foreach ($file in $coverageFiles) {
            Write-Host "    - $($file.FullName)" -ForegroundColor White
        }
    }
}

# Exit with error if tests failed
if ($totalFailed -gt 0) {
    exit 1
}
