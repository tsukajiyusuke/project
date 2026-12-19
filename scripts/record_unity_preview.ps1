param(
    [ValidateSet("Single", "NineGrid", "BodyVariants", "RealVsUnity6", "SelfArmCompare", "MotionClips", "MotionCompare", "ThreeVariantsMotion", "FourMotionsSocketGrid", "CustomClipsSocket", "ThreeVariantsSocket")]
    [string]$Mode = "Single",
    [string]$Scene = "Assets/Scenes/MilltinaSoftBodyTest.unity",
    [string]$MotionFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1",
    [string]$CompareFolder = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Derived",
    [string]$Output = "work_unity/previews/milltina_softbody_preview.mp4",
    [int]$Width = 640,
    [int]$Height = 640,
    [int]$TileSize = 480,
    [int]$TileHeight = 540,
    [int]$Fps = 30,
    [double]$Duration = 10.0,
    [double]$MinClipSec = 3.0,
    [double]$CamAzDeg = 72.0,
    [double]$CamElDeg = 8.0,
    [string]$BeforeLabel = "BEFORE",
    [string]$AfterLabel = "AFTER",
    [string]$VariantOrder = "",
    [string]$SequencePreset = "default",
    [string]$SlotFilter = "all4",
    [int]$VariantIndex = 0,
    [string[]]$VariantIndices = @(),
    [int]$PostureMode = 0,
    [int]$MotionIndex = 4,
    [string]$CameraFraming = "closeup",
    [string]$ContactMode = "",
    [double]$LiftFollowGain = -1.0,
    [double]$UnderLiftMeters = -1.0,
    [double]$SqueezeStrength = -1.0,
    [string[]]$ExtraArgs = @(),
    [switch]$DryRun,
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
    "MotionClips"    { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordMotionClipsPreviewBatch" }
    "MotionCompare"       { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordMotionComparePreviewBatch" }
    "ThreeVariantsMotion"   { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordThreeVariantsMotionPreviewBatch" }
    "FourMotionsSocketGrid" { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordFourMotionsSocketGridBatch" }
    "CustomClipsSocket"     { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordCustomClipsSocketPreviewBatch" }
    "ThreeVariantsSocket"   { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.RecordThreeVariantsSocketMotionBatch" }
    default               { "VRGame.Editor.PipelineTools.UnityPreviewRecorderTool.SetupSimulatorAndRecordBatch" }
}

$variantSuffixes = @{ 0 = "cow100"; 1 = "cow0"; 2 = "plusxl" }
$parsedVariantIndices = @($VariantIndices | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { [int]$_ })
$runVariants = if ($parsedVariantIndices.Count -gt 0) { $parsedVariantIndices } else { @($VariantIndex) }
$isMultiVariant = $parsedVariantIndices.Count -gt 0

foreach ($curVarIdx in $runVariants) {
    $curOutput = $Output
    if ($isMultiVariant) {
        $dir = Split-Path $Output -Parent
        $stem = [System.IO.Path]::GetFileNameWithoutExtension($Output)
        $ext = [System.IO.Path]::GetExtension($Output)
        $tag = if ($variantSuffixes.ContainsKey($curVarIdx)) { $variantSuffixes[$curVarIdx] } else { "var$curVarIdx" }
        $curOutput = if ([string]::IsNullOrWhiteSpace($dir)) { "${stem}_${tag}${ext}" } else { Join-Path $dir "${stem}_${tag}${ext}" }
    }

    $unityArgs = @(
        "-batchmode",
        "-projectPath", $projectPath,
        "-executeMethod", $executeMethod,
        "-previewScene", $Scene,
        "-previewOutput", $curOutput,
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
    } elseif ($Mode -eq "MotionClips") {
        $unityArgs += @("-motionFolder", $MotionFolder, "-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-minClipSec", "$MinClipSec", "-variantIndex", "$curVarIdx")
    } elseif ($Mode -eq "MotionCompare") {
        $unityArgs += @("-motionFolder", $MotionFolder, "-compareFolder", $CompareFolder, "-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-minClipSec", "$MinClipSec", "-camAzDeg", "$CamAzDeg", "-camElDeg", "$CamElDeg", "-beforeLabel", $BeforeLabel, "-afterLabel", $AfterLabel)
    } elseif ($Mode -eq "ThreeVariantsMotion") {
        $unityArgs += @("-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-camAzDeg", "$CamAzDeg", "-camElDeg", "$CamElDeg", "-sequencePreset", $SequencePreset)
    } elseif ($Mode -eq "FourMotionsSocketGrid") {
        $unityArgs += @("-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-camAzDeg", "$CamAzDeg", "-camElDeg", "$CamElDeg", "-slotFilter", $SlotFilter, "-variantIndex", "$curVarIdx", "-postureMode", "$PostureMode")
    } elseif ($Mode -eq "CustomClipsSocket") {
        $unityArgs += @("-motionFolder", $MotionFolder, "-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-camAzDeg", "$CamAzDeg", "-camElDeg", "$CamElDeg", "-variantIndex", "$curVarIdx")
        if (-not [string]::IsNullOrWhiteSpace($ContactMode)) { $unityArgs += @("-contactMode", $ContactMode) }
        if ($LiftFollowGain -ge 0.0) { $unityArgs += @("-liftFollowGain", "$LiftFollowGain") }
        if ($UnderLiftMeters -ge 0.0) { $unityArgs += @("-underLiftMeters", "$UnderLiftMeters") }
        if ($SqueezeStrength -ge 0.0) { $unityArgs += @("-squeezeStrength", "$SqueezeStrength") }
    } elseif ($Mode -eq "ThreeVariantsSocket") {
        $unityArgs += @("-motionIndex", "$MotionIndex", "-tileWidth", "$TileSize", "-tileHeight", "$TileHeight", "-camAzDeg", "$CamAzDeg", "-camElDeg", "$CamElDeg", "-cameraFraming", "$CameraFraming")
    }
    if ($ExtraArgs.Count -gt 0) {
        $unityArgs += $ExtraArgs
    }

    if ($DryRun) {
        Write-Output ("DRYRUN[var={0}]: `"{1}`" {2}" -f $curVarIdx, $unityExe, ($unityArgs -join " "))
        continue
    }

    $p = Start-Process -FilePath $unityExe -ArgumentList $unityArgs -NoNewWindow -Wait -PassThru
    $seen = New-Object 'System.Collections.Generic.HashSet[string]'
    if (Test-Path $logFile) {
        foreach ($m in (Select-String -Path $logFile -Pattern "^(RESULT_JSON:|DIAG_VARIANT|U6_SELFARM_|MOTION_DIAG_|PLUG_CALIB|TOP_DOWN_HEAD_CHECK|PREVIEW_RECORDER_ERROR:|.*error CS)")) {
            $l = $m.Line.TrimEnd()
            if ($seen.Add($l)) { Write-Output $l }
        }
    }

    if ($p.ExitCode -ne 0) {
        throw "Unity preview recording failed (variant=$curVarIdx) with exit code $($p.ExitCode). See $logFile"
    }

    if ($NotifyMobile) {
        & "D:\vr-workspace\project\.venv\Scripts\python.exe" "D:\vr-workspace\project\scripts\notify_mobile.py" $NotifyMessage --mp4 $curOutput
    }
}
