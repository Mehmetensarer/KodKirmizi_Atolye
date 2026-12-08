using UnityEngine;
using TMPro;

public class ExtinguishableFire : MonoBehaviour
{
    [Header("Doğru Müdahale Ayarları")]
    [Tooltip("Bu yangını söndürecek doğru tüpün Tag adı (Örn: KirmiziTup veya SariTup)")]
    public string correctExtinguisherTag = "KirmiziTup";

    [Tooltip("Yangının tamamen sönmesi için gereken süre (saniye)")]
    public float extinguishDuration = 3.0f;
    private float currentExtinguishTime = 0f;

    [Header("İSG Kuralı: Yangının Dibine Sıkma")]
    [Tooltip("İşaretliyse oyuncunun alevin üstüne değil dibine (alt kısmına) nişan alması gerekir.")]
    public bool requireAimAtBase = true;

    [Tooltip("Yangın merkezinden (tabanından) itibaren kabul edilen maksimum yükseklik (metre)")]
    public float baseHeightTolerance = 0.95f;

    [Header("Yanlış Müdahale (Ceza) Ayarları")]
    [Tooltip("İşaretliyse yanlış tüp sıkıldığında patlama olur (Üst Oda). İşaretsizse alevler büyür ve yayılır (1. Oda).")]
    public bool explodeOnWrongTube = false;

    [Tooltip("Yanlış tüp sıkıldığında devreye girecek 2. alev/yayılma objesi (Örn: fireeffect)")]
    public GameObject spreadOrExplosionObject;

    [Tooltip("Yanlış tüp patlama sesi (Üst oda için)")]
    public AudioSource explosionAudioSource;

    [Header("Arayüz (UI) Bildirimi")]
    public TextMeshProUGUI statusText;

    private bool isExtinguished = false;
    private bool penaltyTriggered = false;
    private Vector3 initialScale;
    private bool multiFlamesCreated = false;
    private Transform floatingLabelTransform;
    private static Material sharedFlameMaterial;

    public bool IsExtinguished => isExtinguished;

    public System.Action<ExtinguishableFire> OnFireExtinguished;

    private void Awake()
    {
        initialScale = transform.localScale;
        HideFloatingLabel();
        EnsureVisibleMultiFlames();
    }

    private void OnEnable()
    {
        HideFloatingLabel();
        EnsureVisibleMultiFlames();
    }

    public void HideFloatingLabel()
    {
        if (floatingLabelTransform == null)
            floatingLabelTransform = transform.Find("Yangin_Tipi_Yazisi");
        if (floatingLabelTransform != null)
            floatingLabelTransform.gameObject.SetActive(false);
    }

    public void SetFloatingLabel(string text, Color color)
    {
        // Alev ve duvarların içine giren yüzen yazıları temiz tutmak için gizlenir
        HideFloatingLabel();
    }

    public void EnsureVisibleMultiFlames()
    {
        foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
        {
            if (!ps.gameObject.activeSelf) ps.gameObject.SetActive(true);
            if (!ps.isPlaying) ps.Play(true);
        }

        if (multiFlamesCreated || transform.Find("Yayilan_Alev_Grubu") != null)
        {
            multiFlamesCreated = true;
            Transform existing = transform.Find("Yayilan_Alev_Grubu");
            if (existing != null)
            {
                foreach (var ps in existing.GetComponentsInChildren<ParticleSystem>(true))
                    if (!ps.isPlaying) ps.Play(true);
            }
            return;
        }

        multiFlamesCreated = true;
        GameObject group = new GameObject("Yayilan_Alev_Grubu");
        group.transform.SetParent(transform, false);

        Material flameMat = GetOrCreateFlameMaterial();

        Vector3[] offsets = new Vector3[]
        {
            new Vector3(0.0f, 0.05f, 0.0f),
            new Vector3(1.15f, -0.65f, 0.45f),
            new Vector3(-1.15f, -0.65f, -0.35f),
            new Vector3(0.45f, -0.35f, -1.05f),
            new Vector3(-0.55f, -0.30f, 1.05f)
        };

        float[] sizes = new float[] { 1.45f, 1.15f, 1.15f, 1.05f, 1.05f };

        for (int i = 0; i < offsets.Length; i++)
        {
            CreateFlameNode(group.transform, $"Alev_Noktasi_{i + 1}", offsets[i], sizes[i], flameMat);
        }

        GameObject lightGO = new GameObject("Alev_Isigi");
        lightGO.transform.SetParent(group.transform, false);
        lightGO.transform.localPosition = new Vector3(0f, 0.8f, 0f);
        Light pointLight = lightGO.AddComponent<Light>();
        pointLight.type = LightType.Point;
        pointLight.color = new Color(1.0f, 0.45f, 0.1f);
        pointLight.intensity = 4.5f;
        pointLight.range = 8.0f;
    }

