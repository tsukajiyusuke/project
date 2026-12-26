# HANDOFF（プレイアブルシーン・膝上 GPU 潰れ＆限定貫通ガード・日次レビュー対応・省トークン基盤）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の全 5 シーン×21 モーション・操作系・演出・品質の仕上げ。
- **今回完了したこと（すべて `dev` ブランチ `e1f9c1c` へマージ＆プッシュ済み）**:
  - **膝上（`Scene_Lap`）空間胸潰れ解消（GPU 専用・CPU 可動域不変）**: 仰向けパートナー実メッシュの事前乗算 2D XZ 高さマップ `PartnerHeightMapAsset`（`LapHeightMap_Seiza_v0..v2`, 24F アトラス `LapHeightMap_M8_Unified`）とシェーダー `GPZ_HeightMapSquish` を実装し、`SoftBodyBreastController.cs` の CPU 可動域を一切変えずに空間上の胸潰れを 0 件化（`airSquishCases=0`）。
  - **膝上（`Scene_Lap`）限定貫通ガード＆位相整合（カクつきゼロ・他モーション非干渉）**: `SetLapScopedClippingGuards` で `(体型, モーション)` を厳密限定し、`PlusXL M3/M5` の手貫通（`0.0mm`）、`Cow100/Cow0 M7` の肘貫通解消＋胸・腕同相化（`corrY=+0.99`, `armPartPen=0.0mm`）、`PlusXL M7` の正面垂直＋約 10° 外開き＆胸側面押し当て（`frontDeg=9.7..11.5°`, `corrY=+0.99`）をステートレス定数で実装・承認完了（`1ded121` → `dev` マージ `a303c79`）。
  - **日次レビュー（`2026-12-26`）全 5 件修正＆ `STATUS: RESOLVED` クローズ（`acf8c21`）**:
    - `#1/#5`: 絶頂後 8 秒間 `0 BPM` 待機（`WaitingForContinue`）中の再トリガー時に `_savedPreSequenceBpm` を保持＆シングル押下時は即座に元 BPM 復帰するよう修正、XML コメントを現行仕様へ同期。
    - `#2`: 非 Supine → Supine 遷移時の `SupineSpringBoneFloorGuard.Attach()` スナップショット直前に `VrmSpringBoneLateDriver.RestorePostureHairOverrides()` を呼び出し原値汚染を防止＋`SubsystemRegistration` 静的リセット追加。
    - `#3`: `VrControllerTopmost.shader` `frag()` 先頭に `UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);` 追加（SPI VR 右目スペキュラ修正）。
    - `#4`: VR オーバーレイ UI / ポインター / ガイド / 暗転フェーダー 4 ファイル 7 箇所の共有 `.mat` 直接 `renderQueue` 代入を、`renderQueue` 不一致時のみ `HideFlags.DontSave` クローンへフォールバックする非破壊構成へ統一。
  - **省トークン＆下位モデル向け最適化（`ceeeeaf`, `e1f9c1c`）**: `references/cli_tools.md` を `92.3 KB → 37.1 KB`（約 60% 削減）へ圧縮＆冒頭に §0「対象別・最短検証ルーティング表」を追加、`AGENTS.md` / 3 `SKILL.md` を現行仕様へ同期、`scripts/clean_unity_noise.ps1` に TMP フォント 2 件＆`lilSSRT` 5 面 `.renderTexture` の自動掃除とローカル保護 2 ファイル除外ガードを追加。
- **検証状態**: `WirePlayableSceneAndVerifyBatch -diagnoseOnly true` 全項目 PASS（`allOk=True`, `statesPassed=21/21`, `missingScripts=0`, `errShaders=0`, `VOICE_SEQ_VERIFY_SUMMARY ok=True`, `VR_LOCOMOTION_DIAG ok=True`, `DEFAULT_BANGS_DIAG ok=True`）、`DiagnoseLapBreastSquishBatch`（`airSquishCases=0`, 全対象 5 ケース貫通 `0.0mm`）・`VerifyForearmLegGrabRuntimeBatch`（`3/3` PASS）。

## 2. 変更・作成した主なファイルとパス
- **膝上 GPU 2D 高さマップ＆限定貫通ガード**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/PartnerHeightMapAsset.cs`（新規）
  - `unity_project/Assets/GameCharacters/Milltina/Data/LapHeightMap_{Seiza_v0,Seiza_v1,Seiza_v2,M8_Unified}.asset`（新規・`Milltina_Base.prefab` へ配線済み）
  - `unity_project/Assets/Shaders/GPZ_lilSSRT/Shaders/custom.hlsl` / `unity_project/Assets/suecideShop/GPZ/Core/Shader/Shaders/{custom,custom_insert}.hlsl`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{GPZOpenXRContactBridge,SeizaSupinePartnerController,ForearmLegGrabPartnerController,SelfHandBreastRigController}.cs`
  - `unity_project/Assets/Editor/PipelineTools/{SettingsUiSetupTool.PlayableScene,SupinePartnerPlacementTool.SeizaBake,SupinePartnerPlacementTool.ForearmLegGrabRuntime}.cs`
