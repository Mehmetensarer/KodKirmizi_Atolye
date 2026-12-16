using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Comfort;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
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
    [Tooltip("Oyuncu yürüme hızı (1.5x hızlandırılmış değer: 5.7)")]
    public float playerMoveSpeed = 5.7f;

    [Tooltip("İşaretliyse VR kameranın üst kısmında durum yazılarını gösteren takipçi bilgi ekranı oluşturur.")]
    public bool enableVrHeadsetHud = true;

    [Header("Durum Takibi (Salt Okunur)")]
    [SerializeField] private bool isGroundFireActive = false;
    [SerializeField] private bool isPhase2Active = false;
    [SerializeField] private bool isWorkerRescued = false;
    [SerializeField] private bool isUsbCollected = false;
    [SerializeField] private bool isGameOver = false;
    [SerializeField] private bool isMissionComplete = false;

    public bool IsEvacuationActive =>
        isGroundFireActive ||
        isPhase2Active ||
        (groundFloorFire != null && groundFloorFire.gameObject.activeInHierarchy && !groundFloorFire.IsExtinguished);
    public bool IsPhase2Active => isPhase2Active;
    public bool IsWorkerRescued => isWorkerRescued;
    public bool IsUsbCollected => isUsbCollected;
    public bool IsGameOver => isGameOver;
    public bool IsMissionComplete => isMissionComplete;
    public float CurrentHealth => currentHealth;
    public bool IsUpperFireExtinguished => AreAllUpperFiresExtinguished;
    public bool IsOfficeFireExtinguished => officeDoorFire == null || officeDoorFire.IsExtinguished;

    public bool AreAllUpperFiresExtinguished
    {
        get
        {
            GetUpperFiresProgress(out int ext, out int tot);
            return tot == 0 || ext >= tot;
        }
    }

    public void GetUpperFiresProgress(out int extinguishedCount, out int totalCount)
    {
        extinguishedCount = 0;
        totalCount = 0;

        if (upperPathFires != null)
        {
            for (int i = 0; i < upperPathFires.Length; i++)
            {
                ExtinguishableFire f = upperPathFires[i];
                if (f == null) continue;
                totalCount++;
                if (f.IsExtinguished) extinguishedCount++;
            }
        }

        if (upperFloorFire != null)
        {
            totalCount++;
            if (upperFloorFire.IsExtinguished) extinguishedCount++;
        }
    }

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
    private static bool IsStandaloneMobileVr => Application.isMobilePlatform && !Application.isEditor;

    private const string PrefKeyBestEvacTime = "KK_BestEvacTimeSeconds";
    private const string PrefKeyBestIsgScore = "KK_BestIsgScore";

    private bool smoothTurnComfortActive = false;
    private bool isSystemPaused = false;
    private bool prevLeftYForRestart = false;
    private float vrTurnToggleHoldTimer = 0f;
    private bool vrTurnToggleConsumed = false;
    private bool recordsEvaluatedThisRun = false;
    private bool isNewBestTimeThisRun = false;
    private bool isNewBestScoreThisRun = false;
    private float savedBestEvacTime = -1f;
    private int savedBestIsgScore = 0;
    private readonly RaycastHit[] courtyardRayBuffer = new RaycastHit[16];
    private readonly List<FactoryWorkerNpc> ambientWorkers = new List<FactoryWorkerNpc>();
    public IReadOnlyList<FactoryWorkerNpc> GetAmbientWorkers() => ambientWorkers;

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

        ConfigureQuestStandalonePerformance();
        requireUpperFireExtinguishedForRescue = true;
        currentHealth = maxHealth;
        FixLegacyEventSystemConflict();
        ConfigureVrLocomotion();
        ApplyBoardTextAndWhiteTone();
        EnsureVrExtinguisherSetup();
        EnsurePhase2FiresAndExitSetup();
    }

    private void ConfigureQuestStandalonePerformance()
    {
        if (!IsStandaloneMobileVr) return;

        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 72;
        Screen.sleepTimeout = SleepTimeout.NeverSleep;

        try
        {
            List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetInstances(displays);
            for (int i = 0; i < displays.Count; i++)
            {
                XRDisplaySubsystem disp = displays[i];
                if (disp == null) continue;
                PropertyInfo fovProp = disp.GetType().GetProperty("foveatedRenderingLevel", BindingFlags.Instance | BindingFlags.Public);
                if (fovProp != null && fovProp.CanWrite && fovProp.PropertyType == typeof(float))
                {
                    fovProp.SetValue(disp, 0.5f);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[ISGGameManager] Foveated rendering ayarlanırken uyarı: " + ex.Message);
        }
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
        if (IsStandaloneMobileVr)
        {
            if (!isSystemPaused)
            {
                AudioListener.pause = false;
                AudioListener.volume = 1.0f;
            }
            return;
        }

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
        if (playerMoveSpeed < 5.5f)
            playerMoveSpeed = 5.7f;

        foreach (var moveProvider in FindObjectsOfType<ContinuousMoveProvider>(true))
        {
            moveProvider.moveSpeed = playerMoveSpeed;
        }

        foreach (var jumpProvider in FindObjectsOfType<JumpProvider>(true))
        {
            jumpProvider.unlimitedInAirJumps = false;
            jumpProvider.inAirJumpCount = 0;
        }

        foreach (var snapTurn in FindObjectsOfType<SnapTurnProvider>(true))
        {
            snapTurn.turnAmount = 30f;
            snapTurn.debounceTime = 0.32f;
            snapTurn.enableTurnAround = false;
            snapTurn.enabled = true;
        }

        foreach (var contTurn in FindObjectsOfType<ContinuousTurnProvider>(true))
        {
            contTurn.turnSpeed = 50f;
            contTurn.enableTurnAround = false;
        }

#pragma warning disable CS0618
        foreach (var legacyMove in FindObjectsOfType<UnityEngine.XR.Interaction.Toolkit.ContinuousMoveProviderBase>(true))
        {
            legacyMove.moveSpeed = playerMoveSpeed;
        }

        foreach (var legacySnap in FindObjectsOfType<UnityEngine.XR.Interaction.Toolkit.SnapTurnProviderBase>(true))
        {
            legacySnap.turnAmount = 30f;
            legacySnap.debounceTime = 0.32f;
            legacySnap.enableTurnAround = false;
        }
#pragma warning restore CS0618

        DisableThumbstickAnchorControl();
        ApplyVrComfortSettings();
    }

    public void ApplyVrComfortSettings()
    {
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        foreach (MonoBehaviour mb in FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            if (!mb.GetType().Name.Contains("ControllerInputActionManager"))
                continue;

            Type t = mb.GetType();
            PropertyInfo prop = t.GetProperty("smoothTurnEnabled", flags);
            if (prop != null && prop.PropertyType == typeof(bool) && prop.CanWrite)
            {
                prop.SetValue(mb, smoothTurnComfortActive);
            }
            else
            {
                FieldInfo field = t.GetField("m_SmoothTurnEnabled", flags);
                if (field != null && field.FieldType == typeof(bool))
                    field.SetValue(mb, smoothTurnComfortActive);
            }
        }

        foreach (TunnelingVignetteController vignette in FindObjectsOfType<TunnelingVignetteController>(true))
        {
            if (vignette == null) continue;
            vignette.gameObject.SetActive(true);
            vignette.enabled = true;

            if (vignette.defaultParameters != null)
            {
                vignette.defaultParameters.apertureSize = 0.80f;
                vignette.defaultParameters.featheringEffect = 0.38f;
                vignette.defaultParameters.easeInTime = 0.20f;
                vignette.defaultParameters.easeOutTime = 0.25f;
            }

            if (vignette.locomotionVignetteProviders != null)
            {
                for (int i = 0; i < vignette.locomotionVignetteProviders.Count; i++)
                {
                    if (vignette.locomotionVignetteProviders[i] != null)
                        vignette.locomotionVignetteProviders[i].overrideDefaultParameters = false;
                }
            }
        }
    }

    public void ToggleTurnComfortMode()
    {
        smoothTurnComfortActive = !smoothTurnComfortActive;
        ApplyVrComfortSettings();
        RefreshMissionHud(smoothTurnComfortActive
            ? "Dönüş modu: Yavaş Pürüzsüz Dönüş (50°/sn)"
            : "Dönüş modu: Konforlu 30° Kademeli Dönüş");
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
        ConfigureVrLocomotion();
        SetupFeedbackAudioSources();
        SetupDamageVignetteOverlay();
        SetupControlsBoardAtStart();
        SetupStartFloatingGuideAndArrows();
        SpawnAmbientFactoryWorkers();
        SetupFactoryFunFeatures();

        // Quest Link açıldığında Windows'ta Unity ses çıkışını Oculus Virtual Audio Device'a bağla
        if (!IsStandaloneMobileVr)
        {
            ForceRebindVrAudioOutput();
            Invoke(nameof(ForceRebindVrAudioOutput), 1.5f);
            Invoke(nameof(ForceRebindVrAudioOutput), 4.0f);
        }

        RefreshMissionHud();
    }

    private void Update()
    {
        if (isSystemPaused) return;

        CheckRestartInput();
        CheckVrAudioRebindTriggers();

        if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame)
        {
            ToggleTurnComfortMode();
        }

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
            int hitCount = Physics.RaycastNonAlloc(camPos, Vector3.down, courtyardRayBuffer, 6.0f, ~0, QueryTriggerInteraction.Ignore);
            float closestDist = float.MaxValue;
            GameObject closestFloor = null;
            for (int i = 0; i < hitCount; i++)
            {
                Collider col = courtyardRayBuffer[i].collider;
                if (col == null) continue;
                if (col.CompareTag("Player") || col.GetComponentInParent<CharacterController>() != null) continue;
                string colName = col.name.ToLowerInvariant();
                if (colName.Contains("camera") || colName.Contains("xr origin") || colName.Contains("player") || colName.Contains("hand") || colName.Contains("controller"))
                    continue;

                if (courtyardRayBuffer[i].distance < closestDist)
                {
                    closestDist = courtyardRayBuffer[i].distance;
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
        if (IsStandaloneMobileVr) return;
        SyncSpectatorCamera(false);
    }

    private void CheckVrAudioRebindTriggers()
    {
        if (IsStandaloneMobileVr) return;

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
        if (IsStandaloneMobileVr)
        {
            GameObject existingMob = GameObject.Find("PC_Izleyici_Kamerasi");
            if (existingMob != null) existingMob.SetActive(false);
            return;
        }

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
        if (IsStandaloneMobileVr) return;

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

    private void OnApplicationPause(bool pauseStatus)
    {
        if (!IsStandaloneMobileVr) return;
        UpdateSystemPauseState(pauseStatus);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!IsStandaloneMobileVr) return;
        UpdateSystemPauseState(!hasFocus);
    }

    private void UpdateSystemPauseState(bool paused)
    {
        if (isSystemPaused == paused) return;
        isSystemPaused = paused;
        Time.timeScale = paused ? 0f : 1f;
        AudioListener.pause = paused;
    }

    public void RestartSimulation()
    {
        isSystemPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        FoamSprayer.ResetStaticRuntimeState();
        SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void CheckRestartInput()
    {
        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            RestartSimulation();
            return;
        }

        UnityEngine.XR.InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        UnityEngine.XR.InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool rightA = rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool aVal) && aVal;
        bool rightB = rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool bVal) && bVal;
        bool leftX = leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xVal) && xVal;
        bool leftY = leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool yVal) && yVal;

        // Oyunun her aşamasında Sol Y tuşuna basıldığında anında baştan başlat
        if (Time.timeSinceLevelLoad > 0.75f && leftY && !prevLeftYForRestart)
        {
            prevLeftYForRestart = leftY;
            SendHapticBoth(0.45f, 0.12f);
            RestartSimulation();
            return;
        }
        prevLeftYForRestart = leftY;

        if ((isGameOver || isMissionComplete) && (Time.time - endPanelShownTime > 0.8f))
        {
            if (rightB || leftX)
            {
                RestartSimulation();
                return;
            }
        }

        if (!isGameOver && !isMissionComplete)
        {
            // Kablosuz VR dönüş konfor modu değiştirme: Sol X + Sağ A 1.5 saniye basılı tut
            if (leftX && rightA)
            {
                if (!vrTurnToggleConsumed)
                {
                    vrTurnToggleHoldTimer += Time.unscaledDeltaTime;
                    if (vrTurnToggleHoldTimer >= 1.5f)
                    {
                        vrTurnToggleConsumed = true;
                        ToggleTurnComfortMode();
                        SendHapticBoth(0.35f, 0.10f);
                    }
                }
            }
            else
            {
                vrTurnToggleHoldTimer = 0f;
                vrTurnToggleConsumed = false;
            }
        }
    }

    private void OnDestroy()
    {
        isSystemPaused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;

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
            existing.localPosition = new Vector3(0f, 0.25f, 1.28f);
            existing.localRotation = Quaternion.Euler(-8f, 0f, 0f);
            vrHudText = existing.GetComponent<TextMeshPro>();
            MakeTmpAlwaysVisible(vrHudText);
            return;
        }

        GameObject hudGO = new GameObject("VR_Gozluk_Durum_Yazisi");
        hudGO.transform.SetParent(cam.transform, false);
        hudGO.transform.localPosition = new Vector3(0f, 0.25f, 1.28f);
        hudGO.transform.localRotation = Quaternion.Euler(-8f, 0f, 0f);

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "Gorev_HUD_ArkaPlan";
        Destroy(bg.GetComponent<Collider>());
        bg.transform.SetParent(hudGO.transform, false);
        bg.transform.localPosition = new Vector3(0f, 0f, 0.015f);
        bg.transform.localScale = new Vector3(1.12f, 0.30f, 1f);

        Renderer r = bg.GetComponent<Renderer>();
        if (r != null)
        {
            r.sharedMaterial = CreateUnlitMaterial(new Color(0.05f, 0.08f, 0.14f, 0.72f), true, true);
        }

        vrHudText = hudGO.AddComponent<TextMeshPro>();
        vrHudText.rectTransform.sizeDelta = new Vector2(1.06f, 0.25f);
        vrHudText.alignment = TextAlignmentOptions.Center;
        vrHudText.fontSize = 0.27f;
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
        // 1) Can Barı (HUD üst iç kenarında)
        GameObject hpRoot = new GameObject("Can_Bar_Root");
        hpRoot.transform.SetParent(hudParent, false);
        hpRoot.transform.localPosition = new Vector3(0f, 0.132f, -0.004f);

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

        // 2) Yangın Söndürme İlerleme Çubuğu (HUD hemen altında, sıkarken açılır)
        extinguishBarRoot = new GameObject("Sondurme_Bar_Root");
        extinguishBarRoot.transform.SetParent(hudParent, false);
        extinguishBarRoot.transform.localPosition = new Vector3(0f, -0.185f, -0.005f);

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
        return RuntimeShaderProvider.CreateUnlitMaterial(color, transparent, alwaysOnTop);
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

    private void TriggerAmbientWorkersEvacuation()
    {
        for (int i = 0; i < ambientWorkers.Count; i++)
        {
            if (ambientWorkers[i] != null)
                ambientWorkers[i].StartEvacuation();
        }
    }

    public void SetMissionStage_GroundFire()
    {
        if (isGameOver || isMissionComplete || isPhase2Active) return;
        isGroundFireActive = true;
        TriggerAmbientWorkersEvacuation();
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
            if (!AreAllUpperFiresExtinguished)
            {
                GetUpperFiresProgress(out int ext, out int tot);
                sb.AppendLine($"<b>Adım 4:</b> Üst kattaki sıvı/yağ yangınlarını söndür ({ext} / {tot})");
                sb.AppendLine("<color=#FFD54F>3 yangın da sönmeden çalışan kurtarılamaz</color>");
            }
            else if (!isWorkerRescued)
            {
                sb.AppendLine("<color=#4CFF88><b>Adım 5:</b> Üst kat temiz! Mahsur kalan çalışanı kurtar</color>");
            }
            else if (!IsOfficeFireExtinguished)
            {
                sb.AppendLine("<b>Adım 6:</b> Alt kat ofis kapısı elektrik yangınını söndür");
            }
            else if (!isUsbCollected)
            {
                sb.AppendLine("<color=#4CFF88><b>Adım 7:</b> Ofis masasındaki Flash Diski al</color>");
            }
            else
            {
                sb.AppendLine("<color=#FFD54F><b>Adım 8:</b> Ana çıkış kapısından dış bahçeye çık</color>");
            }
        }
        else if (isGroundFireActive)
        {
            sb.AppendLine("<b>Adım 3:</b> Atölyede katı madde yangını çıktı");
            sb.AppendLine("<color=#FF6B6B>Uygun tüpü al ve alevin dibine sık</color>");
        }
        else if (MissionTrigger.ActiveInstance != null)
        {
            int cnt = MissionTrigger.ActiveInstance.CollectedCount;
            int tot = MissionTrigger.ActiveInstance.totalRequiredBarrels;
            if (MissionTrigger.ActiveInstance.IsReadyForExplosion)
            {
                sb.AppendLine("<color=#FFD54F><b>Adım 2:</b> 3. kutu için diğer odaya geç</color>");
            }
            else if (MissionTrigger.IsHoldingMissionBox)
            {
                sb.AppendLine($"<color=#4FC3F7><b>Adım 1:</b> Elindeki kutuyu mavi kutuya götür ({cnt} / {tot})</color>");
            }
            else
            {
                sb.AppendLine($"<b>Adım 1:</b> Depodaki kutuyu al, mavi kutuya taşı ({cnt} / {tot})");
            }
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
        TriggerAmbientWorkersEvacuation();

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
        RefreshMissionHud("<color=orange>Üst katta 3 sıvı/yağ yangını çıktı! Önce hepsini söndür, sonra çalışanı kurtar.</color>");
    }

    private void OnUpperPathFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete || isWorkerRescued) return;
        NotifyUpperFireExtinguishedProgress();
    }

    private void OnUpperFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete) return;
        if (!isWorkerRescued)
            NotifyUpperFireExtinguishedProgress();
        else
            RefreshMissionHud("<color=#4CFF88>Mutfak yangını söndürüldü.</color>");
    }

    private void NotifyUpperFireExtinguishedProgress()
    {
        GetUpperFiresProgress(out int ext, out int tot);
        if (AreAllUpperFiresExtinguished)
            RefreshMissionHud("<color=#4CFF88>Üst kattaki 3 yangın da söndü! Şimdi çalışanı kurtar.</color>");
        else
            RefreshMissionHud($"<color=#4CFF88>Yangın söndü ({ext} / {tot}). Kalan üst kat yangınını söndür.</color>");
    }

    private void OnOfficeFireExtinguished(ExtinguishableFire fire)
    {
        if (isGameOver || isMissionComplete) return;
        RefreshMissionHud("<color=#4CFF88>Ofis kapısı elektrik yangını söndü! Şimdi Flash Diski al.</color>");
    }

    public void TryRescueWorker()
    {
        if (isGameOver || isMissionComplete || isWorkerRescued) return;

        if (!isPhase2Active)
            StartPhase2_SmokeAndRescue();

        if (requireUpperFireExtinguishedForRescue && !AreAllUpperFiresExtinguished)
        {
            GetUpperFiresProgress(out int ext, out int tot);
            RefreshMissionHud($"<color=yellow>Önce üst kattaki tüm yangınları söndür ({ext} / {tot}).</color>");
            return;
        }

        isWorkerRescued = true;
        PlayConfirmSound(0.85f, 1.2f);
        SendHapticBoth(0.35f, 0.14f);

        if (trappedWorker != null)
            trappedWorker.MarkRescuedVisuals();

        bool needOfficeFire = officeDoorFire != null && !officeDoorFire.IsExtinguished;
        string banner = needOfficeFire
            ? "<color=#4CFF88>Çalışan kurtarıldı!</color> Şimdi alt kat ofis kapısı elektrik yangınını söndür."
            : "<color=#4CFF88>Çalışan kurtarıldı!</color> Şimdi ofisteki Flash Diski al.";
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

    private static string FormatMinutesSeconds(float seconds)
    {
        int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(seconds));
        return $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
    }

    private void EvaluateAndSaveRecords(bool isVictory, float elapsedSeconds, int totalIsgScore)
    {
        if (recordsEvaluatedThisRun)
            return;

        recordsEvaluatedThisRun = true;
        isNewBestTimeThisRun = false;
        isNewBestScoreThisRun = false;

        savedBestEvacTime = PlayerPrefs.GetFloat(PrefKeyBestEvacTime, -1f);
        savedBestIsgScore = Mathf.Max(0, PlayerPrefs.GetInt(PrefKeyBestIsgScore, 0));

        bool changed = false;

        if (isVictory && totalIsgScore > savedBestIsgScore)
        {
            savedBestIsgScore = totalIsgScore;
            PlayerPrefs.SetInt(PrefKeyBestIsgScore, savedBestIsgScore);
            isNewBestScoreThisRun = true;
            changed = true;
        }

        if (isVictory && elapsedSeconds > 0.1f && (savedBestEvacTime < 0f || elapsedSeconds < savedBestEvacTime))
        {
            savedBestEvacTime = elapsedSeconds;
            PlayerPrefs.SetFloat(PrefKeyBestEvacTime, savedBestEvacTime);
            isNewBestTimeThisRun = true;
            changed = true;
        }

        if (changed)
            PlayerPrefs.Save();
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

        EvaluateAndSaveRecords(isVictory, elapsed, totalScore);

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

        int baskets = FactoryFunManager.BasketsMadeCount;
        int basketPts = FactoryFunManager.BasketballScore;
        int bestBasketPts = FactoryFunManager.BestBasketballScore;
        int bestBaskets = FactoryFunManager.BestBasketsMadeCount;
        string timeBadge = isNewBestTimeThisRun ? " <color=#FFD54F>★ YENİ REKOR!</color>" : "";
        string scoreBadge = isNewBestScoreThisRun ? " <color=#FFD54F>★ YENİ REKOR!</color>" : "";
        string basketBadge = FactoryFunManager.HasNewBasketRecordThisRun ? " <color=#FFD54F>★ YENİ REKOR!</color>" : "";
        string bestTimeStr = savedBestEvacTime >= 0f ? FormatMinutesSeconds(savedBestEvacTime) : "--:--";
        int hpPct = Mathf.Clamp(Mathf.CeilToInt((currentHealth / Mathf.Max(1f, maxHealth)) * 100f), 0, 100);
        string usbText = isUsbCollected ? "<color=#4CFF88>Alındı</color>" : "<color=#FF8A80>Alınmadı</color>";

        return
            $"{header}{failLine}\n\n" +
            "<b>İSG Performans Karnesi</b>\n" +
            $"Kalan Can: <b>%{hpPct}</b>  |  Tahliye Süresi: <b>{mins:00}:{secs:00}</b>{timeBadge}\n" +
            $"Doğru Tüp Seçimi: <b>{tubeScore} / 40</b> (Hata: {wrongTubePenaltyCount})\n" +
            $"Yangının Dibine Sıkma: <b>{aimScore} / 30</b> (Uyarı: {highAimWarningCount})\n" +
            $"Önce İnsan Hayatı: <b>{rescueScore} / 30</b>  |  Flash Disk: <b>{usbText}</b>\n" +
            $"Atılan Basket: <color=#FFB74D><b>{baskets} adet</b> ({basketPts} puan)</color>{basketBadge}\n" +
            $"<b>Toplam İSG Puanı: {totalScore} / 100 ({grade})</b>{scoreBadge}\n" +
            $"<color=#4FC3F7><size=86%>Kayıtlı Rekorlar — Süre: <b>{bestTimeStr}</b>  |  İSG: <b>{savedBestIsgScore}/100</b>  |  Basket: <b>{bestBasketPts}p ({bestBaskets} adet)</b></size></color>\n\n" +
            "<color=#FFD54F><size=84%>Tekrar başlatmak için Y, B, X veya klavye R tuşuna bas</size></color>";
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
        return RuntimeShaderProvider.CreateUnlitTexturedMaterial(tex, color, alwaysOnTop, renderQueue);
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
            "<size=74%>Sol Joystick: Yürü  |  Sağ Joystick: Etrafa Bak\n" +
            "A Tuşu: Zıpla  |  Sağ Tetik: Köpük Sık\n" +
            "B / Grip / X: Al - Değiştir - Yere Bırak\n" +
            "Y Tuşu: Oyunu Baştan Başlat  |  X+A (1.5sn): Dönüş Modu\n" +
            "Oyun Sonu Tekrar: Y, B, X veya Klavye R</size>";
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

        // 3) Kamera önü zarif pusula oku (daha aşağıda konumlandırılır)
        if (hudCompassArrowGO == null)
        {
            hudCompassArrowGO = Create3DArrowObject("HUD_Pusula_Oku", new Color(0.25f, 0.96f, 0.48f, 1f), out hudCompassArrowRenderer);
            hudCompassArrowGO.transform.SetParent(cam.transform, false);
            hudCompassArrowGO.transform.localPosition = new Vector3(0f, 0.06f, 1.25f);
            hudCompassArrowGO.transform.localScale = Vector3.one * 0.085f;
        }
    }

    private void SetupFactoryFunFeatures()
    {
        try
        {
            if (FactoryFunManager.Instance != null)
            {
                FactoryFunManager.Instance.EnsureInitialized();
                return;
            }

            GameObject funGO = GameObject.Find("Fabrika_Eglence_Sistemi");
            if (funGO == null)
            {
                funGO = new GameObject("Fabrika_Eglence_Sistemi");
            }
            FactoryFunManager mgr = funGO.GetComponent<FactoryFunManager>();
            if (mgr == null)
            {
                mgr = funGO.AddComponent<FactoryFunManager>();
            }
            mgr.EnsureInitialized();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[ISGGameManager] Eklenti eğlence sistemleri kurulurken uyarı: " + ex.Message);
        }
    }

    private void SpawnAmbientFactoryWorkers()
    {
        if (GameObject.Find("Fabrika_Gezen_Calisanlar") != null) return;

        GameObject wallCorridor = GameObject.Find("Wall Corridor");
        if (wallCorridor != null)
            mainDoorWorldCenter = wallCorridor.transform.TransformPoint(new Vector3(0.05f, 1.5f, 3.0f));

        Vector3 door = mainDoorWorldCenter;
        Vector3 doorInside = new Vector3(door.x + 2.45f, 0f, door.z);
        Vector3 doorOutside = new Vector3(door.x - 1.05f, 0f, door.z);

        Vector3[] fireRoomExit = new Vector3[]
        {
            new Vector3(23.85f, 0f, 50.8f),
            new Vector3(23.85f, 0f, 55.2f)
        };
        Vector3[] extinguisherRoomExit = new Vector3[]
        {
            new Vector3(35.85f, 0f, 50.8f),
            new Vector3(35.85f, 0f, 55.5f)
        };

        ambientWorkers.Clear();
        GameObject root = new GameObject("Fabrika_Gezen_Calisanlar");
        var specs = new (string name, Vector3 pos, float radius, Color suit, Color helmet, int seed, Vector3[] evacRoute, Vector3[] roomExit)[]
        {
            (
                "Fabrika_Calisan_1",
                new Vector3(9.5f, 0.05f, 67.8f),
                5.0f,
                new Color(0.15f, 0.36f, 0.68f),
                new Color(1.0f, 0.80f, 0.05f),
                101,
                new Vector3[] { doorInside, doorOutside, new Vector3(-4.2f, 0f, 65.0f) },
                null
            ),
            (
                "Fabrika_Calisan_2",
                new Vector3(20.5f, 0.05f, 65.5f),
                5.5f,
                new Color(0.28f, 0.31f, 0.36f),
                new Color(0.95f, 0.96f, 0.98f),
                202,
                new Vector3[] { new Vector3(12.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-6.2f, 0f, 68.2f) },
                null
            ),
            (
                "Fabrika_Calisan_3",
                new Vector3(27.5f, 0.05f, 65.5f),
                5.5f,
                new Color(0.16f, 0.45f, 0.32f),
                new Color(1.0f, 0.80f, 0.05f),
                303,
                new Vector3[] { new Vector3(20.5f, 0f, door.z - 0.4f), new Vector3(11.0f, 0f, door.z), doorInside, doorOutside, new Vector3(-8.8f, 0f, 66.5f) },
                null
            ),
            (
                "Fabrika_Calisan_4",
                new Vector3(19.0f, 0.05f, 44.5f),
                3.2f,
                new Color(0.14f, 0.22f, 0.44f),
                new Color(0.96f, 0.46f, 0.12f),
                404,
                new Vector3[]
                {
                    new Vector3(23.4f, 0f, 44.8f),
                    new Vector3(23.85f, 0f, 51.0f),
                    new Vector3(23.85f, 0f, 55.2f),
                    new Vector3(24.0f, 0f, 66.5f),
                    new Vector3(12.5f, 0f, door.z),
                    doorInside,
                    doorOutside,
                    new Vector3(-5.2f, 0f, 71.2f)
                },
                fireRoomExit
            ),
            (
                "Fabrika_Calisan_5",
                new Vector3(31.5f, 0.05f, 46.5f),
                4.2f,
                new Color(0.20f, 0.42f, 0.62f),
                new Color(0.95f, 0.96f, 0.98f),
                505,
                new Vector3[]
                {
                    new Vector3(35.85f, 0f, 50.8f),
                    new Vector3(35.85f, 0f, 55.5f),
                    new Vector3(35.5f, 0f, 65.5f),
                    new Vector3(22.0f, 0f, door.z - 0.4f),
                    new Vector3(11.5f, 0f, door.z),
                    doorInside,
                    doorOutside,
                    new Vector3(-11.2f, 0f, 69.5f)
                },
                extinguisherRoomExit
            ),
            (
                "Fabrika_Calisan_6",
                new Vector3(12.8f, 0.05f, 60.5f),
                4.5f,
                new Color(0.55f, 0.24f, 0.18f),
                new Color(1.0f, 0.80f, 0.05f),
                606,
                new Vector3[] { new Vector3(11.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-7.4f, 0f, 73.5f) },
                null
            ),
            (
                "Fabrika_Calisan_7",
                new Vector3(24.2f, 0.05f, 61.5f),
                4.5f,
                new Color(0.22f, 0.48f, 0.56f),
                new Color(0.95f, 0.96f, 0.98f),
                707,
                new Vector3[] { new Vector3(20.0f, 0f, door.z), new Vector3(11.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-9.8f, 0f, 72.5f) },
                null
            ),
            (
                "Fabrika_Calisan_8",
                new Vector3(32.5f, 0.05f, 61.5f),
                4.5f,
                new Color(0.24f, 0.38f, 0.22f),
                new Color(0.96f, 0.46f, 0.12f),
                808,
                new Vector3[] { new Vector3(28.0f, 0f, door.z), new Vector3(15.0f, 0f, door.z), doorInside, doorOutside, new Vector3(-11.8f, 0f, 65.5f) },
                null
            ),
            (
                "Fabrika_Calisan_9",
                new Vector3(32.5f, 0.05f, 68.5f),
                4.5f,
                new Color(0.32f, 0.25f, 0.52f),
                new Color(1.0f, 0.80f, 0.05f),
                909,
                new Vector3[] { new Vector3(22.0f, 0f, door.z), new Vector3(11.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-4.0f, 0f, 74.8f) },
                null
            ),
            (
                "Fabrika_Calisan_10",
                new Vector3(24.5f, 0.05f, 74.0f),
                4.2f,
                new Color(0.18f, 0.34f, 0.48f),
                new Color(0.95f, 0.96f, 0.98f),
                1010,
                new Vector3[] { new Vector3(24.5f, 0f, door.z), new Vector3(12.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-7.0f, 0f, 64.5f) },
                null
            ),
            (
                "Fabrika_Calisan_11",
                new Vector3(32.0f, 0.05f, 76.5f),
                4.2f,
                new Color(0.45f, 0.32f, 0.16f),
                new Color(1.0f, 0.80f, 0.05f),
                1111,
                new Vector3[] { new Vector3(30.0f, 0f, door.z), new Vector3(14.5f, 0f, door.z), doorInside, doorOutside, new Vector3(-10.5f, 0f, 75.5f) },
                null
            ),
            (
                "Fabrika_Calisan_12",
                new Vector3(22.8f, 0.05f, 43.2f),
                3.0f,
                new Color(0.16f, 0.38f, 0.42f),
                new Color(0.96f, 0.46f, 0.12f),
                1212,
                new Vector3[]
                {
                    new Vector3(23.85f, 0f, 50.8f),
                    new Vector3(23.85f, 0f, 55.2f),
                    new Vector3(24.0f, 0f, 66.5f),
                    new Vector3(12.5f, 0f, door.z),
                    doorInside,
                    doorOutside,
                    new Vector3(-12.2f, 0f, 72.2f)
                },
                fireRoomExit
            )
        };

        string[] workerLabels = new string[]
        {
            "Ahmet — Bakım",
            "Mehmet — Üretim",
            "Ayşe — Kalite",
            "Fatma — Depo",
            "Emre — Elektrik",
            "Zeynep — Lojistik",
            "Burak — Operatör",
            "Elif — İSG Uzmanı",
            "Can — Teknisyen",
            "Selin — Planlama",
            "Murat — Usta",
            "Deniz — Kontrol"
        };

        bool evacuateNow = IsEvacuationActive;
        for (int i = 0; i < specs.Length; i++)
        {
            GameObject npcGO = new GameObject(specs[i].name);
            npcGO.transform.SetParent(root.transform, false);
            FactoryWorkerNpc npc = npcGO.AddComponent<FactoryWorkerNpc>();
            npc.Initialize(
                specs[i].pos,
                specs[i].radius,
                specs[i].suit,
                specs[i].helmet,
                specs[i].seed,
                specs[i].evacRoute,
                door,
                specs[i].roomExit,
                workerLabels[i % workerLabels.Length]);
            ambientWorkers.Add(npc);

            if (evacuateNow)
                npc.StartEvacuation();
        }
    }

    public bool IsPointInsideActiveFire(Vector3 pos, float radius)
    {
        if (IsInsideFireRadius(groundFloorFire, pos, radius)) return true;
        if (IsInsideFireRadius(upperFloorFire, pos, radius)) return true;
        if (IsInsideFireRadius(officeDoorFire, pos, radius)) return true;
        if (upperPathFires != null)
        {
            for (int i = 0; i < upperPathFires.Length; i++)
            {
                if (IsInsideFireRadius(upperPathFires[i], pos, radius))
                    return true;
            }
        }
        return false;
    }

    private static bool IsInsideFireRadius(ExtinguishableFire fire, Vector3 pos, float radius)
    {
        if (fire == null || fire.IsExtinguished || !fire.gameObject.activeInHierarchy)
            return false;

        Vector3 basePos = fire.transform.position;
        Vector3 flameMidPos = basePos + Vector3.up * 0.65f;
        float rSq = radius * radius;
        return (pos - basePos).sqrMagnitude <= rSq || (pos - flameMidPos).sqrMagnitude <= rSq;
    }

    public bool IsNearAnyActiveFire(Vector3 pos, float radius, out Vector3 awayDir)
    {
        awayDir = Vector3.zero;
        float bestDist = float.MaxValue;
        bool near = false;

        CheckFireRepulsion(groundFloorFire, pos, radius, ref bestDist, ref awayDir, ref near);
        CheckFireRepulsion(upperFloorFire, pos, radius, ref bestDist, ref awayDir, ref near);
        CheckFireRepulsion(officeDoorFire, pos, radius, ref bestDist, ref awayDir, ref near);
        if (upperPathFires != null)
        {
            for (int i = 0; i < upperPathFires.Length; i++)
            {
                CheckFireRepulsion(upperPathFires[i], pos, radius, ref bestDist, ref awayDir, ref near);
            }
        }
        return near;
    }

    private static void CheckFireRepulsion(ExtinguishableFire fire, Vector3 pos, float radius, ref float bestDist, ref Vector3 awayDir, ref bool near)
    {
        if (fire == null || fire.IsExtinguished || !fire.gameObject.activeInHierarchy) return;
        if (Mathf.Abs(pos.y - fire.transform.position.y) > 2.5f) return;

        Vector3 diff = new Vector3(pos.x - fire.transform.position.x, 0f, pos.z - fire.transform.position.z);
        float dist = diff.magnitude;
        if (dist <= radius && dist < bestDist)
        {
            bestDist = dist;
            awayDir = diff.sqrMagnitude > 0.001f ? diff.normalized : Vector3.forward;
            near = true;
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
                            $"<b><color=#FFD54F>ADIM 2: 3. KUTUYA GİT</color></b>\n" +
                            $"Diğer odaya giderek 3. kutuyu almaya git ({cnt} / {tot})";
                    }
                    else
                    {
                        startFloatingGuideText.text =
                            $"<b><color=#4CFF88>ADIM 1: KUTULARI TAŞI</color></b>\n" +
                            $"Depodaki kutuyu mavi kutuya taşı ({cnt} / {tot})\n" +
                            $"<size=78%>Almak / Bırakmak için B, Grip veya X</size>";
                    }
                }
            }
        }

        // 2) Her adımda aktif görev hedefi & ok rengi
        bool hasWorldTarget = false;
        Vector3 worldTargetPos = Vector3.zero;
        float worldHeightOffset = 1.15f;
        string worldLabel = "";
        Color markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
        bool showCompass = false;

        if (!hideAll)
        {
            Vector3 camPos = cam.transform.position;

            if (!isGroundFireActive && !isPhase2Active && MissionTrigger.ActiveInstance != null)
            {
                if (MissionTrigger.IsHoldingMissionBox)
                {
                    worldTargetPos = MissionTrigger.ActiveInstance.GetBlueBoxWorldPosition();
                    worldHeightOffset = 0.95f;
                    markerColor = new Color(0.28f, 0.82f, 1.0f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#4FC3F7>MAVİ KUTU</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 1.9f;
                }
                else if (MissionTrigger.ActiveInstance.IsReadyForExplosion &&
                         MissionTrigger.ActiveInstance.TryGetNearestUndeliveredBoxPosition(camPos, out Vector3 thirdBoxPos))
                {
                    worldTargetPos = thirdBoxPos;
                    worldHeightOffset = 1.15f;
                    markerColor = new Color(1.0f, 0.82f, 0.22f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#FFD54F>3. KUTUYA GİT</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 1.9f;
                }
                else if (MissionTrigger.ActiveInstance.TryGetNearestUndeliveredBoxPosition(camPos, out Vector3 boxPos))
                {
                    worldTargetPos = boxPos;
                    worldHeightOffset = 1.15f;
                    markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#4CFF88>KUTUYU AL</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 1.9f;
                }
            }
            else if (isGroundFireActive && !isPhase2Active)
            {
                if (FoamSprayer.CurrentlyEquipped == null && TryFindNearestTubePosition(camPos, out Vector3 tubePos))
                {
                    worldTargetPos = tubePos;
                    worldHeightOffset = 1.35f;
                    markerColor = new Color(0.35f, 0.85f, 1.0f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#4FC3F7>TÜP AL</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 1.9f;
                }
                else if (groundFloorFire != null && !groundFloorFire.IsExtinguished)
                {
                    worldTargetPos = groundFloorFire.transform.position;
                    worldHeightOffset = 1.35f;
                    markerColor = new Color(1.0f, 0.45f, 0.15f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#FF8A65>ATÖLYE YANGINI</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 2.2f;
                }
            }
            else if (isPhase2Active)
            {
                if (!AreAllUpperFiresExtinguished)
                {
                    if (FoamSprayer.CurrentlyEquipped == null && TryFindNearestTubePosition(camPos, out Vector3 tubePos))
                    {
                        worldTargetPos = tubePos;
                        worldHeightOffset = 1.35f;
                        markerColor = new Color(0.35f, 0.85f, 1.0f, 1f);
                        float dist = Vector3.Distance(camPos, worldTargetPos);
                        worldLabel = $"<b><color=#4FC3F7>TÜP AL</color></b>\n{Mathf.RoundToInt(dist)} m";
                        hasWorldTarget = true;
                        showCompass = dist > 1.9f;
                    }
                    else if (TryFindNearestActiveUpperFirePosition(camPos, out Vector3 upperFirePos))
                    {
                        GetUpperFiresProgress(out int ext, out int tot);
                        worldTargetPos = upperFirePos;
                        worldHeightOffset = 1.35f;
                        markerColor = new Color(1.0f, 0.65f, 0.18f, 1f);
                        float dist = Vector3.Distance(camPos, worldTargetPos);
                        worldLabel = $"<b><color=#FFD54F>ÜST KAT YANGINI ({ext}/{tot})</color></b>\n{Mathf.RoundToInt(dist)} m";
                        hasWorldTarget = true;
                        showCompass = dist > 2.2f;
                    }
                }
                else if (!isWorkerRescued && trappedWorker != null)
                {
                    worldTargetPos = trappedWorker.transform.position;
                    worldHeightOffset = 1.85f;
                    markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#4CFF88>ÇALIŞANI KURTAR</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 2.0f;
                }
                else if (!IsOfficeFireExtinguished && officeDoorFire != null)
                {
                    if (FoamSprayer.CurrentlyEquipped == null && TryFindNearestTubePosition(camPos, out Vector3 tubePos))
                    {
                        worldTargetPos = tubePos;
                        worldHeightOffset = 1.35f;
                        markerColor = new Color(0.35f, 0.85f, 1.0f, 1f);
                        float dist = Vector3.Distance(camPos, worldTargetPos);
                        worldLabel = $"<b><color=#4FC3F7>TÜP AL</color></b>\n{Mathf.RoundToInt(dist)} m";
                        hasWorldTarget = true;
                        showCompass = dist > 1.9f;
                    }
                    else
                    {
                        worldTargetPos = officeDoorFire.transform.position;
                        worldHeightOffset = 1.35f;
                        markerColor = new Color(0.35f, 0.82f, 1.0f, 1f);
                        float dist = Vector3.Distance(camPos, worldTargetPos);
                        worldLabel = $"<b><color=#80D8FF>ELEKTRİK YANGINI</color></b>\n{Mathf.RoundToInt(dist)} m";
                        hasWorldTarget = true;
                        showCompass = dist > 2.2f;
                    }
                }
                else if (!isUsbCollected && usbFlashItem != null)
                {
                    worldTargetPos = usbFlashItem.transform.position;
                    worldHeightOffset = 0.85f;
                    markerColor = new Color(0.25f, 0.96f, 0.48f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#4CFF88>FLASH DİSK</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 1.9f;
                }
                else if (isWorkerRescued && isUsbCollected)
                {
                    worldTargetPos = mainDoorWorldCenter;
                    worldHeightOffset = 1.55f;
                    markerColor = new Color(1.0f, 0.85f, 0.2f, 1f);
                    float dist = Vector3.Distance(camPos, worldTargetPos);
                    worldLabel = $"<b><color=#FFD54F>ÇIKIŞ KAPISI</color></b>\n{Mathf.RoundToInt(dist)} m";
                    hasWorldTarget = true;
                    showCompass = dist > 2.5f;
                }
            }
        }

        float blink = Mathf.Lerp(0.25f, 1.0f, 0.5f + 0.5f * Mathf.Sin(Time.time * 6.5f));
        Color animatedColor = new Color(markerColor.r, markerColor.g, markerColor.b, blink);
        float pulseScale = Mathf.Lerp(0.92f, 1.08f, blink);

        if (worldGoalMarkerGO != null)
        {
            if (worldGoalMarkerGO.activeSelf != hasWorldTarget)
                worldGoalMarkerGO.SetActive(hasWorldTarget);

            if (hasWorldTarget)
            {
                float bob = Mathf.Sin(Time.time * 3.0f) * 0.09f;
                worldGoalMarkerGO.transform.position = worldTargetPos + Vector3.up * (worldHeightOffset + bob);
                SetRendererTint(worldGoalArrowRenderer, animatedColor);
                if (worldGoalArrowRenderer != null)
                {
                    worldGoalArrowRenderer.transform.localScale = Vector3.one * (0.42f * pulseScale);
                }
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
                SetRendererTint(hudCompassArrowRenderer, animatedColor);
                hudCompassArrowGO.transform.localScale = Vector3.one * (0.085f * pulseScale);
                Vector3 toTarget = worldTargetPos - cam.transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.001f)
                {
                    hudCompassArrowGO.transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                }
            }
        }
    }

    private static bool TryFindNearestTubePosition(Vector3 fromPos, out Vector3 tubePos)
    {
        tubePos = Vector3.zero;
        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < FoamSprayer.AllSprayers.Count; i++)
        {
            FoamSprayer s = FoamSprayer.AllSprayers[i];
            if (s == null || s == FoamSprayer.CurrentlyEquipped || !s.gameObject.activeInHierarchy)
                continue;

            Vector3 p = s.GetWorldPosition();
            float d = Vector3.Distance(fromPos, p);
            if (d < bestDist)
            {
                bestDist = d;
                tubePos = p;
                found = true;
            }
        }
        return found;
    }

    private bool TryFindNearestActiveUpperFirePosition(Vector3 fromPos, out Vector3 firePos)
    {
        firePos = Vector3.zero;
        float bestDist = float.MaxValue;
        bool found = false;

        if (upperPathFires != null)
        {
            for (int i = 0; i < upperPathFires.Length; i++)
            {
                ExtinguishableFire f = upperPathFires[i];
                if (f == null || f.IsExtinguished || !f.gameObject.activeInHierarchy)
                    continue;
                float d = Vector3.Distance(fromPos, f.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    firePos = f.transform.position;
                    found = true;
                }
            }
        }

        if (upperFloorFire != null && !upperFloorFire.IsExtinguished && upperFloorFire.gameObject.activeInHierarchy)
        {
            float d = Vector3.Distance(fromPos, upperFloorFire.transform.position);
            if (d < bestDist)
            {
                bestDist = d;
                firePos = upperFloorFire.transform.position;
                found = true;
            }
        }

        return found;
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
        Material mat = CreateUnlitMaterial(color, true, true);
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

    private void ReleaseAllHeldItems()
    {
        FoamSprayer.StopAndReleaseAllHeld();
        MissionTrigger.ReleaseCurrentlyHeldMissionBox();
        FactoryBasketball.ReleaseCurrentlyHeld();
    }

    public void TriggerMissionFailed_BurnedByFire()
    {
        if (isGameOver || isMissionComplete) return;
        isGameOver = true;
        isTakingFireDamage = false;

        ReleaseAllHeldItems();
        Play2DExplosion();

        string reason = "Alevlerin içinde kaldığın için canın tükendi.";
        string scorecard = BuildScorecardSummary(false, reason);
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(false, reason);
    }

    public void TriggerMissionFailed_WrongTube(string headline, string scientificDetail, ExtinguishableFire sourceFire)
    {
        if (isGameOver || isMissionComplete) return;
        isGameOver = true;

        ReleaseAllHeldItems();
        Play2DExplosion();

        if (sourceFire != null)
        {
            sourceFire.gameObject.SetActive(true);
            sourceFire.transform.localScale *= 3.0f;
        }

        string reason = $"<b>{headline}</b>\n{scientificDetail}";
        string scorecard = BuildScorecardSummary(false, reason);
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(false, reason);
    }

    private void TriggerMissionFailed_UsbBeforeHuman()
    {
        isGameOver = true;

        ReleaseAllHeldItems();
        Play2DExplosion();

        if (upperFloorFire != null)
        {
            upperFloorFire.gameObject.SetActive(true);
            upperFloorFire.transform.localScale *= 3.0f;
        }

        string reason = "Önce insan hayatı gelir.\nÜst kattaki çalışanı kurtarmadan Flash Diski almaya çalıştığın için üst katta patlama oldu.";
        string scorecard = BuildScorecardSummary(false, reason);
        if (statusText != null)
            statusText.text = scorecard;

        ShowVrEndPanel(false, reason);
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
        ReleaseAllHeldItems();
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

        ShowVrEndPanel(true, null);
    }

    private GameObject CreateEndPanelQuad(string name, Transform parent, Vector3 localPos, Vector3 scale, Color color, int renderQueue)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = scale;
        Renderer r = q.GetComponent<Renderer>();
        if (r != null)
        {
            r.sharedMaterial = RuntimeShaderProvider.CreateUnlitMaterial(color, true, true, renderQueue);
        }
        return q;
    }

    private void ShowVrEndPanel(bool isVictory, string failureReason = null)
    {
        endPanelShownTime = Time.time;
        ReleaseAllHeldItems();

        if (vrHudText != null)
            vrHudText.gameObject.SetActive(false);
        if (extinguishBarRoot != null)
            extinguishBarRoot.SetActive(false);

        Camera cam = Camera.main;
        if (cam == null) return;

        if (endResultPanel != null) Destroy(endResultPanel);

        endResultPanel = new GameObject("VR_Oyun_Bitis_Tabelasi");
        endResultPanel.transform.SetParent(cam.transform, false);
        endResultPanel.transform.localPosition = new Vector3(0f, 0.03f, 1.38f);
        endResultPanel.transform.localRotation = Quaternion.identity;

        Color accentColor = isVictory
            ? new Color(0.22f, 0.90f, 0.48f, 0.96f)
            : new Color(0.95f, 0.25f, 0.25f, 0.96f);
        Color headerColor = isVictory
            ? new Color(0.08f, 0.42f, 0.22f, 0.98f)
            : new Color(0.55f, 0.10f, 0.12f, 0.98f);
        Color bgColor = new Color(0.043f, 0.070f, 0.125f, 0.96f);
        Color footerColor = new Color(0.08f, 0.12f, 0.21f, 0.98f);

        CreateEndPanelQuad("Bitis_Dis_Cerceve", endResultPanel.transform, new Vector3(0f, 0f, 0.024f), new Vector3(1.46f, 0.96f, 1f), accentColor, 3994);
        CreateEndPanelQuad("Bitis_ArkaPlan", endResultPanel.transform, new Vector3(0f, 0f, 0.020f), new Vector3(1.40f, 0.90f, 1f), bgColor, 3995);
        CreateEndPanelQuad("Bitis_Baslik_Bant", endResultPanel.transform, new Vector3(0f, 0.365f, 0.015f), new Vector3(1.36f, 0.13f, 1f), headerColor, 3996);
        CreateEndPanelQuad("Bitis_Ayirici_Cizgi", endResultPanel.transform, new Vector3(0f, 0.285f, 0.014f), new Vector3(1.28f, 0.006f, 1f), accentColor, 3996);
        CreateEndPanelQuad("Bitis_Alt_Bant", endResultPanel.transform, new Vector3(0f, -0.385f, 0.015f), new Vector3(1.36f, 0.09f, 1f), footerColor, 3996);

        // Başlık metni
        GameObject titleGO = new GameObject("Bitis_Baslik_Yazi");
        titleGO.transform.SetParent(endResultPanel.transform, false);
        titleGO.transform.localPosition = new Vector3(0f, 0.365f, 0.006f);
        TextMeshPro titleTmp = titleGO.AddComponent<TextMeshPro>();
        titleTmp.rectTransform.sizeDelta = new Vector2(1.32f, 0.12f);
        titleTmp.alignment = TextAlignmentOptions.Center;
        titleTmp.fontSize = 0.56f;
        titleTmp.enableWordWrapping = true;
        titleTmp.color = Color.white;
        MakeTmpAlwaysVisible(titleTmp);
        titleTmp.text = isVictory
            ? "<color=#A5FFCC><b>TEBRİKLER! İSG EĞİTİMİ TAMAMLANDI</b></color>"
            : "<color=#FFD2D2><b>GÖREV BAŞARISIZ</b></color>";

        // Metrik hesaplamaları
        float elapsed = Mathf.Max(0f, Time.time - simulationStartTime);
        int mins = Mathf.FloorToInt(elapsed / 60f);
        int secs = Mathf.FloorToInt(elapsed % 60f);
        int hpPct = Mathf.Clamp(Mathf.CeilToInt((currentHealth / Mathf.Max(1f, maxHealth)) * 100f), 0, 100);
        int tubeScore = isVictory ? Mathf.Max(0, 40 - wrongTubePenaltyCount * 15) : 0;
        int aimScore = isVictory ? Mathf.Max(0, 30 - highAimWarningCount * 5) : 0;
        int rescueScore = isWorkerRescued ? 30 : 0;
        int totalScore = tubeScore + aimScore + rescueScore;

        EvaluateAndSaveRecords(isVictory, elapsed, totalScore);

        string grade;
        string gradeHex;
        if (!isVictory) { grade = "BAŞARISIZ"; gradeHex = "#FF6B6B"; }
        else if (totalScore >= 90) { grade = "MÜKEMMEL"; gradeHex = "#4CFF88"; }
        else if (totalScore >= 75) { grade = "BAŞARILI"; gradeHex = "#4FC3F7"; }
        else if (totalScore >= 60) { grade = "GEÇER"; gradeHex = "#FFD54F"; }
        else { grade = "GELİŞTİRİLMELİ"; gradeHex = "#FFB74D"; }

        string hpHex = hpPct <= 30 ? "#FF5252" : (hpPct <= 60 ? "#FFD54F" : "#4CFF88");
        string tubeHex = tubeScore >= 40 ? "#4CFF88" : (tubeScore >= 25 ? "#FFD54F" : "#FF8A80");
        string aimHex = aimScore >= 30 ? "#4CFF88" : (aimScore >= 20 ? "#FFD54F" : "#FF8A80");
        string rescueHex = isWorkerRescued ? "#4CFF88" : "#FF8A80";
        string usbLabel = isUsbCollected ? "<color=#4CFF88>Alındı</color>" : "<color=#FF8A80>Alınmadı</color>";
        int baskets = FactoryFunManager.BasketsMadeCount;
        int basketPts = FactoryFunManager.BasketballScore;
        int bestBasketPts = FactoryFunManager.BestBasketballScore;
        int bestBaskets = FactoryFunManager.BestBasketsMadeCount;
        string timeBadge = isNewBestTimeThisRun ? " <color=#FFD54F>★ YENİ REKOR!</color>" : "";
        string scoreBadge = isNewBestScoreThisRun ? " <size=84%><color=#FFD54F>★ YENİ REKOR!</color></size>" : "";
        string basketBadge = FactoryFunManager.HasNewBasketRecordThisRun ? " <color=#FFD54F>★ YENİ REKOR!</color>" : "";
        string bestTimeStr = savedBestEvacTime >= 0f ? FormatMinutesSeconds(savedBestEvacTime) : "--:--";

        var bodySb = new System.Text.StringBuilder();
        if (!string.IsNullOrEmpty(failureReason))
        {
            bodySb.AppendLine($"<color=#FFB4A2><size=86%>{failureReason}</size></color>");
            bodySb.AppendLine("<color=#3A4A66>────────────────────────────────────</color>");
        }
        else
        {
            bodySb.AppendLine("<color=#4FC3F7><b>İSG PERFORMANS KARNESİ</b></color>");
        }

        bodySb.AppendLine($"<color=#CFD8DC>Kalan Can:</color> <color={hpHex}><b>%{hpPct}</b></color>    <color=#546E7A>|</color>    <color=#CFD8DC>Tahliye Süresi:</color> <color=#FFFFFF><b>{mins:00}:{secs:00}</b></color>{timeBadge}");
        bodySb.AppendLine($"<color=#CFD8DC>Doğru Tüp Seçimi:</color> <color={tubeHex}><b>{tubeScore} / 40</b></color> <size=82%><color=#90A4AE>(Hata: {wrongTubePenaltyCount})</color></size>");
        bodySb.AppendLine($"<color=#CFD8DC>Yangının Dibine Sıkma:</color> <color={aimHex}><b>{aimScore} / 30</b></color> <size=82%><color=#90A4AE>(Uyarı: {highAimWarningCount})</color></size>");
        bodySb.AppendLine($"<color=#CFD8DC>Önce İnsan Hayatı:</color> <color={rescueHex}><b>{rescueScore} / 30</b></color>    <color=#546E7A>|</color>    <color=#CFD8DC>Flash Disk:</color> <b>{usbLabel}</b>");
        bodySb.AppendLine($"<color=#CFD8DC>Atılan Basket:</color> <color=#FFB74D><b>{baskets} adet</b> <size=84%>({basketPts} puan)</size></color>{basketBadge}");
        bodySb.AppendLine("<color=#3A4A66>────────────────────────────────────</color>");
        bodySb.AppendLine($"<size=110%><color=#FFFFFF><b>TOPLAM PUAN:</b></color> <color={gradeHex}><b>{totalScore} / 100 — {grade}</b></color></size>{scoreBadge}");
        bodySb.Append($"<size=80%><color=#4FC3F7>Rekorlar — Süre: <b>{bestTimeStr}</b>  |  İSG: <b>{savedBestIsgScore}/100</b>  |  Basket: <b>{bestBasketPts}p ({bestBaskets} adet)</b></color></size>");

        GameObject bodyGO = new GameObject("Bitis_Metrikler_Yazi");
        bodyGO.transform.SetParent(endResultPanel.transform, false);
        bodyGO.transform.localPosition = new Vector3(0f, -0.026f, 0.005f);
        TextMeshPro bodyTmp = bodyGO.AddComponent<TextMeshPro>();
        bodyTmp.rectTransform.sizeDelta = new Vector2(1.32f, 0.59f);
        bodyTmp.alignment = TextAlignmentOptions.Center;
        bodyTmp.fontSize = 0.325f;
        bodyTmp.lineSpacing = 8f;
        bodyTmp.enableWordWrapping = true;
        bodyTmp.color = Color.white;
        MakeTmpAlwaysVisible(bodyTmp);
        bodyTmp.text = bodySb.ToString();

        // Alt tekrar şeridi yazısı
        GameObject footerGO = new GameObject("Bitis_Alt_Yazi");
        footerGO.transform.SetParent(endResultPanel.transform, false);
        footerGO.transform.localPosition = new Vector3(0f, -0.385f, 0.005f);
        TextMeshPro footerTmp = footerGO.AddComponent<TextMeshPro>();
        footerTmp.rectTransform.sizeDelta = new Vector2(1.30f, 0.08f);
        footerTmp.alignment = TextAlignmentOptions.Center;
        footerTmp.fontSize = 0.34f;
        footerTmp.color = new Color(1f, 0.85f, 0.35f, 1f);
        MakeTmpAlwaysVisible(footerTmp);
        footerTmp.text = "<b>Tekrar Başlatmak İçin: Sol Y (veya Sağ B / Sol X / Klavye R)</b>";
    }
}
