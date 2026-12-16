using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using TMPro;

public class MissionTrigger : MonoBehaviour
{
    public static MissionTrigger ActiveInstance { get; private set; }

    [Header("Görev Ayarları")]
    public int totalRequiredBarrels = 3;
    public int explosionThreshold = 2; // 2 kutu bırakıldıktan sonra kapıdan çıkınca patlar

    [Header("Arayüz (UI)")]
    public TextMeshProUGUI statusText;

    [Header("Patlama ve Yangın")]
    public GameObject fireObject;                  // 2. odadaki ateş objesi (FireHazard)
    public AudioSource explosionAudioSource;       // Ani ve yüksek patlama sesi

    private class MissionBoxEntry
    {
        public GameObject go;
        public Transform initialParent;
        public Vector3 initialWorldPos;
        public Quaternion initialWorldRot;
        public Vector3 initialLocalScale;
        public Rigidbody rb;
        public Collider[] colliders;
        public bool isDelivered;
    }

    private HashSet<int> collectedBarrels = new HashSet<int>();
    private GameObject[] cachedMissionBoxes;
    private readonly List<MissionBoxEntry> boxEntries = new List<MissionBoxEntry>();
    private MissionBoxEntry currentlyHeldBox = null;
    private bool readyForExplosion = false;
    private bool isExploded = false;

    private bool prevRightB = false;
    private bool prevAnyGrip = false;
    private bool prevAnyTrigger = false;
    private bool prevLeftX = false;
    private float nextCarryActionTime = 0f;
    private static readonly RaycastHit[] BoxCastBuffer = new RaycastHit[24];

    public bool IsReadyForExplosion => readyForExplosion;
    public bool IsExploded => isExploded;
    public int CollectedCount => collectedBarrels.Count;
    public static bool IsHoldingMissionBox => ActiveInstance != null && ActiveInstance.currentlyHeldBox != null;

    public Vector3 GetBlueBoxWorldPosition()
    {
        return transform.parent != null ? transform.parent.position : transform.position;
    }

    public bool TryGetNearestUndeliveredBoxPosition(Vector3 fromPos, out Vector3 targetPos)
    {
        targetPos = Vector3.zero;
        float bestDist = float.MaxValue;
        bool found = false;

        for (int i = 0; i < boxEntries.Count; i++)
        {
            MissionBoxEntry entry = boxEntries[i];
            if (entry == null || entry.go == null || entry.isDelivered || !entry.go.activeInHierarchy)
                continue;

            Vector3 pos = GetBoxVisualCenter(entry);
            float d = Vector3.Distance(fromPos, pos);
            if (d < bestDist)
            {
                bestDist = d;
                targetPos = pos;
                found = true;
            }
        }
        return found;
    }

    public bool TryGetUndeliveredBoxesCenter(out Vector3 centerPos)
    {
        Vector3 sum = Vector3.zero;
        int count = 0;
        for (int i = 0; i < boxEntries.Count; i++)
        {
            MissionBoxEntry entry = boxEntries[i];
            if (entry == null || entry.go == null || entry.isDelivered || !entry.go.activeInHierarchy)
                continue;

            sum += GetBoxVisualCenter(entry);
            count++;
        }

        if (count > 0)
        {
            centerPos = sum / count;
            return true;
        }
        centerPos = Vector3.zero;
        return false;
    }

    private void Awake()
    {
        if (gameObject.name != "fireeffect")
        {
            ActiveInstance = this;
        }
        EnsureDropZoneCenteredOnBlueBox();
    }

    private void OnDestroy()
    {
        if (ActiveInstance == this)
        {
            ActiveInstance = null;
        }
    }

    private void Start()
    {
        cachedMissionBoxes = GameObject.FindGameObjectsWithTag("MissionBox");
        InitializeMissionBoxCarryEntries();
        UpdateUI();

        if (fireObject != null)
        {
            fireObject.SetActive(false);
        }
    }

