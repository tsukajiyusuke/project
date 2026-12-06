# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `D:\vr-workspace` 配下に完全隔離した VR ゲーム（Meta Quest 3 / OpenXR）用アセット・モーション・リップシンク制作環境を構築し、各ワークフロー（A〜D）を開始可能な状態にする。
- **完了したこと**:
  - Unity プロジェクト（`6000.3.30f1` VR テンプレート）のフォルダ確認（`Assets/GameCharacters`, `Assets/Editor/PipelineTools`）と、UPM への `com.hecomi.ulipsync`（`https://github.com/hecomi/uLipSync.git#upm`）および依存パッケージ `com.unity.timeline`（`1.8.13`）の追加・バッチコンパイル成功（エラー 0 件）。
  - Android Build Support（SDK / NDK / OpenJDK）および Unity OpenXR（Quest 3・Touch Plus 対応、独自 SDK なし）設定を確認。
  - `.venv`（Python 3.11.18 / uv）へ RTX 5070 Ti（sm_120）対応の `torch==2.11.0+cu128`（`torchvision`, `torchaudio` 含む）および NVIDIA Kimodo `1.0.0`（`nv-tlabs/kimodo@e1c219c`）＋ C++ 拡張 `motion_correction` を隔離インストールし、`TEXT_ENCODER_DEVICE=cpu`・`cuda:0` 認識・`kimodo_gen` CLI 起動を確認。
  - Hugging Face 認証（`D:\vr-workspace\tools\hf_cache` 隔離済み）および `meta-llama/Meta-Llama-3-8B-Instruct`・`nvidia/Kimodo-SOMA-RP-v1.2` へのアクセス権限を確認（`D:` ドライブ空き約 1,321 GB）。
  - `.gitignore` を作成してキャッシュ類を除外し、`f2cbfb7 初期環境構築完了` をコミット。同位置に `feature_plane` ブランチを作成し、作業用 `dev` ブランチへ切替済み。

## 2. 変更・作成した主なファイルとパス
- `D:\vr-workspace\project\.gitignore`: 新規作成（`.venv/`, `unity_project/Library/`, `Temp/`, `Logs/`, `UserSettings/`, `work_blender/last_run.log`, `work_blender/previews/` 等を除外）
- `D:\vr-workspace\project\unity_project\Packages\manifest.json`: `com.hecomi.ulipsync` および `com.unity.timeline`（`1.8.13`）を追加
- `D:\vr-workspace\project\unity_project\Packages\packages-lock.json`: Unity バッチモードで UPM 解決・生成
- `D:\vr-workspace\enter_env.ps1`: `$env:HF_HOME = "$TOOLS\hf_cache"`、`$env:TORCH_HOME = "$TOOLS\torch_cache"` を追記
- `D:\vr-workspace\tools\mingw64\`: `MotionCorrection` C++ 拡張ビルド用のポータブル MinGW-w64 16.2.0 UCRT を隔離配置
- `D:\vr-workspace\tools\hf_cache\` / `D:\vr-workspace\tools\torch_cache\`: モデル・トークン用隔離ディレクトリ作成
- `D:\vr-workspace\project\.venv\`: PyTorch `2.11.0+cu128`、Kimodo `1.0.0`、`motion_correction`、`cmake`、`ninja` 等を隔離インストール

## 3. 決定したルールや前提条件（`GEMINI.md` に無い今回の作業固有のもの）
- **完全隔離方針**: OS グローバル環境（`C:\Users\...` のキャッシュや `git config --global` 等）は一切変更せず、ツール・キャッシュ・HF トークン・仮想環境はすべて `D:\vr-workspace` 配下に隔離する。
- **Git ブランチ構成**: 現在の作業ブランチは `dev`（`master` / `feature_plane` / `dev` すべて `f2cbfb7`）。リポジトリローカル設定の Git ユーザーは `LocalUser <local@example.com>`。
- **承認ルールの補足**: `GEMINI.md` の Workflow A〜D は 1 ステップごとの承認＋モバイル通知を厳守。ワークフロー外の環境設定や Git 操作はユーザー指示があれば連続実行可。
- **導入済みツールパス**:
  - Blender `5.3.0`: `D:\vr-workspace\tools\blender\blender.exe`
  - Python `3.11.18`: `D:\vr-workspace\project\.venv\Scripts\python.exe`
  - ffprobe `9.1`: `D:\vr-workspace\tools\ffmpeg\bin\ffprobe.exe`
  - Unity `6000.3.30f1`: `D:\vr-workspace\u\6000.3.30f1\Editor\Unity.exe`
- **技術的メモ**:
  - `uLipSync` のコンパイルには `com.unity.timeline` が必須（`manifest.json` に追加済み）。
  - Kimodo 実行時は `HF_HOME=D:\vr-workspace\tools\hf_cache` と `TEXT_ENCODER_DEVICE=cpu` を有効にすること（`enter_env.ps1` で設定済み）。`motion_correction` は MinGW ランタイム DLL 同梱済みのため追加 PATH 不要。

## 4. 次に実行すべき具体的なタスク
- 必要に応じて素材アセットを初回配置する:
  - `assets_raw/characters/`（リターゲット対象キャラクター、リップシンク用なら `あ, い, う, え, お` BlendShape 付き）
  - `assets_raw/audio_jp/`（Workflow B 用日本語音声）
  - `assets_raw/videos_trimmed/`（Workflow A 動画ルート用 MP4）
- ユーザーの指示に応じて `dev` ブランチ上で `GEMINI.md` の各ワークフロー（例: Workflow A - Step 1 の Kimodo 初回モーション生成、または Workflow B / C / D）を 1 ステップずつ開始する。
- Meta Quest 3 実機テストを行う際に、端末側の開発者モード有効化・USB デバッグ許可を行う。
- （任意）引継ぎ完了後、未コミットの `HANDOFF.md` を削除するか管理方針を決める。
