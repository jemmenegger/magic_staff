using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Staff — RTouch while cameras see the controller. In grabbable mode one hand
/// drives the staff (closest to the shaft line, with hysteresis when switching).
/// </summary>
[DefaultExecutionOrder(200)]
public class StaffPoseDriver : MonoBehaviour
{
    enum DriverHand { None, Left, Right }

    [SerializeField] float smoothTime = 0.04f;
    [SerializeField] float rotateSpeed = 25f;
    [SerializeField] Transform shaftLineStart;
    [SerializeField] Transform shaftLineEnd;
    [SerializeField] float anchorLearnRadius = 0.15f;
    [SerializeField] float switchHysteresis = 0.04f;
    [SerializeField] float releaseRadius = 0.11f;
    [SerializeField] Text diagnosticsText;
    [SerializeField] float diagnosticsRefreshInterval = 0.25f;

    struct HandBinding
    {
        public Transform Root;
        public OVRHand Hand;
        public OVRSkeleton Skeleton;
    }

    Transform _trackingSpace;
    Transform _staffVisual;
    HandBinding _left;
    HandBinding _right;

    Vector3 _leftGripLocal;
    Vector3 _rightGripLocal;
    Quaternion _leftRotOffset = Quaternion.identity;
    Quaternion _rightRotOffset = Quaternion.identity;
    bool _leftAnchorValid;
    bool _rightAnchorValid;
    DriverHand _activeDriver;
    DriverHand _previousDriver;
    bool _wasControllerTracked;
    string _holdReason = "none";

    Pose _staffPose;
    bool _hasStaffPose;
    Vector3 _smoothVelocity;
    string _staffSource = "None";
    float _nextDiagnosticsRefresh;
    StaffSpellDrawer _spellDrawer;
    StaffPokeBeam _pokeBeam;
    StaffVoiceSummon _voiceSummon;

    void Awake()
    {
        var rig = FindAnyObjectByType<OVRCameraRig>();
        if (rig == null)
        {
            Debug.LogError("StaffPoseDriver: OVRCameraRig not found.", this);
            enabled = false;
            return;
        }

        _trackingSpace = rig.trackingSpace;
        _staffVisual = new GameObject("StaffVisualRoot").transform;
        _staffVisual.SetParent(_trackingSpace, false);
        transform.SetParent(_staffVisual, false);
        BindHands();
        EnsureShaftLineMarkers();
        _spellDrawer = GetComponent<StaffSpellDrawer>();
        _pokeBeam = GetComponent<StaffPokeBeam>();
        _voiceSummon = GetComponent<StaffVoiceSummon>();
    }

    void EnsureShaftLineMarkers()
    {
        var meshRoot = transform.childCount > 0 ? transform.GetChild(0) : transform;

        if (shaftLineStart == null)
            shaftLineStart = FindOrCreateMarker(meshRoot, "ShaftGrip_Handle", new Vector3(0f, 0f, 0.14f));

        if (shaftLineEnd == null)
            shaftLineEnd = FindOrCreateMarker(meshRoot, "ShaftGrip_Upper", new Vector3(0f, 0f, 0.42f));
    }

    static Transform FindOrCreateMarker(Transform parent, string name, Vector3 localPos)
    {
        var existing = parent.Find(name);
        if (existing != null)
            return existing;

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.identity;
        return go.transform;
    }

    void Start()
    {
        StaffVrVisualCleanup.Apply();
    }

    void BindHands()
    {
        foreach (var ovrHand in FindObjectsByType<OVRHand>())
        {
            ovrHand.m_showState = OVRInput.InputDeviceShowState.Always;
            var root = ovrHand.transform;
            root.SetParent(_trackingSpace, true);

            var binding = new HandBinding
            {
                Root = root,
                Hand = ovrHand,
                Skeleton = ovrHand.GetComponentInChildren<OVRSkeleton>()
            };

            if (ovrHand.GetHand() == OVRPlugin.Hand.HandLeft)
                _left = binding;
            else
                _right = binding;
        }

        StaffVrVisualCleanup.Apply();
    }

    void LateUpdate()
    {
        UpdateOpticalHands();
        UpdateStaff();
        WriteDiagnostics();
    }

    public void BindDiagnosticsText(Text text)
    {
        diagnosticsText = text;
    }

    void UpdateOpticalHands()
    {
        ApplyOpticalRootPose(_left);
        ApplyOpticalRootPose(_right);
    }

