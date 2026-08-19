using System.Reflection;
using UnityEngine;

/// <summary>
/// Hides Meta SDK menu-navigation laser rays (hand/controller/crystal OVRRayHelper).
/// Hand and controller tracking + meshes are left visible.
/// </summary>
public static class StaffVrVisualCleanup
{
    static readonly BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Apply()
    {
        DisableRayHelpers();
        ClearHandRayHelpers();
    }

    static void DisableRayHelpers()
    {
        foreach (var behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
        {
            if (behaviour == null || behaviour.GetType().Name != "OVRRayHelper")
                continue;

            behaviour.enabled = false;
            behaviour.gameObject.SetActive(false);
        }
    }

    static void ClearHandRayHelpers()
    {
        foreach (var hand in Object.FindObjectsByType<OVRHand>(FindObjectsInactive.Include))
            SetMember(hand, typeof(OVRHand), "RayHelper", null);
    }

    static void SetMember(object target, System.Type type, string memberName, object value)
    {
        var field = type.GetField(memberName, InstanceFlags);
        if (field != null)
        {
            field.SetValue(target, value);
            return;
        }

        var property = type.GetProperty(memberName, InstanceFlags);
        property?.SetValue(target, value);
    }
}
