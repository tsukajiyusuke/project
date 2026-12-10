<#
.SYNOPSIS
  Reverts the known files that Unity batchmode touches automatically (no intended change),
  so they never leak into commits. Only files that are actually modified are reverted.

.EXAMPLE
  .\scripts\clean_unity_noise.ps1          # revert modified noise files
  .\scripts\clean_unity_noise.ps1 -List    # dry run: only list which would be reverted
  .\scripts\clean_unity_noise.ps1 -Extra unity_project/Assets/Foo.asset
#>
param(
    [switch]$List,
    [string[]]$Extra = @()
)

$ErrorActionPreference = "Stop"
Set-Location "D:\vr-workspace\project"

$noise = @(
    "unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_Face_Alpha.mat",
    "unity_project/Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat",
    "unity_project/Assets/Scenes/MilltinaMotionTest.unity.meta",
    "unity_project/Assets/XR/Settings/OpenXRPackageSettings.asset",
    "unity_project/ProjectSettings/lilToonSetting.json"
) + $Extra

$modified = @()
foreach ($f in $noise) {
    $st = git status --porcelain -- $f 2>$null
    if ($st -and $st.Trim().StartsWith("M")) { $modified += $f }
}

if ($modified.Count -eq 0) {
    Write-Output "NOISE_CLEAN: nothing to revert"
    exit 0
}

if ($List) {
    $modified | ForEach-Object { Write-Output "NOISE_WOULD_REVERT: $_" }
    exit 0
}

git checkout -- @modified 2>$null
$modified | ForEach-Object { Write-Output "NOISE_REVERTED: $_" }
exit 0
