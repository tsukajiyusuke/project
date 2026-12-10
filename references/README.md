# Project Technical References (`references/`) & Skills (`.agents/skills/`)

Index of reusable technical playbooks, verified calibration rules, and Antigravity custom skills.
Read only the specific skill/reference relevant to the current task to save LLM context.

## Workspace Skills (`.agents/skills/` — Auto-Discovered, Progressive Disclosure)
| Skill | Path | When to Load |
| :--- | :--- | :--- |
| `vmd-motion-gpz` | [SKILL.md](../.agents/skills/vmd-motion-gpz/SKILL.md) | Workflow C、VMD インポート/派生、Animator 統合、3体型 Hand IK / SoftBody / GPZ ソケット |
| `unity-preview-batch` | [SKILL.md](../.agents/skills/unity-preview-batch/SKILL.md) | Unity バッチ実行、RTX 50系 TDR/スキニング固定対策、4-Bone、MP4 検証・ノイズ除外・モバイル配信 |
| `blender-motion-pipeline` | [SKILL.md](../.agents/skills/blender-motion-pipeline/SKILL.md) | Workflow A（Kimodo / QuickMagic）、Blender Headless `bpy` リターゲット・接地・Workbench プレビュー・FBX 出力 |
| `character-setup-ui` | [SKILL.md](../.agents/skills/character-setup-ui/SKILL.md) | Workflow E（キャラセットアップ・`VRMSpringBone`・`vrc_ref_project` ベンチ）、Workflow B（uLipSync）、Workflow D（World Space UI） |

## Detailed Technical References (`references/`)
| Reference File | Scope / When to Read |
| :--- | :--- |
| [breast_interaction_gpz_pipeline.md](./breast_interaction_gpz_pipeline.md) | 胸接触モーション追加・派生（`Paizuri` 系 / VMD / 新規アニメ）、3体型自動フィット手・親指 IK、2層 SoftBody、商用 OpenXR 向け GPZ シェーダー駆動（凹み・肉盛り・影・縦/普通谷間ソケット・ワールド固定プラグ）、正面/真上俯瞰プレビュー撮影・定量検証を行うとき |
| [cli_tools.md](./cli_tools.md) | 定型作業のコンテキスト削減用 CLI スクリプト群（Unity バッチ実行・MP4 検証ゲート・一括配信・ノイズ除外・VMD/anim 解析）の 1 行コマンド集 |
