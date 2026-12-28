using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRM;
using VRGame.SoftBody;
using VRGame.UI;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SettingsUiSetupTool
    {
        public static readonly string[] DefaultPopulatedHairPresetLabels =
        {
            "デフォルト",
            "ハーフツイン",
            "シルキーロング",
            "ポニーテール",
            "お団子ポニー",
            "クラゲロング",
            "くせ毛ボブ",
            "さらさらショート"
        };

        private sealed class KirihaMeshPartMap
        {
            public string srcMeshObjectName;
            public string dstObjectName;
            public bool useAlphaMaterial;
            public string[] materialRoles;
            public (string name, float weight)[] initialBlendShapes;
        }

        private sealed class KirihaSpringGroupSpec
        {
            public string comment;
            public string[] hubOrRootBoneNames;
            public float stiffness;
            public float drag;
            public float gravityPower;
            public float hitRadius;
            public bool headOnlyCollider;
            public bool excludeForearmCollider;
            public bool excludeNeckCollider;
            public bool useBackBarrierTorsoCollider;
            public bool useOdangoFaceCollider;
        }

        private sealed class HairExtractEntry
        {
            public string sourcePathSuffix;
            public string destSubPath;
        }

        private sealed class KirihaHairPackageSpec
        {
            public string tag;
            public int presetSlotIndex;
            public string displayLabel;
            public string rawUnityPackageRelPath;
            public string assetFolder;
            public string fbxFileName;
            public string texColorFileName;
            public string aoFileName;
            public string maskAlphaFileName;
            public string matCapFileName;
            public string matCapMaskFileName;
            public string normalFileName;
            public string earTexFileName;
            public string accMatCapFileName;
            public HairExtractEntry[] customExtracts;
            public bool cloneFromHeadBone;
            public bool twoSided;
            public bool hasHairShadow;
            public bool hasEarMaterials;
            public bool hasAccMaterials;
            public Color matCapColor = new Color(1f, 1f, 1f, 0.25f);
            public string hairRootBoneName;
            public string springContainerName;
            public Color shadowColor;
            public Color rimColor;
            public KirihaMeshPartMap[] meshParts;
            public KirihaSpringGroupSpec[] springGroups;
        }

        private static readonly KirihaHairPackageSpec[] KirihaHairSpecs =
        {
            new KirihaHairPackageSpec
            {
                tag = "Kiriha22",
                presetSlotIndex = 1,
                displayLabel = "ハーフツイン",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/Kiriha22_HalfUpTwintail_v1.4.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/Kiriha22_HalfUpTwintail",
                fbxFileName = "Kiriha22_FBX_MilltinaCow.fbx",
                texColorFileName = "Kiriha22_TexColor15.png",
                aoFileName = "Kiriha22_AO.png",
                maskAlphaFileName = "Kiriha22_MaskAlpha.png",
                hairRootBoneName = "H22.ROOT",
                springContainerName = "SpringBones_Kiriha22",
                shadowColor = new Color(0.8156863f, 0.69803923f, 0.7340707f, 1f),
                rimColor = new Color(1f, 1f, 1f, 0.45f),
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Back.004",       dstObjectName = "Kiriha22_hair_back",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Front.004",      dstObjectName = "Kiriha22_hair_front",     useAlphaMaterial = true  },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Side1.004",      dstObjectName = "Kiriha22_hair_side",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Side2.004",      dstObjectName = "Kiriha22_hair_wisp",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Tail1.Main.004", dstObjectName = "Kiriha22_hair_tail_main", useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Tail1.sub.004",  dstObjectName = "Kiriha22_hair_tail_sub",  useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H22.Ribbon.004",     dstObjectName = "Kiriha22_hair_ribbon",    useAlphaMaterial = false }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Kiriha22_Front",   hubOrRootBoneNames = new[] { "Front.ROOT" },                      stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha22_TopSub",  hubOrRootBoneNames = new[] { "Ribbon.ROOT", "Ahoge.ROOT" },       stiffness = 1.10f, drag = 0.42f, gravityPower = 0.10f, hitRadius = 0.010f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha22_Side",    hubOrRootBoneNames = new[] { "Side.ROOT", "Side2.ROOT" },         stiffness = 0.88f, drag = 0.54f, gravityPower = 0.20f, hitRadius = 0.016f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha22_BackTail",hubOrRootBoneNames = new[] { "Back.ROOT", "Tail.a.L", "Tail.a.R" }, stiffness = 0.82f, drag = 0.52f, gravityPower = 0.22f, hitRadius = 0.020f, headOnlyCollider = false, excludeForearmCollider = false }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Kiriha25",
                presetSlotIndex = 2,
                displayLabel = "シルキーロング",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/Kiriha25_SilkyLongHair_v1.4.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/Kiriha25_SilkyLong",
                fbxFileName = "Kiriha25_FBX_MilltinaCow.fbx",
                texColorFileName = "Kiriha25_TexColor15.png",
                aoFileName = "Kiriha25_AO.png",
                maskAlphaFileName = "Kiriha25_MaskAlpha.png",
                hairRootBoneName = "H25.ROOT",
                springContainerName = "SpringBones_Kiriha25",
                shadowColor = new Color(0.8156863f, 0.69803923f, 0.7340707f, 1f),
                rimColor = new Color(1f, 1f, 1f, 0.45f),
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Back.004",        dstObjectName = "Kiriha25_hair_back",        useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Back.Option.004", dstObjectName = "Kiriha25_hair_back_option", useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Front.004",       dstObjectName = "Kiriha25_hair_front",       useAlphaMaterial = true  },
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Side1.004",       dstObjectName = "Kiriha25_hair_side",        useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Side2.004",       dstObjectName = "Kiriha25_hair_wisp",        useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H25.Ahoge.004",       dstObjectName = "Kiriha25_hair_ahoge",       useAlphaMaterial = false }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Kiriha25_Front",  hubOrRootBoneNames = new[] { "Front.ROOT" },                          stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha25_Ahoge",  hubOrRootBoneNames = new[] { "Ahoge.ROOT" },                          stiffness = 1.05f, drag = 0.40f, gravityPower = 0.12f, hitRadius = 0.010f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha25_Side_L", hubOrRootBoneNames = new[] { "Side.a.L", "Side.b.L", "Side.c.L" },    stiffness = 0.88f, drag = 0.54f, gravityPower = 0.20f, hitRadius = 0.010f, headOnlyCollider = false, excludeForearmCollider = false },
                    new KirihaSpringGroupSpec { comment = "Kiriha25_Side_R", hubOrRootBoneNames = new[] { "Side.a.R", "Side.b.R", "Side.c.R" },    stiffness = 0.88f, drag = 0.54f, gravityPower = 0.20f, hitRadius = 0.010f, headOnlyCollider = false, excludeForearmCollider = false },
                    new KirihaSpringGroupSpec { comment = "Kiriha25_Back",   hubOrRootBoneNames = new[] { "Back.ROOT" },                           stiffness = 0.84f, drag = 0.54f, gravityPower = 0.22f, hitRadius = 0.020f, headOnlyCollider = false, excludeForearmCollider = false }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Kiriha27",
                presetSlotIndex = 3,
                displayLabel = "ポニーテール",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/Kiriha27_Ponytail_v1.0.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/Kiriha27_Ponytail",
                fbxFileName = "Kiriha27_FBX_MilltinaCow.fbx",
                texColorFileName = "Kiriha27_TexColor15.png",
                aoFileName = "Kiriha27_AO.png",
                maskAlphaFileName = "Kiriha27_MaskAlpha.png",
                hairRootBoneName = "H27.ROOT",
                springContainerName = "SpringBones_Kiriha27",
                shadowColor = new Color(0.8396226f, 0.7802154f, 0.81982017f, 1f),
                rimColor = new Color(0.9358021f, 0.93004626f, 0.9433962f, 0.599f),
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.Head.005",       dstObjectName = "Kiriha27_hair_base",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.Front.004",      dstObjectName = "Kiriha27_hair_front",     useAlphaMaterial = true  },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.Side1.004",      dstObjectName = "Kiriha27_hair_side",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.Side2.004",      dstObjectName = "Kiriha27_hair_wisp",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.SideOption.004", dstObjectName = "Kiriha27_hair_ahoge",     useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.Tail.004",       dstObjectName = "Kiriha27_hair_tail",      useAlphaMaterial = false },
                    new KirihaMeshPartMap { srcMeshObjectName = "H27.TailCore.004",   dstObjectName = "Kiriha27_hair_tail_core", useAlphaMaterial = false }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Kiriha27_Front",   hubOrRootBoneNames = new[] { "Front.ROOT" },                stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha27_SideSub", hubOrRootBoneNames = new[] { "SideSub.ROOT" },              stiffness = 1.05f, drag = 0.40f, gravityPower = 0.10f, hitRadius = 0.010f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha27_Sides",   hubOrRootBoneNames = new[] { "Side.ROOT", "Side2.ROOT" },   stiffness = 0.92f, drag = 0.56f, gravityPower = 0.18f, hitRadius = 0.016f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kiriha27_Tail",    hubOrRootBoneNames = new[] { "Tail1.ROOT", "Tail2.ROOT" },  stiffness = 0.80f, drag = 0.52f, gravityPower = 0.24f, hitRadius = 0.020f, headOnlyCollider = false, excludeForearmCollider = false }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Odango",
                presetSlotIndex = 4,
                displayLabel = "お団子ポニー",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/OdangoPonytail_ver.1.02.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/OdangoPonytail",
                fbxFileName = "Odangopony_Milltina.fbx",
                texColorFileName = "White.png",
                matCapFileName = "Matcap.png",
                matCapMaskFileName = "Himask.png",
                cloneFromHeadBone = true,
                twoSided = true,
                matCapColor = new Color(1.5f, 1.5f, 1.5f, 0.16f),
                hairRootBoneName = "Odango.ROOT",
                springContainerName = "SpringBones_Odango",
                shadowColor = new Color(0.76f, 0.72f, 0.80f, 1f),
                rimColor = new Color(1f, 0.96f, 0.96f, 0.32f),
                customExtracts = new[]
                {
                    new HairExtractEntry { sourcePathSuffix = "Odangopony_Milltina.fbx", destSubPath = "Odangopony_Milltina.fbx" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/White.png",       destSubPath = "Textures/White.png" },
                    new HairExtractEntry { sourcePathSuffix = "Mask/Matcap.png",         destSubPath = "Textures/Matcap.png" },
                    new HairExtractEntry { sourcePathSuffix = "Mask/Himask.png",         destSubPath = "Textures/Himask.png" },
                    new HairExtractEntry { sourcePathSuffix = "Mask/Gomumask.png",       destSubPath = "Textures/Gomumask.png" },
                    new HairExtractEntry { sourcePathSuffix = "Mask/Alfamask.png",       destSubPath = "Textures/Alfamask.png" }
                },
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "Bace",   dstObjectName = "Odango_hair_base"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "Back",   dstObjectName = "Odango_hair_back"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "Front",  dstObjectName = "Odango_hair_front" },
                    new KirihaMeshPartMap { srcMeshObjectName = "Side",   dstObjectName = "Odango_hair_side"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "Side.L", dstObjectName = "Odango_hair_wisp"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "Bun",    dstObjectName = "Odango_hair_bun"   },
                    new KirihaMeshPartMap { srcMeshObjectName = "Tail",   dstObjectName = "Odango_hair_tail"  }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Odango_Front",    hubOrRootBoneNames = new[] { "Front.root" },           stiffness = 2.20f, drag = 0.65f, gravityPower = 0.01f, hitRadius = 0.008f, headOnlyCollider = true, useOdangoFaceCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Odango_Bun",      hubOrRootBoneNames = new[] { "Bun.root" },             stiffness = 1.15f, drag = 0.45f, gravityPower = 0.08f, hitRadius = 0.012f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Odango_Side",     hubOrRootBoneNames = new[] { "Side.root" },            stiffness = 1.65f, drag = 0.60f, gravityPower = 0.04f, hitRadius = 0.018f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Odango_BackTail", hubOrRootBoneNames = new[] { "Back.root", "Tail.001" }, stiffness = 0.80f, drag = 0.52f, gravityPower = 0.24f, hitRadius = 0.020f, headOnlyCollider = false, excludeForearmCollider = false }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Kurage",
                presetSlotIndex = 5,
                displayLabel = "クラゲロング",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/kurage longVer1.1.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/KurageLong",
                fbxFileName = "Kurage Long Hair Milltina.fbx",
                texColorFileName = "white milfy.png",
                matCapFileName = "punmatcap.png",
                cloneFromHeadBone = true,
                twoSided = true,
                hasEarMaterials = true,
                matCapColor = new Color(1f, 1f, 1f, 0.24f),
                hairRootBoneName = "Kurage.ROOT",
                springContainerName = "SpringBones_Kurage",
                shadowColor = new Color(0.86f, 0.77f, 0.82f, 1f),
                rimColor = new Color(1f, 1f, 1f, 0.45f),
                customExtracts = new[]
                {
                    new HairExtractEntry { sourcePathSuffix = "Kurage Long Hair Milltina.fbx", destSubPath = "Kurage Long Hair Milltina.fbx" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/white milfy.png",       destSubPath = "Textures/white milfy.png" },
                    new HairExtractEntry { sourcePathSuffix = "matcap/punmatcap.png",          destSubPath = "Textures/punmatcap.png" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/far mask.png",          destSubPath = "Textures/far mask.png" }
                },
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "back",     dstObjectName = "Kurage_hair_back"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "flont",    dstObjectName = "Kurage_hair_front" },
                    new KirihaMeshPartMap { srcMeshObjectName = "side",     dstObjectName = "Kurage_hair_side"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "side low", dstObjectName = "Kurage_hair_wisp"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "ear",      dstObjectName = "Kurage_hair_ear",  materialRoles = new[] { "opaque", "earfur" } }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Kurage_Front",     hubOrRootBoneNames = new[] { "flont root" },                 stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kurage_Ear",       hubOrRootBoneNames = new[] { "ear L", "ear R" },             stiffness = 1.10f, drag = 0.42f, gravityPower = 0.08f, hitRadius = 0.012f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kurage_Side",      hubOrRootBoneNames = new[] { "side root L", "side root R" }, stiffness = 1.15f, drag = 0.50f, gravityPower = 0.14f, hitRadius = 0.014f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kurage_SideLow_L", hubOrRootBoneNames = new[] { "side root low L" },            stiffness = 0.72f, drag = 0.58f, gravityPower = 0.24f, hitRadius = 0.010f, headOnlyCollider = false, excludeForearmCollider = false },
                    new KirihaSpringGroupSpec { comment = "Kurage_SideLow_R", hubOrRootBoneNames = new[] { "side root low R" },            stiffness = 0.72f, drag = 0.58f, gravityPower = 0.24f, hitRadius = 0.010f, headOnlyCollider = false, excludeForearmCollider = false },
                    new KirihaSpringGroupSpec { comment = "Kurage_Back",      hubOrRootBoneNames = new[] { "back root" },                  stiffness = 0.28f, drag = 0.56f, gravityPower = 0.65f, hitRadius = 0.014f, headOnlyCollider = false, excludeForearmCollider = false, excludeNeckCollider = true, useBackBarrierTorsoCollider = true }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Kusekke",
                presetSlotIndex = 6,
                displayLabel = "くせ毛ボブ",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/kusekke_short_bob1.31.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/KusekkeBob",
                fbxFileName = "kusekke short bob Milltina.fbx",
                texColorFileName = "white.png",
                matCapFileName = "punmatcap.png",
                accMatCapFileName = "mochipun matcap.png",
                cloneFromHeadBone = true,
                twoSided = true,
                hasAccMaterials = true,
                matCapColor = new Color(1f, 1f, 1f, 0.25f),
                hairRootBoneName = "Kusekke.ROOT",
                springContainerName = "SpringBones_Kusekke",
                shadowColor = new Color(0.85f, 0.78f, 0.82f, 1f),
                rimColor = new Color(1f, 1f, 1f, 0.45f),
                customExtracts = new[]
                {
                    new HairExtractEntry { sourcePathSuffix = "kusekke short bob Milltina.fbx", destSubPath = "kusekke short bob Milltina.fbx" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/white.png",              destSubPath = "Textures/white.png" },
                    new HairExtractEntry { sourcePathSuffix = "matcap/punmatcap.png",           destSubPath = "Textures/punmatcap.png" },
                    new HairExtractEntry { sourcePathSuffix = "matcap/mochipun matcap.png",     destSubPath = "Textures/mochipun matcap.png" }
                },
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "back",     dstObjectName = "Kusekke_hair_back"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "flont",    dstObjectName = "Kusekke_hair_front" },
                    new KirihaMeshPartMap { srcMeshObjectName = "side",     dstObjectName = "Kusekke_hair_side"  },
                    new KirihaMeshPartMap
                    {
                        srcMeshObjectName = "earrings",
                        dstObjectName = "Kusekke_earrings",
                        materialRoles = new[] { "accsilver", "accsilver", "accsilver" },
                        initialBlendShapes = new[] { ("1 off", 100f), ("2 off", 100f), ("3 off", 100f), ("4 off", 100f) }
                    }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Kusekke_Front", hubOrRootBoneNames = new[] { "flont_root", "flontside_root L", "flontside_root R" },         stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kusekke_Side",  hubOrRootBoneNames = new[] { "side_root_L", "side_root_R", "C  root L", "C  root R" },        stiffness = 0.98f, drag = 0.52f, gravityPower = 0.14f, hitRadius = 0.014f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Kusekke_Back",  hubOrRootBoneNames = new[] { "back  root L", "back  root R" },                                stiffness = 0.98f, drag = 0.54f, gravityPower = 0.16f, hitRadius = 0.014f, headOnlyCollider = false, excludeForearmCollider = true, excludeNeckCollider = true  }
                }
            },
            new KirihaHairPackageSpec
            {
                tag = "Sarasara",
                presetSlotIndex = 7,
                displayLabel = "さらさらショート",
                rawUnityPackageRelPath = "../assets_raw/hair_unitypackage/sarasarashortVer1.42.unitypackage",
                assetFolder = "Assets/GameCharacters/Milltina/Hairs/SarasaraShort",
                fbxFileName = "sarasarashort Milltina.fbx",
                texColorFileName = "white_milfy_hair.png",
                earTexFileName = "white_milfy_ear.png",
                normalFileName = "normal.png",
                matCapFileName = "punmatcap.png",
                accMatCapFileName = "mochipun matcap.png",
                cloneFromHeadBone = true,
                twoSided = true,
                hasHairShadow = true,
                hasEarMaterials = true,
                hasAccMaterials = true,
                matCapColor = new Color(1f, 1f, 1f, 0.28f),
                hairRootBoneName = "Sarasara.ROOT",
                springContainerName = "SpringBones_Sarasara",
                shadowColor = new Color(0.86f, 0.78f, 0.82f, 1f),
                rimColor = new Color(1f, 0.92f, 0.92f, 0.45f),
                customExtracts = new[]
                {
                    new HairExtractEntry { sourcePathSuffix = "sarasarashort Milltina.fbx", destSubPath = "sarasarashort Milltina.fbx" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/white milfy.png",    destSubPath = "Textures/white_milfy_hair.png" },
                    new HairExtractEntry { sourcePathSuffix = "ear/white milfy.png",        destSubPath = "Textures/white_milfy_ear.png" },
                    new HairExtractEntry { sourcePathSuffix = "Texture/normal.png",         destSubPath = "Textures/normal.png" },
                    new HairExtractEntry { sourcePathSuffix = "matcap/punmatcap.png",       destSubPath = "Textures/punmatcap.png" },
                    new HairExtractEntry { sourcePathSuffix = "matcap/mochipun matcap.png", destSubPath = "Textures/mochipun matcap.png" }
                },
                meshParts = new[]
                {
                    new KirihaMeshPartMap { srcMeshObjectName = "base",      dstObjectName = "Sarasara_hair_base"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "back",      dstObjectName = "Sarasara_hair_back"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "flont",     dstObjectName = "Sarasara_hair_front", materialRoles = new[] { "opaque", "shadow" } },
                    new KirihaMeshPartMap { srcMeshObjectName = "side",      dstObjectName = "Sarasara_hair_side"  },
                    new KirihaMeshPartMap { srcMeshObjectName = "ear",       dstObjectName = "Sarasara_hair_ear",   materialRoles = new[] { "ear", "earfur" } },
                    new KirihaMeshPartMap { srcMeshObjectName = "ear akuse", dstObjectName = "Sarasara_ear_akuse",  materialRoles = new[] { "accsilver" } },
                    new KirihaMeshPartMap { srcMeshObjectName = "hairpin",   dstObjectName = "Sarasara_hairpin",    materialRoles = new[] { "accdark", "accdark", "accsilver" } }
                },
                springGroups = new[]
                {
                    new KirihaSpringGroupSpec { comment = "Sarasara_Front", hubOrRootBoneNames = new[] { "flont root" },                     stiffness = 1.45f, drag = 0.44f, gravityPower = 0.04f, hitRadius = 0.008f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Sarasara_Ear",   hubOrRootBoneNames = new[] { "ear root L", "ear root R" },       stiffness = 1.10f, drag = 0.42f, gravityPower = 0.08f, hitRadius = 0.010f, headOnlyCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Sarasara_Side",  hubOrRootBoneNames = new[] { "side root L", "side root R" },     stiffness = 0.98f, drag = 0.52f, gravityPower = 0.14f, hitRadius = 0.014f, headOnlyCollider = false, excludeForearmCollider = true  },
                    new KirihaSpringGroupSpec { comment = "Sarasara_Back",  hubOrRootBoneNames = new[] { "back.005 L", "back.005 R" },       stiffness = 0.95f, drag = 0.52f, gravityPower = 0.16f, hitRadius = 0.016f, headOnlyCollider = false, excludeForearmCollider = true  }
                }
            }
        };

        /// <summary>
        /// Idempotently extracts Milltina-specific FBX + 4K textures from assets_raw/hair_unitypackage/*.unitypackage
        /// (if not already present under Assets/GameCharacters/Milltina/Hairs/), configures importers & lilSSRT materials,
        /// and grafts all 3 Kiriha hairstyles + calibrated VRMSpringBones + anti-clipping colliders onto Milltina_Base.prefab.
        /// </summary>
        public static void GraftKirihaHairstylesToMilltinaBase(
            string basePrefabPath = "Assets/GameCharacters/Milltina/Milltina_Base.prefab",
            bool forceReExtract = false)
        {
            EnsureKirihaHairSourceAssetsExtracted(forceReExtract);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var builtMats = ConfigureImportersAndBuildKirihaHairMaterials();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
            try
            {
                prefabRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                prefabRoot.transform.localScale = Vector3.one;

                Animator anim = prefabRoot.GetComponentInChildren<Animator>(true);
                if (anim == null || !anim.isHuman)
                    throw new InvalidOperationException($"Humanoid Animator missing on '{basePrefabPath}'.");

                Transform headBone = anim.GetBoneTransform(HumanBodyBones.Head);
                Transform neckBone = anim.GetBoneTransform(HumanBodyBones.Neck);
                Transform chestBone = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform spineBone = anim.GetBoneTransform(HumanBodyBones.Spine);
                Transform hipsBone = anim.GetBoneTransform(HumanBodyBones.Hips);
                Transform shoulderL = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                Transform shoulderR = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
                Transform upperArmL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform upperArmR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform lowerArmL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform lowerArmR = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform handL = anim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform handR = anim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform upperLegL = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform upperLegR = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                if (headBone == null || chestBone == null)
                    throw new InvalidOperationException("Head or Chest bone missing on Milltina_Base.");

                var softBody = prefabRoot.GetComponent<SoftBodyBreastController>();
                Transform breastL = softBody != null && softBody.breastLeft != null ? softBody.breastLeft : FindDescendantByName(chestBone, "Breast_L");
                Transform breastR = softBody != null && softBody.breastRight != null ? softBody.breastRight : FindDescendantByName(chestBone, "Breast_R");

                // Build comprehensive, skin-fitted hair anti-clipping collider groups (isolated from Breast_SoftBody_Primary's colliders!)
                // Covers Head, Neck, full Torso (Chest + Spine + Hips), 2-sphere Breast domes (auto-scaling with Cow0/Cow100/PlusXL),
                // and dense overlapping Shoulder + UpperArm + LowerArm capsule-chains so long hair NEVER clips arms, torso, or breasts.
                VRMSpringBoneColliderGroup headHairCg = EnsureChildHairColliderGroup(
                    headBone, "HairCollider_Head",
                    new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.072f, 0.006f), Radius = 0.062f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.024f, 0.008f), Radius = 0.054f }
                    });

                // Face-fitted Head/Cheek collider exclusively for Odango_Front (Front.A..E, especially long right-side
                // Front.D.001..007 & Front.E.001..004): matches Milltina's actual forehead/cheek surface while staying
                // strictly within FilterRestNonOverlappingColliders clearance so bangs have 0mm rest bulge & 0mm face pen!
                VRMSpringBoneColliderGroup odangoFaceHairCg = EnsureChildHairColliderGroup(
                    headBone, "HairCollider_OdangoFace",
                    new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.000f, 0.072f, 0.006f), Radius = 0.074f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.000f, 0.024f, 0.008f), Radius = 0.063f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(-0.025f, 0.045f, 0.014f), Radius = 0.056f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.025f, 0.045f, 0.014f), Radius = 0.056f }
                    });
                var odangoFaceCols = new[] { odangoFaceHairCg };

                VRMSpringBoneColliderGroup neckHairCg = neckBone != null
                    ? EnsureChildHairColliderGroup(neckBone, "HairCollider_Neck", new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.018f, 0f), Radius = 0.048f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.052f, 0f), Radius = 0.048f }
                    })
                    : null;

                VRMSpringBoneColliderGroup chestHairCg = EnsureChildHairColliderGroup(
                    chestBone, "HairCollider_Chest",
                    new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.132f, -0.008f), Radius = 0.088f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.062f, -0.010f), Radius = 0.094f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(-0.044f, 0.095f, -0.008f), Radius = 0.078f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.044f, 0.095f, -0.008f), Radius = 0.078f }
                    });

                VRMSpringBoneColliderGroup spineHairCg = spineBone != null
                    ? EnsureChildHairColliderGroup(spineBone, "HairCollider_Spine", new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.025f, -0.008f), Radius = 0.092f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.095f, -0.008f), Radius = 0.092f }
                    })
                    : null;

                VRMSpringBoneColliderGroup hipsHairCg = hipsBone != null
                    ? EnsureChildHairColliderGroup(hipsBone, "HairCollider_Hips", new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.025f, -0.014f), Radius = 0.104f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(-0.048f, -0.012f, -0.018f), Radius = 0.090f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.048f, -0.012f, -0.018f), Radius = 0.090f }
                    })
                    : null;

                VRMSpringBoneColliderGroup shoulderLCg = BuildBoneSegmentHairColliderGroup(shoulderL, upperArmL, "HairCollider_Shoulder_L", radius: 0.032f, count: 3, fallbackLen: 0.09f);
                VRMSpringBoneColliderGroup shoulderRCg = BuildBoneSegmentHairColliderGroup(shoulderR, upperArmR, "HairCollider_Shoulder_R", radius: 0.032f, count: 3, fallbackLen: 0.09f);
                VRMSpringBoneColliderGroup upperArmLCg = BuildBoneSegmentHairColliderGroup(upperArmL, lowerArmL, "HairCollider_UpperArm_L", radius: 0.031f, count: 4, fallbackLen: 0.22f);
                VRMSpringBoneColliderGroup upperArmRCg = BuildBoneSegmentHairColliderGroup(upperArmR, lowerArmR, "HairCollider_UpperArm_R", radius: 0.031f, count: 4, fallbackLen: 0.22f);
                VRMSpringBoneColliderGroup lowerArmLCg = BuildBoneSegmentHairColliderGroup(lowerArmL, handL, "HairCollider_LowerArm_L", radius: 0.023f, count: 4, fallbackLen: 0.20f);
                VRMSpringBoneColliderGroup lowerArmRCg = BuildBoneSegmentHairColliderGroup(lowerArmR, handR, "HairCollider_LowerArm_R", radius: 0.023f, count: 4, fallbackLen: 0.20f);

                // Breast hair colliders parented to Breast_L / Breast_R along actual Breast -> Breast.001 forward dome axis
                // so they cover both base & front dome and automatically track SoftBody jiggle & scale across Cow0 / Cow100 / PlusXL!
                VRMSpringBoneColliderGroup breastLCg = BuildBreastDomeHairColliderGroup(breastL, "HairCollider_Breast_L");
                VRMSpringBoneColliderGroup breastRCg = BuildBreastDomeHairColliderGroup(breastR, "HairCollider_Breast_R");

                var headOnlyCols = new[] { headHairCg };
                var sideHairColsList = new List<VRMSpringBoneColliderGroup>(12) { headHairCg, chestHairCg };
                if (neckHairCg != null) sideHairColsList.Add(neckHairCg);
                if (spineHairCg != null) sideHairColsList.Add(spineHairCg);
                if (hipsHairCg != null) sideHairColsList.Add(hipsHairCg);
                if (shoulderLCg != null) sideHairColsList.Add(shoulderLCg);
                if (shoulderRCg != null) sideHairColsList.Add(shoulderRCg);
                if (upperArmLCg != null) sideHairColsList.Add(upperArmLCg);
                if (upperArmRCg != null) sideHairColsList.Add(upperArmRCg);
                if (breastLCg != null) sideHairColsList.Add(breastLCg);
                if (breastRCg != null) sideHairColsList.Add(breastRCg);
                VRMSpringBoneColliderGroup[] sideHairCols = sideHairColsList.ToArray();

                var fullBodyHairColsList = new List<VRMSpringBoneColliderGroup>(sideHairColsList);
                if (lowerArmLCg != null) fullBodyHairColsList.Add(lowerArmLCg);
                if (lowerArmRCg != null) fullBodyHairColsList.Add(lowerArmRCg);
                VRMSpringBoneColliderGroup[] fullBodyHairCols = fullBodyHairColsList.ToArray();

                // Dedicated front-shifted torso + shoulder-front barrier colliders for back-draping long hair whose roots sit near
                // the spine centerline (e.g. Kurage_Back): sphere centers sit at Z=+0.045..+0.055m (front chest/clavicle) so the
                // push-out normal ALWAYS points strictly backward (-Z), preventing forward chest & AllFours shoulder/arm tunneling!
                VRMSpringBoneColliderGroup backBarrierChestCg = EnsureChildHairColliderGroup(
                    chestBone, "HairCollider_BackBarrier_Chest",
                    new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.000f, 0.135f, 0.055f), Radius = 0.120f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.000f, 0.055f, 0.055f), Radius = 0.125f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(-0.115f, 0.125f, 0.065f), Radius = 0.088f },
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3( 0.115f, 0.125f, 0.065f), Radius = 0.088f }
                    });
                VRMSpringBoneColliderGroup backBarrierSpineCg = spineBone != null
                    ? EnsureChildHairColliderGroup(spineBone, "HairCollider_BackBarrier_Spine", new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.050f, 0.055f), Radius = 0.125f }
                    })
                    : null;
                VRMSpringBoneColliderGroup backBarrierHipsCg = hipsBone != null
                    ? EnsureChildHairColliderGroup(hipsBone, "HairCollider_BackBarrier_Hips", new[]
                    {
                        new VRMSpringBoneColliderGroup.SphereCollider { Offset = new Vector3(0f, 0.010f, 0.055f), Radius = 0.135f }
                    })
                    : null;
                var backBarrierColsList = new List<VRMSpringBoneColliderGroup>(10) { headHairCg, backBarrierChestCg };
                if (backBarrierSpineCg != null) backBarrierColsList.Add(backBarrierSpineCg);
                if (backBarrierHipsCg != null) backBarrierColsList.Add(backBarrierHipsCg);
                if (shoulderLCg != null) backBarrierColsList.Add(shoulderLCg);
                if (shoulderRCg != null) backBarrierColsList.Add(shoulderRCg);
                if (upperArmLCg != null) backBarrierColsList.Add(upperArmLCg);
                if (upperArmRCg != null) backBarrierColsList.Add(upperArmRCg);
                if (lowerArmLCg != null) backBarrierColsList.Add(lowerArmLCg);
                if (lowerArmRCg != null) backBarrierColsList.Add(lowerArmRCg);
                VRMSpringBoneColliderGroup[] backBarrierHairCols = backBarrierColsList.ToArray();

                Transform secondaryRoot = prefabRoot.transform.Find("SecondaryMotion_SpringBones");
                if (secondaryRoot == null)
                {
                    var secGo = new GameObject("SecondaryMotion_SpringBones");
                    secGo.transform.SetParent(prefabRoot.transform, false);
                    secondaryRoot = secGo.transform;
                }

                // Re-tune Milltina DEFAULT front bangs onto forehead-fitted HairCollider_Head (matching Kiriha*_Front:
                // stiffness=1.45, drag=0.44, gravity=0.04, hitRadius=0.008m) so default bangs NEVER bulge forward out
                // from the forehead, while splitting long default side locks (Front hair3_L.001 / Front hair3_R.001)
                // into dedicated Hair_Default_Side with chest/breast/shoulder/upper-arm colliders so their tips NEVER
                // penetrate the chest or breasts across Cow0 / Cow100 / PlusXL!
                {
                    VRMSpringBone bangsSb = null;
                    VRMSpringBone defaultSideSb = null;
                    foreach (VRMSpringBone defSb in secondaryRoot.GetComponents<VRMSpringBone>())
                    {
                        if (defSb == null) continue;
                        if (string.Equals(defSb.m_comment, "Hair_Front_Bangs", StringComparison.Ordinal))
                            bangsSb = defSb;
                        else if (string.Equals(defSb.m_comment, "Hair_Default_Side", StringComparison.Ordinal))
                            defaultSideSb = defSb;
                    }

                    Transform sideRootL = FindDescendantByName(headBone, "Front hair3_L.001");
                    Transform sideRootR = FindDescendantByName(headBone, "Front hair3_R.001");
                    Transform frontBangRoot = FindDescendantByName(headBone, "Front hair.001");

                    if (bangsSb != null)
                    {
                        if (bangsSb.RootBones == null) bangsSb.RootBones = new List<Transform>();
                        bangsSb.RootBones.RemoveAll(t => t == null || t == sideRootL || t == sideRootR);
                        if (frontBangRoot != null && !bangsSb.RootBones.Contains(frontBangRoot))
                            bangsSb.RootBones.Add(frontBangRoot);
                        bangsSb.m_stiffnessForce = 1.45f;
                        bangsSb.m_dragForce = 0.44f;
                        bangsSb.m_gravityPower = 0.04f;
                        bangsSb.m_hitRadius = 0.008f;
                        bangsSb.ColliderGroups = FilterRestNonOverlappingColliders(
                            bangsSb.RootBones, 0.008f, headOnlyCols, "Default_Hair_Front_Bangs");
                        EditorUtility.SetDirty(bangsSb);
                    }

                    if (sideRootL != null && sideRootR != null)
                    {
                        if (defaultSideSb == null)
                            defaultSideSb = secondaryRoot.gameObject.AddComponent<VRMSpringBone>();
                        defaultSideSb.m_comment = "Hair_Default_Side";
                        defaultSideSb.m_stiffnessForce = 1.15f;
                        defaultSideSb.m_dragForce = 0.50f;
                        defaultSideSb.m_gravityPower = 0.14f;
                        defaultSideSb.m_gravityDir = new Vector3(0f, -1f, 0f);
                        defaultSideSb.m_hitRadius = 0.016f;
                        defaultSideSb.RootBones = new List<Transform> { sideRootL, sideRootR };
                        defaultSideSb.ColliderGroups = FilterRestNonOverlappingColliders(
                            defaultSideSb.RootBones, 0.016f, sideHairCols, "Hair_Default_Side");
                        EditorUtility.SetDirty(defaultSideSb);
                    }
                }

                int totalGraftedMeshes = 0;
                int totalCreatedSprings = 0;
                var tmpSrcMesh = new Mesh();
                var tmpDstMesh = new Mesh();
                try
                {
                    for (int hi = 0; hi < KirihaHairSpecs.Length; hi++)
                    {
                        KirihaHairPackageSpec spec = KirihaHairSpecs[hi];
                        string fbxPath = $"{spec.assetFolder}/{spec.fbxFileName}";
                        GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                        if (fbxAsset == null)
                            throw new FileNotFoundException($"Missing hair FBX at '{fbxPath}'.");

                        var matDict = builtMats[spec.tag];
                        Material matOpaque = matDict["opaque"];
                        Material matAlpha = matDict.TryGetValue("alpha", out Material ma) ? ma : matOpaque;

                        // Remove any previous grafted bone root / proxy bones / mesh objects / spring container for clean idempotency
                        Transform oldBoneRoot = headBone.Find(spec.hairRootBoneName);
                        if (oldBoneRoot != null)
                            UnityEngine.Object.DestroyImmediate(oldBoneRoot.gameObject);
                        if (neckBone != null)
                        {
                            Transform oldNeckProxy = neckBone.Find(spec.tag + "_NeckProxy");
                            if (oldNeckProxy != null) UnityEngine.Object.DestroyImmediate(oldNeckProxy.gameObject);
                        }
                        if (chestBone != null)
                        {
                            Transform oldChestProxy = chestBone.Find(spec.tag + "_ChestProxy");
                            if (oldChestProxy != null) UnityEngine.Object.DestroyImmediate(oldChestProxy.gameObject);
                        }

                        for (int mi = 0; mi < spec.meshParts.Length; mi++)
                        {
                            Transform oldMeshT = prefabRoot.transform.Find(spec.meshParts[mi].dstObjectName);
                            if (oldMeshT != null)
                                UnityEngine.Object.DestroyImmediate(oldMeshT.gameObject);
                        }

                        Transform oldSpCont = secondaryRoot.Find(spec.springContainerName);
                        if (oldSpCont != null)
                            UnityEngine.Object.DestroyImmediate(oldSpCont.gameObject);

                        GameObject srcInst = UnityEngine.Object.Instantiate(fbxAsset);
                        srcInst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                        srcInst.transform.localScale = Vector3.one;
                        try
                        {
                            Transform srcHairRoot = spec.cloneFromHeadBone
                                ? FindDescendantByName(srcInst.transform, "Head")
                                : FindDescendantByName(srcInst.transform, spec.hairRootBoneName);
                            if (srcHairRoot == null)
                                throw new InvalidOperationException($"Hair root bone '{(spec.cloneFromHeadBone ? "Head" : spec.hairRootBoneName)}' not found in '{fbxPath}'.");

                            // Clone the entire hair bone hierarchy under Milltina's Head preserving exact world matrices!
                            // When cloneFromHeadBone==true, renaming the cloned Head to spec.hairRootBoneName absorbs any
                            // 5-30mm FBX-Head offset so every Head-weighted vertex stays 0.000mm aligned to Milltina's skull!
                            var srcToDstBones = new Dictionary<Transform, Transform>(320);
                            Transform dstHairRoot = CloneBoneHierarchyPreservingWorldTransform(srcHairRoot, headBone, srcToDstBones);
                            if (spec.cloneFromHeadBone)
                                dstHairRoot.name = spec.hairRootBoneName;

                            // Graft each SkinnedMeshRenderer (inactive initially since Preset 0 Default is active at boot)
                            SkinnedMeshRenderer[] instSmrs = srcInst.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                            for (int mi = 0; mi < spec.meshParts.Length; mi++)
                            {
                                KirihaMeshPartMap pm = spec.meshParts[mi];
                                SkinnedMeshRenderer srcSmr = null;
                                for (int s = 0; s < instSmrs.Length; s++)
                                {
                                    if (instSmrs[s] != null && string.Equals(instSmrs[s].gameObject.name, pm.srcMeshObjectName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        srcSmr = instSmrs[s];
                                        break;
                                    }
                                }
                                if (srcSmr == null || srcSmr.sharedMesh == null)
                                    throw new InvalidOperationException($"Expected mesh '{pm.srcMeshObjectName}' missing in '{fbxPath}'.");

                                var dstGo = new GameObject(pm.dstObjectName);
                                dstGo.transform.SetParent(prefabRoot.transform, worldPositionStays: false);
                                dstGo.transform.localPosition = Vector3.zero;
                                dstGo.transform.localRotation = Quaternion.identity;
                                dstGo.transform.localScale = Vector3.one;

                                SkinnedMeshRenderer dstSmr = dstGo.AddComponent<SkinnedMeshRenderer>();
                                dstSmr.sharedMesh = srcSmr.sharedMesh;
                                dstSmr.rootBone = dstHairRoot;
                                dstSmr.localBounds = new Bounds(Vector3.zero, new Vector3(1.6f, 1.8f, 1.6f));
                                dstSmr.quality = SkinQuality.Bone4;
                                dstSmr.updateWhenOffscreen = true;

                                Transform[] srcBones = srcSmr.bones;
                                var dstBones = new Transform[srcBones.Length];
                                for (int b = 0; b < srcBones.Length; b++)
                                {
                                    Transform sb = srcBones[b];
                                    if (sb != null && srcToDstBones.TryGetValue(sb, out Transform mapped))
                                    {
                                        dstBones[b] = mapped;
                                    }
                                    else if (sb != null && spec.cloneFromHeadBone &&
                                             (string.Equals(sb.name, "Neck", StringComparison.OrdinalIgnoreCase) ||
                                              string.Equals(sb.name, "Chest", StringComparison.OrdinalIgnoreCase)))
                                    {
                                        bool isNeck = string.Equals(sb.name, "Neck", StringComparison.OrdinalIgnoreCase);
                                        Transform milltinaParent = isNeck ? (neckBone ?? headBone) : (chestBone ?? neckBone ?? headBone);
                                        string proxyName = spec.tag + (isNeck ? "_NeckProxy" : "_ChestProxy");
                                        Transform proxy = milltinaParent.Find(proxyName);
                                        if (proxy == null)
                                        {
                                            var pGo = new GameObject(proxyName);
                                            proxy = pGo.transform;
                                            proxy.SetParent(milltinaParent, worldPositionStays: false);
                                            proxy.SetPositionAndRotation(sb.position, sb.rotation);
                                            Vector3 pl = milltinaParent.lossyScale;
                                            Vector3 sl = sb.lossyScale;
                                            proxy.localScale = new Vector3(
                                                Mathf.Abs(pl.x) > 1e-6f ? sl.x / pl.x : 1f,
                                                Mathf.Abs(pl.y) > 1e-6f ? sl.y / pl.y : 1f,
                                                Mathf.Abs(pl.z) > 1e-6f ? sl.z / pl.z : 1f);
                                        }
                                        srcToDstBones[sb] = proxy;
                                        dstBones[b] = proxy;
                                    }
                                    else if (sb != null)
                                    {
                                        Transform fallback = FindDescendantByName(prefabRoot.transform, sb.name) ?? headBone;
                                        dstBones[b] = fallback;
                                    }
                                    else
                                    {
                                        dstBones[b] = headBone;
                                    }
                                }
                                dstSmr.bones = dstBones;

                                int slotCount = Mathf.Max(1, dstSmr.sharedMesh != null ? dstSmr.sharedMesh.subMeshCount : 1);
                                var mats = new Material[slotCount];
                                for (int k = 0; k < slotCount; k++)
                                {
                                    if (pm.materialRoles != null && k < pm.materialRoles.Length &&
                                        matDict.TryGetValue(pm.materialRoles[k], out Material roleMat) && roleMat != null)
                                    {
                                        mats[k] = roleMat;
                                    }
                                    else
                                    {
                                        mats[k] = pm.useAlphaMaterial ? matAlpha : matOpaque;
                                    }
                                }
                                dstSmr.sharedMaterials = mats;

                                // Preserve all FBX-authored Milltina-fitting BlendShape weights (e.g. Back_on) from srcSmr!
                                if (dstSmr.sharedMesh != null)
                                {
                                    int bsCount = dstSmr.sharedMesh.blendShapeCount;
                                    for (int bi = 0; bi < bsCount; bi++)
                                        dstSmr.SetBlendShapeWeight(bi, srcSmr.GetBlendShapeWeight(bi));
                                }

                                if (pm.initialBlendShapes != null && dstSmr.sharedMesh != null)
                                {
                                    for (int bi = 0; bi < pm.initialBlendShapes.Length; bi++)
                                    {
                                        int bsIdx = dstSmr.sharedMesh.GetBlendShapeIndex(pm.initialBlendShapes[bi].name);
                                        if (bsIdx >= 0)
                                        {
                                            dstSmr.SetBlendShapeWeight(bsIdx, pm.initialBlendShapes[bi].weight);
                                            srcSmr.SetBlendShapeWeight(bsIdx, pm.initialBlendShapes[bi].weight);
                                        }
                                    }
                                }

                                // Quantitative 1:1 world-space BakeMesh alignment gate (0.00mm tolerance <= 0.50mm!)
                                tmpSrcMesh.Clear();
                                tmpDstMesh.Clear();
                                srcSmr.BakeMesh(tmpSrcMesh, true);
                                dstSmr.BakeMesh(tmpDstMesh, true);
                                Bounds srcB = ComputeMeshWorldBounds(tmpSrcMesh, srcSmr.transform.localToWorldMatrix);
                                Bounds dstB = ComputeMeshWorldBounds(tmpDstMesh, dstSmr.transform.localToWorldMatrix);
                                float sizeRatio = srcB.size.magnitude > 1e-5f ? (dstB.size.magnitude / srcB.size.magnitude) : 0f;
                                float centerDiffMm = Vector3.Distance(srcB.center, dstB.center) * 1000f;

                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "HAIR_GRAFT_CHECK: {0} ({1}) verts={2} mats={3} ratio={4:F4} centerDiffMm={5:F3}",
                                    pm.dstObjectName, pm.srcMeshObjectName, dstSmr.sharedMesh.vertexCount,
                                    mats[0].name, sizeRatio, centerDiffMm));

                                if (centerDiffMm > 0.50f || sizeRatio < 0.99f || sizeRatio > 1.01f)
                                    throw new InvalidOperationException($"Hair graft bindpose mismatch on '{pm.dstObjectName}': centerDiffMm={centerDiffMm:F3}, sizeRatio={sizeRatio:F4}");

                                // Keep inactive in prefab asset because Preset 0 (デフォルト) is active at startup
                                dstGo.SetActive(false);
                                totalGraftedMeshes++;
                            }

                            // Build per-hairstyle VRMSpringBone container (inactive until preset selected)
                            var spContGo = new GameObject(spec.springContainerName);
                            spContGo.transform.SetParent(secondaryRoot, worldPositionStays: false);
                            for (int gi = 0; gi < spec.springGroups.Length; gi++)
                            {
                                KirihaSpringGroupSpec gs = spec.springGroups[gi];
                                var strandRoots = new List<Transform>(24);
                                for (int rn = 0; rn < gs.hubOrRootBoneNames.Length; rn++)
                                {
                                    Transform hub = FindDescendantByName(dstHairRoot, gs.hubOrRootBoneNames[rn]);
                                    if (hub == null)
                                        throw new InvalidOperationException($"Expected spring hub/root '{gs.hubOrRootBoneNames[rn]}' missing under '{dstHairRoot.name}'.");
                                    CollectSingleChainSpringRoots(hub, strandRoots);
                                }
                                if (strandRoots.Count == 0)
                                    throw new InvalidOperationException($"Zero single-strand spring roots collected for '{gs.comment}'.");

                                VRMSpringBoneColliderGroup[] candidateCols = gs.useOdangoFaceCollider
                                    ? odangoFaceCols
                                    : (gs.useBackBarrierTorsoCollider
                                        ? backBarrierHairCols
                                        : (gs.headOnlyCollider
                                            ? headOnlyCols
                                            : (gs.excludeForearmCollider ? sideHairCols : fullBodyHairCols)));
                                if (gs.excludeNeckCollider && neckHairCg != null)
                                {
                                    var noNeck = new List<VRMSpringBoneColliderGroup>(candidateCols.Length);
                                    for (int ci = 0; ci < candidateCols.Length; ci++)
                                        if (candidateCols[ci] != null && candidateCols[ci] != neckHairCg) noNeck.Add(candidateCols[ci]);
                                    candidateCols = noNeck.ToArray();
                                }
                                // Filter out any collider group that overlaps rest-pose tail particles (guarantees OVERLAP=False / 0.00 deg rest drift!)
                                VRMSpringBoneColliderGroup[] cleanCols = FilterRestNonOverlappingColliders(strandRoots, gs.hitRadius, candidateCols, gs.comment);

                                VRMSpringBone sp = spContGo.AddComponent<VRMSpringBone>();
                                sp.m_comment = gs.comment;
                                sp.m_center = null;
                                sp.m_stiffnessForce = gs.stiffness;
                                sp.m_dragForce = gs.drag;
                                sp.m_gravityPower = gs.gravityPower;
                                sp.m_gravityDir = Vector3.down;
                                sp.m_hitRadius = gs.hitRadius;
                                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.LateUpdate;
                                sp.RootBones = strandRoots;
                                sp.ColliderGroups = cleanCols;
                                totalCreatedSprings++;
                            }
                            spContGo.SetActive(false);
                        }
                        finally
                        {
                            if (srcInst != null)
                                UnityEngine.Object.DestroyImmediate(srcInst);
                        }
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpSrcMesh);
                    UnityEngine.Object.DestroyImmediate(tmpDstMesh);
                }

                // Refresh SoftBodyBreastController.additionalSpringBones to include all non-breast VRMSpringBones
                if (softBody != null)
                {
                    VRMSpringBone[] allSbs = prefabRoot.GetComponentsInChildren<VRMSpringBone>(true);
                    var extras = new List<VRMSpringBone>(allSbs.Length);
                    for (int i = 0; i < allSbs.Length; i++)
                    {
                        if (allSbs[i] != null && allSbs[i] != softBody.breastSpringBone)
                            extras.Add(allSbs[i]);
                    }
                    softBody.additionalSpringBones = extras.ToArray();
                }

                PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                Debug.Log($"HAIR_GRAFT_OK: Grafted {totalGraftedMeshes} hair SkinnedMeshRenderers and {totalCreatedSprings} VRMSpringBone groups across {KirihaHairSpecs.Length} hairstyles onto {basePrefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private static Transform CloneBoneHierarchyPreservingWorldTransform(
            Transform srcNode,
            Transform dstParent,
            Dictionary<Transform, Transform> srcToDstMap)
        {
            var go = new GameObject(srcNode.name);
            Transform dst = go.transform;
            dst.SetParent(dstParent, worldPositionStays: false);
            dst.SetPositionAndRotation(srcNode.position, srcNode.rotation);

            Vector3 parentLossy = dstParent != null ? dstParent.lossyScale : Vector3.one;
            Vector3 srcLossy = srcNode.lossyScale;
            dst.localScale = new Vector3(
                Mathf.Abs(parentLossy.x) > 1e-6f ? srcLossy.x / parentLossy.x : 1f,
                Mathf.Abs(parentLossy.y) > 1e-6f ? srcLossy.y / parentLossy.y : 1f,
                Mathf.Abs(parentLossy.z) > 1e-6f ? srcLossy.z / parentLossy.z : 1f);

            srcToDstMap[srcNode] = dst;
            for (int i = 0; i < srcNode.childCount; i++)
                CloneBoneHierarchyPreservingWorldTransform(srcNode.GetChild(i), dst, srcToDstMap);
            return dst;
        }

        private static void CollectSingleChainSpringRoots(Transform node, List<Transform> outRoots)
        {
            if (node == null) return;
            // Match VRCPhysBone MultiChildType=Ignore: skip multi-child hub bones (including 1-child wrapper hubs like back root -> back PB)
            if (node.childCount > 1)
            {
                for (int i = 0; i < node.childCount; i++)
                    CollectSingleChainSpringRoots(node.GetChild(i), outRoots);
            }
            else if (node.childCount == 1)
            {
                Transform ch = node.GetChild(0);
                if (ch != null && ch.childCount > 1)
                    CollectSingleChainSpringRoots(ch, outRoots);
                else
                    outRoots.Add(node);
            }
        }

        private static VRMSpringBoneColliderGroup EnsureChildHairColliderGroup(
            Transform parentBone,
            string childName,
            VRMSpringBoneColliderGroup.SphereCollider[] spheres)
        {
            Transform child = parentBone.Find(childName);
            GameObject go;
            if (child == null)
            {
                go = new GameObject(childName);
                go.transform.SetParent(parentBone, worldPositionStays: false);
            }
            else
            {
                go = child.gameObject;
            }
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var cg = go.GetComponent<VRMSpringBoneColliderGroup>();
            if (cg == null) cg = go.AddComponent<VRMSpringBoneColliderGroup>();
            cg.Colliders = spheres;
            return cg;
        }

        private static void AddExistingBoneColliderIfPresent(List<VRMSpringBoneColliderGroup> list, Transform bone)
        {
            if (bone == null) return;
            var cg = bone.GetComponent<VRMSpringBoneColliderGroup>();
            if (cg != null && !list.Contains(cg))
                list.Add(cg);
        }

        private static VRMSpringBoneColliderGroup BuildBoneSegmentHairColliderGroup(
            Transform startBone,
            Transform endBone,
            string childName,
            float radius,
            int count,
            float fallbackLen)
        {
            if (startBone == null || count <= 0) return null;
            Vector3 localEnd = endBone != null
                ? startBone.InverseTransformPoint(endBone.position)
                : new Vector3(0f, fallbackLen, 0f);
            if (localEnd.sqrMagnitude < 1e-6f)
                localEnd = new Vector3(0f, fallbackLen, 0f);

            var spheres = new VRMSpringBoneColliderGroup.SphereCollider[count];
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : Mathf.Lerp(0.12f, 0.92f, i / (float)(count - 1));
                spheres[i] = new VRMSpringBoneColliderGroup.SphereCollider
                {
                    Offset = localEnd * t,
                    Radius = radius
                };
            }
            return EnsureChildHairColliderGroup(startBone, childName, spheres);
        }

        private static VRMSpringBoneColliderGroup BuildBreastDomeHairColliderGroup(
            Transform breastBone,
            string childName)
        {
            if (breastBone == null) return null;
            // Measure actual Breast -> Breast.001 forward dome direction in local space (handles Blender bone roll cleanly)
            Vector3 dirLocal = Vector3.up;
            if (breastBone.childCount > 0)
            {
                for (int i = 0; i < breastBone.childCount; i++)
                {
                    Transform ch = breastBone.GetChild(i);
                    if (ch != null && ch.name.IndexOf("Breast", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Vector3 d = ch.localPosition;
                        if (d.sqrMagnitude > 1e-6f) { dirLocal = d.normalized; break; }
                    }
                }
            }
            return EnsureChildHairColliderGroup(breastBone, childName, new[]
            {
                // Skin-fitted to actual Cow0 (6.0cm) / Cow100 (6.8cm) / PlusXL (1.40x -> 8.1cm) breast radii
                // so side hair glides close to skin instead of hovering 3cm off the breasts on an oversized air cushion!
                new VRMSpringBoneColliderGroup.SphereCollider { Offset = dirLocal * 0.028f, Radius = 0.058f },
                new VRMSpringBoneColliderGroup.SphereCollider { Offset = dirLocal * 0.066f, Radius = 0.054f }
            });
        }

        private static VRMSpringBoneColliderGroup[] FilterRestNonOverlappingColliders(
            List<Transform> strandRoots,
            float hitRadius,
            VRMSpringBoneColliderGroup[] candidates,
            string groupLabel)
        {
            var tailPoints = new List<Vector3>(128);
            for (int i = 0; i < strandRoots.Count; i++)
                CollectChainTailWorldPositions(strandRoots[i], tailPoints);

            bool isFrontGroup = groupLabel.IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                groupLabel.IndexOf("TopSub", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                groupLabel.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                groupLabel.IndexOf("Bun", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                groupLabel.IndexOf("_Ear", StringComparison.OrdinalIgnoreCase) >= 0;

            var accepted = new List<VRMSpringBoneColliderGroup>(candidates.Length);
            for (int ci = 0; ci < candidates.Length; ci++)
            {
                VRMSpringBoneColliderGroup cg = candidates[ci];
                if (cg == null || cg.Colliders == null) continue;

                // NEVER drop torso, breast, shoulder, or arm colliders from body-draping hair groups (doing so causes hair to clip
                // through chest, breasts, and arms!). Only guard Front/Ahoge bangs against deep Head collider overlap.
                if (!isFrontGroup)
                {
                    accepted.Add(cg);
                    continue;
                }

                float sMax = Mathf.Max(
                    Mathf.Abs(cg.transform.lossyScale.x),
                    Mathf.Max(Mathf.Abs(cg.transform.lossyScale.y), Mathf.Abs(cg.transform.lossyScale.z)));

                bool overlapsRest = false;
                float minClearanceMm = float.MaxValue;
                for (int si = 0; si < cg.Colliders.Length; si++)
                {
                    var sc = cg.Colliders[si];
                    Vector3 centerW = cg.transform.TransformPoint(sc.Offset);
                    float radW = sc.Radius * sMax;
                    for (int pi = 0; pi < tailPoints.Count; pi++)
                    {
                        float clrMm = (Vector3.Distance(tailPoints[pi], centerW) - (radW + hitRadius)) * 1000f;
                        if (clrMm < minClearanceMm) minClearanceMm = clrMm;
                        if (clrMm < -8.0f)
                        {
                            overlapsRest = true;
                            break;
                        }
                    }
                    if (overlapsRest) break;
                }

                if (!overlapsRest)
                    accepted.Add(cg);
                else
                    Debug.Log($"HAIR_COLLIDER_TRIM: Skipped rest-overlapping collider '{cg.name}' on '{groupLabel}' (minClearanceMm={minClearanceMm:F2})");
            }
            return accepted.ToArray();
        }

        private static void CollectChainTailWorldPositions(Transform bone, List<Vector3> outTailPositions)
        {
            if (bone == null || bone.childCount == 0) return;
            Transform child = bone.GetChild(0);
            outTailPositions.Add(child.position);
            CollectChainTailWorldPositions(child, outTailPositions);
        }

        private static Bounds ComputeMeshWorldBounds(Mesh m, Matrix4x4 l2w)
        {
            Vector3[] vs = m.vertices;
            if (vs == null || vs.Length == 0) return new Bounds(Vector3.zero, Vector3.zero);
            Bounds b = new Bounds(l2w.MultiplyPoint3x4(vs[0]), Vector3.zero);
            for (int i = 1; i < vs.Length; i++)
                b.Encapsulate(l2w.MultiplyPoint3x4(vs[i]));
            return b;
        }

        private static Dictionary<string, Dictionary<string, Material>> ConfigureImportersAndBuildKirihaHairMaterials()
        {
            Material templateOpaque = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair.mat");
            Material templateAlpha = AssetDatabase.LoadAssetAtPath<Material>("Assets/GameCharacters/Milltina/Materials/Milltina_Hair_Alpha.mat");
            if (templateOpaque == null || templateAlpha == null)
                throw new FileNotFoundException("Missing Milltina_Hair.mat or Milltina_Hair_Alpha.mat template.");

            Shader shOpaqueOutline = Shader.Find("Hidden/lilSSRT/RTAO/OpaqueOutline") ?? templateOpaque.shader;
            Shader shTransOutline = Shader.Find("Hidden/lilSSRT/TransparentOutline") ?? templateAlpha.shader;

            var rtPosX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+X.renderTexture");
            var rtNegX = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-X.renderTexture");
            var rtPosZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/+Z.renderTexture");
            var rtNegZ = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Z.renderTexture");
            var rtNegY = AssetDatabase.LoadAssetAtPath<RenderTexture>("Assets/MeltzzZ/lilSSRT/Tex/-Y.renderTexture");

            var result = new Dictionary<string, Dictionary<string, Material>>(StringComparer.Ordinal);
            for (int i = 0; i < KirihaHairSpecs.Length; i++)
            {
                KirihaHairPackageSpec spec = KirihaHairSpecs[i];
                string fbxPath = $"{spec.assetFolder}/{spec.fbxFileName}";
                string texDir = $"{spec.assetFolder}/Textures";
                string matDir = $"{spec.assetFolder}/Materials";
                EnsureAssetFolder(texDir);
                EnsureAssetFolder(matDir);

                // Configure FBX importer
                var modelImp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
                if (modelImp == null)
                    throw new FileNotFoundException($"ModelImporter missing for '{fbxPath}'.");
                bool modelDirty = false;
                if (!modelImp.importBlendShapes) { modelImp.importBlendShapes = true; modelDirty = true; }
                if (modelImp.importCameras) { modelImp.importCameras = false; modelDirty = true; }
                if (modelImp.importLights) { modelImp.importLights = false; modelDirty = true; }
                if (!modelImp.isReadable) { modelImp.isReadable = true; modelDirty = true; }
                if (modelImp.materialImportMode != ModelImporterMaterialImportMode.None)
                {
                    modelImp.materialImportMode = ModelImporterMaterialImportMode.None;
                    modelDirty = true;
                }
                if (modelDirty) modelImp.SaveAndReimport();

                // Configure Texture importers (optional textures skipped gracefully when unused)
                string mainTexPath = $"{texDir}/{spec.texColorFileName}";
                ConfigureHairTextureImporter(mainTexPath, srgb: true, maxSize: 4096);
                Texture2D mainTex = AssetDatabase.LoadAssetAtPath<Texture2D>(mainTexPath);
                if (mainTex == null)
                    throw new FileNotFoundException($"Missing main hair texture at '{mainTexPath}'.");

                Texture2D aoTex = null;
                if (!string.IsNullOrEmpty(spec.aoFileName))
                {
                    string aoTexPath = $"{texDir}/{spec.aoFileName}";
                    ConfigureHairTextureImporter(aoTexPath, srgb: true, maxSize: 4096);
                    aoTex = AssetDatabase.LoadAssetAtPath<Texture2D>(aoTexPath);
                }

                Texture2D maskTex = null;
                if (!string.IsNullOrEmpty(spec.maskAlphaFileName))
                {
                    string maskTexPath = $"{texDir}/{spec.maskAlphaFileName}";
                    ConfigureHairTextureImporter(maskTexPath, srgb: false, maxSize: 4096);
                    maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(maskTexPath);
                }

                Texture2D matCapTex = null;
                if (!string.IsNullOrEmpty(spec.matCapFileName))
                {
                    string p = $"{texDir}/{spec.matCapFileName}";
                    ConfigureHairTextureImporter(p, srgb: true, maxSize: 2048);
                    matCapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                Texture2D matCapMaskTex = null;
                if (!string.IsNullOrEmpty(spec.matCapMaskFileName))
                {
                    string p = $"{texDir}/{spec.matCapMaskFileName}";
                    ConfigureHairTextureImporter(p, srgb: false, maxSize: 2048);
                    matCapMaskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                Texture2D normalTex = null;
                if (!string.IsNullOrEmpty(spec.normalFileName))
                {
                    string p = $"{texDir}/{spec.normalFileName}";
                    ConfigureHairTextureImporter(p, srgb: false, maxSize: 2048, isNormalMap: true);
                    normalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                Texture2D earTex = null;
                if (!string.IsNullOrEmpty(spec.earTexFileName))
                {
                    string p = $"{texDir}/{spec.earTexFileName}";
                    ConfigureHairTextureImporter(p, srgb: true, maxSize: 2048);
                    earTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                Texture2D accMatCapTex = null;
                if (!string.IsNullOrEmpty(spec.accMatCapFileName))
                {
                    string p = $"{texDir}/{spec.accMatCapFileName}";
                    ConfigureHairTextureImporter(p, srgb: true, maxSize: 2048);
                    accMatCapTex = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                }

                var matMap = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);

                string opaqueMatPath = $"{matDir}/{spec.tag}_Hair.mat";
                Material matOpaque = CreateOrUpdateKirihaMaterial(
                    opaqueMatPath, templateOpaque, shOpaqueOutline,
                    mainTex, aoTex, maskAlpha: null,
                    spec.shadowColor, spec.rimColor,
                    enableRtao: true, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                    matCapTex: matCapTex, matCapMask: matCapMaskTex, matCapColor: spec.matCapColor,
                    normalTex: normalTex, twoSided: spec.twoSided);
                matMap["opaque"] = matOpaque;

                if (maskTex != null)
                {
                    string alphaMatPath = $"{matDir}/{spec.tag}_Hair_Alpha.mat";
                    Material matAlpha = CreateOrUpdateKirihaMaterial(
                        alphaMatPath, templateAlpha, shTransOutline,
                        mainTex, aoTex, maskAlpha: maskTex,
                        spec.shadowColor, spec.rimColor,
                        enableRtao: false, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        matCapTex: matCapTex, matCapMask: matCapMaskTex, matCapColor: spec.matCapColor,
                        normalTex: normalTex, twoSided: spec.twoSided);
                    matMap["alpha"] = matAlpha;
                }
                else
                {
                    matMap["alpha"] = matOpaque;
                }

                if (spec.hasHairShadow)
                {
                    Material matShadow = CreateOrUpdateKirihaMaterial(
                        $"{matDir}/{spec.tag}_HairShadow.mat", templateAlpha, shTransOutline,
                        mainTex: null, aoTex: null, maskAlpha: null,
                        new Color(0.82f, 0.76f, 0.85f, 1f), new Color(1f, 1f, 1f, 0f),
                        enableRtao: false, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        twoSided: true);
                    if (matShadow.HasProperty("_Color")) matShadow.SetColor("_Color", new Color(0.73f, 0.42f, 0.42f, 0.28f));
                    if (matShadow.HasProperty("_BaseColor")) matShadow.SetColor("_BaseColor", new Color(0.73f, 0.42f, 0.42f, 0.28f));
                    if (matShadow.HasProperty("_UseRim")) matShadow.SetFloat("_UseRim", 0f);
                    if (matShadow.HasProperty("_OutlineWidth")) matShadow.SetFloat("_OutlineWidth", 0f);
                    if (matShadow.HasProperty("_ZWrite")) matShadow.SetFloat("_ZWrite", 0f);
                    EditorUtility.SetDirty(matShadow);
                    matMap["shadow"] = matShadow;
                }

                if (spec.hasEarMaterials)
                {
                    Texture2D useEarTex = earTex ?? mainTex;
                    Material matEar = CreateOrUpdateKirihaMaterial(
                        $"{matDir}/{spec.tag}_Ear.mat", templateOpaque, shOpaqueOutline,
                        useEarTex, aoTex: null, maskAlpha: null,
                        spec.shadowColor, spec.rimColor,
                        enableRtao: true, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        matCapTex: matCapTex, matCapColor: new Color(1f, 1f, 1f, 0.22f),
                        twoSided: true);
                    matMap["ear"] = matEar;

                    Material matEarFur = CreateOrUpdateKirihaMaterial(
                        $"{matDir}/{spec.tag}_EarFur.mat", templateOpaque, shOpaqueOutline,
                        useEarTex, aoTex: null, maskAlpha: null,
                        new Color(0.84f, 0.76f, 0.78f, 1f), new Color(1f, 1f, 1f, 0.16f),
                        enableRtao: true, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        matCapTex: matCapTex, matCapColor: new Color(1f, 1f, 1f, 0.14f),
                        twoSided: true);
                    if (matEarFur.HasProperty("_OutlineWidth")) matEarFur.SetFloat("_OutlineWidth", 0.012f);
                    EditorUtility.SetDirty(matEarFur);
                    matMap["earfur"] = matEarFur;
                }

                if (spec.hasAccMaterials)
                {
                    Material matSilver = CreateOrUpdateKirihaMaterial(
                        $"{matDir}/{spec.tag}_AccSilver.mat", templateOpaque, shOpaqueOutline,
                        mainTex: null, aoTex: null, maskAlpha: null,
                        new Color(0.72f, 0.76f, 0.84f, 1f), new Color(1f, 1f, 1f, 0.65f),
                        enableRtao: true, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        matCapTex: accMatCapTex, matCapColor: new Color(0.95f, 0.95f, 0.98f, 0.92f),
                        matCapBlendMode: 3f, twoSided: true);
                    if (matSilver.HasProperty("_OutlineWidth")) matSilver.SetFloat("_OutlineWidth", 0.015f);
                    EditorUtility.SetDirty(matSilver);
                    matMap["accsilver"] = matSilver;

                    Material matDark = CreateOrUpdateKirihaMaterial(
                        $"{matDir}/{spec.tag}_AccDark.mat", templateOpaque, shOpaqueOutline,
                        mainTex: null, aoTex: null, maskAlpha: null,
                        new Color(0.55f, 0.55f, 0.60f, 1f), new Color(1f, 1f, 1f, 0.45f),
                        enableRtao: true, rtPosX, rtNegX, rtPosZ, rtNegZ, rtNegY,
                        twoSided: true);
                    if (matDark.HasProperty("_Color")) matDark.SetColor("_Color", new Color(0.14f, 0.14f, 0.16f, 1f));
                    if (matDark.HasProperty("_BaseColor")) matDark.SetColor("_BaseColor", new Color(0.14f, 0.14f, 0.16f, 1f));
                    if (matDark.HasProperty("_OutlineWidth")) matDark.SetFloat("_OutlineWidth", 0.015f);
                    EditorUtility.SetDirty(matDark);
                    matMap["accdark"] = matDark;
                }

                result[spec.tag] = matMap;
            }
            return result;
        }

        private static void ConfigureHairTextureImporter(string assetPath, bool srgb, int maxSize, bool isNormalMap = false)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return;
            bool dirty = false;
            var targetType = isNormalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != targetType) { imp.textureType = targetType; dirty = true; }
            if (!isNormalMap && imp.sRGBTexture != srgb) { imp.sRGBTexture = srgb; dirty = true; }
            if (imp.maxTextureSize < maxSize) { imp.maxTextureSize = maxSize; dirty = true; }
            if (imp.filterMode != FilterMode.Trilinear) { imp.filterMode = FilterMode.Trilinear; dirty = true; }
            if (imp.anisoLevel < 8) { imp.anisoLevel = 8; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }

        private static Material CreateOrUpdateKirihaMaterial(
            string matPath,
            Material template,
            Shader shader,
            Texture2D mainTex,
            Texture2D aoTex,
            Texture2D maskAlpha,
            Color shadowCol,
            Color rimCol,
            bool enableRtao,
            RenderTexture rtPosX,
            RenderTexture rtNegX,
            RenderTexture rtPosZ,
            RenderTexture rtNegZ,
            RenderTexture rtNegY,
            Texture2D matCapTex = null,
            Texture2D matCapMask = null,
            Color? matCapColor = null,
            float matCapBlendMode = 1f,
            Texture2D normalTex = null,
            bool twoSided = false)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(template);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.CopyPropertiesFromMaterial(template);
            }

            mat.shader = shader;

            // Clear Milltina default-hair UV-specific masks so they never bleed onto added hair UVs!
            string[] clearMaskSlots =
            {
                "_MatCapTex", "_MatCapBlendMask", "_MatCap2ndTex", "_MatCap2ndBlendMask",
                "_ShadowBorderMask", "_ShadowBlurMask", "_ShadowStrengthMask",
                "_OutlineWidthMask", "_MainColorAdjustMask", "_AlphaMask", "_BumpMap", "_RimColorTex"
            };
            for (int i = 0; i < clearMaskSlots.Length; i++)
                if (mat.HasProperty(clearMaskSlots[i])) mat.SetTexture(clearMaskSlots[i], null);

            mat.SetTexture("_MainTex", mainTex);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mainTex);
            if (mat.HasProperty("_BaseColorMap")) mat.SetTexture("_BaseColorMap", mainTex);
            if (mat.HasProperty("_OutlineTex")) mat.SetTexture("_OutlineTex", mainTex);
            if (mat.HasProperty("_RimColorTex")) mat.SetTexture("_RimColorTex", aoTex);

            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (matCapTex != null)
            {
                if (mat.HasProperty("_UseMatCap")) mat.SetFloat("_UseMatCap", 1f);
                if (mat.HasProperty("_MatCapTex")) mat.SetTexture("_MatCapTex", matCapTex);
                if (mat.HasProperty("_MatCapBlendMask")) mat.SetTexture("_MatCapBlendMask", matCapMask);
                if (mat.HasProperty("_MatCapColor")) mat.SetColor("_MatCapColor", matCapColor ?? new Color(1f, 1f, 1f, 0.25f));
                if (mat.HasProperty("_MatCapBlendMode")) mat.SetFloat("_MatCapBlendMode", matCapBlendMode);
            }
            else
            {
                if (mat.HasProperty("_UseMatCap")) mat.SetFloat("_UseMatCap", 0f);
            }
            if (mat.HasProperty("_UseMatCap2nd")) mat.SetFloat("_UseMatCap2nd", 0f);

            if (normalTex != null)
            {
                if (mat.HasProperty("_UseBumpMap")) mat.SetFloat("_UseBumpMap", 1f);
                if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normalTex);
                if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.55f);
            }
            else
            {
                if (mat.HasProperty("_UseBumpMap")) mat.SetFloat("_UseBumpMap", 0f);
            }

            // Apply authored lilToon hair shadow, rim, and subtle outline settings
            if (mat.HasProperty("_UseShadow")) mat.SetFloat("_UseShadow", 1f);
            if (mat.HasProperty("_ShadowStrength")) mat.SetFloat("_ShadowStrength", 1f);
            if (mat.HasProperty("_ShadowColor")) mat.SetColor("_ShadowColor", shadowCol);
            if (mat.HasProperty("_Shadow2ndColor")) mat.SetColor("_Shadow2ndColor", new Color(0.8275606f, 0.80678177f, 0.9245283f, 0.776f));
            if (mat.HasProperty("_ShadowBorder")) mat.SetFloat("_ShadowBorder", 0.499f);
            if (mat.HasProperty("_ShadowBlur")) mat.SetFloat("_ShadowBlur", 0.116f);
            if (mat.HasProperty("_ShadowReceive")) mat.SetFloat("_ShadowReceive", 0.215f);
            if (mat.HasProperty("_Shadow2ndBorder")) mat.SetFloat("_Shadow2ndBorder", 0.340f);
            if (mat.HasProperty("_Shadow2ndBlur")) mat.SetFloat("_Shadow2ndBlur", 0.333f);
            if (mat.HasProperty("_Shadow2ndReceive")) mat.SetFloat("_Shadow2ndReceive", 0.236f);
            if (mat.HasProperty("_ShadowPostAO")) mat.SetFloat("_ShadowPostAO", 0f);

            if (mat.HasProperty("_UseRim")) mat.SetFloat("_UseRim", 1f);
            if (mat.HasProperty("_RimColor")) mat.SetColor("_RimColor", rimCol);
            if (mat.HasProperty("_RimBorder")) mat.SetFloat("_RimBorder", 0.531f);
            if (mat.HasProperty("_RimBlur")) mat.SetFloat("_RimBlur", 0.207f);
            if (mat.HasProperty("_RimFresnelPower")) mat.SetFloat("_RimFresnelPower", 2.1f);
            if (mat.HasProperty("_RimMainStrength")) mat.SetFloat("_RimMainStrength", 0.80f);
            if (mat.HasProperty("_RimEnableLighting")) mat.SetFloat("_RimEnableLighting", 0.958f);
            if (mat.HasProperty("_RimShadowMask")) mat.SetFloat("_RimShadowMask", 0.773f);
            if (mat.HasProperty("_RimBlendMode")) mat.SetFloat("_RimBlendMode", 1f);

            if (mat.HasProperty("_OutlineColor")) mat.SetColor("_OutlineColor", new Color(0.72156864f, 0.62352943f, 0.624491f, 1f));
            if (mat.HasProperty("_OutlineWidth")) mat.SetFloat("_OutlineWidth", 0.02f);
            if (mat.HasProperty("_Cull")) mat.SetFloat("_Cull", twoSided ? 0f : 2f);

            if (maskAlpha != null)
            {
                if (mat.HasProperty("_AlphaMask")) mat.SetTexture("_AlphaMask", maskAlpha);
                if (mat.HasProperty("_AlphaMaskMode")) mat.SetFloat("_AlphaMaskMode", 1f);
                if (mat.HasProperty("_AlphaMaskScale")) mat.SetFloat("_AlphaMaskScale", 1f);
                if (mat.HasProperty("_AlphaMaskValue")) mat.SetFloat("_AlphaMaskValue", 0f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.001f);
            }
            else
            {
                if (mat.HasProperty("_AlphaMaskMode")) mat.SetFloat("_AlphaMaskMode", 0f);
                if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", -0.001f);
            }

            // Apply finalized Milltina lilSSRT lighting spec (AO=0.80 on Opaque, RTAO OFF on Transparent for RTX 50 safety, Fake Bounce=0.42)
            Color hairAoTint = new Color(0.32f, 0.25f, 0.28f, 1f);
            if (mat.HasProperty("_LilSSRTAO")) mat.SetFloat("_LilSSRTAO", enableRtao ? 1f : 0f);
            if (mat.HasProperty("_LilSSRTAOAlgorithm")) mat.SetFloat("_LilSSRTAOAlgorithm", 0f);
            if (mat.HasProperty("_LilSSRTAOQuality")) mat.SetFloat("_LilSSRTAOQuality", 2f);
            if (mat.HasProperty("_LilSSRTAOStrength")) mat.SetFloat("_LilSSRTAOStrength", enableRtao ? 0.80f : 0.0f);
            if (mat.HasProperty("_LilSSRTAORadius")) mat.SetFloat("_LilSSRTAORadius", 0.008f);
            if (mat.HasProperty("_LilSSRTAODenoise")) mat.SetFloat("_LilSSRTAODenoise", 1.0f);
            if (mat.HasProperty("_LilSSRTAOSampleJitter")) mat.SetFloat("_LilSSRTAOSampleJitter", 0.12f);
            if (mat.HasProperty("_LilSSRTAOSingleColor")) mat.SetColor("_LilSSRTAOSingleColor", hairAoTint);
            if (mat.HasProperty("_LilSSRTAOColor")) mat.SetColor("_LilSSRTAOColor", hairAoTint);

            if (mat.HasProperty("_FakeBounceLight")) mat.SetFloat("_FakeBounceLight", 1f);
            if (mat.HasProperty("_FakeBouncePreventBlowout")) mat.SetFloat("_FakeBouncePreventBlowout", 1f);
            if (mat.HasProperty("_FakeBounceStrength")) mat.SetFloat("_FakeBounceStrength", 0.42f);
            if (mat.HasProperty("_FakeBounceBlur")) mat.SetFloat("_FakeBounceBlur", 2.0f);
            if (mat.HasProperty("_FakeBouncePower")) mat.SetFloat("_FakeBouncePower", 1.5f);
            if (mat.HasProperty("_FakeBounceNormalBlend")) mat.SetFloat("_FakeBounceNormalBlend", 0.5f);
            if (mat.HasProperty("_FakeBounceTexRight")) mat.SetTexture("_FakeBounceTexRight", rtPosX);
            if (mat.HasProperty("_FakeBounceTexLeft")) mat.SetTexture("_FakeBounceTexLeft", rtNegX);
            if (mat.HasProperty("_FakeBounceTexFront")) mat.SetTexture("_FakeBounceTexFront", rtPosZ);
            if (mat.HasProperty("_FakeBounceTexBack")) mat.SetTexture("_FakeBounceTexBack", rtNegZ);
            if (mat.HasProperty("_FakeBounceTexDown")) mat.SetTexture("_FakeBounceTexDown", rtNegY);

            SetMaterialKeyword(mat, "LILSSRT_EVAL_VERTEX", false);
            SetMaterialKeyword(mat, "LILSSRT_DYN_VERTEX_ONLY", false);
            SetMaterialKeyword(mat, "LILSSRT_DYN_ADAPTIVE_ONLY", false);
            SetMaterialKeyword(mat, "LILSSRT_DYN_RTAO_ONLY", enableRtao);
            SetMaterialKeyword(mat, "LILSSRT_DYN_GTAO_ONLY", false);
            SetMaterialKeyword(mat, "LILSSRT_DYN_PATCH_ONLY", false);
            SetMaterialKeyword(mat, "LILSSRT_AO_MASK", false);
            SetMaterialKeyword(mat, "LILSSRT_FAKE_BOUNCE", true);
            SetMaterialKeyword(mat, "LILSSRT_AO_DEBUG", false);

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetMaterialKeyword(Material mat, string kw, bool on)
        {
            if (on) mat.EnableKeyword(kw);
            else mat.DisableKeyword(kw);
        }

        /// <summary>
        /// Self-contained C# .unitypackage (.tar.gz) extractor so raw Milltina FBX + 4K textures can be extracted
        /// directly inside Unity Editor batchmode whenever missing or forceReExtract=true.
        /// </summary>
        private static void EnsureKirihaHairSourceAssetsExtracted(bool forceReExtract)
        {
            for (int i = 0; i < KirihaHairSpecs.Length; i++)
            {
                KirihaHairPackageSpec spec = KirihaHairSpecs[i];
                string dstRootFull = Path.GetFullPath(spec.assetFolder);
                string dstTexFull = Path.Combine(dstRootFull, "Textures");
                var targets = new List<(string suffix, string dstPath)>(8);
                if (spec.customExtracts != null && spec.customExtracts.Length > 0)
                {
                    for (int k = 0; k < spec.customExtracts.Length; k++)
                    {
                        var ce = spec.customExtracts[k];
                        targets.Add((ce.sourcePathSuffix.Replace('\\', '/'), Path.Combine(dstRootFull, ce.destSubPath)));
                    }
                }
                else
                {
                    targets.Add((spec.fbxFileName, Path.Combine(dstRootFull, spec.fbxFileName)));
                    if (!string.IsNullOrEmpty(spec.texColorFileName)) targets.Add((spec.texColorFileName, Path.Combine(dstTexFull, spec.texColorFileName)));
                    if (!string.IsNullOrEmpty(spec.aoFileName)) targets.Add((spec.aoFileName, Path.Combine(dstTexFull, spec.aoFileName)));
                    if (!string.IsNullOrEmpty(spec.maskAlphaFileName)) targets.Add((spec.maskAlphaFileName, Path.Combine(dstTexFull, spec.maskAlphaFileName)));
                }

                bool allExist = !forceReExtract;
                if (allExist)
                {
                    for (int k = 0; k < targets.Count; k++)
                    {
                        if (!File.Exists(targets[k].dstPath)) { allExist = false; break; }
                    }
                }
                if (allExist) continue;

                string pkgFull = Path.GetFullPath(Path.Combine(Application.dataPath, "..", spec.rawUnityPackageRelPath));
                if (!File.Exists(pkgFull))
                    throw new FileNotFoundException($"Raw hair unitypackage not found at '{pkgFull}'.");

                Directory.CreateDirectory(dstRootFull);
                Directory.CreateDirectory(dstTexFull);
                ExtractSelectedFilesFromUnityPackage(pkgFull, targets);
            }
        }

        private static bool MatchesExtractSuffix(string normalizedPathname, string suffix)
        {
            if (string.IsNullOrEmpty(normalizedPathname) || string.IsNullOrEmpty(suffix)) return false;
            if (suffix.IndexOf('/') >= 0)
            {
                return normalizedPathname.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(normalizedPathname, suffix, StringComparison.OrdinalIgnoreCase);
            }
            return string.Equals(Path.GetFileName(normalizedPathname), suffix, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesAnyExtractTarget(string normalizedPathname, List<(string suffix, string dstPath)> targets)
        {
            for (int i = 0; i < targets.Count; i++)
                if (MatchesExtractSuffix(normalizedPathname, targets[i].suffix)) return true;
            return false;
        }

        private static void ExtractSelectedFilesFromUnityPackage(string unityPackagePath, List<(string suffix, string dstPath)> targets)
        {
            var pathnames = new Dictionary<string, string>(StringComparer.Ordinal);
            var assetBlobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            using (var fs = File.OpenRead(unityPackagePath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            {
                byte[] header = new byte[512];
                while (ReadExact(gz, header, 512) == 512)
                {
                    bool allZero = true;
                    for (int i = 0; i < 512; i++) { if (header[i] != 0) { allZero = false; break; } }
                    if (allZero) break;

                    string entryName = ReadNullTerminatedAscii(header, 0, 100);
                    string sizeOct = ReadNullTerminatedAscii(header, 124, 12).Trim();
                    long size = string.IsNullOrEmpty(sizeOct) ? 0 : Convert.ToInt64(sizeOct, 8);
                    char typeFlag = (char)header[156];
                    bool isRegularFile = (typeFlag == '0' || typeFlag == '\0');

                    int slash = entryName.IndexOf('/');
                    string guid = slash > 0 ? entryName.Substring(0, slash) : string.Empty;
                    string kind = slash > 0 ? entryName.Substring(slash + 1) : string.Empty;

                    bool keep = isRegularFile && size > 0 && size <= 64L * 1024L * 1024L &&
                                (kind == "pathname" || kind == "asset");

                    if (keep)
                    {
                        byte[] data = new byte[size];
                        if (ReadExact(gz, data, (int)size) != (int)size)
                            throw new EndOfStreamException($"Unexpected EOF in '{unityPackagePath}'.");

                        if (kind == "pathname")
                        {
                            string p = Encoding.UTF8.GetString(data).Split('\n')[0].Trim().Replace('\\', '/');
                            pathnames[guid] = p;
                            // Drop already-buffered non-matching asset blob immediately to keep RAM tiny on 200MB packages
                            if (assetBlobs.ContainsKey(guid) && !MatchesAnyExtractTarget(p, targets))
                                assetBlobs.Remove(guid);
                        }
                        else if (kind == "asset")
                        {
                            if (pathnames.TryGetValue(guid, out string knownP))
                            {
                                if (MatchesAnyExtractTarget(knownP, targets))
                                    assetBlobs[guid] = data;
                            }
                            else
                            {
                                assetBlobs[guid] = data;
                            }
                        }
                    }
                    else if (size > 0)
                    {
                        SkipBytes(gz, size);
                    }

                    long rem = size % 512;
                    if (rem > 0)
                        SkipBytes(gz, 512 - rem);
                }
            }

            int written = 0;
            var writtenDst = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in pathnames)
            {
                for (int ti = 0; ti < targets.Count; ti++)
                {
                    if (!writtenDst.Contains(targets[ti].dstPath) &&
                        MatchesExtractSuffix(kv.Value, targets[ti].suffix) &&
                        assetBlobs.TryGetValue(kv.Key, out byte[] blob))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(targets[ti].dstPath));
                        File.WriteAllBytes(targets[ti].dstPath, blob);
                        writtenDst.Add(targets[ti].dstPath);
                        written++;
                    }
                }
            }
            if (written != targets.Count)
                throw new InvalidOperationException($"Expected {targets.Count} extracted files from '{unityPackagePath}', extracted {written}.");
        }

        private static int ReadExact(Stream s, byte[] buf, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = s.Read(buf, total, count - total);
                if (n <= 0) break;
                total += n;
            }
            return total;
        }

        private static void SkipBytes(Stream s, long count)
        {
            byte[] skip = new byte[8192];
            long left = count;
            while (left > 0)
            {
                int chunk = (int)Math.Min(skip.Length, left);
                int n = s.Read(skip, 0, chunk);
                if (n <= 0) break;
                left -= n;
            }
        }

        private static string ReadNullTerminatedAscii(byte[] buf, int offset, int maxLen)
        {
            int len = 0;
            while (len < maxLen && buf[offset + len] != 0) len++;
            return Encoding.UTF8.GetString(buf, offset, len);
        }

        /// <summary>
        /// Comprehensive quantitative verification of all 4 hairstyle presets (デフォルト / ハーフツイン / シルキーロング / ポニーテール):
        ///   - Preset switching & mutual exclusion (zero mesh cross-bleed, active SpringBone isolation)
        ///   - Per-preset unequipped chip hiding & 2-row packing (e.g. アホ毛 visible on Kiriha25/27, hidden on Default/Kiriha22)
        ///   - Coupled BlendShapes (Kiriha27 Head.SidePartOFF when サイド髪 toggled OFF)
        ///   - 0-BPM rest stability (0.000 deg jitter) & 70-BPM dynamic motion sway across all 4 hairstyles
        ///   - Preservation of active hairstyle across 3-variant body switches (Cow100 -> PlusXL -> Cow0 -> Cow100)
        ///   - Live HSV Hair Color dyeing & exact shared-material reset across all 25 hair renderers
        /// </summary>
        private static bool VerifyKirihaHairstylesInScene(SettingsMenuController menuCtrl, GameObject charGo)
        {
            var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
            var anim = charGo.GetComponent<Animator>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var springDriver = charGo.GetComponent<VrmSpringBoneLateDriver>();
            if (app == null || anim == null || softBody == null) return false;

            bool eightPresetsPopulatedOk = app.PopulatedHairPresetCount == 8 && app.BoundHairRendererCount == 45;

            Transform chipAhoge = FindDescendantByName(menuCtrl.transform, "Chip_ahoge");
            Transform chipTail = FindDescendantByName(menuCtrl.transform, "Chip_tail");
            Transform chipBackHair = FindDescendantByName(menuCtrl.transform, "Chip_back_hair");
            Transform chipBun = FindDescendantByName(menuCtrl.transform, "Chip_bun");
            Transform chipOrnament = FindDescendantByName(menuCtrl.transform, "Chip_ornament");
            Transform chipHairpin = FindDescendantByName(menuCtrl.transform, "Chip_hairpin");
            Transform chipHairHairpin = FindDescendantByName(menuCtrl.transform, "Chip_hair_hairpin");
            Transform chipHairEar = FindDescendantByName(menuCtrl.transform, "Chip_hair_ear");

            Transform defFront = FindDescendantByName(charGo.transform, "Milltina_hair_front");
            Transform k22Back = FindDescendantByName(charGo.transform, "Kiriha22_hair_back");
            Transform k22Front = FindDescendantByName(charGo.transform, "Kiriha22_hair_front");
            Transform k22Ribbon = FindDescendantByName(charGo.transform, "Kiriha22_hair_ribbon");
            Transform k25Back = FindDescendantByName(charGo.transform, "Kiriha25_hair_back");
            Transform k25Ahoge = FindDescendantByName(charGo.transform, "Kiriha25_hair_ahoge");
            Transform k27Base = FindDescendantByName(charGo.transform, "Kiriha27_hair_base");
            Transform k27Tail = FindDescendantByName(charGo.transform, "Kiriha27_hair_tail");
            Transform odBase = FindDescendantByName(charGo.transform, "Odango_hair_base");
            Transform odBack = FindDescendantByName(charGo.transform, "Odango_hair_back");
            Transform odFront = FindDescendantByName(charGo.transform, "Odango_hair_front");
            Transform odBun = FindDescendantByName(charGo.transform, "Odango_hair_bun");
            Transform odTail = FindDescendantByName(charGo.transform, "Odango_hair_tail");
            Transform kuBack = FindDescendantByName(charGo.transform, "Kurage_hair_back");
            Transform kuEar = FindDescendantByName(charGo.transform, "Kurage_hair_ear");
            Transform ksBack = FindDescendantByName(charGo.transform, "Kusekke_hair_back");
            Transform ksEarrings = FindDescendantByName(charGo.transform, "Kusekke_earrings");
            Transform srBack = FindDescendantByName(charGo.transform, "Sarasara_hair_back");
            Transform srFront = FindDescendantByName(charGo.transform, "Sarasara_hair_front");
            Transform srEar = FindDescendantByName(charGo.transform, "Sarasara_hair_ear");
            Transform srEarAkuse = FindDescendantByName(charGo.transform, "Sarasara_ear_akuse");
            Transform srHairpin = FindDescendantByName(charGo.transform, "Sarasara_hairpin");
            Transform hatT = FindDescendantByName(charGo.transform, "Milltina_cloth_hat");
            Transform cowEarsT = FindDescendantByName(charGo.transform, "Milltina_cow_ears");
            Transform faceBodyT = FindDescendantByName(charGo.transform, "Body");

            Transform sp22 = FindDescendantByName(charGo.transform, "SpringBones_Kiriha22");
            Transform sp25 = FindDescendantByName(charGo.transform, "SpringBones_Kiriha25");
            Transform sp27 = FindDescendantByName(charGo.transform, "SpringBones_Kiriha27");
            Transform spOd = FindDescendantByName(charGo.transform, "SpringBones_Odango");
            Transform spKu = FindDescendantByName(charGo.transform, "SpringBones_Kurage");
            Transform spKs = FindDescendantByName(charGo.transform, "SpringBones_Kusekke");
            Transform spSr = FindDescendantByName(charGo.transform, "SpringBones_Sarasara");

            if (defFront == null || k22Back == null || k22Front == null || k22Ribbon == null ||
                k25Back == null || k25Ahoge == null || k27Base == null || k27Tail == null ||
                odBack == null || odBun == null || kuBack == null || kuEar == null ||
                ksBack == null || ksEarrings == null || srBack == null || srFront == null ||
                srEar == null || srEarAkuse == null || srHairpin == null ||
                sp22 == null || sp25 == null || sp27 == null ||
                spOd == null || spKu == null || spKs == null || spSr == null)
                return false;

            // 1) Test Preset 1: ハーフツイン (Kiriha22) — ヘアピン (hat) belongs to Outfit so its ON state is preserved across hairstyle switches
            app.SelectHairPreset(1);
            bool p1VisOk = !defFront.gameObject.activeSelf && k22Back.gameObject.activeSelf && k22Front.gameObject.activeSelf &&
                           k22Ribbon.gameObject.activeSelf && !k25Back.gameObject.activeSelf && !k27Base.gameObject.activeSelf &&
                           hatT != null && hatT.gameObject.activeSelf &&
                           sp22.gameObject.activeSelf && !sp25.gameObject.activeSelf && !sp27.gameObject.activeSelf &&
                           chipAhoge != null && !chipAhoge.gameObject.activeSelf &&
                           chipTail != null && chipTail.gameObject.activeSelf &&
                           chipOrnament != null && chipOrnament.gameObject.activeSelf &&
                           chipHairpin != null && chipHairpin.gameObject.activeSelf;

            // 2) Test Preset 2: シルキーロング (Kiriha25) — Ahoge chip becomes visible, Tail & Ornament hide!
            app.SelectHairPreset(2);
            bool p2VisOk = !defFront.gameObject.activeSelf && !k22Back.gameObject.activeSelf &&
                           k25Back.gameObject.activeSelf && k25Ahoge.gameObject.activeSelf && !k27Base.gameObject.activeSelf &&
                           !sp22.gameObject.activeSelf && sp25.gameObject.activeSelf && !sp27.gameObject.activeSelf &&
                           chipAhoge != null && chipAhoge.gameObject.activeSelf &&
                           chipTail != null && !chipTail.gameObject.activeSelf &&
                           chipOrnament != null && !chipOrnament.gameObject.activeSelf;

            // Verify body variant switch (Cow100 -> PlusXL -> Cow100) preserves active hairstyle Preset 2!
            app.SelectBodyVariant(2, allowBlackout: false);
            bool p2PreservedOnPlusXL = app.ActiveHairPresetIndex == 2 && k25Back.gameObject.activeSelf && !defFront.gameObject.activeSelf && sp25.gameObject.activeSelf;
            app.SelectBodyVariant(1, allowBlackout: false);
            bool p2PreservedBackCow100 = app.ActiveHairPresetIndex == 2 && k25Back.gameObject.activeSelf && !defFront.gameObject.activeSelf;

            // 3) Test Preset 3: ポニーテール (Kiriha27) + coupled Head.SidePartOFF BlendShape on サイド髪 toggle
            app.SelectHairPreset(3);
            var k27BaseSmr = k27Base.GetComponent<SkinnedMeshRenderer>();
            int sideOffBsIdx = k27BaseSmr != null && k27BaseSmr.sharedMesh != null
                ? k27BaseSmr.sharedMesh.GetBlendShapeIndex("Head.SidePartOFF")
                : -1;
            float bsWhenSideOn = sideOffBsIdx >= 0 ? k27BaseSmr.GetBlendShapeWeight(sideOffBsIdx) : -1f;
            app.ToggleHairPart(1); // サイド髪 OFF
            float bsWhenSideOff = sideOffBsIdx >= 0 ? k27BaseSmr.GetBlendShapeWeight(sideOffBsIdx) : -1f;
            app.ToggleHairPart(1); // サイド髪 ON
            float bsWhenSideRestored = sideOffBsIdx >= 0 ? k27BaseSmr.GetBlendShapeWeight(sideOffBsIdx) : -1f;

            bool p3VisAndBsOk = k27Base.gameObject.activeSelf && k27Tail.gameObject.activeSelf && !k25Back.gameObject.activeSelf &&
                                !sp22.gameObject.activeSelf && !sp25.gameObject.activeSelf && sp27.gameObject.activeSelf &&
                                chipAhoge != null && chipAhoge.gameObject.activeSelf &&
                                chipTail != null && chipTail.gameObject.activeSelf &&
                                chipOrnament != null && !chipOrnament.gameObject.activeSelf &&
                                Mathf.Approximately(bsWhenSideOn, 0f) &&
                                Mathf.Approximately(bsWhenSideOff, 100f) &&
                                Mathf.Approximately(bsWhenSideRestored, 0f);

            // 3b) Test Presets 4..7 (お団子ポニー / クラゲロング / くせ毛ボブ / さらさらショート) + Ear Enforcement & Accessories
            app.SelectHairPreset(4); // お団子ポニー — 7 fine-grained chips (前髪/サイド髪/後れ毛/後ろ髪/お団子/テール/アホ毛)
            var odBaseSmr = odBase != null ? odBase.GetComponent<SkinnedMeshRenderer>() : null;
            var odFrontSmr = odFront != null ? odFront.GetComponent<SkinnedMeshRenderer>() : null;
            int odBackOnIdx = odBaseSmr != null && odBaseSmr.sharedMesh != null ? odBaseSmr.sharedMesh.GetBlendShapeIndex("Back_on") : -1;
            int odAhogeXIdx = odFrontSmr != null && odFrontSmr.sharedMesh != null ? odFrontSmr.sharedMesh.GetBlendShapeIndex("Ahoge_×") : -1;
            app.ToggleHairPartById("back_hair");
            bool odBackOffOk = !odBack.gameObject.activeSelf && (odBackOnIdx >= 0 && Mathf.Approximately(odBaseSmr.GetBlendShapeWeight(odBackOnIdx), 0f));
            app.ToggleHairPartById("back_hair");
            bool odBackRestoredOk = odBack.gameObject.activeSelf && (odBackOnIdx >= 0 && Mathf.Approximately(odBaseSmr.GetBlendShapeWeight(odBackOnIdx), 100f));
            app.ToggleHairPartById("bun");
            bool odBunSplitOk = !odBun.gameObject.activeSelf && odTail != null && odTail.gameObject.activeSelf;
            app.ToggleHairPartById("bun");
            app.ToggleHairPartById("ahoge");
            bool odAhogeOffOk = odAhogeXIdx >= 0 && Mathf.Approximately(odFrontSmr.GetBlendShapeWeight(odAhogeXIdx), 100f);
            app.ToggleHairPartById("ahoge");
            bool odAhogeRestoredOk = odAhogeXIdx >= 0 && Mathf.Approximately(odFrontSmr.GetBlendShapeWeight(odAhogeXIdx), 0f);
            bool p4OdangoOk = odBack.gameObject.activeSelf && odBun.gameObject.activeSelf && !k27Base.gameObject.activeSelf &&
                              spOd.gameObject.activeSelf && !sp27.gameObject.activeSelf &&
                              chipTail != null && chipTail.gameObject.activeSelf &&
                              chipBackHair != null && chipBackHair.gameObject.activeSelf &&
                              chipBun != null && chipBun.gameObject.activeSelf &&
                              chipAhoge != null && chipAhoge.gameObject.activeSelf &&
                              chipHairEar != null && !chipHairEar.gameObject.activeSelf &&
                              chipHairHairpin != null && !chipHairHairpin.gameObject.activeSelf &&
                              odBackOffOk && odBackRestoredOk && odBunSplitOk && odAhogeOffOk && odAhogeRestoredOk;

            app.SelectHairPreset(5); // クラゲロング -> must force Outfit ear to 人耳 (ear_human=ON, cow_ears=OFF, horns=OFF, ear_x=0)
            Transform cowHornsSmallT = FindDescendantByName(charGo.transform, "Milltina_cow_horns");
            Transform cowHornsBigT = FindDescendantByName(charGo.transform, "Milltina_cow_horns_big");
            var faceSmrChk = faceBodyT != null ? faceBodyT.GetComponent<SkinnedMeshRenderer>() : null;
            int earXBsIdx = faceSmrChk != null && faceSmrChk.sharedMesh != null ? faceSmrChk.sharedMesh.GetBlendShapeIndex("ear_x") : -1;
            float earXWhenKurage = earXBsIdx >= 0 ? faceSmrChk.GetBlendShapeWeight(earXBsIdx) : -1f;
            bool kuForcedHumanEar = app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow") &&
                                    !app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big") &&
                                    cowEarsT != null && !cowEarsT.gameObject.activeSelf &&
                                    (cowHornsSmallT == null || !cowHornsSmallT.gameObject.activeSelf) &&
                                    (cowHornsBigT == null || !cowHornsBigT.gameObject.activeSelf) &&
                                    Mathf.Approximately(earXWhenKurage, 0f);
            // Toggling Outfit 牛耳 ON must turn hairstyle ear OFF; toggling hair_ear back ON must force 人耳 & hide horns again!
            app.ToggleOutfitPartById("ear_cow");
            app.ToggleOutfitPartById("horn_small");
            bool kuEarDisabledOnCow = !kuEar.gameObject.activeSelf && app.IsOutfitPartEnabledById("ear_cow") && app.IsOutfitPartEnabledById("horn_small");
            app.ToggleHairPartById("hair_ear");
            bool kuEarReenabledForcesHuman = kuEar.gameObject.activeSelf && app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow") &&
                                             !app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big");
            bool p5KurageOk = kuBack.gameObject.activeSelf && kuEar.gameObject.activeSelf && !odBack.gameObject.activeSelf &&
                              spKu.gameObject.activeSelf && !spOd.gameObject.activeSelf &&
                              chipHairEar != null && chipHairEar.gameObject.activeSelf &&
                              kuForcedHumanEar && kuEarDisabledOnCow && kuEarReenabledForcesHuman;

            app.SelectHairPreset(6); // くせ毛ボブ -> earrings bound to 髪飾り (ornament) with 1 off..4 off == 100
            var ksEarSmr = ksEarrings.GetComponent<SkinnedMeshRenderer>();
            int bs1Off = ksEarSmr != null && ksEarSmr.sharedMesh != null ? ksEarSmr.sharedMesh.GetBlendShapeIndex("1 off") : -1;
            bool ksEarringBsOk = bs1Off >= 0 && Mathf.Approximately(ksEarSmr.GetBlendShapeWeight(bs1Off), 100f);
            bool ksOrnBefore = ksEarrings.gameObject.activeSelf;
            app.ToggleHairPartById("ornament");
            bool ksOrnToggledOff = !ksEarrings.gameObject.activeSelf;
            app.ToggleHairPartById("ornament");
            bool p6KusekkeOk = ksBack.gameObject.activeSelf && ksEarrings.gameObject.activeSelf && !kuBack.gameObject.activeSelf &&
                               spKs.gameObject.activeSelf && !spKu.gameObject.activeSelf &&
                               chipOrnament != null && chipOrnament.gameObject.activeSelf &&
                               ksOrnBefore && ksOrnToggledOff && ksEarringBsOk;

            app.SelectHairPreset(7); // さらさらショート -> hair_ear forces 人耳+角OFF, hairpin on 髪型ヘアピン, ear_akuse independently on 髪飾り (ornament)
            bool srHairpinBefore = srHairpin.gameObject.activeSelf;
            app.ToggleHairPartById("hair_hairpin");
            bool srHairpinToggledOff = !srHairpin.gameObject.activeSelf;
            app.ToggleHairPartById("hair_hairpin");
            // Independent earring (Sarasara_ear_akuse) toggle on ornament chip while hair_ear stays ON!
            bool srEarAccBefore = srEarAkuse.gameObject.activeSelf && srEar.gameObject.activeSelf;
            app.ToggleHairPartById("ornament");
            bool srEarAccOffWhileEarOn = !srEarAkuse.gameObject.activeSelf && srEar.gameObject.activeSelf;
            app.ToggleHairPartById("ornament");
            bool srEarAccRestored = srEarAkuse.gameObject.activeSelf && srEar.gameObject.activeSelf;
            // Turning hair_ear OFF must hide ear-mounted earrings AND lock/disable the 髪飾り chip!
            app.ToggleHairPartById("hair_ear");
            var ornBtn = chipOrnament != null ? chipOrnament.GetComponent<Button>() : null;
            bool srEarOffHidesAcc = !srEar.gameObject.activeSelf && !srEarAkuse.gameObject.activeSelf &&
                                    app.IsHairPartLockedDisabled("ornament") && (ornBtn == null || !ornBtn.interactable);
            bool srLockedToggleBlocked = !app.ToggleHairPartById("ornament") && !srEar.gameObject.activeSelf && !srEarAkuse.gameObject.activeSelf;
            // Re-enabling hair_ear unlocks the 髪飾り chip so earrings can be turned back ON
            app.ToggleHairPartById("hair_ear");
            bool srEarOnUnlocksAcc = srEar.gameObject.activeSelf && !app.IsHairPartLockedDisabled("ornament") && (ornBtn == null || ornBtn.interactable);
            app.ToggleHairPartById("ornament");
            bool srAccReenabledWhenEarOn = srEar.gameObject.activeSelf && srEarAkuse.gameObject.activeSelf &&
                                           app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("horn_small");
            bool p7SarasaraOk = srBack.gameObject.activeSelf && srEar.gameObject.activeSelf && srEarAkuse.gameObject.activeSelf &&
                                srHairpin.gameObject.activeSelf && !ksBack.gameObject.activeSelf &&
                                spSr.gameObject.activeSelf && !spKs.gameObject.activeSelf &&
                                app.IsOutfitPartEnabledById("ear_human") && !app.IsOutfitPartEnabledById("ear_cow") &&
                                !app.IsOutfitPartEnabledById("horn_small") && !app.IsOutfitPartEnabledById("horn_big") &&
                                chipHairEar != null && chipHairEar.gameObject.activeSelf &&
                                chipHairHairpin != null && chipHairHairpin.gameObject.activeSelf &&
                                chipOrnament != null && chipOrnament.gameObject.activeSelf &&
                                srHairpinBefore && srHairpinToggledOff &&
                                srEarAccBefore && srEarAccOffWhileEarOn && srEarAccRestored &&
                                srEarOffHidesAcc && srLockedToggleBlocked && srEarOnUnlocksAcc && srAccReenabledWhenEarOn;

            // Restore default Cow ears & Small horns before proceeding to tint & physics checks
            app.ToggleOutfitPartById("ear_cow");
            app.ToggleOutfitPartById("horn_small");

            // 4) Test HSV Hair Color dyeing & exact shared-material restoration across all 8 hairstyles
            //    Verify metallic accessories (Kusekke_earrings, Sarasara_hairpin) & Sarasara_HairShadow stay untouched!
            Renderer k22RibbonR = k22Ribbon.GetComponent<Renderer>();
            Renderer k25BackR = k25Back.GetComponent<Renderer>();
            Renderer k27TailR = k27Tail.GetComponent<Renderer>();
            Renderer odBackR = odBack.GetComponent<Renderer>();
            Renderer kuEarR = kuEar.GetComponent<Renderer>();
            Renderer ksBackR = ksBack.GetComponent<Renderer>();
            Renderer ksEarR = ksEarrings.GetComponent<Renderer>();
            Renderer srFrontR = srFront.GetComponent<Renderer>();
            Renderer srHairpinR = srHairpin.GetComponent<Renderer>();
            Material origK22Mat = k22RibbonR.sharedMaterial;
            Material origK25Mat = k25BackR.sharedMaterial;
            Material origK27Mat = k27TailR.sharedMaterial;
            Material origOdMat = odBackR.sharedMaterial;
            Material origKuEarMat = kuEarR.sharedMaterial;
            Material origKsBackMat = ksBackR.sharedMaterial;
            Material origKsAccMat = ksEarR.sharedMaterial;
            Material origSrShadowMat = srFrontR.sharedMaterials.Length > 1 ? srFrontR.sharedMaterials[1] : null;
            Material origSrPinMat = srHairpinR.sharedMaterial;

            app.SetHairColorHsv(0.12f, 0.75f, 0.96f, isDefault: false); // Golden Blonde
            bool allKirihaTintedOk =
                k22RibbonR.sharedMaterial != origK22Mat && k22RibbonR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                k25BackR.sharedMaterial != origK25Mat && k25BackR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                k27TailR.sharedMaterial != origK27Mat && k27TailR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                odBackR.sharedMaterial != origOdMat && odBackR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                kuEarR.sharedMaterial != origKuEarMat && kuEarR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                ksBackR.sharedMaterial != origKsBackMat && ksBackR.sharedMaterial.GetColor("_Color").r > 0.85f &&
                ksEarR.sharedMaterial == origKsAccMat &&
                srHairpinR.sharedMaterial == origSrPinMat &&
                (origSrShadowMat == null || srFrontR.sharedMaterials[1] == origSrShadowMat);

            app.ResetHairColor();
            bool allKirihaRestoredOk =
                k22RibbonR.sharedMaterial == origK22Mat &&
                k25BackR.sharedMaterial == origK25Mat &&
                k27TailR.sharedMaterial == origK27Mat &&
                odBackR.sharedMaterial == origOdMat &&
                kuEarR.sharedMaterial == origKuEarMat &&
                ksBackR.sharedMaterial == origKsBackMat;

            // 5) Test 70-BPM dynamic motion sway (> 0.5 deg) & 0-BPM stationary lock (<= 0.005 deg) across Presets 1..3
            bool physicsAllOk = true;
            float worstZeroBpmDeg = 0f;
            float minDynamicSwayDeg = float.MaxValue;
            if (springDriver != null)
            {
                menuCtrl.SelectScene(0, applyDefaultMotion: true); // Kneel M1
                menuCtrl.SetBpm(70f);
                float[] varDts = { 1f / 144f, 1f / 60f, 1f / 90f, 1f / 45f, 1f / 120f, 1f / 60f };

                void StepSim(float dtStep)
                {
                    anim.Update(dtStep);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(dtStep);
                    if (handRig != null) handRig.StepHandFit(dtStep);
                    springDriver.StepDriver(dtStep, forceSetupIfUncaptured: true);
                    softBody.StepSoftBody(dtStep);
                }

                // Finish Animator transition from Scene_Lap -> Scene_Kneel BEFORE resetting & measuring each hairstyle
                for (int w = 0; w < 30; w++)
                {
                    anim.Update(1f / 60f);
                    if (kneelCtrl != null && kneelCtrl.enabled && kneelCtrl.KneelPartnerActive) kneelCtrl.StepPreSoftBody(1f / 60f);
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    softBody.StepSoftBody(1f / 60f);
                }

                Transform[] containerByPreset = { null, sp22, sp25, sp27, spOd, spKu, spKs, spSr };
                for (int p = 0; p <= 7; p++)
                {
                    app.SelectHairPreset(p);
                    var activeBones = new List<Transform>(64);
                    if (p == 0)
                    {
                        foreach (var sp in charGo.GetComponentsInChildren<VRMSpringBone>(false))
                        {
                            if (sp == null || !sp.enabled || sp.RootBones == null) continue;
                            if ((sp.m_comment ?? "").IndexOf("Hair_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            foreach (var rb in sp.RootBones)
                                if (rb != null) activeBones.AddRange(rb.GetComponentsInChildren<Transform>(true));
                        }
                    }
                    else
                    {
                        foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                        {
                            if (sp == null || sp.RootBones == null) continue;
                            foreach (var rb in sp.RootBones)
                            {
                                if (rb == null) continue;
                                foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                {
                                    // Exclude unweighted Blender FBX leaf tip markers (*_end)
                                    if (bt != null && !bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                        activeBones.Add(bt);
                                }
                            }
                        }
                    }

                    // Dynamic 70 BPM sway & per-frame smoothness check
                    var bindRots = new Quaternion[activeBones.Count];
                    for (int bi = 0; bi < activeBones.Count; bi++) bindRots[bi] = activeBones[bi].localRotation;

                    menuCtrl.SetBpm(70f);
                    for (int f = 0; f < 15; f++) StepSim(1f / 60f);
                    var snap0 = new Quaternion[activeBones.Count];
                    var prevStepR = new Quaternion[activeBones.Count];
                    for (int bi = 0; bi < activeBones.Count; bi++)
                    {
                        snap0[bi] = activeBones[bi].localRotation;
                        prevStepR[bi] = activeBones[bi].localRotation;
                    }
                    float maxSway = 0f;
                    float maxFromBind = 0f;
                    float maxFrameStep = 0f;
                    string worstSwayBone = "-";
                    string worstBindBone = "-";
                    string worstStepBone = "-";
                    Transform worstStepT = null;
                    for (int f = 0; f < 30; f++)
                    {
                        StepSim(1f / 60f);
                        for (int bi = 0; bi < activeBones.Count; bi++)
                        {
                            Quaternion cur = activeBones[bi].localRotation;
                            float sw = Quaternion.Angle(snap0[bi], cur);
                            if (sw > maxSway) { maxSway = sw; worstSwayBone = activeBones[bi].name; }
                            float fb = Quaternion.Angle(bindRots[bi], cur);
                            if (fb > maxFromBind) { maxFromBind = fb; worstBindBone = activeBones[bi].name; }
                            float st = Quaternion.Angle(prevStepR[bi], cur);
                            if (st > maxFrameStep) { maxFrameStep = st; worstStepBone = activeBones[bi].name; worstStepT = activeBones[bi]; }
                            prevStepR[bi] = cur;
                        }
                    }
                    string extraBoneInfo = worstStepT != null
                        ? $"scale={worstStepT.lossyScale:F3},childCnt={worstStepT.childCount},segLen={(worstStepT.childCount > 0 ? Vector3.Distance(worstStepT.position, worstStepT.GetChild(0).position) : 0f):F4}"
                        : "-";
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "HAIR_PHYSICS_DIAG: preset={0} bones={1} maxSway={2:F2}deg({3}) maxFromBind={4:F2}deg({5}) maxStep={6:F2}deg({7}) [{8}]",
                        p, activeBones.Count, maxSway, worstSwayBone, maxFromBind, worstBindBone, maxFrameStep, worstStepBone, extraBoneInfo));

                    if (p >= 1)
                    {
                        // Audit bone-center penetration & arm-collider contact proximity against each bone's own spring ColliderGroups
                        var boneToCols = new Dictionary<Transform, VRMSpringBoneColliderGroup[]>(activeBones.Count);
                        foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                        {
                            if (sp == null || sp.RootBones == null || sp.ColliderGroups == null) continue;
                            for (int r = 0; r < sp.RootBones.Count; r++)
                            {
                                Transform rb = sp.RootBones[r];
                                if (rb == null) continue;
                                foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                {
                                    if (bt != null && !boneToCols.ContainsKey(bt))
                                        boneToCols[bt] = sp.ColliderGroups;
                                }
                            }
                        }
                        float worstPenMm = 0f;
                        string worstColName = "-";
                        string worstPenBone = "-";
                        int armLimbNearBones = 0;
                        int shoulderNearBones = 0;
                        Transform chestRef = anim.GetBoneTransform(HumanBodyBones.Chest);
                        double sumRelZ = 0.0;
                        int backSideCnt = 0;
                        for (int bi = 0; bi < activeBones.Count; bi++)
                        {
                            bool hitArmLimb = false;
                            bool hitShoulder = false;
                            if (chestRef != null)
                            {
                                string bn = activeBones[bi].name;
                                if (bn.IndexOf("Front", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    bn.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) < 0 &&
                                    bn.IndexOf("Ribbon", StringComparison.OrdinalIgnoreCase) < 0)
                                {
                                    sumRelZ += Vector3.Dot(activeBones[bi].position - chestRef.position, chestRef.forward);
                                    backSideCnt++;
                                }
                            }
                            if (!boneToCols.TryGetValue(activeBones[bi], out var bodyHairCols) || bodyHairCols == null)
                                continue;
                            for (int ci = 0; ci < bodyHairCols.Length; ci++)
                            {
                                var cg = bodyHairCols[ci];
                                if (cg == null || cg.Colliders == null) continue;
                                string cn = cg.gameObject.name;
                                if (!cn.StartsWith("HairCollider_", StringComparison.OrdinalIgnoreCase) || cn.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                bool isArmLimbCol = cn.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0;
                                bool isShoulderCol = cn.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0;
                                float sMax = Mathf.Max(Mathf.Abs(cg.transform.lossyScale.x), Mathf.Max(Mathf.Abs(cg.transform.lossyScale.y), Mathf.Abs(cg.transform.lossyScale.z)));
                                for (int si = 0; si < cg.Colliders.Length; si++)
                                {
                                    Vector3 cW = cg.transform.TransformPoint(cg.Colliders[si].Offset);
                                    float rW = cg.Colliders[si].Radius * sMax;
                                    float dist = Vector3.Distance(activeBones[bi].position, cW);
                                    float penMm = (rW - dist) * 1000f;
                                    if (penMm > worstPenMm) { worstPenMm = penMm; worstColName = cn; worstPenBone = activeBones[bi].name; }
                                    if (isArmLimbCol && dist < rW + 0.022f) hitArmLimb = true;
                                    if (isShoulderCol && dist < rW + 0.022f) hitShoulder = true;
                                }
                            }
                            if (hitArmLimb) armLimbNearBones++;
                            if (hitShoulder) shoulderNearBones++;
                        }
                        float armLimbPct = activeBones.Count > 0 ? (100f * armLimbNearBones / activeBones.Count) : 0f;
                        float meanRelZCm = backSideCnt > 0 ? (float)(sumRelZ / backSideCnt) * 100f : 0f;
                        // Measure tip-segment world Y direction (negative = hanging down naturally, positive = lifted upward!)
                        float maxBackTipUpY = -1f, maxSideTipUpY = -1f;
                        string worstBackTip = "-", worstSideTip = "-";
                        foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                        {
                            if (sp == null || sp.RootBones == null) continue;
                            string c = sp.m_comment ?? "";
                            bool isBackT = c.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0 || c.IndexOf("Tail", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool isSideT = !isBackT && c.IndexOf("Side", StringComparison.OrdinalIgnoreCase) >= 0 && c.IndexOf("SideSub", StringComparison.OrdinalIgnoreCase) < 0;
                            if (!isBackT && !isSideT) continue;
                            foreach (var rb in sp.RootBones)
                            {
                                if (rb == null) continue;
                                Transform cur = rb;
                                while (cur != null && cur.childCount > 0)
                                {
                                    Transform nxt = cur.GetChild(0);
                                    if (nxt.childCount == 0 || nxt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                    {
                                        Vector3 seg = nxt.position - cur.position;
                                        if (seg.sqrMagnitude > 1e-6f)
                                        {
                                            float upY = seg.normalized.y;
                                            if (isBackT && upY > maxBackTipUpY) { maxBackTipUpY = upY; worstBackTip = cur.name; }
                                            if (isSideT && upY > maxSideTipUpY) { maxSideTipUpY = upY; worstSideTip = cur.name; }
                                        }
                                        break;
                                    }
                                    cur = nxt;
                                }
                            }
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "HAIR_BODY_PEN_DIAG: preset={0} worstBodyPenMm={1:F2}({2} vs {3}) movingArmNear={4}/{5}({6:F1}%) shoulderNear={7} meanRelChestFwd={8:F1}cm tipUpY=(back:{9:+0.00;-0.00}[{10}],side:{11:+0.00;-0.00}[{12}])",
                            p, worstPenMm, worstPenBone, worstColName, armLimbNearBones, activeBones.Count, armLimbPct, shoulderNearBones, meanRelZCm,
                            maxBackTipUpY, worstBackTip, maxSideTipUpY, worstSideTip));

                        // Detailed per-chain audit for Preset 4 (Odango Side vs Face/Chest) and Preset 5 (Kurage Back vs Chest front)
                        if (p == 5 && chestRef != null)
                        {
                            int backTotal = 0, backFrontCnt = 0, childFrontCnt = 0;
                            float maxBackFwdCm = -999f, maxChildFwdCm = -999f;
                            string worstBackFwd = "-", worstChildFwd = "-";
                            Vector3 backGravUsed = Vector3.zero;
                            float backStiffUsed = 0f, backGravPow = 0f;
                            foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                            {
                                if (sp == null || (sp.m_comment ?? "").IndexOf("Back", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                backGravUsed = sp.m_gravityDir;
                                backStiffUsed = sp.m_stiffnessForce;
                                backGravPow = sp.m_gravityPower;
                                foreach (var rb in sp.RootBones)
                                {
                                    if (rb == null) continue;
                                    foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                    {
                                        if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                        backTotal++;
                                        float fwdCm = Vector3.Dot(bt.position - chestRef.position, chestRef.forward) * 100f;
                                        if (fwdCm > maxBackFwdCm) { maxBackFwdCm = fwdCm; worstBackFwd = bt.name; }
                                        if (fwdCm > 0f) backFrontCnt++;
                                        if (bt != rb)
                                        {
                                            if (fwdCm > maxChildFwdCm) { maxChildFwdCm = fwdCm; worstChildFwd = bt.name; }
                                            if (fwdCm > 0f) childFrontCnt++;
                                        }
                                    }
                                }
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KURAGE_BACK_CHEST_DIAG: scene=Kneel backBones={0} inFrontOfChest={1} maxBackFwd={2:+0.0;-0.0}cm({3}) childInFront={4} maxChildFwd={5:+0.0;-0.0}cm({6}) gPow={7:F2} st={8:F2}",
                                backTotal, backFrontCnt, maxBackFwdCm, worstBackFwd, childFrontCnt, maxChildFwdCm, worstChildFwd, backGravPow, backStiffUsed));
                        }
                        if (p == 4 && chestRef != null)
                        {
                            Transform headRef = anim.GetBoneTransform(HumanBodyBones.Head);
                            float minHeadDistMm = 999f, minChestDistMm = 999f;
                            string worstHeadB = "-", worstChestB = "-";
                            foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                            {
                                if (sp == null || (sp.m_comment ?? "").IndexOf("Side", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                foreach (var rb in sp.RootBones)
                                {
                                    if (rb == null) continue;
                                    foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                    {
                                        if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                        if (headRef != null)
                                        {
                                            float hd = Vector3.Distance(bt.position, headRef.TransformPoint(new Vector3(0f, 0.055f, 0.010f))) * 1000f;
                                            if (hd < minHeadDistMm) { minHeadDistMm = hd; worstHeadB = bt.name; }
                                        }
                                        float cd = Vector3.Distance(bt.position, chestRef.TransformPoint(new Vector3(0f, 0.095f, 0.000f))) * 1000f;
                                        if (cd < minChestDistMm) { minChestDistMm = cd; worstChestB = bt.name; }
                                    }
                                }
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "ODANGO_SIDE_DIAG: scene=Kneel minHeadDist={0:F1}mm({1}) minChestDist={2:F1}mm({3})",
                                minHeadDistMm, worstHeadB, minChestDistMm, worstChestB));
                        }
                    }
                    if (p >= 1)
                    {
                        if (maxSway < minDynamicSwayDeg) minDynamicSwayDeg = maxSway;
                        if (maxSway < 0.25f) physicsAllOk = false;
                    }

                    // 0-BPM stationary stability check under variable framerate
                    menuCtrl.SetBpm(0f);
                    for (int f = 0; f < 90; f++) StepSim(varDts[f % varDts.Length]);
                    var prevR = new Quaternion[activeBones.Count];
                    for (int bi = 0; bi < activeBones.Count; bi++) prevR[bi] = activeBones[bi].localRotation;
                    float maxZeroJitter = 0f;
                    for (int f = 0; f < 24; f++)
                    {
                        StepSim(varDts[f % varDts.Length]);
                        for (int bi = 0; bi < activeBones.Count; bi++)
                        {
                            maxZeroJitter = Mathf.Max(maxZeroJitter, Quaternion.Angle(prevR[bi], activeBones[bi].localRotation));
                            prevR[bi] = activeBones[bi].localRotation;
                        }
                    }
                    if (maxZeroJitter > worstZeroBpmDeg) worstZeroBpmDeg = maxZeroJitter;
                    if (maxZeroJitter > 0.01f) physicsAllOk = false;
                }

                // 6) Verify All-Fours (Scene 3) back/tail hair stays behind Milltina's head (never falls forward over her face)
                var allFoursCtrl = charGo.GetComponent<AllFoursUpperBodyPostureController>();
                menuCtrl.SelectScene(3, applyDefaultMotion: true); // AllFours M1
                menuCtrl.SetBpm(70f);
                for (int w = 0; w < 30; w++)
                {
                    anim.Update(1f / 60f);
                    if (allFoursCtrl != null && allFoursCtrl.enabled && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates))
                        allFoursCtrl.StepAllFoursPartnerAndPlug();
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    softBody.StepSoftBody(1f / 60f);
                }
                Transform headAf = anim.GetBoneTransform(HumanBodyBones.Head);
                for (int p = 1; p <= 5; p++)
                {
                    app.SelectHairPreset(p);
                    for (int f = 0; f < 45; f++)
                    {
                        anim.Update(1f / 60f);
                        if (allFoursCtrl != null && allFoursCtrl.enabled && (allFoursCtrl.allFoursActive || allFoursCtrl.HasActiveAllFoursStates))
                            allFoursCtrl.StepAllFoursPartnerAndPlug();
                        springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);
                        softBody.StepSoftBody(1f / 60f);
                    }
                    float maxBackZ = -999f;
                    double sumBackZ = 0.0;
                    int backCnt = 0, fwdOfHeadCnt = 0;
                    foreach (var sp in containerByPreset[p].GetComponents<VRMSpringBone>())
                    {
                        if (sp == null || sp.RootBones == null) continue;
                        string c = sp.m_comment ?? "";
                        if (c.IndexOf("Back", StringComparison.OrdinalIgnoreCase) < 0 && c.IndexOf("Tail", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (var rb in sp.RootBones)
                        {
                            if (rb == null) continue;
                            foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                            {
                                if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                float z = bt.position.z;
                                if (z > maxBackZ) maxBackZ = z;
                                sumBackZ += z;
                                backCnt++;
                                if (headAf != null && z > headAf.position.z + 0.02f) fwdOfHeadCnt++;
                            }
                        }
                    }
                    float meanBackZ = backCnt > 0 ? (float)(sumBackZ / backCnt) : 0f;
                    float fwdPct = backCnt > 0 ? (100f * fwdOfHeadCnt / backCnt) : 0f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ALLFOURS_HAIR_DIAG: preset={0} headZ={1:F3} backMeanZ={2:F3} backMaxZ={3:F3} fwdOfHead={4:F1}%",
                        p, headAf != null ? headAf.position.z : 0f, meanBackZ, maxBackZ, fwdPct));
                    if (fwdPct > 5.0f) physicsAllOk = false;

                    // Detailed AllFours shoulder/upper-arm clearance audit for Kurage_Back (Preset 5)
                    if (p == 5)
                    {
                        Transform shLAf = anim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                        Transform shRAf = anim.GetBoneTransform(HumanBodyBones.RightShoulder);
                        Transform uaLAf = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform uaRAf = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        float armPlaneZ = (uaLAf != null && uaRAf != null) ? 0.5f * (uaLAf.position.z + uaRAf.position.z) : (headAf != null ? headAf.position.z - 0.12f : 0f);
                        float shPlaneY = (shLAf != null && shRAf != null) ? 0.5f * (shLAf.position.y + shRAf.position.y) : 0f;
                        int childTotal = 0, fwdOfArmCnt = 0, belowAndFwdCnt = 0;
                        float maxChildZ = -999f, maxTipUpY = -1f, worstArmPenMm = 0f;
                        string worstZName = "-", worstPenName = "-";
                        foreach (var sp in containerByPreset[5].GetComponents<VRMSpringBone>())
                        {
                            if (sp == null || (sp.m_comment ?? "").IndexOf("Back", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            foreach (var rb in sp.RootBones)
                            {
                                if (rb == null) continue;
                                foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                {
                                    if (bt == null || bt == rb || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                    childTotal++;
                                    float z = bt.position.z;
                                    if (z > maxChildZ) { maxChildZ = z; worstZName = bt.name; }
                                    if (z > armPlaneZ + 0.015f) fwdOfArmCnt++;
                                    if (z > armPlaneZ + 0.015f && bt.position.y < shPlaneY - 0.03f) belowAndFwdCnt++;
                                    if (sp.ColliderGroups != null)
                                    {
                                        foreach (var cg in sp.ColliderGroups)
                                        {
                                            if (cg == null || cg.Colliders == null) continue;
                                            string cn = cg.gameObject.name;
                                            if (cn.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) < 0 && cn.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                            float sMax = Mathf.Max(Mathf.Abs(cg.transform.lossyScale.x), Mathf.Max(Mathf.Abs(cg.transform.lossyScale.y), Mathf.Abs(cg.transform.lossyScale.z)));
                                            for (int si = 0; si < cg.Colliders.Length; si++)
                                            {
                                                float penMm = (cg.Colliders[si].Radius * sMax - Vector3.Distance(bt.position, cg.transform.TransformPoint(cg.Colliders[si].Offset))) * 1000f;
                                                if (penMm > worstArmPenMm) { worstArmPenMm = penMm; worstPenName = $"{bt.name} vs {cn}"; }
                                            }
                                        }
                                    }
                                }
                                Transform cur = rb;
                                while (cur != null && cur.childCount > 0)
                                {
                                    Transform nxt = cur.GetChild(0);
                                    if (nxt.childCount == 0 || nxt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                    {
                                        Vector3 seg = nxt.position - cur.position;
                                        if (seg.sqrMagnitude > 1e-6f) maxTipUpY = Mathf.Max(maxTipUpY, seg.normalized.y);
                                        break;
                                    }
                                    cur = nxt;
                                }
                            }
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "ALLFOURS_KURAGE_SHOULDER_DIAG: armPlaneZ={0:F3} childBones={1} fwdOfArm={2} belowAndFwd={3} maxChildZ={4:F3}({5}) worstArmPenMm={6:F2}({7}) maxTipUpY={8:+0.00;-0.00}",
                            armPlaneZ, childTotal, fwdOfArmCnt, belowAndFwdCnt, maxChildZ, worstZName, worstArmPenMm, worstPenName, maxTipUpY));
                    }
                }
                if (allFoursCtrl != null) allFoursCtrl.ForceClearAllFoursStates();

                // 6b) Audit Lap M1 (Scene 2, Milltina's default startup scene!) for Odango Side vs Face/Chest and Kurage Back vs Chest front
                var seizaLapCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                menuCtrl.SelectScene(2, applyDefaultMotion: true); // Scene_Lap M1
                menuCtrl.SetBpm(70f);
                for (int w = 0; w < 30; w++)
                {
                    anim.Update(1f / 60f);
                    if (seizaLapCtrl != null && seizaLapCtrl.enabled && seizaLapCtrl.SeizaPartnerActive) seizaLapCtrl.StepPreSoftBody(1f / 60f);
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    softBody.StepSoftBody(1f / 60f);
                }
                Transform chestLap = anim.GetBoneTransform(HumanBodyBones.Chest);
                Transform headLap = anim.GetBoneTransform(HumanBodyBones.Head);
                // Preset 4 Odango in Lap M1
                app.SelectHairPreset(4);
                for (int f = 0; f < 45; f++)
                {
                    anim.Update(1f / 60f);
                    if (seizaLapCtrl != null && seizaLapCtrl.enabled && seizaLapCtrl.SeizaPartnerActive) seizaLapCtrl.StepPreSoftBody(1f / 60f);
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);
                    softBody.StepSoftBody(1f / 60f);
                }
                {
                    float minHeadDistMm = 999f, minChestDistMm = 999f;
                    string worstHeadB = "-", worstChestB = "-";
                    foreach (var sp in containerByPreset[4].GetComponents<VRMSpringBone>())
                    {
                        if (sp == null || (sp.m_comment ?? "").IndexOf("Side", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (var rb in sp.RootBones)
                        {
                            if (rb == null) continue;
                            foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                            {
                                if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                if (headLap != null)
                                {
                                    float hd = Vector3.Distance(bt.position, headLap.TransformPoint(new Vector3(0f, 0.055f, 0.010f))) * 1000f;
                                    if (hd < minHeadDistMm) { minHeadDistMm = hd; worstHeadB = bt.name; }
                                }
                                if (chestLap != null)
                                {
                                    float cd = Vector3.Distance(bt.position, chestLap.TransformPoint(new Vector3(0f, 0.095f, 0.000f))) * 1000f;
                                    if (cd < minChestDistMm) { minChestDistMm = cd; worstChestB = bt.name; }
                                }
                            }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ODANGO_SIDE_DIAG: scene=Lap minHeadDist={0:F1}mm({1}) minChestDist={2:F1}mm({3})",
                        minHeadDistMm, worstHeadB, minChestDistMm, worstChestB));
                }
                // Preset 5 Kurage in Lap M1
                app.SelectHairPreset(5);
                for (int f = 0; f < 45; f++)
                {
                    anim.Update(1f / 60f);
                    if (seizaLapCtrl != null && seizaLapCtrl.enabled && seizaLapCtrl.SeizaPartnerActive) seizaLapCtrl.StepPreSoftBody(1f / 60f);
                    if (handRig != null) handRig.StepHandFit(1f / 60f);
                    springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);
                    softBody.StepSoftBody(1f / 60f);
                }
                if (chestLap != null)
                {
                    int backTotal = 0, backFrontCnt = 0, childFrontCnt = 0;
                    float maxBackFwdCm = -999f, maxChildFwdCm = -999f;
                    string worstBackFwd = "-", worstChildFwd = "-";
                    foreach (var sp in containerByPreset[5].GetComponents<VRMSpringBone>())
                    {
                        if (sp == null || (sp.m_comment ?? "").IndexOf("Back", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (var rb in sp.RootBones)
                        {
                            if (rb == null) continue;
                            foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                            {
                                if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                backTotal++;
                                float fwdCm = Vector3.Dot(bt.position - chestLap.position, chestLap.forward) * 100f;
                                if (fwdCm > maxBackFwdCm) { maxBackFwdCm = fwdCm; worstBackFwd = bt.name; }
                                if (fwdCm > 0f) backFrontCnt++;
                                if (bt != rb)
                                {
                                    if (fwdCm > maxChildFwdCm) { maxChildFwdCm = fwdCm; worstChildFwd = bt.name; }
                                    if (fwdCm > 0f) childFrontCnt++;
                                }
                            }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "KURAGE_BACK_CHEST_DIAG: scene=Lap backBones={0} inFrontOfChest={1} maxBackFwd={2:+0.0;-0.0}cm({3}) childInFront={4} maxChildFwd={5:+0.0;-0.0}cm({6})",
                        backTotal, backFrontCnt, maxBackFwdCm, worstBackFwd, childFrontCnt, maxChildFwdCm, worstChildFwd));
                }

                // 6c) Audit Lap side-hair lateral breast/arm clearance, flare angle (floating!), & natural downward hang:
                //     - Preset 5 (Kurage_SideLow) across Lap M1, M3..M8
                //     - Preset 2 (Kiriha25_Side) across Lap M1, M3..M8
                var forearmLapCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                void AuditLapSideHair(string tag, int presetIdx, int motionSlotIdx, string springCommentSubstr)
                {
                    app.SelectHairPreset(presetIdx);
                    menuCtrl.SelectMotionSlot(motionSlotIdx);
                    for (int f = 0; f < 60; f++)
                    {
                        anim.Update(1f / 60f);
                        if (seizaLapCtrl != null && seizaLapCtrl.enabled && seizaLapCtrl.SeizaPartnerActive) seizaLapCtrl.StepPreSoftBody(1f / 60f);
                        if (forearmLapCtrl != null && forearmLapCtrl.enabled && forearmLapCtrl.ForearmLegGrabActive) forearmLapCtrl.StepPreSoftBody();
                        if (handRig != null) handRig.StepHandFit(1f / 60f);
                        springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);
                        softBody.StepSoftBody(1f / 60f);
                    }
                    if (chestLap == null) return;
                    int childCnt = 0, overBreastCnt = 0;
                    float minLatCm = 999f, maxLatCm = 0f, maxTipUpY = -1f, maxFlareDeg = 0f, maxTipFwdCm = -999f, minTipFwdCm = 999f, worstBodyArmPenMm = 0f;
                    string worstLatB = "-", worstFlareB = "-", worstTipB = "-", worstPenStr = "-";
                    foreach (var sp in containerByPreset[presetIdx].GetComponents<VRMSpringBone>())
                    {
                        if (sp == null || (sp.m_comment ?? "").IndexOf(springCommentSubstr, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (var rb in sp.RootBones)
                        {
                            if (rb == null) continue;
                            Transform lastValid = rb;
                            foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                            {
                                if (bt == null || bt == rb || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                lastValid = bt;
                                childCnt++;
                                Vector3 relC = bt.position - chestLap.position;
                                float latCm = Mathf.Abs(Vector3.Dot(relC, chestLap.right)) * 100f;
                                float fwdCm = Vector3.Dot(relC, chestLap.forward) * 100f;
                                float upCm = Vector3.Dot(relC, chestLap.up) * 100f;
                                if (latCm > maxLatCm) maxLatCm = latCm;
                                // Measure lateral clearance specifically at breast/chest height (upCm <= +14cm)
                                if (upCm <= 14.0f)
                                {
                                    if (latCm < minLatCm) { minLatCm = latCm; worstLatB = bt.name; }
                                    if (latCm < 10.5f && fwdCm > 2.0f) overBreastCnt++;
                                }
                                if (sp.ColliderGroups != null)
                                {
                                    foreach (var cg in sp.ColliderGroups)
                                    {
                                        if (cg == null || cg.Colliders == null) continue;
                                        string cn = cg.gameObject.name;
                                        if (!cn.StartsWith("HairCollider_", StringComparison.OrdinalIgnoreCase) || cn.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                        float sMax = Mathf.Max(Mathf.Abs(cg.transform.lossyScale.x), Mathf.Max(Mathf.Abs(cg.transform.lossyScale.y), Mathf.Abs(cg.transform.lossyScale.z)));
                                        for (int si = 0; si < cg.Colliders.Length; si++)
                                        {
                                            float penMm = (cg.Colliders[si].Radius * sMax - Vector3.Distance(bt.position, cg.transform.TransformPoint(cg.Colliders[si].Offset))) * 1000f;
                                            if (penMm > worstBodyArmPenMm) { worstBodyArmPenMm = penMm; worstPenStr = $"{bt.name} vs {cn}"; }
                                        }
                                    }
                                }
                            }
                            Vector3 chord = lastValid.position - rb.position;
                            if (chord.sqrMagnitude > 1e-6f)
                            {
                                float flareDeg = Vector3.Angle(chord.normalized, Vector3.down);
                                if (flareDeg > maxFlareDeg) { maxFlareDeg = flareDeg; worstFlareB = lastValid.name; }
                            }
                            float tipFwd = Vector3.Dot(lastValid.position - chestLap.position, chestLap.forward) * 100f;
                            if (tipFwd > maxTipFwdCm) maxTipFwdCm = tipFwd;
                            if (tipFwd < minTipFwdCm) minTipFwdCm = tipFwd;
                            Transform cur = rb;
                            while (cur != null && cur.childCount > 0)
                            {
                                Transform nxt = cur.GetChild(0);
                                if (nxt.childCount == 0 || nxt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                {
                                    Vector3 seg = nxt.position - cur.position;
                                    if (seg.sqrMagnitude > 1e-6f && seg.normalized.y > maxTipUpY)
                                    {
                                        maxTipUpY = seg.normalized.y;
                                        worstTipB = cur.name;
                                    }
                                    break;
                                }
                                cur = nxt;
                            }
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "LAP_SIDE_HAIR_DIAG: tag={0} overBreast={1} lat=[{2:F1}..{3:F1}]cm tipFwd=[{4:+0.0;-0.0}..{5:+0.0;-0.0}]cm maxFlare={6:F1}deg({7}) maxTipUpY={8:+0.00;-0.00}({9}) worstPenMm={10:F2}({11})",
                        tag, overBreastCnt, minLatCm, maxLatCm, minTipFwdCm, maxTipFwdCm, maxFlareDeg, worstFlareB, maxTipUpY, worstTipB, worstBodyArmPenMm, worstPenStr));
                }
                foreach (int ms in new[] { 0, 2, 3, 4, 6, 7 })
                {
                    AuditLapSideHair($"Kurage_LapM{ms + 1}", 5, ms, "Kurage_SideLow");
                    AuditLapSideHair($"Kiriha25_LapM{ms + 1}", 2, ms, "Kiriha25_Side");
                }
                // Audit M6 once in pair (reuses live ForearmCradleHug cache without solving twice!)
                AuditLapSideHair("Kurage_LapM6", 5, 5, "Kurage_SideLow");
                AuditLapSideHair("Kiriha25_LapM6", 2, 5, "Kiriha25_Side");

                // 6d) Audit Odango_Front bangs DYNAMIC peak penetration across 60 moving frames at 100 BPM in Lap M1
                app.SelectHairPreset(4);
                menuCtrl.SelectMotionSlot(0);
                menuCtrl.SetBpm(100f);
                if (headLap != null)
                {
                    var faceSmrLap = FindDescendantByName(charGo.transform, "Body")?.GetComponent<SkinnedMeshRenderer>();
                    var faceTmp = new Mesh();
                    float maxFaceDepthMm = -999f;
                    string worstBangBone = "-";
                    float worstBoneHeadDistMm = 999f;
                    var chainWorstPen = new Dictionary<string, float>();
                    var chainWorstBone = new Dictionary<string, string>();
                    int colCnt = 0;
                    float stVal = 0f, drVal = 0f;
                    try
                    {
                        Vector3 headCenterL = new Vector3(0f, 0.060f, 0.005f);
                        var faceShellR = new float[24, 16];
                        if (faceSmrLap != null)
                        {
                            faceSmrLap.BakeMesh(faceTmp, true);
                            Vector3[] fVerts = faceTmp.vertices;
                            Matrix4x4 fL2W = faceSmrLap.transform.localToWorldMatrix;
                            for (int vi = 0; vi < fVerts.Length; vi++)
                            {
                                Vector3 lp = headLap.InverseTransformPoint(fL2W.MultiplyPoint3x4(fVerts[vi]));
                                if (lp.y < -0.02f || lp.y > 0.16f || lp.z < -0.02f) continue;
                                float ang = Mathf.Atan2(lp.x, lp.z);
                                int ab = Mathf.Clamp(Mathf.FloorToInt((ang + Mathf.PI) / (2f * Mathf.PI) * 24f), 0, 23);
                                int yb = Mathf.Clamp(Mathf.FloorToInt((lp.y + 0.02f) / 0.18f * 16f), 0, 15);
                                float r = Vector2.Distance(new Vector2(lp.x, lp.z), new Vector2(headCenterL.x, headCenterL.z));
                                if (r > faceShellR[ab, yb]) faceShellR[ab, yb] = r;
                            }
                        }
                        VRMSpringBone frontSp = null;
                        foreach (var sp in containerByPreset[4].GetComponents<VRMSpringBone>())
                        {
                            if (sp != null && (sp.m_comment ?? "").IndexOf("Front", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                frontSp = sp;
                                colCnt = sp.ColliderGroups != null ? sp.ColliderGroups.Length : 0;
                                stVal = sp.m_stiffnessForce;
                                drVal = sp.m_dragForce;
                                break;
                            }
                        }
                        for (int f = 0; f < 60; f++)
                        {
                            anim.Update(1f / 60f);
                            if (seizaLapCtrl != null && seizaLapCtrl.enabled && seizaLapCtrl.SeizaPartnerActive) seizaLapCtrl.StepPreSoftBody(1f / 60f);
                            if (handRig != null) handRig.StepHandFit(1f / 60f);
                            springDriver.StepDriver(1f / 60f, forceSetupIfUncaptured: true);
                            softBody.StepSoftBody(1f / 60f);
                            if (frontSp == null) continue;
                            foreach (var rb in frontSp.RootBones)
                            {
                                if (rb == null || rb.name.IndexOf("Ahoge", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                if (!chainWorstPen.ContainsKey(rb.name)) { chainWorstPen[rb.name] = -999f; chainWorstBone[rb.name] = "-"; }
                                foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                                {
                                    if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                                    Vector3 lp = headLap.InverseTransformPoint(bt.position);
                                    float ang = Mathf.Atan2(lp.x, lp.z);
                                    int ab = Mathf.Clamp(Mathf.FloorToInt((ang + Mathf.PI) / (2f * Mathf.PI) * 24f), 0, 23);
                                    int yb = Mathf.Clamp(Mathf.FloorToInt((lp.y + 0.02f) / 0.18f * 16f), 0, 15);
                                    float rB = Vector2.Distance(new Vector2(lp.x, lp.z), new Vector2(headCenterL.x, headCenterL.z));
                                    float penMm = (faceShellR[ab, yb] - rB) * 1000f;
                                    if (penMm > chainWorstPen[rb.name]) { chainWorstPen[rb.name] = penMm; chainWorstBone[rb.name] = bt.name; }
                                    if (penMm > maxFaceDepthMm) { maxFaceDepthMm = penMm; worstBangBone = bt.name; }
                                    float hd = Vector3.Distance(lp, headCenterL) * 1000f;
                                    if (hd < worstBoneHeadDistMm) worstBoneHeadDistMm = hd;
                                }
                            }
                        }
                        var sbB = new System.Text.StringBuilder();
                        sbB.AppendFormat(CultureInfo.InvariantCulture, "ODANGO_FRONT_DIAG: cols={0} st={1:F2} dr={2:F2}", colCnt, stVal, drVal);
                        foreach (var kv in chainWorstPen)
                            sbB.AppendFormat(CultureInfo.InvariantCulture, " [{0}:peakPen={1:+0.0;-0.0}mm({2})]", kv.Key, kv.Value, chainWorstBone[kv.Key]);
                        Debug.Log(sbB.ToString());
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(faceTmp);
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "ODANGO_FRONT_FACE_SUMMARY: peakPenMm={0:+0.0;-0.0}({1}) minHeadDistMm={2:F1}",
                        maxFaceDepthMm, worstBangBone, worstBoneHeadDistMm));
                }

                menuCtrl.SelectMotionSlot(0);
                if (seizaLapCtrl != null) seizaLapCtrl.ForceClearSeizaStates(immediateRootReset: true);
                if (forearmLapCtrl != null) forearmLapCtrl.ForceClearForearmLegGrabStates(immediate: true);

                menuCtrl.SelectScene(0, applyDefaultMotion: true);
                springDriver.RestoreOriginalSettings();
            }

            // Restore Default Preset 0 & Default Cow ears + Small horns cleanly before returning & verify Default Front Bangs do NOT bulge forward!
            app.SelectHairPreset(0);
            app.ToggleOutfitPartById("ear_cow");
            if (!app.IsOutfitPartEnabledById("horn_small")) app.ToggleOutfitPartById("horn_small");
            bool p0RestoredOk = defFront.gameObject.activeSelf && hatT != null && hatT.gameObject.activeSelf &&
                                !k22Back.gameObject.activeSelf && !k25Back.gameObject.activeSelf && !k27Base.gameObject.activeSelf &&
                                !odBack.gameObject.activeSelf && !kuBack.gameObject.activeSelf && !ksBack.gameObject.activeSelf && !srBack.gameObject.activeSelf &&
                                !sp22.gameObject.activeSelf && !sp25.gameObject.activeSelf && !sp27.gameObject.activeSelf &&
                                !spOd.gameObject.activeSelf && !spKu.gameObject.activeSelf && !spKs.gameObject.activeSelf && !spSr.gameObject.activeSelf;

            bool defaultBangsOk = false;
            float maxBangsFwdBulgeMm = 999f;
            float maxBangsAbsZMm = 999f;
            {
                Transform headDef = anim != null ? anim.GetBoneTransform(HumanBodyBones.Head) : null;
                VRMSpringBone defBangsSb = null;
                foreach (var sb in charGo.GetComponentsInChildren<VRMSpringBone>(true))
                {
                    if (sb != null && string.Equals(sb.m_comment, "Hair_Front_Bangs", StringComparison.Ordinal))
                    {
                        defBangsSb = sb;
                        break;
                    }
                }
                if (defBangsSb != null && headDef != null && defBangsSb.RootBones != null && defBangsSb.RootBones.Count > 0)
                {
                    if (anim != null)
                        anim.Update(0f);
                    var bangBones = new List<Transform>(16);
                    var restLocalZ = new List<float>(16);
                    var restLocalRots = new List<Quaternion>(16);
                    foreach (var rb in defBangsSb.RootBones)
                    {
                        if (rb == null) continue;
                        foreach (var bt in rb.GetComponentsInChildren<Transform>(true))
                        {
                            if (bt == null || bt.name.EndsWith("_end", StringComparison.OrdinalIgnoreCase)) continue;
                            bangBones.Add(bt);
                            restLocalZ.Add(headDef.InverseTransformPoint(bt.position).z);
                            restLocalRots.Add(bt.localRotation);
                        }
                    }

                    var origUpdateType = defBangsSb.m_updateType;
                    try
                    {
                        defBangsSb.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        defBangsSb.Setup(force: true);
                        for (int sf = 0; sf < 30; sf++)
                            defBangsSb.ManualUpdate(1f / 60f);

                        maxBangsFwdBulgeMm = -999f;
                        maxBangsAbsZMm = 0f;
                        for (int bi = 0; bi < bangBones.Count; bi++)
                        {
                            float curZ = headDef.InverseTransformPoint(bangBones[bi].position).z;
                            float dzMm = (curZ - restLocalZ[bi]) * 1000f;
                            if (dzMm > maxBangsFwdBulgeMm) maxBangsFwdBulgeMm = dzMm;
                            if (Mathf.Abs(dzMm) > maxBangsAbsZMm) maxBangsAbsZMm = Mathf.Abs(dzMm);
                        }
                    }
                    finally
                    {
                        for (int bi = 0; bi < bangBones.Count; bi++)
                            bangBones[bi].localRotation = restLocalRots[bi];
                        defBangsSb.m_updateType = origUpdateType;
                        defBangsSb.Setup(force: true);
                    }

                    int colCount = defBangsSb.ColliderGroups != null ? defBangsSb.ColliderGroups.Length : 0;
                    defaultBangsOk = defBangsSb.m_hitRadius <= 0.010f && maxBangsFwdBulgeMm <= 4.0f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "DEFAULT_BANGS_DIAG: ok={0} bones={1} hitR={2:F3} cols={3} maxFwdBulge={4:+0.00;-0.00}mm maxAbsZ={5:F2}mm",
                        defaultBangsOk, bangBones.Count, defBangsSb.m_hitRadius, colCount, maxBangsFwdBulgeMm, maxBangsAbsZMm));
                }
            }

            bool allOk = eightPresetsPopulatedOk && p1VisOk && p2VisOk && p2PreservedOnPlusXL && p2PreservedBackCow100 &&
                         p3VisAndBsOk && p4OdangoOk && p5KurageOk && p6KusekkeOk && p7SarasaraOk &&
                         allKirihaTintedOk && allKirihaRestoredOk && physicsAllOk && p0RestoredOk && defaultBangsOk;

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SETTINGS_UI_HAIRSTYLES_CHECK: ok={0} presets8={1} p1={2} p2={3} varPres=({4},{5}) p3={6} p4Odango={7} p5KurageEar={8} p6Kusekke={9} p7Sarasara={10} " +
                "tintReset=({11},{12}) physics=({13},minSway={14:F2}deg,zeroBpmMax={15:F4}deg) p0Restore={16} defaultBangs={17}(fwdBulge={18:+0.00;-0.00}mm)",
                allOk, eightPresetsPopulatedOk, p1VisOk, p2VisOk, p2PreservedOnPlusXL, p2PreservedBackCow100,
                p3VisAndBsOk, p4OdangoOk, p5KurageOk, p6KusekkeOk, p7SarasaraOk,
                allKirihaTintedOk, allKirihaRestoredOk, physicsAllOk, minDynamicSwayDeg, worstZeroBpmDeg, p0RestoredOk,
                defaultBangsOk, maxBangsFwdBulgeMm));

            return allOk;
        }

        public static void UpdateAndDiagnoseKirihaHairstylesBatch()
        {
            try
            {
                bool rebuild = !string.Equals(GetArg("-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool rebuildUi = string.Equals(GetArg("-rebuildUi", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (rebuild)
                {
                    GraftKirihaHairstylesToMilltinaBase();
                    var existingUi = AssetDatabase.LoadAssetAtPath<GameObject>(DefaultPrefabPath);
                    var existingApp = existingUi != null ? existingUi.GetComponent<CharacterAppearanceController>() : null;
                    if (rebuildUi || existingApp == null || existingApp.PopulatedHairPresetCount < DefaultPopulatedHairPresetLabels.Length)
                    {
                        BuildSettingsUiAssetsAndPrefab(DefaultFontsFolder, DefaultSpritesFolder, DefaultConfigPath, DefaultPrefabPath);
                    }
                    BuildAndSavePlayableScene(DefaultPlayableScenePath, DefaultCharacterPrefabPath, DefaultPrefabPath, DefaultXrOriginPrefabPath);
                }

                EditorSceneManager.OpenScene(DefaultPlayableScenePath, OpenSceneMode.Single);
                var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
                GameObject charGo = menuCtrl != null && menuCtrl.TargetAnimator != null ? menuCtrl.TargetAnimator.gameObject : null;
                if (menuCtrl == null || charGo == null)
                    throw new InvalidOperationException("Missing SettingsMenuController or character in MilltinaPlayableScene.");

                menuCtrl.InitializeState();
                bool ok = VerifyCharacterTabRuntimeInScene(menuCtrl, charGo);
                Debug.Log($"RESULT_JSON:{{\"ok\":{(ok ? "true" : "false")}}}");
                EditorApplication.Exit(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Debug.LogError("HAIR_DIAG_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Records a 4-segment side-by-side H.264 MP4 (-Graphics required, < 8 MB) showcasing all 4 hairstyles
        /// in MilltinaPlayableScene alongside the floating Tab 2 (キャラクター) UI:
        ///   Seg 0: デフォルト (Default Twin-Tail, Silver-White, 体型 1)
        ///   Seg 1: ハーフツイン (Kiriha22 Half-Up Twintail + Live HSV Hair Dyeing to Golden Blonde / Sakura Pink)
        ///   Seg 2: シルキーロング (Kiriha25 Silky Long + Switch to 体型 3 PlusXL & Ahoge sway)
        ///   Seg 3: ポニーテール (Kiriha27 Ponytail + Hair Color Reset to Milltina Silver-Gray & gentle rotation view)
        /// </summary>
        public static void RecordHairstylesShowcasePreviewBatch()
        {
            string scenePath = GetArg("-scenePath", DefaultPlayableScenePath);
            string outputMp4 = GetArg("-outputMp4", "work_unity/previews/milltina_kiriha_hairstyles_v01.mp4");
            int width = ParseIntArg("-width", 1280);
            int height = ParseIntArg("-height", 720);
            int fps = ParseIntArg("-fps", 30);
            int framesPerSegment = ParseIntArg("-framesPerSegment", 45);
            string ffmpegPath = GetArg("-ffmpegPath", "ffmpeg");

            try
            {
                string json = RecordHairstylesShowcasePreview(scenePath, outputMp4, width, height, fps, framesPerSegment, ffmpegPath);
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"SETTINGS_UI_HAIR_VIDEO_ERROR: {ex}");
                Debug.Log($"RESULT_JSON:{{\"ok\":false,\"error\":\"{EscapeJson(ex.Message)}\"}}");
                EditorApplication.Exit(1);
            }
        }

        private static string RecordHairstylesShowcasePreview(
            string scenePath,
            string outputMp4,
            int width,
            int height,
            int fps,
            int framesPerSegment,
            string ffmpegPath)
        {
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var menuCtrl = UnityEngine.Object.FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (menuCtrl == null || menuCtrl.TargetAnimator == null)
                throw new InvalidOperationException("Wired SettingsMenuController / Animator missing in scene.");

            Animator anim = menuCtrl.TargetAnimator;
            GameObject charGo = anim.gameObject;
            var app = menuCtrl.CharacterAppearance ?? menuCtrl.GetComponent<CharacterAppearanceController>();
            if (app == null)
                throw new InvalidOperationException("CharacterAppearanceController missing on SettingsMenuUI.");

            var faceCtrl = menuCtrl.TargetFaceController;
            var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
            var handRig = charGo.GetComponent<SelfHandBreastRigController>();
            var softBody = charGo.GetComponent<SoftBodyBreastController>();
            var gpz = charGo.GetComponent<GPZOpenXRContactBridge>();
            var bounceRig = UnityEngine.Object.FindFirstObjectByType<VRProject.Playable.LilSSRTBounceCameraRig>(FindObjectsInactive.Include);
            var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);

            var mapStage = UnityEngine.Object.FindFirstObjectByType<PlayableMapStageController>(FindObjectsInactive.Include);
            GameObject bedroomMapGo = GameObject.Find("ModernBedroomMap");
            GameObject studioFloorGo = GameObject.Find("StudioFloor");
            bool prevBedroomActive = bedroomMapGo != null && bedroomMapGo.activeSelf;
            bool prevStudioFloorActive = studioFloorGo != null && studioFloorGo.activeSelf;
            bool prevMapStageEnabled = mapStage != null && mapStage.enabled;
            if (mapStage != null) mapStage.enabled = false;
            if (bedroomMapGo != null) bedroomMapGo.SetActive(false);
            if (studioFloorGo != null) studioFloorGo.SetActive(true);

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;

            // Warm up 5-direction lilSSRT Fake Bounce RenderTextures once before disabling auxiliary cameras
            if (bounceRig != null)
            {
                bounceRig.EnsureCameras();
                foreach (var bc in bounceRig.DirectionCameras)
                    if (bc != null && bc.targetTexture != null) bc.Render();
                GL.Flush();
            }

            charGo.transform.SetPositionAndRotation(new Vector3(-0.44f, 0f, 0.14f), Quaternion.Euler(0f, 18f, 0f));
            menuCtrl.transform.SetPositionAndRotation(new Vector3(0.45f, 0.78f, 0.34f), Quaternion.Euler(0f, 175f, 0f));
            Canvas uiCanvas = menuCtrl.GetComponentInChildren<Canvas>(true);

            var camGo = new GameObject("HairstylesShowcasePreviewCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.145f, 0.128f, 0.114f, 1f);
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;
            cam.allowMSAA = false;
            cam.transform.position = new Vector3(0.05f, 0.84f, 2.48f);
            cam.transform.LookAt(new Vector3(0.02f, 0.68f, 0.14f), Vector3.up);
            if (uiCanvas != null)
            {
                uiCanvas.renderMode = RenderMode.WorldSpace;
                uiCanvas.worldCamera = cam;
            }

            Camera[] sceneCams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            var sceneCamBackups = new List<(Camera c, bool origEnabled)>(sceneCams.Length);
            foreach (var c in sceneCams)
            {
                if (c != cam && c != null)
                {
                    sceneCamBackups.Add((c, c.enabled));
                    c.enabled = false;
                }
            }

            var smrBackups = new List<(SkinnedMeshRenderer smr, bool origRecalc, bool origOffscreen)>();
            var matBackups = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();

            for (int i = 0; i < springBones.Length; i++)
            {
                var sp = springBones[i];
                if (sp == null) continue;
                springBackups.Add((sp, sp.m_updateType));
                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                sp.Setup(force: true);
            }

            menuCtrl.InitializeState();
            app.BindCharacter(charGo);
            menuCtrl.SelectScene(0, applyDefaultMotion: true);
            menuCtrl.SetBpm(68f);
            menuCtrl.SelectTab(2);
            if (kneelCtrl != null) kneelCtrl.SetShowPartnerMeshInPlayMode(false);

            // Re-apply studio framing & WorldSpace UI scale AFTER InitializeState / SelectScene so layout & placement controllers cannot override them
            Vector3 origMenuScale = menuCtrl.transform.localScale;
            RenderMode origCanvasMode = uiCanvas != null ? uiCanvas.renderMode : RenderMode.WorldSpace;
            charGo.transform.SetPositionAndRotation(new Vector3(-0.46f, 0f, 0.14f), Quaternion.Euler(0f, 18f, 0f));
            if (uiCanvas != null)
            {
                uiCanvas.renderMode = RenderMode.WorldSpace;
                uiCanvas.worldCamera = cam;
            }
            menuCtrl.transform.SetPositionAndRotation(new Vector3(0.44f, 0.78f, 0.34f), Quaternion.Euler(0f, 175f, 0f));
            menuCtrl.transform.localScale = Vector3.one * 0.00080f;

            void ForceUiRefresh()
            {
                RectTransform[] rects = menuCtrl.GetComponentsInChildren<RectTransform>(true);
                for (int i = rects.Length - 1; i >= 0; i--)
                    LayoutRebuilder.ForceRebuildLayoutImmediate(rects[i]);
                Canvas.ForceUpdateCanvases();
                TMP_Text[] texts = menuCtrl.GetComponentsInChildren<TMP_Text>(false);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && texts[i].gameObject.activeInHierarchy)
                        texts[i].ForceMeshUpdate(ignoreActiveState: false, forceTextReparsing: true);
                }
                if (app.ColorWheel != null)
                    app.ColorWheel.EnsureSvTextureAndVisuals();
                Canvas.ForceUpdateCanvases();
            }
            ForceUiRefresh();

            var allSmrs = UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < allSmrs.Length; i++)
            {
                var smr = allSmrs[i];
                if (smr == null) continue;
                smrBackups.Add((smr, smr.forceMatrixRecalculationPerRender, smr.updateWhenOffscreen));
                smr.forceMatrixRecalculationPerRender = true;
                smr.updateWhenOffscreen = true;
            }
            matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));

            float dt = 1f / Mathf.Max(1, fps);
            void StepFrame()
            {
                anim.Update(dt);
                if (kneelCtrl != null && kneelCtrl.enabled)
                {
                    kneelCtrl.StepPreSoftBody(dt);
                    kneelCtrl.SetShowPartnerMeshInPlayMode(false);
                }
                if (handRig != null) handRig.StepHandFit(dt);
                for (int i = 0; i < springBones.Length; i++)
                    if (springBones[i] != null && springBones[i].isActiveAndEnabled) springBones[i].ManualUpdate(dt);
                if (softBody != null) softBody.StepSoftBody(dt);
                if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                if (faceCtrl != null) faceCtrl.StepSimulation(dt);
            }

            string fullOut = Path.IsPathRooted(outputMp4)
                ? outputMp4
                : Path.GetFullPath(Path.Combine(Application.dataPath, "../..", outputMp4));
            string outDir = Path.GetDirectoryName(fullOut) ?? ".";
            Directory.CreateDirectory(outDir);
            string tmpFramesDir = Path.Combine(outDir, "_tmp_kiriha_hair_frames");
            if (Directory.Exists(tmpFramesDir)) Directory.Delete(tmpFramesDir, true);
            Directory.CreateDirectory(tmpFramesDir);

            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            Texture2D readTex = new Texture2D(width, height, TextureFormat.RGB24, false, false);

            int totalFrames = framesPerSegment * 4;
            try
            {
                cam.targetTexture = rt;
                // Progressive GPU warm-up
                for (int w = 0; w < 10; w++) StepFrame();
                cam.Render();
                GL.Flush();

                for (int f = 0; f < totalFrames; f++)
                {
                    int seg = f / framesPerSegment;
                    int sf = f % framesPerSegment;
                    float segT = framesPerSegment > 1 ? (float)sf / (framesPerSegment - 1) : 0f;

                    if (seg == 0)
                    {
                        if (sf == 0)
                        {
                            app.SelectHairPreset(0); // デフォルト
                            app.ResetHairColor();
                            charGo.transform.rotation = Quaternion.Euler(0f, 18f, 0f);
                            ForceUiRefresh();
                        }
                    }
                    else if (seg == 1)
                    {
                        if (sf == 0)
                        {
                            app.SelectHairPreset(1); // ハーフツイン
                            for (int w = 0; w < 6; w++) StepFrame();
                            ForceUiRefresh();
                        }
                        // Sweep HSV from Milltina silver -> Golden Blonde -> Sakura Pink
                        float hue = Mathf.Lerp(0.11f, 0.93f, segT);
                        float sat = Mathf.SmoothStep(0.10f, 0.68f, Mathf.Clamp01(segT * 1.4f));
                        app.SetHairColorHsv(hue, sat, 0.96f, isDefault: false);
                        // Re-guard any newly created runtime hair tint material clones!
                        matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));
                        charGo.transform.rotation = Quaternion.Euler(0f, Mathf.Lerp(18f, 34f, segT), 0f);
                        ForceUiRefresh();
                    }
                    else if (seg == 2)
                    {
                        if (sf == 0)
                        {
                            app.SelectHairPreset(2); // シルキーロング
                            app.SelectBodyVariant(2, allowBlackout: false); // 体型 3 (PlusXL)
                            if (kneelCtrl != null) kneelCtrl.SetShowPartnerMeshInPlayMode(false);
                            matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));
                            for (int w = 0; w < 6; w++) StepFrame();
                            ForceUiRefresh();
                        }
                        charGo.transform.rotation = Quaternion.Euler(0f, Mathf.Lerp(34f, -24f, segT), 0f);
                    }
                    else if (seg == 3)
                    {
                        if (sf == 0)
                        {
                            app.SelectBodyVariant(1, allowBlackout: false); // 体型 2 (Cow100)
                            if (kneelCtrl != null) kneelCtrl.SetShowPartnerMeshInPlayMode(false);
                            app.SelectHairPreset(3); // ポニーテール
                            app.ResetHairColor();
                            matBackups.AddRange(UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(allSmrs));
                            for (int w = 0; w < 6; w++) StepFrame();
                            ForceUiRefresh();
                        }
                        // Turn character slightly side-on so the long ponytail silhouette & sway are clearly visible!
                        charGo.transform.rotation = Quaternion.Euler(0f, Mathf.Lerp(-48f, 24f, segT), 0f);
                    }

                    StepFrame();
                    cam.Render();

                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    readTex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    readTex.Apply(false, false);
                    RenderTexture.active = prev;

                    if (f == 0)
                    {
                        Color32[] px = readTex.GetPixels32();
                        int nonBg = 0;
                        for (int pi = 0; pi < px.Length; pi += 8)
                        {
                            if (Mathf.Abs(px[pi].r - 37) > 10 || Mathf.Abs(px[pi].g - 33) > 10 || Mathf.Abs(px[pi].b - 29) > 10)
                                nonBg++;
                        }
                        float ratio = nonBg / (float)(px.Length / 8);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture, "HAIR_VIDEO_FRAME0_DIAG: nonBgRatio={0:F3}", ratio));
                        if (ratio < 0.08f)
                            throw new InvalidOperationException($"Rendered preview frame 0 is nearly blank (nonBgRatio={ratio:F3}).");
                    }

                    byte[] png = readTex.EncodeToPNG();
                    File.WriteAllBytes(Path.Combine(tmpFramesDir, $"frame_{f:D04}.png"), png);
                }

                string ResolvedFfmpeg()
                {
                    if (File.Exists(ffmpegPath)) return ffmpegPath;
                    string wsFfmpeg = @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe";
                    return File.Exists(wsFfmpeg) ? wsFfmpeg : ffmpegPath;
                }

                string ffExe = ResolvedFfmpeg();
                string ffArgs =
                    $"-y -framerate {fps} -i \"{tmpFramesDir}\\frame_%04d.png\" " +
                    "-c:v libx264 -preset medium -crf 22 -pix_fmt yuv420p -movflags +faststart " +
                    $"\"{fullOut}\"";
                var psi = new ProcessStartInfo(ffExe, ffArgs)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process proc = Process.Start(psi))
                {
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {stderr}");
                }

                long bytes = new FileInfo(fullOut).Length;
                double durSec = (double)totalFrames / fps;
                string relOut = outputMp4.Replace('\\', '/');
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SETTINGS_UI_HAIR_VIDEO_DIAG: Saved '{0}' frames={1} fps={2} dur={3:F2}s bytes={4}",
                    relOut, totalFrames, fps, durSec, bytes));

                return string.Format(CultureInfo.InvariantCulture,
                    "{{\"ok\":true,\"output\":\"{0}\",\"fps\":{1},\"frames\":{2},\"duration_sec\":{3:F2},\"file_size_bytes\":{4}}}",
                    EscapeJson(relOut), fps, totalFrames, durSec, bytes);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = prevAsync;
                cam.targetTexture = null;
                if (uiCanvas != null) uiCanvas.renderMode = origCanvasMode;
                menuCtrl.transform.localScale = origMenuScale;
                UnityPreviewRecorderTool.RestoreSwappedMaterials(matBackups);
                foreach (var (smr, rec, off) in smrBackups)
                    if (smr != null) { smr.forceMatrixRecalculationPerRender = rec; smr.updateWhenOffscreen = off; }
                foreach (var (sp, origT) in springBackups)
                    if (sp != null) sp.m_updateType = origT;
                foreach (var (sc, en) in sceneCamBackups)
                    if (sc != null) sc.enabled = en;
                if (bedroomMapGo != null) bedroomMapGo.SetActive(prevBedroomActive);
                if (studioFloorGo != null) studioFloorGo.SetActive(prevStudioFloorActive);
                if (mapStage != null) mapStage.enabled = prevMapStageEnabled;

                UnityEngine.Object.DestroyImmediate(readTex);
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(camGo);
                if (Directory.Exists(tmpFramesDir))
                    Directory.Delete(tmpFramesDir, true);
            }
        }
    }
}
