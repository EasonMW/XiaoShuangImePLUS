# [Gemini] Build x64 and x86 Windows TSF COM DLLs using VS2022 MSVC.
param(
    [ValidateSet("x64", "x86", "all")]
    [string]$Arch = "all"
)

$ErrorActionPreference = "Stop"
$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found. Please install Visual Studio 2022 Build Tools (C++)."
}

$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vsPath) {
    throw "Visual Studio C++ x86/x64 build tools not found."
}

$vcvars = Join-Path $vsPath "VC\Auxiliary\Build\vcvarsall.bat"
if (-not (Test-Path $vcvars)) {
    throw "vcvarsall.bat not found at $vcvars"
}

$targets = if ($Arch -eq "all") { @("x64", "x86") } else { @($Arch) }

foreach ($target in $targets) {
    $outDir = Join-Path $srcDir "bin\$target"
    $objDir = Join-Path $srcDir "obj\$target"
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    New-Item -ItemType Directory -Path $objDir -Force | Out-Null

    $dllPath = Join-Path $outDir "XiaoShuangIme.Tsf.dll"
    $defPath = Join-Path $srcDir "TsfService.def"
    $sources = @(
        (Join-Path $srcDir "TsfPipe.cpp"),
        (Join-Path $srcDir "TsfService.cpp"),
        (Join-Path $srcDir "TsfModule.cpp")
    ) | ForEach-Object { "`"$_`"" }

    $vcvarsArg = if ($target -eq "x64") { "x64" } else { "amd64_x86" }
    $cmd = "`"$vcvars`" $vcvarsArg >nul && cl.exe /nologo /utf-8 /std:c++20 /O2 /MT /EHsc /W4 /DUNICODE /D_UNICODE /DWIN32_LEAN_AND_MEAN /LD /Fo`"$objDir\\`" /Fe`"$dllPath`" $($sources -join ' ') /link /DEF:`"$defPath`" advapi32.lib user32.lib gdi32.lib ole32.lib oleaut32.lib shlwapi.lib uuid.lib"

    Write-Host "[TSF] Building $target -> $dllPath"
    cmd.exe /c $cmd
    if ($LASTEXITCODE -ne 0) {
        throw "MSVC build failed for $target (exit code $LASTEXITCODE)."
    }
    if (-not (Test-Path $dllPath)) {
        throw "Expected output DLL not found: $dllPath"
    }
    $sizeKb = [math]::Round((Get-Item $dllPath).Length / 1KB, 1)
    Write-Host "[TSF] Built $target successfully ($sizeKb KB)"
}
