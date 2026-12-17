# 胸接触モーション・手密着 IK・商用 OpenXR GPZ 谷間ソケット開発リファレンス

> **目次（必要な章だけ `offset` 指定で部分読み込みしてトークン節約）**:
> - `L16` §1 コンポーネント構成とフレーム実行順（閉ループ同期）
> - `L43` §2 商用 OpenXR × GPZ シェーダー仕様・ハマりポイント
> - `L76` §3 3体型自動フィット・胸 SoftBody・親指密着基準値
> - `L100` §4 谷間ソケット（縦/普通）・正座知見・§4.5 `ForearmCradleHug` 3体型谷間密着キャリブレーション（`L140`）
> - `L169` §5 新規類似モーション追加・検証の標準手順（高速 `-diagnoseOnly` ループ）
> - `L198` §6 外部両手・単乳房つかみ (`ExternalTwoHandBreastGrabRig`) ＆ GPZ 乳首用プラグ (`NippleRight/Left`) 知見・新規男性モデル全身モーション設計データ

本ドキュメントは、`feature_workC`（`Paizuri_Vol1` 膝立ち/正座 8モーション × 3体型 `Big100_Cow0` / `Big100_Cow100` / `PlusXL`）の試行錯誤で確立した再現性の高い設計原則・ハマりポイント・定量検証基準・再利用ツールの使い方をまとめた専用リファレンスです。
今後、類似モーション（VMD 取り込み、新規アニメーション、別姿勢・別キャラ展開など）を別スレッドで実装する際は、必ず本書の内容を前提にして作業してください。

---

## 1. コンポーネント構成とフレーム実行順（閉ループ同期）

すべての胸接触・谷間ソケットモーションは、以下のコンポーネント群と **厳密な実行順** で動作します。

| コンポーネント / アセット | パス | 役割 |
| :--- | :--- | :--- |
| `SoftBodyBreastController` | `unity_project/Assets/GameCharacters/Common/SoftBody/SoftBodyBreastController.cs` | 2層（DC+AC）持ち上げ・谷間非貫通分離・VRMSpringBone 連携・完了後コールバック |
| `SelfHandBreastRigController` | `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastRigController.cs` | 3体型自動フィット・実胸メッシュ表面ソケット密着 IK・ツイストフリー親指/爪先密着・ステート別オフセット適用 |
| `SelfHandBreastStateBehaviour` | `unity_project/Assets/GameCharacters/Common/SoftBody/SelfHandBreastStateBehaviour.cs` | Animator State ごとの手接触設定・角度オーバーライド・`CleavageSocketMode`（`None`/`Vertical`/`Normal`）切替 |
| `GPZOpenXRContactBridge` | `unity_project/Assets/GameCharacters/Common/SoftBody/GPZOpenXRContactBridge.cs` | 商用 OpenXR 向け C#→GPZ シェーダー `MaterialPropertyBlock` 駆動（VRC SDK ゼロ） |
| GPZ シェーダー群（HLSL 無改変） | `unity_project/Assets/suecideShop/GPZ/Core/Shader/` | `GPZ/lilToon`（URP ネイティブ動作、38ファイル・Booth 商用利用確認済） |
| 統合＆定量検証ツール | `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs` | Controller 再構築・Prefab 配線・`FIT_3D_DIAG` / `SOCKET_DEPTH_DIAG` 自動検証 |
| 自動プレビュー録画ツール | `unity_project/Assets/Editor/PipelineTools/UnityPreviewRecorderTool.cs` + `scripts/record_unity_preview.ps1` | 正面 `2×2` / 真上俯瞰 `2×1` / 3体型比較 MP4 のバッチ録画 |

### 必須の1フレーム実行順（1フレーム遅延・空隙防止）
```text
1. Animator.Update(dt)
2. SelfHandBreastRigController.StepHandFit(dt)
3. VRMSpringBone.ManualUpdate(dt)
4. SoftBodyBreastController.StepSoftBody(dt)
   └─ (自動コールバック) SelfHandBreastRigController.StepPostSoftBodyContactIK()
      └─ GPZOpenXRContactBridge.ApplyGPZContactsToRenderer()
```
- 物理演算の **後** に閉ループ手 IK と GPZ 座標更新を走らせることで、胸が揺れても持ち上がっても手のひら・指・親指・GPZ 凹みが **0mm 密着** を維持します。

---

## 2. 商用 OpenXR × GPZ シェーダーの必須仕様とハマりポイント

### 2.1 VRChat SDK は絶対に導入しない
- `unity_project/` には VRChat SDK / VRCFury を一切入れず、`GPZOpenXRContactBridge` が `MaterialPropertyBlock` 経由で `_VRChatContact_*` および `_GPZ_*` プロパティを直接供給します（`.mat` アセットを毎フレーム書き換えない）。

