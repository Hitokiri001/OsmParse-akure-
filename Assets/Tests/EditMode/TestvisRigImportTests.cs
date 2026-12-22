using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.EventSystems;

public class TestvisRigImportTests
{
    const string ModelGuid = "1a218524896842cdca7701113e998091";
    const string ModelPath = "Assets/Characters/Testvis/Testvis.fbx";
    const string AnimationFolder = "Assets/Characters/Animations/Testvis";
    const string ControllerPath = "Assets/Characters/Animations/TestvisMovement.controller";
    const string ScenePath = "Assets/Scenes/SampleScene.unity";
    const string FreeLookPrefabPath = "Assets/TPS/ControllerPrefab/FreeLook Camera.prefab";

    [Test]
    public void TestvisModelAndAnimationClipsImportAsHumanoid()
    {
        Assert.AreEqual(ModelPath, AssetDatabase.GUIDToAssetPath(ModelGuid),
            "The player model GUID no longer resolves to the configured model path.");
        ModelImporter modelImporter = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        Assert.IsNotNull(modelImporter, "Testvis model importer is missing.");
        Assert.AreEqual(ModelImporterAnimationType.Human, modelImporter.animationType);

        Avatar modelAvatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath)
            .OfType<Avatar>()
            .FirstOrDefault();
        Assert.IsNotNull(modelAvatar, "Testvis model Avatar is missing.");
        Assert.IsTrue(modelAvatar.isValid, "Testvis model Avatar is invalid.");
        Assert.IsTrue(modelAvatar.isHuman, "Testvis model Avatar is not Humanoid.");
        Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                modelAvatar, out string avatarGuid, out long avatarLocalId),
            "The player Avatar is not a persistent model subasset.");
        Assert.AreEqual(ModelGuid, avatarGuid, "The Avatar subasset belongs to a different model.");
        Assert.Greater(avatarLocalId, 0, "The player Avatar subasset has no local file identifier.");
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        Assert.IsNotNull(model, "Testvis model prefab is missing.");
        Animator modelAnimator = model.GetComponentInChildren<Animator>();
        Assert.IsNotNull(modelAnimator, "Testvis model Animator is missing.");
        Assert.AreSame(modelAvatar, modelAnimator.avatar, "Model Animator uses a different Avatar.");

        foreach (SkinnedMeshRenderer renderer in model.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Assert.IsNotNull(renderer.sharedMesh, $"{renderer.name} has no skinned mesh.");
            Assert.IsNotNull(renderer.rootBone, $"{renderer.name} has no root bone.");
            Assert.IsNotEmpty(renderer.bones, $"{renderer.name} has no skinning bones.");
            Assert.AreEqual(renderer.bones.Length, renderer.sharedMesh.bindposes.Length,
                $"{renderer.name} bone and bind-pose counts differ.");
            Assert.Greater(renderer.bounds.size.y, 1f,
                $"{renderer.name} does not render upright at its imported scale.");
        }

        string[] requiredBones =
        {
            "Hips",
            "LeftUpperLeg",
            "LeftLowerLeg",
            "LeftFoot",
            "RightUpperLeg",
            "RightLowerLeg",
            "RightFoot"
        };
        string[] modelMapping = GetMapping(modelAvatar, requiredBones);
        var modelSkeleton = modelAvatar.humanDescription.skeleton
            .ToDictionary(bone => bone.name);

        foreach (string fileName in new[]
                 {
                     "Testvis@Idle.fbx",
                     "Testvis@Standard Walk.fbx",
                     "Testvis@Fast Run.fbx",
                     "Testvis@Jumping Up.fbx"
                 })
        {
            string path = $"{AnimationFolder}/{fileName}";
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            Assert.IsNotNull(importer, $"Animation importer is missing: {path}");
            Assert.AreEqual(ModelImporterAnimationType.Human, importer.animationType, path);
            Assert.IsNotEmpty(AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>(),
                $"Animation clip is missing: {path}");

            Assert.AreEqual(ModelImporterAvatarSetup.CopyFromOther, importer.avatarSetup, path);
            Assert.AreSame(modelAvatar, importer.sourceAvatar,
                $"{path} must copy the player's Avatar for Humanoid retargeting.");
            Assert.IsTrue(importer.importAnimation, $"{path} must import animation clips.");
            foreach (string boneName in new[]
                     {
                         "mixamorig:Hips",
                         "mixamorig:LeftUpLeg",
                         "mixamorig:LeftLeg",
                         "mixamorig:RightUpLeg",
                         "mixamorig:RightLeg"
                     })
            {
                if (modelSkeleton.TryGetValue(boneName, out SkeletonBone modelBone))
                {
                    TestContext.WriteLine(
                        $"{fileName} {boneName}: playerRestRotation={modelBone.rotation}, " +
                        $"playerRestPosition={modelBone.position}");
                }
            }

            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
                .OfType<AnimationClip>()
                .First(candidate => !candidate.name.StartsWith("__preview__"));
            Assert.IsTrue(clip.humanMotion, $"{path} is not imported as a Humanoid clip.");
        }

        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        Assert.IsNotNull(controller, "Testvis Animator Controller is missing.");
        Assert.AreEqual(1f, controller.layers[0].defaultWeight,
            "The base Animator layer must be enabled for motions to animate the model.");
        CollectionAssert.AreEquivalent(
            new[] { "Speed", "Grounded", "Jump" },
            controller.parameters.Select(parameter => parameter.name));
    }

    [Test]
    public void ActiveSceneUsesTheTestvisControllerAndNonInvertedCameraOrbit()
    {
        Type freeLookType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("Cinemachine.CinemachineFreeLook"))
            .First(type => type != null);

        GameObject cameraPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FreeLookPrefabPath);
        Assert.IsNotNull(cameraPrefab, "The reusable FreeLook Camera prefab is missing.");
        Component prefabFreeLook = cameraPrefab.GetComponent(freeLookType);
        Assert.IsNotNull(prefabFreeLook, "The FreeLook Camera prefab has no FreeLook component.");
        AssertFreeLookXInputNotInverted(prefabFreeLook, "FreeLook Camera prefab");

        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            GameObject player = scene.GetRootGameObjects().First(root => root.name == "Player");
            Transform visual = player.transform.Find("Testvis");
            Assert.IsNotNull(visual, "The active Player has no Testvis child.");
            Animator animator = visual.GetComponentInChildren<Animator>();
            Assert.IsNotNull(animator, "The active Testvis model has no Animator.");
            Avatar modelAvatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath)
                .OfType<Avatar>()
                .First();
            Assert.AreSame(modelAvatar, animator.avatar,
                "The active Animator must use the newly imported model's Humanoid Avatar.");
            Assert.IsTrue(animator.avatar.isValid && animator.avatar.isHuman,
                "The active Animator Avatar must be a valid Humanoid Avatar.");
            Component animationDriver = player.GetComponent(GetAnimationDriverType());
            Assert.IsNotNull(animationDriver, "The Player has no HumanoidAnimationDriver.");
            Assert.AreSame(animator, GetDrivenAnimator(animationDriver),
                "The Player animation driver must target the active Testvis Animator.");
            Assert.IsTrue(animator.isActiveAndEnabled,
                "The Player animation driver target must be active.");
            Assert.AreSame(
                AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath),
                animator.runtimeAnimatorController,
                "The active Player is not using TestvisMovement.");
            AnimatorController activeController =
                AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var controllerStates = activeController.layers[0].stateMachine.states
                .ToDictionary(state => state.state.name, state => state.state);
            foreach (var stateClip in new[]
                     {
                         (State: "Walk", Path: $"{AnimationFolder}/Testvis@Standard Walk.fbx"),
                         (State: "Run", Path: $"{AnimationFolder}/Testvis@Fast Run.fbx"),
                         (State: "Jump", Path: $"{AnimationFolder}/Testvis@Jumping Up.fbx")
                     })
            {
                AnimationClip importedClip = AssetDatabase.LoadAllAssetsAtPath(stateClip.Path)
                    .OfType<AnimationClip>()
                    .First(clip => !clip.name.StartsWith("__preview__"));
                Assert.IsTrue(importedClip.humanMotion,
                    $"{stateClip.Path} is not imported as a Humanoid clip.");
                ModelImporter clipImporter = AssetImporter.GetAtPath(stateClip.Path) as ModelImporter;
                Assert.AreEqual(ModelImporterAvatarSetup.CopyFromOther, clipImporter.avatarSetup);
                Assert.AreSame(modelAvatar, clipImporter.sourceAvatar);
                Assert.AreSame(importedClip, controllerStates[stateClip.State].motion,
                    $"The {stateClip.State} state does not use its newly imported clip.");
            }
            Assert.Less(Vector3.Distance(visual.localScale, Vector3.one), 0.001f,
                "The active visual prefab has a non-unit scale.");
            Assert.Less(Quaternion.Angle(visual.localRotation, Quaternion.identity), 0.01f,
                "The active visual prefab has an unexpected rotation.");

            Component freeLook = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren(freeLookType, true))
                .Cast<Component>()
                .First(camera => camera.gameObject.name == "FreeLook Camera");
            AssertFreeLookXInputNotInverted(freeLook, "Active scene FreeLook Camera");
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    static void AssertFreeLookXInputNotInverted(Component freeLook, string description)
    {
        Type freeLookType = freeLook.GetType();
        object xAxis = freeLookType.GetField("m_XAxis").GetValue(freeLook);
        bool invertInput = (bool)xAxis.GetType()
            .GetField("m_InvertInput").GetValue(xAxis);
        Assert.IsFalse(invertInput,
            $"{description} must not invert rightward touch look input.");
    }

    static Type GetAnimationDriverType()
    {
        Type type = Type.GetType("HumanoidAnimationDriver, Assembly-CSharp");
        Assert.IsNotNull(type, "HumanoidAnimationDriver type is missing.");
        return type;
    }

    static Animator GetDrivenAnimator(Component animationDriver)
    {
        return (Animator)animationDriver.GetType().GetField("Animator").GetValue(animationDriver);
    }

    static void SetDriverMotion(Component animationDriver, float speed, bool grounded)
    {
        animationDriver.GetType().GetMethod("SetMotion")
            .Invoke(animationDriver, new object[] { speed, grounded });
    }

    [Test]
    public void TouchDragMapsToTheSameCameraAxisDirection()
    {
        GameObject zoneObject = new GameObject("TestvisLookZoneTest");
        Type zoneType = Type.GetType("TouchLookZone, Assembly-CSharp");
        Component zone = zoneObject.AddComponent(zoneType);
        try
        {
            zoneType.GetField("Sensitivity").SetValue(zone, 0.15f);
            zoneType.GetMethod("OnPointerDown")
                .Invoke(zone, new object[] { new PointerEventData(null) { pointerId = 2, position = Vector2.zero } });
            zoneType.GetMethod("OnDrag")
                .Invoke(zone, new object[] { new PointerEventData(null) { pointerId = 2, position = new Vector2(10f, 20f) } });
            Vector2 look = (Vector2)zoneType.GetMethod("ConsumeDelta").Invoke(zone, null);

            Assert.AreEqual(1.5f, look.x, 0.001f);
            Assert.AreEqual(3f, look.y, 0.001f);
            Type providerType = Type.GetType("CinemachineTouchInputProvider, Assembly-CSharp");
            MethodInfo mapLookAxis = providerType.GetMethod("MapLookAxis");
            Assert.AreEqual(look.x, mapLookAxis.Invoke(null, new object[] { look, 0, false }));
            Assert.AreEqual(look.y, mapLookAxis.Invoke(null, new object[] { look, 1, false }));
            Assert.AreEqual(-look.y, mapLookAxis.Invoke(null, new object[] { look, 1, true }));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(zoneObject);
        }
    }

    [UnityTest]
    public IEnumerator AnimatorPlaysLegClipsWithoutCollapsingTheModel()
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
        const string testObjectName = "TestvisRigPlayModeTest";
        instance.name = testObjectName;
        Animator editModeAnimator = instance.GetComponentInChildren<Animator>();
        editModeAnimator.runtimeAnimatorController = controller;
        editModeAnimator.applyRootMotion = false;
        Component animationDriver = instance.AddComponent(GetAnimationDriverType());
        animationDriver.GetType().GetField("Animator").SetValue(animationDriver, editModeAnimator);

        yield return new EnterPlayMode();

        instance = GameObject.Find(testObjectName);
        Assert.IsNotNull(instance, "Testvis instance did not survive the Play Mode transition.");
        Animator animator = instance.GetComponentInChildren<Animator>();
        SkinnedMeshRenderer renderer = instance.GetComponentInChildren<SkinnedMeshRenderer>();
        animationDriver = instance.GetComponent(GetAnimationDriverType());
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        SetDriverMotion(animationDriver, 0.65f, true);
        for (int frame = 0; frame < 20; frame++)
            yield return null;
        bool driverTransitionsToWalk = animator.GetCurrentAnimatorStateInfo(0).IsName("Walk");

        SetDriverMotion(animationDriver, 2f, true);
        for (int frame = 0; frame < 20; frame++)
            yield return null;
        bool driverTransitionsToRun = animator.GetCurrentAnimatorStateInfo(0).IsName("Run");

        bool baseLayerEnabled = animator.GetLayerWeight(0) > 0.99f;
        Quaternion idleLeftKnee = default;
        Quaternion walkLeftKnee = default;
        bool allStatesUpright = true;
        bool allStatesHaveClips = true;
        bool idleAndWalkAnatomical = true;
        foreach (string stateName in new[] { "Idle", "Walk", "Run", "Jump" })
        {
            animator.Play(stateName, 0, 0.35f);
            yield return null;
            yield return null;

            AnimatorStateInfo stateInfo = animator.GetCurrentAnimatorStateInfo(0);
            AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
            allStatesUpright &= stateInfo.IsName(stateName) && renderer.bounds.size.y > 1f;
            allStatesHaveClips &= clips.Any(clip => clip.clip != null);
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (stateName == "Idle" || stateName == "Walk")
            {
                idleAndWalkAnatomical &= head.position.y > hips.position.y &&
                    leftFoot.position.y < hips.position.y && rightFoot.position.y < hips.position.y;
            }
            Quaternion leftKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg).localRotation;
            TestContext.WriteLine(
                $"{stateName}: normalizedTime={stateInfo.normalizedTime:F2}, " +
                $"clips={string.Join(",", clips.Select(clip => clip.clip.name))}, " +
                $"hips={hips.localRotation}, headY={head.position.y:F2}, hipsY={hips.position.y:F2}, " +
                $"feetY=({leftFoot.position.y:F2},{rightFoot.position.y:F2}), " +
                $"leftUpper={animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).localRotation}, " +
                $"leftKnee={leftKnee}, bounds={renderer.bounds.size}");
            if (stateName == "Idle")
                idleLeftKnee = leftKnee;
            else if (stateName == "Walk")
                walkLeftKnee = leftKnee;
        }

        float leftKneeMotion = Quaternion.Angle(idleLeftKnee, walkLeftKnee);
        UnityEngine.Object.Destroy(instance);
        yield return null;
        yield return new ExitPlayMode();

        Assert.IsTrue(allStatesUpright, "A controller state fails to animate upright or was not entered.");
        Assert.IsTrue(allStatesHaveClips, "A controller state has no animation clip.");
        Assert.IsTrue(baseLayerEnabled, "The Animator base layer is disabled.");
        Assert.IsTrue(driverTransitionsToWalk,
            "HumanoidAnimationDriver Speed input did not transition Idle to Walk.");
        Assert.IsTrue(driverTransitionsToRun,
            "HumanoidAnimationDriver Speed input did not transition Walk to Run.");
        Assert.IsTrue(idleAndWalkAnatomical,
            "The head and feet do not remain on the expected sides of the hips during idle/walk.");
        Assert.Greater(leftKneeMotion, 2f, "The walk clip does not animate the left leg differently from idle.");
    }

    static string[] GetMapping(Avatar avatar, string[] requiredBones)
    {
        var mappings = avatar.humanDescription.human
            .ToDictionary(bone => bone.humanName, bone => bone.boneName);
        return requiredBones.Select(bone =>
        {
            Assert.IsTrue(mappings.ContainsKey(bone), $"Avatar is missing the {bone} mapping.");
            return mappings[bone];
        }).ToArray();
    }

}
