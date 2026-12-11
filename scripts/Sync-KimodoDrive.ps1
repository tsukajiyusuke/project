<#
.SYNOPSIS
    Google Drive (motions_kimodo_bridge) <-> D:\vr-workspace\project ファイル連携専用スクリプト
    (.npz 解析・IK constraints 生成・240フレーム RESULT_JSON 検証はすべて Gemini 側で実施)

.DESCRIPTION
    ローカル側の責務を Google Drive との安全なファイル同期と kimodo_gen 呼び出し補助のみに限定します。
    - Python / NumPy / SciPy 等のローカル依存ゼロ（PowerShell 標準機能のみで完結）
    - AGENTS.md 準拠:
      1) -DiagnoseOnly $true によるパス疎通・上書き衝突の事前検証 (RESULT_JSON: 出力)
      2) assets_raw\motions_kimodo\ の既存ファイル上書き保護（SHA-256 一致時のみ冪等スキップ、不一致はブロック）
      3) 一時ファイル経由のアトミックコピーによる Google Drive 同期中の破損・競合防止
#>
param(
    [ValidateSet("PushExisting", "Pull", "PushResult", "RunAndSync")]
    [string]$Mode = "Pull",

    [string]$JobSlug = "",

    [bool]$DiagnoseOnly = $false,

    [string]$ProjectRoot = "D:\vr-workspace\project",

    [string]$DriveBridgeDir = $env:KIMODO_DRIVE_BRIDGE_DIR,

    [ValidateSet("native", "docker")]
    [string]$KimodoRunner = "native",

    [string]$DockerComposeDir = ""
)

$ErrorActionPreference = "Stop"

function Write-ResultJson {
    param([hashtable]$Payload)
    $json = $Payload | ConvertTo-Json -Depth 6 -Compress
    Write-Output "RESULT_JSON:$json"
}

function Resolve-DriveBridgePath {
    param([string]$ExplicitPath)
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath) -and (Test-Path -LiteralPath $ExplicitPath)) {
        return (Resolve-Path -LiteralPath $ExplicitPath).Path
    }
    $candidates = @(
        "G:\マイドライブ\motions_kimodo_bridge",
        "G:\My Drive\motions_kimodo_bridge",
        "$env:USERPROFILE\Google Drive\motions_kimodo_bridge",
        "$env:USERPROFILE\マイドライブ\motions_kimodo_bridge"
    )
    foreach ($c in $candidates) {
        if (Test-Path -LiteralPath $c) {
            return (Resolve-Path -LiteralPath $c).Path
        }
    }
    throw "Google Drive の motions_kimodo_bridge が見つかりません。環境変数 KIMODO_DRIVE_BRIDGE_DIR または -DriveBridgeDir を指定してください。"
}

function Resolve-KimodoGenPath {
    param([string]$RootDir)
    $venvExe = Join-Path $RootDir ".venv\Scripts\kimodo_gen.exe"
    if (Test-Path -LiteralPath $venvExe) {
        return (Resolve-Path -LiteralPath $venvExe).Path
    }
    $cmd = Get-Command kimodo_gen -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }
    return $null
}

function Ensure-KimodoEnvironment {
    $wsRoot = Split-Path -Parent $ProjectRoot
    $toolsRoot = Join-Path $wsRoot "tools"
    if ([string]::IsNullOrWhiteSpace($env:HF_HOME) -and (Test-Path -LiteralPath (Join-Path $toolsRoot "hf_cache"))) {
        $env:HF_HOME = Join-Path $toolsRoot "hf_cache"
    }
    if ([string]::IsNullOrWhiteSpace($env:TORCH_HOME) -and (Test-Path -LiteralPath (Join-Path $toolsRoot "torch_cache"))) {
        $env:TORCH_HOME = Join-Path $toolsRoot "torch_cache"
    }
    if ([string]::IsNullOrWhiteSpace($env:TEXT_ENCODER_DEVICE)) {
        $env:TEXT_ENCODER_DEVICE = "cpu"
    }
    if ([string]::IsNullOrWhiteSpace($env:TEXT_ENCODER_MODE)) {
        $env:TEXT_ENCODER_MODE = "local"
    }
}