### 2.2 【最重要】`GPZ_Dent` / `GPZ_RodShadow` のオブジェクト空間は `rootBone`（`Hips`）
- `custom_insert.hlsl` の `GPZ_Dent`（頂点 `pOS`）と `GPZ_RodShadow`（`mul(LIL_MATRIX_I_M, positionWS)`）は、Unity の `SkinnedMeshRenderer` が渡す `unity_ObjectToWorld` 空間で計算されます。
- Unity は `smr.rootBone != null` のとき `unity_ObjectToWorld = TRS(rootBone.position, rootBone.rotation, Vector3.one)` を設定します（`smr.transform` ではない）。
- そのため、`_GPZ_Origin` と `_GPZ_Axis` は必ず **`osSpace = bodySkinnedMesh.rootBone ?? bodySkinnedMesh.transform`** の **無スケール逆回転空間** へ変換してください：
  ```csharp
  Quaternion invOsRot = Quaternion.Inverse(osSpace.rotation);
  originOS = invOsRot * (entryOnPlugW - osSpace.position);
  axisOS   = (invOsRot * plugAxisW).normalized;
  ```
  `smr.transform.InverseTransformPoint` を使うと、膝立ち・正座・前傾など `Hips` が動くモーションで凹みと棒影が完全にズレます。

### 2.3 `GPZ_RodShadow` と手輪郭影（`GPZ_SSAO` + `GPZ_ContactShadow`）の両立
- `custom_insert.hlsl` では `_GPZ_OccMode < 0.5`（`= 0`）のときのみ `GPZ_RodShadow` が実行されます。
- **`Milltina_Body.mat` の推奨設定**:
  - `_GPZ_DentEnable = 1`, `_GPZ_RodEnable = 1`, `_GPZ_DentNormal = 1`, `_GPZ_DentNormalEps = 0.004`
  - **`_GPZ_OccEnable = 1`, `_GPZ_OccMode = 0`, `_GPZ_OccRange = 0`**（`_GPZ_OccRange = 0` にすることで軸距離カットを無効化し、乳房 UV マスク全域で手輪郭の SSAO/ContactShadow と RodShadow を同時有効化）
  - キーワード：`GPZ_NO_DENT` / `GPZ_NO_TOUCH` / `GPZ_NO_SQUISH` / `GPZ_NO_OCC` をすべて Disable、`GPZ_NO_LIGHT` は Enable。
  - URP アセット（`Performance URP Config.asset` / `Quality URP Config.asset`）で `supportsCameraDepthTexture = true`、録画カメラで `requiresDepthOption = CameraOverrideOption.On` を必ず有効化。

### 2.4 二重凹み・不自然な丸シミ影の防止
- **二重凹み禁止**: `GPZ_Squish`（手のひら板つぶれ）と `GPZ_Touch`（指凹み）を手のひら中心で重ねると皮膚が 26mm 以上へこみ手と胸の間に隙間が空きます。
  - `GPZ_Squish`: `palmSquishPressMeters = 0.000f`（手のひら面で 0mm ツライチ停止）、`squishSpreadBulge = 0.72f`（外側/上方向への肉盛り）。
  - `GPZ_TouchSelf`: **指先4本×両手＝8点のみ**（`touchDepthMeters = 0.0045f`, `touchRadiusMeters = 0.024f`）。手のひら中心点は入れない。
- **丸シミ影禁止**: `_GPZ_SquishShade = 0f`, `_GPZ_BlushColor.a = 0f` とし、陰影は深度ベースの `GPZ_SSAO` + `GPZ_ContactShadow` + `GPZ_RodShadow` に統一。
- **乳房専用 UV マスク**: `Milltina_body` の `Breast_L`/`Breast_R` スキンウェイト（`0.08..0.40` スムーズランプ＋2パス膨張ぼかし）から `Milltina_GPZ_BreastMask.png` を自動生成し、腕・胴体・胸板の誤変形を防ぐ。

---

## 3. 3体型自動フィット・胸ソフトボディ・親指密着の基準値

### 3.1 公式3体型（Milltina）の仕様
| Index (`SoftBodyTestHarness`) | Prefab 名 | `Breasts_Big` | `Breasts_Cow` | `Nipple_ON` | 胸ボーン設定 |
| :---: | :--- | :---: | :---: | :---: | :--- |
| `1` | `Milltina_NoBra_Big100_Cow0` (`big100`) | 100 | 0 | 100 | 等倍 (`1.0`), 突出約 `14.6cm` |
| `0` | `Milltina_NoBra_Big100_Cow100` (`cow100`) | 100 | 100 | 100 | 等倍 (`1.0`), 突出約 `16.1cm` |
| `2` | `Milltina_NoBra_Big100_Cow100_PlusXL` (`PlusXL`) | 100 | 100 | 100 | スケール `(1.40, 1.20, 1.40)` + Droop B, 突出約 `19.8cm` |

### 3.2 谷間非貫通分離（オーバーシュート防止）
- 左右乳房の反発を位置分離 `0.50`＋ヨー分離 `0.70`（計 `2.4x`）のように過大にすると胸同士が弾け飛びます。
- **合計厳密 `1.0x` 分割（位置 `0.20` ＋ ヨー `0.30`）** と物理距離式 `collisionRadius * 1.98 + (cowWeight / 100f) * 0.011f * scaleX` により、全3体型で **`InterOverlap = -0.2..-1.0mm`**（密着かつ非貫通）を維持します。

