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
    const string ModelGuid = "1a218524896842cdca7701113e998091";
    const string AnimationFolder = "Assets/Characters/Animations/Testvis";
    const string ControllerPath = "Assets/Characters/Animations/TestvisMovement.controller";
    const string NpcPrefabPath = "Assets/Characters/Testvis/TestvisNpc.prefab";
    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    [MenuItem("Tools/Characters/Configure Testvis Animation Imports")]
    public static void ConfigureAnimationImports()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        string modelPath = ResolvePlayerModelPath();
        Avatar avatar = LoadPlayerAvatar(modelPath);
        ConfigureAnimations(avatar);
        CreateController();
        AssetDatabase.SaveAssets();
        Debug.Log($"Testvis animation clips now use the player Avatar from {modelPath}.");
    }

    [MenuItem("Tools/Characters/Setup Testvis Player and NPCs")]
    public static void Configure()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        string modelPath = ResolvePlayerModelPath();
        Avatar avatar = LoadPlayerAvatar(modelPath);
        ConfigureAnimations(avatar);

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        if (model == null)
            throw new InvalidOperationException("Testvis.fbx could not be loaded.");

        AnimatorController controller = CreateController();
        GameObject npcPrefab = CreateNpcPrefab(model, controller);
        ConfigureScene(model, controller, npcPrefab);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Testvis player, NPC prefab, and Mixamo animation controller are ready.");
    }

    static string ResolvePlayerModelPath()
    {
        string modelPath = AssetDatabase.GUIDToAssetPath(ModelGuid);
        if (string.IsNullOrEmpty(modelPath))
            throw new InvalidOperationException(
                $"Player model GUID {ModelGuid} was not found. The model's .meta GUID must remain stable.");

        ModelImporter importer = AssetImporter.GetAtPath(modelPath) as ModelImporter;
        if (importer == null)
            throw new InvalidOperationException(
                $"Player model importer is unavailable at {modelPath}; its import settings were not changed.");
        if (importer.animationType != ModelImporterAnimationType.Human)
            throw new InvalidOperationException(
                $"Player model at {modelPath} is not imported as Humanoid; its import settings were not changed.");

        return modelPath;
    }

    static Avatar LoadPlayerAvatar(string modelPath)
    {
        Avatar[] avatars = AssetDatabase.LoadAllAssetsAtPath(modelPath)
            .OfType<Avatar>()
            .Where(avatar => avatar != null && avatar.isValid && avatar.isHuman)
            .ToArray();
        if (avatars.Length != 1)
            throw new InvalidOperationException(
                $"Expected exactly one valid Humanoid Avatar in {modelPath}, found {avatars.Length}. " +
                "Animation import settings were not changed.");

        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                avatars[0], out string avatarGuid, out long avatarLocalId) ||
            !string.Equals(avatarGuid, ModelGuid, StringComparison.OrdinalIgnoreCase) ||
            avatarLocalId <= 0)
        {
            throw new InvalidOperationException(
                $"The Humanoid Avatar loaded from {modelPath} is not a valid Avatar subasset of model GUID " +
                $"{ModelGuid}. Animation import settings were not changed.");
        }

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
        Animator[] animators = model != null
            ? model.GetComponentsInChildren<Animator>(true)
                .Where(animator => animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman)
                .ToArray()
            : Array.Empty<Animator>();
        if (animators.Length != 1 || animators[0].avatar != avatars[0])
            throw new InvalidOperationException(
                $"The imported model at {modelPath} does not expose exactly one Animator using its Humanoid " +
                "Avatar subasset. Animation import settings were not changed.");

        return avatars[0];
    }

    static void ConfigureAnimations(Avatar avatar)
    {
        string[] animationPaths = new[]
        {
            "Testvis@Idle.fbx",
            "Testvis@Standard Walk.fbx",
            "Testvis@Fast Run.fbx",
            "Testvis@Jumping Up.fbx"
        }.Select(fileName => $"{AnimationFolder}/{fileName}").ToArray();

        foreach (string path in animationPaths)
        {
            if (!(AssetImporter.GetAtPath(path) is ModelImporter))
                throw new InvalidOperationException($"Animation importer missing: {path}");
        }

        foreach (string path in animationPaths)
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer == null)
                throw new InvalidOperationException($"Animation importer disappeared: {path}");
            ConfigureAnimation(path, importer, avatar);
        }
    }

    static void ConfigureAnimation(string path, ModelImporter importer, Avatar avatar)
    {
        bool changed = false;
        if (importer.animationType != ModelImporterAnimationType.Human)
        {
            importer.animationType = ModelImporterAnimationType.Human;
            changed = true;
        }
        if (importer.avatarSetup != ModelImporterAvatarSetup.CopyFromOther)
        {
            importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            changed = true;
        }
        if (importer.sourceAvatar != avatar)
        {
            importer.sourceAvatar = avatar;
            changed = true;
        }
        if (!importer.importAnimation)
        {
            importer.importAnimation = true;
            changed = true;
        }

        if (changed)
            importer.SaveAndReimport();
    }

    static AnimatorController CreateController()
    {
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        bool createTransitions = controller == null;
        if (createTransitions)
            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        EnsureParameter(controller, "Speed", AnimatorControllerParameterType.Float);
        EnsureParameter(controller, "Grounded", AnimatorControllerParameterType.Bool);
        EnsureParameter(controller, "Jump", AnimatorControllerParameterType.Trigger);
        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        AnimatorState idle = GetOrCreateState(machine, "Idle");
        AnimatorState walk = GetOrCreateState(machine, "Walk");
        AnimatorState run = GetOrCreateState(machine, "Run");
        AnimatorState jump = GetOrCreateState(machine, "Jump");
        idle.motion = GetClip("Testvis@Idle.fbx");
        walk.motion = GetClip("Testvis@Standard Walk.fbx");
        run.motion = GetClip("Testvis@Fast Run.fbx");
        jump.motion = GetClip("Testvis@Jumping Up.fbx");

        if (machine.defaultState == null)
            machine.defaultState = idle;
        if (createTransitions)
        {
            AnimatorControllerLayer[] layers = controller.layers;
            layers[0].defaultWeight = 1f;
            controller.layers = layers;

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
        }
        return controller;
    }

    static AnimatorState GetOrCreateState(AnimatorStateMachine machine, string stateName)
    {
        AnimatorState state = machine.states
            .Select(child => child.state)
            .FirstOrDefault(candidate => candidate.name == stateName);
        return state != null ? state : machine.AddState(stateName);
    }

    static void EnsureParameter(
        AnimatorController controller, string parameterName, AnimatorControllerParameterType parameterType)
    {
        AnimatorControllerParameter parameter = controller.parameters
            .FirstOrDefault(candidate => candidate.name == parameterName);
        if (parameter == null)
        {
            controller.AddParameter(parameterName, parameterType);
            return;
        }
        if (parameter.type != parameterType)
            throw new InvalidOperationException(
                $"Animator parameter {parameterName} in {ControllerPath} has type {parameter.type}, " +
                $"expected {parameterType}; the existing controller was not replaced.");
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
        DestroyChild(player.transform, "Testvis");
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