function Copy-FileAtomic {
    param(
        [Parameter(Mandatory = $true)][string]$SourcePath,
        [Parameter(Mandatory = $true)][string]$DestinationPath,
        [bool]$ProtectExisting = $false
    )

    if (-not (Test-Path -LiteralPath $SourcePath)) {
        throw "コピー元ファイルが存在しません: $SourcePath"
    }

    $destDir = Split-Path -Parent $DestinationPath
    if (-not (Test-Path -LiteralPath $destDir)) {
        New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    }

    if (Test-Path -LiteralPath $DestinationPath) {
        $srcHash = (Get-FileHash -LiteralPath $SourcePath -Algorithm SHA256).Hash
        $dstHash = (Get-FileHash -LiteralPath $DestinationPath -Algorithm SHA256).Hash
        if ($srcHash -eq $dstHash) {
            return "skipped_identical"
        }
        if ($ProtectExisting) {
            throw "AGENTS.md 上書き保護エラー: 既に異なる内容のファイルが存在します -> $DestinationPath"
        }
    }

    $tmpName = ".~sync_" + [System.IO.Path]::GetFileName($DestinationPath) + "." + [guid]::NewGuid().ToString("N").Substring(0, 8)
    $tmpPath = Join-Path $destDir $tmpName
    Copy-Item -LiteralPath $SourcePath -Destination $tmpPath -Force
    Move-Item -LiteralPath $tmpPath -Destination $DestinationPath -Force
    return "copied"
}