### 3.3 親指・爪先までの曲面密着
- 球近似では親指が胸へ埋まる・立つ・爪先が浮く問題が起きます。
- `SelfHandBreastRigController` で実 `Milltina_body` メッシュへ `ThumbIntermediate` / `ThumbDistal` / 実際の爪先（`Distal + 20mm`）を直接投影し、`AimThumbJointTwistFree` で親指の腹を `-breastNormal` に正対させます。
- **合格基準（`FIT_3D_DIAG`）**:
  - `Thumb(I/D/Tip)`: `+2.5..+4.5mm`（ボーン中心〜皮膚半径込みで皮膚面ほぼ 0mm 密着、負値＝埋まり禁止）
  - `InterOverlap`: `-1.5..0.0mm`（谷間非貫通）
  - `Strain`: `<= 1.35x`（皮膚破綻なし）
- **調整ノブの温存**: `wristDorsiflexOffsetDeg`, `wristYawOffsetDeg`, `wristRollOffsetDeg`, `shoulderElbowPoleOffsetDeg` 等の State 別オーバーライドは常に保持し、新規モーション特有の腕角度に柔軟対応できるようにします。

---

## 4. 谷間ソケット（縦／普通）＆ワールド固定プラグのキャリブレーション規約

### 4.1 ソケット種別と共通長
- **Vertical（縦ソケット）**: 膝立ち前後ストローク型モーション（`Kneel_001/002`）。入口＝谷間内壁前端、挿入軸＝`-Z`（胸板方向）。
- **Normal（普通ソケット）**: 膝立ち上下しごき型（`Kneel_003/004`）および **正座全4モーション（`Seiza_001..004`）**。入口＝谷間最下端、挿入軸＝`+Y`（膝立ちは `9.2°` 後傾、正座は下記 4.3 の前方オフセット＋手前傾きソルバーで自動決定）。
- **乳首ソケットは使用しない**。
- **統一長（`13.5cm`）**: `plugLengthMeters = dentReachMeters = dentSegmentMeters = rodLengthMeters = 0.135f`（`rodReachMeters = 0.165f`, `plugRadiusMeters = 0.017f`）。
- **ワールド固定原則**: プラグは **`enableSoftPlugTilt = false`（完全ワールド固定）**、かつ **`avgInsertDir.x = 0`（正面サジタル面に完全整列）** として左右斜め傾きをゼロにします。

### 4.2 キャリブレーションの3大ハマりポイントと正解ルール
1. **胸頂点は必ず `Breast_L/R` スキンウェイト `>= 0.25` で限定する**
   - Y 座標範囲だけで走査すると腹部・みぞおち頂点を拾い、普通ソケットが胸の 10cm 下へ落下します。
   - 普通ソケット入口は `Breast_L/R` 内壁頂点（`|x - bMidChest.x| < 0.040m`）の最下端 `botCleavY`、Z は `Mathf.Lerp(bMidChest.z + 0.055f, avgCleavZ, 0.55f)`（胸骨と谷間内壁の中間＝左右乳房に挟まれる芯）に置きます。
2. **縦ソケット前端は乳首先端ではなく「谷間内壁前端（`cleavFrontZ`）」を使う**
   - 乳首先端（`bestFrontZ`）は谷間より 2〜3cm 前へ出ているため、`|x - bMidChest.x| < 0.040m` 内の前端 `cleavFrontZ` を基準にします。
3. **縦ソケットの奥行き基準は「正中前面の最小 Z（`MIN`）」＋「GPU `GPZ_Dent` 凹み分（`verticalDentDepthMeters + 0.003m`）」**
   - 胸板表面検出に `MAX(z)` を使うと BlendShape 膨らみ頂点を誤検出して `+3.2cm` 手前過ぎになります。必ず `cp.z > 0.01f && |x - midX| < 0.015m` の **`MIN(z)`（真の胸板最深部）** を使います。
   - さらに CPU の `BakeMesh()` には GPU シェーダーの `GPZ_Dent` 押し込み（`2.2cm`）が含まれないため、極値フレーム（胸が最手前）の実ベイク `liveSternumZ` から `verticalDentDepthMeters + 0.003f`（約 `2.5cm`）奥側へ先端を合わせることで、全3体型で以下が自動成立します：
     - `Big100_Cow0`: `Depth = 0.1..9.9cm`, `Dent = 120/120`（空中浮きゼロ）、背中余裕 `+21cm`
     - `Cow100`: `Depth = 1.4..10.7cm`, `Dent = 120/120`、背中余裕 `+22cm`
     - `PlusXL`: `Depth = 5.8..13.5cm`, `Dent = 120/120`、最手前時 **`BaseInFront = +0.8..+0.9cm`**（全体が谷間内に完全収まり）、背中余裕 `+23cm`
   - 普通ソケット（膝立ちモーション3・4）は最下端フレームで `plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f)` とし、`BaseAboveBot = +0.8..+1.6cm`（`Big100`/`Cow100`）、`+1.6..+2.7cm`（`PlusXL`）で下端はみ出しゼロを維持します。

