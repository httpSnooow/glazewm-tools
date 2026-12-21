param(
    [switch]$Test,
    [switch]$RequireNativeSender
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $Csc)) {
    throw "csc.exe not found at $Csc"
}

$Refs = @(
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Web.Extensions.dll",
    "/r:System.Windows.Forms.dll"
)

if ($Test) {
    $SrcDir = Join-Path $Root "src"
    $LogicFiles = @()
    if (Test-Path $SrcDir) {
        $LogicFiles = Get-ChildItem -Path $SrcDir -Filter "*.cs" |
            Where-Object { $_.Name -ne "Program.cs" } |
            ForEach-Object { $_.FullName }
    }
    $TestFile = Join-Path $Root "tests\RunTests.cs"
    $TestExe = Join-Path $Root "tests\RunTests.exe"

    $ArgsList = @("/nologo", "/target:exe", "/debug+", "/out:$TestExe") + $Refs + $LogicFiles + @($TestFile)
    & $Csc @ArgsList
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    & $TestExe
    exit $LASTEXITCODE
} else {
    $SrcDir = Join-Path $Root "src"
    if (-not (Test-Path $SrcDir)) {
        throw "src directory not found at $SrcDir"
    }
    $SrcFiles = Get-ChildItem -Path $SrcDir -Filter "*.cs" | ForEach-Object { $_.FullName }
    if ($SrcFiles.Count -eq 0) {
        throw "No source files found in src\"
    }
    $OutExe = Join-Path $Root "glazewm-smart-focus.exe"
    $ArgsList = @("/nologo", "/target:winexe", "/optimize+", "/out:$OutExe") + $Refs + $SrcFiles
    & $Csc @ArgsList
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    Write-Output "Built: $OutExe"

    $SendSrc = Join-Path $SrcDir "send.c"
    if (Test-Path $SendSrc) {
        $SendExe = Join-Path $Root "glazewm-smart-focus-send.exe"
        $GccCmd = Get-Command gcc -ErrorAction SilentlyContinue
        $ClCmd = Get-Command cl -ErrorAction SilentlyContinue

        if ($GccCmd) {
            # Static-free pure Win32 GUI stub (only kernel32 + user32) for <5ms trigger latency
            & $GccCmd.Source -O2 -s -mwindows -municode $SendSrc -o $SendExe -luser32 -lkernel32
            if ($LASTEXITCODE -ne 0) {
                exit $LASTEXITCODE
            }
            Write-Output "Built: $SendExe"
        } elseif ($ClCmd) {
            $ObjFile = Join-Path $Root "send.obj"
            & $ClCmd.Source /nologo /O2 /W3 /DUNICODE /D_UNICODE /Fo:$ObjFile $SendSrc /link /SUBSYSTEM:WINDOWS /OUT:$SendExe user32.lib kernel32.lib
            $clExit = $LASTEXITCODE
            if (Test-Path $ObjFile) {
                Remove-Item $ObjFile -Force -ErrorAction SilentlyContinue
            }
            if ($clExit -ne 0) {
                exit $clExit
            }
            Write-Output "Built: $SendExe"
        } elseif ($RequireNativeSender) {
            throw "Neither gcc.exe nor cl.exe found in PATH to build glazewm-smart-focus-send.exe"
        } else {
            Write-Warning "Skipping optional native sender (glazewm-smart-focus-send.exe): neither gcc nor cl found in PATH. You can still invoke 'glazewm-smart-focus.exe <direction>' directly or install MinGW-w64 / MSVC for <5ms latency."
        }
    }
}
