# HANDOFF（MultiFunPlayer 双方向連携基盤＋プレイアブルシーン現状）

## 1. 現在の目標と完了したこと
- **現在の目標**: OpenXR VR（PCVR / Meta Quest 3）＋ PC ハイブリッドプレイアブルシーン（`MilltinaPlayableScene.unity`）へ、外部アプリ **MultiFunPlayer (MFP)** の双方向連携（インメモリ波形配信＋制限済み TCode 受信・フォールバック）と本番 Funscript 波形を段階的に統合する。
- **完了したこと（すべて `dev` ブランチ `da77878` へマージ＆プッシュ済み）**:
  - **MultiFunPlayer 双方向連携基盤を外部 DLL ゼロで新規実装・検証完了（`da77878`）**:
    - `EncryptedFunscriptPack`＋エディタ拡張: 最大 6 軸（`L0..R2`）を `GZip + AES-256-CBC`（軸ごとランダム 16B IV）で `byte[]` 隠蔽し、実行時は完全インメモリ復号（ディスク書き出し禁止）。プロジェクト外フォルダからの一括暗号化インポートおよび周期 2 秒サイン波 6 軸ダミー生成（`Dummy_Sine2s_Pack.asset`）を実装。
    - `MfpOfsWebSocketServer`: `TcpListener` 自前実装の RFC 6455 サーバー（既定 `ws://127.0.0.1:8080/ofs`、7/16/64-bit の 64KB 超フレーム送受信、マスク解除、`Ping`/`Pong`/`Close`、サブプロトコルはクライアント要求時のみ応答）。MFP `OfsMediaSource.cs` 完全準拠で `media_change` / `duration_change` / `funscript_change`（`data.funscript` はネスト JSON オブジェクト）/ `funscript_remove` / `play_change` / `playbackspeed_change` / `time_change` / `project_change` を配信、`ForceSync()` および `OnDisable`/`OnApplicationQuit` 確実解放を実装。
    - `MfpTCodeUdpReceiver`: バックグラウンドスレッド `Socket`（既定 UDP `8889`）＋ `Stopwatch` 単調時計＋ゼロ GC ASCII バイトパーサーで TCode v0.3（`L0..R2`, `I` ミリ秒補間, `S` 速度補間・下向き対応）を滑らか補間し、`fallbackTimeout=0.5s` でスレッドセーフに `IsReceivingActive` 判定。
    - `MfpAnimationBridge`: `Animator` ステート名ハッシュ連携、ループ巻き戻し時 `ForceSync()`、`null`/空マッピング時の完全安全なスキップ、`LateUpdate` での 6 軸適用と `0.2s` スムーズフォールバックを実装。
  - **直前のプレイアブルシーン仕上げも `dev` 反映済み（`0e77927`）**: 日本語ボイス 35 本（通常 24 / N 系 11）差し替え＆ uLipSync 再ベイク、Cum SE 3 音ランダム再生＋`Finish`/`Outburst` の `1.0s` 遅延再生、仰向けデフォルト髪型の前髪額貫通・サイド／ツインテベッド貫通修正、VR カウントダウン HUD 最前面オーバーレイ化（`renderQueue=4100/4101`）。
- **最新検証状態**:
  - `MfpBridgeVerificationTool.RunLoopbackVerificationBatch`: **18/18 項目 PASS**（コンパイル警告・エラー 0 件、実 `ClientWebSocket` / 生 TCP / 実 UDP ループバック、>64KB 127 フレーム、null 安全、ポート即時再バインド確認済）。
  - `WirePlayableSceneAndVerifyBatch -diagnoseOnly true`: **21/21 状態 PASS**（`missingScripts=0`, `errShaders=0`, `VOICE_SEQ_VERIFY_SUMMARY ok=True`）。

## 2. 変更・作成した主なファイルとパス
- **MFP 双方向連携ランタイム（`VRProject.MfpBridge`）**:
  - `unity_project/Assets/Scripts/MfpBridge/MfpAxis.cs`
  - `unity_project/Assets/Scripts/MfpBridge/EncryptedFunscriptPack.cs`
  - `unity_project/Assets/Scripts/MfpBridge/MfpOfsWebSocketServer.cs`
  - `unity_project/Assets/Scripts/MfpBridge/MfpTCodeUdpReceiver.cs`
  - `unity_project/Assets/Scripts/MfpBridge/MfpAnimationBridge.cs`
