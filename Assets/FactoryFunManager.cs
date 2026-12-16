using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using TMPro;

/// <summary>
/// Ana İSG görev akışından tamamen bağımsız eğlence sistemlerini yönetir:
/// 1) Dev Kırmızı Disko Butonu + Işık/Konfeti/Müzik + Çevrede İşçi Dansı
/// 2) Çalışanlara Beşlik Çak (High-Five) geri bildirim efektleri
/// 3) Prosedürel Basketbol Potası, Canlı Skor Tabelası ve 3 Fırlatılabilir Basket Topu
/// </summary>
public class FactoryFunManager : MonoBehaviour
{
    public static FactoryFunManager Instance { get; private set; }
    public static bool IsDiscoActive => Instance != null && Instance.isDiscoActive;
    public static int BasketsMadeCount => Instance != null ? Instance.basketsMadeCount : 0;
    public static int BasketballScore => Instance != null ? Instance.currentScore : 0;
    public static int BestBasketballScore => Instance != null
        ? Instance.highScore
        : PlayerPrefs.GetInt(PrefKeyBestBasketScore, 0);
    public static int BestBasketsMadeCount => Instance != null
        ? Instance.bestBasketsMadeCount
        : PlayerPrefs.GetInt(PrefKeyBestBasketCount, 0);
    public static bool HasNewBasketRecordThisRun => Instance != null && Instance.newBasketRecordThisRun;

    private const string PrefKeyBestBasketScore = "KK_BestBasketScore";
    private const string PrefKeyBestBasketCount = "KK_BestBasketCount";
    private const float DiscoDurationSeconds = 18f;
    private static readonly Vector3 DiscoButtonWorldPos = new Vector3(11.8f, 0.01f, 64.8f);
    private static readonly Vector3 BasketballCourtRootPos = new Vector3(28.8f, 0.01f, 82.65f);

    private bool isInitialized = false;
    private bool isDiscoActive = false;
    private float discoTimer = 0f;
    private Vector3 discoCenter = new Vector3(14.5f, 0.01f, 65.5f);
    private float nextButtonPressTime = 0f;
    private bool handWasAwayFromButton = true;

    // Disko objeleri
    private Transform buttonDomeTransform;
    private Vector3 buttonDomeRestLocalPos;
    private float buttonPressAnim = 0f;
    private Renderer buttonDomeRenderer;
    private Material buttonDomeMaterial;

    private GameObject discoEffectsRoot;
    private Transform discoBallTransform;
    private Light[] discoLights;
    private readonly float[] discoBaseHues = new float[] { 0.86f, 0.52f, 0.14f, 0.33f };
    private ParticleSystem confettiSystem;
    private ParticleSystem highFiveBurstSystem;
    private ParticleSystem hoopBurstSystem;
    private ParticleSystem ballPopBurstSystem;

    // Basketbol sahası ve skor
    private Transform hoopRimCenter;
    private TextMeshPro scoreboardText;
    private TextMeshPro rackSignText;
    private Renderer netGlowRenderer;
    private Material netMaterial;
    private float netCelebrateTimer = 0f;
    private int currentScore = 0;
    private int highScore = 0;
    private int basketsMadeCount = 0;
    private int bestBasketsMadeCount = 0;
    private bool newBasketRecordThisRun = false;
    private int comboCount = 0;
    private float lastBasketTime = -30f;
    private string lastShotBanner = "ATIS BEKLENIYOR";

    // Sesler
    private AudioSource sfxAudioSource;
    private AudioSource discoAudioSource;
    private AudioClip highFiveClip;
    private AudioClip buttonClunkClip;
    private AudioClip discoLoopClip;
    private AudioClip swishScoreClip;
    private AudioClip bounceClip;
    private AudioClip ballPopExplosionClip;