### 4.3 正座（座位・骨盤接地）普通ソケットの前方オフセット＋手前傾きソルバー
前後運動を含む正座モーション（特に `Seiza_001/002`）に従来の後傾 `-9.2°`・平均 Z 固定のまま普通ソケットを置くと、胸最前フレームで下部〜上部が `+2〜+5.6cm` 胸板貫通します。`GPZOpenXRContactBridge` の共通ヘルパー `SampleSternumAndLowerCleavageZ` / `ComputeForwardTiltedNormalPlug`（診断ツール・録画ツール両用）で以下を解きます：
1. **Priority 1（最優先：胸最奥時の後端谷間収まり）**: 全サイクル走査（`f % 4 == 0`）で胸が最も後方にあるフレームを検出し、ソケット後端近傍（`y ∈ [baseY - 5mm, baseY + 32mm]`, `|x - centerX| < 45mm`）の谷間前面より内側へ `baseZ` を制限（`BackBaseInCleav >= +0.3cm`）。※Y スキャン幅を広げすぎると胸中央の張り出しを誤検出するため必ず下端 `3.2cm` 幅に限定する。
2. **Priority 2（3高さ胸板回避の最小手前傾き）**: 傾斜円柱の実水平半径 `plugRad / cos(θ)` を反復計算し、下部(15%)・中央(55%)・上部(88%)の3高さで胸板を回避する最小の前傾角（`+Z` 傾き）を求める。
3. **浅い谷間体型（`Big100_Cow0` 等 `breastsCowWeight < 50`）での過前傾防止**: 中央(55%)に引っ張られて `+40.5°` 上限に張り付くのを防ぐため、`shallowCleavageTopPriority = true` で上部胸板（`Top`）非貫通基準へ切り替えて奥側へ収める（`TiltFwd: +40.5° → +30.7° / +24.4°`）。
4. **モーション別奥寄せ（`extraDepthInsetMeters`）**: `Seiza_001`・`Seiza_003` は `1.2cm`（`Big100 Seiza_002` は `0.8cm`）の奥寄せで上部胸板非貫通を保ちつつ谷間奥へ密着させる。

### 4.4 座位（骨盤接地）での上下ストローク不足・腕カクつき・頭部前後揺れの解消知見（`Seiza_003`）
1. **上下ストローク不足の真因（`CleavTopY` 問題）**:
   - 骨盤を床に完全固定すると `ChestY` が `3.34cm → 0.36cm` に減少し、乳房ピッチ回転だけで乳首を動かしても**谷間上端（`CleavTopY`）が `0.7cm` しか上がらず**（膝立ちは `2.3cm`）、最上端でソケット先端が隠れきらない。
   - **対策（`MotionClipDerivativeTool.EnhanceSeizaMotion3ShoulderElbowBatch`）**: 無改変の `PZ1_Kneel_003.anim` の手位相 `u(t)` から冪等に、①同位相の肩（`Left/Right Shoulder Down-Up`）・肘（`Arm Down-Up` / `Forearm Stretch`）上下ポンプを付与し、②上方向のみの微小な正座上下リズム（`rootLiftY = +2.0cm`＋股関節/膝の微小連動で膝接地を維持）を加えることで、全3体型で最上端の先端隠れ量（`TipVsCleavTop(PeakUp) = -1.3..-6.1cm`）を膝立ち以上に再現する。
2. **腕の上端切り返しカクつきの真因（矩形波化の罠）**:
   - `SoftBodyBreastController` で大きな `strokeDelta.y * liftFollowGain` を硬い `Mathf.Clamp`（または狭い `SoftClamp` で `|u| > 2.0` まで飽和）に通すと、波形が**矩形波**になり、上端で数フレーム張り付いた直後に 1フレーム `-19mm` 急落下して閉ループ IK 経由で腕が激しくカクつく（`TipY MaxAcc = 20mm/f²`）。
   - **対策**: `liftFollowGain > 0.85` の拡張ステート（`Seiza_003 = 1.60`）では、**広い `SoftClamp`（`tanh`）の線形領域（`|u| <= 0.7`）** かつ **低根元並進（`0.26x`）＋ピッチ主体** で駆動し、純粋な正弦波切り返し（`MaxAcc <= 6.3mm/f²`、全3体型 `Strain <= 1.35x`）を維持する。
3. **頭部前後揺れの真因と一括減衰**:
   - `Spine/Chest Front-Back` だけ減衰させても `RootQ`（骨盤ピッチ `10.4°` 揺れ）と `RootT.z` が残ると頭部が `7.6cm` 前後し、さらに胸リフトと逆位相になって縦振幅を打ち消す。
   - **対策**: 平均姿勢を維持したまま `RootQ`（平均クォータニオンへ `Slerp 0.18`）・`RootT.z`（`0.18`）・`Spine/Chest Front-Back`（`0.25`）・`Head/Neck Nod`（`0.25`）を一括減衰させることで、`HeadZ` を **`7.77cm → 0.95cm`（`-88%`）** へ抑えつつ縦振幅とソケット奥行きも同時に改善できる。

### 4.5 腕組み下支え（`HandContactMode.ForearmCradleHug`）＆3体型谷間密着キャリブレーション（`PZ1_Seiza_006_Girl05_ArmHug` / `v10` 確立値）
両手を直接胸に当てる `BreastSurfaceSocketIK` とは異なり、**交差した前腕で胸を下から支え、両手のひらは反対側の肘を掴む（手〜胸の直接接触ゼロ）** モーション向けの専用モードです（既存 `MotionIndex=0..4` とは完全にゲート分離しビット同一を維持）。

