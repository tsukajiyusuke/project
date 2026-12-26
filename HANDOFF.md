# HANDOFF（Workflow C/D/E: プレイアブルシーン・OpenXR VR/PC 操作系・UI・髪物理）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の操作性・視認性・演出仕上げ。
- **今回完了したこと（すべて `dev` ブランチ `18176e4` へマージ＆プッシュ済み）**:
  - **OpenXR VR ロコモーション＆操作系完成**: 公式 XRI 3.5.1 `GrabMoveProvider` / `TwoHandedGrabMoveProvider` による左右グリップ 3D XYZ 空間掴み移動、右スティック 2 軸滑らか回転（Yaw/Pitch・ロール `0.000°`）、Quest ホームボタン長押し OpenXR `trackingOriginUpdated` 初期視点リセット、左スティック押し込みメニュー開閉、メニュー閉時の左スティック上下 BPM 速度増減・左 `X/Y` 循環モーション切替（自動遷移無効時）・右 `A/B` 循環シーン切替（暗転フェード付）。メニュー表示中は全移動・トリガー演出・`X/Y`・`A/B` を完全ロックし、メニュー移動はグリップ専用化。
  - **VR 視認性・最前面描画スタック＆日本語コントローラーガイド UI 完成**: VR メニューをカメラ中心球面（`R=1.05m`）正面配置＆移動追従化、コントローラー付属の不要 Callout/10 枚 Canvas ＆ `TunnelingVignette` を非表示化。左右コントローラー上に日本語ガイドカード（`VrControllerGuideUi`：閉時は 1:グリップ / 2:トリガー / 3:左 `X/Y`・右 `A/B`、メニュー表示中は `X/Y`・`A/B` を非表示＆高さ自動詰め）を追加。全レイヤーの `RenderQueue` / `sortingOrder` を統一し、メニュー背景不透過度 `0.995`・全 199 文字＆全 `CanvasGroup` `alpha=1.0` 完全不透過化、完全不透過レーザー（`Blend Off`）・レティクル・3D コントローラー（全 20 レンダラー `Blend Off`）・ガイド・VR 暗転カーテンの前後順を確立。
  - **PC 版操作・Virtual Desktop VR 切替・仰向け初期視点修正**: `Main Camera.stereoTargetEye=Both` を維持して Virtual Desktop / OpenXR 起動時の VR 切替を復旧。PC 版メニューは正面中央 Screen-Space Overlay（WASD/視点回転追従）、メニュー表示中は全キーボード/マウス入力をロック、閉時はマウスホイール BPM（`±5`）・`E/Q` モーション循環・`Shift+E/Q` シーン循環を追加。仰向け初期視点を新規モデル頭部前額位置へ調整（`headDist=8.9cm, skinClear=10.4cm, pcNdc=0.63, vrNdc=0.51`）。
  - **デフォルト髪型前髪の前方膨らみ解消**: `Milltina_Base.prefab` の `Hair_Front_Bangs` を Kiriha 3 髪型と同じ額フィット `HairCollider_Head`＋`hitRadius=0.008m` へ統一（`DEFAULT_BANGS_DIAG ok=True, maxFwdBulge=+0.00mm`）。
- **既存完了ベースライン（`dev` 継承済み）**: Tab 0〜3 設定 UI、全 5 シーン×21 モーション（仰向け M3 外側ホールド 10 指非貫通・膝立ち B パートナー不動遷移・全 21 モーション 0 BPM 肩呼吸含む）、A_Paizuri SE（17 クリップ）、日本語 35 ボイス演出＆10 秒円形カウントダウン HUD。`WirePlayableSceneAndVerifyBatch` 全項目 PASS（`allOk=True, states=21/21, missingScripts=0, errShaders=0`）。

