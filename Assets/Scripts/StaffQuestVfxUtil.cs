using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Quest-friendly particle/line material helpers (URP Unlit, no custom shader dependency).</summary>
public static class StaffQuestVfxUtil
{
    static Texture2D _softDotTexture;
    static Material _softDotMaterialTemplate;

    public static Color SpectralColor(Color color)
    {
        float value = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
        return new Color(0.18f * value, 0.68f * value, value, color.a * 0.52f);
    }

    public static void TintSpectral(GameObject root)
    {
        var properties = new MaterialPropertyBlock();
        foreach (var renderer in root.GetComponentsInChildren<Renderer>())
        {
            var material = renderer.sharedMaterial;
            if (material == null)
                continue;
            string property = material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
            if (!material.HasProperty(property))
                continue;
            renderer.GetPropertyBlock(properties);
            properties.SetColor(property, SpectralColor(material.GetColor(property)));
            renderer.SetPropertyBlock(properties);
            properties.Clear();
        }

        foreach (var particle in root.GetComponentsInChildren<ParticleSystem>())
        {
            var main = particle.main;
            main.startColor = Neutralize(main.startColor);
            var lifetime = particle.colorOverLifetime;
            if (lifetime.enabled)
                lifetime.color = Neutralize(lifetime.color);
        }

        foreach (var light in root.GetComponentsInChildren<Light>())
            light.color = SpectralColor(light.color);
    }

    static ParticleSystem.MinMaxGradient Neutralize(ParticleSystem.MinMaxGradient colors)
    {
        Color Neutral(Color color)
        {
            float value = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            return new Color(value, value, value, color.a);
        }

        Gradient Points(Gradient gradient)
        {
            var keys = gradient.colorKeys;
            for (int i = 0; i < keys.Length; i++)
                keys[i].color = Neutral(keys[i].color);
            var result = new Gradient { mode = gradient.mode };
            result.SetKeys(keys, gradient.alphaKeys);
            return result;
        }

        return colors.mode switch
        {
            ParticleSystemGradientMode.Gradient => new ParticleSystem.MinMaxGradient(Points(colors.gradient)),
            ParticleSystemGradientMode.TwoGradients => new ParticleSystem.MinMaxGradient(Points(colors.gradientMin), Points(colors.gradientMax)),
            ParticleSystemGradientMode.TwoColors => new ParticleSystem.MinMaxGradient(Neutral(colors.colorMin), Neutral(colors.colorMax)),
            ParticleSystemGradientMode.RandomColor => new ParticleSystem.MinMaxGradient(Points(colors.gradient)) { mode = ParticleSystemGradientMode.RandomColor },
            _ => new ParticleSystem.MinMaxGradient(Neutral(colors.color))
        };
    }

    public static Material CreateParticleMaterial(Color hdrColor, bool alphaBlend = true, bool additive = false)
    {
        var mat = CloneSoftDotMaterial();
        if (mat == null)
        {
            mat = CreateRuntimeParticleMaterial(hdrColor, alphaBlend, additive);
        }
        else if (mat.HasProperty("_BaseColor"))
        {
            mat.SetColor("_BaseColor", hdrColor);
        }

        BindSoftDotTexture(mat);
        return mat;
    }

