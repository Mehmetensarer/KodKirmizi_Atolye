using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Android / Quest 3 APK derlemesinde Unity shader stripping nedeniyle
/// prosedürel materyallerin pembe (magenta) çıkmasını önlemek için
/// Resources/RuntimeShaders içindeki URP şablon materyallerinden güvenli üretim yapar.
/// </summary>
public static class RuntimeShaderProvider
{
    private static Material cachedLitTemplate;
    private static Material cachedUnlitOpaqueTemplate;
    private static Material cachedUnlitTransparentTemplate;
    private static Material cachedParticlesAlphaTemplate;
    private static Material cachedParticlesAdditiveTemplate;

    private static Material LoadTemplate(ref Material cache, string resourceName)
    {
        if (cache != null) return cache;
        cache = Resources.Load<Material>("RuntimeShaders/" + resourceName);
        return cache;
    }

    public static Material CreateLitMaterial(Color color, float smoothness = 0.25f, float metallic = 0f, Color emission = default)
    {
        Material tpl = LoadTemplate(ref cachedLitTemplate, "URP_Lit_Template");
        Material mat;
        if (tpl != null)
        {
            mat = new Material(tpl);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            mat = new Material(sh);
        }

        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);

        if (emission != default && emission != Color.black && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission);
        }
        else if (mat.HasProperty("_EmissionColor"))
        {
            mat.SetColor("_EmissionColor", Color.black);
        }

        return mat;
    }

    public static Material CreateUnlitMaterial(Color color, bool transparent, bool alwaysOnTop = false, int renderQueue = -1)
    {
        Material tpl = transparent
            ? LoadTemplate(ref cachedUnlitTransparentTemplate, "URP_Unlit_Transparent_Template")
            : LoadTemplate(ref cachedUnlitOpaqueTemplate, "URP_Unlit_Opaque_Template");

        Material mat;
        if (tpl != null)
        {
            mat = new Material(tpl);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find(transparent ? "Unlit/Transparent" : "Unlit/Color");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            mat = new Material(sh);
        }

        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);

        if (transparent)
        {
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = renderQueue >= 0 ? renderQueue : (alwaysOnTop ? 3999 : 3000);
        }
        else if (renderQueue >= 0)
        {
            mat.renderQueue = renderQueue;
        }

        if (alwaysOnTop && mat.HasProperty("_ZTest"))
        {
            mat.SetFloat("_ZTest", (float)CompareFunction.Always);
        }

        return mat;
    }

    public static Material CreateUnlitTexturedMaterial(Texture2D tex, Color color, bool alwaysOnTop = false, int renderQueue = 3995)
    {
        Material mat = CreateUnlitMaterial(color, true, alwaysOnTop, renderQueue);
        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        }
        return mat;
    }

    public static Material CreateParticleMaterial(Color color, bool additive = false, Texture2D tex = null)
    {
        Material tpl = additive
            ? LoadTemplate(ref cachedParticlesAdditiveTemplate, "URP_Particles_Additive_Template")
            : LoadTemplate(ref cachedParticlesAlphaTemplate, "URP_Particles_Alpha_Template");

        Material mat;
        if (tpl != null)
        {
            mat = new Material(tpl);
        }
        else
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Standard");
            mat = new Material(sh);
        }

        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        }

        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");

        if (additive)
        {
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.One);
            mat.EnableKeyword("_BLENDMODE_ADD");
        }
        else
        {
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        }

        mat.renderQueue = 3000;
        return mat;
    }
}
