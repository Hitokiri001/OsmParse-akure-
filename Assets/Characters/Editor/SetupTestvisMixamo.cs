using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Installs the cleaned Testvis Mixamo character as the active player and
/// retargets its animation-only FBXs to the same Humanoid avatar.
/// </summary>
public static class SetupTestvisMixamo
{
    const string ModelPath = "Assets/Characters/Testvis/Testvis.fbx";
    const string AnimationFolder = "Assets/Characters/Animations/Testvis";
    const string ControllerPath = "Assets/Characters/Animations/TestvisMovement.controller";
    const string NpcPrefabPath = "Assets/Characters/Testvis/TestvisNpc.prefab";
    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Tools/Characters/Setup Testvis Player and NPCs")]
    public static void Configure()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Avatar avatar = ConfigurePlayerModel();
        ConfigureAnimations(avatar);

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (model == null)
            throw new InvalidOperationException("Testvis.fbx could not be loaded.");

        AnimatorController controller = CreateController();
        GameObject npcPrefab = CreateNpcPrefab(model, controller);
        ConfigureScene(model, controller, npcPrefab);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Testvis player, NPC prefab, and Mixamo animation controller are ready.");
    }

    static Avatar ConfigurePlayerModel()
    {
        ModelImporter importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException("Testvis model importer is unavailable.");

        importer.animationType = ModelImporterAnimationType.Human;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.optimizeGameObjects = false;
        importer.importAnimation = false;
        importer.SaveAndReimport();

        Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
        if (avatar == null || !avatar.isHuman)
            throw new InvalidOperationException("Unity could not create a Humanoid avatar for Testvis.");
        return avatar;
    }

    static void ConfigureAnimations(Avatar avatar)
    {
        ConfigureAnimation("Testvis@Idle.fbx", avatar, loop: true);
        ConfigureAnimation("Testvis@Standard Walk.fbx", avatar, loop: true);
        ConfigureAnimation("Testvis@Fast Run.fbx", avatar, loop: true);
        ConfigureAnimation("Testvis@Jumping Up.fbx", avatar, loop: false);
    }

    static void ConfigureAnimation(string fileName, Avatar avatar, bool loop)
    {
        string path = $"{AnimationFolder}/{fileName}";
        ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException($"Animation importer missing: {path}");

        importer.animationType = ModelImporterAnimationType.Human;
        // These Mixamo animation FBXs have the same Humanoid bone mapping but
        // a different scene-root name from Testvis (Armature vs the clip
        // export root). Copying the player's Avatar therefore produces a
        // hierarchy-mismatch import error. Create a Humanoid avatar from each
        // animation file; Unity retargets Humanoid clips at runtime.
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.sourceAvatar = null;
        importer.optimizeGameObjects = false;
        importer.importAnimation = true;
        // Unity only populates defaultClipAnimations after the FBX has been
        // imported with animation enabled.  Reimport first, then retrieve a
        // fresh importer before editing loop/root-motion settings.
        importer.SaveAndReimport();

        importer = AssetImporter.GetAtPath(path) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException($"Animation importer disappeared: {path}");
        // Once Unity has written a clip profile to the .meta file,
        // defaultClipAnimations may be empty while clipAnimations contains
        // the actual imported Mixamo take. Prefer that persisted profile.
        ModelImporterClipAnimation[] clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0)
            clips = importer.defaultClipAnimations;
        if (clips == null || clips.Length == 0)
            throw new InvalidOperationException($"No animation clip found in {path}");
        foreach (ModelImporterClipAnimation clip in clips)
        {
            clip.loopTime = loop;
            clip.loopPose = loop;
            clip.lockRootRotation = true;
            clip.lockRootHeightY = true;
            clip.lockRootPositionXZ = true;
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }

    static AnimatorController CreateController()
    {
        AssetDatabase.DeleteAsset(ControllerPath);
        AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter("Grounded", AnimatorControllerParameterType.Bool);
        controller.AddParameter("Jump", AnimatorControllerParameterType.Trigger);

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorControllerLayer[] layers = controller.layers;
        layers[0].defaultWeight = 1f;
        controller.layers = layers;

        AnimatorState idle = machine.AddState("Idle");
        AnimatorState walk = machine.AddState("Walk");
        AnimatorState run = machine.AddState("Run");
        AnimatorState jump = machine.AddState("Jump");
        idle.motion = GetClip("Testvis@Idle.fbx");
        walk.motion = GetClip("Testvis@Standard Walk.fbx");
        run.motion = GetClip("Testvis@Fast Run.fbx");
        jump.motion = GetClip("Testvis@Jumping Up.fbx");
        machine.defaultState = idle;

        AddTransition(idle, walk, AnimatorConditionMode.Greater, 0.05f, "Speed");
        AddTransition(walk, idle, AnimatorConditionMode.Less, 0.05f, "Speed");
        AddTransition(walk, run, AnimatorConditionMode.Greater, 1.5f, "Speed");
        AddTransition(run, walk, AnimatorConditionMode.Less, 1.5f, "Speed");

        AnimatorStateTransition toJump = machine.AddAnyStateTransition(jump);
        toJump.hasExitTime = false;
        toJump.duration = 0.05f;
        toJump.AddCondition(AnimatorConditionMode.If, 0f, "Jump");

        AnimatorStateTransition land = jump.AddTransition(idle);
        land.hasExitTime = true;
        land.exitTime = 0.92f;
        land.duration = 0.08f;
        return controller;
    }

    static AnimationClip GetClip(string fileName)
    {
        string path = $"{AnimationFolder}/{fileName}";
        AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path)
            .OfType<AnimationClip>()
            .FirstOrDefault(candidate => !candidate.name.StartsWith("__preview__", StringComparison.Ordinal));
        if (clip == null)
            throw new InvalidOperationException($"No usable animation clip at {path}");
        return clip;
    }

    static void AddTransition(AnimatorState from, AnimatorState to,
                              AnimatorConditionMode mode, float threshold, string parameter)
    {
        AnimatorStateTransition transition = from.AddTransition(to);
        transition.hasExitTime = false;
        transition.duration = 0.1f;
        transition.AddCondition(mode, threshold, parameter);
    }

    static GameObject CreateNpcPrefab(GameObject model, RuntimeAnimatorController controller)
    {
        AssetDatabase.DeleteAsset(NpcPrefabPath);
        GameObject npc = new GameObject("Testvis NPC");
        CharacterController characterController = npc.AddComponent<CharacterController>();
        characterController.height = 1.9f;
        characterController.radius = 0.28f;
        characterController.center = new Vector3(0f, 0.95f, 0f);

        GameObject visual = PrefabUtility.InstantiatePrefab(model) as GameObject;
        visual.name = "Visual";
        visual.transform.SetParent(npc.transform, false);
        Animator animator = visual.GetComponentInChildren<Animator>();
        if (animator == null)
            animator = visual.AddComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;

        HumanoidAnimationDriver driver = npc.AddComponent<HumanoidAnimationDriver>();
        driver.Animator = animator;
        npc.AddComponent<SimpleNpc>();
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(npc, NpcPrefabPath);
        UnityEngine.Object.DestroyImmediate(npc);
        return prefab;
    }

    static void ConfigureScene(GameObject model, RuntimeAnimatorController controller, GameObject npcPrefab)
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject player = GameObject.Find("Player");
        if (player == null)
            throw new InvalidOperationException("SampleScene has no Player object.");

        DestroyChild(player.transform, "PlayerHumanoid");
        DestroyChild(player.transform, "TestvisVisual");
        UnityEngine.Object.DestroyImmediate(player.GetComponent<MeshRenderer>());
        UnityEngine.Object.DestroyImmediate(player.GetComponent<MeshFilter>());

        GameObject visual = PrefabUtility.InstantiatePrefab(model, scene) as GameObject;
        visual.name = "TestvisVisual";
        visual.transform.SetParent(player.transform, false);
        // Player's CharacterController is centred around its transform, so
        // offset the feet downward by half its height to place them on ground.
        visual.transform.localPosition = new Vector3(0f, -1.2f, 0f);
        visual.transform.localRotation = Quaternion.identity;

        Animator animator = visual.GetComponentInChildren<Animator>();
        if (animator == null)
            animator = visual.AddComponent<Animator>();
        animator.runtimeAnimatorController = controller;
        animator.applyRootMotion = false;

        HumanoidAnimationDriver driver = player.GetComponent<HumanoidAnimationDriver>();
        if (driver == null)
            driver = player.AddComponent<HumanoidAnimationDriver>();
        driver.Animator = animator;

        ThirdPersonController movement = player.GetComponent<ThirdPersonController>();
        if (movement != null)
            movement.AnimationDriver = driver;

        foreach (NpcSpawner oldSpawner in UnityEngine.Object.FindObjectsOfType<NpcSpawner>())
            UnityEngine.Object.DestroyImmediate(oldSpawner.gameObject);

        NpcSpawner npcSpawner = new GameObject("NPC Spawner").AddComponent<NpcSpawner>();
        npcSpawner.NpcPrefab = npcPrefab;
        npcSpawner.PlayerTransform = player.transform;
        npcSpawner.SpawnCount = 4;
        npcSpawner.MinRadius = 10f;
        npcSpawner.MaxRadius = 20f;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    static void DestroyChild(Transform parent, string childName)
    {
        Transform child = parent.Find(childName);
        if (child != null)
            UnityEngine.Object.DestroyImmediate(child.gameObject);
    }
}
