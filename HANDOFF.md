# HANDOFF

## 1. 現在の目標と完了したこと
- **目標**: `assets_raw/motions_vmd/girl.vmd` のゲーム用 Humanoid ループモーション化・3体型胸接触／GPZ 谷間ソケット適合・Unity `CharacterMotionController.controller` への正式統合（Workflow C）。
- **完了済み（`dev` ブランチへマージ＆プッシュ完了）**:
  - **区間⑤（`f1840–1880`, `1.333s @ 30fps`）Workflow C Step 1 (`v10`) & Step 2 完了**: 固定正座下半身＋腕組み下支え＆非貫通谷間密着モーションを `PZ1_Seiza_006_Girl05_ArmHug.anim`（`PostureMode=1, MotionIndex=5`）として `Paizuri_Vol1_Approved/` および `CharacterMotionController.controller`（全11ステート：膝立ち5＋正座6）へ正式統合し、全3体型診断（`states_passed=11/11`, `verified_variants=3`, `Dent=120/120`）および統合後3体型プレビュー2本（正面クローズアップ・斜め横 3/4 全身）の検証＆配信を完了（`2757912`, `5cab23e`）。
  - **`PZ1_Seiza_006_Girl05_ArmHug` PlusXL 専用手首側グリップ＆胸下げ・先端露出統一（正式採用・`751145f`）**: PlusXL のみ両肘幅を広げ（`±14.7cm`）両手把持を肘から前腕遠位〜手首側（`oppGripT=0.63`）へ移して胸の収まり余裕を確保し、胸位置を約 `-3.2cm` 低下（`xlCradleLift=+1.0mm, xlCradlePitch=+5.0°`, `Strain=1.21x`, `CrossVerts=0`）＋ `ForearmCradleHug` Normal ソケット高さ補正（`+4.2cm`, `PlugBaseY=0.341m`, プラグ長 `13.5cm` 統一）により、他2体型と同等の先端露出（`TipRelTop=+0.6cm`, `TipVsTopY=-2.4..-1.9..+0.8cm`）を実現（`Cow0`/`Cow100` および既存10ステートはビット同一）。
  - **下位モデル対応のルール・スキル・リファレンス刷新完了**: 3体型調整の試行錯誤を最短（2〜3回以内）に抑えるため、`-diagnoseOnly true` 高速診断・2D スライス谷間診断（`CLEAV_2D_DIAG`）・直交ノブ判断表・巨大 C# ツールの行番号エントリポイント索引・ポータブル Git `helper-selector` 回避手順を `AGENTS.md` / `.agents/skills/` / `references/` に反映済（`7cf7362`）。

## 2. 変更・作成した主なファイルとパス
- **正式統合アセット**:
  - `unity_project/Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_006_Girl05_ArmHug.anim`（`2.6 MB`, `PostureMode=1, MotionIndex=5`）
  - `unity_project/Assets/GameCharacters/Common/Motions/CharacterMotionController.controller`（全11ステート）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab`
- **ランタイム制御（SoftBody / HandIK / GPZ）**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs`
- **再利用 Editor ツール**:
  - `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`
  - `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs`
  - `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs`
- **更新ルール・スキル・リファレンス**:
  - `AGENTS.md`
  - `.agents/skills/vmd-motion-gpz/SKILL.md`
  - `.agents/skills/unity-preview-batch/SKILL.md`
  - `references/README.md`, `references/cli_tools.md`, `references/breast_interaction_gpz_pipeline.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **現在のブランチ**: `dev`（`origin/dev` と同期済）。新規派生作業に入る際は `dev` から作業ブランチを切るかユーザー指示に従う。
- **ローカル未追跡 121.3 MB 生クリップの除外維持**: `unity_project/Assets/GameCharacters/Common/Motions/VMD_Girl/VMD_Girl_001.anim`（および `VMD_Girl.meta`）は `girl.vmd` 別区間切り出し用にローカル保持しているが、100 MB 超のため絶対に `git add` しない。
- **既存11ステート非破壊**: `Paizuri_Vol1_Approved/` の既存膝立ち5本（`MotionIndex=0..4`）・正座6本（`MotionIndex=0..5`）の挙動とパラメータは変更せず維持する。
- **`PZ1_Seiza_006_Girl05_ArmHug` 確定仕様**: `PostureMode=1, MotionIndex=5`（正座専用；対応する膝立ち `MotionIndex=5` は現時点で未作成）、`overrideContactMode=true`, `stateContactMode=ForearmCradleHug`, `liftFollowGain=1.15`, `underLiftHeightMeters=0.012`, `squeezeStrength=0.92`, `cleavageSocketMode=Normal`（全3体型プラグ長 `13.5cm` 統一；`PlusXL` のみ手首側グリップ `oppGripT=0.63`・`xlCradleLift=+1.0mm`・`xlCradlePitch=+5.0°`・Normal ソケット `+4.2cm` 補正で `PlugBaseY=0.341m` / `TipRelTop=+0.6cm` を適用。現在の腕高さで胸をこれ以上下げると右前腕下はみ出し `belowRF` が急増するため、現状値が貫通回避の下限）。

## 4. 次に実行すべき具体的なタスク
- ユーザーから次の対象作業の指示を受ける（例：`girl.vmd` の別区間の抽出・膝立ち版 `MotionIndex=5` の派生、新規 VMD／Workflow A モーション追加、または Workflow D の World Space UI での全11ステート＆`MotionSpeed` 切替接続）。
- 着手時は `references/cli_tools.md`（1行 CLI ＆ C# 行番号マップ）と該当 `.agents/skills/<skill>/SKILL.md` のみを読み込み、Mode 1（1ステップ実行→検証配信→停止）に従って進める。
