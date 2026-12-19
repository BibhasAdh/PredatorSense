# Phase 0 check for the EC power-mode register (0x83) on the PH317-53. Run from an ELEVATED PowerShell.
#   .\ec-turbo-test.ps1 read     full EC dump backup + read 0x83 (no writes)
#   .\ec-turbo-test.ps1 turbo    set bit 5 (0x15 -> 0x35, 56 W)   - only if 0x83 currently reads 0x15/0x35
#   .\ec-turbo-test.ps1 normal   clear bit 5 (0x35 -> 0x15, 45 W) - same guard
# Everything is appended to tools\ec-log.txt.
param([Parameter(Mandatory)][ValidateSet('read', 'turbo', 'normal')][string]$Action)

$ErrorActionPreference = 'Stop'
$probe = "${env:ProgramFiles(x86)}\NoteBook FanControl\ec-probe.exe"
$log = Join-Path $PSScriptRoot 'ec-log.txt'
$reg = 0x83
$known = @(0x15, 0x35)

function Write-Log($s) { Write-Host $s; Add-Content -Path $log -Value $s }

function Invoke-Probe([string[]]$probeArgs) {
    $out = & $probe @probeArgs 2>&1 | Out-String
    Write-Log ("> ec-probe " + ($probeArgs -join ' ') + "`n" + $out.TrimEnd())
    return $out
}

function Read-Register {
    $out = Invoke-Probe @('read', ('0x{0:X2}' -f $reg))
    # Take the last hex number in the output as the value (format is checked by a human in the log).
    $m = [regex]::Matches($out, '0x([0-9A-Fa-f]{1,2})\b')
    if ($m.Count -eq 0) { throw "Could not parse ec-probe output" }
    return [Convert]::ToInt32($m[$m.Count - 1].Groups[1].Value, 16)
}

if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this from an elevated (Administrator) PowerShell."
}
if (-not (Test-Path $probe)) { throw "ec-probe not found at $probe" }

Write-Log "===== $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')  action=$Action"

if ($Action -eq 'read') {
    $backup = Join-Path $PSScriptRoot ("ec-backup-{0:yyyyMMdd-HHmmss}.txt" -f (Get-Date))
    & $probe dump 2>&1 | Out-File -FilePath $backup -Encoding utf8
    Write-Log "Full EC dump saved to $backup"
}

$before = Read-Register
Write-Log ("0x83 = 0x{0:X2}" -f $before)
if ($known -notcontains $before) {
    Write-Log "UNEXPECTED VALUE: expected 0x15 or 0x35. The register map differs on this model; no writes will be made."
    exit 2
}
Write-Log ("Mode: {0}" -f $(if ($before -band 0x20) { '56 W (turbo bit set)' } else { '45 W (normal)' }))
if ($Action -eq 'read') { exit 0 }

$target = if ($Action -eq 'turbo') { $before -bor 0x20 } else { $before -band (-bnot 0x20) -band 0xFF }
if ($target -eq $before) { Write-Log "Already in requested mode."; exit 0 }

Invoke-Probe @('write', ('0x{0:X2}' -f $reg), ('0x{0:X2}' -f $target)) | Out-Null
Start-Sleep -Milliseconds 300
$after = Read-Register
Write-Log ("0x83 after write = 0x{0:X2} ({1})" -f $after, $(if ($after -eq $target) { 'OK' } else { 'DID NOT STICK' }))
