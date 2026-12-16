using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using TMPro;

/// <summary>
/// Tüpün namlu ucundaki Kopuk_Efekti objesine eklenir.
/// Tüpleri Minecraft kılıcı gibi oyuncunun kamerasına sabitler,
/// A veya B ile bakılan tüpü alır/değiştirir, A ile köpük püskürtür, Y ile tüm tüpleri standa sıfırlar.
/// </summary>
[RequireComponent(typeof(ParticleSystem))]
public class FoamSprayer : MonoBehaviour
{
    public static readonly List<FoamSprayer> AllSprayers = new List<FoamSprayer>();
    public static FoamSprayer CurrentlyEquipped { get; private set; }

    [Tooltip("Bu tüpün tipi: KirmiziTup / SariTup / SiyahTup (ExtinguishableFire ile aynı yazım)")]
    public string tubeTag = "KirmiziTup";

    [Tooltip("Tüpün XR Grab Interactable'ı. Boşsa üst objelerde aranır.")]
    public XRGrabInteractable grabInteractable;

    [Tooltip("Köpüğün söndürme alanı (Is Trigger Box Collider). Boşsa bu objede aranır.")]
    public Collider sprayCollider;

    [Tooltip("Tüp sıkılırken çalacak basınçlı köpük/gaz sesi")]
    public AudioSource sprayAudioSource;

    [Header("Köpük Hız, Boyut ve Yoğunluk Ayarları")]
    [Tooltip("Köpük partiküllerinin çıkış hızı")]
    public float foamStartSpeed = 16.0f;

    [Tooltip("Saniyede püskürtülen köpük partikül sayısı (Yoğunluk)")]
    public float foamEmissionRate = 220.0f;

    [Tooltip("Köpük taneciklerinin minimum boyutu (local scale küçük olduğu için yüksek tutulur)")]
    public float foamMinSize = 3.5f;

    [Tooltip("Köpük taneciklerinin maksimum boyutu")]
    public float foamMaxSize = 6.0f;

    private ParticleSystem foam;
    private Transform tubeRoot;
    private Transform initialParent;
    private Vector3 initialWorldPos;
    private Quaternion initialWorldRot;
    private Vector3 initialLocalScale;
    private Rigidbody tubeRigidbody;
    private Collider[] solidColliders;
    private bool isEquipped = false;
    private GameObject standLabelRoot;

    private static bool prevRightTrigger = false;
    private static bool prevRightB = false;
    private static bool prevAnyGrip = false;
    private static bool prevLeftX = false;
    private static bool prevLeftY = false;
    private static bool triggerConsumedByEquip = false;
    private static float nextSprayHapticTime = 0f;
    private static float nextInteractAllowedTime = 0f;
    private static readonly RaycastHit[] TubeCastBuffer = new RaycastHit[24];

    private void Awake()
    {
        foam = GetComponent<ParticleSystem>();
        if (sprayCollider == null) sprayCollider = GetComponent<Collider>();
        if (grabInteractable == null) grabInteractable = GetComponentInParent<XRGrabInteractable>();
        if (sprayAudioSource == null) sprayAudioSource = GetComponent<AudioSource>();

        tubeRoot = grabInteractable != null
            ? grabInteractable.transform
            : (transform.parent != null ? transform.parent : transform);

        initialParent = tubeRoot.parent;
        initialWorldPos = tubeRoot.position;
        initialWorldRot = tubeRoot.rotation;
        initialLocalScale = tubeRoot.localScale;

        tubeRigidbody = tubeRoot.GetComponent<Rigidbody>();
        if (tubeRigidbody != null)
        {
            if (!tubeRigidbody.isKinematic)
            {
                tubeRigidbody.velocity = Vector3.zero;
                tubeRigidbody.angularVelocity = Vector3.zero;
            }
            tubeRigidbody.isKinematic = true;
            tubeRigidbody.useGravity = false;
        }

        List<Collider> solids = new List<Collider>();
        foreach (Collider col in tubeRoot.GetComponentsInChildren<Collider>(true))
        {
            if (col != null && !col.isTrigger && col != sprayCollider)
            {
                solids.Add(col);
            }
        }
        solidColliders = solids.ToArray();

        // XRGrabInteractable kapatılır ki sağ analog çubuk tüpü çevirmek için kamerayı kilitlemesin
        if (grabInteractable != null)
        {
            grabInteractable.enabled = false;
        }

        AllSprayers.RemoveAll(s => s == null);
        if (!AllSprayers.Contains(this))
        {
            AllSprayers.Add(this);
        }

        ApplyFoamParticleSettings();
        StopSpray();
    }

