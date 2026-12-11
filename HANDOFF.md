# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `hasami.vmd` 正座版（`PZ1_Seiza_007_Hasami_ArmSqueeze`）の下半身完全固定＋腕主導の胸上下運動化、および `PlusXL` 以外の体型（`Big100_Cow100` / `Big100_Cow0`）における正座・膝立ち両版の腕〜胸外側面密着修正と正式統合（Workflow C）。
- **完了済み（`fix/hasami-seiza-fixed-lower` → `dev` マージ＆プッシュ完了：`430afd1`, `7291bef`）**:
  - **正座 Hasami の下半身完全固定＋腕主導リフト化**: `seizaBounceLegStretch=0.0` で他の正座モーションと同様に下半身を完全固定（`Lower Leg Stretch=-0.850`, `Upper Leg Front-Back=-0.418`, `HipsY=0.225`, `KneeDisp=0.0mm`, `ChestZ=0.2cm`, `HeadZ=0.8cm`）し、肩・腕の上下ポンプ（`upwardShPump=0.36`, `upwardArmPump=0.14`, `armSmoothPasses=3`）＋正座専用ゲイン（`liftFollowGain=1.85`, `underLiftHeightMeters=0.002`）で全3体型 `LTipY=4.83..5.03cm`, `Strain=1.20..1.33x <= 1.35x`, `CrossVerts=0`, `Dent=120/120` を達成。
  - **非 PlusXL 体型（`Cow100` / `Cow0`）の腕〜胸外側面密着修正（正座・膝立ち共通）**: `SelfHandBreastRigController.ApplyLateralArmSqueezeIK` に `nonXl = 1 - xlT` ゲート付きフィッティング（肘外開き抑制・手首奥寄せ・手首高さに応じたドーム輪郭追従）を追加。`Cow100`/`Cow0` の `FAMin` を正座 `17.6/12.9mm`・`20.3/10.4mm`、膝立ち `15.7/15.7mm`・`15.4/14.3mm` へ密着改善（`PlusXL` および既存11ステートは完全非破壊）。
  - **正式昇格＆統合検証完了**: `PZ1_Seiza_007_Hasami_ArmSqueeze.anim`（`PostureMode=1, MotionIndex=6`）を上書き昇格し `CharacterMotionController.controller` を再構築（全13ステート：膝立ち6＋正座7、`states_passed=13/13`, `verified_variants=3`, `MatsWithTex=6/6`, `ErrShaders=0`, `Dent=120/120`、統合後3体型プレビュー2本検証＆Discord配信済）。

## 2. 変更・作成した主なファイルとパス
- **正式統合アセット**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_007_Hasami_ArmSqueeze.anim`（`PostureMode=1, MotionIndex=6`、下半身完全固定＋腕上下ポンプ版）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（全13ステート：膝立ち6＋正座7）
- **ランタイム制御**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`（`ApplyLateralArmSqueezeIK` の `nonXl` ゲート付き `Cow100`/`Cow0` 密着フィット＋高さ連動ドーム追従）
- **再利用 Editor ツール**:
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（正座 Hasami `PostureMode=1, MotionIndex=6` の推奨値を `liftFollowGain=1.85f`, `underLiftHeightMeters=0.002f` へ分離更新、膝立ち Hasami `PostureMode=0, MotionIndex=5` は `1.25f / 0.014f` 維持）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済、`fix/hasami-seiza-fixed-lower` マージ済）。次の機能作業は `dev` から新規ブランチを切る。
- **ローカル未追跡の生クリップ／作業用派生フォルダの除外維持**: `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl/`・`VMD_Hasami/`・`VMD_Hasami_Derived/`・`VMD_Hasami_Kneel_Derived/`（および各 `.meta`）はローカル保持のみで、**絶対に `git add` しない**。
- **既存13ステート非破壊**: `Paizuri_Vol1_Approved/` の既存膝立ち6本（`MotionIndex=0..5`）・正座7本（`MotionIndex=0..6`）の挙動とパラメータ（`BreastSurfaceSocketIK` / `ForearmCradleHug` / `LateralArmSqueeze`）は維持する。
- **Hasami 確定仕様（正座／膝立ち）**:
  - 正座 `PZ1_Seiza_007_Hasami_ArmSqueeze`（`PostureMode=1, MotionIndex=6`）: 下半身完全固定（`seizaBounceLegStretch=0.0`）＋腕ポンプ（`upwardShPump=0.36`, `upwardArmPump=0.14`, `armSmoothPasses=3`）、`stateContactMode=LateralArmSqueeze`, `liftFollowGain=1.85`, `underLiftHeightMeters=0.002`, `squeezeStrength=0.92`, `cleavageSocketMode=Normal`。
  - 膝立ち `PZ1_Kneel_006_Hasami_ArmSqueeze`（`PostureMode=0, MotionIndex=5`）: `stateContactMode=LateralArmSqueeze`, `liftFollowGain=1.25`, `underLiftHeightMeters=0.014`, `squeezeStrength=0.92`, `cleavageSocketMode=Normal`。
  - `LateralArmSqueeze` の腕密着補正は `nonXl = 1 - xlT` ゲートで `Cow100`/`Cow0` のみに適用し、`PlusXL` は変更しない。

## 4. 次に実行すべき具体的なタスク
- ユーザーから次の対象作業の指示を受ける（例：新規 VMD / Workflow A モーションの追加・別区間抽出、`PZ1_Seiza_006_Girl05_ArmHug` の膝立ち版作成、または Workflow D の World Space UI での全13ステート＆`MotionSpeed` 切替接続）。
- 着手時は `references/cli_tools.md` と該当 `.agents/skills/<skill>/SKILL.md` のみを読み込み、Mode 1（1ステップ実行→検証配信→停止）に従って進める。
