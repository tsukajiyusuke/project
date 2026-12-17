<#
.SYNOPSIS
  Reusable Unity batchmode runner: executes a PipelineTools static method, redirects the full
  Unity log to work_unity/last_run.log, and prints ONLY filtered key lines (RESULT_JSON, diag
  prefixes, compile errors, exceptions) + UNITY_EXIT=<code>. Duplicate lines are collapsed.

.EXAMPLE
  .\scripts\unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdUpperOnFixedLowerBatch -Pattern VMD_LOWER_LOCK,VMD_DERIVED_DIAG
  .\scripts\unity_batch.ps1 -Method VmdMotionImportTool.ImportVmdFolderBatch -MethodArgs "-vmdFolder","assets_raw/motions_vmd" -Pattern VMD_
  .\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -Pattern FIT_3D_DIAG,SOCKET_DEPTH_DIAG
  .\scripts\unity_batch.ps1 -Method Foo.Bar -DryRun    # print the command only

.NOTES
  - Method without a "VRGame." prefix is expanded to "VRGame.Editor.PipelineTools.<Method>".
  - Default is -nographics (fast, for import/derive/diagnostics). Use -Graphics for anything that renders
    (preview MP4 recording MUST NOT use -nographics; prefer scripts/record_unity_preview.ps1 for recording).
  - -Project vrc_ref_project automatically uses Unity 2022.3.22f1 (VRChat reference sandbox).
#>
param(
    [Parameter(Mandatory = $true)][string]$Method,
    [string[]]$MethodArgs = @(),
    [string[]]$Pattern = @(),
    [ValidateSet("unity_project", "vrc_ref_project")][string]$Project = "unity_project",
    [switch]$Graphics,
    [string]$LogFile = "",
    [int]$MaxLines = 80,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$root = "D:\vr-workspace\project"

if ($Project -eq "vrc_ref_project") {
    $unityExe = "D:\vr-workspace\u\2022.3.22f1\Editor\Unity.exe"
    $projectPath = "D:\vr-workspace\vrc_ref_project"
} else {
    $unityExe = "D:\vr-workspace\u\6000.3.30f1\Editor\Unity.exe"
    $projectPath = Join-Path $root "unity_project"
}

if ([string]::IsNullOrWhiteSpace($LogFile)) { $LogFile = Join-Path $root "work_unity\last_run.log" }
New-Item -ItemType Directory -Force -Path (Split-Path $LogFile -Parent) | Out-Null

$fullMethod = if ($Method.StartsWith("VRGame.")) { $Method } else { "VRGame.Editor.PipelineTools.$Method" }

function Quote-Arg([string]$a) {
    if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }
    return $a
}

$argList = @("-batchmode")
if (-not $Graphics) { $argList += "-nographics" }
$argList += @("-quit", "-projectPath", $projectPath, "-executeMethod", $fullMethod)
$argList += $MethodArgs
$argList += @("-logFile", $LogFile)
$argLine = ($argList | ForEach-Object { Quote-Arg $_ }) -join " "

if ($DryRun) {
    Write-Output "DRYRUN: `"$unityExe`" $argLine"
    exit 0
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$p = Start-Process -FilePath $unityExe -ArgumentList $argLine -NoNewWindow -Wait -PassThru
$sw.Stop()

# Default key-line filter + caller-specified prefixes (accepts both -Pattern A,B array and -Pattern "A,B" comma string)
$expandedPattern = @($Pattern | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$prefixes = @("RESULT_JSON:") + $expandedPattern
$prefixRegex = ($prefixes | ForEach-Object { [regex]::Escape($_) }) -join "|"
$regex = "^($prefixRegex)|error CS\d+|Scripts have compiler errors|^[A-Z0-9_]+_ERROR|Exception:"

$seen = New-Object 'System.Collections.Generic.HashSet[string]'
$lines = New-Object 'System.Collections.Generic.List[string]'
if (Test-Path $LogFile) {
    foreach ($m in (Select-String -Path $LogFile -Pattern $regex)) {
        $l = $m.Line.TrimEnd()
        if ($seen.Add($l)) { $lines.Add($l) }
    }
}
$shown = 0
foreach ($l in $lines) {
    if ($shown -ge $MaxLines) { Write-Output "... ($($lines.Count - $MaxLines) more filtered lines in $LogFile)"; break }
    Write-Output $l
    $shown++
}
Write-Output ("UNITY_EXIT={0} ELAPSED={1:F0}s LOG={2}" -f $p.ExitCode, $sw.Elapsed.TotalSeconds, $LogFile)
exit $p.ExitCode