1. **3体型の実測 `collisionRadius` 固定ブレークポイント（推測・閾値ミス厳禁）**:
   - `Big100_Cow0`: `collisionRadius = 0.060m`, `breastsCowWeight = 0` → `cowT = 0.0, xlT = 0.0`
   - `Big100_Cow100`: `collisionRadius = 0.068m`, `breastsCowWeight = 100` → `cowT = 1.0, xlT = 0.0`
   - `Cow100_PlusXL`: `collisionRadius = 0.082m`, `breastsCowWeight = 100` → **`xlT = Clamp01((collisionRadius - 0.072f) / 0.008f) = 1.0`**（※閾値を `0.085f` にすると `PlusXL` で `xlT = 0` になるため厳禁）。
2. **なぜ単一スカラー `CleavSkinGap` では谷間密着を判定できないか（`CLEAV_2D_DIAG` 必須ルール）**:
   - 胸骨付近（`z ≈ 0.085m`）の根元頂点は安静時から `x ≈ 0` にあるため、`minRightX - maxLeftX` の単一最小値だけ見ていると、**前面ドーム（`z = 0.11..0.16m`）が大きく V 字に開いていても `0mm` と誤判定**します。
   - さらに CPU の `BakeMesh()` には GPU シェーダーの `GPZ_Dent`（標準半径 `42mm`）が含まれないため、直径 `34mm`（半径 `17mm`）のプラグより手前の谷間まで GPU 上で左右に押し広げられます。
   - **正解**: `MotionClipDerivativeTool` の `-diagnoseOnly true` で出力される **`CLEAV_2D_DIAG` / `CLEAV_SLICE_F10`（`(y, z)` 2D スライス別の CPU & GPU `GPZ_Dent` シミュレーション値）** を使い、`CrossVerts == 0`、`GpuFrontOverlapBins == 0`、`GpuUpperMin >= -2.0mm`、`MidZAvg` 最小、`Strain <= 1.35x` を同時に満たすことを確認します。
3. **非貫通で前面ドーム同士を密着させる直交ノブ設計（試行錯誤ループ防止）**:
   - **NG（根元 `+X` 並進寄せ）**: `inwardGatherMeters` を大きく正（`+10..+18mm`）にすると、前面が閉じる前に胸骨奥・上部谷間が深く交差し（`CrossVerts > 0`, `GpuUpperMin = -8..-18mm`）、皮膚歪み `Strain` が `> 1.40x` に跳ね上がる。
   - **OK（内向きヨー角 ＋ 横幅フラット化 ＋ 微小根元外側逃がし ＋ `minSepScale` 解除 ＋ プラグ密着 `GPZ_Dent`）**:
     - `SelfHandBreastRigController.StepHandFit`（`v10` / `PlusXL` 手首側グリップ確定値）:
       - `baseGather = Lerp(-0.0068f, +0.0005f, cowT)`、`armInwardGather = Lerp(baseGather, -0.0110f, xlT)`（根元をわずかに外側へ逃がして上部・深部交差をゼロ化）
       - `baseYaw = Lerp(18.5f, 16.0f, cowT)`、`armInwardYaw = Lerp(baseYaw, 17.6f, xlT)`（前面ドームを内側へスイングして密着；`SoftBodyBreastController` のコーン角上限を `40°` へ緩和）
       - `baseMinSep = Lerp(0.874f, 0.928f, cowT)`、`armMinSepScale = Lerp(baseMinSep, 0.965f, xlT)`（`minSeparation` ロックを緩和し、分離方向を純粋な水平 `±X` に固定して上下逆位相キックを防止 → `LR_Corr = +1.00`）
       - `baseLatSq = Lerp(0.054f, 0.088f, cowT)`、`armLatSqueeze = Lerp(baseLatSq, 0.135f, xlT)`（前軸伸長なしの Chest-Right 横幅フラット化で内壁同士を面接触させつつ `Strain <= 1.25x` に抑制）
       - `PlusXL` 専用手首側グリップ＆胸下げ調整（`Cow0` / `Cow100` は完全無変更）:
         - 両肘幅を `±14.4..15.0cm` へ広げ、両手の把持ターゲットを反対の肘（`oppGripT = 0`）から反対の前腕遠位〜手首側（`oppGripT = 0.63`）へ移動して腕内に胸が収まる余裕を確保。
         - 下支えリフトを `xlCradleLift = +1.0mm`, `xlCradlePitch = +5.0°` へ低下（胸下端・乳首を約 `-3.2cm` 下げて腕上に自然接地、`Strain = 1.21x`）。
     - `GPZOpenXRContactBridge`（`ForearmCradleHug` 専用設定）:
       - `enableArmHugTouchDimples = false`（`Touch = 0`：指凹み完全無効化）
       - 前腕8球 `GPZ_Squish`（4L + 4R）: `EffectiveArmSquishMaxMeters >= 0.032f`（バウンス最深時でもシェーダーのクレーター切断段差 `CraterVerts` をゼロに維持）
       - プラグ外周フィット凹み: `armNormalDentRadiusMeters = 0.028f`, `armNormalDentDepthMeters = 0.016f`（`17mm` プラグ周囲だけを凹ませ、プラグ手前の谷間密着を維持）
       - `PlusXL` 専用ソケット高さ補正（`GetLiveCleavageSocketWorld` の `Normal` かつ `ForearmCradleHug` のみ）: `liftTrackChest.y += 0.042f * xlT` により `13.5cm` 統一プラグの `PlugBaseY` を `0.341m`（`Cow100=0.339m` / `Cow0=0.347m` と同水準）へ揃え、`TipRelTop = +0.6cm` の均一な先端露出を実現。
     - Animator State（`SelfHandBreastStateBehaviour`）設定値:
       - `overrideContactMode = true`, `stateContactMode = HandContactMode.ForearmCradleHug`, `liftFollowGain = 1.15f`, `underLiftHeightMeters = 0.012f`, `squeezeStrength = 0.92f`, `cleavageSocketMode = CleavageSocketMode.Normal`
