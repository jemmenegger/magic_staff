#if UNITY_EDITOR
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Wires Meta-rigged custom hand FBXs (b_l_* / b_r_* bones) onto OVRHandPrefab via OVRCustomSkeleton.
/// </summary>
public static class OVRCustomGloveSetupEditor
{
    const string MenuPathSelected = "Magic Staff/Setup Custom Hand (Selected OVRHandPrefab)";
    const string MenuPathBoth = "Magic Staff/Setup Both Custom Hands In Scene";

    [MenuItem(MenuPathSelected)]
    static void SetupSelectedHand()
    {
        var handRoot = Selection.activeGameObject;
        if (handRoot == null)
        {
            EditorUtility.DisplayDialog("Custom Hand Setup", "Select an OVRHandPrefab in the Hierarchy.", "OK");
            return;
        }

        var message = SetupHand(handRoot);
        EditorUtility.DisplayDialog("Custom Hand Setup", message, "OK");
    }

    [MenuItem(MenuPathSelected, true)]
    static bool ValidateSetupSelectedHand() => Selection.activeGameObject != null;

    [MenuItem(MenuPathBoth)]
    static void SetupBothHandsInScene()
    {
        var hands = Object.FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (hands.Length == 0)
        {
            EditorUtility.DisplayDialog("Custom Hand Setup", "No OVRHand components found in the open scene.", "OK");
            return;
        }

        Undo.SetCurrentGroupName("Setup Both Custom Hands");
        var undoGroup = Undo.GetCurrentGroup();

        var summary = "";
        var configured = 0;
        foreach (var hand in hands)
        {
            var result = SetupHand(hand.gameObject, showDialog: false);
            if (!result.StartsWith("Skipped"))
                configured++;
            summary += result + "\n\n";
        }

        Undo.CollapseUndoOperations(undoGroup);
        EditorUtility.DisplayDialog(
            "Custom Hand Setup",
            configured > 0
                ? summary.TrimEnd()
                : "No hands were configured. Add OVRHand_L / OVRHand_R under each OVRHandPrefab first.",
            "OK");
    }

    static string SetupHand(GameObject handRoot, bool showDialog = true)
    {
        var ovrHand = handRoot.GetComponent<OVRHand>();
        if (ovrHand == null)
            return $"Skipped {handRoot.name}: not an OVRHandPrefab.";

        var pluginHand = ovrHand.GetHand();
        if (pluginHand != OVRPlugin.Hand.HandLeft && pluginHand != OVRPlugin.Hand.HandRight)
            return $"Skipped {handRoot.name}: unsupported hand type.";

        var isLeft = pluginHand == OVRPlugin.Hand.HandLeft;
        var sideLabel = isLeft ? "Left" : "Right";
        var gloveRootNames = isLeft
            ? new[] { "OVRHand_L", "OculusHand_L" }
            : new[] { "OVRHand_R", "OculusHand_R" };
        var skeletonType = isLeft
            ? OVRSkeleton.SkeletonType.HandLeft
            : OVRSkeleton.SkeletonType.HandRight;
        var bonePrefix = isLeft ? "b_l_*" : "b_r_*";
        var referenceFbx = isLeft ? "OculusHand_L.fbx" : "OculusHand_R.fbx";
        var fbxAssetName = isLeft ? "OVRHand_L.fbx" : "OVRHand_R.fbx";

        Transform gloveRoot = null;
        foreach (var name in gloveRootNames)
        {
            gloveRoot = FindChildTransform(handRoot.transform, name);
            if (gloveRoot != null)
                break;
        }

        if (gloveRoot == null)
        {
            return $"{sideLabel} hand ({handRoot.name}): no {fbxAssetName} child found.\n" +
                   $"Drag Assets/Test/HandsCustom/{fbxAssetName} under this OVRHandPrefab.";
        }

        var gloveRenderer = gloveRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (gloveRenderer == null)
            return $"{sideLabel} hand ({handRoot.name}): no SkinnedMeshRenderer on the custom FBX.";

        if (!showDialog)
            Undo.SetCurrentGroupName($"Setup {sideLabel} Custom Hand");

        var undoGroup = Undo.GetCurrentGroup();

        Undo.RecordObject(gloveRoot, "Activate custom hand");
        gloveRoot.gameObject.SetActive(true);
        gloveRoot.localPosition = Vector3.zero;
        gloveRoot.localRotation = Quaternion.identity;
        gloveRoot.localScale = Vector3.one;

        EnsureProjectUsesOvrHandSkeleton();

        foreach (var mesh in handRoot.GetComponents<OVRMesh>())
        {
            Undo.RecordObject(mesh, "Disable OVRMesh");
            mesh.enabled = false;
        }

        foreach (var meshRenderer in handRoot.GetComponents<OVRMeshRenderer>())
        {
            Undo.RecordObject(meshRenderer, "Disable OVRMeshRenderer");
            meshRenderer.enabled = false;
        }

        foreach (var renderer in handRoot.GetComponents<SkinnedMeshRenderer>())
        {
            if (renderer == gloveRenderer)
                continue;

            Undo.RecordObject(renderer, "Disable runtime hand mesh");
            renderer.enabled = false;
        }

        Undo.RecordObject(gloveRenderer, "Enable custom hand mesh");
        gloveRenderer.enabled = true;
        gloveRenderer.updateWhenOffscreen = true;

        var skeleton = handRoot.GetComponent<OVRSkeleton>();
        var customSkeleton = handRoot.GetComponent<OVRCustomSkeleton>();

        if (customSkeleton == null)
        {
            if (skeleton != null)
                Undo.DestroyObjectImmediate(skeleton);

            customSkeleton = Undo.AddComponent<OVRCustomSkeleton>(handRoot);
        }

        InvokeSetSkeletonType(customSkeleton, skeletonType);

        SetPrivateBool(customSkeleton, "_applyBoneTranslations", false);
        SetPrivateBool(customSkeleton, "_updateRootPose", false);
        SetPrivateBool(customSkeleton, "_updateRootScale", false);

        OVRCustomSkeletonEditorExtensions.AutoMapBones(
            customSkeleton,
            OVRCustomSkeleton.RetargetingType.OculusSkeleton);

        var wristBone = EnsureWristMapped(customSkeleton, gloveRoot, isLeft);
        if (wristBone != null && gloveRenderer.rootBone != wristBone)
        {
            Undo.RecordObject(gloveRenderer, "Set custom hand root bone");
            gloveRenderer.rootBone = wristBone;
        }

        EditorUtility.SetDirty(handRoot);
        EditorUtility.SetDirty(customSkeleton);
        EditorUtility.SetDirty(gloveRenderer);
        EditorSceneManager.MarkSceneDirty(handRoot.scene);

        if (showDialog)
            Undo.CollapseUndoOperations(undoGroup);

        var mapped = CountMappedBones(customSkeleton);
        var skinnable = CountSkinnableMappedBones(customSkeleton);
        var message =
            $"{sideLabel} hand configured ({handRoot.name}).\n" +
            $"Mapped bones: {mapped} (skinnable: {skinnable})";

        if (mapped == 0)
        {
            message +=
                $"\nAuto-map failed. Bone names must match Meta's {bonePrefix} convention.\n" +
                $"Reference rig: PackageCache/.../Meshes/HandTracking/{referenceFbx}";
        }
        else if (customSkeleton.CustomBones[(int)OVRSkeleton.BoneId.Hand_WristRoot] == null)
        {
            message +=
                $"\nWARNING: Hand_WristRoot is still unmapped.\n" +
                $"Rename the wrist bone to {(isLeft ? "b_l_wrist" : "b_r_wrist")} in Blender and re-export.";
        }
        else if (!isLeft && FindChildTransform(gloveRoot, "b_l_wrist") != null)
        {
            message +=
                "\nWARNING: Right-hand FBX still contains b_l_wrist (left wrist name).\n" +
                "Rename it to b_r_wrist in Blender so tracking and gem placement stay correct.";
        }
        else
        {
            message += "\nSave the scene and test on device.";
        }

        return message;
    }

