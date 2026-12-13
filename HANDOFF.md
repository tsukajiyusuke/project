# HANDOFF

## 1. 現在の目標と完了したこと
- **現在の目標**: `Milltina` 全3体型（`Big100_Cow0` / `Big100_Cow100` / `Cow100_PlusXL`）の四つん這いモーション群（`PostureMode=2`: `AllFours`）および仰向けパートナー（`Superhero_Male_HeadlessNoShorts_v02`）＋GPZ縦プラグを整備し、`CharacterMotionController` へ統合・VR ランタイム UI へ展開すること。
- **完了済み（`feat/allfours-grind-twist` `3a0f62f` → `dev` マージ `6eaede6` & `origin/dev` プッシュ済）**:
  - **四つん這い背骨軸ひねり派生モーション作成（Workflow C Step 1）**: `PZ1_AllFours_001_Grind.anim` の `t=0.500s`（frame 15）で前後・高さを固定し、背骨位置固定で左右対称 `±12.0°` 目標（実測 `[-11.7°..+11.6°]`、3サイクル / 7.97s 閉ループ）ひねる派生クリップを作成。両手を肩の真下寄りへ配置＋自動鎖骨リーチ補助（`AllFoursUpperBodyPostureRig` 修正含む）により、全3体型で **手のひら浮き `Lift=0.0mm`（`HandY=[0.0550..0.0550]m`）** を達成。
  - **根元固定・胸谷間追従プラグ＆前寄せ配置**: 共通ランタイムヘルパー `SupinePlugCleavageTracker` を新設し、プラグ根元を股間に固定したまま先端側が胸の谷間へ水平 Z 投影基準で左右首振り追従（`PlugYawMax = 11.9°–16.9°`）＋動的肋骨回避チルトを行う仕組みを診断・プレビュー録画双方へ統合。相対位置 `-groinZOffset -0.035`（Milltina を `+35mm` 前進）により全3体型でプラグ先端が胸前端より `19〜30mm` 内側へ収まり、`RealGpuPenVertsMax=0 (+4.6〜+5.2mm)`、`PenVerts=0 (+6.4〜+6.8mm)`、`LegClear=+46.3〜+61.7mm`、`HandClear=+50.4〜+51.4mm` を確認・承認済。
  - **監査ツール精度改善**: `SupinePartnerPlacementTool` の Pass 2 物理監査を実時間 `30fps` 連続サブステップ化（従来の 24 サンプル飛びによる偽の慣性加速を解消）し、追従線分基準のプラグ貫通・手浮き監査（`SUPINE_PLUG_BREAST_PEN_AUDIT`）を追加。
  - **Animator 統合（Workflow C Step 2 完了）**: `PZ1_AllFours_002_Twist.anim` を `Paizuri_Vol1_Approved/` へ昇格し、`CharacterMotionController.controller` へ `PostureMode=2, MotionIndex=1` として非破壊統合（既存 Kneel 8 + Seiza 7 + AllFours 2 = 計 **17 ステート**、全3体型 `17/17 PASS`・`MatsWithTex=6/6`・`ErrShaders=0`・`AllFours_002` 全3体型 `Dent=24/24`, `Sternum=+3.2〜+3.8mm`, `Pen=0`）。

