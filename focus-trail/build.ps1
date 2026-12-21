param(
    [switch]$Test
)

$ErrorActionPreference = "Stop"

$Root = $PSScriptRoot
$Csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $Csc)) {
    throw "csc.exe not found at $Csc"
}

$WpfDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"
$Refs = @(
    "/r:System.dll",
    "/r:System.Core.dll",
    "/r:System.Drawing.dll",
    "/r:System.Windows.Forms.dll",
    "/r:System.Web.Extensions.dll",
    "/r:$WpfDir\WindowsBase.dll",
    "/r:$WpfDir\UIAutomationClient.dll",
    "/r:$WpfDir\UIAutomationTypes.dll"
)

if ($Test) {
    $SrcDir = Join-Path $Root "src"
    $LogicFiles = @()
    if (Test-Path $SrcDir) {
        $LogicFiles = Get-ChildItem -Path $SrcDir -Filter "*.cs" |
            Where-Object { $_.Name -ne "Program.cs" -and $_.Name -ne "OverlayWindow.cs" } |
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
    $SrcFiles = Get-ChildItem -Path (Join-Path $Root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }
    if ($SrcFiles.Count -eq 0) {
        throw "No source files found in src\"
    }
    $OutExe = Join-Path $Root "glazewm-focus-trail.exe"
    $ArgsList = @("/nologo", "/target:winexe", "/optimize+", "/out:$OutExe") + $Refs + $SrcFiles
    & $Csc @ArgsList
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
    Write-Output "Built: $OutExe"
}