4. **`Scene_Lap`（膝上カテゴリ、`PostureMode=1`）W-sit ＋ 仰向けパートナー配置（`03-0`〜`03-6` / `SeizaSupinePartnerController`）における3体型統一規約**:
   - **3体型すべて「腕で胸下前面を押さえつけながら持ち上げる」仕様（`03-5`）**: `_forearmCradleSupinePartnerMode && _forearmCradlePressInM > 0` 時は `PlusXL` も旧「腕乗せ」ではなく下前面押し付け＋鎖骨前後角閉ループ（最大 `34°`）＋前腕直結 `44°` デュアル `GPZ_Squish` で駆動し、`PlusXL` のみ両肘を `±13.2cm` へ広げて両手の把持位置を反対肘から手首側へ `26%`（`PalmToElb ≈ 10cm`）寄せることで胸前方にスペースを作り、胸初期位置をパートナー非貫通ギリギリまで下げる。
   - **`LateralArmSqueeze`（`03-6`）の側面潰れ**: `breastMinY >= supportPlaneY` 時は `overrideHandSquish = false` として左右前腕の外側面内向き `GPZ_Squish` を維持し、`SetLateralArmSqueezePress`（`-forearmBreastPressMm`、負値で緩和）で `Cow0` の潰れ量（`MaxPush ≈ 9mm`）を `Cow100` と揃える。
   - **プラグ根元座標の体型別完全固定**: `SupinePartnerPlacementTool.BakeSeizaWSitClipsBatch` で `PZ1_Seiza_001..007.anim` を共通 W-sit Z 原点へベイクした上で、体型別にパートナー骨盤・体幹・`UnifiedPlugBase`（`Tilt = -10.0°`）を完全固定（`PlugDrift = 0.00mm`）し、モーション間の腰クリアランス差は Milltina 側のルート Z 補正（`milltinaRootShiftZMeters = -ShiftZ`）で吸収する。

---

## 5. 新規類似モーション追加・検証の標準手順（省トークン・最短ルート）

`references/cli_tools.md` の 1 行ラッパーをそのまま使用します（生 `Unity.exe` コマンドの手書き禁止）。

1. **Step 1 の C# パラメータ調整は必ず `-diagnoseOnly true`（約 15 秒）で回す**
   ```powershell
   .\scripts\unity_batch.ps1 -Method MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch -MethodArgs "-outputFolder","Assets/GameCharacters/Common/Motions/<Dir>","-clipName","<Clip>","-contactMode","ForearmCradleHug","-liftFollowGain","1.15","-underLiftMeters","0.012","-squeezeStrength","0.92","-diagnoseOnly","true" -Pattern ARM_BREAST_DIAG,ARM_PLUG_DIAG,CLEAV_2D_DIAG,CLEAV_SLICE_F10,VMD_DERIVED_DIAG
   ```
2. **Step 2 クリップ昇格・Controller 再構築・3体型一括検証**
   ```powershell
   .\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","Assets/GameCharacters/Common/Motions/<Dir>/<Src>.anim=<DstName>" -Pattern PROMOTE_CLIP_OK,INTEGRATION_VARIANT_CHECK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG
   ```
   - `EXIT=0`, `states_passed == state_count`, `verified_variants == 3`, `MatsWithTex == MatsTotal`, `ErrShaders == 0`, `Dent = 120/120` を確認。