    private void Start()
    {
        CreateStandInfoLabel();
    }

    private void OnDestroy()
    {
        if (standLabelRoot != null)
        {
            Destroy(standLabelRoot);
        }
        AllSprayers.Remove(this);
        if (CurrentlyEquipped == this)
        {
            CurrentlyEquipped = null;
        }
    }

    private void Update()
    {
        if (standLabelRoot == null) return;

        if (isEquipped || !gameObject.activeInHierarchy)
        {
            if (standLabelRoot.activeSelf)
                standLabelRoot.SetActive(false);
            return;
        }

        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 anchorPos = tubeRoot != null ? tubeRoot.position : initialWorldPos;
        Vector3 labelPos = anchorPos + Vector3.up * 1.18f;
        float dist = Vector3.Distance(cam.transform.position, labelPos);
        bool shouldShow = dist <= 10.0f;
        if (standLabelRoot.activeSelf != shouldShow)
        {
            standLabelRoot.SetActive(shouldShow);
        }

        if (shouldShow)
        {
            standLabelRoot.transform.position = labelPos;
            Vector3 lookDir = labelPos - cam.transform.position;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.001f)
            {
                standLabelRoot.transform.rotation = Quaternion.LookRotation(lookDir);
            }
        }
    }

    private void CreateStandInfoLabel()
    {
        if (standLabelRoot != null) return;

        standLabelRoot = new GameObject($"Tup_Bilgi_Etiketi_{tubeTag}");
        standLabelRoot.transform.position = initialWorldPos + Vector3.up * 1.18f;
        standLabelRoot.transform.localScale = Vector3.one;

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "Etiket_ArkaPlan";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(standLabelRoot.transform, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.015f);
        bg.transform.localScale = new Vector3(0.56f, 0.42f, 1f);
        Renderer bgRenderer = bg.GetComponent<Renderer>();
        if (bgRenderer != null)
        {
            bgRenderer.sharedMaterial = CreatePanelMaterial(new Color(0.05f, 0.08f, 0.13f, 0.84f), true);
        }

        Color accentColor = GetAccentColorForTag(tubeTag);
        GameObject strip = GameObject.CreatePrimitive(PrimitiveType.Quad);
        strip.name = "Etiket_Renk_Seridi";
        Destroy(strip.GetComponent<Collider>());
        strip.transform.SetParent(standLabelRoot.transform, false);
        strip.transform.localPosition = new Vector3(0f, 0.193f, 0.012f);
        strip.transform.localScale = new Vector3(0.56f, 0.035f, 1f);
        Renderer stripRenderer = strip.GetComponent<Renderer>();
        if (stripRenderer != null)
        {
            stripRenderer.sharedMaterial = CreatePanelMaterial(accentColor, false);
        }

        GameObject textGO = new GameObject("Etiket_Yazi");
        textGO.transform.SetParent(standLabelRoot.transform, false);
        textGO.transform.localPosition = new Vector3(0f, -0.01f, 0f);
        TextMeshPro tmp = textGO.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(0.52f, 0.36f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 0.42f;
        tmp.enableWordWrapping = true;
        tmp.color = Color.white;
        tmp.outlineWidth = 0.16f;
        tmp.outlineColor = new Color32(0, 0, 0, 220);
        tmp.sortingOrder = 4;
        tmp.text = GetStandLabelText(tubeTag);
    }

    private static Color GetAccentColorForTag(string tagVal)
    {
        if (tagVal == "SariTup") return new Color(1.0f, 0.80f, 0.15f, 1f);
        if (tagVal == "SiyahTup") return new Color(0.35f, 0.78f, 0.98f, 1f);
        return new Color(0.95f, 0.24f, 0.20f, 1f);
    }

    private static string GetStandLabelText(string tagVal)
    {
        if (tagVal == "SariTup")
        {
            return "<b><color=#FFD54F>SARI TÜP</color></b>\n" +
                   "<size=78%>Köpüklü\nSıvı ve yağ (mutfak)\nÖrter, soğutur, oksijeni keser</size>";
        }
        if (tagVal == "SiyahTup")
        {
            return "<b><color=#80D8FF>SİYAH TÜP</color></b>\n" +
                   "<size=78%>CO2 (Karbondioksit)\nElektrik ve elektronik\nİletken değil, oksijeni iter</size>";
        }
        return "<b><color=#FF6B6B>KIRMIZI TÜP</color></b>\n" +
               "<size=78%>Kuru Kimyevi Toz\nKatı madde (ahşap, kağıt)\nOksijeni keserek boğar</size>";
    }

    private static Material CreatePanelMaterial(Color color, bool transparent)
    {
        return RuntimeShaderProvider.CreateUnlitMaterial(color, transparent);
    }

    public void ApplyFoamParticleSettings()
    {
        if (foam == null) foam = GetComponent<ParticleSystem>();
        if (foam == null) return;

        var main = foam.main;
        main.startSpeed = foamStartSpeed;
        main.startSize = new ParticleSystem.MinMaxCurve(foamMinSize, foamMaxSize);
        main.maxParticles = Application.isMobilePlatform ? 900 : 2500;

        var emission = foam.emission;
        emission.enabled = true;
        emission.rateOverTime = foamEmissionRate;

        var renderer = GetComponent<ParticleSystemRenderer>();
        if (renderer != null)
        {
            renderer.maxParticleSize = 2.0f;
        }
    }

    public void EquipToPlayerHand()
    {
        MissionTrigger.ReleaseCurrentlyHeldMissionBox();

        if (CurrentlyEquipped != null && CurrentlyEquipped != this)
        {
            CurrentlyEquipped.UnequipAndReturnToStand();
        }

        CurrentlyEquipped = this;
        isEquipped = true;
        StopSpray();

        if (solidColliders != null)
        {
            for (int i = 0; i < solidColliders.Length; i++)
            {
                if (solidColliders[i] != null)
                    solidColliders[i].enabled = false;
            }
        }

        if (tubeRigidbody != null)
        {
            if (!tubeRigidbody.isKinematic)
            {
                tubeRigidbody.velocity = Vector3.zero;
                tubeRigidbody.angularVelocity = Vector3.zero;
            }
            tubeRigidbody.isKinematic = true;
            tubeRigidbody.useGravity = false;
        }

        UpdateEquippedTransform();
        nextInteractAllowedTime = Time.time + 0.25f;

        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.PlayConfirmSound(0.45f, 1.1f);
            ISGGameManager.Instance.RefreshMissionHud($"{GetTurkishTubeName()} eline alındı. Sıkmak için Sağ Tetik, bırakmak için B/Grip.");
        }
    }

    public void DropInFrontOfPlayer()
    {
        StopSpray();
        isEquipped = false;
        if (CurrentlyEquipped == this)
        {
            CurrentlyEquipped = null;
        }

        Camera cam = Camera.main;
        Vector3 dropPos = initialWorldPos;
        Quaternion dropRot = initialWorldRot;

        if (cam != null && tubeRoot != null)
        {
            Vector3 camPos = cam.transform.position;
            Vector3 flatFwd = cam.transform.forward;
            flatFwd.y = 0f;
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            float dropDist = 0.95f;
            RaycastHit[] fwdHits = Physics.RaycastAll(new Vector3(camPos.x, camPos.y - 0.15f, camPos.z), flatFwd, 1.25f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < fwdHits.Length; i++)
            {
                Collider col = fwdHits[i].collider;
                if (IsIgnoredPlayerOrSelfCollider(col, tubeRoot)) continue;
                if (fwdHits[i].distance < dropDist + 0.35f)
                {
                    dropDist = Mathf.Max(0.45f, fwdHits[i].distance - 0.35f);
                }
            }

            Vector3 xzTarget = camPos + flatFwd * dropDist;
            float groundY = camPos.y - 1.55f;
            float bestDownDist = float.MaxValue;
            RaycastHit[] downHits = Physics.RaycastAll(new Vector3(xzTarget.x, camPos.y + 0.35f, xzTarget.z), Vector3.down, 4.5f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < downHits.Length; i++)
            {
                Collider col = downHits[i].collider;
                if (IsIgnoredPlayerOrSelfCollider(col, tubeRoot)) continue;
                if (downHits[i].point.y > camPos.y + 0.15f) continue;
                if (downHits[i].distance < bestDownDist)
                {
                    bestDownDist = downHits[i].distance;
                    groundY = downHits[i].point.y;
                }
            }

            dropPos = new Vector3(xzTarget.x, groundY + 0.01f, xzTarget.z);
            dropRot = Quaternion.Euler(180f, cam.transform.eulerAngles.y, 0f);
        }

        if (tubeRoot != null)
        {
            tubeRoot.SetParent(initialParent, true);
            tubeRoot.position = dropPos;
            tubeRoot.rotation = dropRot;
            tubeRoot.localScale = initialLocalScale;
        }

        if (tubeRigidbody != null)
        {
            if (!tubeRigidbody.isKinematic)
            {
                tubeRigidbody.velocity = Vector3.zero;
                tubeRigidbody.angularVelocity = Vector3.zero;
            }
            tubeRigidbody.isKinematic = true;
            tubeRigidbody.useGravity = false;
        }

        if (solidColliders != null)
        {
            for (int i = 0; i < solidColliders.Length; i++)
            {
                if (solidColliders[i] != null)
                    solidColliders[i].enabled = true;
            }
        }

        nextInteractAllowedTime = Time.time + 0.25f;
        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.PlayConfirmSound(0.38f, 0.85f);
            ISGGameManager.Instance.RefreshMissionHud($"{GetTurkishTubeName()} yere bırakıldı.");
        }
    }

    private static bool IsIgnoredPlayerOrSelfCollider(Collider col, Transform selfRoot)
    {
        if (col == null) return true;
        if (selfRoot != null && (col.transform == selfRoot || col.transform.IsChildOf(selfRoot)))
            return true;
        if (col.CompareTag("Player") || col.GetComponentInParent<CharacterController>() != null)
            return true;
        string n = col.name.ToLowerInvariant();
        return n.Contains("xr origin") || n.Contains("camera") || n.Contains("player") || n.Contains("hand") || n.Contains("controller");
    }

    public static bool HasLookedAtTube()
    {
        return FindLookedAtUnequippedTube() != null;
    }

    public Vector3 GetWorldPosition()
    {
        return tubeRoot != null ? tubeRoot.position : transform.position;
    }

    public void UnequipAndReturnToStand()
    {
        StopSpray();
        isEquipped = false;
        if (CurrentlyEquipped == this)
        {
            CurrentlyEquipped = null;
        }

        if (tubeRoot != null)
        {
            tubeRoot.SetParent(initialParent, true);
            tubeRoot.position = initialWorldPos;
            tubeRoot.rotation = initialWorldRot;
            tubeRoot.localScale = initialLocalScale;
        }

        if (tubeRigidbody != null)
        {
            if (!tubeRigidbody.isKinematic)
            {
                tubeRigidbody.velocity = Vector3.zero;
                tubeRigidbody.angularVelocity = Vector3.zero;
            }
            tubeRigidbody.isKinematic = true;
            tubeRigidbody.useGravity = false;
        }

        if (solidColliders != null)
        {
            for (int i = 0; i < solidColliders.Length; i++)
            {
                if (solidColliders[i] != null)
                    solidColliders[i].enabled = true;
            }
        }
    }

    public static void ResetAllTubesToStand()
    {
        MissionTrigger.ReleaseCurrentlyHeldMissionBox();

        if (CurrentlyEquipped != null)
        {
            CurrentlyEquipped.UnequipAndReturnToStand();
        }

        for (int i = 0; i < AllSprayers.Count; i++)
        {
            FoamSprayer sprayer = AllSprayers[i];
            if (sprayer != null)
            {
                sprayer.UnequipAndReturnToStand();
            }
        }

        CurrentlyEquipped = null;
        triggerConsumedByEquip = false;
    }

    public static void StopAndReleaseAllHeld()
    {
        for (int i = 0; i < AllSprayers.Count; i++)
        {
            FoamSprayer sprayer = AllSprayers[i];
            if (sprayer != null)
            {
                sprayer.StopSpray();
            }
        }

        if (CurrentlyEquipped != null)
        {
            CurrentlyEquipped.UnequipAndReturnToStand();
            CurrentlyEquipped = null;
        }

        triggerConsumedByEquip = false;
        prevRightTrigger = false;
    }

    public static void ResetStaticRuntimeState()
    {
        AllSprayers.RemoveAll(s => s == null);
        CurrentlyEquipped = null;
        prevRightTrigger = false;
        prevRightB = false;
        prevAnyGrip = false;
        prevLeftX = false;
        prevLeftY = false;
        triggerConsumedByEquip = false;
        nextSprayHapticTime = 0f;
        nextInteractAllowedTime = 0f;
    }

    public static void HandleVrTubeControls()
    {
        UnityEngine.XR.InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        UnityEngine.XR.InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool rightTrigger = rightHand.isValid &&
            ((rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool tBtn) && tBtn) ||
             (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float tAxis) && tAxis > 0.25f));
        bool rightB = rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool bVal) && bVal;
        bool anyGrip = (rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool rg) && rg)
            || (leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool lg) && lg);
        bool leftX = leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xVal) && xVal;
        bool leftY = leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool yVal) && yVal;

        Keyboard kb = Keyboard.current;
        Mouse mouse = Mouse.current;

        bool tKeyPressed = kb != null && kb.tKey.wasPressedThisFrame;
        bool equipPressed = (rightB && !prevRightB)
            || (anyGrip && !prevAnyGrip)
            || (leftX && !prevLeftX)
            || (kb != null && kb.eKey.wasPressedThisFrame);
        bool triggerJustPressed = rightTrigger && !prevRightTrigger;

        // Y tuşu artık her aşamada anında yeniden başlatma için ayrıldı; tüp sıfırlama masaüstünde T ile kalır
        if (tKeyPressed)
        {
            ResetAllTubesToStand();
            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.RefreshMissionHud("Yangın tüpleri başlangıç yerine sıfırlandı.");
            }
        }

        if (!rightTrigger)
        {
            triggerConsumedByEquip = false;
        }

        FoamSprayer lookedAtTube = FindLookedAtUnequippedTube();
        bool canEquipWithTrigger = (CurrentlyEquipped == null) && triggerJustPressed;
        bool canInteractNow = Time.time >= nextInteractAllowedTime;

        if (canInteractNow && lookedAtTube != null && (equipPressed || canEquipWithTrigger))
        {
            lookedAtTube.EquipToPlayerHand();
            if (triggerJustPressed)
            {
                triggerConsumedByEquip = true;
            }
        }
        else if (canInteractNow && equipPressed && CurrentlyEquipped != null && lookedAtTube == null)
        {
            bool lookingAtMissionBox = MissionTrigger.ActiveInstance != null && MissionTrigger.ActiveInstance.IsLookingAtUndeliveredBox();
            if (!lookingAtMissionBox)
            {
                CurrentlyEquipped.DropInFrontOfPlayer();
            }
        }

        bool sprayHeld = (rightTrigger && !triggerConsumedByEquip)
            || (kb != null && kb.fKey.isPressed)
            || (mouse != null && mouse.leftButton.isPressed);

        if (CurrentlyEquipped != null)
        {
            if (sprayHeld)
            {
                CurrentlyEquipped.StartSpray();
                if (Time.time >= nextSprayHapticTime)
                {
                    nextSprayHapticTime = Time.time + 0.12f;
                    ISGGameManager.SendHaptic(XRNode.RightHand, 0.08f, 0.11f);
                }
            }
            else
            {
                CurrentlyEquipped.StopSpray();
            }
        }

        prevRightTrigger = rightTrigger;
        prevRightB = rightB;
        prevAnyGrip = anyGrip;
        prevLeftX = leftX;
        prevLeftY = leftY;
    }

    public static string GetLookedAtTubeHint()
    {
        FoamSprayer looked = FindLookedAtUnequippedTube();
        if (looked == null) return null;

        if (looked.tubeTag == "SariTup")
            return "Sarı Tüp (Sıvı ve yağ - Örter, soğutur) — Almak için B, Grip veya X";
        if (looked.tubeTag == "SiyahTup")
            return "Siyah Tüp (Elektrik - İletken değil, O2 iter) — Almak için B, Grip veya X";
        return "Kırmızı Tüp (Katı madde - Oksijeni keser) — Almak için B, Grip veya X";
    }

    private static FoamSprayer FindLookedAtUnequippedTube()
    {
        Camera cam = Camera.main;
        if (cam == null) return null;

        Vector3 camPos = cam.transform.position;
        Vector3 camForward = cam.transform.forward;

        FoamSprayer bestFromCast = null;
        float bestCastDist = float.MaxValue;

        int hitCount = Physics.SphereCastNonAlloc(camPos, 0.22f, camForward, TubeCastBuffer, 3.8f, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < hitCount; i++)
        {
            Collider col = TubeCastBuffer[i].collider;
            if (col == null) continue;

            FoamSprayer sprayer = ResolveSprayerFromCollider(col);
            if (sprayer != null && sprayer != CurrentlyEquipped && sprayer.gameObject.activeInHierarchy)
            {
                if (TubeCastBuffer[i].distance < bestCastDist)
                {
                    bestCastDist = TubeCastBuffer[i].distance;
                    bestFromCast = sprayer;
                }
            }
        }

        if (bestFromCast != null)
            return bestFromCast;

        FoamSprayer bestByAngle = null;
        float bestAngle = 24f;
        for (int i = 0; i < AllSprayers.Count; i++)
        {
            FoamSprayer sprayer = AllSprayers[i];
            if (sprayer == null || sprayer == CurrentlyEquipped || !sprayer.gameObject.activeInHierarchy)
                continue;

            Vector3 center = sprayer.GetTubeVisualCenter();
            Vector3 toTube = center - camPos;
            float dist = toTube.magnitude;
            if (dist > 3.6f || dist < 0.1f)
                continue;

            float angle = Vector3.Angle(camForward, toTube);
            if (angle <= bestAngle)
            {
                bestAngle = angle;
                bestByAngle = sprayer;
            }
        }

        return bestByAngle;
    }

    private static FoamSprayer ResolveSprayerFromCollider(Collider col)
    {
        FoamSprayer s = col.GetComponentInParent<FoamSprayer>();
        if (s != null) return s;

        s = col.GetComponentInChildren<FoamSprayer>(true);
        if (s != null) return s;

        if (col.transform.parent != null)
        {
            s = col.transform.parent.GetComponentInChildren<FoamSprayer>(true);
        }
        return s;
    }

    private Vector3 GetTubeVisualCenter()
    {
        if (solidColliders != null && solidColliders.Length > 0 && solidColliders[0] != null)
        {
            return solidColliders[0].bounds.center;
        }
        if (tubeRoot != null)
        {
            return (tubeRoot.position + transform.position) * 0.5f;
        }
        return transform.position;
    }

    private string GetTurkishTubeName()
    {
        if (tubeTag == "SariTup") return "Sarı Tüp";
        if (tubeTag == "SiyahTup") return "Siyah Tüp";
        return "Kırmızı Tüp";
    }

    private void LateUpdate()
    {
        if (isEquipped && CurrentlyEquipped == this)
        {
            UpdateEquippedTransform();
        }
    }

    private void UpdateEquippedTransform()
    {
        Camera cam = Camera.main;
        if (cam == null || tubeRoot == null) return;

        if (tubeRoot.parent != cam.transform)
        {
            tubeRoot.SetParent(cam.transform, false);
        }

        tubeRoot.localPosition = new Vector3(0.28f, -0.76f, 0.62f);
        tubeRoot.localRotation = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(176f, -4f, 0f);
        tubeRoot.localScale = initialLocalScale;
    }

    public void StartSpray()
    {
        if (sprayCollider != null && !sprayCollider.enabled) sprayCollider.enabled = true;
        if (foam != null && !foam.isPlaying) foam.Play();
        if (sprayAudioSource != null && !sprayAudioSource.isPlaying)
        {
            sprayAudioSource.mute = false;
            sprayAudioSource.Play();
        }
    }

    public void StopSpray()
    {
        if (sprayCollider != null && sprayCollider.enabled) sprayCollider.enabled = false;
        if (foam != null && foam.isPlaying) foam.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (sprayAudioSource != null && sprayAudioSource.isPlaying) sprayAudioSource.Stop();
    }
}
