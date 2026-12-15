using System;
using UnityEngine;

/// <summary>Uses an authored two-handed grip and solves the arms against the replayed staff.</summary>
public sealed class StaffTutorialWizard
{
    [Serializable]
    public sealed class GripPose
    {
        public Vector3 staffPosition;
        public Quaternion staffRotation;
        public BonePose[] bones;
    }

    [Serializable]
    public struct BonePose
    {
        public string bone;
        public Vector3 position;
        public Quaternion rotation;
        public Vector3 scale;
    }

    sealed class Arm
    {
        public Transform upper;
        public Transform forearm;
        public Transform wrist;
        public Transform grip;
        public Quaternion bindUpper;
        public Quaternion bindForearm;
        public Vector3 bindWristPosition;
        public Vector3 elbowPole;
    }

    readonly Transform _frame;
    readonly Transform _torso;
    readonly Vector3 _torsoPosition;
    readonly Arm _left;
    readonly Arm _right;

    public StaffTutorialWizard(Transform frame, Transform model, GripPose pose)
    {
        _frame = frame;
        var bones = model.GetComponentsInChildren<Transform>(true);
        if (!ApplyPose(bones, pose))
            return;

        _left = CreateArm(bones, "Left", -1f);
        _right = CreateArm(bones, "Right", 1f);
        _torso = FindBone(bones, "Spine2");
        if (_torso != null)
            _torsoPosition = _torso.localPosition;
    }

    public bool IsReady => _left != null && _right != null && _torso != null;

    public static void AlignModelForward(Transform model, Vector3 desiredForward)
    {
        var bones = model.GetComponentsInChildren<Transform>(true);
        var foot = FindBone(bones, "LeftFoot");
        var toe = FindBone(bones, "LeftToeBase");
        if (foot == null || toe == null)
            return;

        var modelForward = Vector3.ProjectOnPlane(toe.position - foot.position, Vector3.up);
        var targetForward = Vector3.ProjectOnPlane(desiredForward, Vector3.up);
        if (modelForward.sqrMagnitude > 1e-4f && targetForward.sqrMagnitude > 1e-4f)
            model.rotation = Quaternion.FromToRotation(modelForward, targetForward) * model.rotation;
    }

    static Transform FindBone(Transform[] bones, string suffix) =>
        Array.Find(bones, bone => bone.name.EndsWith(suffix, StringComparison.Ordinal));

    bool ApplyPose(Transform[] bones, GripPose pose)
    {
        if (pose?.bones is not { Length: > 0 })
            return false;

        var targets = new Transform[pose.bones.Length];
        var rotations = new Quaternion[targets.Length];
        // Compute rotations before moving any parents. The asset supplies a rotation from the rest pose.
        for (int i = 0; i < targets.Length; i++)
        {
            var sample = pose.bones[i];
            var bone = FindBone(bones, sample.bone);
            if (bone == null)
                return false;

            targets[i] = bone;
            rotations[i] = _frame.rotation * sample.rotation * Quaternion.Inverse(_frame.rotation) * bone.rotation;
        }

        // The exported hierarchy is in parent-before-child order.
        for (int i = 0; i < targets.Length; i++)
        {
            var sample = pose.bones[i];
            var bone = targets[i];
            bone.localScale = Vector3.Scale(bone.localScale, sample.scale);
            bone.SetPositionAndRotation(_frame.TransformPoint(sample.position), rotations[i]);
        }
        return true;
    }

    Arm CreateArm(Transform[] bones, string side, float sign)
    {
        var upper = FindBone(bones, side + "Arm");
        var forearm = FindBone(bones, side + "ForeArm");
        var wrist = FindBone(bones, side + "Hand");
        if (upper == null || forearm == null || wrist == null)
            return null;

        var elbow = Vector3.ProjectOnPlane(forearm.position - upper.position, wrist.position - upper.position);
        var pole = elbow.sqrMagnitude > 1e-6f
            ? _frame.InverseTransformDirection(elbow.normalized)
            : Vector3.down + Vector3.right * (sign * 0.4f);
        return new Arm
        {
            upper = upper,
            forearm = forearm,
            wrist = wrist,
            bindUpper = upper.localRotation,
            bindForearm = forearm.localRotation,
            bindWristPosition = wrist.localPosition,
            elbowPole = pole
        };
    }

    public void BindStaff(Transform staff, GripPose pose)
    {
        // Recover wrist offsets in the same staff coordinates as the recorded playback.
        staff.SetLocalPositionAndRotation(pose.staffPosition, pose.staffRotation);
        CreateGrip(_left, staff, "Left Lower Grip");
        CreateGrip(_right, staff, "Right Upper Grip");
    }

    static void CreateGrip(Arm arm, Transform staff, string name)
    {
        var grip = new GameObject(name).transform;
        grip.SetParent(staff, false);
        grip.SetPositionAndRotation(arm.wrist.position, arm.wrist.rotation);
        arm.grip = grip;
    }

    public void Move()
    {
        _torso.localPosition = _torsoPosition;
        ResetArm(_left);
        ResetArm(_right);

        // Use the upper torso for reach so the forearm does not have to stretch to the staff.
        var shift = Vector3.zero;
        for (int i = 0; i < 4; i++)
        {
            shift += ReachCorrection(_left, shift);
            shift += ReachCorrection(_right, shift);
        }
        _torso.position += shift;

        Solve(_left);
        Solve(_right);
    }

    static void ResetArm(Arm arm)
    {
        arm.upper.localRotation = arm.bindUpper;
        arm.forearm.localRotation = arm.bindForearm;
        arm.wrist.localPosition = arm.bindWristPosition;
    }

    static Vector3 ReachCorrection(Arm arm, Vector3 shift)
    {
        float reach = (Vector3.Distance(arm.upper.position, arm.forearm.position)
            + Vector3.Distance(arm.forearm.position, arm.wrist.position)) * 0.98f;
        var offset = arm.grip.position - arm.upper.position - shift;
        float distance = offset.magnitude;
        return distance > reach ? offset * ((distance - reach) / distance) : Vector3.zero;
    }

    void Solve(Arm arm)
    {
        var shoulder = arm.upper.position;
        var target = arm.grip.position;
        var offset = target - shoulder;
        var upperLength = Vector3.Distance(shoulder, arm.forearm.position);
        var forearmLength = Vector3.Distance(arm.forearm.position, arm.wrist.position);
        var direction = offset.sqrMagnitude > 1e-6f ? offset.normalized : _frame.forward;
        var distance = Mathf.Clamp(offset.magnitude, Mathf.Abs(upperLength - forearmLength) + 0.001f,
            upperLength + forearmLength - 0.001f);
        var bend = Vector3.ProjectOnPlane(_frame.TransformDirection(arm.elbowPole), direction).normalized;
        if (bend.sqrMagnitude < 1e-6f)
            bend = Vector3.ProjectOnPlane(_frame.up, direction).normalized;

        float along = (upperLength * upperLength - forearmLength * forearmLength + distance * distance)
            / (2f * distance);
        float across = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        var elbow = shoulder + direction * along + bend * across;
        arm.upper.rotation = Quaternion.FromToRotation(arm.forearm.position - shoulder, elbow - shoulder)
            * arm.upper.rotation;
        arm.forearm.rotation = Quaternion.FromToRotation(arm.wrist.position - arm.forearm.position,
            target - arm.forearm.position) * arm.forearm.rotation;

        arm.wrist.SetPositionAndRotation(target, arm.grip.rotation);
    }
}