3. **プレビュー撮影（正面 `CamAzDeg = 0` 必須 ＆ 斜め横 3/4 / 真上俯瞰）と一括検証配信**
   - **真正面確認は必ず `CamAzDeg = 0`（プラグ X 中心 `BaseScrX=0.500, TipScrX=0.500`）**。
   - **真上俯瞰のカメラ仰角規約（`SlotFilter = vertical2`）**: 膝立ち1・2 = **`CamElDeg = 66`**、正座1・2 = **`CamElDeg = 56`**（`TOP_DOWN_HEAD_CHECK > 0cm`）。
   - **統合後 3 体型横並び（`ThreeVariantsSocket`）**:
     ```powershell
     ./scripts/record_unity_preview.ps1 -Mode ThreeVariantsSocket -Scene "Assets/Scenes/MilltinaMotionTest.unity" -Output "work_unity/previews/<name>_3v_closeup.mp4" -MotionIndex <Idx> -TileSize 440 -TileHeight 480 -Fps 30 -Duration 4.0 -CamAzDeg 0 -CamElDeg 12 -CameraFraming closeup
     ./scripts/record_unity_preview.ps1 -Mode ThreeVariantsSocket -Scene "Assets/Scenes/MilltinaMotionTest.unity" -Output "work_unity/previews/<name>_3v_fullbody.mp4" -MotionIndex <Idx> -TileSize 440 -TileHeight 520 -Fps 30 -Duration 4.0 -CamAzDeg 55 -CamElDeg 10 -CameraFraming fullbody
     ./scripts/deliver_preview.ps1 -Mp4 "work_unity/previews/<name>_3v_closeup.mp4" -Message "<Summary>" -Grid 3x1 -TopPad 40 -Segments 2
     ```
4. **Git コミット前のバッチモードノイズ除外（必須）**
   - `.\scripts\clean_unity_noise.ps1` 実行後、`git diff --numstat` で変更行数 `0 0`（LF/CRLF のみ）の `.mat` / `.unity` / `.meta` が残っていれば `git checkout -- <path>` で戻してからコミットする。

---

## 6. 外部両手・単乳房つかみ (`ExternalTwoHandBreastGrabRig`) ＆ GPZ 乳首用プラグ (`NippleRight/Left`) 知見

`VMD_Kneel_Socket_HandsBehindHead.anim`（`socket.vmd` 20〜22秒・50f / `1.667s`・25f 周期）に対し、Milltina 右胸（`Breast_R`）を別モデル（`Superhero_Male_HeadlessNoShorts.prefab`）の両手で掴みつつ GPZ 乳首用プラグを挿入する構成で確立した設計知見です。**次工程で `Superhero_Male_HeadlessNoShorts` の全身モーションを作成する際は、以下の実測座標・位相・リグ規約を直接参照してください。**

### 6.1 `Superhero_Male_HeadlessNoShorts.prefab` のリグ・スケール注意点
- **FBX 100x スケール規約**: `SkinnedMeshRenderer.lossyScale = (100, 100, 100)`、`SmrRot = (270, 180, 0)`、各ボーン `lossyScale = (100, 100, 100)`。実頂点位置は必ず `smr.BakeMesh(mesh, false)` ＋ `smrPos + smrRot * v`（メートル単位・スケール乗算なし）で取得し、ボーンローカル空間へメートル定数（例：`0.022f`）を直接加算しない（`t.localPosition * 0.65f` のようにボーン長比で扱う）。
- **レスト姿勢の軸**: `-Z` 向き、`PalmNrmW = (0, -1, 0)`（下向き）、親指はレスト時点で掌側へ `-2.7 cm` 垂れ下がるため、`ThumbIntermediate` / `ThumbDistal` は正の内側曲げを維持し、開きは `ThumbProximal`（CMC）のみで行う（反り防止）。
- **全3体型の手サイズ統一**: `Cow0` 基準（手長 `12.8 cm` → `AppliedHandScale = 0.601`）で3体型統一済み。全身モーション生成時は、手首ターゲットを `ExternalTwoHandBreastGrabRig` の `hand.position` / `hand.rotation` に追従させ、前腕・上腕・肩を 2-bone IK で繋ぐ。

### 6.2 3体型 右胸つかみ両手アンカー ＆ 乳房変形の確立値（`v13` / `v15` 確定）
- **実行順**: `Animator` → `VRMSpringBone` → `SoftBodyBreastController.StepSoftBody`（`SetExternalBreastHold` で右胸持ち上げ＋左胸外側逃がし）→ `ExternalTwoHandBreastGrabRig.StepHandsPose` → 乳首プラグ更新 → `GPZOpenXRContactBridge.ApplyGPZContactsToRenderer`（`GPZ_Squish`＋`GPZ_Touch`＋`GPZ_Dent`/`GPZ_RodShadow` 同時稼働）。
- **Milltina 単体互換**: `SoftBodyBreastController` と `GPZOpenXRContactBridge` は外部両手なしでも単体動作する（`ExternalTwoHandBreastGrabRig` は任意ガイド＆ライブ接触供給）。
- **胸先端保護（必須）**: `GPZ_Squish` レイは Chest 空間で `dc.z <= -0.10` を強制し、`GPZ_Touch` は乳首先端から `>= 35 mm` 奥のみ配置する（`MinTipClear >= 60 mm`）。
- **指ピクピク防止**: ウォームアップ完了フレーム（frame 12）で1回だけ解いた指回転・クリアランスを乳房ローカル空間へロック（`FingerJitter = 0.00°`）。
- **`PlusXL` 専用精密フィット（`Cow0` / `Cow100` は完全無変更）**:
  - `PlusXL` は `Breast_R.localScale = (1.40, 1.20, 1.40)`＋持ち上げ `+40 mm` で T-pose と実メッシュが大きくズレるため、frame 12 の実ベイクメッシュでソケット/SDF を再構築。
  - 手首頂点（`wHandOnly && dF < -0.024f`）に対する掌中心支点の最小外向きピッチ（`L: 15.0°`, `R: 8.0°` + `Push 3.5 mm`）＋ピッチ後ロール再最適化＋実ベイク頂点ベースの3関節同時最適化（`ConformFingerExactSkinPlusXL` / `ConformThumbExactSkinPlusXL`）により、両手首 `WristMin = +2.5 / +2.6 mm`・`DorsalPen = 0.0 mm`・全10指密着を達成。

