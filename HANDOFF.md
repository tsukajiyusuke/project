# HANDOFF（プレイアブルシーン仕上げ：モデル／マップ／音声・SE／仰向け髪／VRカウントダウン）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の全 5 シーン×21 モーション・モデル・マップ・音声演出・UI の仕上げ。
- **完了したこと（すべて `dev` ブランチ `0e77927` へマージ＆プッシュ済み）**:
  - **男性パートナー肌シームレス化（`e95ed97`）**: `Superhero_Male_HeadlessNoShorts_v02` のスパッツ除去跡の色差・境目段差を解消する v02 Albedo/Normal/Roughness を生成・適用（Discord プレビュー承認済）。
  - **Milltina 顔ベース BlendShape 恒久反映（`e58649a`）**: ユーザー調整の顔 BlendShape 11 種を `Milltina_Base.prefab` と `CharacterSoftBodySetupTool.cs`（`ApplyMilltinaBaseFaceBlendShapesBatch`）へ反映（`max_expr_drift=0.0000`, `21/21` PASS）。
  - **ModernBedroom 右壁・正面壁・3D ドア増設（`f1b0374`）**: 左壁と同一白漆喰テクスチャの右壁・勾配正面壁・巾木・正面壁右寄り 3D ドアを `modern_bedroom_baking_v02.fbx` へ追加し、ドア枠の Z-fighting・角シェーディング段差・ミップマップ滲みを解消（承認済）。
  - **日本語ボイス 35 本差し替え＆ uLipSync 再ベイク（`6d03591`）**: `assets_raw/audio_jp/` の全 35 本（通常 24 本＋N 系 11 本：`changed_2`/`n_finish_3` 廃止、`changed_3`/`normal_8` 追加）を差し替えて uLipSync（`35/35` PASS）および `Milltina_VoiceExpressionLibrary.asset`（7 テスト全 PASS）を再構築。
  - **Cum SE 3 種ランダム再生＆ Finish/Outburst 1.0 秒遅延化（`6d03591`, `0e77927`）**: `assets_raw/audio_se/cum_1..3.wav`（16-bit PCM 48kHz 変換済）へ差し替え、連続重複なしランダム再生を接続。さらに通常系・N 系共通で `Finish`/`N_Finish`・`Outburst`/`N_Outburst` を Cum SE 開始から `1.0s` 遅らせて再生するよう実装・検証済。
  - **仰向けデフォルト髪型の貫通修正（`0e77927`）**: `SupineSpringBoneFloorGuard.cs` にて仰向け時のデフォルト髪型のみ、前髪（`Front hair.001..003`）の額剛性維持（`+64mm` 改善）、サイド髪（`Front hair3_L/R`）の一時スプリング分離＋ベッド上面接地（`Y=+0.036`）、ツインテ＆リボン根元の `Head` ローカル `+52mm` リフト＋ベッド上面接地（`minY=-0.067`, 毛先 `Y=+0.048`）を実装（Kiriha 1〜3 および非仰向けシーンは完全不変）。
  - **VR 版カウントダウンタイマー最前面化（`0e77927`）**: `ClimaxCountdownHud.cs` の VR `WorldSpace` Canvas へ `ZTest Always` オーバーレイマテリアル（`renderQueue=4100/4101`）をシリアライズ接続・適用し、常に 3D モデルおよび設定メニュー（`4000`）より手前に描画されるよう修正。
- **検証状態**: `WirePlayableSceneAndVerifyBatch -diagnoseOnly true` 全項目 PASS（`statesPassed=21/21`, `faceModesPassed=5`, `missingScripts=0`, `errShaders=0`, `VOICE_SEQ_VERIFY_SUMMARY ok=True`, `cum=3`, `delay1s=True`, `vrHudOverlay=True`）。

## 2. 変更・作成した主なファイルとパス
- **音声・SE・VR カウントダウン HUD**:
  - `unity_project/Assets/Audio/SE/Cum/cum_{1,2,3}.wav`（新規・Git LFS）
  - `unity_project/Assets/GameCharacters/Common/Lipsync/{Voices/,Voices_N/,Milltina_VoiceExpressionLibrary.asset}`（35 本再ベイク＆ライブラリ更新）
  - `unity_project/Assets/Scripts/Playable/PlayableVoiceAndCountdownController.cs`（Cum 3 音対応・`postCumVoiceDelaySec=1.0f` 遅延スケジュール）
  - `unity_project/Assets/UI/Scripts/ClimaxCountdownHud.cs`（VR `ZTest Always` 最前面オーバーレイ対応・`HasVrOverlayAlwaysOnTop`）
  - `unity_project/Assets/Editor/PipelineTools/{SettingsUiSetupTool.PaizuriAudio.cs,LipsyncPipelineTool.cs}`