    private readonly List<Material> createdMaterials = new List<Material>();
    private readonly List<Texture2D> createdTextures = new List<Texture2D>();
    private readonly List<PhysicMaterial> createdPhysMaterials = new List<PhysicMaterial>();
    private Vector3[] basketballRackSpots;
    private float[] rackSlotRespawnTimers;
    private Material basketballMaterial;
    private PhysicMaterial basketballPhysMaterial;
    private readonly List<FactoryBasketball> activeThrownBalls = new List<FactoryBasketball>();

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else if (Instance != this)
        {
            Destroy(gameObject);
            return;
        }
    }

    private void Start()
    {
        EnsureInitialized();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;

        for (int i = 0; i < createdMaterials.Count; i++)
        {
            if (createdMaterials[i] != null) Destroy(createdMaterials[i]);
        }
        for (int i = 0; i < createdTextures.Count; i++)
        {
            if (createdTextures[i] != null) Destroy(createdTextures[i]);
        }
        for (int i = 0; i < createdPhysMaterials.Count; i++)
        {
            if (createdPhysMaterials[i] != null) Destroy(createdPhysMaterials[i]);
        }
    }

    public void EnsureInitialized()
    {
        if (isInitialized) return;
        isInitialized = true;

        LoadSavedBasketRecords();
        SetupAudioSourcesAndClips();
        BuildBurstParticleSystems();
        BuildDiscoButtonAndEffects();
        BuildBasketballCourt();
    }

    private void LoadSavedBasketRecords()
    {
        highScore = Mathf.Max(0, PlayerPrefs.GetInt(PrefKeyBestBasketScore, 0));
        bestBasketsMadeCount = Mathf.Max(0, PlayerPrefs.GetInt(PrefKeyBestBasketCount, 0));
        newBasketRecordThisRun = false;
    }

    // ──────────────────────────────────────────────────────────────
    // VR El Konumu / Kavrama Yardımcıları
    // ──────────────────────────────────────────────────────────────

    private static Transform GetXrTrackingOrigin()
    {
        Camera cam = Camera.main;
        if (cam == null) return null;
        return cam.transform.parent != null ? cam.transform.parent : cam.transform;
    }

    public static void TryGetVrHandPositions(out Vector3 leftPos, out bool hasLeft, out Vector3 rightPos, out bool hasRight)
    {
        GetHandGrabState(XRNode.LeftHand, out leftPos, out _, out _, out hasLeft, out _);
        GetHandGrabState(XRNode.RightHand, out rightPos, out _, out _, out hasRight, out _);
    }

    public static void GetHandGrabState(
        XRNode node,
        out Vector3 worldPos,
        out Quaternion worldRot,
        out Vector3 worldVel,
        out bool isTracked,
        out bool isGrabbing)
    {
        worldPos = Vector3.zero;
        worldRot = Quaternion.identity;
        worldVel = Vector3.zero;
        isTracked = false;
        isGrabbing = false;

        UnityEngine.XR.InputDevice dev = InputDevices.GetDeviceAtXRNode(node);
        if (!dev.isValid) return;

        Transform origin = GetXrTrackingOrigin();
        if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 localPos))
        {
            worldPos = origin != null ? origin.TransformPoint(localPos) : localPos;
            isTracked = true;
        }

        if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out Quaternion localRot))
        {
            worldRot = origin != null ? (origin.rotation * localRot) : localRot;
        }

        if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceVelocity, out Vector3 localVel))
        {
            worldVel = origin != null ? origin.TransformDirection(localVel) : localVel;
        }

        bool grip = dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool gVal) && gVal;
        bool triggerBtn = dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool tVal) && tVal;
        bool triggerAxis = dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float tAx) && tAx > 0.35f;
        isGrabbing = grip || triggerBtn || triggerAxis;
    }

    public static void TriggerHighFiveFeedback(Vector3 worldPos, XRNode handNode)
    {
        if (Instance == null) return;
        Instance.EnsureInitialized();

        if (Instance.sfxAudioSource != null && Instance.highFiveClip != null)
        {
            Instance.sfxAudioSource.PlayOneShot(Instance.highFiveClip, 0.85f);
        }

        if (Instance.highFiveBurstSystem != null)
        {
            Instance.highFiveBurstSystem.transform.position = worldPos;
            Instance.highFiveBurstSystem.Play();
        }

        ISGGameManager.SendHaptic(handNode, 0.72f, 0.12f);
    }

    public static void PlayBasketballBounce(Vector3 worldPos, float impactSpeed)
    {
        if (Instance == null || Instance.bounceClip == null) return;
        float vol = Mathf.Clamp(impactSpeed / 9.5f, 0.16f, 0.85f);
        if (Instance.sfxAudioSource != null)
        {
            Instance.sfxAudioSource.PlayOneShot(Instance.bounceClip, vol);
        }
    }

    public static void TriggerBasketballFireExplosion(Vector3 worldPos)
    {
        if (Instance == null) return;
        Instance.EnsureInitialized();

        if (Instance.sfxAudioSource != null && Instance.ballPopExplosionClip != null)
        {
            Instance.sfxAudioSource.PlayOneShot(Instance.ballPopExplosionClip, 1.0f);
        }

        if (Instance.ballPopBurstSystem != null)
        {
            Instance.ballPopBurstSystem.transform.position = worldPos;
            Instance.ballPopBurstSystem.Play();
        }

        if (Camera.main != null && Vector3.Distance(Camera.main.transform.position, worldPos) <= 10f)
        {
            ISGGameManager.SendHapticBoth(0.55f, 0.16f);
        }
    }

    public static void NotifyBasketScored(FactoryBasketball ball)
    {
        if (Instance == null) return;
        Instance.OnBasketScored(ball);
    }

    public static void NotifyRackSlotVacated(int slotIndex)
    {
        if (Instance == null || Instance.rackSlotRespawnTimers == null) return;
        if (slotIndex < 0 || slotIndex >= Instance.rackSlotRespawnTimers.Length) return;
        if (Instance.rackSlotRespawnTimers[slotIndex] < 0f)
        {
            Instance.rackSlotRespawnTimers[slotIndex] = 0.75f;
        }
    }

    public static void RegisterThrownBall(FactoryBasketball ball)
    {
        if (Instance == null || ball == null) return;
        List<FactoryBasketball> list = Instance.activeThrownBalls;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (list[i] == null) list.RemoveAt(i);
        }
        if (!list.Contains(ball))
        {
            list.Add(ball);
        }
        while (list.Count > 15)
        {
            FactoryBasketball oldest = list[0];
            if (oldest != null && oldest.IsHeld)
            {
                if (list.Count > 1)
                {
                    FactoryBasketball alt = list[1];
                    list.RemoveAt(1);
                    if (alt != null) Destroy(alt.gameObject);
                    continue;
                }
                break;
            }
            list.RemoveAt(0);
            if (oldest != null) Destroy(oldest.gameObject);
        }
    }

    // ──────────────────────────────────────────────────────────────
    // Update Döngüsü
    // ──────────────────────────────────────────────────────────────

    private void Update()
    {
        if (!isInitialized) EnsureInitialized();

        bool evacuating = ISGGameManager.Instance != null && ISGGameManager.Instance.IsEvacuationActive;

        if (rackSignText != null)
        {
            if (rackSignText.gameObject.activeSelf == evacuating)
                rackSignText.gameObject.SetActive(!evacuating);

            if (!evacuating && Camera.main != null)
            {
                Vector3 toCam = rackSignText.transform.position - Camera.main.transform.position;
                toCam.y = 0f;
                if (toCam.sqrMagnitude > 0.001f)
                    rackSignText.transform.rotation = Quaternion.LookRotation(toCam.normalized, Vector3.up);
            }
        }

        UpdateDiscoButton(evacuating);
        UpdateDiscoMode(evacuating);
        UpdateNetCelebration();
        UpdateBasketballRackRespawns();
    }

    private void UpdateDiscoButton(bool evacuating)
    {
        if (buttonDomeTransform != null)
        {
            buttonPressAnim = Mathf.MoveTowards(buttonPressAnim, 0f, Time.deltaTime * 2.5f);
            buttonDomeTransform.localPosition = buttonDomeRestLocalPos - new Vector3(0f, buttonPressAnim * 0.08f, 0f);
        }

        if (buttonDomeMaterial != null && buttonDomeMaterial.HasProperty("_EmissionColor"))
        {
            float pulse = isDiscoActive
                ? (1.6f + Mathf.Sin(Time.time * 9f) * 0.8f)
                : (0.85f + Mathf.Sin(Time.time * 3.5f) * 0.35f);
            Color baseGlow = isDiscoActive ? new Color(1.0f, 0.25f, 0.85f) : new Color(1.0f, 0.12f, 0.08f);
            buttonDomeMaterial.SetColor("_EmissionColor", baseGlow * pulse);
        }

        if (evacuating)
        {
            if (isDiscoActive) StopDiscoMode();
            return;
        }

        bool triggered = false;
        Vector3 domeCenter = buttonDomeTransform != null
            ? buttonDomeTransform.position
            : (DiscoButtonWorldPos + Vector3.up * 1.06f);

        // 1) Fiziksel VR el dokunuşu
        TryGetVrHandPositions(out Vector3 lPos, out bool hasL, out Vector3 rPos, out bool hasR);
        bool handNearDome =
            (hasR && Vector3.Distance(rPos, domeCenter) <= 0.42f) ||
            (hasL && Vector3.Distance(lPos, domeCenter) <= 0.42f);

        if (!handNearDome)
        {
            handWasAwayFromButton = true;
        }
        else if (handWasAwayFromButton && Time.time >= nextButtonPressTime)
        {
            handWasAwayFromButton = false;
            triggered = true;
        }

        // 2) Bakış + VR B / Grip / X (el boşken)
        if (!triggered && Time.time >= nextButtonPressTime &&
            FoamSprayer.CurrentlyEquipped == null &&
            !MissionTrigger.IsHoldingMissionBox &&
            FactoryBasketball.CurrentlyHeld == null &&
            IsLookingAtWorldPoint(domeCenter, 2.8f, 20f))
        {
            if (WasAnyInteractButtonJustPressed())
            {
                triggered = true;
            }
        }

        // 3) Masaüstü test tuşu (P)
        if (!triggered && Time.time >= nextButtonPressTime &&
            Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame)
        {
            triggered = true;
        }

        if (triggered)
        {
            nextButtonPressTime = Time.time + 0.65f;
            buttonPressAnim = 1f;

            if (sfxAudioSource != null && buttonClunkClip != null)
                sfxAudioSource.PlayOneShot(buttonClunkClip, 0.9f);
            ISGGameManager.SendHapticBoth(0.65f, 0.16f);

            if (isDiscoActive)
                StopDiscoMode();
            else
                StartDiscoMode();
        }
    }

    private bool prevInteractDown = false;

    private bool WasAnyInteractButtonJustPressed()
    {
        UnityEngine.XR.InputDevice rh = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        UnityEngine.XR.InputDevice lh = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool rB = rh.isValid && rh.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool bVal) && bVal;
        bool rGrip = rh.isValid && rh.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool rgVal) && rgVal;
        bool lX = lh.isValid && lh.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xVal) && xVal;
        bool lGrip = lh.isValid && lh.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool lgVal) && lgVal;

        bool down = rB || rGrip || lX || lGrip;
        bool justPressed = down && !prevInteractDown;
        prevInteractDown = down;
        return justPressed;
    }

    private static bool IsLookingAtWorldPoint(Vector3 point, float maxDist, float maxAngleDeg)
    {
        Camera cam = Camera.main;
        if (cam == null) return false;
        Vector3 diff = point - cam.transform.position;
        float dist = diff.magnitude;
        if (dist > maxDist || dist < 0.05f) return false;
        return Vector3.Angle(cam.transform.forward, diff.normalized) <= maxAngleDeg;
    }

    public void StartDiscoMode()
    {
        if (ISGGameManager.Instance != null && ISGGameManager.Instance.IsEvacuationActive) return;

        isDiscoActive = true;
        discoTimer = DiscoDurationSeconds;

        Vector3 center = new Vector3(14.5f, 0.01f, 65.5f);
        if (Camera.main != null)
        {
            Vector3 p = Camera.main.transform.position;
            if (p.x >= 4.0f && p.x <= 36.0f && p.z >= 53.0f && p.z <= 80.0f)
            {
                center = new Vector3(
                    Mathf.Clamp(p.x, 8.2f, 29.0f),
                    0.01f,
                    Mathf.Clamp(p.z, 57.5f, 69.5f));
            }
            else
            {
                center = new Vector3(p.x, 0.01f, p.z);
            }
        }
        discoCenter = center;

        if (discoEffectsRoot != null)
        {
            discoEffectsRoot.transform.position = discoCenter;
            discoEffectsRoot.SetActive(true);
        }

        if (confettiSystem != null)
        {
            confettiSystem.Clear();
            confettiSystem.Play();
        }

        if (discoAudioSource != null && discoLoopClip != null)
        {
            discoAudioSource.clip = discoLoopClip;
            discoAudioSource.loop = true;
            discoAudioSource.volume = 0.44f;
            discoAudioSource.Play();
        }

        // Tüm çalışanları çevrede daire şeklinde dansa çağır
        if (ISGGameManager.Instance != null)
        {
            IReadOnlyList<FactoryWorkerNpc> workers = ISGGameManager.Instance.GetAmbientWorkers();
            int count = workers != null ? workers.Count : 0;
            if (count > 0)
            {
                float radius = 3.4f;
                for (int i = 0; i < count; i++)
                {
                    FactoryWorkerNpc worker = workers[i];
                    if (worker == null) continue;

                    float angle = (i / (float)count) * Mathf.PI * 2f;
                    Vector3 slot = discoCenter + new Vector3(Mathf.Cos(angle) * radius, 0.01f, Mathf.Sin(angle) * radius);
                    worker.StartDiscoDance(slot, discoCenter);
                }
            }
        }
    }

    public void StopDiscoMode()
    {
        if (!isDiscoActive) return;

        isDiscoActive = false;
        discoTimer = 0f;

        if (discoEffectsRoot != null) discoEffectsRoot.SetActive(false);
        if (confettiSystem != null) confettiSystem.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (discoAudioSource != null) discoAudioSource.Stop();

        if (ISGGameManager.Instance != null)
        {
            IReadOnlyList<FactoryWorkerNpc> workers = ISGGameManager.Instance.GetAmbientWorkers();
            if (workers != null)
            {
                for (int i = 0; i < workers.Count; i++)
                {
                    if (workers[i] != null)
                        workers[i].StopDiscoDance();
                }
            }
        }
    }

    private void UpdateDiscoMode(bool evacuating)
    {
        if (!isDiscoActive) return;

        if (evacuating)
        {
            StopDiscoMode();
            return;
        }

        discoTimer -= Time.deltaTime;
        if (discoTimer <= 0f)
        {
            StopDiscoMode();
            return;
        }

        if (discoBallTransform != null)
        {
            discoBallTransform.Rotate(0f, Time.deltaTime * 68f, 0f, Space.Self);
        }

        if (discoLights != null)
        {
            for (int i = 0; i < discoLights.Length; i++)
            {
                Light lt = discoLights[i];
                if (lt == null) continue;

                float angle = Time.time * 1.45f + i * (Mathf.PI * 0.5f);
                lt.transform.localPosition = new Vector3(Mathf.Cos(angle) * 3.8f, 3.45f, Mathf.Sin(angle) * 3.8f);
                float hue = Mathf.Repeat(discoBaseHues[i] + Time.time * 0.28f, 1f);
                lt.color = Color.HSVToRGB(hue, 0.92f, 1f);
            }
        }
    }

    private void OnBasketScored(FactoryBasketball ball)
    {
        if (ball == null) return;

        bool isThreePointer = false;
        if (hoopRimCenter != null)
        {
            float dist = Vector2.Distance(
                new Vector2(ball.ReleaseOrigin.x, ball.ReleaseOrigin.z),
                new Vector2(hoopRimCenter.position.x, hoopRimCenter.position.z));
            isThreePointer = dist >= 4.5f;
        }

        int points = isThreePointer ? 3 : 2;
        if (Time.time - lastBasketTime <= 12f)
            comboCount++;
        else
            comboCount = 1;

        lastBasketTime = Time.time;
        basketsMadeCount++;
        currentScore += points;

        bool beatScore = currentScore > highScore;
        bool beatCount = basketsMadeCount > bestBasketsMadeCount;
        bool recordChanged = false;

        if (beatScore)
        {
            highScore = currentScore;
            PlayerPrefs.SetInt(PrefKeyBestBasketScore, highScore);
            newBasketRecordThisRun = true;
            recordChanged = true;
        }

        if (beatCount)
        {
            bestBasketsMadeCount = basketsMadeCount;
            PlayerPrefs.SetInt(PrefKeyBestBasketCount, bestBasketsMadeCount);
            newBasketRecordThisRun = true;
            recordChanged = true;
        }

        if (recordChanged)
        {
            PlayerPrefs.Save();
        }

        lastShotBanner = isThreePointer ? "UCLUK +3!" : "BASKET +2!";
        if (comboCount >= 2)
        {
            lastShotBanner += $" (SERI x{comboCount})";
        }
        if (recordChanged)
        {
            lastShotBanner += " • YENI REKOR!";
        }

        RefreshScoreboardText();

        if (sfxAudioSource != null && swishScoreClip != null)
            sfxAudioSource.PlayOneShot(swishScoreClip, 0.92f);

        if (hoopBurstSystem != null && hoopRimCenter != null)
        {
            hoopBurstSystem.transform.position = hoopRimCenter.position;
            hoopBurstSystem.Play();
        }

        netCelebrateTimer = 0.8f;
        ISGGameManager.SendHapticBoth(0.55f, 0.14f);
    }

    private void UpdateNetCelebration()
    {
        if (netMaterial == null) return;

        if (netCelebrateTimer > 0f)
        {
            netCelebrateTimer -= Time.deltaTime;
            float glow = Mathf.Clamp01(netCelebrateTimer / 0.8f);
            if (netMaterial.HasProperty("_EmissionColor"))
                netMaterial.SetColor("_EmissionColor", new Color(0.25f, 1.0f, 0.55f) * (glow * 2.0f));
        }
        else if (netMaterial.HasProperty("_EmissionColor"))
        {
            netMaterial.SetColor("_EmissionColor", Color.black);
        }
    }

    private void RefreshScoreboardText()
    {
        if (scoreboardText == null) return;
        scoreboardText.text =
            $"<color=#FFD54F><b>SKOR: {currentScore}</b></color>   <color=#4FC3F7>REKOR: {highScore}</color>\n" +
            $"<size=66%><color=#4CFF88>{lastShotBanner}</color></size>";
    }

    // ──────────────────────────────────────────────────────────────
    // Prosedürel Kurulum: Disko Butonu & Işıklar
    // ──────────────────────────────────────────────────────────────

    private void BuildDiscoButtonAndEffects()
    {
        GameObject pedestal = new GameObject("Fabrika_Disko_Butonu");
        pedestal.transform.SetParent(transform, false);
        pedestal.transform.position = DiscoButtonWorldPos;

        Material darkMat = CreateColorMaterial(new Color(0.14f, 0.16f, 0.19f), 0.25f, 0.3f, Color.black);
        Material yellowMat = CreateColorMaterial(new Color(0.98f, 0.78f, 0.08f), 0.35f, 0.1f, new Color(0.35f, 0.25f, 0f));
        Material metalMat = CreateColorMaterial(new Color(0.52f, 0.55f, 0.60f), 0.55f, 0.65f, Color.black);
        buttonDomeMaterial = CreateColorMaterial(new Color(0.95f, 0.08f, 0.08f), 0.7f, 0.1f, new Color(0.95f, 0.12f, 0.08f));

        // Taban kaide + sarı ikaz bordürleri
        CreateBox("Kaide_Taban", pedestal.transform, new Vector3(0f, 0.08f, 0f), new Vector3(0.84f, 0.16f, 0.84f), darkMat, true);
        CreateBox("Ikaz_Cerceve", pedestal.transform, new Vector3(0f, 0.165f, 0f), new Vector3(0.88f, 0.03f, 0.88f), yellowMat, false);

        // Gövde sütunu & üst tabla
        CreateBox("Buton_Sutunu", pedestal.transform, new Vector3(0f, 0.58f, 0f), new Vector3(0.50f, 0.86f, 0.50f), metalMat, true);
        CreateBox("Buton_Cerceve", pedestal.transform, new Vector3(0f, 1.00f, 0f), new Vector3(0.64f, 0.10f, 0.64f), darkMat, true);

        // DEV KIRMIZI KUBBE BUTON (oyuncu doğrudan dokunabilsin diye collider yerine trigger / mesafe kontrolü)
        GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        dome.name = "Dev_Kirmizi_Buton";
        dome.transform.SetParent(pedestal.transform, false);
        buttonDomeRestLocalPos = new Vector3(0f, 1.05f, 0f);
        dome.transform.localPosition = buttonDomeRestLocalPos;
        dome.transform.localScale = new Vector3(0.50f, 0.24f, 0.50f);
        Collider domeCol = dome.GetComponent<Collider>();
        if (domeCol != null) domeCol.isTrigger = true;
        buttonDomeRenderer = dome.GetComponent<Renderer>();
        if (buttonDomeRenderer != null) buttonDomeRenderer.sharedMaterial = buttonDomeMaterial;
        buttonDomeTransform = dome.transform;

        // Disko efekt kökü (başta gizli)
        discoEffectsRoot = new GameObject("Disko_Efekt_Sistemi");
        discoEffectsRoot.transform.SetParent(transform, false);
        discoEffectsRoot.transform.position = discoCenter;

        // Dönen Aynalı Disko Topu
        GameObject ballGO = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ballGO.name = "Disko_Topu";
        Destroy(ballGO.GetComponent<Collider>());
        ballGO.transform.SetParent(discoEffectsRoot.transform, false);
        ballGO.transform.localPosition = new Vector3(0f, 4.25f, 0f);
        ballGO.transform.localScale = Vector3.one * 0.95f;
        ballGO.GetComponent<Renderer>().sharedMaterial = CreateDiscoBallMaterial();
        discoBallTransform = ballGO.transform;

        // Disko topunun üstüne 12 adet parlayan minik ayna noktacığı
        Color[] studColors = new Color[]
        {
            new Color(1f, 0.2f, 0.9f),
            new Color(0.15f, 0.95f, 1f),
            new Color(1f, 0.9f, 0.2f),
            new Color(0.3f, 1f, 0.45f)
        };
        for (int s = 0; s < 12; s++)
        {
            float phi = (s / 12f) * Mathf.PI * 2f;
            float lat = ((s % 3) - 1) * 0.42f;
            float r = 0.51f;
            Vector3 studPos = new Vector3(
                Mathf.Cos(lat) * Mathf.Cos(phi) * r,
                Mathf.Sin(lat) * r,
                Mathf.Cos(lat) * Mathf.Sin(phi) * r);
            GameObject stud = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stud.name = "Ayna_Parilti_" + s;
            Destroy(stud.GetComponent<Collider>());
            stud.transform.SetParent(discoBallTransform, false);
            stud.transform.localPosition = studPos;
            stud.transform.localScale = Vector3.one * 0.14f;
            stud.transform.LookAt(discoBallTransform.position);
            Color sc = studColors[s % studColors.Length];
            stud.GetComponent<Renderer>().sharedMaterial = CreateColorMaterial(sc, 0.8f, 0.8f, sc * 2.5f);
        }

        // 4 adet dönen neon nokta ışık (gölgesiz, Quest 3 dostu)
        discoLights = new Light[4];
        for (int i = 0; i < 4; i++)
        {
            GameObject lightGO = new GameObject("Disko_Isik_" + i);
            lightGO.transform.SetParent(discoEffectsRoot.transform, false);
            Light lt = lightGO.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.range = 14f;
            lt.intensity = 5.5f;
            lt.shadows = LightShadows.None;
            lt.color = Color.HSVToRGB(discoBaseHues[i], 0.9f, 1f);
            discoLights[i] = lt;
        }

        // Konfeti yağmuru ParticleSystem
        confettiSystem = CreateConfettiRainSystem(discoEffectsRoot.transform, new Vector3(0f, 4.1f, 0f));

        discoEffectsRoot.SetActive(false);
    }

    private void BuildBurstParticleSystems()
    {
        highFiveBurstSystem = CreateBurstSystem("Beslik_Efekti", 28, new Color(1f, 0.88f, 0.25f), new Color(0.25f, 0.95f, 1f));
        hoopBurstSystem = CreateBurstSystem("Basket_Konfeti_Efekti", 48, new Color(1f, 0.35f, 0.15f), new Color(0.25f, 1f, 0.55f));
        ballPopBurstSystem = CreateBurstSystem("Top_Ates_Patlama_Efekti", 48, new Color(1f, 0.45f, 0.05f), new Color(1f, 0.12f, 0.04f));
    }

    private ParticleSystem CreateBurstSystem(string name, int burstCount, Color colA, Color colB)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.8f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.11f);
        main.gravityModifier = 0.75f;
        main.maxParticles = burstCount * 2;
        main.startColor = new ParticleSystem.MinMaxGradient(colA, colB);

        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new ParticleSystem.Burst[] { new ParticleSystem.Burst(0f, (short)burstCount) });

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.18f;

        var rend = ps.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = CreateParticleMaterial(Color.white);
        return ps;
    }

    private ParticleSystem CreateConfettiRainSystem(Transform parent, Vector3 localPos)
    {
        GameObject go = new GameObject("Disko_Konfeti_Yagmuru");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;

        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
        main.gravityModifier = 0.25f;
        main.maxParticles = 240;

        Gradient grad = new Gradient();
        grad.SetKeys(
            new GradientColorKey[]
            {
                new GradientColorKey(new Color(1f, 0.2f, 0.7f), 0f),
                new GradientColorKey(new Color(0.2f, 0.95f, 1f), 0.33f),
                new GradientColorKey(new Color(1f, 0.9f, 0.2f), 0.66f),
                new GradientColorKey(new Color(0.35f, 1f, 0.45f), 1f)
            },
            new GradientAlphaKey[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        main.startColor = new ParticleSystem.MinMaxGradient(grad);

        var emission = ps.emission;
        emission.rateOverTime = 42f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(6.5f, 0.3f, 6.5f);

        var rotOverLifetime = ps.rotationOverLifetime;
        rotOverLifetime.enabled = true;
        rotOverLifetime.z = new ParticleSystem.MinMaxCurve(-180f, 180f);

        var rend = ps.GetComponent<ParticleSystemRenderer>();
        rend.sharedMaterial = CreateParticleMaterial(Color.white);
        return ps;
    }

    // ──────────────────────────────────────────────────────────────
    // Prosedürel Kurulum: Basketbol Sahası & Pota & Toplar
    // ──────────────────────────────────────────────────────────────

    private void BuildBasketballCourt()
    {
        GameObject courtRoot = new GameObject("Atolye_Basketbol_Alani");
        courtRoot.transform.SetParent(transform, false);
        courtRoot.transform.position = BasketballCourtRootPos;

        PhysicMaterial courtBounce = new PhysicMaterial("Basket_Zemin_Sekme")
        {
            bounciness = 0.78f,
            dynamicFriction = 0.35f,
            staticFriction = 0.4f,
            bounceCombine = PhysicMaterialCombine.Maximum
        };
        createdPhysMaterials.Add(courtBounce);

        PhysicMaterial backboardMatPhys = new PhysicMaterial("Basket_Panya_Sekme")
        {
            bounciness = 0.72f,
            dynamicFriction = 0.25f,
            staticFriction = 0.25f,
            bounceCombine = PhysicMaterialCombine.Average
        };
        createdPhysMaterials.Add(backboardMatPhys);

        Material steelMat = CreateColorMaterial(new Color(0.24f, 0.27f, 0.31f), 0.45f, 0.65f, Color.black);
        Material boardMat = CreateColorMaterial(new Color(0.92f, 0.95f, 0.99f), 0.55f, 0.1f, new Color(0.08f, 0.10f, 0.14f));
        Material redTrimMat = CreateColorMaterial(new Color(0.90f, 0.14f, 0.12f), 0.45f, 0.2f, new Color(0.35f, 0.03f, 0.03f));
        Material rimMat = CreateColorMaterial(new Color(0.98f, 0.38f, 0.05f), 0.45f, 0.55f, new Color(0.35f, 0.12f, 0f));
        netMaterial = CreateColorMaterial(new Color(0.95f, 0.96f, 0.98f), 0.2f, 0f, Color.black);
        Material lineMat = CreateColorMaterial(new Color(0.95f, 0.95f, 0.95f), 0.2f, 0f, Color.black);
        Material panelDarkMat = CreateColorMaterial(new Color(0.08f, 0.09f, 0.12f), 0.35f, 0.2f, Color.black);

        // Ana direk & destek kolu (kuzey duvarında, -Z güneye bakan)
        CreateBox("Pota_Direk", courtRoot.transform, new Vector3(0f, 1.72f, -0.03f), new Vector3(0.18f, 3.45f, 0.18f), steelMat, true);
        CreateBox("Pota_Destek_Kolu", courtRoot.transform, new Vector3(0f, 3.12f, -0.40f), new Vector3(0.14f, 0.14f, 0.72f), steelMat, true);

        // Panya (28.8, 3.12, 81.90 -> local (0, 3.12, -0.75))
        GameObject backboard = CreateBox("Panya", courtRoot.transform, new Vector3(0f, 3.12f, -0.75f), new Vector3(1.80f, 1.15f, 0.06f), boardMat, true);
        Collider bbCol = backboard.GetComponent<Collider>();
        if (bbCol != null) bbCol.sharedMaterial = backboardMatPhys;

        // Panya kırmızı çerçevesi + atış karesi (collider yok)
        CreateBox("Panya_Ust_Serit", courtRoot.transform, new Vector3(0f, 3.675f, -0.79f), new Vector3(1.82f, 0.05f, 0.03f), redTrimMat, false);
        CreateBox("Panya_Alt_Serit", courtRoot.transform, new Vector3(0f, 2.565f, -0.79f), new Vector3(1.82f, 0.05f, 0.03f), redTrimMat, false);
        CreateBox("Panya_Sol_Serit", courtRoot.transform, new Vector3(-0.885f, 3.12f, -0.79f), new Vector3(0.05f, 1.15f, 0.03f), redTrimMat, false);
        CreateBox("Panya_Sag_Serit", courtRoot.transform, new Vector3(0.885f, 3.12f, -0.79f), new Vector3(0.05f, 1.15f, 0.03f), redTrimMat, false);

        CreateBox("Nisan_Ust", courtRoot.transform, new Vector3(0f, 3.18f, -0.79f), new Vector3(0.62f, 0.04f, 0.03f), redTrimMat, false);
        CreateBox("Nisan_Alt", courtRoot.transform, new Vector3(0f, 2.66f, -0.79f), new Vector3(0.62f, 0.04f, 0.03f), redTrimMat, false);
        CreateBox("Nisan_Sol", courtRoot.transform, new Vector3(-0.29f, 2.92f, -0.79f), new Vector3(0.04f, 0.56f, 0.03f), redTrimMat, false);
        CreateBox("Nisan_Sag", courtRoot.transform, new Vector3(0.29f, 2.92f, -0.79f), new Vector3(0.04f, 0.56f, 0.03f), redTrimMat, false);

        // Dijital LED Skor Tabelası (panyanın hemen üstünde)
        CreateBox("Skor_Tabela_Kasa", courtRoot.transform, new Vector3(0f, 4.24f, -0.70f), new Vector3(2.25f, 0.72f, 0.10f), panelDarkMat, false);
        GameObject sbTextGO = new GameObject("Skor_Tabela_Yazisi");
        sbTextGO.transform.SetParent(courtRoot.transform, false);
        sbTextGO.transform.localPosition = new Vector3(0f, 4.24f, -0.76f);
        sbTextGO.transform.localRotation = Quaternion.identity;
        scoreboardText = sbTextGO.AddComponent<TextMeshPro>();
        scoreboardText.alignment = TextAlignmentOptions.Center;
        scoreboardText.fontSize = 2.9f;
        scoreboardText.rectTransform.sizeDelta = new Vector2(2.2f, 0.7f);
        RefreshScoreboardText();

        // Çember merkezi (28.8, 2.62, 81.42 -> local (0, 2.62, -1.23))
        GameObject rimRoot = new GameObject("Cember_Grubu");
        rimRoot.transform.SetParent(courtRoot.transform, false);
        rimRoot.transform.localPosition = new Vector3(0f, 2.62f, -1.23f);
        hoopRimCenter = rimRoot.transform;

        // Çemberi panyaya bağlayan boyun parçası
        CreateBox("Cember_Baglanti", courtRoot.transform, new Vector3(0f, 2.62f, -0.86f), new Vector3(0.16f, 0.05f, 0.16f), rimMat, true);

        // 12 parçalı içi boş turuncu çember
        float rimRadius = 0.30f;
        int rimSegments = 12;
        for (int i = 0; i < rimSegments; i++)
        {
            float a = (i / (float)rimSegments) * Mathf.PI * 2f;
            Vector3 segPos = new Vector3(Mathf.Cos(a) * rimRadius, 0f, Mathf.Sin(a) * rimRadius);
            GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
            seg.name = "Cember_Parca_" + i;
            seg.transform.SetParent(rimRoot.transform, false);
            seg.transform.localPosition = segPos;
            seg.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);
            seg.transform.localScale = new Vector3(0.042f, 0.042f, 0.17f);
            seg.GetComponent<Renderer>().sharedMaterial = rimMat;
            Collider segCol = seg.GetComponent<Collider>();
            if (segCol != null) segCol.sharedMaterial = backboardMatPhys;
        }

        // File (10 beyaz ip + alt halka, collider yok)
        int netStrings = 10;
        for (int i = 0; i < netStrings; i++)
        {
            float a = (i / (float)netStrings) * Mathf.PI * 2f;
            Vector3 topPt = new Vector3(Mathf.Cos(a) * 0.28f, 0f, Mathf.Sin(a) * 0.28f);
            Vector3 botPt = new Vector3(Mathf.Cos(a) * 0.17f, -0.46f, Mathf.Sin(a) * 0.17f);
            Vector3 mid = (topPt + botPt) * 0.5f;
            GameObject cord = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cord.name = "File_Ipi_" + i;
            Destroy(cord.GetComponent<Collider>());
            cord.transform.SetParent(rimRoot.transform, false);
            cord.transform.localPosition = mid;
            cord.transform.localScale = new Vector3(0.02f, (topPt - botPt).magnitude, 0.02f);
            cord.transform.localRotation = Quaternion.FromToRotation(Vector3.up, (topPt - botPt).normalized);
            cord.GetComponent<Renderer>().sharedMaterial = netMaterial;
        }

        // Skor Algılama Trigger'ları (üst giriş + alt çıkış)
        GameObject topTrigGO = new GameObject("Pota_Ust_Trigger");
        topTrigGO.transform.SetParent(rimRoot.transform, false);
        topTrigGO.transform.localPosition = new Vector3(0f, 0.12f, 0f);
        BoxCollider topCol = topTrigGO.AddComponent<BoxCollider>();
        topCol.isTrigger = true;
        topCol.size = new Vector3(0.48f, 0.16f, 0.48f);
        BasketballHoopTrigger topTrig = topTrigGO.AddComponent<BasketballHoopTrigger>();
        topTrig.isBottomTrigger = false;

        GameObject botTrigGO = new GameObject("Pota_Alt_Skor_Trigger");
        botTrigGO.transform.SetParent(rimRoot.transform, false);
        botTrigGO.transform.localPosition = new Vector3(0f, -0.28f, 0f);
        BoxCollider botCol = botTrigGO.AddComponent<BoxCollider>();
        botCol.isTrigger = true;
        botCol.size = new Vector3(0.36f, 0.22f, 0.36f);
        BasketballHoopTrigger botTrig = botTrigGO.AddComponent<BasketballHoopTrigger>();
        botTrig.isBottomTrigger = true;

        // Saha zemin çizgileri (y = 0.022f, collider yok)
        CreateBox("Serbest_Atis_Cizgisi", courtRoot.transform, new Vector3(0f, 0.015f, -5.45f), new Vector3(3.4f, 0.008f, 0.08f), lineMat, false);
        CreateBox("Boya_Sol_Cizgi", courtRoot.transform, new Vector3(-1.7f, 0.015f, -2.75f), new Vector3(0.08f, 0.008f, 5.45f), lineMat, false);
        CreateBox("Boya_Sag_Cizgi", courtRoot.transform, new Vector3(1.7f, 0.015f, -2.75f), new Vector3(0.08f, 0.008f, 5.45f), lineMat, false);

        // 3 Sayı yayı (7 segment)
        float arcRadius = 4.9f;
        for (int i = -3; i <= 3; i++)
        {
            float rad = (i * 19f) * Mathf.Deg2Rad;
            Vector3 arcPos = new Vector3(Mathf.Sin(rad) * arcRadius, 0.015f, -1.23f - Mathf.Cos(rad) * arcRadius);
            GameObject seg = CreateBox("Uc_Sayi_Yay_" + (i + 3), courtRoot.transform, arcPos, new Vector3(1.45f, 0.008f, 0.08f), lineMat, false);
            seg.transform.localRotation = Quaternion.Euler(0f, i * -19f, 0f);
        }

        // Top Standı & 3 Basketbol Topu ((25.4, 0.01, 77.8) -> local (-3.4, 0, -4.85))
        GameObject rack = new GameObject("Basket_Top_Standi");
        rack.transform.SetParent(courtRoot.transform, false);
        rack.transform.localPosition = new Vector3(-3.4f, 0f, -4.85f);

        CreateBox("Stand_Ray_On", rack.transform, new Vector3(0f, 0.36f, -0.10f), new Vector3(1.25f, 0.05f, 0.05f), steelMat, true);
        CreateBox("Stand_Ray_Arka", rack.transform, new Vector3(0f, 0.36f, 0.10f), new Vector3(1.25f, 0.05f, 0.05f), steelMat, true);
        CreateBox("Stand_Ayak_Sol", rack.transform, new Vector3(-0.56f, 0.18f, 0f), new Vector3(0.06f, 0.36f, 0.32f), steelMat, true);
        CreateBox("Stand_Ayak_Sag", rack.transform, new Vector3(0.56f, 0.18f, 0f), new Vector3(0.06f, 0.36f, 0.32f), steelMat, true);

        GameObject rackSignGO = new GameObject("Top_Stand_Yazisi");
        rackSignGO.transform.SetParent(rack.transform, false);
        rackSignGO.transform.localPosition = new Vector3(0f, 1.05f, 0f);
        rackSignText = rackSignGO.AddComponent<TextMeshPro>();
        rackSignText.alignment = TextAlignmentOptions.Center;
        rackSignText.fontSize = 2.4f;
        rackSignText.rectTransform.sizeDelta = new Vector2(2.8f, 0.9f);
        rackSignText.text = "<color=#FF9800><b>BASKET TOPLARI</b></color>\n<size=68%>Grip/Tetik (E) ile Tut & Firlat</size>";

        basketballMaterial = CreateBasketballMaterial();
        basketballPhysMaterial = courtBounce;
        float[] ballOffsets = new float[] { -0.36f, 0f, 0.36f };
        basketballRackSpots = new Vector3[ballOffsets.Length];
        rackSlotRespawnTimers = new float[ballOffsets.Length];

        for (int b = 0; b < ballOffsets.Length; b++)
        {
            basketballRackSpots[b] = rack.transform.TransformPoint(new Vector3(ballOffsets[b], 0.52f, 0f));
            rackSlotRespawnTimers[b] = -1f;
            SpawnBasketballAtSlot(b);
        }
    }

    private void SpawnBasketballAtSlot(int slotIndex)
    {
        if (basketballRackSpots == null || slotIndex < 0 || slotIndex >= basketballRackSpots.Length)
            return;

        GameObject ballGO = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ballGO.name = "Basket_Topu_" + (slotIndex + 1);
        ballGO.transform.SetParent(transform, false);

        FactoryBasketball ball = ballGO.AddComponent<FactoryBasketball>();
        ball.Initialize(
            basketballRackSpots[slotIndex],
            hoopRimCenter,
            basketballMaterial,
            basketballPhysMaterial,
            slotIndex);
    }

    private void UpdateBasketballRackRespawns()
    {
        if (basketballRackSpots == null || rackSlotRespawnTimers == null) return;

        for (int i = 0; i < rackSlotRespawnTimers.Length; i++)
        {
            if (rackSlotRespawnTimers[i] < 0f) continue;

            rackSlotRespawnTimers[i] -= Time.deltaTime;
            if (rackSlotRespawnTimers[i] <= 0f)
            {
                if (FactoryBasketball.CurrentlyHeld != null &&
                    Vector3.Distance(FactoryBasketball.CurrentlyHeld.transform.position, basketballRackSpots[i]) < 0.35f)
                {
                    rackSlotRespawnTimers[i] = 0.25f;
                    continue;
                }

                SpawnBasketballAtSlot(i);
                rackSlotRespawnTimers[i] = -1f;
            }
        }
    }

    private GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool withCollider)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!withCollider)
        {
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);
        }
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        if (r != null && mat != null) r.sharedMaterial = mat;
        return go;
    }

    // ──────────────────────────────────────────────────────────────
    // Prosedürel Materyal & Doku Üretimi
    // ──────────────────────────────────────────────────────────────

    private Material CreateColorMaterial(Color color, float smoothness, float metallic, Color emission)
    {
        Material mat = RuntimeShaderProvider.CreateLitMaterial(color, smoothness, metallic, emission);
        createdMaterials.Add(mat);
        return mat;
    }

    private Material CreateParticleMaterial(Color color)
    {
        Material mat = RuntimeShaderProvider.CreateParticleMaterial(color, false, null);
        createdMaterials.Add(mat);
        return mat;
    }

    private Material CreateDiscoBallMaterial()
    {
        int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        Color[] pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool tileGap = (x % 8 == 0) || (y % 8 == 0);
                int tx = x / 8;
                int ty = y / 8;
                float shade = 0.65f + (((tx * 7 + ty * 13) % 5) * 0.08f);
                pixels[y * size + x] = tileGap
                    ? new Color(0.18f, 0.20f, 0.25f)
                    : new Color(shade, shade, Mathf.Min(1f, shade + 0.05f));
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        createdTextures.Add(tex);

        Material mat = CreateColorMaterial(Color.white, 0.92f, 0.85f, new Color(0.18f, 0.20f, 0.28f));
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        return mat;
    }

    private Material CreateBasketballMaterial()
    {
        int w = 128;
        int h = 64;
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        Color[] pixels = new Color[w * h];
        Color orangeA = new Color(0.92f, 0.41f, 0.07f);
        Color orangeB = new Color(0.84f, 0.35f, 0.05f);
        Color seam = new Color(0.09f, 0.08f, 0.08f);

        for (int y = 0; y < h; y++)
        {
            float v = y / (float)h;
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w;
                bool eqSeam = Mathf.Abs(v - 0.5f) < 0.028f;
                bool merSeam = Mathf.Abs(u - 0.25f) < 0.018f || Mathf.Abs(u - 0.75f) < 0.018f;
                float wave1 = 0.5f + 0.26f * Mathf.Sin(u * Mathf.PI * 2f);
                float wave2 = 0.5f - 0.26f * Mathf.Sin(u * Mathf.PI * 2f);
                bool curveSeam = Mathf.Abs(v - wave1) < 0.025f || Mathf.Abs(v - wave2) < 0.025f;

                if (eqSeam || merSeam || curveSeam)
                {
                    pixels[y * w + x] = seam;
                }
                else
                {
                    bool pebble = ((x + y * 3) % 4 == 0);
                    pixels[y * w + x] = pebble ? orangeB : orangeA;
                }
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        createdTextures.Add(tex);

        Material mat = CreateColorMaterial(Color.white, 0.35f, 0.05f, Color.black);
        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        return mat;
    }

    // ──────────────────────────────────────────────────────────────
    // Prosedürel Ses Üretimi (Harici Asset Gerektirmez)
    // ──────────────────────────────────────────────────────────────

    private void SetupAudioSourcesAndClips()
    {
        sfxAudioSource = gameObject.AddComponent<AudioSource>();
        sfxAudioSource.playOnAwake = false;
        sfxAudioSource.spatialBlend = 0f;
        sfxAudioSource.volume = 0.95f;

        discoAudioSource = gameObject.AddComponent<AudioSource>();
        discoAudioSource.playOnAwake = false;
        discoAudioSource.loop = true;
        discoAudioSource.spatialBlend = 0f;
        discoAudioSource.volume = 0.44f;

        highFiveClip = GenerateHighFiveClip();
        buttonClunkClip = GenerateButtonClunkClip();
        discoLoopClip = GenerateDiscoLoopClip();
        swishScoreClip = GenerateSwishScoreClip();
        bounceClip = GenerateBounceClip();
        ballPopExplosionClip = GenerateBallPopExplosionClip();
    }

    private static AudioClip GenerateBallPopExplosionClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.45f);
        float[] data = new float[len];
        System.Random rng = new System.Random(505);

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float crack = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 28f) * 0.90f;
            float boomFreq = Mathf.Lerp(145f, 38f, Mathf.Clamp01(t / 0.22f));
            float boom = Mathf.Sin(2f * Mathf.PI * boomFreq * t) * Mathf.Exp(-t * 9.5f) * 0.85f;
            float sizzle = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 7.5f) * 0.32f;
            data[i] = Mathf.Clamp(crack + boom + sizzle, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("BallPopExplosion_SFX", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip GenerateHighFiveClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.28f);
        float[] data = new float[len];
        System.Random rng = new System.Random(101);

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float slap = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 48f) * 0.85f;
            float thump = Mathf.Sin(2f * Mathf.PI * 190f * t) * Mathf.Exp(-t * 36f) * 0.55f;
            float chime = 0f;
            if (t >= 0.03f)
            {
                float ct = t - 0.03f;
                float freq = ct < 0.09f ? 1046.5f : 1318.5f;
                chime = Mathf.Sin(2f * Mathf.PI * freq * ct) * Mathf.Exp(-ct * 14f) * 0.35f;
            }
            data[i] = Mathf.Clamp(slap + thump + chime, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("HighFive_SFX", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip GenerateButtonClunkClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.22f);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float freq = Mathf.Lerp(260f, 75f, Mathf.Clamp01(t / 0.14f));
            float thud = Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t * 20f) * 0.85f;
            float click = Mathf.Sin(2f * Mathf.PI * 1450f * t) * Mathf.Exp(-t * 65f) * 0.35f;
            data[i] = Mathf.Clamp(thud + click, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("ButtonClunk_SFX", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip GenerateSwishScoreClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.65f);
        float[] data = new float[len];
        System.Random rng = new System.Random(202);
        float[] notes = new float[] { 523.25f, 659.25f, 783.99f, 1046.5f };

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float swish = t < 0.18f
                ? (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Sin((t / 0.18f) * Mathf.PI) * 0.32f
                : 0f;

            float fanfare = 0f;
            if (t >= 0.08f)
            {
                float nt = t - 0.08f;
                int idx = Mathf.Clamp(Mathf.FloorToInt(nt / 0.095f), 0, notes.Length - 1);
                float localT = nt - idx * 0.095f;
                float env = Mathf.Exp(-localT * (idx == notes.Length - 1 ? 6f : 11f));
                fanfare = (Mathf.Sin(2f * Mathf.PI * notes[idx] * localT) +
                           0.3f * Mathf.Sin(4f * Mathf.PI * notes[idx] * localT)) * env * 0.45f;
            }
            data[i] = Mathf.Clamp(swish + fanfare, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("SwishScore_SFX", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip GenerateBounceClip()
    {
        int sr = 44100;
        int len = Mathf.RoundToInt(sr * 0.14f);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float freq = Mathf.Lerp(155f, 68f, Mathf.Clamp01(t / 0.08f));
            float env = Mathf.Exp(-t * 28f);
            data[i] = Mathf.Clamp(Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.85f, -0.95f, 0.95f);
        }

        AudioClip clip = AudioClip.Create("BasketBounce_SFX", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip GenerateDiscoLoopClip()
    {
        int sr = 44100;
        float bpm = 122f;
        float beatDur = 60f / bpm;
        float loopDur = beatDur * 8f; // Tam 2 ölçü (loopable)
        int len = Mathf.RoundToInt(sr * loopDur);
        float[] data = new float[len];
        System.Random rng = new System.Random(777);

        // Bas kök frekansları (Am - F - G - E7), 4 vuruş x 2 ölçü = 8 vuruş
        float[] bassRoots = new float[] { 110f, 110f, 87.31f, 87.31f, 98f, 98f, 82.41f, 98f };

        for (int i = 0; i < len; i++)
        {
            float t = i / (float)sr;
            float beatPos = t / beatDur;
            int beatIdx = Mathf.Clamp(Mathf.FloorToInt(beatPos), 0, 7);
            float beatFrac = beatPos - beatIdx;
            float beatTime = beatFrac * beatDur;

            // 4-on-the-floor kick
            float kickFreq = Mathf.Lerp(130f, 48f, Mathf.Clamp01(beatTime / 0.09f));
            float kick = Mathf.Sin(2f * Mathf.PI * kickFreq * beatTime) * Mathf.Exp(-beatTime * 16f) * 0.55f;

            // Vuruş 2 ve 4'te snare
            float snare = 0f;
            if (beatIdx % 2 == 1)
            {
                float n = (float)(rng.NextDouble() * 2.0 - 1.0);
                snare = (n * 0.42f + Mathf.Sin(2f * Mathf.PI * 195f * beatTime) * 0.25f) * Mathf.Exp(-beatTime * 18f);
            }

            // 8'lik off-beat hi-hat
            float halfFrac = (beatPos * 2f) - Mathf.Floor(beatPos * 2f);
            float halfTime = halfFrac * (beatDur * 0.5f);
            float hat = ((Mathf.FloorToInt(beatPos * 2f) % 2) == 1)
                ? (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-halfTime * 48f) * 0.16f
                : 0f;

            // Oktav disko bas
            float bassFreq = bassRoots[beatIdx] * ((halfFrac >= 0.5f) ? 2f : 1f);
            float bassEnv = Mathf.Exp(-halfTime * 6.5f);
            float bass = (Mathf.Sin(2f * Mathf.PI * bassFreq * t) + 0.35f * Mathf.Sin(4f * Mathf.PI * bassFreq * t)) * bassEnv * 0.28f;

            // Parlak synth chord stab (her vuruşun "&" anında)
            float chord = 0f;
            if ((Mathf.FloorToInt(beatPos * 2f) % 2) == 1)
            {
                float root = bassRoots[beatIdx] * 4f;
                float cEnv = Mathf.Exp(-halfTime * 11f) * 0.14f;
                chord = (Mathf.Sin(2f * Mathf.PI * root * t) +
                         Mathf.Sin(2f * Mathf.PI * (root * 1.25f) * t) +
                         Mathf.Sin(2f * Mathf.PI * (root * 1.5f) * t)) * cEnv;
            }

            data[i] = Mathf.Clamp((kick + snare + hat + bass + chord) * 0.85f, -0.92f, 0.92f);
        }

        AudioClip clip = AudioClip.Create("DiscoMusic_Loop", len, 1, sr, false);
        clip.SetData(data, 0);
        return clip;
    }
}

/// <summary>
/// Basketbol çemberinin üst/alt trigger geçişlerini izler.
/// </summary>
public class BasketballHoopTrigger : MonoBehaviour
{
    public bool isBottomTrigger = false;

    private void OnTriggerEnter(Collider other)
    {
        if (other == null) return;
        FactoryBasketball ball = other.GetComponent<FactoryBasketball>();
        if (ball == null) ball = other.GetComponentInParent<FactoryBasketball>();
        if (ball == null) return;

        if (!isBottomTrigger)
        {
            ball.MarkEnteredTopTrigger();
        }
        else if (ball.TryConsumeScoreTrigger())
        {
            FactoryFunManager.NotifyBasketScored(ball);
        }
    }
}
