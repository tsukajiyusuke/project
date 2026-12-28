# HANDOFF（プレイアブルシーン現状：Intiface 直結連動・MFP 最適化・UI/セーブ刷新・ゲーム終了ボタン）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）の外部機器連動（MFP / Intiface Central）、キャラクター造形・モーション品質、および設定 UI の仕上げ。
- **完了したこと（すべて `dev` ブランチ `4e3c184` へマージ＆プッシュ済み）**:
  - **Milltina 造形・髪・膝上モーション調整（`dev` 反映済み）**:
    - 首の長さを約 1 割短縮、デフォルトサイド髪先端の胸貫通を解消。
    - 膝上（`Scene_Lap`）の足首捻れを親指側が下になる横倒しへ修正、体型 3（`PlusXL`）膝上 M5（`mIdx == 4`）の手位置を下スライド＆横挟み込み＋脇閉じ調整。
  - **Intiface Central 直結 L0 同期（外部 DLL なし・MFP 優先二重送信防止ガード付き）**:
    - `ClientWebSocket` ベースの Buttplug v3 常駐クライアント（`ws://127.0.0.1:12345`）を実装。MFP（OFS WebSocket 接続中または UDP TCode 受信中）時は自動バイパスし、MFP 未接続時のみ単軸 `Index: 0`（L0 のみ）で The Handy (FW4+) 向けキーフレーム駆動 1-cmd/折り返し `LinearCmd` を送出（小刻みステップ・上端滞留解消、狭幅/非対称 L0 コンディショニング、周回ラップ補間修正）。
    - ローカルモック WebSocket サーバー検証を `MfpBridgeVerificationTool` に統合し全項目 PASS。
  - **MFP Funscript パック調整**:
    - 膝立ち M3〜M6（`PZ1_Kneel_003..006`）の `R2` を `15%` 固定へ更新。
    - 膝立ち B（`PZ1_Kneel_007/008`）の Funscript 参照信号を実 3D プラグ軌道（`plugAlong`, `InvertSignal=true`）へ再ビルドし、MFP / Intiface 双方の位相一致を確認。
  - **設定メニュー UI・セーブ仕様刷新・ゲーム終了ボタン追加**:
    - Tab 3（詳細設定）に **ボイスの間隔（`10 〜 120 秒` ランダム範囲）** を `視線追従` と同じ 2 行目右側に横並び追加し、`PlayableVoiceAndCountdownController` へリアルタイム連動。
    - Tab 1（自動遷移）のレンジ上限拡張：**最高速度への到達時間 `5 〜 500 秒`**、**移行までの時間 `10 〜 500 秒`**。
    - 上記 3 レンジスライダー（`ボイスの間隔` / `最高速度への到達時間` / `移行までの時間`）のマウスホイール操作を無効化（詳細設定タブ上では親 `ScrollRect` へイベント透過）。
    - **セーブ分離**: 5 スロット保存対象（詳細設定分）を **視線追従・ボイスの間隔・明るさ のみ** に限定し、**ボリューム（メイン/ボイス/SE）と品質** は変更時自動保存・起動時自動復元のグローバル設定（`GlobalSettingsRecord`）へ分離（スロット読込で上書き不可）。
    - メニュー UI 右上外側に独立カード型の **「ゲーム終了」ボタン**（プロシージャル SDF 電源アイコン `UI_PowerIcon.png` 付き）と確認モーダル（`ゲームを終了しますか？`）を追加（VR / PC 両対応）。

## 2. 変更・作成した主なファイルとパス
- **外部機器連動（MFP / Intiface Central）**:
  - `unity_project/Assets/Scripts/MfpBridge/IntifaceButtplugClient.cs`（新規・外部 DLL なし Buttplug v3 クライアント）
  - `unity_project/Assets/Scripts/MfpBridge/{MfpAnimationBridge,MfpOfsWebSocketServer}.cs`
  - `unity_project/Assets/Data/MfpFunscripts/PZ1_Kneel_00{3,4,5_Alt03,6_Hasami_ArmSqueeze,7_Socket_RightBreastGrab,8_Socket_LeftBreastGrab}_FunscriptPack.asset`
- **設定 UI・ボイス間隔・セーブ/グローバル設定・終了ボタン**:
  - `unity_project/Assets/UI/Scripts/{SettingsMenuController,AdvancedSettingsController,AutoTransitionController,DualRangeSliderControl}.cs`
  - `unity_project/Assets/Scripts/Playable/PlayableVoiceAndCountdownController.cs`
  - `unity_project/Assets/UI/Prefabs/SettingsMenuUI.prefab`
  - `unity_project/Assets/UI/Sprites/UI_PowerIcon.png`（＋`.meta`、Git LFS）
  - `unity_project/Assets/UI/Fonts/NotoSansJP-{Medium,Bold} SDF.asset`（`ゲーム終了間隔` グリフ収録）