## 2. 変更・作成した主なファイルとパス
- **Git 追跡（`dev` 反映済）**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_002_Twist.anim`（＋`.meta`、承認済昇格クリップ）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（17ステート：`PostureMode=0` Kneel 0..7 / `1` Seiza 0..6 / `2` AllFours 0..1）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SupinePlugCleavageTracker.cs`（＋`.meta`、根元固定・胸谷間追従＋動的肋骨回避チルト共通ヘルパー）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`（`supineGroinZOffsetMeters`, `supinePlugFollowCleavage`, `supinePlugMaxYawDeg` ステート設定追加）
  - `unity_project/Assets/GameCharacters/Common/SoftBody/AllFoursUpperBodyPostureRig.cs`（`PlusXL` 膝後退・上体リフト時の左右独立・必要最小限鎖骨床方向逃がし）
  - `unity_project/Assets/Editor/PipelineTools/HumanoidMotionPolishTool.cs`（`-freezeBaseAtTimeSec`, `-spineAxisTwistDeg`, `-handTargetXScale`, `-cleavagePivotRadiusMeters`, `-autoClavicleReachAssist` 等追加）
  - `unity_project/Assets/Editor/PipelineTools/SupinePartnerPlacementTool.cs`（`-supinePlugFollowCleavage`, `-supinePlugMaxYawDeg`, 実時間 30fps サブステップ, `SUPINE_PLUG_BREAST_PEN_AUDIT` 追加）
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`（`-supinePlugFollowCleavage`, `-supinePlugMaxYawDeg` 録画同期対応）
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`（`IsAllFoursTwistFollowState`・`PZ1_AllFours_002_Twist` ステート設定＆3体型統合検証ゲート）
- **ローカル生成物・未追跡保持資産（`git add` 厳禁）**:
  - `assets_ready/`, `work_unity/previews/*.mp4`, `work_unity/previews/*.png`
  - 中間反復・比較モーション: `unity_project/Assets/GameCharacters/Common/Motions/AllFours_Grind_Twist/`（谷間ピボット `v05` ±19.9° 保持）, `AllFours_Grind_Twist_RootFollow/`（元クリップ）, `Kimodo_Grind_v04` 〜 `v09`（および各 `.meta`）
  - 既存未追跡保持資産: `unity_project/Assets/GameCharacters/Common/Motions/VMD_{Girl,Hasami,Hasami_Derived,Hasami_Kneel_Derived,Plug,Socket,Socket_Kneel_Derived,Socket_Kneel_Derived_Mirrored}/`（および `.meta`）, `work_blender/scripts/inspect_superhero_parts.py`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` 同期済）。次回作業開始時は `dev` から新規ブランチを切って着手する。
- **AllFours（`PostureMode=2`）確定仕様**:
  - 仰向けパートナー: `Superhero_Male_HeadlessNoShorts_v02.prefab`（`Scale=1.0`, `LegSpread=54.0°`, `ArmDown=48.0°`）、股間アンカーは `CrotchApexMinZ + 3.0cm`（`GroinTopY=0.1971m`、埋め込み `-4mm`）。
  - 3体型姿勢補正（`AllFoursUpperBodyPostureRig`）: `Cow0` `-15mm`、`Cow100` `0mm`、`PlusXL` `+5mm`＋膝後退 `45mm`（必要時のみ鎖骨自動逃がしで手のひら `0.0mm` 接地維持）。
  - `PZ1_AllFours_001_Grind`（`MotionIndex=0`）: `supineGroinZOffsetMeters = 0.0f`, `supinePlugFollowCleavage = false`（固定縦プラグ）。
  - `PZ1_AllFours_002_Twist`（`MotionIndex=1`）: `supineGroinZOffsetMeters = -0.035f`（Milltina `+35mm` 前寄せで全3体型プラグ先端が胸内収まり）, `supinePlugFollowCleavage = true`, `supinePlugMaxYawDeg = 42.0f`（`SupinePlugCleavageTracker` 水平 Z 投影追従＋動的肋骨回避チルト）。
- **GPZ・非貫通検証の必須ルール**:
  - 胸 vs 仰向け体貫通は必ず実 `_GPZ_Mask` サンプリング（`SUPINE_BREAST_REAL_MASK_AUDIT`）および `-verifyGpuSquish true -Graphics` で確認する。
  - AllFours の姿勢・うつ伏せ・プラグ追従補正はすべてオプトイン／ステートゲート付とし、既存 15 ステート（Kneel 0..7 / Seiza 0..6）は完全不変に保つ。

## 4. 次に実行すべき具体的なタスク
1. `dev` から新規ブランチを作成し、ユーザーの指示に合わせて以下いずれかへ着手する：
   - **Workflow D（World Space UI ＆ ランタイム仰向けパートナー統合）**: ランタイム UI に `PostureMode=2`（`AllFours_001_Grind` / `AllFours_002_Twist`）切替・仰向けパートナー＆縦プラグ切替（`SelfHandBreastStateBehaviour` の `supineGroinZOffsetMeters` / `supinePlugFollowCleavage` と `SupinePlugCleavageTracker` をランタイム接続）・速度調整を組み込み、`MilltinaMotionTest.unity` 等で動作確認。
   - **追加モーション制作（Workflow A / C）**: 新規モーション（Kimodo / VMD / AllFours 派生）の作成・3体型適応・`CharacterMotionController` 追加統合。
   - **Workflow B（`uLipSync`）または VR プレイテスト向けシーン統合**: 音声リップシンク・表情連動の整備。
