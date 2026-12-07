param(
    [ValidateSet("Single", "NineGrid", "BodyVariants", "RealVsUnity6", "SelfArmCompare")]
    [string]$Mode = "Single",
    [string]$Scene = "Assets/Scenes/MilltinaSoftBodyTest.unity",
    [string]$Output = "work_unity/previews/milltina_softbody_preview.mp4",
    [int]$Width = 640,
    [int]$Height = 640,
    [int]$TileSize = 480,
    [int]$Fps = 30,
    [double]$Duration = 10.0,
    [string]$VariantOrder = "",
    [switch]$SkipXrSim,
    [switch]$NotifyMobile,
    [string]$NotifyMessage = "Unity Preview MP4 ready"
)

$ErrorActionPreference = "Stop"
$unityExe = "D:\vr-workspace\u\6000.3.30f1\Editor\Unity.exe"
$projectPath = "D:\vr-workspace\project\unity_project"
$logDir = "D:\vr-workspace\project\work_unity"
New-Item -ItemType Directory -Force -Path $logDir, "$logDir\previews" | Out-Null
$logFile = Join-Path $logDir "last_run.log"

$executeMethod = switch ($Mode) {
    "NineGrid"       { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordNinePresetGridBatch" }
    "BodyVariants"   { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordBodyShapeVariantsCompareBatch" }
    "RealVsUnity6"   { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordRealVsUnity6CompareBatch" }
    "SelfArmCompare" { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordSelfArmRealVsUnity6CompareBatch" }
    default          { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.SetupSimulatorAndRecordBatch" }
}

$unityArgs = @(
    "-batchmode",
    "-projectPath", $projectPath,
    "-executeMethod", $executeMethod,
    "-previewScene", $Scene,
    "-previewOutput", $Output,
    "-previewFps", "$Fps",
    "-previewDuration", "$Duration",
    "-logFile", $logFile
)
if ($Mode -eq "Single") {
    $unityArgs += @("-previewWidth", "$Width", "-previewHeight", "$Height")
    if ($SkipXrSim) { $unityArgs += "-skipXrSim" }
} elseif ($Mode -eq "NineGrid" -or $Mode -eq "BodyVariants") {
    $unityArgs += @("-previewTileSize", "$TileSize")
    if ($Mode -eq "BodyVariants" -and -not [string]::IsNullOrWhiteSpace($VariantOrder)) {
        $unityArgs += @("-variantOrder", $VariantOrder)
    }
}

$p = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -Wait -PassThru
Select-String -Path $logFile -Pattern "^(RESULT_JSON:|DIAG_VARIANT|U6_SELFARM_|PREVIEW_RECORDER_ERROR:|.*error CS)" | ForEach-Object { $_.Line }

if ($p.ExitCode -ne 0) {
    throw "Unity preview recording failed with exit code $($p.ExitCode). See $logFile"
}

if ($NotifyMobile) {
    & "D:\vr-workspace\project\.venv\Scripts\python.exe" "D:\vr-workspace\project\scripts\notify_mobile.py" $NotifyMessage --mp4 $Output
}