    void ApplyOpticalRootPose(HandBinding binding)
    {
        if (!IsOpticalRoot(binding.Hand))
            return;

        var state = new OVRPlugin.HandState();
        if (!OVRPlugin.GetHandState(OVRPlugin.Step.Render, binding.Hand.GetHand(), ref state))
            return;

        binding.Root.localPosition = state.RootPose.Position.FromFlippedZVector3f();
        binding.Root.localRotation = state.RootPose.Orientation.FromFlippedZQuatf();
    }

    void UpdateStaff()
    {
        var controllerTracked = ControllerSeenByCameras();
        var leftOk = TryGetShaftContact(_left, out var leftWorld);
        var rightOk = TryGetShaftContact(_right, out var rightWorld);

        if (controllerTracked)
        {
            _activeDriver = DriverHand.None;
            StaffTrialTelemetry.ObservePose(StaffTrialTelemetry.PoseSource.Controller);
            DriveStaff(GetWorldPose(OVRInput.Controller.RTouch), "Controller");
            TryLearnGripAnchors(leftOk, rightOk, leftWorld, rightWorld);
            _wasControllerTracked = true;
            return;
        }

        if (_wasControllerTracked && _hasStaffPose)
            PickInitialDriver(leftOk, rightOk, leftWorld, rightWorld);
        _wasControllerTracked = false;

        UpdateActiveDriver(leftOk, rightOk, leftWorld, rightWorld);

        if (_activeDriver != DriverHand.None && _hasStaffPose
            && TryGetDriverContact(_activeDriver, leftOk, rightOk, leftWorld, rightWorld, out var contact))
        {
            if (_activeDriver != _previousDriver)
                SnapGripAnchor(_activeDriver, contact, GetHandWorldRotation(_activeDriver));

            if (TrySingleHandPose(_activeDriver, contact, out var grabbablePose))
            {
                StaffTrialTelemetry.ObservePose(StaffTrialTelemetry.PoseSource.Hand);
                DriveStaff(grabbablePose, _activeDriver == DriverHand.Left ? "Grabbable (L)" : "Grabbable (R)");
                _previousDriver = _activeDriver;
                return;
            }
        }

        _holdReason = _activeDriver == DriverHand.None
            ? "no hand on shaft"
            : "driver contact lost";
        _previousDriver = DriverHand.None;

        StaffTrialTelemetry.ObservePose(_hasStaffPose
            ? StaffTrialTelemetry.PoseSource.Frozen : StaffTrialTelemetry.PoseSource.Unavailable);
        if (_hasStaffPose)
            DriveStaff(_staffPose, "Frozen");
    }

    void PickInitialDriver(bool leftOk, bool rightOk, Vector3 leftWorld, Vector3 rightWorld)
    {
        var leftDist = leftOk ? DistanceToShaft(leftWorld) : float.MaxValue;
        var rightDist = rightOk ? DistanceToShaft(rightWorld) : float.MaxValue;
        var leftOn = leftOk && leftDist <= anchorLearnRadius;
        var rightOn = rightOk && rightDist <= anchorLearnRadius;

        if (leftOn && rightOn)
            _activeDriver = leftDist <= rightDist ? DriverHand.Left : DriverHand.Right;
        else if (leftOn)
            _activeDriver = DriverHand.Left;
        else if (rightOn)
            _activeDriver = DriverHand.Right;

        if (_activeDriver != DriverHand.None
            && TryGetDriverContact(_activeDriver, leftOk, rightOk, leftWorld, rightWorld, out var contact))
            SnapGripAnchor(_activeDriver, contact, GetHandWorldRotation(_activeDriver));
    }

    void UpdateActiveDriver(bool leftOk, bool rightOk, Vector3 leftWorld, Vector3 rightWorld)
    {
        var leftDist = leftOk ? DistanceToShaft(leftWorld) : float.MaxValue;
        var rightDist = rightOk ? DistanceToShaft(rightWorld) : float.MaxValue;
        var leftOn = leftOk && leftDist <= anchorLearnRadius;
        var rightOn = rightOk && rightDist <= anchorLearnRadius;

        if (_activeDriver == DriverHand.Left)
        {
            if (!leftOk || leftDist > releaseRadius)
            {
                _activeDriver = rightOn ? DriverHand.Right : DriverHand.None;
                return;
            }

            if (rightOn && rightDist + switchHysteresis < leftDist)
                _activeDriver = DriverHand.Right;
            return;
        }

        if (_activeDriver == DriverHand.Right)
        {
            if (!rightOk || rightDist > releaseRadius)
            {
                _activeDriver = leftOn ? DriverHand.Left : DriverHand.None;
                return;
            }

            if (leftOn && leftDist + switchHysteresis < rightDist)
                _activeDriver = DriverHand.Left;
            return;
        }

        if (leftOn && rightOn)
            _activeDriver = leftDist <= rightDist ? DriverHand.Left : DriverHand.Right;
        else if (leftOn)
            _activeDriver = DriverHand.Left;
        else if (rightOn)
            _activeDriver = DriverHand.Right;
    }

