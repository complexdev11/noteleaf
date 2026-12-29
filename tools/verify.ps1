# Runs Noteleaf's test groups at the same time, each in its own folder. Exit code 0 means all passed.
param(
    [string]$Exe,
    [string[]]$Groups = @('core', 'appearance', 'ink', 'objects', 'tools', 'panels', 'features', 'storage', 'design'),
    [string]$Output
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$Exe) { $Exe = Join-Path $root 'src\Noteleaf.exe' }
if (!(Test-Path -LiteralPath $Exe)) { throw "$Exe was not found. Run src\Build.ps1 first." }
$Exe = (Resolve-Path -LiteralPath $Exe).Path
if (!$Output) { $Output = Join-Path $root ('.verify\' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
if (Test-Path -LiteralPath $Output) { throw "$Output already exists. Each run needs a new folder." }
# powershell -File passes "a,b" as one string.
$Groups = @($Groups | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$known = 'core', 'appearance', 'ink', 'objects', 'tools', 'panels', 'features', 'storage', 'design'
$unknown = @($Groups | Where-Object { $known -notcontains $_ })
if ($unknown.Count) { throw "Unknown group: $($unknown -join ', '). Choose from $($known -join ', ')." }

$runs = foreach ($group in $Groups) {
    $folder = Join-Path $Output $group
    New-Item -ItemType Directory -Force $folder | Out-Null
    $process = Start-Process $Exe -ArgumentList '--verify', "`"$folder\report.txt`"", $group -PassThru
    $null = $process.Handle
    [pscustomobject]@{ Group = $group; Process = $process; Report = "$folder\report.txt" }
}
$failed = 0
$limit = (Get-Date).AddSeconds(120)
foreach ($run in $runs) {
    $left = [Math]::Max(1, [int]($limit - (Get-Date)).TotalMilliseconds)
    $ended = $run.Process.WaitForExit($left)
    if (!$ended) { $run.Process.Kill(); "FAIL $($run.Group) (timed out)" }
    elseif ($run.Process.ExitCode -ne 0) { "FAIL $($run.Group) (exit code $($run.Process.ExitCode))" }
    else { "PASS $($run.Group)"; continue }
    $failed++
    if (Test-Path -LiteralPath $run.Report) { Get-Content -LiteralPath $run.Report -Encoding utf8 -Tail 12 } else { 'No report was written.' }
}
"Reports: $Output"
if ($failed) { exit 1 }
exit 0