    private void CreateFlameNode(Transform parent, string nodeName, Vector3 localPos, float scaleFactor, Material mat)
    {
        GameObject go = new GameObject(nodeName);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.65f, 1.15f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.4f, 2.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.75f * scaleFactor, 1.35f * scaleFactor);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.maxParticles = 200;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 26f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 14f;
        shape.radius = 0.28f * scaleFactor;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        Gradient grad = new Gradient();
        grad.SetKeys(
            new GradientColorKey[]
            {
                new GradientColorKey(new Color(1.0f, 0.92f, 0.4f), 0.0f),
                new GradientColorKey(new Color(1.0f, 0.42f, 0.05f), 0.45f),
                new GradientColorKey(new Color(0.65f, 0.10f, 0.02f), 1.0f)
            },
            new GradientAlphaKey[]
            {
                new GradientAlphaKey(0.0f, 0.0f),
                new GradientAlphaKey(0.95f, 0.2f),
                new GradientAlphaKey(0.75f, 0.65f),
                new GradientAlphaKey(0.0f, 1.0f)
            }
        );
        col.color = new ParticleSystem.MinMaxGradient(grad);

        var sizeOverLife = ps.sizeOverLifetime;
        sizeOverLife.enabled = true;
        AnimationCurve curve = new AnimationCurve(
            new Keyframe(0.0f, 0.55f),
            new Keyframe(0.35f, 1.0f),
            new Keyframe(1.0f, 0.15f)
        );
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1.0f, curve);

        var renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = mat;
        renderer.maxParticleSize = 2.0f;

        ps.Play(true);
    }

    private static Material GetOrCreateFlameMaterial()
    {
        if (sharedFlameMaterial != null) return sharedFlameMaterial;

        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Particles/Standard Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        Material mat = new Material(sh);
        Texture2D tex = CreateSoftFlameTexture(64);
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.EnableKeyword("_BLENDMODE_ADD");
        mat.renderQueue = 3000;

        sharedFlameMaterial = mat;
        return sharedFlameMaterial;
    }

    private static Texture2D CreateSoftFlameTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float radial = Mathf.Sqrt(nx * nx * (ny > 0 ? 1.0f + ny * 0.7f : 1.0f) + ny * ny);
                float alpha = Mathf.Clamp01(1f - radial);
                alpha = alpha * alpha * (3f - 2f * alpha);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();
        return tex;
    }

    private void OnTriggerStay(Collider other)
    {
        if (isExtinguished) return;
        if (ISGGameManager.Instance != null && (ISGGameManager.Instance.IsGameOver || ISGGameManager.Instance.IsMissionComplete))
            return;

        if (!other.isTrigger) return;

        ParticleSystem ps = other.GetComponent<ParticleSystem>();
        if (ps != null && !ps.isPlaying) return;

        string sprayTag = ResolveTubeTag(other);
        if (string.IsNullOrEmpty(sprayTag)) return;

        if (sprayTag == correctExtinguisherTag)
        {
            if (requireAimAtBase && !IsAimingAtFireBase(other.transform))
            {
                if (ISGGameManager.Instance != null)
                    ISGGameManager.Instance.RegisterHighAimMistake();
                ShowHudStatus("<color=yellow>Alevlerin üstüne değil, yangının dibine sık.</color>");
                return;
            }

            currentExtinguishTime += Time.deltaTime;

            float scaleRatio = Mathf.Clamp01(1f - (currentExtinguishTime / extinguishDuration));
            transform.localScale = initialScale * Mathf.Max(scaleRatio, 0.1f);

            float progress = Mathf.Clamp01(currentExtinguishTime / Mathf.Max(0.1f, extinguishDuration));
            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.ReportExtinguishProgress(progress);
            }

            int pct = Mathf.Clamp(Mathf.RoundToInt(progress * 100f), 0, 100);
            ShowHudStatus($"Yangın dibinden söndürülüyor: %{pct}");

            if (currentExtinguishTime >= extinguishDuration)
            {
                ExtinguishCompletely();
            }
        }
        else if (IsWrongExtinguisher(sprayTag) && !penaltyTriggered)
        {
            TriggerWrongExtinguisherPenalty(sprayTag);
        }
    }

    private void ShowHudStatus(string message)
    {
        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.RefreshMissionHud(message);
        }
        else if (statusText != null)
        {
            statusText.text = message;
        }
    }

    private bool IsAimingAtFireBase(Transform nozzleTransform)
    {
        Vector3 toFire = transform.position - nozzleTransform.position;
        float dist = Mathf.Max(0.2f, Vector3.Dot(toFire, nozzleTransform.forward));
        Vector3 sprayImpactPoint = nozzleTransform.position + nozzleTransform.forward * dist;

        // Sabit kılıç tutuşunda oyuncu yatay/ortaya baktığında kabul et, sadece belirgin şekilde yukarı bakarsa uyar
        bool isPointingTooHigh = (nozzleTransform.forward.y > 0.30f) && (sprayImpactPoint.y > (transform.position.y + baseHeightTolerance));
        return !isPointingTooHigh;
    }

    private string ResolveTubeTag(Collider other)
    {
        FoamSprayer sprayer = other.GetComponent<FoamSprayer>();
        if (sprayer != null && !string.IsNullOrEmpty(sprayer.tubeTag))
            return sprayer.tubeTag;

        for (Transform t = other.transform; t != null; t = t.parent)
        {
            if (t.CompareTag("KirmiziTup") || t.CompareTag("SariTup") || t.CompareTag("SiyahTup"))
                return t.tag;
        }
        return null;
    }

    private bool IsWrongExtinguisher(string tagToCheck)
    {
        bool isAnyTube = (tagToCheck == "KirmiziTup" || tagToCheck == "SariTup" || tagToCheck == "SiyahTup");
        return isAnyTube && (tagToCheck != correctExtinguisherTag);
    }

    private void TriggerWrongExtinguisherPenalty(string wrongTubeTag)
    {
        penaltyTriggered = true;
        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.RegisterWrongTubeMistake();
            ISGGameManager.Instance.PlayWarningOrSparkSound(correctExtinguisherTag == "SiyahTup");
        }
        ISGGameManager.SendHapticBoth(0.65f, 0.25f);

        if (spreadOrExplosionObject != null)
        {
            spreadOrExplosionObject.SetActive(true);
            foreach (var ps in spreadOrExplosionObject.GetComponentsInChildren<ParticleSystem>(true))
                ps.Play(true);
        }

        if (correctExtinguisherTag == "KirmiziTup")
        {
            transform.localScale *= 1.6f;
            extinguishDuration += 3.0f;

            string msg = wrongTubeTag == "SiyahTup"
                ? "<color=red>Yanlış tüp.</color> CO2 gazı közleri etrafa savurdu ve yangın yayıldı. Katı yangın için Kırmızı Tüp kullan."
                : "<color=red>Yanlış tüp.</color> Köpüklü tüp katı yangını kontrol edemedi, alevler büyüdü. Katı yangın için Kırmızı Tüp kullan.";
            ShowHudStatus(msg);
            return;
        }

        if (correctExtinguisherTag == "SariTup")
        {
            string detail = wrongTubeTag == "KirmiziTup"
                ? "Kuru toz basınçla yanan yağı etrafa sıçrattı ve patlama oldu. Doğru tüp: Sarı Tüp."
                : "Basınçlı CO2 gazı yanan sıvıyı etrafa püskürttü ve patlama oldu. Doğru tüp: Sarı Tüp.";

            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.TriggerMissionFailed_WrongTube("Yanlış müdahale, patlama oldu.", detail, this);
            }
            else
            {
                PlayExplosionAudio();
                transform.localScale *= 2.5f;
                if (statusText != null) statusText.text = "<color=red>Hata.</color> " + detail;
            }
            return;
        }

        if (correctExtinguisherTag == "SiyahTup")
        {
            if (wrongTubeTag == "SariTup")
            {
                string electroDetail =
                    "Sarı tüp su bazlı olduğu için elektriği iletti ve kısa devre patlaması yaşandı. Doğru tüp: Siyah Tüp.";

                if (ISGGameManager.Instance != null)
                {
                    ISGGameManager.Instance.TriggerMissionFailed_WrongTube("Elektrik çarpması, görev başarısız.", electroDetail, this);
                }
                else
                {
                    PlayExplosionAudio();
                    transform.localScale *= 2.5f;
                    if (statusText != null) statusText.text = "<color=red>Hata.</color> " + electroDetail;
                }
                return;
            }

            PlayExplosionAudio();
            transform.localScale *= 1.6f;
            extinguishDuration += 2.5f;
            ShowHudStatus("<color=red>Tehlikeli müdahale.</color> Kuru toz elektrik yangınında kısa devre ve kıvılcım çıkardı. Doğru tüp: Siyah Tüp.");
            return;
        }

        if (explodeOnWrongTube)
        {
            PlayExplosionAudio();
            transform.localScale *= 2.5f;
            ShowHudStatus("<color=red>Hata.</color> Yanlış tüp nedeniyle patlama oldu.");
        }
        else
        {
            transform.localScale *= 1.6f;
            extinguishDuration += 3.0f;
            ShowHudStatus("<color=red>Dikkat.</color> Yanlış tüp kullandın, panodan doğru rengi kontrol et.");
        }
    }

    private void PlayExplosionAudio()
    {
        if (explosionAudioSource != null)
        {
            explosionAudioSource.spatialBlend = 0f;
            explosionAudioSource.volume = 1f;
            explosionAudioSource.mute = false;
            if (explosionAudioSource.clip != null)
                explosionAudioSource.PlayOneShot(explosionAudioSource.clip, 2.5f);
            else
                explosionAudioSource.Play();
        }
    }

    private void ExtinguishCompletely()
    {
        isExtinguished = true;

        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.ClearExtinguishProgress();
            ISGGameManager.Instance.PlayConfirmSound(0.85f, 1.35f);
        }

        if (spreadOrExplosionObject != null)
        {
            spreadOrExplosionObject.SetActive(false);
        }

        ShowHudStatus("<color=#4CFF88>Yangın doğru tüple dibinden güvenli şekilde söndürüldü.</color>");

        OnFireExtinguished?.Invoke(this);
        gameObject.SetActive(false);
    }
}