try {
    $ResolvedDriveRoot = Resolve-DriveBridgePath -ExplicitPath $DriveBridgeDir
    $AssetsRawRoot = Join-Path $ProjectRoot "assets_raw\motions_kimodo"
    $WorkRoot = Join-Path $ProjectRoot "work_kimodo"

    # -DiagnoseOnly $true : ファイル変更を行わず疎通・ランナー・衝突チェックのみ実施
    if ($DiagnoseOnly) {
        $driveJobPath = if ($JobSlug) { Join-Path $ResolvedDriveRoot $JobSlug } else { $ResolvedDriveRoot }
        $rawJobPath = if ($JobSlug) { Join-Path $AssetsRawRoot $JobSlug } else { $AssetsRawRoot }
        $driveFiles = if (Test-Path -LiteralPath $driveJobPath) { @(Get-ChildItem -LiteralPath $driveJobPath -File | Select-Object -ExpandProperty Name) } else { @() }
        $rawFiles = if (Test-Path -LiteralPath $rawJobPath) { @(Get-ChildItem -LiteralPath $rawJobPath -File | Select-Object -ExpandProperty Name) } else { @() }

        $kimodoGenPath = if ($KimodoRunner -eq "native") { Resolve-KimodoGenPath -RootDir $ProjectRoot } else { $null }
        $runnerOk = if ($KimodoRunner -eq "native") { -not [string]::IsNullOrWhiteSpace($kimodoGenPath) } else { -not [string]::IsNullOrWhiteSpace($DockerComposeDir) -and (Test-Path -LiteralPath $DockerComposeDir) }

        $hasRunManifest = ($driveFiles -contains "kimodo_run.json")
        $hasConstraints = (@($driveFiles | Where-Object { $_ -like "constraints*.json" }).Count -gt 0)
        $conflicts = @()
        if ($JobSlug -and $hasRunManifest -and (Test-Path -LiteralPath $rawJobPath)) {
            $manifestPath = Join-Path $driveJobPath "kimodo_run.json"
            $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
            $expectedTargets = @()
            if (-not [string]::IsNullOrWhiteSpace($manifest.output_stem)) {
                $expectedTargets += "$($manifest.output_stem).npz"
                if ($null -ne $manifest.kimodo_args -and $manifest.kimodo_args.bvh -eq $true) {
                    $expectedTargets += "$($manifest.output_stem).bvh"
                }
            }
            if (-not [string]::IsNullOrWhiteSpace($manifest.constraints_file)) {
                $expectedTargets += [string]$manifest.constraints_file
            }
            foreach ($t in $expectedTargets) {
                if ($rawFiles -contains $t) {
                    $conflicts += $t
                }
            }
        }

        Write-ResultJson @{
            status               = "ok"
            diagnose_only        = $true
            mode                 = $Mode
            job_slug             = $JobSlug
            drive_bridge_root    = $ResolvedDriveRoot
            drive_job_exists     = (Test-Path -LiteralPath $driveJobPath)
            drive_files          = $driveFiles
            has_run_manifest     = $hasRunManifest
            has_constraints      = $hasConstraints
            kimodo_runner        = $KimodoRunner
            kimodo_gen_available = $runnerOk
            kimodo_gen_path      = $kimodoGenPath
            assets_raw_path      = $rawJobPath
            assets_raw_exists    = (Test-Path -LiteralPath $rawJobPath)
            assets_raw_files     = $rawFiles
            assets_raw_conflicts = $conflicts
        }
        exit 0
    }

    # Mode 1: PushExisting (ローカルの assets_raw\motions_kimodo から Google Drive へ既存ファイルを同期)
    if ($Mode -eq "PushExisting") {
        $targetFolders = if ([string]::IsNullOrWhiteSpace($JobSlug)) {
            Get-ChildItem -LiteralPath $AssetsRawRoot -Directory
        }
        else {
            @(Get-Item -LiteralPath (Join-Path $AssetsRawRoot $JobSlug))
        }

        $syncedFiles = @()
        foreach ($dir in $targetFolders) {
            $driveSubDir = Join-Path $ResolvedDriveRoot $dir.Name
            New-Item -ItemType Directory -Force -Path $driveSubDir | Out-Null
            $files = Get-ChildItem -LiteralPath $dir.FullName -File | Where-Object { $_.Extension -in @(".npz", ".json", ".bvh", ".txt") }
            foreach ($f in $files) {
                $dst = Join-Path $driveSubDir $f.Name
                $res = Copy-FileAtomic -SourcePath $f.FullName -DestinationPath $dst -ProtectExisting $false
                $syncedFiles += @{ folder = $dir.Name; file = $f.Name; action = $res }
            }
        }

        Write-ResultJson @{
            status       = "ok"
            mode         = "PushExisting"
            drive_root   = $ResolvedDriveRoot
            synced_count = $syncedFiles.Count
            files        = $syncedFiles
        }
        exit 0
    }

    if ([string]::IsNullOrWhiteSpace($JobSlug)) {
        throw "Mode '$Mode' では -JobSlug の指定が必須です。"
    }

    $DriveJobDir = Join-Path $ResolvedDriveRoot $JobSlug
    $WorkJobDir = Join-Path $WorkRoot $JobSlug
    $RawJobDir = Join-Path $AssetsRawRoot $JobSlug

    # Mode 2: Pull (Gemini が Google Drive に出力した kimodo_run.json と constraints*.json をローカル作業領域へ取得)
    if ($Mode -in @("Pull", "RunAndSync")) {
        if (-not (Test-Path -LiteralPath $DriveJobDir)) {
            throw "Google Drive に対象ジョブフォルダが見つかりません: $DriveJobDir"
        }
        New-Item -ItemType Directory -Force -Path $WorkJobDir | Out-Null

        $pulled = @()
        $specFiles = @(Get-ChildItem -LiteralPath $DriveJobDir -File | Where-Object {
            $_.Name -eq "kimodo_run.json" -or $_.Name -like "constraints*.json"
        })
        if ($specFiles.Count -eq 0) {
            throw "Google Drive ($DriveJobDir) に kimodo_run.json または constraints*.json が存在しません。"
        }

        foreach ($sf in $specFiles) {
            $dstWork = Join-Path $WorkJobDir $sf.Name
            $act = Copy-FileAtomic -SourcePath $sf.FullName -DestinationPath $dstWork -ProtectExisting $false
            $pulled += @{ file = $sf.Name; destination = $dstWork; action = $act }
        }

        if ($Mode -eq "Pull") {
            Write-ResultJson @{
                status   = "ok"
                mode     = "Pull"
                job_slug = $JobSlug
                work_dir = $WorkJobDir
                pulled   = $pulled
            }
            exit 0
        }
    }

    # Mode 4 前半: RunAndSync の場合は kimodo_run.json の内容に従って kimodo_gen を実行
    if ($Mode -eq "RunAndSync") {
        $runJsonPath = Join-Path $WorkJobDir "kimodo_run.json"
        if (-not (Test-Path -LiteralPath $runJsonPath)) {
            throw "RunAndSync には kimodo_run.json が必要です: $runJsonPath"
        }
        $runCfg = Get-Content -LiteralPath $runJsonPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $outStem = Join-Path $WorkJobDir $runCfg.output_stem

        $cliArgs = @(
            [string]$runCfg.prompt,
            "--model", [string]$runCfg.kimodo_args.model,
            "--duration", "$($runCfg.kimodo_args.duration_sec)"
        )
        if ($null -ne $runCfg.kimodo_args.diffusion_steps) {
            $cliArgs += @("--diffusion_steps", "$($runCfg.kimodo_args.diffusion_steps)")
        }
        if ($null -ne $runCfg.kimodo_args.num_samples) {
            $cliArgs += @("--num_samples", "$($runCfg.kimodo_args.num_samples)")
        }
        if ($null -ne $runCfg.kimodo_args.seed) {
            $cliArgs += @("--seed", "$($runCfg.kimodo_args.seed)")
        }

        if (-not [string]::IsNullOrWhiteSpace($runCfg.kimodo_args.cfg_type)) {
            $cliArgs += @("--cfg_type", [string]$runCfg.kimodo_args.cfg_type)
            if ($null -ne $runCfg.kimodo_args.cfg_weights -and $runCfg.kimodo_args.cfg_weights.Count -gt 0) {
                $cliArgs += "--cfg_weight"
                foreach ($w in $runCfg.kimodo_args.cfg_weights) {
                    $cliArgs += "$w"
                }
            }
        }

        if ($runCfg.kimodo_args.bvh -eq $true) {
            $cliArgs += "--bvh"
            if ($runCfg.kimodo_args.bvh_standard_tpose -eq $true) {
                $cliArgs += "--bvh_standard_tpose"
            }
        }

        if (-not [string]::IsNullOrWhiteSpace($runCfg.constraints_file)) {
            $cPath = Join-Path $WorkJobDir $runCfg.constraints_file
            if (-not (Test-Path -LiteralPath $cPath)) {
                throw "指定された constraints_file が見つかりません: $cPath"
            }
            $cliArgs += @("--constraints", $cPath)
        }

        $cliArgs += @("--output", $outStem)

        if ($KimodoRunner -eq "native") {
            $kimodoExe = Resolve-KimodoGenPath -RootDir $ProjectRoot
            if ([string]::IsNullOrWhiteSpace($kimodoExe)) {
                throw "kimodo_gen が見つかりません (.venv\Scripts\kimodo_gen.exe または PATH を確認してください)。"
            }
            Ensure-KimodoEnvironment
            & $kimodoExe @cliArgs
        }
        else {
            if ([string]::IsNullOrWhiteSpace($DockerComposeDir)) {
                throw "Docker モードでは -DockerComposeDir の指定が必要です。"
            }
            Push-Location $DockerComposeDir
            try {
                & docker compose exec -T demo kimodo_gen @cliArgs
            }
            finally {
                Pop-Location
            }
        }
        if ($LASTEXITCODE -ne 0) {
            throw "kimodo_gen の実行が異常終了しました (ExitCode=$LASTEXITCODE)"
        }
    }

    # Mode 3 & 4 後半: PushResult (ローカル生成結果 .npz/.bvh/constraints を assets_raw へ非破壊保存し、.npz/.bvh を Google Drive へ同期)
    if ($Mode -in @("PushResult", "RunAndSync")) {
        $sourceDir = if (Test-Path -LiteralPath $WorkJobDir) { $WorkJobDir } else { $RawJobDir }
        if (-not (Test-Path -LiteralPath $sourceDir)) {
            throw "同期元フォルダが存在しません: $sourceDir"
        }

        $artifacts = @(Get-ChildItem -LiteralPath $sourceDir -File | Where-Object {
            $_.Extension -in @(".npz", ".bvh") -or $_.Name -like "constraints*.json"
        })
        if ($artifacts.Count -eq 0) {
            throw "同期対象の .npz / .bvh / constraints*.json が見つかりません: $sourceDir"
        }

        $promotedRaw = @()
        $pushedDrive = @()

        foreach ($art in $artifacts) {
            # 1) assets_raw\motions_kimodo\{JobSlug}\ への非破壊格納（既存ファイルとハッシュが異なる場合はブロック）
            if ($sourceDir -ne $RawJobDir) {
                $dstRaw = Join-Path $RawJobDir $art.Name
                $actRaw = Copy-FileAtomic -SourcePath $art.FullName -DestinationPath $dstRaw -ProtectExisting $true
                $promotedRaw += @{ file = $art.Name; action = $actRaw }
            }

            # 2) Google Drive motions_kimodo_bridge\{JobSlug}\ への同期（.npz / .bvh のみ返送、Gemini の constraints は上書きしない）
            if ($art.Extension -in @(".npz", ".bvh")) {
                $dstDrive = Join-Path $DriveJobDir $art.Name
                $actDrive = Copy-FileAtomic -SourcePath $art.FullName -DestinationPath $dstDrive -ProtectExisting $false
                $pushedDrive += @{ file = $art.Name; action = $actDrive }
            }
        }

        Write-ResultJson @{
            status              = "ok"
            mode                = $Mode
            job_slug            = $JobSlug
            promoted_assets_raw = $promotedRaw
            synced_google_drive = $pushedDrive
        }
        exit 0
    }
}
catch {
    Write-ResultJson @{
        status   = "error"
        mode     = $Mode
        job_slug = $JobSlug
        error    = $_.Exception.Message
    }
    exit 1
}
