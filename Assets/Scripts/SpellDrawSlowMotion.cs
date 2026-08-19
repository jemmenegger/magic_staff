using UnityEngine;

/// <summary>
/// While the spell draw window is open (Unveil / Invoke), enemy motion runs in slow motion.
/// Does not change Time.timeScale — only systems that multiply by <see cref="Scale"/> are affected.
/// </summary>
public static class SpellDrawSlowMotion
{
    public const float DefaultSlowScale = 0.28f;

    public static float Scale { get; private set; } = 1f;

    public static bool IsActive => Scale < 0.999f;

    public static void SetActive(bool active, float slowScale = DefaultSlowScale)
    {
        Scale = active ? Mathf.Clamp(slowScale, 0.05f, 1f) : 1f;
    }
}