    bool TryGetDriverContact(DriverHand driver, bool leftOk, bool rightOk,
        Vector3 leftWorld, Vector3 rightWorld, out Vector3 contact)
    {
        if (driver == DriverHand.Left && leftOk)
        {
            contact = leftWorld;
            return true;
        }

        if (driver == DriverHand.Right && rightOk)
        {
            contact = rightWorld;
            return true;
        }

        contact = default;
        return false;
    }

    bool TrySingleHandPose(DriverHand driver, Vector3 handWorld, out Pose pose)
    {
        pose = default;
        var gripLocal = driver == DriverHand.Left ? _leftGripLocal : _rightGripLocal;
        var anchorValid = driver == DriverHand.Left ? _leftAnchorValid : _rightAnchorValid;
        if (!anchorValid)
            return false;

        var handRot = GetHandWorldRotation(driver);
        var offset = driver == DriverHand.Left ? _leftRotOffset : _rightRotOffset;
        var rot = handRot * offset;
        pose = new Pose(handWorld - rot * gripLocal, rot);
        return true;
    }

    Quaternion GetHandWorldRotation(DriverHand driver)
    {
        var binding = driver == DriverHand.Left ? _left : _right;
        return IsHandTracked(binding.Hand) ? binding.Root.rotation : _staffVisual.rotation;
    }

    void SnapGripAnchor(DriverHand driver, Vector3 handWorld, Quaternion handWorldRotation)
    {
        var local = _staffVisual.InverseTransformPoint(ProjectOntoShaft(handWorld));
        var offset = Quaternion.Inverse(handWorldRotation) * _staffVisual.rotation;
        if (driver == DriverHand.Left)
        {
            _leftGripLocal = local;
            _leftAnchorValid = true;
            _leftRotOffset = offset;
        }
        else
        {
            _rightGripLocal = local;
            _rightAnchorValid = true;
            _rightRotOffset = offset;
        }
    }

    void TryLearnGripAnchors(bool leftOk, bool rightOk, Vector3 leftWorld, Vector3 rightWorld)
    {
        if (!_hasStaffPose)
            return;

        if (leftOk && DistanceToShaft(leftWorld) <= anchorLearnRadius)
        {
            _leftGripLocal = _staffVisual.InverseTransformPoint(ProjectOntoShaft(leftWorld));
            _leftAnchorValid = true;
            if (IsHandTracked(_left.Hand))
                _leftRotOffset = Quaternion.Inverse(_left.Root.rotation) * _staffVisual.rotation;
        }

        if (rightOk && DistanceToShaft(rightWorld) <= anchorLearnRadius)
        {
            _rightGripLocal = _staffVisual.InverseTransformPoint(ProjectOntoShaft(rightWorld));
            _rightAnchorValid = true;
            if (IsHandTracked(_right.Hand))
                _rightRotOffset = Quaternion.Inverse(_right.Root.rotation) * _staffVisual.rotation;
        }
    }

    void DriveStaff(Pose target, string source)
    {
        _staffSource = source;
        _staffPose = target;
        _hasStaffPose = true;

        _staffVisual.position = Vector3.SmoothDamp(_staffVisual.position, target.position,
            ref _smoothVelocity, smoothTime);
        _staffVisual.rotation = Quaternion.Slerp(_staffVisual.rotation, target.rotation,
            rotateSpeed * Time.deltaTime);
    }

