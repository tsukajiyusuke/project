# HANDOFF（衣装ロード/膝立ちB/膝上品質修正・2026-12-30 日次レビュー全件解消 `dev` 統合完了）

## 1. 現在の目標と完了したこと
- **現在の目標**: Milltina 3体型（`Cow0` / `Cow100` / `PlusXL`）×全5衣装・全8髪型・全5シーン（21モーション）と外部機器連携（MFP / Intiface Central）を、PlayMode / VR 実機ともにヒッチ・破綻・貫通・制御漏れゼロで安定稼働させること。
- **完了したこと（すべて `dev` ブランチ `c923729` へマージ＆プッシュ済み）**:
  - **膝立ち B（`Scene_Kneel_NSeries`）トップス例外＆暗転モーション切替**（`68d6849`, `875b791`）:
    - Preset 2（ナッツバニー）と Preset 3（MH_Witch）を膝立ち B でもトップス選択可とし、3体型別 BlendShape を適用（ナッツバニー＝乳頭先端から下 3.0cm のめくり `KneelB_Mekuri_*`、MH_Witch＝胸は動かさず衣装のみ胸外側付け根へシフト `KneelB_Shift_*`＋`Nipple_ON=0`）。
    - 膝立ち B の手動／自動モーション切替を `SceneTransitionFader` 暗転カーテン裏で実行し、移行動作の露出を解消。
  - **衣装初回選択ロードヒッチ＆水色未コンパイル表示解消（RTX 50 系 TDR 安全）**（`8db52a4`, `7b44c2c`, `7d24bdb`）:
    - 起動後に `16x16` Depth16・no-MSAA・1ステップ/フレーム分散プリウォーム（`PrewarmAppearanceAssetsProgressiveCoroutine`: MainCam 用 + `LilSSRTBounceCameraRig` 用 + 非アクティブ衣装 SMR + `VRMSpringBone.Setup` + `WarmUpProgressively(1)`）＋BlendShape 索引キャッシュを導入。リリアマーレ含む全衣装で初回切替 `selectMs <= 2.3ms` / `mainCamMs <= 4.4ms` / `cyanPx = 0`・`compiling = False` を達成。
  - **膝上（`Scene_Lap`）品質修正一式**（`8db52a4`, `7d24bdb`, `148f240`）:
    - Lap M1..M7 ⇄ M8（`PZ1_Seiza_008`）遷移時の胸下部潰れ破綻を、異種 `GPZ_HeightMapSquish` 間のシンク補間とクリーン遷移先ルート参照で解消（`worstTransCollapsed=0`, `worstSteadyRootZMm=0.00mm`）。
    - リリアマーレ着用時の膝上 M1..M7 `LiliaMare_Shawl`（ケープ）パートナー貫通を `0.0mm` 化＋`E#3.Jacket_Root` ベッド貫通ガード（ボレロ袖口はユーザー指示により未干渉の元状態へ復元済み）。
    - `PlusXL`（体型3）Lap M3（UI表示の膝上モーション3）の Milltina 手位置を Lap M4 と完全整合。
    - 全3体型で Lap M4（`PZ1_Seiza_004`）の見た目上下可動域の下側 30% をトリミング（`SoftBodyBreastController.SetExternalSelfGrabBottomTrim(0.30f, 0.0012f)`、下死点切返し位置引き上げ／MFP・Intiface 外部機器の `FunscriptPack` レンジは完全無変更）。
  - **2026-12-30 日次コードレビュー指摘 `#1`〜`#8` 全件解消**（`6835df6`, `reviews/daily_review.txt` `STATUS: RESOLVED`）:
    - `#1`: 膝立ち B 滞在中の Tab 3 セーブでロック中の衣装 `tops` を退避済みユーザー設定（`_savedTopsActiveBeforeSceneLock`）で保存。
    - `#2`: `IntifaceButtplugClient` に最優先 `RequestStopAllDevices()`・`StopClient()` 切断前ベストエフォート停止・`wsSendLock` 直列化・リニアデバイス検出後 4.0s 猶予での自動 BLE `StopScanning`（0台時のみ再開）を実装し、`MfpAnimationBridge` の停止・MFP 優先切替・`OnDisable` で確実停止。
    - `#3`: `MfpTCodeUdpReceiver` 既定バインドを `"127.0.0.1"`（ループバック）へ統一し、UDP/WS 両 `OnEnable()` へ `Application.isPlaying` ガードを追加。
    - `#4`〜`#8`: `.gitignore` に `Assets/_Recovery/` 除外追加＋残存削除、4衣装プレビュー撮影・2種診断バッチの `finally` リソース保護、`EncryptedFunscriptPackEditorWindow.cs` を `Assets/Editor/PipelineTools/` へ `git mv`（`.meta` GUID 維持）＋全8髪型×10チップ未装備ホワイトリスト化、プリウォーム中断時の `_prewarmTempBounceRt` 確実解放。

## 2. 変更・作成した主なファイルとパス
- **アピアランス・UI・プリウォーム**:
  - `unity_project/Assets/UI/Scripts/{CharacterAppearanceController,SettingsMenuController,AdvancedSettingsController,MotionTransitionPoseBlender}.cs`
  - `unity_project/Assets/UI/Settings/MilltinaAppearanceShaderVariants.shadervariants`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
