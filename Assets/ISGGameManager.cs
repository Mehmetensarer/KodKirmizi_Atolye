using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;
using TMPro;

/// <summary>
/// İSG Yangın Söndürme ve Kurtarma Simülasyonu Ana Yöneticisi (VR Entegreli).
/// </summary>
public class ISGGameManager : MonoBehaviour
{
    public static ISGGameManager Instance { get; private set; }

    public const string BOARD_TEXT_CONTENT =
        "<size=150%><color=#B71C1C>İSG YANGIN MÜDAHALE VE TÜP SEÇİM TABLOSU</color></size>\n" +
        "──────────────────────────────────────────\n" +
        "<color=#D32F2F>■ KIRMIZI TÜP (KKT):</color> Katı Madde, Ahşap, Kağıt ve Alt Kat Atölye Yangınları\n\n" +
        "<color=#F57F17>■ SARI TÜP (KÖPÜKLÜ):</color> Sıvı, Kimyasal ve Üst Kat Mutfak Yangınları\n\n" +
        "<color=#F0F4F8>■ SİYAH TÜP (CO2):</color> Elektrik Panosu ve Elektronik Cihaz Yangınları\n" +
        "──────────────────────────────────────────\n" +
        "<color=#B71C1C>■ ALTIN KURAL:</color> Alevlerin üstüne değil, YANGININ DİBİNE (KAYNAĞINA) sıkın!\n" +
        "<color=#0D47A1>■ TAHLİYE KURALI:</color> Acil durumda maddi eşyalardan (USB vb.) ÖNCE İNSAN HAYATI kurtarılır!";

    [Header("Yangınlar")]
    [Tooltip("Alt kattaki 1. atölye yangını (KirmiziTup)")]
    public ExtinguishableFire groundFloorFire;

    [Tooltip("Üst kat mutfaktaki 2. yangın (SariTup)")]
    public ExtinguishableFire upperFloorFire;

    [Tooltip("Üst kat koridorunda / mutfak yolunda çıkan ek yangınlar (SariTup)")]
    public ExtinguishableFire[] upperPathFires;

    [Tooltip("Alt kat ofis kapısı önünde çıkan elektrik yangını (SiyahTup)")]
    public ExtinguishableFire officeDoorFire;

    [Header("2. Aşama: Duman, Mahsur Kalan Çalışan ve Flash Disk")]
    [Tooltip("1. yangın söndükten sonra bina içinde açılacak duman efekti")]
    public GameObject indoorSmokeEffect;

    [Tooltip("Üst kat mutfakta mahsur kalan çalışan objesi")]
    public TrappedWorkerTrigger trappedWorker;

    [Tooltip("Alt kat ofisteki kritik Flash Disk")]
    public UsbFlashItem usbFlashItem;

    [Tooltip("Çalışanı kurtarmak için üst kattaki mutfak yangınının da söndürülmesi şart mı?")]
    public bool requireUpperFireExtinguishedForRescue = true;

    [Header("Oyuncu Can ve Alev Hasarı")]
    public float maxHealth = 100f;
    [SerializeField] private float currentHealth = 100f;
    public float fireDamageRadius = 2.35f;
    public float fireMinDamagePerSecond = 16f;
    public float fireMaxDamagePerSecond = 28f;

    [Header("Ses ve Arayüz (UI)")]
    public TextMeshProUGUI statusText;
    public AudioSource explosionAudioSource;
    public AudioSource alarmAudioSource;
    public AudioSource victoryAudioSource;
    public AudioClip confirmAudioClip;

    [Header("VR Hareket ve Başlık (HUD) Ayarları")]
    [Tooltip("Oyuncu yürüme hızı (Varsayılan 2.5'in 2 katından fazla: 5.5)")]
    public float playerMoveSpeed = 5.5f;

    [Tooltip("İşaretliyse VR kameranın alt kısmında durum yazılarını gösteren takipçi bilgi ekranı oluşturur.")]
    public bool enableVrHeadsetHud = true;

    [Header("Durum Takibi (Salt Okunur)")]
    [SerializeField] private bool isGroundFireActive = false;
    [SerializeField] private bool isPhase2Active = false;
    [SerializeField] private bool isWorkerRescued = false;
    [SerializeField] private bool isUsbCollected = false;
    [SerializeField] private bool isGameOver = false;
    [SerializeField] private bool isMissionComplete = false;

    public bool IsPhase2Active => isPhase2Active;
    public bool IsWorkerRescued => isWorkerRescued;
    public bool IsUsbCollected => isUsbCollected;
    public bool IsGameOver => isGameOver;
    public bool IsMissionComplete => isMissionComplete;
    public float CurrentHealth => currentHealth;
    public bool IsUpperFireExtinguished => upperFloorFire == null || upperFloorFire.IsExtinguished;
    public bool IsOfficeFireExtinguished => officeDoorFire == null || officeDoorFire.IsExtinguished;

    private TextMeshPro vrHudText;
    private GameObject endResultPanel;
    private GameObject emergencyStrobeGroup;
    private Light[] emergencyStrobeLights;
    private Camera spectatorCam;
    private bool spectatorCamInitialized = false;
    private Vector3 mainDoorWorldCenter = new Vector3(3.05f, 1.5f, 67.94f);
    private string lastSyncedText = "";
    private string activeHudBanner = "";
    private string lastLookedTubeHint = "";

    private float simulationStartTime = 0f;
    private float endPanelShownTime = 0f;
    private int wrongTubePenaltyCount = 0;
    private int highAimWarningCount = 0;
    private float nextHighAimRecordTime = 0f;
    private bool isTakingFireDamage = false;
    private int lastHealthShownInHud = 100;
    private bool hasReboundAudioForTrackedHead = false;
    private static bool audioChangeCallbackActive = false;

    // Hasar Vinyeti, Haptic ve Kalp Atışı
    private Renderer vignetteRenderer;
    private Material vignetteMaterial;
    private float vignetteAlpha = 0f;
    private float nextDamageHapticTime = 0f;
    private float heartbeatTimer = 0f;

    // Ek Sesler
    private AudioSource sfxAudioSource;
    private AudioSource heartbeatAudioSource;
    private AudioClip generatedConfirmClip;
    private AudioClip generatedSparkClip;
    private AudioClip generatedHeartbeatClip;

    // Can & Söndürme İlerleme Çubukları
    private Transform healthBarPivot;
    private Renderer healthBarFillRenderer;
    private GameObject extinguishBarRoot;
    private Transform extinguishBarPivot;
    private Renderer extinguishBarFillRenderer;
    private TextMeshPro extinguishBarText;
    private float lastExtinguishReportTime = -10f;

    // Başlangıç Rehberleri, Tuş Panosu ve Yön Okları
    private GameObject startFloatingGuideGO;
    private TextMeshPro startFloatingGuideText;
    private GameObject worldGoalMarkerGO;
    private Renderer worldGoalArrowRenderer;
    private TextMeshPro worldGoalText;
    private GameObject hudCompassArrowGO;
    private Renderer hudCompassArrowRenderer;
    private static Mesh cachedArrowMesh;

    private struct SavedAudioPlayback
    {
        public AudioSource source;
        public float time;
        public bool loop;
    }

    public void RegisterWrongTubeMistake()
    {
        wrongTubePenaltyCount++;
    }

