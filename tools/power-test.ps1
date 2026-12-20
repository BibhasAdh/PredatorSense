# Sustained CPU power test: loads every logical CPU and logs package power (Windows RAPL energy counter).
#   powershell -ExecutionPolicy Bypass -File tools\power-test.ps1 -Label "baseline" [-Seconds 90]
# Prints peak and the average of the last 30 s (well past the ~28 s turbo window), and appends to tools\power-log.csv.
param([string]$Label = 'test', [int]$Seconds = 90)

$counter = '\Energy Meter(RAPL_Package0_PKG)\Power'
$csv = Join-Path $PSScriptRoot 'power-log.csv'

function Get-CpuTemp {
    try {
        $r = Invoke-CimMethod -Namespace root\WMI -ClassName AcerGamingFunction -MethodName GetGamingSysInfo -Arguments @{ gmInput = [uint32]0x0101 } -ErrorAction Stop
        if (($r.gmOutput -band 0xFF) -eq 0) { return [int](($r.gmOutput -shr 8) -band 0xFFFF) }
    } catch { }
    return $null
}

$n = [Environment]::ProcessorCount
$jobs = 1..$n | ForEach-Object { Start-Job { $x = 0.0; while ($true) { $x = [math]::Sqrt($x + 12345.678) } } }
$samples = @()
try {
    for ($t = 1; $t -le $Seconds; $t++) {
        Start-Sleep -Seconds 1
        $w = (Get-Counter $counter).CounterSamples[0].CookedValue / 1000
        $temp = if ($t % 5 -eq 0) { Get-CpuTemp } else { $null }
        $samples += [pscustomobject]@{ T = $t; Watts = [math]::Round($w, 1); CpuC = $temp }
        if ($t % 10 -eq 0) { Write-Host ("{0,3}s  {1,5:N1} W  {2}" -f $t, $w, $(if ($temp) { "$temp C" } else { '' })) }
    }
}
finally {
    $jobs | Stop-Job -PassThru | Remove-Job -Force
}

$peak = ($samples | Measure-Object Watts -Maximum).Maximum
$tail = $samples | Where-Object { $_.T -gt ($Seconds - 30) }
$sustained = [math]::Round(($tail | Measure-Object Watts -Average).Average, 1)
$maxTemp = ($samples | Where-Object CpuC | Measure-Object CpuC -Maximum).Maximum
$line = "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4}" -f (Get-Date), $Label, $peak, $sustained, $maxTemp
if (-not (Test-Path $csv)) { 'time,label,peak_w,sustained_w,max_cpu_c' | Out-File $csv -Encoding utf8 }
Add-Content $csv $line
Write-Host ""
Write-Host "[$Label] peak $peak W | sustained (last 30 s) $sustained W | max CPU $maxTemp C"
