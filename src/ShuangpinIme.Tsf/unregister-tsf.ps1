# [Gemini] Unregister XiaoShuangIme.Tsf.dll (x64 & x86) from Windows TSF (requires Administrator).
param(
    [string]$InstallDir = "$env:ProgramFiles\XiaoShuangImePLUS\tsf"
)

$ErrorActionPreference = "Stop"

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script in an elevated (Administrator) PowerShell."
}

$errors = @()

$x64Dst = Join-Path $InstallDir "x64\XiaoShuangIme.Tsf.dll"
if (Test-Path $x64Dst) {
    Write-Host "[TSF] Unregistering x64: $x64Dst"
    $p64 = Start-Process -FilePath "$env:WINDIR\System32\regsvr32.exe" -ArgumentList "/u /s `"$x64Dst`"" -Wait -PassThru
    if ($p64.ExitCode -ne 0) {
        $errors += "regsvr32 /u (x64) exited with $($p64.ExitCode)."
    }
}

$x86Dst = Join-Path $InstallDir "x86\XiaoShuangIme.Tsf.dll"
$regsvr32x86 = "$env:WINDIR\SysWOW64\regsvr32.exe"
if ((Test-Path $x86Dst) -and (Test-Path $regsvr32x86)) {
    Write-Host "[TSF] Unregistering x86: $x86Dst"
    $p86 = Start-Process -FilePath $regsvr32x86 -ArgumentList "/u /s `"$x86Dst`"" -Wait -PassThru
    if ($p86.ExitCode -ne 0) {
        $errors += "regsvr32 /u (x86) exited with $($p86.ExitCode)."
    }
}

if ($errors.Count -gt 0) {
    throw ("TSF unregistration incomplete: " + ($errors -join " "))
}

Write-Host "[TSF] Unregistration complete."