- **エディタ検証・構築ツール & 索引**:
  - `unity_project/Assets/Editor/PipelineTools/SettingsUiSetupTool{,.AutoTransitionTab,.AdvancedSettingsTab}.cs`
  - `unity_project/Assets/Editor/PipelineTools/{MfpBridgeVerificationTool,MfpFunscriptAuthoringTool}.cs`
  - `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **Intiface 直結仕様**:
  - 外部 DLL 禁止・生 `.funscript` 配置禁止（`EncryptedFunscriptPack` インメモリ復号のみ）。
  - MFP（`MfpOfsWebSocketServer.IsClientConnected` または `MfpTCodeUdpReceiver.IsReceivingActive`）稼働中は Intiface 直結 `LinearCmd` 送出を自動バイパス（二重送信防止）。
  - Intiface へ送るコマンドは **単軸 `Index: 0`（L0 のみ）** のキーフレーム駆動 `LinearCmd` とし、折り返し点基準で送出する。
- **詳細設定セーブ／グローバル設定分離仕様**:
  - 5 スロット保存ファイル（`Application.persistentDataPath/milltina_settings_saves_v1.json`）内の `slots[]` に保存する詳細設定項目は **視線追従・ボイスの間隔・明るさ のみ**（タブ 0〜2 の状態は従来通り保存）。
  - **ボリューム（メイン/ボイス/SE）と品質** は同 JSON 内の `globalSettings` へ自動永続化され、起動時に自動復元される。スロット読込で上書きしてはならない。EditMode 検証時は `_customSaveFilePath` 未設定の状態で実ユーザの保存ファイルを読み書きしないガードを維持すること。
- **レンジスライダーのホイール操作**:
  - `ボイスの間隔`・`最高速度への到達時間`・`移行までの時間` は `allowMouseWheelScroll = false`（`scrollStep = 0f`）固定。`DualRangeSliderControl.OnScroll` は無効時に親 `ScrollRect` へイベント透過する。
- **UI プレハブ単体再ビルド時のカタログ保護（重要）**:
  - `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` は `unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset` の `animatorStateName` / `clipDurationSec` を空で上書きするため、プレハブ単体再ビルドのみ行った場合は `git checkout -- unity_project/Assets/UI/Config/SettingsUiSceneCatalog.asset` で必ずカタログを戻すこと（全 21 モーションの MFP/位相参照が依存）。
- **既存不変条件**:
  - 体型順は `0=Cow0 (体型1)` / `1=Cow100 (体型2)` / `2=PlusXL (体型3)`。
  - ボイス 35 本（通常 24 / N 系 11）、Cum SE 3 本（`Finish`/`Outburst` は `1.0s` 遅延）、VR `RenderQueue` 単調順（3D `2000..3000` → UI `4000` → レーザー `4005/4006` → コントローラー `4010/4012` → `ClimaxCountdownHud_VR` `4100/4101` → 暗転 `4500`）。

## 4. 次に実行すべき具体的なタスク
1. ユーザーから次フェーズの指示（新機能・新衣装・VR 実機フィードバック対応・ビルド/リリース準備など）を受け取り、必要に応じて `dev` から新規作業ブランチを切って作業を開始する。
2. 今後の変更に応じた標準回帰検証コマンド（Unity Editor を閉じた状態で実行し、完了後にノイズ除去→コミット＆プッシュ）:
   - **UI プレハブ検証**: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch" -Pattern "SETTINGS_UI_DIAG,SETTINGS_UI_AUTOTAB_CHECK,SETTINGS_UI_ADVTAB_CHECK,RESULT_JSON"`（実行後 `SettingsUiSceneCatalog.asset` を戻す）
   - **MFP / Intiface 検証**: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.MfpBridgeVerificationTool.RunLoopbackVerificationBatch" -Pattern "MFP_VERIFY,INTIFACE_VERIFY,RESULT_JSON"`
   - **プレイアブルシーン診断（C#/シェーダー変更時は `-diagnoseOnly true` 必須）**: `.\scripts\unity_batch.ps1 -Method "VRGame.Editor.PipelineTools.SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch" -MethodArgs "-diagnoseOnly","true" -Pattern "SETTINGS_UI_AUTOTAB_RUNTIME_CHECK,SETTINGS_UI_ADVTAB_RUNTIME_CHECK,VOICE_SEQ_VERIFY_SUMMARY,RESULT_JSON"`