- **MFP エディタ変換ツール・ダミー波形・検証ツール**:
  - `unity_project/Assets/Editor/MfpBridge/EncryptedFunscriptPackEditorWindow.cs`（メニュー `Tools/MFP Bridge/...` & Inspector ボタン）
  - `unity_project/Assets/Data/MfpFunscripts/Dummy_Sine2s_Pack.asset`（6 軸・周期 2 秒サイン波テストパック）
  - `unity_project/Assets/Editor/PipelineTools/MfpBridgeVerificationTool.cs` / `references/cli_tools.md`

## 3. 決定したルールや前提条件（`AGENTS.md` に無い今回の作業固有のもの）
- **MFP 連携の厳守仕様**:
  - 外部 DLL・NuGet パッケージ禁止（Unity 標準 API ＋ C# BCL のみ）。生 `.funscript` ファイルは `unity_project/Assets/` 配下に置かず、プロジェクト外フォルダから `EncryptedFunscriptPack` へ変換して管理し、実行時も一時ファイル書き出しを行わない。
  - OFS WebSocket 送信時の `funscript_change` は `data.funscript` を文字列ではなく**ネストされた JSON オブジェクト**として埋め込み、軸名マッピングは `<mediaId>.funscript`（L0）, `.surge`（L1）, `.sway`（L2）, `.twist`（R0）, `.roll`（R1）, `.pitch`（R2）を使用する。`playbackspeed_change` は `speed > 0` のみ有効（ポーズ時は `play_change(false)` で表現）。
  - バックグラウンド通信スレッドから `UnityEngine.Time.*` を呼ばず `Stopwatch.GetTimestamp()` を使う。`MfpAnimationBridge` はマッピング空／パック `null` でも例外・エラーログを出さず通常アニメーション（フォールバック）を維持する。
- **プレイアブルシーン側の既存不変条件**:
  - ボイス総数 **35 本（通常 24 / N 系 11）**、Cum SE **3 本**（`cum_1..3.wav`）、`Finish`/`Outburst` は Cum SE 開始から **`1.0s` 遅延**。
  - VR 描画順（`RenderQueue` 単調順）: 3D 世界（`2000..3000`）→ `SettingsMenuUI`（`4000`）→ レーザー（`4005`）→ レティクル（`4006`）→ コントローラー（`4010`）→ ガイド（`4012`）→ `ClimaxCountdownHud_VR`（`4100/4101`）→ 暗転カーテン（`4500`）。共有 `.mat` への実行時 `renderQueue` 直接代入禁止。
  - 仰向け髪修正（`SupineSpringBoneFloorGuard`）はデフォルト髪型のみ対象（Kiriha 1〜3・非仰向けは完全不変）。膝上空間胸潰れは GPU `GPZ_HeightMapSquish` のみで制御し `SoftBodyBreastController` の CPU 可動域は変更しない。

## 4. 次に実行すべき具体的なタスク
1. **実機 MultiFunPlayer 疎通確認**: `Dummy_Sine2s_Pack.asset` を使い、MFP（MediaSource: OFS `ws://127.0.0.1:8080/ofs`、Output: UDP `127.0.0.1:8889`）と Unity 間で WebSocket 波形受信・再生時間同期・UDP TCode リミッター返送・切断時 `0.2s` フォールバックを実機確認する。
2. **プレイアブルシーン（`MilltinaPlayableScene.unity`）への組み込み設計＆配線**: ユーザー要望に応じて `MfpOfsWebSocketServer` / `MfpTCodeUdpReceiver` / `MfpAnimationBridge` をシーンと `SettingsMenuUI`（例: 連携 ON/OFF・ポート・オフセット反映対象・遅延調整）へ統合する。
3. **本番 `.funscript` のインポート＆ステート割当**: ユーザーから本番モーション用 `.funscript`（プロジェクト外フォルダ）が提供され次第、`Tools/MFP Bridge/Funscript Pack Importer...` で `EncryptedFunscriptPack` 化し、`MfpAnimationBridge.stateMappings`（全 21 モーション等）へ割り当てる。
4. 検証時は `MfpBridgeVerificationTool.RunLoopbackVerificationBatch`（~19s）および最終回帰の `WirePlayableSceneAndVerifyBatch -diagnoseOnly true` を実行し、`.\scripts\clean_unity_noise.ps1` 後にコミット＆プッシュする。
