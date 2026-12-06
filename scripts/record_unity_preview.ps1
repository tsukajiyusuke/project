param(
    [string]$Scene = "Assets/Scenes/MilltinaSoftBodyTest.unity",
    [string]$Output = "work_unity/previews/milltina_softbody_preview.mp4",
    [int]$Width = 640,
    [int]$Height = 640,
    [int]$Fps = 30,
    [double]$Duration = 10.0,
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

$unityArgs = @(
    "-batchmode",
    "-projectPath", $projectPath,
    "-executeMethod", "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.SetupSimulatorAndRecordBatch",
    "-previewScene", $Scene,
    "-previewOutput", $Output,
    "-previewWidth", "$Width",
    "-previewHeight", "$Height",
    "-previewFps", "$Fps",
    "-previewDuration", "$Duration",
    "-logFile", $logFile
)
if ($SkipXrSim) { $unityArgs += "-skipXrSim" }

$p = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -Wait -PassThru
Select-String -Path $logFile -Pattern "^(RESULT_JSON:|PREVIEW_RECORDER_ERROR:|.*error CS)" | ForEach-Object { $_.Line }

if ($p.ExitCode -ne 0) {
    throw "Unity preview recording failed with exit code $($p.ExitCode). See $logFile"
}

if ($NotifyMobile) {
    & "D:\vr-workspace\project\.venv\Scripts\python.exe" "D:\vr-workspace\project\scripts\notify_mobile.py" $NotifyMessage --mp4 $Output
}