- **日次レビュー（`2026-12-26`）修正**:
  - `unity_project/Assets/Scripts/Playable/PlayableVoiceAndCountdownController.cs`
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{VrmSpringBoneLateDriver,SupineSpringBoneFloorGuard}.cs`
  - `unity_project/Assets/UI/Shaders/VrControllerTopmost.shader`
  - `unity_project/Assets/UI/Scripts/{SettingsMenuInputAndPlacement,VrControllerGuideUi,VrLocomotionRigController,SceneTransitionFader}.cs`
  - `reviews/{daily_review,review_response}.txt`（Git 除外ローカル記録、`STATUS: RESOLVED`）
- **ドキュメント・スキル・ノイズ掃除スクリプト**:
  - `AGENTS.md`, `references/cli_tools.md`, `.agents/skills/{character-setup-ui,vmd-motion-gpz,unity-preview-batch}/SKILL.md`, `scripts/clean_unity_noise.ps1`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **膝上（Lap）修正の厳守不変条件**:
  - `SoftBodyBreastController.cs` の CPU サポート面・可動域は一切変更しない（空間胸潰れは GPU `GPZ_HeightMapSquish` のみで解決）。
  - `SetLapScopedClippingGuards` は `PlusXL M3/M5`・`Cow100/Cow0 M7`・`PlusXL M7` のみに厳密限定し、他モーション（M1, M2, M4, M6, M8 等）へ影響を出さない。`M7` の腕対胸逆位相は `cosMinBend = cos 33° (0.8386706f)`＋定数 `_chest.up` 鎖骨オフセットで解消済み。
- **VR 描画順スタック（奥 → 手前・`RenderQueue` / `sortingOrder` 同一単調順を維持）**:
  - 3D 世界（`2000..3000 / so=0`）→ `SettingsMenuUI`（`4000 / so=5000`, `bgA=0.995`・全文字＆全 `CanvasGroup` `a=1.0`）→ レーザー（`4005 / so=5500`, `Blend Off`）→ レティクル（`4006 / so=5600`）→ 3D コントローラー 20 レンダラー（`4010 / so=5800`, `Blend Off`＋SPI ステレオ目設定）→ ガイドカード（`4012 / so=6000`）→ 暗転カーテン（`4500 / so=32000`）。
  - 共有 `.mat` への実行時 `renderQueue` 直接代入は禁止（`mat.renderQueue != targetQueue` の場合のみ `HideFlags.DontSave` クローン生成＆`OnDestroy` 破棄）。
- **OpenXR / ボイス演出 / 髪物理の固有仕様**:
  - `Main Camera.stereoTargetEye` は常に `StereoTargetEyeMask.Both` を維持（PC 黒画面対策は `TunnelingVignette` 無効化のみ）。保護対象 Canvas（`VrBlackoutCurtainCanvas`, `ClimaxCountdownHud_VR`, `VrControllerGuideCanvas_Left/Right`）は非表示化禁止。
  - 絶頂後 8 秒間 0 BPM 待機（`WaitingForContinue`）中にシングル押下（10 秒カウントダウン）を再トリガーした場合は保存 BPM を保持して即座に元速度へ復帰する（ダブル押下は保存 BPM 保持のみ）。
  - 仰向け遷移時は `SupineSpringBoneFloorGuard.Attach()` スナップショット直前に `VrmSpringBoneLateDriver.RestorePostureHairOverrides()` を必ず実行し、仰向け 3.5/10 ドレープと離脱後復元を両立する。デフォルト前髪（`Hair_Front_Bangs`）は `HairCollider_Head`＋`hitRadius=0.008m` を維持。

## 4. 次に実行すべき具体的なタスク
1. ユーザーへ次フェーズの優先タスクを確認する（候補：**連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装／髪型プリセット**、**エフェクト演出**、**PCVR / Meta Quest 3 スタンドアロン実機ビルド＆動作検証**、または特定モーション／UI の追加調整）。
2. `dev`（`e1f9c1c` 以降）から新しい機能ブランチを切り、既存の `PipelineTools/`（`SettingsUiSetupTool*.cs` 8 分割・`SupinePartnerPlacementTool*.cs` 12 分割）およびランタイムコントローラを再利用して実装する。
3. 反復調整中は `references/cli_tools.md` §0 の対象別高速診断（`~15–35s`）のみを使い、完了時の最終回帰ゲートとして `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"`（シーン/プレハブ再配線が必要な時のみ `-diagnoseOnly` を外す）で全項目 PASS を確認後、`.\scripts\clean_unity_noise.ps1` を実行してコミット＆プッシュする。
