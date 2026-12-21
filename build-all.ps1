param(
    [switch]$Test,
    [switch]$RequireNativeSender,
    [string[]]$Tools = @(
        "auto-tiling",
        "focus-trail",
        "smart-focus",
        "scratchpad",
        "window-animations",
        "power-menu",
        "wezterm-launcher"
    ),
    [string]$DistDir = ""
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot

$AllTools = @(
    "auto-tiling",
    "focus-trail",
    "smart-focus",
    "scratchpad",
    "window-animations",
    "power-menu",
    "wezterm-launcher"
)

foreach ($tool in $Tools) {
    if ($AllTools -notcontains $tool) {
        throw "Unknown tool '$tool'. Valid tools: $($AllTools -join ', ')"
    }
}

foreach ($tool in $Tools) {
    $script = Join-Path (Join-Path $Root $tool) "build.ps1"
    if (-not (Test-Path $script)) {
        throw "Missing build script: $script"
    }

    if ($Test) {
        Write-Host "`n==> Testing $tool" -ForegroundColor Cyan
        & $script -Test
    } else {
        Write-Host "`n==> Building $tool" -ForegroundColor Cyan
        if (($tool -eq "smart-focus" -or $tool -eq "window-animations") -and $RequireNativeSender) {
            & $script -RequireNativeSender
        } else {
            & $script
        }
    }

    if ($LASTEXITCODE -ne 0) {
        throw "Step failed for '$tool' with exit code $LASTEXITCODE"
    }
}

if (-not $Test -and -not [string]::IsNullOrWhiteSpace($DistDir)) {
    $ResolvedDist = if ([System.IO.Path]::IsPathRooted($DistDir)) { $DistDir } else { Join-Path $Root $DistDir }
    if (Test-Path $ResolvedDist) {
        Remove-Item -Path $ResolvedDist -Recurse -Force
    }
    New-Item -ItemType Directory -Path $ResolvedDist -Force | Out-Null

    foreach ($tool in $Tools) {
        $toolSrc = Join-Path $Root $tool
        $toolDist = Join-Path $ResolvedDist $tool
        New-Item -ItemType Directory -Path $toolDist -Force | Out-Null

        Get-ChildItem -Path $toolSrc -Filter "*.exe" -File | ForEach-Object {
            Copy-Item -Path $_.FullName -Destination $toolDist -Force
        }

        foreach ($extra in @("config.json", "theme.json")) {
            $extraPath = Join-Path $toolSrc $extra
            if (Test-Path $extraPath) {
                Copy-Item -Path $extraPath -Destination $toolDist -Force
            }
        }

        $integrations = Join-Path $toolSrc "integrations"
        if (Test-Path $integrations) {
            Copy-Item -Path $integrations -Destination (Join-Path $toolDist "integrations") -Recurse -Force
        }
    }

    Write-Host "`nPackaged outputs into: $ResolvedDist" -ForegroundColor Green
}

Write-Host "`nAll requested tools succeeded." -ForegroundColor Green