    public void RegisterHighAimMistake()
    {
        if (Time.time >= nextHighAimRecordTime)
        {
            nextHighAimRecordTime = Time.time + 2.5f;
            highAimWarningCount++;
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        requireUpperFireExtinguishedForRescue = true;
        currentHealth = maxHealth;
        FixLegacyEventSystemConflict();
        ConfigureVrLocomotion();
        ApplyBoardTextAndWhiteTone();
        EnsureVrExtinguisherSetup();
        EnsurePhase2FiresAndExitSetup();
    }

    private void OnEnable()
    {
        AudioSettings.OnAudioConfigurationChanged += HandleAudioConfigurationChanged;
    }

    private void OnDisable()
    {
        AudioSettings.OnAudioConfigurationChanged -= HandleAudioConfigurationChanged;
    }

    private void HandleAudioConfigurationChanged(bool deviceWasChanged)
    {
        if (audioChangeCallbackActive) return;

        AudioListener.pause = false;
        AudioListener.volume = 1.0f;
        foreach (AudioSource src in FindObjectsOfType<AudioSource>(true))
        {
            if (src != null)
                src.mute = false;
        }
    }

    /// <summary>
    /// Unity Editor açıkken Quest Link veya Windows ses çıkışı değiştiğinde
    /// FMOD ses motorunu Oculus Virtual Audio Device çıkışına yeniden bağlar.
    /// </summary>
    public void ForceRebindVrAudioOutput()
    {
        audioChangeCallbackActive = true;
        try
        {
            AudioSource[] allSources = FindObjectsOfType<AudioSource>(true);
            List<SavedAudioPlayback> playingSources = new List<SavedAudioPlayback>();

            for (int i = 0; i < allSources.Length; i++)
            {
                AudioSource src = allSources[i];
                if (src == null) continue;
                src.mute = false;
                if (src.isPlaying && src.clip != null)
                {
                    playingSources.Add(new SavedAudioPlayback
                    {
                        source = src,
                        time = src.time,
                        loop = src.loop
                    });
                }
            }

            AudioListener.pause = false;
            AudioListener.volume = 1.0f;

            AudioConfiguration config = AudioSettings.GetConfiguration();
            AudioSettings.Reset(config);

            AudioListener.pause = false;
            AudioListener.volume = 1.0f;

            for (int i = 0; i < allSources.Length; i++)
            {
                if (allSources[i] != null)
                    allSources[i].mute = false;
            }

            for (int i = 0; i < playingSources.Count; i++)
            {
                SavedAudioPlayback saved = playingSources[i];
                if (saved.source == null || saved.source.clip == null || !saved.source.gameObject.activeInHierarchy)
                    continue;

                float maxTime = Mathf.Max(0f, saved.source.clip.length - 0.05f);
                saved.source.time = Mathf.Clamp(saved.time, 0f, maxTime);
                saved.source.loop = saved.loop;
                saved.source.Play();
            }
        }
        finally
        {
            audioChangeCallbackActive = false;
        }
    }

    /// <summary>
    /// Oyuncunun yürüme hızını artırır, geriye çekince 180 derece dönmeyi ve
    /// sağ analog çubuğun tutulan tüpü döndürmesini kapatır.
    /// </summary>
    public void ConfigureVrLocomotion()
    {
        foreach (var moveProvider in FindObjectsOfType<ContinuousMoveProvider>(true))
        {
            moveProvider.moveSpeed = playerMoveSpeed;
        }

        foreach (var snapTurn in FindObjectsOfType<SnapTurnProvider>(true))
        {
            snapTurn.enableTurnAround = false;
        }

        foreach (var contTurn in FindObjectsOfType<ContinuousTurnProvider>(true))
        {
            contTurn.enableTurnAround = false;
        }

#pragma warning disable CS0618
        foreach (var legacyMove in FindObjectsOfType<UnityEngine.XR.Interaction.Toolkit.ContinuousMoveProviderBase>(true))
        {
            legacyMove.moveSpeed = playerMoveSpeed;
        }

        foreach (var legacySnap in FindObjectsOfType<UnityEngine.XR.Interaction.Toolkit.SnapTurnProviderBase>(true))
        {
            legacySnap.enableTurnAround = false;
        }
#pragma warning restore CS0618

        DisableThumbstickAnchorControl();
    }

    public void DisableThumbstickAnchorControl()
    {
        string[] boolPropNames = new[] { "allowAnchorControl", "manipulateAttachTransform", "useManipulationInput" };
        string[] boolFieldNames = new[] { "m_AllowAnchorControl", "m_ManipulateAttachTransform", "m_UseManipulationInput" };
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (MonoBehaviour mb in FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            string typeName = mb.GetType().Name;
            if (!typeName.Contains("RayInteractor") &&
                !typeName.Contains("NearFarInteractor") &&
                !typeName.Contains("InteractionAttachController"))
                continue;

            Type t = mb.GetType();
            for (int i = 0; i < boolPropNames.Length; i++)
            {
                PropertyInfo prop = t.GetProperty(boolPropNames[i], flags);
                if (prop != null && prop.PropertyType == typeof(bool) && prop.CanWrite)
                {
                    prop.SetValue(mb, false);
                }
            }

            for (int i = 0; i < boolFieldNames.Length; i++)
            {
                Type cur = t;
                while (cur != null)
                {
                    FieldInfo field = cur.GetField(boolFieldNames[i], flags);
                    if (field != null && field.FieldType == typeof(bool))
                    {
                        field.SetValue(mb, false);
                        break;
                    }
                    cur = cur.BaseType;
                }
            }
        }
    }

    public static void FixLegacyEventSystemConflict()
    {
        foreach (var legacyModule in FindObjectsOfType<UnityEngine.EventSystems.StandaloneInputModule>(true))
        {
            legacyModule.enabled = false;
            var es = legacyModule.GetComponent<UnityEngine.EventSystems.EventSystem>();
            if (es != null && legacyModule.GetComponents<UnityEngine.EventSystems.BaseInputModule>().Length <= 1)
            {
                legacyModule.gameObject.SetActive(false);
            }
        }
    }

    public static void MakeTmpAlwaysVisible(TextMeshPro tmp)
    {
        if (tmp == null) return;
        tmp.sortingOrder = 10;
        Material mat = tmp.fontMaterial;
        if (mat != null)
        {
            if (mat.HasProperty("unity_GUIZTestMode"))
                mat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            if (mat.HasProperty("_ZTest"))
                mat.SetFloat("_ZTest", (float)CompareFunction.Always);
            mat.renderQueue = 4000;
        }
    }

    private void Start()
    {
        simulationStartTime = Time.time;
        currentHealth = maxHealth;
        lastHealthShownInHud = 100;

        if (indoorSmokeEffect != null)
            indoorSmokeEffect.SetActive(false);

        if (upperFloorFire != null)
        {
            upperFloorFire.OnFireExtinguished += OnUpperFireExtinguished;
            upperFloorFire.gameObject.SetActive(false);
        }

        if (upperPathFires != null)
        {
            foreach (var f in upperPathFires)
            {
                if (f == null) continue;
                f.OnFireExtinguished += OnUpperPathFireExtinguished;
                f.gameObject.SetActive(false);
            }
        }

        if (officeDoorFire != null)
        {
            officeDoorFire.OnFireExtinguished += OnOfficeFireExtinguished;
            officeDoorFire.gameObject.SetActive(false);
        }

        if (groundFloorFire != null)
        {
            groundFloorFire.OnFireExtinguished += OnGroundFireExtinguished;
        }

        if (enableVrHeadsetHud)
        {
            SetupVrHeadsetHud();
        }

        SetupSpectatorCameraForPcMonitor();
        SetupFeedbackAudioSources();
        SetupDamageVignetteOverlay();
        SetupControlsBoardAtStart();
        SetupStartFloatingGuideAndArrows();

        // Quest Link açıldığında Unity ses çıkışını Oculus Virtual Audio Device'a zorla bağla
        ForceRebindVrAudioOutput();
        Invoke(nameof(ForceRebindVrAudioOutput), 1.5f);
        Invoke(nameof(ForceRebindVrAudioOutput), 4.0f);

        RefreshMissionHud();
    }

    private void Update()
    {
        CheckRestartInput();
        CheckVrAudioRebindTriggers();

        if (!isGameOver && !isMissionComplete)
        {
            FoamSprayer.HandleVrTubeControls();
            UpdatePlayerFireDamage();

            string currentHint = FoamSprayer.GetLookedAtTubeHint() ?? "";
            if (currentHint != lastLookedTubeHint)
            {
                lastLookedTubeHint = currentHint;
                RefreshMissionHud();
            }
        }
        else if (!string.IsNullOrEmpty(lastLookedTubeHint))
        {
            lastLookedTubeHint = "";
        }

        UpdateDamageVignetteAndHeartbeat();
        UpdateExtinguishBarTimeout();
        UpdateGuidesAndCompass();

        // VR gözlük alt yazısını sahnedeki statusText ile senkronize tut
        if (vrHudText != null && statusText != null && statusText.text != lastSyncedText)
        {
            lastSyncedText = statusText.text;
            vrHudText.text = lastSyncedText;
        }

        // Acil durum kırmızı flaşör ışıklarını nabız şeklinde yakıp söndür (6 Hz)
        if (emergencyStrobeGroup != null && emergencyStrobeGroup.activeSelf && emergencyStrobeLights != null)
        {
            float pulse = Mathf.PingPong(Time.time * 6.0f, 1.0f);
            float intensity = Mathf.Lerp(0.3f, 6.5f, pulse);
            for (int i = 0; i < emergencyStrobeLights.Length; i++)
            {
                if (emergencyStrobeLights[i] != null)
                    emergencyStrobeLights[i].intensity = intensity;
            }
        }

        // VR Oyuncusu dış bahçe zeminine veya ana kapı dışına çıktığında otomatik algıla
        if (isPhase2Active && isWorkerRescued && isUsbCollected && !isGameOver && !isMissionComplete && Camera.main != null)
        {
            Vector3 camPos = Camera.main.transform.position;
            RaycastHit[] hits = Physics.RaycastAll(camPos, Vector3.down, 6.0f, ~0, QueryTriggerInteraction.Ignore);
            float closestDist = float.MaxValue;
            GameObject closestFloor = null;
            for (int i = 0; i < hits.Length; i++)
            {
                Collider col = hits[i].collider;
                if (col == null) continue;
                if (col.CompareTag("Player") || col.GetComponentInParent<CharacterController>() != null) continue;
                string colName = col.name.ToLowerInvariant();
                if (colName.Contains("camera") || colName.Contains("xr origin") || colName.Contains("player") || colName.Contains("hand") || colName.Contains("controller"))
                    continue;

                if (hits[i].distance < closestDist)
                {
                    closestDist = hits[i].distance;
                    closestFloor = col.gameObject;
                }
            }

            if (closestFloor != null && closestFloor.name == "Dis_zemin")
            {
                OnPlayerReachedCourtyard();
                return;
            }

            float doorHorizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(mainDoorWorldCenter.x, mainDoorWorldCenter.z));
            if (Mathf.Abs(camPos.y - mainDoorWorldCenter.y) < 3.5f &&
                ((doorHorizDist <= 3.6f && camPos.x <= mainDoorWorldCenter.x + 0.45f) ||
                 (camPos.x < mainDoorWorldCenter.x - 0.45f && Mathf.Abs(camPos.z - mainDoorWorldCenter.z) < 6.0f)))
            {
                OnPlayerReachedCourtyard();
            }
        }
    }

    private void LateUpdate()
    {
        SyncSpectatorCamera(false);
    }

    private void CheckVrAudioRebindTriggers()
    {
        UnityEngine.XR.InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        bool headActive = head.isValid &&
            ((head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.userPresence, out bool present) && present) ||
             (head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && tracked));

        if (headActive && !hasReboundAudioForTrackedHead)
        {
            hasReboundAudioForTrackedHead = true;
            ForceRebindVrAudioOutput();
        }
        else if (!headActive)
        {
            hasReboundAudioForTrackedHead = false;
        }

