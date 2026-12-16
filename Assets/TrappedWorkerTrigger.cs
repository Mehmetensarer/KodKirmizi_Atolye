using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Üst kat mutfakta mahsur kalan çalışanın (Mahsur_Kalan_Calisan) üzerinde bulunur.
/// VR'da yanına yaklaşarak veya etkileşimle kurtarmayı destekler.
/// </summary>
public class TrappedWorkerTrigger : MonoBehaviour
{
    [Tooltip("Çalışanın başının üzerindeki durum yazısı")]
    public TextMeshPro overheadText;

    [Tooltip("VR oyuncusu bu mesafeye (metre) yaklaştığında otomatik kurtarır")]
    public float rescueDistance = 2.6f;

    private XRBaseInteractable interactable;
    private bool rescued = false;
    private float nextWarnTime = 0f;
    private bool appliedOverlayMaterial = false;
    private readonly List<Material> fadeMaterials = new List<Material>();

    private void Awake()
    {
        interactable = GetComponent<XRBaseInteractable>();
        if (interactable == null)
        {
            interactable = gameObject.AddComponent<XRSimpleInteractable>();
        }
    }

    private void Start()
    {
        ConfigureOverheadLabel();
    }

    private void ConfigureOverheadLabel()
    {
        if (overheadText == null) return;

        overheadText.transform.localPosition = new Vector3(0f, 2.55f, 0f);
        overheadText.rectTransform.sizeDelta = new Vector2(2.4f, 0.8f);
        overheadText.alignment = TextAlignmentOptions.Center;
        overheadText.fontSize = 0.9f;
        overheadText.enableWordWrapping = true;

        if (!appliedOverlayMaterial)
        {
            ISGGameManager.MakeTmpAlwaysVisible(overheadText);
            appliedOverlayMaterial = true;
        }

        // Görev başlamadan çalışan üzerindeki yazı gizli kalsın
        overheadText.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        if (interactable != null)
        {
            interactable.selectEntered.AddListener(OnInteracted);
            interactable.activated.AddListener(OnActivated);
        }
    }

    private void OnDisable()
    {
        if (interactable != null)
        {
            interactable.selectEntered.RemoveListener(OnInteracted);
            interactable.activated.RemoveListener(OnActivated);
        }
    }

