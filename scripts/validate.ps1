#Requires -Version 5.1
<#
.SYNOPSIS
    Local/CI validation pipeline for the Prosirius NOC platform (Master §16.4).

.DESCRIPTION
    Runs every check and prints a summary. The exit code is 1 if any check failed.
      - .NET: tool restore, locked restore, format verification, Release build (analyzers as errors), unit + integration tests,
        vulnerable-package scan
      - Web:  npm ci (lock file), typecheck, lint, format check, unit tests, production build, npm audit (high+)
      - Secret pattern scan over source and configuration
      - Optional (-E2E): Playwright browser smoke tests against the real host
      - Optional (-ServiceSmoke): Release publish + non-elevated Windows service smoke test

    The dependency scans query the public NuGet and npm advisory services; only package names and versions are sent.
#>
[CmdletBinding()]
param(
    [switch] $E2E,
    [switch] $ServiceSmoke,
    [switch] $SkipDependencyAudit
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$web = Join-Path $root 'web'
$solution = Join-Path $root 'Prosirius.Noc.slnx'
$results = New-Object System.Collections.Generic.List[object]

function Invoke-Check {
    param([string] $Name, [scriptblock] $Action)
    Write-Host ""
    Write-Host "==> $Name" -ForegroundColor Cyan
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $ok = $false
    $detail = ''
    try {
        $global:LASTEXITCODE = 0
        $returned = & $Action
        $ok = ($LASTEXITCODE -eq 0)
        # A string result is a failure description; $true is an explicit pass.
        if ($returned -is [string]) { $detail = $returned; $ok = $false }
        if ($returned -is [bool]) { $ok = $ok -and $returned }
        if (-not $ok -and -not $detail) { $detail = "exit code $LASTEXITCODE" }
    }
    catch {
        $detail = $_.Exception.Message
    }
    $watch.Stop()
    $results.Add([pscustomobject]@{ Check = $Name; Result = $(if ($ok) { 'Pass' } else { 'FAIL' }); Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); Detail = $detail })
}

Push-Location $root
try {
    Invoke-Check '.NET tool restore' { dotnet tool restore | Out-Host }
    Invoke-Check '.NET restore (locked mode)' { dotnet restore $solution --locked-mode | Out-Host }
    Invoke-Check '.NET format verification' { dotnet format $solution --verify-no-changes --no-restore | Out-Host }
    Invoke-Check '.NET build (Release, analyzers as errors)' { dotnet build $solution -c Release --no-restore | Out-Host }
    Invoke-Check '.NET unit + integration tests' { dotnet test --solution $solution -c Release --no-build | Out-Host }

    if (-not $SkipDependencyAudit) {
        Invoke-Check '.NET vulnerable package scan' {
            $out = dotnet list $solution package --vulnerable --include-transitive 2>&1 | Out-String
            Write-Host $out
            if ($LASTEXITCODE -ne 0) { return $false }
            if ($out -match 'has the following vulnerable packages') { return $false }
            return $true
        }
    }

    Push-Location $web
    try {
        Invoke-Check 'npm ci (lock file)' { npm ci --no-audit --no-fund | Out-Host }
        Invoke-Check 'Web typecheck' { npm run typecheck | Out-Host }
        Invoke-Check 'Web lint' { npm run lint | Out-Host }
        Invoke-Check 'Web format check' { npm run format:check | Out-Host }
        Invoke-Check 'Web unit tests' { npm test | Out-Host }
        Invoke-Check 'Web production build' { npm run build | Out-Host }
        if (-not $SkipDependencyAudit) {
            Invoke-Check 'npm audit (high and critical)' { npm audit --audit-level=high | Out-Host }
        }
        if ($E2E) {
            Invoke-Check 'Playwright end-to-end smoke tests' { npx playwright test --reporter=line | Out-Host }
        }
    }
    finally {
        Pop-Location
    }

    Invoke-Check 'Secret pattern scan' {
        $excludedDirs = '\\(bin|obj|node_modules|wwwroot|artifacts|TestResults|data|\.git|test-results|playwright-report)\\'
        $files = Get-ChildItem -Path $root -Recurse -File -Include *.cs, *.ts, *.tsx, *.js, *.json, *.ps1, *.config, *.yml, *.yaml, *.env, *.xml, *.props |
            Where-Object { $_.FullName -notmatch $excludedDirs -and $_.Name -notin @('package-lock.json', 'packages.lock.json') }
        $patterns = @(
            @{ Name = 'Private key block'; Regex = '-----BEGIN (RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----' },
            @{ Name = 'AWS access key'; Regex = 'AKIA[0-9A-Z]{16}' },
            @{ Name = 'GitHub token'; Regex = 'gh[pousr]_[A-Za-z0-9]{36,}' },
            @{ Name = 'Slack token'; Regex = 'xox[abpors]-[A-Za-z0-9-]{10,}' },
            @{ Name = 'JWT'; Regex = 'eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}' },
            @{ Name = 'Connection string password'; Regex = '(?i)(?<![A-Za-z_])(password|pwd)=(?![<$])[^;"''\s<>{}]{6,}' },
            @{ Name = 'Secret-like JSON value'; Regex = '(?i)"(clientsecret|client_secret|apikey|api_key|password|secret)"\s*:\s*"(?!<)[^"<>{}]{8,}"' }
        )
        $findings = @()
        foreach ($file in $files) {
            $isTest = $file.FullName -match '\\tests\\|\.test\.tsx?$|\\e2e\\'
            $lineNo = 0
            foreach ($line in [IO.File]::ReadLines($file.FullName)) {
                $lineNo++
                if ($line -match 'secret-scan:\s*allow') { continue }
                foreach ($p in $patterns) {
                    if ($line -match $p.Regex) {
                        # Test projects may hold obviously fake credentials to prove redaction/validation; they must be marked.
                        $findings += "{0}:{1} {2}{3}" -f $file.FullName.Substring($root.Length + 1), $lineNo, $p.Name, $(if ($isTest) { ' (test file: mark with secret-scan: allow if intentional)' } else { '' })
                    }
                }
            }
        }
        if ($findings.Count -gt 0) {
            $findings | ForEach-Object { Write-Host $_ -ForegroundColor Yellow }
            return "$($findings.Count) finding(s)"
        }
        Write-Host "Scanned $($files.Count) files; no secret patterns found."
        return $true
    }

    if ($ServiceSmoke) {
        Invoke-Check 'Release publish' { dotnet publish (Join-Path $root 'src\Prosirius.Noc.Web') -c Release -o (Join-Path $root 'artifacts\publish') --no-restore | Out-Host }
        Invoke-Check 'Windows service console smoke test' { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'deploy\windows\Test-NocConsoleSmoke.ps1') -PublishPath (Join-Path $root 'artifacts\publish') | Out-Host }
    }
}
finally {
    Pop-Location
}

Write-Host ""
$results | Format-Table -AutoSize | Out-Host
$failed = @($results | Where-Object Result -ne 'Pass').Count
if ($failed -gt 0) {
    Write-Host "$failed check(s) failed." -ForegroundColor Red
    exit 1
}
Write-Host 'All checks passed.' -ForegroundColor Green
exit 0
