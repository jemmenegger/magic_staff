using System.Collections.Generic;
using UnityEngine;

/// <summary>Subtle idle noise rotation on secondary spider bones (feelers + rear).</summary>
[DefaultExecutionOrder(200)]
public class SpiderIdleBoneWiggle : MonoBehaviour
{
    struct WiggleBone
    {
        public Transform Transform;
        public Quaternion RestLocalRotation;
        public float PhaseX;
        public float PhaseY;
        public float PhaseZ;
        public float RotationAmount;
        public float Speed;
    }

    [SerializeField] Transform searchRoot;

    [Header("Feelers")]
    [Tooltip("Left front feeler bone.")]
    [SerializeField] Transform feelerLeft;
    [Tooltip("Right front feeler bone.")]
    [SerializeField] Transform feelerRight;
    [SerializeField] bool wiggleFeelerChildren = true;
    [SerializeField] float feelerRotationAmount = 2.5f;
    [SerializeField] float feelerSpeed = 0.65f;

    [Header("Rear")]
    [Tooltip("Rear / abdomen bone.")]
    [SerializeField] Transform rear;
    [SerializeField] bool wiggleRearChildren = true;
    [SerializeField] float rearRotationAmount = 2.5f;
    [SerializeField] float rearSpeed = 0.65f;

    [Header("Noise")]
    [SerializeField] float noiseSeed = 17.4f;

    readonly List<WiggleBone> _bones = new();

    void Awake()
    {
        EnsureSearchRoot();
        TryAutoAssignBones();
        RebuildBoneList();
    }

    void LateUpdate()
    {
        if (_bones.Count == 0)
            return;

        for (var i = 0; i < _bones.Count; i++)
        {
            var bone = _bones[i];
            if (bone.Transform == null)
                continue;

            var time = Time.time * bone.Speed * SpellDrawSlowMotion.Scale;
            var offset = new Vector3(
                SampleNoise(bone.PhaseX, time) * bone.RotationAmount,
                SampleNoise(bone.PhaseY, time + 13.7f) * bone.RotationAmount,
                SampleNoise(bone.PhaseZ, time + 27.3f) * bone.RotationAmount);

            bone.Transform.localRotation = bone.RestLocalRotation * Quaternion.Euler(offset);
        }
    }

    [ContextMenu("Auto Assign Bones")]
    public void TryAutoAssignBones()
    {
        EnsureSearchRoot();
        if (searchRoot == null)
            return;

        if (feelerLeft == null)
            feelerLeft = FindBoneByName("S1");
        if (feelerRight == null)
            feelerRight = FindBoneByName("S2");
        if (rear == null)
            rear = FindBoneByName("S");
    }

    [ContextMenu("Rebuild Wiggle Bones")]
    public void RebuildBoneList()
    {
        _bones.Clear();
        EnsureSearchRoot();

        AddCategoryBones(feelerLeft, wiggleFeelerChildren, feelerRotationAmount, feelerSpeed);
        AddCategoryBones(feelerRight, wiggleFeelerChildren, feelerRotationAmount, feelerSpeed);
        AddCategoryBones(rear, wiggleRearChildren, rearRotationAmount, rearSpeed);
    }

    void AddCategoryBones(Transform root, bool includeChildren, float rotationAmount, float speed)
    {
        if (root == null)
            return;

        AddBone(root, rotationAmount, speed);
        if (!includeChildren)
            return;

        for (var i = 0; i < root.childCount; i++)
            AddBone(root.GetChild(i), rotationAmount, speed);
    }

    void AddBone(Transform t, float rotationAmount, float speed)
    {
        for (var i = 0; i < _bones.Count; i++)
        {
            if (_bones[i].Transform == t)
                return;
        }

        var index = _bones.Count;
        var nameHash = t.name.GetHashCode() * 0.001f;
        _bones.Add(new WiggleBone
        {
            Transform = t,
            RestLocalRotation = t.localRotation,
            PhaseX = noiseSeed + index * 2.3f + nameHash,
            PhaseY = noiseSeed + index * 4.1f + nameHash + 5.7f,
            PhaseZ = noiseSeed + index * 6.9f + nameHash + 11.3f,
            RotationAmount = rotationAmount,
            Speed = speed
        });
    }

    void EnsureSearchRoot()
    {
        if (searchRoot != null)
            return;

        searchRoot = transform;
        var armature = transform.Find("spiderarmature");
        if (armature != null)
            searchRoot = armature;
    }

    Transform FindBoneByName(string boneName)
    {
        if (searchRoot == null)
            return null;

        var all = searchRoot.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i].name == boneName)
                return all[i];
        }

        return null;
    }

    static float SampleNoise(float phase, float time)
    {
        return Mathf.PerlinNoise(phase, time) * 2f - 1f;
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(SpiderIdleBoneWiggle))]
public class SpiderIdleBoneWiggleEditor : UnityEditor.Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        var wiggle = (SpiderIdleBoneWiggle)target;
        UnityEditor.EditorGUILayout.Space(4f);

        if (GUILayout.Button("Auto Assign Bones"))
        {
            wiggle.TryAutoAssignBones();
            UnityEditor.EditorUtility.SetDirty(wiggle);
        }

        if (GUILayout.Button("Rebuild Wiggle Bones"))
        {
            wiggle.TryAutoAssignBones();
            wiggle.RebuildBoneList();
            UnityEditor.EditorUtility.SetDirty(wiggle);
        }
    }
}
#endif
