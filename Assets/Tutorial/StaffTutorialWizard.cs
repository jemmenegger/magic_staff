using System;
using UnityEngine;

/// <summary>Uses an authored two-handed grip and solves the arms against the replayed staff.</summary>
public sealed class StaffTutorialWizard
{
    const float ForwardLean = 3f;
    const float LeanFollowTime = 0.22f;
    const float GestureDrop = 0.19f;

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
    readonly Transform _spine;
    readonly Transform _chest;
    readonly Transform _head;
    readonly Quaternion _spineRestRotation;
    readonly Quaternion _chestRestRotation;
    readonly Quaternion _headRestRotation;
    readonly Arm _left;
    readonly Arm _right;
    Transform _staff;
    Vector3 _referenceGripCenter;
    Quaternion _upperBodyLean = Quaternion.Euler(ForwardLean, 0f, 0f);
    Quaternion _chestMotion = Quaternion.identity;
    Quaternion _headMotion = Quaternion.identity;
    float _settle;

    public StaffTutorialWizard(Transform frame, Transform model, GripPose pose)
    {
        _frame = frame;
        var bones = model.GetComponentsInChildren<Transform>(true);
        if (!ApplyPose(bones, pose))
            return;

        _left = CreateArm(bones, "Left", -1f);
        _right = CreateArm(bones, "Right", 1f);
        _spine = FindBone(bones, "Spine");
        _chest = FindBone(bones, "Spine2");
        _head = FindBone(bones, "Head");
        if (_spine != null)
            _spineRestRotation = _spine.localRotation;
        if (_chest != null)
            _chestRestRotation = _chest.localRotation;
        if (_head != null)
            _headRestRotation = _head.localRotation;
    }

    public bool IsReady => _left != null && _right != null && _spine != null;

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
        _staff = staff;
        // Recover wrist offsets in the same staff coordinates as the recorded playback.
        staff.SetLocalPositionAndRotation(pose.staffPosition, pose.staffRotation);
        CreateGrip(_left, staff, "Left Lower Grip");
        CreateGrip(_right, staff, "Right Upper Grip");
        _referenceGripCenter = GripCenterInFrame();
    }

    static void CreateGrip(Arm arm, Transform staff, string name)
    {
        var grip = new GameObject(name).transform;
        grip.SetParent(staff, false);
        grip.SetPositionAndRotation(arm.wrist.position, arm.wrist.rotation);
        arm.grip = grip;
    }

    public Vector3 Move(float deltaTime, float time, bool settling)
    {
        _spine.localRotation = _spineRestRotation;
        if (_chest != null)
            _chest.localRotation = _chestRestRotation;
        if (_head != null)
            _head.localRotation = _headRestRotation;
        ResetArm(_left);
        ResetArm(_right);

        var motion = GripCenterInFrame() - _referenceGripCenter;
        float follow = 1f - Mathf.Exp(-deltaTime / LeanFollowTime);
        _settle = Mathf.Lerp(_settle, settling ? 1f : 0f, follow);
        float breath = Mathf.Sin(time * 2f);
        var lean = Quaternion.Euler(ForwardLean + Mathf.Clamp(motion.z * 10f, -2f, 4f),
            Mathf.Clamp(motion.x * 9f, -4f, 4f), Mathf.Clamp(-motion.x * 10f, -4f, 4f));
        _upperBodyLean = Quaternion.Slerp(_upperBodyLean, lean, follow);
        RotateInFrame(_spine, _upperBodyLean);

        var chest = Quaternion.Euler(breath * 1.4f - _settle * 1.5f,
            Mathf.Clamp(motion.x * 6f, -3f, 3f), Mathf.Sin(time * 1.15f) * 0.8f);
        _chestMotion = Quaternion.Slerp(_chestMotion, chest, follow);
        RotateInFrame(_chest, _chestMotion);

        var head = Quaternion.Euler(Mathf.Clamp(-motion.y * 16f, -4f, 4f) - _settle * 3f,
            Mathf.Clamp(motion.x * 12f, -5f, 5f) * (1f - _settle), -breath * 0.6f);
        _headMotion = Quaternion.Slerp(_headMotion, head, follow);
        RotateInFrame(_head, _headMotion);

        // Bring only overextended staff poses in toward the planted character.
        var drop = _frame.TransformVector(Vector3.down * GestureDrop);
        var offset = -FitReach(-drop, ArmReach(_left) * 0.96f, ArmReach(_right) * 0.96f);
        _staff.position += offset;

        Solve(_left);
        Solve(_right);
        return offset;
    }

    void RotateInFrame(Transform bone, Quaternion rotation)
    {
        if (bone != null)
            bone.rotation = _frame.rotation * rotation * Quaternion.Inverse(_frame.rotation) * bone.rotation;
    }

    Vector3 GripCenterInFrame() => _frame.InverseTransformPoint((_left.grip.position + _right.grip.position) * 0.5f);

    static void ResetArm(Arm arm)
    {
        arm.upper.localRotation = arm.bindUpper;
        arm.forearm.localRotation = arm.bindForearm;
        arm.wrist.localPosition = arm.bindWristPosition;
    }

    static float ArmReach(Arm arm) => Vector3.Distance(arm.upper.position, arm.forearm.position)
        + Vector3.Distance(arm.forearm.position, arm.wrist.position);

    Vector3 FitReach(Vector3 shift, float leftReach, float rightReach)
    {
        for (int i = 0; i < 4; i++)
        {
            shift += ReachCorrection(_left, shift, leftReach);
            shift += ReachCorrection(_right, shift, rightReach);
        }
        return shift;
    }

    static Vector3 ReachCorrection(Arm arm, Vector3 shift, float reach)
    {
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
        var bend = Vector3.ProjectOnPlane(_frame.TransformDirection(_upperBodyLean * arm.elbowPole), direction).normalized;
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