    private void Update()
    {
        if (rescued) return;

        ISGGameManager gm = ISGGameManager.Instance;
        Camera cam = Camera.main;

        if (overheadText != null)
        {
            if (!appliedOverlayMaterial)
            {
                ConfigureOverheadLabel();
            }

            bool shouldShowLabel = (gm != null && gm.IsPhase2Active && !rescued);
            if (overheadText.gameObject.activeSelf != shouldShowLabel)
            {
                overheadText.gameObject.SetActive(shouldShowLabel);
            }

            if (shouldShowLabel)
            {
                if (gm.requireUpperFireExtinguishedForRescue && !gm.AreAllUpperFiresExtinguished)
                {
                    gm.GetUpperFiresProgress(out int ext, out int tot);
                    overheadText.text = $"<b>Mahsur Kalan Çalışan</b>\n<color=#FFD54F><size=78%>Önce üst kattaki tüm yangınları söndür ({ext} / {tot})</size></color>";
                }
                else
                {
                    overheadText.text = "<color=#4CFF88><b>Mahsur Kalan Çalışan</b></color>\n<size=78%>Kurtarmak için yanına yaklaş</size>";
                }

                if (cam != null)
                {
                    Vector3 lookDir = overheadText.transform.position - cam.transform.position;
                    if (lookDir.sqrMagnitude > 0.001f)
                        overheadText.transform.rotation = Quaternion.LookRotation(lookDir);
                }
            }
        }

        if (cam != null)
        {
            Vector3 camPos = cam.transform.position;
            float heightDiff = Mathf.Abs(camPos.y - (transform.position.y + 1.2f));
            float horizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(transform.position.x, transform.position.z));

            if (heightDiff < 2.5f && horizDist <= rescueDistance)
            {
                if (gm != null)
                {
                    bool blockedByFire = gm.requireUpperFireExtinguishedForRescue && !gm.AreAllUpperFiresExtinguished;
                    if (!blockedByFire)
                    {
                        gm.TryRescueWorker();
                    }
                    else if (Time.time >= nextWarnTime)
                    {
                        nextWarnTime = Time.time + 2.5f;
                        gm.TryRescueWorker();
                    }
                }
            }
        }
    }

    private void OnInteracted(UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs args)
    {
        if (ISGGameManager.Instance != null)
            ISGGameManager.Instance.TryRescueWorker();
    }

    private void OnActivated(UnityEngine.XR.Interaction.Toolkit.ActivateEventArgs args)
    {
        if (ISGGameManager.Instance != null)
            ISGGameManager.Instance.TryRescueWorker();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (rescued) return;

        if (IsPlayerOrHand(other))
        {
            if (ISGGameManager.Instance != null)
                ISGGameManager.Instance.TryRescueWorker();
        }
    }

    private bool IsPlayerOrHand(Collider other)
    {
        if (other.CompareTag("Player")) return true;
        if (other.GetComponentInParent<CharacterController>() != null) return true;
        string n = other.name.ToLowerInvariant();
        return n.Contains("camera") || n.Contains("hand") || n.Contains("controller") || n.Contains("xr origin");
    }

    public void MarkRescuedVisuals()
    {
        rescued = true;
        if (overheadText != null)
        {
            overheadText.gameObject.SetActive(true);
            overheadText.text = "Çalışan Kurtarıldı";
            overheadText.color = Color.green;
        }
        StartCoroutine(FadeOutAndHideCoroutine(1.5f));
    }

    private IEnumerator FadeOutAndHideCoroutine(float duration)
    {
        Renderer[] allRenderers = GetComponentsInChildren<Renderer>(true);
        var entries = new List<(Material mat, Color baseColor)>();
        Renderer overheadRenderer = overheadText != null ? overheadText.GetComponent<Renderer>() : null;

        for (int i = 0; i < allRenderers.Length; i++)
        {
            Renderer r = allRenderers[i];
            if (r == null || r == overheadRenderer) continue;

            Material[] srcMats = r.sharedMaterials;
            if (srcMats == null || srcMats.Length == 0) continue;

            Material[] replacedMats = new Material[srcMats.Length];
            for (int m = 0; m < srcMats.Length; m++)
            {
                Material src = srcMats[m];
                Color origColor = Color.white;
                Texture2D origTex = null;

                if (src != null)
                {
                    if (src.HasProperty("_BaseColor"))
                        origColor = src.GetColor("_BaseColor");
                    else if (src.HasProperty("_Color"))
                        origColor = src.color;

                    if (src.HasProperty("_BaseMap"))
                        origTex = src.GetTexture("_BaseMap") as Texture2D;
                    else if (src.HasProperty("_MainTex"))
                        origTex = src.mainTexture as Texture2D;
                }

                Material fadeMat = RuntimeShaderProvider.CreateUnlitTexturedMaterial(origTex, origColor, false, 3000);
                replacedMats[m] = fadeMat;
                fadeMaterials.Add(fadeMat);
                entries.Add((fadeMat, origColor));
            }
            r.sharedMaterials = replacedMats;
        }

        Color origTextColor = overheadText != null ? overheadText.color : Color.green;
        float elapsed = 0f;
        float safeDur = Mathf.Max(0.2f, duration);

        while (elapsed < safeDur)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / safeDur);
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, t);

            for (int i = 0; i < entries.Count; i++)
            {
                Material mat = entries[i].mat;
                if (mat == null) continue;
                Color c = entries[i].baseColor;
                c.a *= alpha;
                mat.color = c;
                if (mat.HasProperty("_BaseColor"))
                    mat.SetColor("_BaseColor", c);
            }

            if (overheadText != null)
            {
                Color tc = origTextColor;
                tc.a = alpha;
                overheadText.color = tc;
            }

            yield return null;
        }

        HideWorker();
    }

    private void OnDestroy()
    {
        for (int i = 0; i < fadeMaterials.Count; i++)
        {
            if (fadeMaterials[i] != null)
                Destroy(fadeMaterials[i]);
        }
        fadeMaterials.Clear();
    }

    private void HideWorker()
    {
        gameObject.SetActive(false);
    }
}
