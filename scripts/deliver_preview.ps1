<#
.SYNOPSIS
  One-shot end-of-step delivery for a preview MP4:
    1) scripts/verify_mp4.py gate (ffprobe + signalstats + optional per-tile/segment motion)
    2) scripts/clean_unity_noise.ps1 (revert known Unity batchmode noise files)
    3) scripts/notify_mobile.py "<Message>" --mp4 <Mp4>
  Stops before notifying if verification FAILS (unless -Force).

.EXAMPLE
  .\scripts\deliver_preview.ps1 -Mp4 work_unity/previews/x_v02.mp4 -Message "Workflow C Step 1 v02" -Grid 2x1 -TopPad 40 -Segments 2
  .\scripts\deliver_preview.ps1 -Mp4 work_unity/previews/x_v02.mp4 -DryRun   # verify only; list noise; no revert / no notify
#>
param(
    [Parameter(Mandatory = $true)][string]$Mp4,
    [string]$Message = "",
    [string]$Grid = "",
    [int]$TopPad = 0,
    [int]$Segments = 1,
    [switch]$SkipClean,
    [switch]$Force,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$root = "D:\vr-workspace\project"
Set-Location $root

$verifyArgs = @("scripts\verify_mp4.py", $Mp4, "--segments", "$Segments")
if ($Grid) { $verifyArgs += @("--grid", $Grid, "--top-pad", "$TopPad") }
& python @verifyArgs
$verifyExit = $LASTEXITCODE

if ($verifyExit -ne 0 -and -not $Force) {
    Write-Output "DELIVER: ABORTED (verification failed; fix or pass -Force)"
    exit 1
}

if (-not $SkipClean) {
    if ($DryRun) { & "$root\scripts\clean_unity_noise.ps1" -List }
    else { & "$root\scripts\clean_unity_noise.ps1" }
}

if ($DryRun) {
    Write-Output "DELIVER: DRYRUN (notification skipped)"
    exit 0
}

if ([string]::IsNullOrWhiteSpace($Message)) { $Message = "Unity Preview MP4 ready: " + (Split-Path $Mp4 -Leaf) }
$py = Join-Path $root ".venv\Scripts\python.exe"
if (-not (Test-Path $py)) { $py = "python" }
& $py (Join-Path $root "scripts\notify_mobile.py") $Message --mp4 $Mp4
Write-Output "DELIVER: DONE (notify exit=$LASTEXITCODE)"
exit 0
