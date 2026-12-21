using UnityEngine;

/// <summary>Hides the Meta SDK pointer visuals while retaining hand and controller tracking.</summary>
public static class StaffVrVisualCleanup
{
    public static void Apply()
    {
        // The SDK reactivates its assigned ray when it shows a controller or hand.
        foreach (var controller in Object.FindObjectsByType<OVRControllerHelper>(FindObjectsInactive.Include))
            controller.RayHelper = null;

        foreach (var hand in Object.FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
            hand.RayHelper = null;

        foreach (var ray in Object.FindObjectsByType<OVRRayHelper>(FindObjectsInactive.Include))
            ray.gameObject.SetActive(false);
    }
}
