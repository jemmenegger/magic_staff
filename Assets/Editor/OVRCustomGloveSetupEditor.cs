#if UNITY_EDITOR
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Wires a Meta-rigged custom left-hand FBX (b_l_* bones) onto OVRHandPrefab via OVRCustomSkeleton.
/// </summary>
public static class OVRCustomGloveSetupEditor
{
    const string MenuPath = "Magic Staff/Setup Left Custom Hand (Selected OVRHandPrefab)";

    static readonly string[] GloveRootNames = { "OVRHand_L", "OculusHand_L" };

    [MenuItem(MenuPath)]
    static void SetupSelectedHand()
    {
        var handRoot = Selection.activeGameObject;
        if (handRoot == null)
        {
            EditorUtility.DisplayDialog("Custom Hand Setup", "Select the left OVRHandPrefab in the Hierarchy.", "OK");
            return;
        }

        var ovrHand = handRoot.GetComponent<OVRHand>();
        if (ovrHand == null || ovrHand.GetHand() != OVRPlugin.Hand.HandLeft)
        {
            EditorUtility.DisplayDialog(
                "Custom Hand Setup",
                "Select the left OVRHandPrefab (Hand Type = Hand Left).",
                "OK");
            return;
        }

        Transform gloveRoot = null;
        foreach (var name in GloveRootNames)
        {
            gloveRoot = FindChildTransform(handRoot.transform, name);
            if (gloveRoot != null)
                break;
        }

        if (gloveRoot == null)
        {
            EditorUtility.DisplayDialog(
                "Custom Hand Setup",
                "No OVRHand_L child found.\n\n" +
                "Drag Assets/Test/HandsCustom/OVRHand_L.fbx under the left OVRHandPrefab first.",
                "OK");
            return;
        }

        var gloveRenderer = gloveRoot.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (gloveRenderer == null)
        {
            EditorUtility.DisplayDialog("Custom Hand Setup", "No SkinnedMeshRenderer found on the custom hand FBX.", "OK");
            return;
        }

        Undo.SetCurrentGroupName("Setup Left Custom Hand");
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

        InvokeSetSkeletonType(customSkeleton, OVRSkeleton.SkeletonType.HandLeft);

        SetPrivateBool(customSkeleton, "_applyBoneTranslations", false);
        SetPrivateBool(customSkeleton, "_updateRootPose", false);
        SetPrivateBool(customSkeleton, "_updateRootScale", false);

        OVRCustomSkeletonEditorExtensions.AutoMapBones(
            customSkeleton,
            OVRCustomSkeleton.RetargetingType.OculusSkeleton);

        var wristBone = customSkeleton.CustomBones[(int)OVRSkeleton.BoneId.Hand_WristRoot];
        if (wristBone != null && gloveRenderer.rootBone != wristBone)
        {
            Undo.RecordObject(gloveRenderer, "Set custom hand root bone");
            gloveRenderer.rootBone = wristBone;
        }

        EditorUtility.SetDirty(handRoot);
        EditorUtility.SetDirty(customSkeleton);
        EditorUtility.SetDirty(gloveRenderer);
        EditorSceneManager.MarkSceneDirty(handRoot.scene);
        Undo.CollapseUndoOperations(undoGroup);

        var mapped = CountMappedBones(customSkeleton);
        var skinnable = CountSkinnableMappedBones(customSkeleton);
        var message =
            "Left custom hand configured.\n\n" +
            "Mapped bones: " + mapped + " (skinnable: " + skinnable + ")\n\n";

        if (mapped == 0)
        {
            message +=
                "Auto-map failed. Open OVRCustomSkeleton and check bone names match Meta's b_l_* convention.\n" +
                "Reference rig: PackageCache/.../Meshes/HandTracking/OculusHand_L.fbx\n\n" +
                "OVR Manager > Hand Skeleton Version must be \"OVR Hand Skeleton\".";
        }
        else
        {
            message +=
                "OVR Manager > Hand Skeleton Version must be \"OVR Hand Skeleton\".\n" +
                "Save the scene, rebuild, and test hand tracking on device.";
        }

        EditorUtility.DisplayDialog("Custom Hand Setup", message, "OK");
    }

    [MenuItem(MenuPath, true)]
    static bool ValidateSetupSelectedHand() => Selection.activeGameObject != null;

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
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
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