    static Transform EnsureWristMapped(OVRCustomSkeleton customSkeleton, Transform gloveRoot, bool isLeft)
    {
        var wristId = (int)OVRSkeleton.BoneId.Hand_WristRoot;
        var wrist = customSkeleton.CustomBones[wristId];
        if (wrist != null)
            return wrist;

        var primary = isLeft ? "b_l_wrist" : "b_r_wrist";
        var misnamedMirror = isLeft ? "b_r_wrist" : "b_l_wrist";

        wrist = FindChildTransform(gloveRoot, primary) ?? FindChildTransform(gloveRoot, misnamedMirror);
        if (wrist == null)
            return null;

        Undo.RecordObject(customSkeleton, "Map wrist bone");
        customSkeleton.CustomBones[wristId] = wrist;
        return wrist;
    }

    static Transform FindChildTransform(Transform parent, string exactName)
    {
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name == exactName)
                return child;

            var nested = FindChildTransform(child, exactName);
            if (nested != null)
                return nested;
        }

        return null;
    }

    static int CountMappedBones(OVRCustomSkeleton skeleton)
    {
        var count = 0;
        var start = skeleton.GetCurrentStartBoneId();
        var end = skeleton.GetCurrentEndBoneId();
        if (!skeleton.IsValidBone(start) || !skeleton.IsValidBone(end))
            return 0;

        for (var i = (int)start; i < (int)end; i++)
        {
            if (skeleton.CustomBones[i] != null)
                count++;
        }

        return count;
    }

    static int CountSkinnableMappedBones(OVRCustomSkeleton skeleton)
    {
        var count = 0;
        var start = skeleton.GetCurrentStartBoneId();
        var max = (int)OVRSkeleton.BoneId.Hand_MaxSkinnable;
        if (!skeleton.IsValidBone(start))
            return 0;

        for (var i = (int)start; i <= max; i++)
        {
            if (skeleton.CustomBones[i] != null)
                count++;
        }

        return count;
    }

    static void InvokeSetSkeletonType(OVRSkeleton skeleton, OVRSkeleton.SkeletonType skeletonType)
    {
        var method = typeof(OVRSkeleton).GetMethod(
            "SetSkeletonType",
            BindingFlags.Instance | BindingFlags.NonPublic);
        method?.Invoke(skeleton, new object[] { skeletonType });
    }

    static void SetPrivateBool(Object target, string fieldName, bool value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field != null)
            field.SetValue(target, value);
    }

    static void EnsureProjectUsesOvrHandSkeleton()
    {
        var settings = OVRRuntimeSettings.GetRuntimeSettings();
        if (settings == null)
            return;

        if (settings.HandSkeletonVersion == OVRHandSkeletonVersion.OVR)
            return;

        Undo.RecordObject(settings, "Use OVR hand skeleton");
        settings.HandSkeletonVersion = OVRHandSkeletonVersion.OVR;
        EditorUtility.SetDirty(settings);
    }
}
#endif