    private void InitializeMissionBoxCarryEntries()
    {
        boxEntries.Clear();
        if (cachedMissionBoxes == null) return;

        for (int i = 0; i < cachedMissionBoxes.Length; i++)
        {
            GameObject boxObj = cachedMissionBoxes[i];
            if (boxObj == null) continue;

            XRGrabInteractable grab = boxObj.GetComponent<XRGrabInteractable>();
            if (grab != null)
            {
                grab.enabled = false;
            }

            Rigidbody rb = boxObj.GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.velocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
                rb.useGravity = false;
            }

            boxEntries.Add(new MissionBoxEntry
            {
                go = boxObj,
                initialParent = boxObj.transform.parent,
                initialWorldPos = boxObj.transform.position,
                initialWorldRot = boxObj.transform.rotation,
                initialLocalScale = boxObj.transform.localScale,
                rb = rb,
                colliders = boxObj.GetComponentsInChildren<Collider>(true),
                isDelivered = false
            });
        }
    }

    public void EnsureDropZoneCenteredOnBlueBox()
    {
        if (transform.parent != null)
        {
            transform.localPosition = Vector3.zero;
        }

        BoxCollider box = GetComponent<BoxCollider>();
        if (box != null)
        {
            box.isTrigger = true;
            box.center = new Vector3(0f, 0.14f, 0f);
            box.size = new Vector3(0.48f, 0.35f, 0.38f);
        }
    }

    private void Update()
    {
        if (gameObject.name == "fireeffect") return;

        Vector3 blueBoxCenter = transform.parent != null ? transform.parent.position : transform.position;

        if (!isExploded && (ISGGameManager.Instance == null || (!ISGGameManager.Instance.IsGameOver && !ISGGameManager.Instance.IsMissionComplete)))
        {
            HandleMissionBoxCarryControls(blueBoxCenter);
        }

        if (cachedMissionBoxes != null)
        {
            for (int i = 0; i < cachedMissionBoxes.Length; i++)
            {
                GameObject boxObj = cachedMissionBoxes[i];
                if (boxObj == null || !boxObj.activeInHierarchy) continue;
                if (currentlyHeldBox != null && currentlyHeldBox.go == boxObj) continue;

                float dist = Vector3.Distance(boxObj.transform.position, blueBoxCenter);
                if (dist <= 0.85f)
                {
                    RegisterBarrel(boxObj);
                }
            }
        }

        if (readyForExplosion && !isExploded && Camera.main != null)
        {
            Vector3 camPos = Camera.main.transform.position;
            if (camPos.z > 52.4f || Vector3.Distance(camPos, blueBoxCenter) > 7.8f)
            {
                TriggerExplosionOnExit();
            }
        }
    }

    private void LateUpdate()
    {
        if (currentlyHeldBox != null && currentlyHeldBox.go != null && !currentlyHeldBox.isDelivered)
        {
            ApplyHeldTransform(currentlyHeldBox);
        }
    }

    private void HandleMissionBoxCarryControls(Vector3 blueBoxCenter)
    {
        UnityEngine.XR.InputDevice rightHand = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        UnityEngine.XR.InputDevice leftHand = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);

        bool rightB = rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool bVal) && bVal;
        bool leftX = leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool xVal) && xVal;
        bool anyGrip = (rightHand.isValid && rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool rg) && rg)
            || (leftHand.isValid && leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool lg) && lg);
        bool anyTrigger = (rightHand.isValid &&
                ((rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool rt) && rt) ||
                 (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float rta) && rta > 0.25f)))
            || (leftHand.isValid &&
                ((leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool lt) && lt) ||
                 (leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.trigger, out float lta) && lta > 0.25f)));

        Keyboard kb = Keyboard.current;
        bool eJust = kb != null && kb.eKey.wasPressedThisFrame;
        bool bJust = rightB && !prevRightB;
        bool xJust = leftX && !prevLeftX;
        bool gripJust = anyGrip && !prevAnyGrip;
        bool triggerJust = anyTrigger && !prevAnyTrigger;

        Camera cam = Camera.main;
        if (cam != null && currentlyHeldBox != null && currentlyHeldBox.go != null)
        {
            Vector3 camPos = cam.transform.position;
            Vector3 camForward = cam.transform.forward;

            float playerToBlueHoriz = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(blueBoxCenter.x, blueBoxCenter.z));
            float heightDiff = Mathf.Abs(camPos.y - blueBoxCenter.y);
            float heldToBlueDist = Vector3.Distance(currentlyHeldBox.go.transform.position, blueBoxCenter);

            bool lookingAtBlueBox = Vector3.Distance(camPos, blueBoxCenter) <= 3.5f
                && Vector3.Angle(camForward, blueBoxCenter - camPos) <= 28f;
            bool manualDropPressed = bJust || gripJust || xJust || eJust || (triggerJust && FoamSprayer.CurrentlyEquipped == null);

            if ((playerToBlueHoriz <= 1.85f && heightDiff <= 2.5f) || heldToBlueDist <= 1.35f || (lookingAtBlueBox && manualDropPressed && Time.time >= nextCarryActionTime))
            {
                DeliverMissionBoxToBlueBox(currentlyHeldBox, blueBoxCenter);
                prevRightB = rightB;
                prevLeftX = leftX;
                prevAnyGrip = anyGrip;
                prevAnyTrigger = anyTrigger;
                return;
            }

            bool dropKeyWithoutLookAtTube = (bJust || gripJust || xJust || eJust) && Time.time >= nextCarryActionTime;
            if (dropKeyWithoutLookAtTube && !FoamSprayer.HasLookedAtTube() && FindLookedAtUndeliveredBox() == null)
            {
                DropHeldMissionBoxInFrontOfPlayer(currentlyHeldBox);
                prevRightB = rightB;
                prevLeftX = leftX;
                prevAnyGrip = anyGrip;
                prevAnyTrigger = anyTrigger;
                return;
            }
        }

        MissionBoxEntry lookedAtBox = FindLookedAtUndeliveredBox();
        if (lookedAtBox != null && Time.time >= nextCarryActionTime)
        {
            bool grabPressed = bJust || gripJust || xJust || eJust || (triggerJust && FoamSprayer.CurrentlyEquipped == null);
            if (grabPressed)
            {
                EquipMissionBox(lookedAtBox);
            }
        }

        prevRightB = rightB;
        prevLeftX = leftX;
        prevAnyGrip = anyGrip;
        prevAnyTrigger = anyTrigger;
    }

    private MissionBoxEntry FindLookedAtUndeliveredBox()
    {
        Camera cam = Camera.main;
        if (cam == null) return null;

        Vector3 camPos = cam.transform.position;
        Vector3 camForward = cam.transform.forward;

        MissionBoxEntry bestFromCast = null;
        float bestCastDist = float.MaxValue;

        int hitCount = Physics.SphereCastNonAlloc(camPos, 0.22f, camForward, BoxCastBuffer, 3.8f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider col = BoxCastBuffer[i].collider;
            if (col == null) continue;

            MissionBoxEntry entry = FindEntryByCollider(col);
            if (entry != null && !entry.isDelivered && entry != currentlyHeldBox && entry.go.activeInHierarchy)
            {
                if (BoxCastBuffer[i].distance < bestCastDist)
                {
                    bestCastDist = BoxCastBuffer[i].distance;
                    bestFromCast = entry;
                }
            }
        }

        if (bestFromCast != null)
            return bestFromCast;

        MissionBoxEntry bestByAngle = null;
        float bestAngle = 24f;
        for (int i = 0; i < boxEntries.Count; i++)
        {
            MissionBoxEntry entry = boxEntries[i];
            if (entry == null || entry.go == null || entry.isDelivered || entry == currentlyHeldBox || !entry.go.activeInHierarchy)
                continue;

            Vector3 center = GetBoxVisualCenter(entry);
            Vector3 toBox = center - camPos;
            float dist = toBox.magnitude;
            if (dist > 3.6f || dist < 0.1f) continue;

            float angle = Vector3.Angle(camForward, toBox);
            if (angle <= bestAngle)
            {
                bestAngle = angle;
                bestByAngle = entry;
            }
        }

        return bestByAngle;
    }

    private MissionBoxEntry FindEntryByCollider(Collider col)
    {
        GameObject candidate = col.gameObject;
        for (int i = 0; i < boxEntries.Count; i++)
        {
            MissionBoxEntry e = boxEntries[i];
            if (e != null && e.go != null && (e.go == candidate || col.transform.IsChildOf(e.go.transform)))
            {
                return e;
            }
        }
        return null;
    }

    private static Vector3 GetBoxVisualCenter(MissionBoxEntry entry)
    {
        if (entry.colliders != null && entry.colliders.Length > 0 && entry.colliders[0] != null)
            return entry.colliders[0].bounds.center;
        return entry.go.transform.position;
    }

    private void EquipMissionBox(MissionBoxEntry entry)
    {
        if (FoamSprayer.CurrentlyEquipped != null)
        {
            FoamSprayer.CurrentlyEquipped.UnequipAndReturnToStand();
        }

        if (currentlyHeldBox != null && currentlyHeldBox != entry)
        {
            ReturnMissionBoxToStand(currentlyHeldBox);
        }

        currentlyHeldBox = entry;
        nextCarryActionTime = Time.time + 0.25f;
        SetEntryCollidersEnabled(entry, false);
        ApplyHeldTransform(entry);

        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.PlayConfirmSound(0.4f, 1.05f);
        }

        PublishMissionText($"Tüp eline alındı. Mavi kutunun yanına götür ({collectedBarrels.Count} / {totalRequiredBarrels})");
    }

    public bool IsLookingAtUndeliveredBox()
    {
        return FindLookedAtUndeliveredBox() != null;
    }

    private void DropHeldMissionBoxInFrontOfPlayer(MissionBoxEntry entry)
    {
        if (entry == null || entry.go == null) return;
        if (currentlyHeldBox == entry)
        {
            currentlyHeldBox = null;
        }

        Camera cam = Camera.main;
        Vector3 dropPos = entry.initialWorldPos;
        Quaternion dropRot = entry.initialWorldRot;

        if (cam != null)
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
                if (IsIgnoredPlayerOrBoxCollider(col, entry.go.transform)) continue;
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
                if (IsIgnoredPlayerOrBoxCollider(col, entry.go.transform)) continue;
                if (downHits[i].point.y > camPos.y + 0.15f) continue;
                if (downHits[i].distance < bestDownDist)
                {
                    bestDownDist = downHits[i].distance;
                    groundY = downHits[i].point.y;
                }
            }

            dropPos = new Vector3(xzTarget.x, groundY + 0.12f, xzTarget.z);
            dropRot = Quaternion.Euler(0f, cam.transform.eulerAngles.y + 105f, 0f);
        }

        Transform t = entry.go.transform;
        t.SetParent(entry.initialParent, true);
        t.position = dropPos;
        t.rotation = dropRot;
        t.localScale = entry.initialLocalScale;

        SetEntryCollidersEnabled(entry, true);
        nextCarryActionTime = Time.time + 0.25f;

        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.PlayConfirmSound(0.38f, 0.85f);
        }
        PublishMissionText("Kutu yere bırakıldı.");
    }

    private static bool IsIgnoredPlayerOrBoxCollider(Collider col, Transform selfRoot)
    {
        if (col == null) return true;
        if (selfRoot != null && (col.transform == selfRoot || col.transform.IsChildOf(selfRoot)))
            return true;
        if (col.CompareTag("Player") || col.GetComponentInParent<CharacterController>() != null)
            return true;
        string n = col.name.ToLowerInvariant();
        return n.Contains("xr origin") || n.Contains("camera") || n.Contains("player") || n.Contains("hand") || n.Contains("controller");
    }

    private void ApplyHeldTransform(MissionBoxEntry entry)
    {
        Camera cam = Camera.main;
        if (cam == null || entry == null || entry.go == null) return;

        Transform t = entry.go.transform;
        if (t.parent != cam.transform)
        {
            t.SetParent(cam.transform, false);
        }

        t.localPosition = new Vector3(0.26f, -0.32f, 0.62f);
        t.localRotation = Quaternion.Euler(0f, 105f, 0f);
        t.localScale = entry.initialLocalScale;
    }

    private void ReturnMissionBoxToStand(MissionBoxEntry entry)
    {
        if (entry == null || entry.go == null) return;
        if (currentlyHeldBox == entry)
        {
            currentlyHeldBox = null;
        }

        Transform t = entry.go.transform;
        t.SetParent(entry.initialParent, true);
        t.position = entry.initialWorldPos;
        t.rotation = entry.initialWorldRot;
        t.localScale = entry.initialLocalScale;

        SetEntryCollidersEnabled(entry, true);
    }

    private void DeliverMissionBoxToBlueBox(MissionBoxEntry entry, Vector3 blueBoxCenter)
    {
        if (entry == null || entry.go == null) return;
        if (currentlyHeldBox == entry)
        {
            currentlyHeldBox = null;
        }

        entry.isDelivered = true;

        int slotIdx = collectedBarrels.Count;
        Vector3 slotOffset = new Vector3((slotIdx - 1) * 0.16f, 0.14f, 0f);

        Transform t = entry.go.transform;
        t.SetParent(entry.initialParent, true);
        t.position = blueBoxCenter + slotOffset;
        t.rotation = Quaternion.identity;
        t.localScale = entry.initialLocalScale;

        SetEntryCollidersEnabled(entry, true);
        RegisterBarrel(entry.go);
    }

    private static void SetEntryCollidersEnabled(MissionBoxEntry entry, bool enabled)
    {
        if (entry == null || entry.colliders == null) return;
        for (int i = 0; i < entry.colliders.Length; i++)
        {
            if (entry.colliders[i] != null)
            {
                entry.colliders[i].enabled = enabled;
            }
        }
    }

    public static void ReleaseCurrentlyHeldMissionBox()
    {
        if (ActiveInstance != null && ActiveInstance.currentlyHeldBox != null)
        {
            ActiveInstance.ReturnMissionBoxToStand(ActiveInstance.currentlyHeldBox);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        TryCheckCollider(other);
    }

    private void OnTriggerStay(Collider other)
    {
        TryCheckCollider(other);
    }

    private void TryCheckCollider(Collider other)
    {
        if (other == null) return;

        if (other.CompareTag("MissionBox"))
        {
            RegisterBarrel(other.gameObject);
            return;
        }

        Rigidbody rb = other.attachedRigidbody;
        if (rb != null && rb.CompareTag("MissionBox"))
        {
            RegisterBarrel(rb.gameObject);
        }
    }

    private void RegisterBarrel(GameObject barrelObj)
    {
        int id = barrelObj.GetInstanceID();

        for (int i = 0; i < boxEntries.Count; i++)
        {
            if (boxEntries[i].go == barrelObj)
            {
                boxEntries[i].isDelivered = true;
                if (currentlyHeldBox == boxEntries[i])
                    currentlyHeldBox = null;
                break;
            }
        }

        if (!collectedBarrels.Contains(id))
        {
            collectedBarrels.Add(id);
            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.PlayConfirmSound(0.75f, 1.25f);
            }
            UpdateUI();

            if (collectedBarrels.Count >= explosionThreshold && !readyForExplosion)
            {
                readyForExplosion = true;
                if (ISGGameManager.Instance != null)
                {
                    ISGGameManager.Instance.RefreshMissionHud("");
                }
                else if (statusText != null)
                {
                    statusText.text = $"<color=#FFD54F>Adım 2: Üçüncü kutuyu almak için diğer odaya git ({collectedBarrels.Count} / {totalRequiredBarrels})</color>";
                }
            }
        }
    }

    public void TriggerExplosionOnExit()
    {
        if (readyForExplosion && !isExploded)
        {
            isExploded = true;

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

            if (fireObject != null)
            {
                fireObject.SetActive(true);

                ExtinguishableFire extFire = fireObject.GetComponent<ExtinguishableFire>();
                if (extFire != null)
                {
                    extFire.EnsureVisibleMultiFlames();
                }

                AudioSource fireLoopAudio = fireObject.GetComponent<AudioSource>();
                if (fireLoopAudio != null)
                {
                    fireLoopAudio.volume = 1f;
                    fireLoopAudio.spatialBlend = 0.5f;
                    fireLoopAudio.mute = false;
                    fireLoopAudio.Play();
                }
            }

            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.SendHapticBoth(0.85f, 0.35f);
                ISGGameManager.Instance.SetMissionStage_GroundFire();
            }
            else if (statusText != null)
            {
                statusText.text = "<color=#FF6B6B>Atölyede ahşap ve karton malzemeler aşırı ısınma nedeniyle tutuştu (katı madde yangını). Uygun tüpü alıp yangının dibine sık.</color>";
            }
        }
    }

    private void UpdateUI()
    {
        if (!readyForExplosion && !isExploded)
        {
            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.RefreshMissionHud("");
            }
            else if (statusText != null)
            {
                statusText.text = $"Görev: Kutuları mavi kutuya taşı ({collectedBarrels.Count} / {totalRequiredBarrels})";
            }
        }
    }

    private void PublishMissionText(string msg)
    {
        if (ISGGameManager.Instance != null)
        {
            ISGGameManager.Instance.RefreshMissionHud(msg);
        }
        else if (statusText != null)
        {
            statusText.text = msg;
        }
    }
}