    public static Material CreateLightningBoltMaterial(
        Color hdrColor,
        float intensity = 2.8f,
        float edgeSoftness = 0.32f,
        Material template = null)
    {
        Material mat;
        if (template != null)
            mat = new Material(template);
        else
        {
            var shader = Shader.Find("MagicStaff/EclipseLightningStrike");
            if (shader == null)
                return CreateRuntimeParticleMaterial(hdrColor, alphaBlend: true, additive: false);

            mat = new Material(shader);
        }

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hdrColor);
        else if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hdrColor);

        if (mat.HasProperty("_Intensity"))
            mat.SetFloat("_Intensity", intensity);
        if (mat.HasProperty("_EdgeSoftness"))
            mat.SetFloat("_EdgeSoftness", edgeSoftness);
        if (mat.HasProperty("_ScrollSpeed"))
            mat.SetFloat("_ScrollSpeed", 14f);
        if (mat.HasProperty("_NoiseScale"))
            mat.SetFloat("_NoiseScale", 18f);

        return mat;
    }

    /// <summary>Solid HDR line for LineRenderer bolts (thick core, no soft-edge lightning shader).</summary>
    public static Material CreateSolidBoltLineMaterial(Color hdrColor, Material template = null)
    {
        Material mat;
        if (template != null)
        {
            mat = new Material(template);
        }
        else
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Sprites/Default");
            mat = new Material(shader);
            EnsureTransparentParticleMaterial(mat);
        }

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hdrColor);
        else if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hdrColor);

        return mat;
    }

    public static Material CloneSoftDotMaterial()
    {
        var template = GetSoftDotMaterialTemplate();
        return template != null ? new Material(template) : null;
    }

    public static Material GetSoftDotMaterialTemplate()
    {
        if (_softDotMaterialTemplate != null)
            return _softDotMaterialTemplate;

        _softDotMaterialTemplate = Resources.Load<Material>("SoftDotParticle");
        return _softDotMaterialTemplate;
    }

    static Material CreateRuntimeParticleMaterial(Color hdrColor, bool alphaBlend, bool additive)
    {
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(shader);
        ConfigureTransparentMaterial(mat, additive || alphaBlend, additive);

        if (mat.HasProperty("_BaseColor"))
            mat.SetColor("_BaseColor", hdrColor);
        else if (mat.HasProperty("_Color"))
            mat.SetColor("_Color", hdrColor);

        return mat;
    }

    public static void EnsureTransparentParticleMaterial(Material mat, bool additive = false)
    {
        if (mat == null)
            return;

        ConfigureTransparentMaterial(mat, transparent: true, additive);
    }

    static void ConfigureTransparentMaterial(Material mat, bool transparent, bool additive)
    {
        if (mat.HasProperty("_Surface"))
            mat.SetFloat("_Surface", transparent ? 1f : 0f);
        if (mat.HasProperty("_AlphaClip"))
            mat.SetFloat("_AlphaClip", 0f);
        if (mat.HasProperty("_AlphaToMask"))
            mat.SetFloat("_AlphaToMask", 0f);
        if (mat.HasProperty("_SoftParticlesEnabled"))
            mat.SetFloat("_SoftParticlesEnabled", 0f);
        if (mat.HasProperty("_ZWrite"))
            mat.SetFloat("_ZWrite", 0f);

        if (additive)
        {
            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_SrcBlend"))
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend"))
                mat.SetFloat("_DstBlend", (float)BlendMode.One);
        }
        else
        {
            // Standard alpha fade — matches URP Particles/Unlit "Alpha" blending mode.
            if (mat.HasProperty("_Blend"))
                mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend"))
                mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend"))
                mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        }

        mat.renderQueue = (int)RenderQueue.Transparent;
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_SURFACE_TYPE_OPAQUE");
        mat.SetShaderPassEnabled("DepthOnly", false);
        mat.SetShaderPassEnabled("SHADOWCASTER", false);
    }

    public static Texture2D GetSoftDotTexture()
    {
        if (_softDotTexture != null)
            return _softDotTexture;

        _softDotTexture = Resources.Load<Texture2D>("SoftDotParticle");
        if (_softDotTexture == null)
            _softDotTexture = CreateSoftDotTexture();

        return _softDotTexture;
    }

    static Texture2D CreateSoftDotTexture()
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "StaffQuest_SoftDot",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };

        var pixels = new Color32[size * size];
        var center = (size - 1) * 0.5f;
        var sigma = size * 0.18f;
        var invTwoSigmaSq = 1f / (2f * sigma * sigma);

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var dx = x - center;
                var dy = y - center;
                var alpha = Mathf.Exp(-(dx * dx + dy * dy) * invTwoSigmaSq);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    public static void BindSoftDotTexture(Material mat)
    {
        BindParticleTexture(mat, GetSoftDotTexture());
    }

    public static void BindParticleTexture(Material mat, Texture2D texture)
    {
        if (mat == null || texture == null)
            return;

        // URP Particles/Unlit reads _BaseMap; Quest also needs mainTexture set explicitly.
        if (mat.HasProperty("_BaseMap"))
            mat.SetTexture("_BaseMap", texture);
        if (mat.HasProperty("_MainTex"))
            mat.SetTexture("_MainTex", texture);
        mat.mainTexture = texture;
    }

    public static void ConfigureParticleRenderer(
        ParticleSystem ps,
        Material materialInstance = null,
        Texture2D texture = null,
        bool? additive = null)
    {
        if (ps == null)
            return;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        if (renderer == null)
            return;

        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortMode = ParticleSystemSortMode.Distance;
        renderer.minParticleSize = 0f;
        renderer.maxParticleSize = 12f;
        renderer.lengthScale = 1f;
        renderer.velocityScale = 0f;

        if (materialInstance == null)
            materialInstance = renderer.material;

        if (materialInstance == null)
            return;

        var useAdditive = additive ?? IsAdditiveMaterial(materialInstance);
        EnsureTransparentParticleMaterial(materialInstance, useAdditive);
        if (texture != null)
            BindParticleTexture(materialInstance, texture);
        else
            BindSoftDotTexture(materialInstance);

        renderer.material = materialInstance;
    }

    static bool IsAdditiveMaterial(Material mat)
    {
        if (mat == null || !mat.HasProperty("_DstBlend"))
            return false;

        return mat.GetFloat("_DstBlend") == (float)BlendMode.One;
    }
}
