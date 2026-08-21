using UnityEngine;

/// <summary>Cached VR headset / audio listener transform for distance-based volume.</summary>
public static class StaffListenerCache
{
    static Transform _listener;
    static float _nextResolveTime;

    public static Transform Listener
    {
        get
        {
            if (_listener != null)
                return _listener;

            if (Time.unscaledTime < _nextResolveTime)
                return null;

            _nextResolveTime = Time.unscaledTime + 1f;
            var rig = Object.FindAnyObjectByType<OVRCameraRig>();
            if (rig != null && rig.centerEyeAnchor != null)
            {
                _listener = rig.centerEyeAnchor;
                return _listener;
            }

            var audioListener = Object.FindAnyObjectByType<AudioListener>();
            _listener = audioListener != null ? audioListener.transform : null;
            return _listener;
        }
    }
}