- **膝上・SoftBody・GPZ・SpringBone**:
  - `unity_project/Assets/GameCharacters/Common/SoftBody/{SoftBodyBreastController,GPZOpenXRContactBridge,SeizaSupinePartnerController,ForearmLegGrabPartnerController,VrmSpringBoneLateDriver,SelfHandBreastStateBehaviour}.cs`
- **MFP / Intiface 外部機器連携**:
  - `unity_project/Assets/Scripts/MfpBridge/{IntifaceButtplugClient,MfpAnimationBridge,MfpTCodeUdpReceiver,MfpOfsWebSocketServer}.cs`
- **衣装アセット・Blender 加工スクリプト（既存4衣装統合済み）**:
  - `unity_project/Assets/GameCharacters/Milltina/Outfits/{Lunabelle,NutsBunny,MhWitch,LiliaMare}/`, `Milltina_Base.prefab`
  - `work_blender/scripts/bake_kneelb_outfit_shapes.py`
- **エディタ検証ツール・設定・索引**:
  - `unity_project/Assets/Editor/PipelineTools/{SettingsUiSetupTool.PlayableScene,SettingsUiSetupTool.Outfits,SettingsUiSetupTool.NutsBunny,SettingsUiSetupTool.MhWitch,SettingsUiSetupTool.LiliaMare,MfpBridgeVerificationTool,EncryptedFunscriptPackEditorWindow}.cs`
  - `references/cli_tools.md`, `.gitignore`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **プレビュー送信先**: プレビュー画像・動画は **Discord のみ**（`scripts/notify_mobile.py`）へ送信し、チャット本文へ Markdown 画像を埋め込まない。
- **衣装・髪型プリセット仕様**:
  - 衣装枠: `0=デフォルト`, `1=ルナベル`, `2=ナッツバニー`, `3=ウィッチ`, `4=リリアマーレ`（空き `5..7`）。体型順: `0=Cow0`, `1=Cow100`, `2=PlusXL`。
  - 全衣装共通の永続特徴は標準耳（`ear_human/cow/elf`）・角（`horn_small/big`）・牛尻尾（`cowtail`）のみ。衣装固有耳/尻尾は所有衣装のみ許可。
  - 膝立ち B（`Scene_Kneel_NSeries`）では Preset `2`/`3` のみ `tops` 選択可（専用めくり／シフト BlendShape 適用）、他衣装は `tops` 強制 OFF・ロック（Tab 3 セーブ時は退避値を保持）。
  - リリアマーレのボレロ袖口（`E#3_Robe_Frill_Root_L/R` / `LiliaMare_Ribbons`）は破綻防止のため貫通許容・未干渉とする（ケープ `LiliaMare_Shawl` のみ貫通防止ガード適用）。
- **外部機器連携（MFP / Intiface）仕様**:
  - Lap M4（`PZ1_Seiza_004`）の下側 30% トリミングは**見た目専用**（`SoftBodyBreastController` のみ）とし、`PZ1_Seiza_004_FunscriptPack.asset` 等の外部機器レンジはフルレンジ維持で非変更とする。
  - `IntifaceButtplugClient` の BLE スキャンはリニアデバイス検出後 `4.0s` 猶予で自動 `StopScanning`、接続 0 台時のみ `StartScanning` 再開。`MfpTCodeUdpReceiver` の既定バインドは `"127.0.0.1"`（インスペクタ／API で変更可）。
- **RTX 50 系 TDR / プリウォーム＆UI 再ビルド注意**:
  - `GraphicsSettings.m_PreloadedShaders` へ `MilltinaAppearanceShaderVariants` を登録しないこと（Frame 0 同期コンパイルによる WDDM 2 秒 TDR クラッシュを防止するため、必ず `PrewarmAppearanceAssetsProgressiveCoroutine` の 1ステップ/フレーム分散プリウォームのみを使用）。
  - `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` 実行時は `SettingsUiSceneCatalog.asset` が初期化されるため直後に `git checkout -- unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset` で戻すこと。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから次の依頼（PlayMode / VR 実機確認のフィードバック対応、新規衣装 Preset 5+ 追加、または新モーション・機能開発）を受け取り、`dev` から新規作業ブランチを切って着手する。
2. 変更時の最短回帰確認コマンド（Unity Editor 終了状態で実行、実行後 `.\scripts\clean_unity_noise.ps1` ＋未変更 `.mat` ノイズ復元）：
   - **MFP / Intiface 制御**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.MfpBridgeVerificationTool.RunLoopbackVerificationBatch -Pattern "INTIFACE_,MFP_,RESULT_JSON:"`
   - **衣装プリウォーム＆Lap M8**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.DiagnoseOutfitLoadAndLapM8Batch -Pattern "OUTFIT_,LAP_M8_,RESULT_JSON:"`
   - **膝立ち B 暗転・セーブ・RT解放**: `.\scripts\unity_batch.ps1 -Method VRGame.Editor.PipelineTools.SettingsUiSetupTool.DiagnoseKneelBMotionBlackoutBatch -Pattern "KNEEL_B_,REVIEW_FIX_DIAG,RESULT_JSON:"`
   - **リリアマーレ＆Lap M4 可動域**: `SettingsUiSetupTool.DiagnoseLiliaMareAndPlusXlM5Batch` / `DiagnoseLapM4RangeBatch`