## 2. 変更・作成した主なファイルとパス
- **今回新規作成**:
  - `unity_project/Assets/UI/Scripts/VrLocomotionRigController.cs`（VR 専用移動・回転・速度・X/Y・A/B・最前面レーザー/レティクル・リセンター制御）
  - `unity_project/Assets/UI/Scripts/VrControllerGuideUi.cs`（左右コントローラー日本語ガイド UI）
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool.VrLocomotion.cs`（VR/PC 操作系・最前面マテリアル・ガイド・仰向け視点の自動配線＆定量検証）
  - `unity_project/Assets/UI/Shaders/{WorldSpaceOverlayDefault,VrPointerOverlay,VrPointerBeamOpaque,VrControllerTopmost}.shader`
  - `unity_project/Assets/UI/Materials/{SettingsMenu_VrOverlayDefault,VrMenuPointer_BeamOpaque,VrMenuPointer_Overlay,VrControllerTopmost_*,VrControllerGuide_Overlay,SceneTransitionFader_VrOverlay,NotoSansJP-*_Overlay}.mat`
- **今回主要更新**:
  - `unity_project/Assets/UI/Scripts/{DesktopOrbitCameraRig,PartnerEyeViewpointController,SceneTransitionFader,SettingsMenuGripHandle,SettingsMenuInputAndPlacement,SettingsMenuController,AutoTransitionController,CharacterAppearanceController,AdvancedSettingsController}.cs`
  - `unity_project/Assets/Scripts/Playable/PlayableVoiceAndCountdownController.cs`
  - `unity_project/Assets/Editor/PipelineTools/{SettingsUiSetupTool*.cs,CharacterSoftBodySetupTool.cs}`
  - `unity_project/Assets/GameCharacters/Milltina/Milltina_Base.prefab` / `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab` / `unity_project/Assets/Scenes/MilltinaPlayableScene.unity` / `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **VR 描画順スタック（奥 → 手前・`RenderQueue` と `sortingOrder` を必ず同一単調順で維持）**:
  - 3D 世界（`2000..3000 / so=0`）→ `SettingsMenuUI`（`4000 / so=5000`, 背景 `a=0.995`・全文字＆全 `CanvasGroup` `a=1.0`・無効化は RGB 明度減光のみ）→ レーザービーム（`4005 / so=5500`, `Blend Off`）→ レティクル（`4006 / so=5600`）→ 3D コントローラー全 20 レンダラー（`4010 / so=5800`, `Blend Off`＋ニア深度圧縮）→ ガイドカード（`4012 / so=6000`）→ 暗転カーテン（`4500 / so=32000`）。
- **OpenXR / Virtual Desktop 互換＆操作仕様**:
  - `Main Camera.stereoTargetEye` は常に `StereoTargetEyeMask.Both` を維持（`None` 禁止）。PC 黒画面対策は `TunnelingVignette` 無効化のみで行う。
  - OpenXR Input System バインディングは必ず `{Primary2DAxisClick}` 等の中括弧 usage タグ＋Quest Touch 明示パスを併記する。
  - コントローラー機種別 3D モデル切替は**当面実装しない方針**（現行汎用コントローラーを維持）。
  - 保護対象 Canvas（`VrBlackoutCurtainCanvas`, `ClimaxCountdownHud_VR`, `VrControllerGuideCanvas_Left/Right`）は `DisableUnusedControllerUi()` で絶対に無効化しない。
- **デフォルト前髪・ローカル設定保護**:
  - デフォルト前髪（`Hair_Front_Bangs`）は `HairCollider_Head`＋`hitRadius=0.008m`（`stiffness=1.45, drag=0.44, gravity=0.04`）を維持する。
  - `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` と `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json` はユーザーローカル設定のため変更・ステージ・リバート禁止。Unity バッチ／再生後の未変更ノイズは `.\scripts\clean_unity_noise.ps1` と `git checkout --` で復元してからコミットする。

## 4. 次に実行すべき具体的なタスク
1. ユーザーへ次フェーズの優先タスクを確認する（候補：**連動機器（外部デバイス通信・ディレイ同期）**、**追加衣装／髪型プリセット**、**エフェクト演出**、**PCVR / Meta Quest 3 スタンドアロン実機ビルド＆動作検証**、または UI／モーション微調整）。
2. `dev`（`18176e4` 以降）から新しい機能ブランチを切り、既存の `SettingsUiSetupTool`（partial 構成）およびランタイムコントローラ群を再利用して実装する。
3. 反復調整中は `references/cli_tools.md` §0 の対象別高速診断（`~15–35s`）を使い、完了時の最終回帰ゲートとして `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch -MethodArgs "-diagnoseOnly","true"`（シーン/プレハブ再配線が必要な変更時のみ `-diagnoseOnly` を外す；UI プレハブ変更時は先に `BuildSettingsUiAssetsAndPrefabBatch`）で定量回帰検証（`allOk=True`, `VR_LOCOMOTION_DIAG ok=True`, `DEFAULT_BANGS_DIAG ok=True`）を通し、ノイズ復元後にコミット＆プッシュする。
