# [Gemini] Install and register XiaoShuangIme.Tsf.dll (x64 & x86) to Program Files (requires Administrator).
param(
    [string]$InstallDir = "$env:ProgramFiles\XiaoShuangImePLUS\tsf"
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script in an elevated (Administrator) PowerShell."
}

$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$x64Src = Join-Path $srcDir "bin\x64\XiaoShuangIme.Tsf.dll"
$x86Src = Join-Path $srcDir "bin\x86\XiaoShuangIme.Tsf.dll"

if (-not (Test-Path $x64Src)) {
    throw "Missing x64 DLL: $x64Src. Run build-tsf.ps1 first."
}

$x64DstDir = Join-Path $InstallDir "x64"
$x86DstDir = Join-Path $InstallDir "x86"
$x64Dst = Join-Path $x64DstDir "XiaoShuangIme.Tsf.dll"
$x86Dst = Join-Path $x86DstDir "XiaoShuangIme.Tsf.dll"
$x64Bak = "$x64Dst.bak"
$x86Bak = "$x86Dst.bak"

$x64HadPrev = Test-Path $x64Dst
$x86HadPrev = Test-Path $x86Dst
$x64Copied = $false
$x86Copied = $false
$x64Registered = $false

try {
    New-Item -ItemType Directory -Path $x64DstDir -Force | Out-Null
    if ($x64HadPrev) {
        Copy-Item -Path $x64Dst -Destination $x64Bak -Force
    }
    Copy-Item -Path $x64Src -Destination $x64Dst -Force
    $x64Copied = $true

    Write-Host "[TSF] Registering x64: $x64Dst"
    $p64 = Start-Process -FilePath "$env:WINDIR\System32\regsvr32.exe" -ArgumentList "/s `"$x64Dst`"" -Wait -PassThru
    if ($p64.ExitCode -ne 0) {
        throw "regsvr32 (x64) failed with exit code $($p64.ExitCode)."
    }
    $x64Registered = $true

    if (Test-Path $x86Src) {
        New-Item -ItemType Directory -Path $x86DstDir -Force | Out-Null
        if ($x86HadPrev) {
            Copy-Item -Path $x86Dst -Destination $x86Bak -Force
        }
        Copy-Item -Path $x86Src -Destination $x86Dst -Force
        $x86Copied = $true

        $regsvr32x86 = "$env:WINDIR\SysWOW64\regsvr32.exe"
        if (Test-Path $regsvr32x86) {
            Write-Host "[TSF] Registering x86: $x86Dst"
            $p86 = Start-Process -FilePath $regsvr32x86 -ArgumentList "/s `"$x86Dst`"" -Wait -PassThru
            if ($p86.ExitCode -ne 0) {
                throw "regsvr32 (x86) failed with exit code $($p86.ExitCode)."
            }
        }
    }

    Remove-Item -Path $x64Bak, $x86Bak -Force -ErrorAction SilentlyContinue
}
catch {
    Write-Warning "[TSF] Registration failed, rolling back..."

    if ($x86HadPrev -and (Test-Path $x86Bak)) {
        Move-Item -Path $x86Bak -Destination $x86Dst -Force -ErrorAction SilentlyContinue
    }
    elseif ($x86Copied -and (Test-Path $x86Dst)) {
        Remove-Item -Path $x86Dst -Force -ErrorAction SilentlyContinue
    }

    if ($x64HadPrev -and (Test-Path $x64Bak)) {
        Move-Item -Path $x64Bak -Destination $x64Dst -Force -ErrorAction SilentlyContinue
        if ($x64Registered) {
            Start-Process -FilePath "$env:WINDIR\System32\regsvr32.exe" -ArgumentList "/s `"$x64Dst`"" -Wait | Out-Null
        }
    }
    elseif ($x64Registered -and (Test-Path $x64Dst)) {
        $rollback64 = Start-Process -FilePath "$env:WINDIR\System32\regsvr32.exe" -ArgumentList "/u /s `"$x64Dst`"" -Wait -PassThru
        if ($rollback64.ExitCode -eq 0) {
            Remove-Item -Path $x64Dst -Force -ErrorAction SilentlyContinue
        }
        else {
            Write-Warning "[TSF] x64 rollback unregister failed (exit $($rollback64.ExitCode)); keeping $x64Dst to avoid dangling registration."
        }
    }
    elseif ($x64Copied -and (Test-Path $x64Dst)) {
        Remove-Item -Path $x64Dst -Force -ErrorAction SilentlyContinue
    }

    throw
}

Write-Host "[TSF] Registration complete. Start host with --tsf and switch via Win+Space."