    bool TryGetShaftContact(HandBinding binding, out Vector3 world)
    {
        world = default;
        if (!IsHandTracked(binding.Hand))
            return false;

        if (binding.Skeleton != null && binding.Skeleton.IsInitialized)
        {
            var middle = FindBone(binding.Skeleton,
                OVRSkeleton.BoneId.Hand_Middle1,
                OVRSkeleton.BoneId.XRHand_MiddleProximal,
                OVRSkeleton.BoneId.XRHand_MiddleMetacarpal);
            var ring = FindBone(binding.Skeleton,
                OVRSkeleton.BoneId.Hand_Ring1,
                OVRSkeleton.BoneId.XRHand_RingProximal,
                OVRSkeleton.BoneId.XRHand_RingMetacarpal);
            var index = FindBone(binding.Skeleton,
                OVRSkeleton.BoneId.Hand_Index1,
                OVRSkeleton.BoneId.XRHand_IndexProximal);

            if (middle != null && ring != null)
            {
                world = (middle.position + ring.position) * 0.5f;
                return true;
            }

            if (middle != null && index != null)
            {
                world = (middle.position + index.position) * 0.5f;
                return true;
            }

            if (middle != null)
            {
                world = middle.position;
                return true;
            }
        }

        world = binding.Root.position;
        return true;
    }

    void GetShaftSegment(out Vector3 a, out Vector3 b)
    {
        if (shaftLineStart != null && shaftLineEnd != null)
        {
            a = shaftLineStart.position;
            b = shaftLineEnd.position;
            return;
        }

        a = _staffVisual.position;
        b = _staffVisual.position + _staffVisual.forward * 0.3f;
    }

    Vector3 ProjectOntoShaft(Vector3 worldPoint)
    {
        GetShaftSegment(out var a, out var b);
        var ab = b - a;
        if (ab.sqrMagnitude < 1e-6f)
            return a;

        var t = Mathf.Clamp01(Vector3.Dot(worldPoint - a, ab) / ab.sqrMagnitude);
        return a + ab * t;
    }

    float DistanceToShaft(Vector3 worldPoint)
    {
        GetShaftSegment(out var a, out var b);
        var ab = b - a;
        if (ab.sqrMagnitude < 1e-6f)
            return Vector3.Distance(worldPoint, a);

        var t = Mathf.Clamp01(Vector3.Dot(worldPoint - a, ab) / ab.sqrMagnitude);
        return Vector3.Distance(worldPoint, a + ab * t);
    }

    static Transform FindBone(OVRSkeleton skeleton, params OVRSkeleton.BoneId[] ids)
    {
        foreach (var bone in skeleton.Bones)
        {
            foreach (var id in ids)
            {
                if (bone.Id == id && bone.Transform != null)
                    return bone.Transform;
            }
        }

        return null;
    }

    static bool IsHandTracked(OVRHand hand)
    {
        return hand != null && hand.IsTracked && hand.IsDataValid;
    }

    static bool IsOpticalRoot(OVRHand hand)
    {
        return IsHandTracked(hand) && !hand.PoseSourceInferred;
    }

    bool ControllerSeenByCameras()
    {
        return OVRInput.GetControllerPositionTracked(OVRInput.Controller.RTouch)
            && OVRInput.GetControllerOrientationValid(OVRInput.Controller.RTouch);
    }

    Pose GetWorldPose(OVRInput.Controller device)
    {
        return new Pose(
            _trackingSpace.TransformPoint(OVRInput.GetLocalControllerPosition(device)),
            _trackingSpace.rotation * OVRInput.GetLocalControllerRotation(device));
    }

    void WriteDiagnostics()
    {
        if (diagnosticsText == null)
            return;

        if (Time.unscaledTime < _nextDiagnosticsRefresh)
            return;

        _nextDiagnosticsRefresh = Time.unscaledTime + diagnosticsRefreshInterval;

        var driverLabel = _activeDriver switch
        {
            DriverHand.Left => "L",
            DriverHand.Right => "R",
            _ => "-"
        };

        diagnosticsText.text =
            $"Active input: {OVRInput.GetActiveController()}\n" +
            $"Staff: {_staffSource}\n" +
            $"RTouch camera: {ControllerSeenByCameras()}  Driver: {driverLabel}\n" +
            $"Anchors L:{_leftAnchorValid} R:{_rightAnchorValid}\n" +
            (_staffSource == "Frozen" ? $"Frozen because: {_holdReason}\n" : "") +
            GetSpellDiagnosticLines();
    }

    string GetSpellDiagnosticLines()
    {
        var lines = "";
        if (_spellDrawer != null)
            lines += _spellDrawer.DiagnosticLines + "\n";
        if (_pokeBeam != null)
            lines += _pokeBeam.DiagnosticLines + "\n";
        if (_voiceSummon != null)
            lines += _voiceSummon.DiagnosticLines;
        return lines.TrimEnd();
    }
}
