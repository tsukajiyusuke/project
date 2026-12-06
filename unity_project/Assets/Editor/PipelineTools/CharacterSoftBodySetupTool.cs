using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// Reusable, parameterized Unity Editor tool for setting up Humanoid characters with:
    ///   - Shared body/limb VRMSpringBoneColliderGroups (reusable across breast, hair, skirt, and clothing)
    ///   - UniVRM 0.x VRMSpringBone + SoftBodyBreastController (tayuntayun_soft base, No_bra body shapes)
    ///   - Kinematic body surface colliders for non-penetrating VR PhysicsHandFollower push-back
    ///   - Base Prefab + Body Shape Prefab Variants + Interactive Test Scene
    /// </summary>
    public static class CharacterSoftBodySetupTool
    {
        private const string DefaultMilltinaFbxPath = "Assets/GameCharacters/Milltina/Milltina.fbx";
        private const string DefaultMilltinaOutputDir = "Assets/GameCharacters/Milltina";
        private const string DefaultPresetPath = "Assets/GameCharacters/Common/SoftBody/SoftBodyPreset_TayunTayunSoft.asset";
        private const string DefaultTestScenePath = "Assets/Scenes/MilltinaSoftBodyTest.unity";

        [MenuItem("Tools/PipelineTools/Setup Milltina SoftBody & Test Scene")]
        public static void RunMilltinaSetupMenu()
        {
            RunMilltinaSetupInternal();
        }

        /// <summary>
        /// Batchmode entry point:
        /// Unity.exe -batchmode -quit -nographics -projectPath ... -executeMethod VRGame.Editor.PipelineTools.CharacterSoftBodySetupTool.RunMilltinaSetupBatch
        /// </summary>
        public static void RunMilltinaSetupBatch()
        {
            try
            {
                RunMilltinaSetupInternal();
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError($"PIPELINE_ERROR: {ex}");
                EditorApplication.Exit(1);
            }
        }

        private static void RunMilltinaSetupInternal()
        {
            if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), DefaultMilltinaFbxPath)))
            {
                throw new FileNotFoundException($"Character FBX not found at {DefaultMilltinaFbxPath}");
            }

            // 1. Configure FBX Humanoid import settings
            ConfigureCharacterFbxImport(DefaultMilltinaFbxPath);

            // 2. Ensure reusable tayuntayun_soft preset asset
            SoftBodyBreastPreset preset = EnsurePresetAsset(DefaultPresetPath);

            // 3. Build Base Prefab + 3 No_bra Prefab Variants
            string basePrefabPath = $"{DefaultMilltinaOutputDir}/Milltina_Base.prefab";
            SetupCharacterBasePrefab(
                fbxAssetPath: DefaultMilltinaFbxPath,
                basePrefabPath: basePrefabPath,
                preset: preset,
                out int sharedColliderGroupCount,
                out int totalSphereColliders,
                out int skinnedMeshCount);

            var variants = new (string fileName, MilltinaNoBraBodyShape shape)[]
            {
                ("Milltina_NoBra_Big100_Cow100.prefab", MilltinaNoBraBodyShape.NoBra_Big100_Cow100),
                ("Milltina_NoBra_Big100_Cow0.prefab", MilltinaNoBraBodyShape.NoBra_Big100_Cow0),
                ("Milltina_NoBra_Big0_Cow100.prefab", MilltinaNoBraBodyShape.NoBra_Big0_Cow100)
            };

            var variantPaths = new List<string>();
            foreach (var v in variants)
            {
                string variantPath = $"{DefaultMilltinaOutputDir}/{v.fileName}";
                CreateBodyShapeVariant(basePrefabPath, variantPath, v.shape);
                variantPaths.Add(variantPath);
            }

            // 4. Build Interactive Test Scene
            BuildSoftBodyTestScene(variantPaths.ToArray(), DefaultTestScenePath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            string json = "{"
                + $"\"fbx\":\"{DefaultMilltinaFbxPath}\","
                + $"\"preset\":\"{DefaultPresetPath}\","
                + $"\"base_prefab\":\"{basePrefabPath}\","
                + $"\"variants\":[\"{string.Join("\",\"", variantPaths)}\"],"
                + $"\"test_scene\":\"{DefaultTestScenePath}\","
                + $"\"shared_collider_groups\":{sharedColliderGroupCount},"
                + $"\"total_spring_sphere_colliders\":{totalSphereColliders},"
                + $"\"skinned_meshes\":{skinnedMeshCount}"
                + "}";
            Debug.Log("PIPELINE_RESULT_JSON:" + json);
        }

        public static void ConfigureCharacterFbxImport(string fbxAssetPath)
        {
            AssetDatabase.ImportAsset(fbxAssetPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(fbxAssetPath) as ModelImporter;
            if (importer == null)
            {
                throw new InvalidOperationException($"Failed to get ModelImporter for {fbxAssetPath}");
            }

            bool changed = false;
            if (importer.animationType != ModelImporterAnimationType.Human)
            {
                importer.animationType = ModelImporterAnimationType.Human;
                changed = true;
            }
            if (importer.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                changed = true;
            }
            if (!importer.importBlendShapes)
            {
                importer.importBlendShapes = true;
                changed = true;
            }
            if (importer.importCameras)
            {
                importer.importCameras = false;
                changed = true;
            }
            if (importer.importLights)
            {
                importer.importLights = false;
                changed = true;
            }
            if (importer.materialLocation != ModelImporterMaterialLocation.InPrefab)
            {
                importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
                changed = true;
            }

            if (changed)
            {
                importer.SaveAndReimport();
            }
        }

        public static SoftBodyBreastPreset EnsurePresetAsset(string presetAssetPath)
        {
            EnsureAssetFolderExists(Path.GetDirectoryName(presetAssetPath)?.Replace("\\", "/"));
            var preset = AssetDatabase.LoadAssetAtPath<SoftBodyBreastPreset>(presetAssetPath);
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SoftBodyBreastPreset>();
                preset.ResetToTayunTayunSoftDefaults();
                AssetDatabase.CreateAsset(preset, presetAssetPath);
            }
            else
            {
                preset.ResetToTayunTayunSoftDefaults();
                EditorUtility.SetDirty(preset);
            }
            return preset;
        }

        public static void SetupCharacterBasePrefab(
            string fbxAssetPath,
            string basePrefabPath,
            SoftBodyBreastPreset preset,
            out int sharedColliderGroupCount,
            out int totalSphereColliders,
            out int skinnedMeshCount)
        {
            var fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxAssetPath);
            if (fbxAsset == null)
            {
                throw new InvalidOperationException($"Could not load FBX GameObject at {fbxAssetPath}");
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset);
            try
            {
                instance.name = Path.GetFileNameWithoutExtension(basePrefabPath);

                Transform armature = FindTransformByName(instance.transform, "Armature") ?? instance.transform;
                Transform hips = FindTransformByName(armature, "Hips");
                Transform spine = FindTransformByName(armature, "Spine");
                Transform chest = FindTransformByName(armature, "Chest");
                Transform head = FindTransformByName(armature, "Head");
                Transform upperArmL = FindTransformByName(armature, "Upper_arm_L");
                Transform upperArmR = FindTransformByName(armature, "Upper_arm_R");
                Transform lowerArmL = FindTransformByName(armature, "Lower_arm_L");
                Transform lowerArmR = FindTransformByName(armature, "Lower_arm_R");
                Transform upperLegL = FindTransformByName(armature, "Upper_leg_L");
                Transform upperLegR = FindTransformByName(armature, "Upper_leg_R");
                Transform breastL = FindTransformByName(armature, "Breast_L");
                Transform breastR = FindTransformByName(armature, "Breast_R");

                if (chest == null || breastL == null || breastR == null)
                {
                    throw new InvalidOperationException(
                        $"Required bones missing: Chest={chest != null}, Breast_L={breastL != null}, Breast_R={breastR != null}");
                }

                // 1. Create SpringCenter directly under character root (prevents world-move/teleport explosions)
                GameObject springCenterGo = new GameObject("SpringCenter");
                springCenterGo.transform.SetParent(instance.transform, false);
                springCenterGo.transform.localPosition = Vector3.zero;
                springCenterGo.transform.localRotation = Quaternion.identity;

                // 2. Configure shared body/limb VRMSpringBoneColliderGroups (reusable by breast, hair, skirt, clothing)
                var colliderGroups = new List<VRMSpringBoneColliderGroup>();
                totalSphereColliders = 0;

                totalSphereColliders += AddColliderGroup(colliderGroups, head, new[]
                {
                    Sphere(new Vector3(0f, 0.08f, 0.00f), 0.11f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, chest, new[]
                {
                    Sphere(new Vector3(0f, 0.05f, 0.00f), 0.105f),
                    Sphere(new Vector3(0f, 0.13f, 0.00f), 0.095f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, spine, new[]
                {
                    Sphere(new Vector3(0f, 0.05f, 0.00f), 0.10f)
                });
                totalSphereColliders += AddColliderGroup(colliderGroups, hips, new[]
                {
                    Sphere(new Vector3(0f, 0.02f, 0.00f), 0.115f)
                });
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperArmL, lowerArmL, 0.045f, 3);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperArmR, lowerArmR, 0.045f, 3);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, lowerArmL, null, 0.038f, 2, 0.14f);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, lowerArmR, null, 0.038f, 2, 0.14f);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperLegL, null, 0.072f, 3, 0.24f);
                totalSphereColliders += AddLimbColliderGroup(colliderGroups, upperLegR, null, 0.072f, 3, 0.24f);

                sharedColliderGroupCount = colliderGroups.Count;

                // 3. Create clean single-segment SpringBone proxy roots under Chest
                //    (Avoids simulating Milltina's backward-folding Breast_L.001 / .002 tip bones directly)
                Transform proxyRootL = CreateBreastSpringProxy(chest, breastL, "BreastSpringRoot_L", "BreastSpringTip_L", 0.151f);
                Transform proxyRootR = CreateBreastSpringProxy(chest, breastR, "BreastSpringRoot_R", "BreastSpringTip_R", 0.151f);

                // 4. Attach reusable UniVRM VRMSpringBone container under root
                GameObject secondaryGo = new GameObject("SecondaryMotion_SpringBones");
                secondaryGo.transform.SetParent(instance.transform, false);
                var breastSpring = secondaryGo.AddComponent<VRMSpringBone>();
                breastSpring.m_comment = "Breast_SoftBody_Primary (Shared Colliders Reusable for Hair/Skirt)";
                breastSpring.m_center = springCenterGo.transform;
                breastSpring.m_stiffnessForce = preset.springStiffness;
                breastSpring.m_dragForce = preset.springDrag;
                breastSpring.m_gravityPower = preset.springGravityPower;
                breastSpring.m_gravityDir = Vector3.down;
                breastSpring.m_hitRadius = 0.052f;
                breastSpring.m_updateType = VRMSpringBone.SpringBoneUpdateType.LateUpdate;
                breastSpring.RootBones = new List<Transform> { proxyRootL, proxyRootR };
                breastSpring.ColliderGroups = colliderGroups.ToArray();

                // 5. Add Kinematic PhysX surface colliders on Chest/Arms/Breasts so PhysicsHandFollower is pushed back cleanly
                AttachKinematicBodyCollider(chest, new Vector3(0f, 0.08f, -0.01f), 0.115f, "BodySurfaceCollider_Chest");
                AttachKinematicLimbCollider(upperArmL, lowerArmL, 0.045f, "BodySurfaceCollider_UpperArm_L");
                AttachKinematicLimbCollider(upperArmR, lowerArmR, 0.045f, "BodySurfaceCollider_UpperArm_R");
                SphereCollider surfL = AttachKinematicBreastCollider(breastL, chest, 0.055f, "BreastSurfaceCollider_L");
                SphereCollider surfR = AttachKinematicBreastCollider(breastR, chest, 0.055f, "BreastSurfaceCollider_R");

                // 6. Wire SoftBodyBreastController
                var controller = instance.AddComponent<SoftBodyBreastController>();
                controller.preset = preset;
                controller.bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
                controller.rigTuning = BodyShapeRigTuning.CreateDefault(MilltinaNoBraBodyShape.NoBra_Big100_Cow100);
                controller.deactivateBraMeshForNoBra = true;
                controller.contactMode = ContactInteractionMode.Subtle;
                controller.enableGrab = false;
                controller.characterRoot = instance.transform;
                controller.chestBone = chest;
                controller.breastLeft = breastL;
                controller.breastRight = breastR;
                controller.springProxyLeft = proxyRootL;
                controller.springProxyRight = proxyRootR;
                controller.breastSpringBone = breastSpring;
                controller.surfaceColliderLeft = surfL;
                controller.surfaceColliderRight = surfR;
                controller.ApplyBodyShape();

                // Upgrade materials to URP Lit if needed so character renders cleanly under URP without magenta fallback
                EnsureUrpCompatibleMaterials(instance);

                skinnedMeshCount = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length;

                EnsureAssetFolderExists(Path.GetDirectoryName(basePrefabPath)?.Replace("\\", "/"));
                PrefabUtility.SaveAsPrefabAsset(instance, basePrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        public static void CreateBodyShapeVariant(
            string basePrefabPath,
            string variantPrefabPath,
            MilltinaNoBraBodyShape shape)
        {
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePrefabPath);
            if (basePrefab == null)
            {
                throw new InvalidOperationException($"Base prefab not found at {basePrefabPath}");
            }

            GameObject variantInstance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
            try
            {
                variantInstance.name = Path.GetFileNameWithoutExtension(variantPrefabPath);
                var ctrl = variantInstance.GetComponent<SoftBodyBreastController>();
                if (ctrl != null)
                {
                    ctrl.SetBodyShape(shape, reinitializeRest: false);
                }

                PrefabUtility.SaveAsPrefabAsset(variantInstance, variantPrefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(variantInstance);
            }
        }

        public static void BuildSoftBodyTestScene(string[] variantPrefabPaths, string scenePath)
        {
            EnsureAssetFolderExists(Path.GetDirectoryName(scenePath)?.Replace("\\", "/"));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // Lighting
            GameObject lightGo = new GameObject("Directional Light");
            var dirLight = lightGo.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.intensity = 1.25f;
            lightGo.transform.rotation = Quaternion.Euler(40f, -30f, 0f);

            // Camera framed cleanly on Milltina front-3/4 upper/full body
            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.fieldOfView = 38f;
            cam.nearClipPlane = 0.05f;
            camGo.transform.position = new Vector3(0.32f, 0.96f, 1.35f);
            camGo.transform.LookAt(new Vector3(0f, 0.82f, 0f));

            // Floor plane at Y = 0
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "TestFloor";
            floor.transform.position = Vector3.zero;
            floor.transform.localScale = new Vector3(0.5f, 1f, 0.5f);
            AssignSavedUrpMaterial(floor.GetComponent<Renderer>(), "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestFloor.mat", new Color(0.28f, 0.30f, 0.34f, 1f));

            // Character Posture Pivot
            GameObject pivot = new GameObject("CharacterPosturePivot");
            pivot.transform.position = Vector3.zero;

            var variantObjects = new List<GameObject>();
            for (int i = 0; i < variantPrefabPaths.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(variantPrefabPaths[i]);
                if (prefab == null) continue;
                GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                inst.transform.SetParent(pivot.transform, false);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.SetActive(i == 0);
                variantObjects.Add(inst);
            }

            // Non-penetrating Target-Follower VR Physics Hand test rig
            Vector3 handStartPos = new Vector3(0.055f, 0.84f, 0.23f);

            GameObject handTargetGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            handTargetGo.name = "TestVRHand_TargetGhost";
            handTargetGo.transform.position = handStartPos;
            handTargetGo.transform.localScale = Vector3.one * 0.065f;
            UnityEngine.Object.DestroyImmediate(handTargetGo.GetComponent<Collider>());
            var ghostRenderer = handTargetGo.GetComponent<Renderer>();
            AssignSavedUrpMaterial(ghostRenderer, "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestHandGhost.mat", new Color(1f, 0.9f, 0.2f, 0.45f), transparent: true);
            ghostRenderer.enabled = false;

            GameObject physicsHandGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            physicsHandGo.name = "TestVRHand_PhysicsFollower";
            physicsHandGo.transform.position = handStartPos;
            physicsHandGo.transform.localScale = Vector3.one * 0.08f;
            AssignSavedUrpMaterial(physicsHandGo.GetComponent<Renderer>(), "Assets/GameCharacters/Common/SoftBody/TestMaterials/TestPhysicsHand.mat", new Color(0.2f, 0.85f, 1f, 1f));
            var handCol = physicsHandGo.GetComponent<SphereCollider>();
            handCol.radius = 0.5f; // local scale 0.08 -> world radius 0.04m
            var handRb = physicsHandGo.AddComponent<Rigidbody>();
            handRb.useGravity = false;
            handRb.isKinematic = false;
            handRb.interpolation = RigidbodyInterpolation.Interpolate;
            handRb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var contactSrc = physicsHandGo.AddComponent<SoftBodyContactSource>();
            contactSrc.radius = 0.04f;
            contactSrc.trackingTarget = handTargetGo.transform;

            var follower = physicsHandGo.AddComponent<PhysicsHandFollower>();
            follower.targetTransform = handTargetGo.transform;
            follower.ghostIndicatorRenderer = ghostRenderer;

            // Interactive Test Harness
            GameObject harnessGo = new GameObject("SoftBodyTestHarness");
            var harness = harnessGo.AddComponent<SoftBodyTestHarness>();
            harness.variantInstances = variantObjects.ToArray();
            harness.posturePivot = pivot.transform;
            harness.handTargetTransform = handTargetGo.transform;
            harness.physicsHand = follower;
            harness.handContactSource = contactSrc;

            EditorSceneManager.SaveScene(scene, scenePath);
        }

        private static Transform CreateBreastSpringProxy(
            Transform chest,
            Transform breastBone,
            string rootName,
            string tipName,
            float springLength)
        {
            GameObject rootGo = new GameObject(rootName);
            rootGo.transform.SetParent(chest, false);
            rootGo.transform.position = breastBone.position;

            Vector3 forwardWorld = chest.forward;
            if (breastBone.childCount > 0)
            {
                Vector3 toChild = breastBone.GetChild(0).position - breastBone.position;
                if (toChild.sqrMagnitude > 1e-6f)
                {
                    forwardWorld = toChild.normalized;
                }
            }
            rootGo.transform.rotation = Quaternion.LookRotation(forwardWorld, chest.up);

            GameObject tipGo = new GameObject(tipName);
            tipGo.transform.SetParent(rootGo.transform, false);
            tipGo.transform.localPosition = new Vector3(0f, 0f, springLength);
            tipGo.transform.localRotation = Quaternion.identity;

            return rootGo.transform;
        }

        private static VRMSpringBoneColliderGroup.SphereCollider Sphere(Vector3 offset, float radius)
        {
            return new VRMSpringBoneColliderGroup.SphereCollider
            {
                Offset = offset,
                Radius = radius
            };
        }

        private static int AddColliderGroup(
            List<VRMSpringBoneColliderGroup> groups,
            Transform bone,
            VRMSpringBoneColliderGroup.SphereCollider[] spheres)
        {
            if (bone == null || spheres == null || spheres.Length == 0) return 0;
            var grp = bone.gameObject.GetComponent<VRMSpringBoneColliderGroup>();
            if (grp == null) grp = bone.gameObject.AddComponent<VRMSpringBoneColliderGroup>();
            grp.Colliders = spheres;
            groups.Add(grp);
            return spheres.Length;
        }

        private static int AddLimbColliderGroup(
            List<VRMSpringBoneColliderGroup> groups,
            Transform startBone,
            Transform endBone,
            float radius,
            int count,
            float fallbackLength = 0.18f)
        {
            if (startBone == null || count <= 0) return 0;

            Vector3 localDir;
            float length;
            if (endBone != null && endBone.parent == startBone && endBone.localPosition.sqrMagnitude > 1e-6f)
            {
                length = endBone.localPosition.magnitude;
                localDir = endBone.localPosition / length;
            }
            else if (startBone.childCount > 0 && startBone.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                Vector3 cp = startBone.GetChild(0).localPosition;
                length = cp.magnitude;
                localDir = cp / length;
            }
            else
            {
                localDir = Vector3.up;
                length = fallbackLength;
            }

            var spheres = new VRMSpringBoneColliderGroup.SphereCollider[count];
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : (i + 0.5f) / count;
                spheres[i] = Sphere(localDir * (length * t), radius);
            }
            return AddColliderGroup(groups, startBone, spheres);
        }

        private static void AttachKinematicBodyCollider(Transform parent, Vector3 localOffset, float radius, string name)
        {
            if (parent == null) return;
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localOffset;
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var col = go.AddComponent<SphereCollider>();
            col.radius = radius;
        }

        private static void AttachKinematicLimbCollider(Transform startBone, Transform endBone, float radius, string name)
        {
            if (startBone == null) return;
            GameObject go = new GameObject(name);
            go.transform.SetParent(startBone, false);

            Vector3 dir = Vector3.up;
            float len = 0.18f;
            if (endBone != null && endBone.parent == startBone && endBone.localPosition.sqrMagnitude > 1e-6f)
            {
                len = endBone.localPosition.magnitude;
                dir = endBone.localPosition / len;
            }
            go.transform.localPosition = dir * (len * 0.5f);
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir);

            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var cap = go.AddComponent<CapsuleCollider>();
            cap.radius = radius;
            cap.height = Mathf.Max(radius * 2f, len);
            cap.direction = 1;
        }

        private static SphereCollider AttachKinematicBreastCollider(Transform breastBone, Transform chestBone, float radius, string name)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(breastBone, false);

            Vector3 offset = Vector3.zero;
            if (breastBone.childCount > 0 && breastBone.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                offset = breastBone.GetChild(0).localPosition * 0.5f;
            }
            else if (chestBone != null)
            {
                offset = breastBone.InverseTransformDirection(chestBone.forward) * 0.06f;
            }
            go.transform.localPosition = offset;

            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var col = go.AddComponent<SphereCollider>();
            col.radius = radius;
            return col;
        }

        private static void EnsureUrpCompatibleMaterials(GameObject root)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                bool modified = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && !AssetDatabase.IsSubAsset(mats[i]) &&
                        mats[i].shader != null && mats[i].shader.name == "Standard")
                    {
                        mats[i].shader = urpLit;
                        modified = true;
                    }
                }
                if (modified)
                {
                    r.sharedMaterials = mats;
                }
            }
        }

        private static void AssignSavedUrpMaterial(Renderer renderer, string matAssetPath, Color color, bool transparent = false)
        {
            if (renderer == null) return;
            EnsureAssetFolderExists(Path.GetDirectoryName(matAssetPath)?.Replace("\\", "/"));
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matAssetPath);
            if (mat == null)
            {
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Sprites/Default");
                if (urpLit == null) return;
                mat = new Material(urpLit);
                AssetDatabase.CreateAsset(mat, matAssetPath);
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            else mat.color = color;

            if (transparent && mat.HasProperty("_Surface"))
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.renderQueue = 3000;
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            EditorUtility.SetDirty(mat);
            renderer.sharedMaterial = mat;
        }

        private static Transform FindTransformByName(Transform root, string targetName)
        {
            if (root == null) return null;
            if (root.name == targetName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindTransformByName(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void EnsureAssetFolderExists(string assetFolderPath)
        {
            if (string.IsNullOrEmpty(assetFolderPath)) return;
            string[] parts = assetFolderPath.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = $"{current}/{parts[i]}";
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }
                current = next;
            }
        }
    }
}
