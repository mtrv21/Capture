param(
    [string]$CompilerPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot 'artifacts\Capture-1.0.1-standalone'
$scriptPath = Join-Path $PSScriptRoot 'Capture.iss'

if (-not $CompilerPath) {
    $compilerCandidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    $CompilerPath = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}

if (-not $CompilerPath -or -not (Test-Path -LiteralPath $CompilerPath)) {
    throw "Inno Setup 6 compiler not found. Install Inno Setup 6 or pass -CompilerPath."
}
if (-not (Test-Path -LiteralPath (Join-Path $publishDir 'Capture.exe'))) {
    throw "Self-contained publish output missing at '$publishDir'. Publish Capture first."
}

& $CompilerPath $scriptPath
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup failed with exit code $LASTEXITCODE."
}