        if (Keyboard.current != null && Keyboard.current.vKey.wasPressedThisFrame)
        {
            ForceRebindVrAudioOutput();
            RefreshMissionHud("Ses çıkışı aktif cihaza yeniden bağlandı.");
        }
    }

    private void SetupSpectatorCameraForPcMonitor()
    {
        Camera mainCam = Camera.main;
        if (mainCam == null) return;

        GameObject existing = GameObject.Find("PC_Izleyici_Kamerasi");
        if (existing != null)
        {
            spectatorCam = existing.GetComponent<Camera>();
        }
        if (spectatorCam == null)
        {
            GameObject specGO = new GameObject("PC_Izleyici_Kamerasi");
            spectatorCam = specGO.AddComponent<Camera>();
        }

        spectatorCam.stereoTargetEye = StereoTargetEyeMask.None;
        spectatorCam.targetDisplay = 0;
        spectatorCam.depth = Mathf.Max(10f, mainCam.depth + 5f);
        spectatorCam.fieldOfView = 78f;
        spectatorCam.nearClipPlane = 0.08f;
        spectatorCam.farClipPlane = mainCam.farClipPlane;
        spectatorCam.clearFlags = mainCam.clearFlags;
        spectatorCam.backgroundColor = mainCam.backgroundColor;
        spectatorCam.cullingMask = mainCam.cullingMask;

        AudioListener extraListener = spectatorCam.GetComponent<AudioListener>();
        if (extraListener != null)
        {
            Destroy(extraListener);
        }

        SyncSpectatorCamera(true);
    }

    private void SyncSpectatorCamera(bool snapImmediate)
    {
        Camera mainCam = Camera.main;
        if (mainCam == null) return;

        if (spectatorCam == null)
        {
            SetupSpectatorCameraForPcMonitor();
            if (spectatorCam == null) return;
        }

        spectatorCam.transform.position = mainCam.transform.position + Vector3.up * 0.06f;

        Vector3 e = mainCam.transform.eulerAngles;
        float rawPitch = e.x > 180f ? e.x - 360f : e.x;
        float pitchCompensation = XRSettings.isDeviceActive ? 13f : 0f;
        float targetPitch = Mathf.Clamp(rawPitch - pitchCompensation, -35f, 45f);
        Quaternion targetRot = Quaternion.Euler(targetPitch, e.y, 0f);

        if (snapImmediate || !spectatorCamInitialized)
        {
            spectatorCam.transform.rotation = targetRot;
            spectatorCamInitialized = true;
        }
        else
        {
            spectatorCam.transform.rotation = Quaternion.Slerp(spectatorCam.transform.rotation, targetRot, Time.deltaTime * 12f);
        }
    }

    private void UpdatePlayerFireDamage()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        float maxDamageRate = 0f;

        EvaluateFireProximity(groundFloorFire, camPos, ref maxDamageRate);
        EvaluateFireProximity(upperFloorFire, camPos, ref maxDamageRate);
        EvaluateFireProximity(officeDoorFire, camPos, ref maxDamageRate);
        if (upperPathFires != null)
        {
            for (int i = 0; i < upperPathFires.Length; i++)
            {
                EvaluateFireProximity(upperPathFires[i], camPos, ref maxDamageRate);
            }
        }

        bool wasTakingDamage = isTakingFireDamage;
        if (maxDamageRate > 0f)
        {
            isTakingFireDamage = true;
            currentHealth = Mathf.Max(0f, currentHealth - maxDamageRate * Time.deltaTime);

            if (currentHealth <= 0f)
            {
                TriggerMissionFailed_BurnedByFire();
                return;
            }

            int newPct = Mathf.Clamp(Mathf.CeilToInt((currentHealth / Mathf.Max(1f, maxHealth)) * 100f), 0, 100);
            if (!wasTakingDamage || newPct != lastHealthShownInHud)
            {
                lastHealthShownInHud = newPct;
                RefreshMissionHud();
            }
        }
        else
        {
            isTakingFireDamage = false;
            if (wasTakingDamage)
            {
                RefreshMissionHud();
            }
        }
    }

    private void EvaluateFireProximity(ExtinguishableFire fire, Vector3 camPos, ref float maxDamageRate)
    {
        if (fire == null || fire.IsExtinguished || !fire.gameObject.activeInHierarchy)
            return;

        Vector3 fPos = fire.transform.position;
        float vertDiff = Mathf.Abs(camPos.y - (fPos.y + 0.8f));
        if (vertDiff > 2.5f)
            return;

        float horizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(fPos.x, fPos.z));
        if (horizDist <= fireDamageRadius)
        {
            float closeness = 1f - Mathf.Clamp01(horizDist / Mathf.Max(0.1f, fireDamageRadius));
            float rate = Mathf.Lerp(fireMinDamagePerSecond, fireMaxDamagePerSecond, closeness);
            if (rate > maxDamageRate)
            {
                maxDamageRate = rate;
            }
        }
    }

    public void RestartSimulation()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void CheckRestartInput()
    {
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            RestartSimulation();
            return;
        }

        if ((isGameOver || isMissionComplete) && (Time.time - endPanelShownTime > 0.8f))
        {
            UnityEngine.XR.InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            UnityEngine.XR.InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool rightB = rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool bVal) && bVal;
            bool leftXY = leftHand.isValid &&
                ((leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xVal) && xVal) ||
                 (leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool yVal) && yVal));
            if (rightB || leftXY)
            {
                RestartSimulation();
            }
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;

        if (groundFloorFire != null)
            groundFloorFire.OnFireExtinguished -= OnGroundFireExtinguished;
        if (upperFloorFire != null)
            upperFloorFire.OnFireExtinguished -= OnUpperFireExtinguished;
        if (upperPathFires != null)
        {
            foreach (var f in upperPathFires)
            {
                if (f != null) f.OnFireExtinguished -= OnUpperPathFireExtinguished;
            }
        }
        if (officeDoorFire != null)
            officeDoorFire.OnFireExtinguished -= OnOfficeFireExtinguished;
    }

    public void EnsurePhase2FiresAndExitSetup()
    {
        GameObject wallCorridor = GameObject.Find("Wall Corridor");
        if (wallCorridor != null)
            mainDoorWorldCenter = wallCorridor.transform.TransformPoint(new Vector3(0.05f, 1.5f, 3.0f));
        else
            mainDoorWorldCenter = new Vector3(3.05f, 1.5f, 67.94f);

        CourtyardExitTrigger courtyard = FindObjectOfType<CourtyardExitTrigger>(true);
        if (courtyard == null)
        {
            GameObject exitZone = new GameObject("Bahce_Cikis_Alani");
            exitZone.AddComponent<BoxCollider>();
            courtyard = exitZone.AddComponent<CourtyardExitTrigger>();
        }
        courtyard.AlignToMainDoor();

        EnsureEmergencyStrobesAndDirectionSigns();

        ExtinguishableFire template = upperFloorFire != null ? upperFloorFire : groundFloorFire;
        if (template == null) return;

        ExtinguishableFire pathFire1 = CreateOrConfigureRuntimeFire(
            "FireHazard_UstYol_1",
            new Vector3(20.0f, 9.85f, 57.5f),
            "SariTup",
            1.8f,
            true,
            new Vector3(1.8f, 2.0f, 1.8f),
            0.45f,
            template
        );

        ExtinguishableFire pathFire2 = CreateOrConfigureRuntimeFire(
            "FireHazard_UstYol_2",
            new Vector3(11.85f, 9.85f, 52.85f),
            "SariTup",
            1.8f,
            true,
            new Vector3(1.8f, 2.0f, 1.8f),
            0.45f,
            template
        );

        if (pathFire1 != null && pathFire2 != null)
            upperPathFires = new ExtinguishableFire[] { pathFire1, pathFire2 };
        else if (pathFire1 != null)
            upperPathFires = new ExtinguishableFire[] { pathFire1 };

        if (officeDoorFire == null)
            officeDoorFire = FindFireByName("FireHazard_OfisKapi");

        officeDoorFire = CreateOrConfigureRuntimeFire(
            "FireHazard_OfisKapi",
            new Vector3(11.85f, 0.95f, 71.09f),
            "SiyahTup",
            2.5f,
            true,
            new Vector3(2.0f, 2.2f, 2.0f),
            0.65f,
            template
        );

        if (upperFloorFire != null)
        {
            upperFloorFire.correctExtinguisherTag = "SariTup";
            upperFloorFire.explodeOnWrongTube = true;
            upperFloorFire.requireAimAtBase = true;
            upperFloorFire.baseHeightTolerance = Mathf.Max(upperFloorFire.baseHeightTolerance, 1.25f);
            BoxCollider kitchenBox = upperFloorFire.GetComponent<BoxCollider>();
            if (kitchenBox != null)
            {
                kitchenBox.isTrigger = true;
                kitchenBox.size = new Vector3(
                    Mathf.Max(kitchenBox.size.x, 1.8f),
                    Mathf.Max(kitchenBox.size.y, 1.8f),
                    Mathf.Max(kitchenBox.size.z, 1.8f)
                );
            }
            upperFloorFire.HideFloatingLabel();
        }

        if (groundFloorFire != null)
        {
            groundFloorFire.HideFloatingLabel();
        }
    }

    private ExtinguishableFire FindFireByName(string objName)
    {
        foreach (var fire in FindObjectsOfType<ExtinguishableFire>(true))
        {
            if (fire != null && fire.gameObject.name == objName)
                return fire;
        }
        return null;
    }

    private ExtinguishableFire CreateOrConfigureRuntimeFire(
        string objName,
        Vector3 worldPos,
        string tubeTag,
        float duration,
        bool explodeWrong,
        Vector3 colliderSize,
        float audioVolume,
        ExtinguishableFire template)
    {
        ExtinguishableFire fire = FindFireByName(objName);
        if (fire == null && template != null)
        {
            fire = Instantiate(template, worldPos, Quaternion.identity);
            fire.gameObject.name = objName;
            fire.transform.localScale = Vector3.one;
        }
        if (fire == null) return null;

        fire.correctExtinguisherTag = tubeTag;
        fire.extinguishDuration = duration;
        fire.requireAimAtBase = true;
        fire.baseHeightTolerance = 1.35f;
        fire.explodeOnWrongTube = explodeWrong;
        fire.spreadOrExplosionObject = null;
        fire.explosionAudioSource = explosionAudioSource != null ? explosionAudioSource : template.explosionAudioSource;
        fire.statusText = statusText != null ? statusText : template.statusText;

        BoxCollider box = fire.GetComponent<BoxCollider>();
        if (box == null) box = fire.gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = new Vector3(0f, 0.7f, 0f);
        box.size = colliderSize;

        AudioSource fireAudio = fire.GetComponent<AudioSource>();
        if (fireAudio != null)
            fireAudio.volume = audioVolume;

        fire.HideFloatingLabel();
        fire.gameObject.SetActive(false);
        return fire;
    }

    public static void ApplyBoardTextAndWhiteTone()
    {
        GameObject board = GameObject.Find("ISG_Yangin_Bilgi_Tahtasi");
        if (board == null) return;

        Color whiteTone = new Color(0.96f, 0.97f, 1.0f, 1.0f);
        foreach (string childName in new[] { "Tahta_Yazi_On", "Tahta_Yazi_Arka" })
        {
            Transform tr = board.transform.Find(childName);
            if (tr == null) continue;
            var tmp = tr.GetComponent<TextMeshPro>();
            if (tmp == null) continue;

            tmp.rectTransform.sizeDelta = new Vector2(2.45f, 1.55f);
            tmp.fontSize = 0.68f;
            tmp.color = whiteTone;
            tmp.text = BOARD_TEXT_CONTENT;
        }

        Transform frame = board.transform.Find("Tahta_Cerceve");
        if (frame != null)
        {
            frame.localPosition = Vector3.zero;
            frame.localScale = new Vector3(2.70f, 1.78f, 0.03f);
        }
        Transform surface = board.transform.Find("Tahta_Yuzey");
        if (surface != null)
        {
            surface.localPosition = Vector3.zero;
            surface.localScale = new Vector3(2.56f, 1.64f, 0.05f);
        }
    }

    private void EnsureVrExtinguisherSetup()
    {
        foreach (var sprayer in FindObjectsOfType<FoamSprayer>(true))
        {
            XRGrabInteractable grab = sprayer.grabInteractable != null
                ? sprayer.grabInteractable
                : sprayer.GetComponentInParent<XRGrabInteractable>();

            if (grab != null)
            {
                grab.enabled = false;
            }
        }
    }

    private void SetupVrHeadsetHud()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Transform existing = cam.transform.Find("VR_Gozluk_Durum_Yazisi");
        if (existing != null)
        {
            existing.localPosition = new Vector3(0f, -0.19f, 1.15f);
            existing.localRotation = Quaternion.Euler(4f, 0f, 0f);
            vrHudText = existing.GetComponent<TextMeshPro>();
            MakeTmpAlwaysVisible(vrHudText);
            return;
        }

        GameObject hudGO = new GameObject("VR_Gozluk_Durum_Yazisi");
        hudGO.transform.SetParent(cam.transform, false);
        hudGO.transform.localPosition = new Vector3(0f, -0.19f, 1.15f);
        hudGO.transform.localRotation = Quaternion.Euler(4f, 0f, 0f);

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "Gorev_HUD_ArkaPlan";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(hudGO.transform, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.015f);
        bg.transform.localScale = new Vector3(1.22f, 0.42f, 1f);

        Renderer r = bg.GetComponent<Renderer>();
        if (r != null)
        {
            r.sharedMaterial = CreateUnlitMaterial(new Color(0.05f, 0.08f, 0.14f, 0.72f), true, true);
        }

        vrHudText = hudGO.AddComponent<TextMeshPro>();
        vrHudText.rectTransform.sizeDelta = new Vector2(1.14f, 0.34f);
        vrHudText.alignment = TextAlignmentOptions.Center;
        vrHudText.fontSize = 0.29f;
        vrHudText.enableWordWrapping = true;
        vrHudText.color = Color.white;
        vrHudText.outlineWidth = 0.2f;
        vrHudText.outlineColor = new Color32(0, 0, 0, 220);
        MakeTmpAlwaysVisible(vrHudText);

        SetupHudHealthAndExtinguishBars(hudGO.transform);

        if (statusText != null)
        {
            lastSyncedText = statusText.text;
            vrHudText.text = lastSyncedText;
        }
    }

    private void SetupHudHealthAndExtinguishBars(Transform hudParent)
    {
        // 1) Can Barı (HUD üst kısmında)
        GameObject hpRoot = new GameObject("Can_Bar_Root");
        hpRoot.transform.SetParent(hudParent, false);
        hpRoot.transform.localPosition = new Vector3(0f, 0.185f, -0.004f);

        GameObject hpBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        hpBg.name = "Can_Bar_Arka";
        Destroy(hpBg.GetComponent<Collider>());
        hpBg.transform.SetParent(hpRoot.transform, false);
        hpBg.transform.localPosition = new Vector3(0f, 0f, 0.002f);
        hpBg.transform.localScale = new Vector3(0.84f, 0.018f, 1f);
        Renderer hpBgR = hpBg.GetComponent<Renderer>();
        if (hpBgR != null) hpBgR.sharedMaterial = CreateUnlitMaterial(new Color(0.10f, 0.12f, 0.16f, 0.92f), true, true);

        GameObject hpPivotGO = new GameObject("Can_Bar_Pivot");
        hpPivotGO.transform.SetParent(hpRoot.transform, false);
        hpPivotGO.transform.localPosition = new Vector3(-0.42f, 0f, 0f);
        healthBarPivot = hpPivotGO.transform;

        GameObject hpFill = GameObject.CreatePrimitive(PrimitiveType.Quad);
        hpFill.name = "Can_Bar_Dolgu";
        Destroy(hpFill.GetComponent<Collider>());
        hpFill.transform.SetParent(hpPivotGO.transform, false);
        hpFill.transform.localPosition = new Vector3(0.42f, 0f, 0f);
        hpFill.transform.localScale = new Vector3(0.84f, 0.014f, 1f);
        healthBarFillRenderer = hpFill.GetComponent<Renderer>();
        if (healthBarFillRenderer != null)
        {
            healthBarFillRenderer.sharedMaterial = CreateUnlitMaterial(new Color(0.28f, 0.92f, 0.45f, 1f), true, true);
        }

        // 2) Yangın Söndürme İlerleme Çubuğu (HUD üstünde, sıkarken açılır)
        extinguishBarRoot = new GameObject("Sondurme_Bar_Root");
        extinguishBarRoot.transform.SetParent(hudParent, false);
        extinguishBarRoot.transform.localPosition = new Vector3(0f, 0.255f, -0.005f);

        GameObject extBg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        extBg.name = "Sondurme_Bar_Arka";
        Destroy(extBg.GetComponent<Collider>());
        extBg.transform.SetParent(extinguishBarRoot.transform, false);
        extBg.transform.localPosition = new Vector3(0f, 0f, 0.004f);
        extBg.transform.localScale = new Vector3(0.82f, 0.056f, 1f);
        Renderer extBgR = extBg.GetComponent<Renderer>();
        if (extBgR != null) extBgR.sharedMaterial = CreateUnlitMaterial(new Color(0.05f, 0.08f, 0.14f, 0.90f), true, true);

        GameObject extPivotGO = new GameObject("Sondurme_Bar_Pivot");
        extPivotGO.transform.SetParent(extinguishBarRoot.transform, false);
        extPivotGO.transform.localPosition = new Vector3(-0.39f, 0f, 0.002f);
        extinguishBarPivot = extPivotGO.transform;

        GameObject extFill = GameObject.CreatePrimitive(PrimitiveType.Quad);
        extFill.name = "Sondurme_Bar_Dolgu";
        Destroy(extFill.GetComponent<Collider>());
        extFill.transform.SetParent(extPivotGO.transform, false);
        extFill.transform.localPosition = new Vector3(0.39f, 0f, 0f);
        extFill.transform.localScale = new Vector3(0.78f, 0.040f, 1f);
        extinguishBarFillRenderer = extFill.GetComponent<Renderer>();
        if (extinguishBarFillRenderer != null)
        {
            extinguishBarFillRenderer.sharedMaterial = CreateUnlitMaterial(new Color(1f, 0.55f, 0.12f, 0.95f), true, true);
        }

        GameObject extTxtGO = new GameObject("Sondurme_Bar_Yazi");
        extTxtGO.transform.SetParent(extinguishBarRoot.transform, false);
        extTxtGO.transform.localPosition = Vector3.zero;
        extinguishBarText = extTxtGO.AddComponent<TextMeshPro>();
        extinguishBarText.rectTransform.sizeDelta = new Vector2(0.76f, 0.05f);
        extinguishBarText.alignment = TextAlignmentOptions.Center;
        extinguishBarText.fontSize = 0.25f;
        extinguishBarText.color = Color.white;
        extinguishBarText.outlineWidth = 0.22f;
        extinguishBarText.outlineColor = new Color32(0, 0, 0, 230);
        MakeTmpAlwaysVisible(extinguishBarText);

        extinguishBarRoot.SetActive(false);
    }

    public void ReportExtinguishProgress(float ratio)
    {
        float clamped = Mathf.Clamp01(ratio);
        lastExtinguishReportTime = Time.time;

        if (extinguishBarRoot != null)
        {
            if (!extinguishBarRoot.activeSelf) extinguishBarRoot.SetActive(true);
            if (extinguishBarPivot != null)
                extinguishBarPivot.localScale = new Vector3(Mathf.Max(0.02f, clamped), 1f, 1f);
            if (extinguishBarFillRenderer != null && extinguishBarFillRenderer.sharedMaterial != null)
            {
                Color c = Color.Lerp(new Color(1f, 0.45f, 0.12f, 0.95f), new Color(0.25f, 0.95f, 0.48f, 0.95f), clamped);
                extinguishBarFillRenderer.sharedMaterial.color = c;
                if (extinguishBarFillRenderer.sharedMaterial.HasProperty("_BaseColor"))
                    extinguishBarFillRenderer.sharedMaterial.SetColor("_BaseColor", c);
            }
            if (extinguishBarText != null)
            {
                int pct = Mathf.Clamp(Mathf.RoundToInt(clamped * 100f), 0, 100);
                extinguishBarText.text = $"Söndürülüyor: %{pct}";
            }
        }
    }

    public void ClearExtinguishProgress()
    {
        lastExtinguishReportTime = -10f;
        if (extinguishBarRoot != null && extinguishBarRoot.activeSelf)
        {
            extinguishBarRoot.SetActive(false);
        }
    }

    private void UpdateExtinguishBarTimeout()
    {
        if (extinguishBarRoot != null && extinguishBarRoot.activeSelf && (Time.time - lastExtinguishReportTime > 0.45f))
        {
            extinguishBarRoot.SetActive(false);
        }
    }

    private void UpdateHealthBarVisual(float hpRatio)
    {
        float clamped = Mathf.Clamp01(hpRatio);
        if (healthBarPivot != null)
        {
            healthBarPivot.localScale = new Vector3(Mathf.Max(0.001f, clamped), 1f, 1f);
        }
        if (healthBarFillRenderer != null && healthBarFillRenderer.sharedMaterial != null)
        {
            Color c = clamped <= 0.30f
                ? new Color(1f, 0.25f, 0.25f, 1f)
                : (clamped <= 0.60f ? new Color(1f, 0.82f, 0.25f, 1f) : new Color(0.28f, 0.92f, 0.45f, 1f));
            healthBarFillRenderer.sharedMaterial.color = c;
            if (healthBarFillRenderer.sharedMaterial.HasProperty("_BaseColor"))
                healthBarFillRenderer.sharedMaterial.SetColor("_BaseColor", c);
        }
    }

    private static Material CreateUnlitMaterial(Color color, bool transparent, bool alwaysOnTop = false)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        Material mat = new Material(sh);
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
            mat.renderQueue = alwaysOnTop ? 3999 : 3000;
        }
        if (alwaysOnTop && mat.HasProperty("_ZTest"))
        {
            mat.SetFloat("_ZTest", (float)CompareFunction.Always);
        }
        return mat;
    }

    private void EnsureEmergencyStrobesAndDirectionSigns()
    {
        // Duvar ve kapıların içine giren eski 3D yön tabelalarını temizle
        GameObject oldExitSign = GameObject.Find("Ana_Kapi_Cikis_Yazisi");
        if (oldExitSign != null) Destroy(oldExitSign);

        GameObject oldSignsRoot = GameObject.Find("Acil_Durum_Yon_Tabelalari");
        if (oldSignsRoot != null) Destroy(oldSignsRoot);

        // Tavan Acil Durum Kırmızı Flaşör Işıkları
        if (emergencyStrobeGroup == null)
        {
            emergencyStrobeGroup = GameObject.Find("Acil_Durum_Flasor_Grubu");
            if (emergencyStrobeGroup == null)
            {
                emergencyStrobeGroup = new GameObject("Acil_Durum_Flasor_Grubu");
                Vector3[] strobePositions = new Vector3[]
                {
                    new Vector3(20.0f, 4.2f, 48.0f),
                    new Vector3(26.0f, 4.2f, 65.0f),
                    new Vector3(10.0f, 4.2f, 68.0f),
                    new Vector3(14.0f, 12.5f, 54.0f)
                };

                Material redBulbMat = CreateUnlitMaterial(new Color(1.0f, 0.12f, 0.08f, 1.0f), false);
                emergencyStrobeLights = new Light[strobePositions.Length];

                for (int i = 0; i < strobePositions.Length; i++)
                {
                    GameObject strobeGO = new GameObject($"Acil_Flasor_{i + 1}");
                    strobeGO.transform.SetParent(emergencyStrobeGroup.transform, false);
                    strobeGO.transform.position = strobePositions[i];

                    GameObject bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    bulb.name = "Kirmizi_Ampul";
                    Destroy(bulb.GetComponent<Collider>());
                    bulb.transform.SetParent(strobeGO.transform, false);
                    bulb.transform.localScale = Vector3.one * 0.28f;
                    var mr = bulb.GetComponent<Renderer>();
                    if (mr != null) mr.sharedMaterial = redBulbMat;

                    Light pt = strobeGO.AddComponent<Light>();
                    pt.type = LightType.Point;
                    pt.color = new Color(1.0f, 0.12f, 0.08f);
                    pt.intensity = 1.0f;
                    pt.range = 16.0f;
                    pt.shadows = LightShadows.None;
                    emergencyStrobeLights[i] = pt;
                }
            }
            else
            {
                emergencyStrobeLights = emergencyStrobeGroup.GetComponentsInChildren<Light>(true);
            }
        }
        emergencyStrobeGroup.SetActive(isGroundFireActive || (isPhase2Active && !isMissionComplete));
    }

    private void SetEmergencyStrobesActive(bool active)
    {
        if (emergencyStrobeGroup != null)
            emergencyStrobeGroup.SetActive(active);
    }

    public void SetMissionStage_GroundFire()
    {
        if (isGameOver || isMissionComplete || isPhase2Active) return;
        isGroundFireActive = true;
        SetEmergencyStrobesActive(true);
        RefreshMissionHud("");
    }

    public void RefreshMissionHud(string liveBanner = null)
    {
        if (isGameOver || isMissionComplete || statusText == null) return;

        if (liveBanner != null)
        {
            activeHudBanner = liveBanner;
        }

        float hpRatio = Mathf.Clamp01(currentHealth / Mathf.Max(1f, maxHealth));
        int hpPct = Mathf.Clamp(Mathf.CeilToInt(hpRatio * 100f), 0, 100);
        UpdateHealthBarVisual(hpRatio);
        string hpColor = hpPct <= 30 ? "#FF5252" : (hpPct <= 60 ? "#FFD54F" : "#4CFF88");

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"<color={hpColor}><b>Can: %{hpPct}</b></color>");
        if (isTakingFireDamage)
        {
            sb.AppendLine("<color=#FF5252>Alevlere çok yakınsın, canın azalıyor!</color>");
        }

        if (isPhase2Active)
        {
            sb.AppendLine("<b>Aktif Görevler</b>");

            if (isWorkerRescued)
                sb.AppendLine("<color=#4CFF88>Üst kat mutfaktaki çalışan kurtarıldı</color>");
            else if (IsUpperFireExtinguished)
                sb.AppendLine("<color=#4CFF88>Mutfak yangını söndü, şimdi çalışanın yanına gidip kurtar</color>");
            else
                sb.AppendLine("Üst kat mutfakta kızgın yağ/sıvı yangını var, söndürüp çalışanı kurtar");

            if (isUsbCollected)
                sb.AppendLine("<color=#4CFF88>Kritik Flash Disk alındı</color>");
            else if (IsOfficeFireExtinguished)
                sb.AppendLine("<color=#4CFF88>Ofis kapısı yangını söndü, şimdi ofisteki Flash Diski al</color>");
            else
                sb.AppendLine("Alt kat ofis kapısında elektrik panosu yangını var, söndürüp Flash Diski al");

            if (isWorkerRescued && isUsbCollected)
                sb.AppendLine("<color=#FFD54F>Ana çıkış kapısından dış bahçeye çık</color>");
        }
        else if (isGroundFireActive)
        {
            sb.AppendLine("<b>Aktif Görev</b>");
            sb.AppendLine("<color=#FF6B6B>Atölyede ahşap ve karton malzemeler tutuştu (katı madde yangını). Tüp etiketine bakıp uygun tüple dibine sık.</color>");
        }

        if (!string.IsNullOrEmpty(activeHudBanner))
        {
            sb.AppendLine(activeHudBanner);
        }

        if (!string.IsNullOrEmpty(lastLookedTubeHint))
        {
            sb.AppendLine($"<size=78%><color=#B3E5FC>{lastLookedTubeHint}</color></size>");
        }

        statusText.text = sb.ToString().TrimEnd();

        if (vrHudText != null)
        {
            lastSyncedText = statusText.text;
            vrHudText.text = lastSyncedText;
        }
    }

    private void OnGroundFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete) return;
        StartPhase2_SmokeAndRescue();
    }

    public void StartPhase2_SmokeAndRescue()
    {
        if (isPhase2Active) return;
        isPhase2Active = true;

        if (indoorSmokeEffect != null)
            indoorSmokeEffect.SetActive(true);

        if (upperFloorFire != null)
            upperFloorFire.gameObject.SetActive(true);

        if (upperPathFires != null)
        {
            foreach (var f in upperPathFires)
            {
                if (f != null && !f.IsExtinguished)
                    f.gameObject.SetActive(true);
            }
        }

        if (officeDoorFire != null && !officeDoorFire.IsExtinguished)
            officeDoorFire.gameObject.SetActive(true);

        if (alarmAudioSource != null && !alarmAudioSource.isPlaying)
        {
            alarmAudioSource.mute = false;
            alarmAudioSource.Play();
        }

        SetEmergencyStrobesActive(true);
        RefreshMissionHud("<color=orange>İki yeni yangın çıktı: Üst katta yağ/sıvı yangını, alt kat ofiste elektrik yangını. Önce hangisine gideceğine karar ver ve uygun tüpü kullan.</color>");
    }

    private void OnUpperPathFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete || isWorkerRescued) return;
        RefreshMissionHud("<color=#4CFF88>Koridor yangını söndürüldü.</color>");
    }

    private void OnUpperFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete) return;

        if (!isWorkerRescued)
            RefreshMissionHud("<color=#4CFF88>Mutfak yangını söndürüldü, şimdi çalışanın yanına gidip kurtar.</color>");
        else
            RefreshMissionHud("<color=#4CFF88>Mutfak yangını söndürüldü.</color>");
    }

    private void OnOfficeFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete) return;
        RefreshMissionHud("<color=#4CFF88>Ofis kapısı elektrik yangını söndürüldü.</color>");
    }

    public void TryRescueWorker()
    {
        if (isGameOver || isMissionComplete || isWorkerRescued) return;

        if (!isPhase2Active)
            StartPhase2_SmokeAndRescue();

        if (requireUpperFireExtinguishedForRescue && upperFloorFire != null && !upperFloorFire.IsExtinguished)
        {
            RefreshMissionHud("<color=yellow>Önce mutfaktaki sıvı ve yağ yangınını uygun tüple dibinden söndür.</color>");
            return;
        }

        isWorkerRescued = true;
        PlayConfirmSound(0.85f, 1.2f);
        SendHapticBoth(0.35f, 0.14f);

        if (trappedWorker != null)
            trappedWorker.MarkRescuedVisuals();

        bool needOfficeFire = officeDoorFire != null && !officeDoorFire.IsExtinguished;
        string banner = needOfficeFire
            ? "<color=#4CFF88>Çalışan kurtarıldı.</color> Şimdi ofis kapısındaki elektrik yangını için uygun tüpü alıp Flash Diski al."
            : "<color=#4CFF88>Çalışan kurtarıldı.</color> Şimdi ofisteki Flash Diski al.";
        RefreshMissionHud(banner);
    }

    public void OnUsbAttemptedToCollect(UsbFlashItem usb)
    {
        if (isGameOver || isMissionComplete || isUsbCollected) return;

        if (!isWorkerRescued)
        {
            TriggerMissionFailed_UsbBeforeHuman();
            return;
        }

        if (officeDoorFire != null && officeDoorFire.gameObject.activeInHierarchy && !officeDoorFire.IsExtinguished)
        {
            RefreshMissionHud("<color=yellow>Önce ofis kapısındaki elektrik panosu yangınını uygun tüple söndür.</color>");
            return;
        }

        isUsbCollected = true;
        PlayConfirmSound(0.85f, 1.2f);
        SendHapticBoth(0.35f, 0.14f);
        if (usb != null)
            usb.MarkCollected();

        RefreshMissionHud("<color=#4CFF88>Flash Disk alındı.</color> Ana çıkış kapısından dış bahçeye çık.");
    }

    private string BuildScorecardSummary(bool isVictory, string failureReason = null)
    {
        float elapsed = Mathf.Max(0f, Time.time - simulationStartTime);
        int mins = Mathf.FloorToInt(elapsed / 60f);
        int secs = Mathf.FloorToInt(elapsed % 60f);

        int tubeScore = isVictory ? Mathf.Max(0, 40 - wrongTubePenaltyCount * 15) : 0;
        int aimScore = isVictory ? Mathf.Max(0, 30 - highAimWarningCount * 5) : 0;
        int rescueScore = isWorkerRescued ? 30 : 0;
        int totalScore = tubeScore + aimScore + rescueScore;

        string grade;
        if (!isVictory) grade = "Başarısız";
        else if (totalScore >= 90) grade = "Mükemmel";
        else if (totalScore >= 75) grade = "Başarılı";
        else if (totalScore >= 60) grade = "Geçer";
        else grade = "Geliştirilmeli";

        string header = isVictory
            ? "<color=#4CFF88><b>Tebrikler, İSG eğitimi tamamlandı</b></color>"
            : "<color=#FF6B6B><b>Görev başarısız</b></color>";

        string failLine = string.IsNullOrEmpty(failureReason)
            ? ""
            : $"\n<size=80%>{failureReason}</size>";

        int hpPct = Mathf.Clamp(Mathf.CeilToInt((currentHealth / Mathf.Max(1f, maxHealth)) * 100f), 0, 100);

        return
            $"{header}{failLine}\n\n" +
            "<b>İSG Performans Karnesi</b>\n" +
            $"Kalan Can: <b>%{hpPct}</b>\n" +
            $"Tahliye Süresi: <b>{mins:00}:{secs:00}</b>\n" +
            $"Doğru Tüp Seçimi: <b>{tubeScore} / 40</b> (Hata: {wrongTubePenaltyCount})\n" +
            $"Yangının Dibine Sıkma: <b>{aimScore} / 30</b> (Uyarı: {highAimWarningCount})\n" +
            $"Önce İnsan Hayatı: <b>{rescueScore} / 30</b>\n" +
            $"<b>Toplam Puan: {totalScore} / 100 ({grade})</b>\n\n" +
            "<color=#FFD54F><size=84%>Tekrar başlatmak için R tuşuna veya VR'da B, X ya da Y tuşuna bas</size></color>";
    }

    private void Play2DExplosion()
    {
        SendHapticBoth(0.85f, 0.35f);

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

    public static void SendHaptic(XRNode node, float amplitude, float duration)
    {
        UnityEngine.XR.InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid) return;

        if (device.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
        {
            device.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), Mathf.Max(0.01f, duration));
        }
    }

    public static void SendHapticBoth(float amplitude, float duration)
    {
        SendHaptic(XRNode.LeftHand, amplitude, duration);
        SendHaptic(XRNode.RightHand, amplitude, duration);
    }

    private void SetupFeedbackAudioSources()
    {
        if (sfxAudioSource == null)
        {
            GameObject sfxGO = new GameObject("ISG_GeriBildirim_Sesi");
            sfxGO.transform.SetParent(transform, false);
            sfxAudioSource = sfxGO.AddComponent<AudioSource>();
            sfxAudioSource.playOnAwake = false;
            sfxAudioSource.loop = false;
            sfxAudioSource.spatialBlend = 0f;
            sfxAudioSource.mute = false;
        }

        if (heartbeatAudioSource == null)
        {
            GameObject hbGO = new GameObject("ISG_Kalp_Atisi_Sesi");
            hbGO.transform.SetParent(transform, false);
            heartbeatAudioSource = hbGO.AddComponent<AudioSource>();
            heartbeatAudioSource.playOnAwake = false;
            heartbeatAudioSource.loop = false;
            heartbeatAudioSource.spatialBlend = 0f;
            heartbeatAudioSource.mute = false;
        }

        if (generatedConfirmClip == null) generatedConfirmClip = CreateConfirmChimeClip();
        if (generatedSparkClip == null) generatedSparkClip = CreateSparkWarningClip();
        if (generatedHeartbeatClip == null) generatedHeartbeatClip = CreateHeartbeatClip();
    }

    public void PlayConfirmSound(float volume = 0.7f, float pitch = 1.0f)
    {
        if (sfxAudioSource == null) SetupFeedbackAudioSources();
        AudioClip clip = confirmAudioClip != null ? confirmAudioClip : generatedConfirmClip;
        if (sfxAudioSource != null && clip != null)
        {
            sfxAudioSource.mute = false;
            sfxAudioSource.pitch = Mathf.Clamp(pitch, 0.7f, 1.6f);
            sfxAudioSource.PlayOneShot(clip, Mathf.Clamp01(volume));
        }
    }

    public void PlayWarningOrSparkSound(bool isElectric)
    {
        if (sfxAudioSource == null) SetupFeedbackAudioSources();
        if (sfxAudioSource != null && generatedSparkClip != null)
        {
            sfxAudioSource.mute = false;
            sfxAudioSource.pitch = isElectric ? 1.15f : 0.78f;
            sfxAudioSource.PlayOneShot(generatedSparkClip, isElectric ? 0.72f : 0.55f);
        }
    }

    private void PlayHeartbeatPulse(float hpRatio)
    {
        float vol = Mathf.Lerp(0.45f, 0.18f, Mathf.Clamp01(hpRatio / 0.35f));
        if (heartbeatAudioSource != null && generatedHeartbeatClip != null)
        {
            heartbeatAudioSource.mute = false;
            heartbeatAudioSource.PlayOneShot(generatedHeartbeatClip, vol);
        }
        SendHapticBoth(Mathf.Lerp(0.14f, 0.07f, Mathf.Clamp01(hpRatio / 0.35f)), 0.08f);
    }

    private static AudioClip CreateConfirmChimeClip()
    {
        const int sampleRate = 22050;
        const float duration = 0.24f;
        int len = Mathf.RoundToInt(sampleRate * duration);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sampleRate;
            float freq = t < 0.09f ? 587.33f : 880.0f;
            float localT = t < 0.09f ? t : (t - 0.09f);
            float env = Mathf.Exp(-localT * 18f) * Mathf.Clamp01(localT * 120f);
            data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.32f;
        }

        AudioClip clip = AudioClip.Create("ISG_ConfirmChime", len, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateSparkWarningClip()
    {
        const int sampleRate = 22050;
        const float duration = 0.28f;
        int len = Mathf.RoundToInt(sampleRate * duration);
        float[] data = new float[len];
        System.Random rng = new System.Random(42);

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sampleRate;
            float env = Mathf.Exp(-t * 10f) * Mathf.Clamp01(t * 150f);
            float noise = ((float)rng.NextDouble() * 2f - 1f) * 0.45f;
            float tone = Mathf.Sign(Mathf.Sin(2f * Mathf.PI * 145f * t)) * 0.25f;
            float highBuzz = Mathf.Sin(2f * Mathf.PI * 690f * t) * 0.2f;
            data[i] = (noise + tone + highBuzz) * env * 0.45f;
        }

        AudioClip clip = AudioClip.Create("ISG_SparkWarn", len, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private static AudioClip CreateHeartbeatClip()
    {
        const int sampleRate = 22050;
        const float duration = 0.38f;
        int len = Mathf.RoundToInt(sampleRate * duration);
        float[] data = new float[len];

        for (int i = 0; i < len; i++)
        {
            float t = (float)i / sampleRate;
            float s = 0f;
            if (t < 0.12f)
            {
                float env1 = Mathf.Exp(-t * 28f) * Mathf.Clamp01(t * 85f);
                s += Mathf.Sin(2f * Mathf.PI * 54f * t) * env1 * 0.85f;
            }
            if (t >= 0.15f && t < 0.30f)
            {
                float dt = t - 0.15f;
                float env2 = Mathf.Exp(-dt * 32f) * Mathf.Clamp01(dt * 95f);
                s += Mathf.Sin(2f * Mathf.PI * 42f * dt) * env2 * 0.60f;
            }
            data[i] = Mathf.Clamp(s, -1f, 1f);
        }

        AudioClip clip = AudioClip.Create("ISG_Heartbeat", len, 1, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    private void SetupDamageVignetteOverlay()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Transform existing = cam.transform.Find("VR_Hasar_Vinyeti");
        GameObject vigGO = existing != null ? existing.gameObject : GameObject.CreatePrimitive(PrimitiveType.Quad);
        vigGO.name = "VR_Hasar_Vinyeti";
        Collider col = vigGO.GetComponent<Collider>();
        if (col != null) Destroy(col);
        vigGO.transform.SetParent(cam.transform, false);
        vigGO.transform.localPosition = new Vector3(0f, 0f, 0.28f);
        vigGO.transform.localRotation = Quaternion.identity;
        vigGO.transform.localScale = new Vector3(0.95f, 0.72f, 1f);

        Texture2D tex = CreateRealisticVignetteTexture(128);
        vignetteMaterial = CreateUnlitTexturedMaterial(tex, new Color(1f, 1f, 1f, 0f), true, 3990);

        vignetteRenderer = vigGO.GetComponent<Renderer>();
        if (vignetteRenderer != null)
        {
            vignetteRenderer.sharedMaterial = vignetteMaterial;
            vignetteRenderer.enabled = false;
        }
    }

    private static Texture2D CreateRealisticVignetteTexture(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float half = (size - 1) * 0.5f;

        Color innerRed = new Color(0.58f, 0.04f, 0.02f, 1f);
        Color outerCrimson = new Color(0.38f, 0.01f, 0.01f, 1f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float nx = (x - half) / half;
                float ny = (y - half) / half;
                float r = Mathf.Sqrt(nx * nx + ny * ny);
                float angle = Mathf.Atan2(ny, nx);
                float organic = 0.04f * Mathf.Sin(angle * 7f) + 0.025f * Mathf.Cos(angle * 13f);

                float t = Mathf.Clamp01((r + organic - 0.48f) / 0.52f);
                float smooth = t * t * (3f - 2f * t);
                float alpha = Mathf.Pow(smooth, 1.35f);

                Color c = Color.Lerp(innerRed, outerCrimson, t);
                c.a = r <= 0.44f ? 0f : alpha;
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();
        return tex;
    }

    private static Material CreateUnlitTexturedMaterial(Texture2D tex, Color color, bool alwaysOnTop, int renderQueue)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Transparent");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        Material mat = new Material(sh);
        if (tex != null)
        {
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
        }
        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
        if (alwaysOnTop && mat.HasProperty("_ZTest"))
            mat.SetFloat("_ZTest", (float)CompareFunction.Always);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = renderQueue;
        return mat;
    }

    private void UpdateDamageVignetteAndHeartbeat()
    {
        if (vignetteRenderer == null || vignetteMaterial == null) return;

        float hpRatio = Mathf.Clamp01(currentHealth / Mathf.Max(1f, maxHealth));
        float targetAlpha = 0f;

        if (!isGameOver && !isMissionComplete)
        {
            if (isTakingFireDamage)
            {
                targetAlpha = Mathf.Lerp(0.30f, 0.52f, 0.5f + 0.5f * Mathf.Sin(Time.time * 7.5f));
                if (Time.time >= nextDamageHapticTime)
                {
                    nextDamageHapticTime = Time.time + 0.18f;
                    SendHapticBoth(0.22f, 0.12f);
                }
            }

            if (hpRatio <= 0.35f)
            {
                float period = Mathf.Lerp(0.65f, 1.0f, hpRatio / 0.35f);
                heartbeatTimer += Time.deltaTime;
                if (heartbeatTimer >= period)
                {
                    heartbeatTimer = 0f;
                    PlayHeartbeatPulse(hpRatio);
                }

                float tBeat = heartbeatTimer / Mathf.Max(0.1f, period);
                float beatVal = 0f;
                if (tBeat < 0.12f) beatVal = 1.0f;
                else if (tBeat >= 0.16f && tBeat < 0.28f) beatVal = 0.65f;

                float pulseAlpha = Mathf.Lerp(0.08f, 0.24f, beatVal);
                targetAlpha = Mathf.Max(targetAlpha, pulseAlpha);
            }
            else
            {
                heartbeatTimer = 0f;
            }
        }

        vignetteAlpha = Mathf.MoveTowards(vignetteAlpha, targetAlpha, Time.deltaTime * 2.8f);
        if (vignetteAlpha < 0.005f)
        {
            if (vignetteRenderer.enabled) vignetteRenderer.enabled = false;
        }
        else
        {
            if (!vignetteRenderer.enabled) vignetteRenderer.enabled = true;
            Color c = new Color(1f, 1f, 1f, vignetteAlpha);
            vignetteMaterial.color = c;
            if (vignetteMaterial.HasProperty("_BaseColor"))
                vignetteMaterial.SetColor("_BaseColor", c);
        }
    }

    private Vector3 ComputeSafeSpot(Vector3 origin, Vector3 flatDir, float preferredDist, float worldY)
    {
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 0.001f) flatDir = Vector3.forward;
        flatDir.Normalize();

        float safeDist = preferredDist;
        Vector3 rayOrigin = new Vector3(origin.x, worldY, origin.z);
        RaycastHit[] hits = Physics.RaycastAll(rayOrigin, flatDir, preferredDist + 0.45f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider col = hits[i].collider;
            if (col == null) continue;
            string n = col.name.ToLowerInvariant();
            if (col.CompareTag("Player") || col.GetComponentInParent<CharacterController>() != null || n.Contains("xr origin"))
                continue;

            if (hits[i].distance < safeDist + 0.4f)
            {
                safeDist = Mathf.Max(1.35f, hits[i].distance - 0.45f);
            }
        }

        Vector3 result = origin + flatDir * safeDist;
        result.y = worldY;
        return result;
    }

    private void SetupControlsBoardAtStart()
    {
        if (GameObject.Find("ISG_Tuslar_Panosu") != null) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 origin = cam.transform.position;
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);

        Vector3 dirToBoard = (fwd * 2.55f + right * 1.15f).normalized;
        Vector3 boardPos = ComputeSafeSpot(origin, dirToBoard, 2.75f, origin.y - 0.05f);

        GameObject board = new GameObject("ISG_Tuslar_Panosu");
        board.transform.position = boardPos;
        Vector3 lookDir = boardPos - new Vector3(origin.x, boardPos.y, origin.z);
        if (lookDir.sqrMagnitude > 0.001f)
            board.transform.rotation = Quaternion.LookRotation(lookDir);

        GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Quad);
        frame.name = "Pano_Cerceve";
        Destroy(frame.GetComponent<Collider>());
        frame.transform.SetParent(board.transform, false);
        frame.transform.localPosition = new Vector3(0f, 0f, 0.02f);
        frame.transform.localScale = new Vector3(1.30f, 0.82f, 1f);
        Renderer fr = frame.GetComponent<Renderer>();
        if (fr != null) fr.sharedMaterial = CreateUnlitMaterial(new Color(0.25f, 0.65f, 0.92f, 0.88f), true);

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "Pano_ArkaPlan";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(board.transform, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.012f);
        bg.transform.localScale = new Vector3(1.24f, 0.76f, 1f);
        Renderer br = bg.GetComponent<Renderer>();
        if (br != null) br.sharedMaterial = CreateUnlitMaterial(new Color(0.05f, 0.08f, 0.13f, 0.92f), true);

        GameObject textGO = new GameObject("Pano_Yazi");
        textGO.transform.SetParent(board.transform, false);
        textGO.transform.localPosition = Vector3.zero;
        TextMeshPro tmp = textGO.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(1.16f, 0.70f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 0.52f;
        tmp.enableWordWrapping = true;
        tmp.color = Color.white;
        tmp.outlineWidth = 0.16f;
        tmp.outlineColor = new Color32(0, 0, 0, 220);
        tmp.sortingOrder = 5;
        tmp.text =
            "<b><color=#4FC3F7>KONTROL TUŞLARI</color></b>\n" +
            "<size=76%>Sol Joystick: Yürü  |  Sağ Joystick: Etrafa Bak\n" +
            "A Tuşu: Zıpla\n" +
            "B / Grip / X: Tüp veya Kutu Al - Değiştir\n" +
            "Sağ Tetik: Köpük Sık\n" +
            "Y Tuşu: Tüpleri Sıfırla\n" +
            "Oyun Sonu Tekrar: B, X, Y veya Klavye R</size>";
    }

    private void SetupStartFloatingGuideAndArrows()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 origin = cam.transform.position;
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);

        // 1) Başlangıçta havada süzülen görev yazısı
        if (startFloatingGuideGO == null)
        {
            Vector3 guideDir = (fwd * 2.9f - right * 0.45f).normalized;
            Vector3 guidePos = ComputeSafeSpot(origin, guideDir, 2.95f, origin.y + 0.55f);

            startFloatingGuideGO = new GameObject("Baslangic_Gorev_Yazisi");
            startFloatingGuideGO.transform.position = guidePos;
            Vector3 look = guidePos - new Vector3(origin.x, guidePos.y, origin.z);
            if (look.sqrMagnitude > 0.001f)
                startFloatingGuideGO.transform.rotation = Quaternion.LookRotation(look);

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "Baslangic_Gorev_ArkaPlan";
            Destroy(bg.GetComponent<Collider>());
            bg.transform.SetParent(startFloatingGuideGO.transform, false);
            bg.transform.localPosition = new Vector3(0f, 0f, 0.015f);
            bg.transform.localScale = new Vector3(1.55f, 0.56f, 1f);
            Renderer r = bg.GetComponent<Renderer>();
            if (r != null) r.sharedMaterial = CreateUnlitMaterial(new Color(0.04f, 0.11f, 0.08f, 0.80f), true, true);

            GameObject txtGO = new GameObject("Baslangic_Gorev_Yazi");
            txtGO.transform.SetParent(startFloatingGuideGO.transform, false);
            startFloatingGuideText = txtGO.AddComponent<TextMeshPro>();
            startFloatingGuideText.rectTransform.sizeDelta = new Vector2(1.45f, 0.50f);
            startFloatingGuideText.alignment = TextAlignmentOptions.Center;
            startFloatingGuideText.fontSize = 0.50f;
            startFloatingGuideText.enableWordWrapping = true;
            startFloatingGuideText.color = Color.white;
            startFloatingGuideText.outlineWidth = 0.2f;
            startFloatingGuideText.outlineColor = new Color32(0, 0, 0, 230);
            MakeTmpAlwaysVisible(startFloatingGuideText);
        }

        // 2) Kutuların / Mavi kutunun üstünde yüzen 3D ok ve mesafe yazısı
        if (worldGoalMarkerGO == null)
        {
            worldGoalMarkerGO = new GameObject("Hedef_Oda_Isaretcisi");

            GameObject arrowObj = Create3DArrowObject("Hedef_3D_Ok", new Color(0.25f, 0.96f, 0.48f, 1f), out worldGoalArrowRenderer);
            arrowObj.transform.SetParent(worldGoalMarkerGO.transform, false);
            arrowObj.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // Ucu aşağı bakar
            arrowObj.transform.localScale = Vector3.one * 0.42f;

            GameObject labelObj = new GameObject("Hedef_Mesafe_Yazisi");
            labelObj.transform.SetParent(worldGoalMarkerGO.transform, false);
            labelObj.transform.localPosition = new Vector3(0f, 0.65f, 0f);
            worldGoalText = labelObj.AddComponent<TextMeshPro>();
            worldGoalText.rectTransform.sizeDelta = new Vector2(2.6f, 0.8f);
            worldGoalText.alignment = TextAlignmentOptions.Center;
            worldGoalText.fontSize = 1.15f;
            worldGoalText.enableWordWrapping = true;
            worldGoalText.color = Color.white;
            worldGoalText.outlineWidth = 0.22f;
            worldGoalText.outlineColor = new Color32(0, 0, 0, 230);
            MakeTmpAlwaysVisible(worldGoalText);
        }

        // 3) Kamera üst-önünde zarif pusula oku
        if (hudCompassArrowGO == null)
        {
            hudCompassArrowGO = Create3DArrowObject("HUD_Pusula_Oku", new Color(0.25f, 0.96f, 0.48f, 1f), out hudCompassArrowRenderer);
            hudCompassArrowGO.transform.SetParent(cam.transform, false);
            hudCompassArrowGO.transform.localPosition = new Vector3(0f, 0.24f, 1.25f);
            hudCompassArrowGO.transform.localScale = Vector3.one * 0.085f;
        }
    }

    private void UpdateGuidesAndCompass()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        bool hideAll = isGameOver || isMissionComplete;

        // 1) Başlangıç havadaki görev yazısı
        if (startFloatingGuideGO != null)
        {
            bool showStartGuide = !hideAll && !isGroundFireActive && !isPhase2Active;
            if (startFloatingGuideGO.activeSelf != showStartGuide)
                startFloatingGuideGO.SetActive(showStartGuide);

            if (showStartGuide)
            {
                Vector3 look = startFloatingGuideGO.transform.position - cam.transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > 0.001f)
                    startFloatingGuideGO.transform.rotation = Quaternion.LookRotation(look);

                if (startFloatingGuideText != null && MissionTrigger.ActiveInstance != null)
                {
                    int cnt = MissionTrigger.ActiveInstance.CollectedCount;
                    int tot = MissionTrigger.ActiveInstance.totalRequiredBarrels;
                    if (MissionTrigger.ActiveInstance.IsReadyForExplosion)
                    {
                        startFloatingGuideText.text =
                            $"<b><color=#FFD54F>GÖREV: 3. KUTUYU AL</color></b>\n" +
                            $"Diğer odaya dönerek 3. kutuyu almaya git ({cnt} / {tot})";
                    }
                    else
                    {
                        startFloatingGuideText.text =
                            $"<b><color=#4CFF88>GÖREV: KUTULARI TAŞI</color></b>\n" +
                            $"Depodaki tüpleri (kutuları) mavi kutuya taşı ({cnt} / {tot})\n" +
                            $"<size=78%>Yeşil yön okunu takip et — Almak için B, Grip veya X</size>";
                    }
                }
            }
        }

        // 2) Hedef konumu & renk seçimi (2. aşamada çalışan/USB bitmeden öncelik ipucu vermez)
        bool hasWorldTarget = false;
        Vector3 worldTargetPos = Vector3.zero;
        float worldHeightOffset = 1.9f;
        string worldLabel = "";
        Color markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
        float compassMinDist = 2.4f;
        bool showCompass = false;

        if (!hideAll)
        {
            if (!isGroundFireActive && !isPhase2Active && MissionTrigger.ActiveInstance != null)
            {
                if (MissionTrigger.IsHoldingMissionBox)
                {
                    worldTargetPos = MissionTrigger.ActiveInstance.GetBlueBoxWorldPosition();
                    worldHeightOffset = 1.45f;
                    markerColor = new Color(0.28f, 0.82f, 1.0f, 1f);
                    float dist = Vector3.Distance(cam.transform.position, worldTargetPos);
                    worldLabel = $"<b><color=#4FC3F7>MAVİ KUTU - BURAYA BIRAK</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > compassMinDist;
                }
                else if (MissionTrigger.ActiveInstance.TryGetNearestUndeliveredBoxPosition(cam.transform.position, out Vector3 boxPos))
                {
                    worldTargetPos = boxPos;
                    worldHeightOffset = 1.9f;
                    markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
                    float dist = Vector3.Distance(cam.transform.position, worldTargetPos);
                    worldLabel = $"<b><color=#4CFF88>KUTULAR BURADA</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > compassMinDist;
                }
            }
            else if (isGroundFireActive && !isPhase2Active && groundFloorFire != null && !groundFloorFire.IsExtinguished)
            {
                worldTargetPos = groundFloorFire.transform.position;
                float dist = Vector3.Distance(cam.transform.position, worldTargetPos);
                markerColor = new Color(1.0f, 0.45f, 0.15f, 1f);
                showCompass = dist > 4.5f;
            }
            else if (isPhase2Active && isWorkerRescued && isUsbCollected)
            {
                worldTargetPos = mainDoorWorldCenter;
                worldHeightOffset = 2.3f;
                markerColor = new Color(1.0f, 0.85f, 0.2f, 1f);
                float dist = Vector3.Distance(cam.transform.position, worldTargetPos);
                worldLabel = $"<b><color=#FFD54F>ÇIKIŞ KAPISI</color></b>\n{Mathf.RoundToInt(dist)} m";
                hasWorldTarget = true;
                showCompass = dist > 3.0f;
            }
        }

        if (worldGoalMarkerGO != null)
        {
            if (worldGoalMarkerGO.activeSelf != hasWorldTarget)
                worldGoalMarkerGO.SetActive(hasWorldTarget);

            if (hasWorldTarget)
            {
                float bob = Mathf.Sin(Time.time * 3.0f) * 0.12f;
                worldGoalMarkerGO.transform.position = worldTargetPos + Vector3.up * (worldHeightOffset + bob);
                SetRendererTint(worldGoalArrowRenderer, markerColor);
                if (worldGoalText != null)
                {
                    worldGoalText.text = worldLabel;
                    Vector3 txtLook = worldGoalText.transform.position - cam.transform.position;
                    if (txtLook.sqrMagnitude > 0.001f)
                        worldGoalText.transform.rotation = Quaternion.LookRotation(txtLook);
                }
            }
        }

        if (hudCompassArrowGO != null)
        {
            if (hudCompassArrowGO.activeSelf != showCompass)
                hudCompassArrowGO.SetActive(showCompass);

            if (showCompass)
            {
                SetRendererTint(hudCompassArrowRenderer, markerColor);
                Vector3 toTarget = worldTargetPos - cam.transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.001f)
                {
                    hudCompassArrowGO.transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                }
            }
        }
    }

    private static void SetRendererTint(Renderer r, Color color)
    {
        if (r == null || r.sharedMaterial == null) return;
        r.sharedMaterial.color = color;
        if (r.sharedMaterial.HasProperty("_BaseColor"))
            r.sharedMaterial.SetColor("_BaseColor", color);
    }

    private static GameObject Create3DArrowObject(string name, Color color, out Renderer arrowRenderer)
    {
        GameObject go = new GameObject(name);
        MeshFilter mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = GetOrCreate3DArrowMesh();
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        Material mat = CreateUnlitMaterial(color, false, true);
        if (mat.HasProperty("_ZTest")) mat.SetFloat("_ZTest", (float)CompareFunction.Always);
        mat.renderQueue = 3998;
        mr.sharedMaterial = mat;
        arrowRenderer = mr;
        return go;
    }

    private static Mesh GetOrCreate3DArrowMesh()
    {
        if (cachedArrowMesh != null) return cachedArrowMesh;

        Mesh m = new Mesh();
        m.name = "ISG_3DArrow";

        // +Z yönüne bakan temiz 3D ok prizması (üst/alt kaplı)
        Vector3[] v = new Vector3[]
        {
            // Üst yüzey (y = +0.16)
            new Vector3(-0.22f,  0.16f, -1.0f),  // 0: kuyruk sol üst
            new Vector3( 0.22f,  0.16f, -1.0f),  // 1: kuyruk sağ üst
            new Vector3( 0.22f,  0.16f,  0.05f), // 2: boyun sağ üst
            new Vector3( 0.62f,  0.16f,  0.05f), // 3: kanat sağ üst
            new Vector3( 0.00f,  0.16f,  1.0f),  // 4: uç üst
            new Vector3(-0.62f,  0.16f,  0.05f), // 5: kanat sol üst
            new Vector3(-0.22f,  0.16f,  0.05f), // 6: boyun sol üst

            // Alt yüzey (y = -0.16)
            new Vector3(-0.22f, -0.16f, -1.0f),  // 7
            new Vector3( 0.22f, -0.16f, -1.0f),  // 8
            new Vector3( 0.22f, -0.16f,  0.05f), // 9
            new Vector3( 0.62f, -0.16f,  0.05f), // 10
            new Vector3( 0.00f, -0.16f,  1.0f),  // 11
            new Vector3(-0.62f, -0.16f,  0.05f), // 12
            new Vector3(-0.22f, -0.16f,  0.05f)  // 13
        };

        List<int> tris = new List<int>
        {
            // Üst yüz (saat yönü = +Y normal)
            0, 6, 2,  0, 2, 1,
            5, 4, 3,
            // Alt yüz (-Y normal)
            7, 9, 13, 7, 8, 9,
            12, 10, 11
        };

        // Yan duvarlar (0..6 alt 7..13)
        for (int i = 0; i < 7; i++)
        {
            int next = (i + 1) % 7;
            int topA = i;
            int topB = next;
            int botA = i + 7;
            int botB = next + 7;
            tris.Add(topA); tris.Add(topB); tris.Add(botB);
            tris.Add(topA); tris.Add(botB); tris.Add(botA);
        }

        m.vertices = v;
        m.triangles = tris.ToArray();
        m.RecalculateNormals();
        m.RecalculateBounds();
        cachedArrowMesh = m;
        return cachedArrowMesh;
    }

    public void TriggerMissionFailed_BurnedByFire()
    {
        if (isGameOver || isMissionComplete) return;
        isGameOver = true;
        isTakingFireDamage = false;

        Play2DExplosion();

        string scorecard = BuildScorecardSummary(false, "Alevlerin içinde kaldığın için canın tükendi.");
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(scorecard, new Color(0.45f, 0.05f, 0.05f, 0.92f));
    }

    public void TriggerMissionFailed_WrongTube(string headline, string scientificDetail, ExtinguishableFire sourceFire)
    {
        if (isGameOver || isMissionComplete) return;
        isGameOver = true;

        Play2DExplosion();

        if (sourceFire != null)
        {
            sourceFire.gameObject.SetActive(true);
            sourceFire.transform.localScale *= 3.0f;
        }

        string scorecard = BuildScorecardSummary(false, $"<b>{headline}</b>\n{scientificDetail}");
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(scorecard, new Color(0.45f, 0.05f, 0.05f, 0.92f));
    }

    private void TriggerMissionFailed_UsbBeforeHuman()
    {
        isGameOver = true;

        Play2DExplosion();

        if (upperFloorFire != null)
        {
            upperFloorFire.gameObject.SetActive(true);
            upperFloorFire.transform.localScale *= 3.0f;
        }

        string scorecard = BuildScorecardSummary(
            false,
            "Önce insan hayatı gelir.\nÜst kattaki çalışanı kurtarmadan Flash Diski almaya çalıştığın için üst katta patlama oldu."
        );
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(scorecard, new Color(0.45f, 0.05f, 0.05f, 0.92f));
    }

    public void OnPlayerReachedCourtyard()
    {
        if (isGameOver || isMissionComplete) return;

        if (groundFloorFire != null && groundFloorFire.IsExtinguished && !isPhase2Active)
        {
            StartPhase2_SmokeAndRescue();
            return;
        }

        if (!isPhase2Active) return;

        if (!isWorkerRescued || !isUsbCollected)
        {
            RefreshMissionHud("<color=orange>Henüz tamamlanmamış görevler var, tüm görevleri bitirmeden çıkamazsın.</color>");
            return;
        }

        isMissionComplete = true;
        SetEmergencyStrobesActive(false);

        if (indoorSmokeEffect != null)
            indoorSmokeEffect.SetActive(false);

        if (alarmAudioSource != null && alarmAudioSource.isPlaying)
            alarmAudioSource.Stop();

        if (victoryAudioSource != null)
        {
            victoryAudioSource.spatialBlend = 0f;
            victoryAudioSource.volume = 1f;
            victoryAudioSource.mute = false;
            victoryAudioSource.Play();
        }

        string scorecard = BuildScorecardSummary(true);
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(scorecard, new Color(0.05f, 0.30f, 0.14f, 0.92f));
    }

    private void ShowVrEndPanel(string message, Color bgColor)
    {
        endPanelShownTime = Time.time;

        if (vrHudText != null)
            vrHudText.gameObject.SetActive(false);

        Camera cam = Camera.main;
        if (cam == null) return;

        if (endResultPanel != null) Destroy(endResultPanel);

        endResultPanel = new GameObject("VR_Oyun_Bitis_Tabelasi");
        endResultPanel.transform.SetParent(cam.transform, false);
        endResultPanel.transform.localPosition = new Vector3(0f, 0.04f, 1.35f);
        endResultPanel.transform.localRotation = Quaternion.identity;

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "Bitis_ArkaPlan";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(endResultPanel.transform, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.02f);
        bg.transform.localScale = new Vector3(1.28f, 0.78f, 1f);

        Renderer r = bg.GetComponent<Renderer>();
        if (r != null)
        {
            r.sharedMaterial = CreateUnlitMaterial(bgColor, true, true);
        }

        GameObject textGO = new GameObject("Bitis_Yazi");
        textGO.transform.SetParent(endResultPanel.transform, false);
        textGO.transform.localPosition = Vector3.zero;
        var tmp = textGO.AddComponent<TextMeshPro>();
        tmp.rectTransform.sizeDelta = new Vector2(1.18f, 0.70f);
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontSize = 0.42f;
        tmp.enableWordWrapping = true;
        tmp.color = Color.white;
        MakeTmpAlwaysVisible(tmp);
        tmp.text = message;
    }
}
