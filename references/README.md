# Project Technical References (`references/`) & Skills (`.agents/skills/`)

Index of reusable technical playbooks, verified calibration rules, and Antigravity custom skills.
Read only the specific skill/reference relevant to the current task to save LLM context.

## Workspace Skills (`.agents/skills/` — Auto-Discovered, Progressive Disclosure)
| Skill | Path | When to Load |
| :--- | :--- | :--- |
| `vmd-motion-gpz` | [SKILL.md](../.agents/skills/vmd-motion-gpz/SKILL.md) | Workflow C、VMD インポート/派生、Animator 統合、3体型 Hand IK / SoftBody / GPZ ソケット |
| `unity-preview-batch` | [SKILL.md](../.agents/skills/unity-preview-batch/SKILL.md) | Unity バッチ実行、RTX 50系 TDR/スキニング固定対策、4-Bone、MP4 検証・ノイズ除外・モバイル配信 |
| `blender-motion-pipeline` | [SKILL.md](../.agents/skills/blender-motion-pipeline/SKILL.md) | Workflow A（Kimodo）、Blender Headless `bpy` リターゲット・接地・Workbench プレビュー・FBX 出力 |
| `kimodo-drive-runner` | [SKILL.md](../.agents/skills/kimodo-drive-runner/SKILL.md) | Google Drive `motions_kimodo_bridge` 同期・ステージング `kimodo_gen` 実行・非破壊昇格ループ（`Sync-KimodoDrive.ps1`） |
| `character-setup-ui` | [SKILL.md](../.agents/skills/character-setup-ui/SKILL.md) | Workflow E（キャラセットアップ・`VRMSpringBone`・`vrc_ref_project` ベンチ）、Workflow B（uLipSync）、Workflow D（World Space UI） |

## Detailed Technical References (`references/`)
| Reference File | Scope / When to Read |
| :--- | :--- |
| [breast_interaction_gpz_pipeline.md](./breast_interaction_gpz_pipeline.md) | 胸接触モーション追加・派生（`Paizuri` 系 / VMD / 新規アニメ）、3体型自動フィット手・親指 IK（`BreastSurfaceSocketIK`）および腕組み下支え（`ForearmCradleHug`）・谷間非貫通密着（`CLEAV_2D_DIAG`）、2層 SoftBody、商用 OpenXR 向け GPZ シェーダー駆動、谷間ソケット＆ワールド固定プラグの定量検証規約 |
| [cli_tools.md](./cli_tools.md) | 定型作業のコンテキスト削減用 CLI 1 行コマンド集（`-diagnoseOnly` 高速3体型診断・3体型一括録画・検証配信・ノイズ除外・VMD/anim 解析）および巨大 C# ツールの行番号エントリポイント索引 |