- **仰向けデフォルト髪型貫通修正**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{SupineSpringBoneFloorGuard.cs,VrmSpringBoneLateDriver.cs}`
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.PlayableScene.cs`（`DiagnoseSupineBedAndHairBatch` 拡張）
- **モデル・顔ベース・ModernBedroom マップ・シーン・索引**:
  - `unity_project/Assets/GameCharacters/PartnerMale/SuperheroMale/`（v02 シームレステクスチャ＆プレハブ）
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/Editor/PipelineTools/CharacterSoftBodySetupTool.cs`
  - `unity_project/Assets/GameMaps/ModernBedroom/`（`modern_bedroom_baking_v02.fbx`, `ModernBedroom_AddedWalls_v02.png`）
  - `unity_project/Assets/Scenes/MilltinaPlayableScene.unity`
  - `references/cli_tools.md`（行番号索引同期済）

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **ボイス＆ Cum SE の現行構成**:
  - ボイス総数は **35 本（通常 24 / N 系 11）**、`Cum SE` は `Assets/Audio/SE/Cum/cum_{1,2,3}.wav` の **3 本**（連続重複なしランダム再生）。
  - 単押し（`Finish`/`N_Finish`）・ダブルプレス（`Outburst`/`N_Outburst`）ともに Cum SE 開始から **`1.0s` 遅延**して再生する（`PlayableVoiceAndCountdownController.postCumVoiceDelaySec`）。
  - 絶頂後 8 秒間 `0 BPM` 待機（`WaitingForContinue`）中のシングル再トリガー時は保存 BPM を保持して即座に元速度へ復帰する。
- **VR 描画順スタック（奥 → 手前・`RenderQueue` 単調順を厳守）**:
  - 3D 世界（`2000..3000`）→ `SettingsMenuUI`（`4000`）→ レーザー（`4005`）→ レティクル（`4006`）→ 3D コントローラー（`4010`）→ ガイドカード（`4012`）→ **`ClimaxCountdownHud_VR`（`4100` 図形 / `4101` 数字）** → 暗転カーテン（`4500`）。
  - 共有 `.mat` への実行時 `renderQueue` 直接代入は禁止（`HideFlags.DontSave` ランタイムクローン＋`OnDestroy` 破棄を使用）。シリアライズ参照（`SettingsMenu_VrOverlayDefault.mat` / `NotoSansJP-Bold_SDF_VrOverlay.mat`）を残してビルド時シェーダーストリップを防止する。
- **仰向け髪物理・膝上 GPU 潰れの厳守不変条件**:
  - `SupineSpringBoneFloorGuard.Attach()` は直前に `VrmSpringBoneLateDriver.RestorePostureHairOverrides()` を呼び、デフォルト髪型のみ前髪・サイド分離とツインテ根元 `Head` ローカル固定オフセットを適用し、`Detach()`＋`RefreshSpringChains()` で完全復元する（Kiriha 1〜3 と非仰向けシーンは完全不変）。
  - 膝上（`Scene_Lap`）の空間胸潰れは GPU `GPZ_HeightMapSquish` のみで解決し、`SoftBodyBreastController.cs` の CPU 可動域は変更しない。`SetLapScopedClippingGuards` は `(体型, モーション)` で厳密限定する。
  - `Main Camera.stereoTargetEye` は常に `StereoTargetEyeMask.Both` を維持する。

## 4. 次に実行すべき具体的なタスク
1. ユーザーへ次フェーズの優先タスクを確認する（候補：**今回の実機 VR / PC 確認後の微調整**、**連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装／髪型プリセット**、**エフェクト演出**、**PCVR / Meta Quest 3 ビルド＆実機検証**）。
2. `dev`（`0e77927` 以降）から新しい機能ブランチを切り、既存の `PipelineTools/`（`SettingsUiSetupTool*.cs` / `SupinePartnerPlacementTool*.cs` 等）を再利用して実装する。
3. 反復調整中は `references/cli_tools.md` §0 の対象別高速診断（`~15–35s`）を使い、完了時の最終回帰ゲートとして `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"` で全項目 PASS を確認後、`.\scripts\clean_unity_noise.ps1` を実行してコミット＆プッシュする。