| 体型 | `OutPalmC` (Chest mm) | `InPalmC` (Chest mm) | `BreastR_Cen` (World mm) | `LiftDeltaY` | `WristUp` (外/内) | `MinTipClear` | `H2HMin` |
|---|---|---|---|---:|---|---:|---:|
| `Big100_Cow100` | `(100, 76, 112)` | `(11, 66, 124)` | `(65, 596, 120)` | +32.4 mm | `(0.92, 0.86)` | 63.2 mm | 18.8 mm |
| `Big100_Cow0` | `(106, 80, 87)` | `(22, 52, 105)` | `(75, 599, 101)` | +30.7 mm | `(0.91, 0.72)` | 67.6 mm | 4.1 mm |
| `Cow100_PlusXL` | `(150, 37, 141)` | `(20, 28, 142)` | `(110, 556, 151)` | +40.0 mm | `(0.88, 0.91)` | 60.7 mm | 53.0 mm |

### 6.3 GPZ 乳首用プラグ (`CleavageSocketMode.NippleRight`) の軌道仕様（男性全身モーション基準）
- **公式 GPZ ニプル準拠パラメータ**（`GPZOpenXRContactBridge`）: `nipplePlugLengthMeters = 0.080f`（`8.0 cm`）、`nipplePlugRadiusMeters = 0.014f`（`R=1.4 cm`）、`nippleDentRadiusMeters = 0.030f`、`nippleDentDepthMeters = 0.018f`、`nippleDentFadeInMeters = 0.035f`、`nippleMinTipEmbedMeters = 0.019f`、`nippleDeepestExposedFraction = 0.02f`（最深時 `2%` 露出目標）、`nippleAreolaStepMeters = 0.003f`。
- **位相・ストローク規約**:
  - 右乳首の前後幅 `[NipZ min..max]`（約 `9〜10 mm`、25f / `0.833s` 周期で `1.667s` クリップ内 2 往復）から正規化位相 `u(t) ∈ [0, 1]` を算出（`u=0`: 胸最奥、`u=1`: 胸最手前）。
  - `u = 0`（胸最奥）では先端が GPU 凹み乳首の奥 `+8.5..+11.2 mm` に留まり胸から抜けず、`u = 1`（胸最手前）では `r = 14 mm` 乳輪接触リング基準でプラグ根元が `1.6..4.1 mm`（`2.0..5.1%`）だけ外に残る深さへ移動。
  - プラグの純前後ストローク幅は **`~63..68 mm`**（`Depth = 20..85/90 mm`）で、右乳首法線（ほぼ `+Z`：`NrmW ≈ (0, 0, 1)`）に沿って直線往復する。

| 体型 | 右乳首平均座標 `AvgW` (mm) | `NipZ` 範囲 (mm) | 挿入深さ `Depth` (mm) | プラグ前後移動量 | 最奥時 先端埋込 `MinTipInGpu` | 最深時 露出 `DeepestExposed` | 背中余裕 |
|---|---|---|---|---:|---:|---:|---:|
| `Big100_Cow100` | `(59.1, 607.2, 137.0)` | `129.5..139.6` | `20.2..85.3` | `65.1 mm` | +9.8 mm | `4.1 mm` (`5.1%`) | +143 mm |
| `Big100_Cow0` | `(73.1, 610.9, 118.4)` | `110.9..120.2` | `20.5..83.5` | `63.0 mm` | +11.2 mm | `4.0 mm` (`4.9%`) | +123 mm |
| `Cow100_PlusXL` | `(107.2, 561.5, 181.4)` | `176.2..185.0` | `22.3..90.0` | `67.7 mm` | +8.5 mm | `1.6 mm` (`2.0%`) | +125 mm |

### 6.4 新規男性モデル全身モーション設計への活用指針
1. **骨盤・腰の位置と前後ストローク**: プラグ根元位置 `plugBaseW(t)`（高さ `Y ≈ 0.56..0.61 m`、横 `X ≈ +5.9..+10.7 cm`、前後振幅 `~6.5 cm`、25f 周期）に男性モデルの骨盤／股関節ピストンを同期させる。
2. **両腕・肩の閉ループ IK**: 両手首ターゲットは `ExternalTwoHandBreastGrabRig` の `LeftHand` / `RightHand` 確定位置・回転（`WristUp ≈ 0.88..0.93`、斜め上から差し出す角度）と確定指カールをそのまま拘束ターゲットとし、肘ポールを外側やや後ろへ抜いて前腕・上腕・肩・上半身前傾を解く。
3. **検証先行・動画後撮り規約**: パラメータ調整やモーション検証は必ず `-diagnoseOnly true` による数値検証完了後にのみプレビュー MP4 を撮影し、動画・画像は一切 LLM コンテキストへ読み込まない。
