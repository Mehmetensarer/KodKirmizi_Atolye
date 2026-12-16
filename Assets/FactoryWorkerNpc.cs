using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using TMPro;

/// <summary>
/// Fabrikada rastgele dolaşan, görsel olarak çalışanları temsil eden etkileşimsiz NPC bileşeni.
/// Collider veya XR Interactable içermez; oyuncuyu engellemez ve seçilemez.
/// </summary>
public class FactoryWorkerNpc : MonoBehaviour
{
    public float walkSpeed = 1.3f;
    public float runSpeed = 3.7f;
    public float wanderRadius = 8.0f;

    private Vector3 homeCenter;
    private Vector3 moveDir = Vector3.forward;
    private float stateTimer = 2.0f;
    private bool isWalking = true;
    private float walkCycle = 0f;
    private float turnCooldown = 0f;
    private float nextGroundY = 0f;
    private bool groundInitialized = false;

    private Vector3[] evacuationWaypoints;
    private Vector3 rallyLookTarget = new Vector3(3.05f, 0f, 67.94f);
    private float minIndoorWanderX = 4.2f;
    private bool isEvacuating = false;
    private bool evacuationCompleted = false;
    private int evacWaypointIndex = 0;
    private float evacSidePreference = 1f;
    private float stuckCheckTimer = 0f;
    private float stuckTotalTimer = 0f;
    private Vector3 lastStuckCheckPos;
    private float ghostSlipTimer = 0f;
    private float sideStepTimer = 0f;
    private Vector3 sideStepDir = Vector3.zero;

    private Vector3[] sideRoomExitPath;
    private float highFiveCooldown = 0f;
    private bool isWaving = false;
    private float celebrateTimer = 0f;

    private bool isDancing = false;
    private Vector3 discoTargetSlot;
    private Vector3 discoLookCenter;
    private int discoRoomExitIdx = 0;
    private bool discoUsingRoomExit = false;
    private bool discoArrived = false;
    private int danceStyle = 0;
    private float dancePhaseOffset = 0f;
    private float discoStuckTimer = 0f;
    private float discoGhostTimer = 0f;
    private Vector3 discoLastPos;

    private Transform bodyGroup;
    private Transform headTransform;
    private Transform leftArmPivot;
    private Transform rightArmPivot;
    private Transform leftLegPivot;
    private Transform rightLegPivot;
    private TextMeshPro nameTagText;

    private static readonly Dictionary<Color32, Material> SharedMaterials = new Dictionary<Color32, Material>();
    private static readonly RaycastHit[] GroundHitBuffer = new RaycastHit[24];
    private static readonly RaycastHit[] ObstacleHitBuffer = new RaycastHit[24];
    private static readonly Collider[] OverlapBuffer = new Collider[16];

    private float nextWanderProbeTime = 0f;
    private bool cachedPathClear = true;

    private static readonly string[] NonFloorKeywords = new string[]
    {
        "shelf", "pallet", "crate", "box", "table", "chair", "barrel", "rack",
        "furnace", "silo", "tup", "extinguisher", "kutu", "raf", "masa",
        "document", "forklift", "tank", "fusebox", "wall", "door", "stair",
        "catwalk", "rail", "support", "missionbox", "usb", "tahta"
    };

    private static readonly string[] FloorKeywords = new string[]
    {
        "floor", "zemin", "ground", "ceiling closed", "dis_zemin"
    };

    public void Initialize(
        Vector3 spawnPos,
        float radius,
        Color suitColor,
        Color helmetColor,
        int seed,
        Vector3[] evacRoute = null,
        Vector3 lookBackTarget = default,
        Vector3[] roomExitWaypoints = null,
        string displayName = null)
    {
        wanderRadius = Mathf.Max(2.5f, radius);
        Random.State prevState = Random.state;
        Random.InitState(seed);

        walkSpeed = Random.Range(1.15f, 1.55f);
        runSpeed = Random.Range(3.35f, 4.05f);
        evacSidePreference = Random.value > 0.5f ? 1f : -1f;
        danceStyle = Random.Range(0, 3);
        dancePhaseOffset = Random.Range(0f, Mathf.PI * 2f);
        float angle = Random.Range(0f, 360f);
        moveDir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
        isWalking = Random.value > 0.25f;
        stateTimer = isWalking ? Random.Range(3.5f, 7.5f) : Random.Range(1.2f, 3.0f);
        walkCycle = Random.Range(0f, Mathf.PI * 2f);
        nextWanderProbeTime = Time.time + Random.Range(0f, 0.08f);
        cachedPathClear = true;

        Random.state = prevState;

        evacuationWaypoints = evacRoute;
        sideRoomExitPath = roomExitWaypoints;
        if (lookBackTarget != default)
        {
            rallyLookTarget = lookBackTarget;
        }

        Vector3 safeSpawn = FindClearFloorPosition(spawnPos);
        transform.position = safeSpawn;
        SnapToGroundImmediate();
        homeCenter = transform.position;
        lastStuckCheckPos = transform.position;
        discoLastPos = transform.position;
        transform.rotation = Quaternion.LookRotation(moveDir, Vector3.up);

        BuildVisuals(suitColor, helmetColor);
        BuildNameTag(displayName);
    }

    private void BuildNameTag(string displayName)
    {
        if (string.IsNullOrEmpty(displayName) || nameTagText != null) return;

        GameObject tagGO = new GameObject("Calisan_Isim_Etiketi");
        tagGO.transform.SetParent(transform, false);
        tagGO.transform.localPosition = new Vector3(0f, 2.02f, 0f);

        nameTagText = tagGO.AddComponent<TextMeshPro>();
        nameTagText.rectTransform.sizeDelta = new Vector2(1.8f, 0.55f);
        nameTagText.alignment = TextAlignmentOptions.Center;
        nameTagText.fontSize = 1.35f;
        nameTagText.enableWordWrapping = true;
        nameTagText.color = Color.white;
        nameTagText.outlineWidth = 0.24f;
        nameTagText.outlineColor = new Color32(0, 0, 0, 235);

        int sep = displayName.IndexOf(" — ");
        if (sep > 0)
        {
            string personName = displayName.Substring(0, sep);
            string role = displayName.Substring(sep + 3);
            nameTagText.text = $"<b>{personName}</b>\n<size=72%><color=#81D4FA>{role}</color></size>";
        }
        else
        {
            nameTagText.text = $"<b>{displayName}</b>";
        }
    }

    private void UpdateNameTag()
    {
        if (nameTagText == null) return;

        Camera cam = Camera.main;
        if (isEvacuating || cam == null)
        {
            if (nameTagText.gameObject.activeSelf)
                nameTagText.gameObject.SetActive(false);
            return;
        }

        float dist = Vector3.Distance(cam.transform.position, nameTagText.transform.position);
        bool shouldShow = dist <= 7.5f;
        if (nameTagText.gameObject.activeSelf != shouldShow)
            nameTagText.gameObject.SetActive(shouldShow);

        if (shouldShow)
        {
            Vector3 look = nameTagText.transform.position - cam.transform.position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.001f)
            {
                nameTagText.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            }
        }
    }

    public void StartEvacuation()
    {
        if (isEvacuating) return;

        isEvacuating = true;
        isDancing = false;
        isWaving = false;
        celebrateTimer = 0f;
        evacuationCompleted = false;
        isWalking = true;
        evacWaypointIndex = 0;
        stuckCheckTimer = 0f;
        stuckTotalTimer = 0f;
        ghostSlipTimer = 0f;
        sideStepTimer = 0f;
        lastStuckCheckPos = transform.position;

        if (evacuationWaypoints != null && evacuationWaypoints.Length > 0 && transform.position.x <= rallyLookTarget.x - 0.5f)
        {
            evacWaypointIndex = evacuationWaypoints.Length - 1;
        }
    }

    public void StartDiscoDance(Vector3 circleSlot, Vector3 centerToFace)
    {
        if (isEvacuating) return;

        isDancing = true;
        isWaving = false;
        celebrateTimer = 0f;
        discoTargetSlot = FindClearFloorPosition(circleSlot);
        discoLookCenter = centerToFace;
        discoArrived = false;
        discoStuckTimer = 0f;
        discoGhostTimer = 0f;
        discoLastPos = transform.position;

        if (sideRoomExitPath != null && sideRoomExitPath.Length > 0 && transform.position.z < 52.8f)
        {
            discoUsingRoomExit = true;
            discoRoomExitIdx = 0;
        }
        else
        {
            discoUsingRoomExit = false;
        }
    }

    public void StopDiscoDance()
    {
        if (!isDancing) return;

        isDancing = false;
        discoArrived = false;
        discoUsingRoomExit = false;
        stateTimer = Random.Range(1.5f, 3.5f);
    }

    private void BuildVisuals(Color suitColor, Color helmetColor)
    {
        if (bodyGroup != null) return;

        Material suitMat = GetOrCreateMaterial(suitColor);
        Material skinMat = GetOrCreateMaterial(new Color(0.92f, 0.76f, 0.62f));
        Material helmetMat = GetOrCreateMaterial(helmetColor);
        Material pantsMat = GetOrCreateMaterial(Color.Lerp(suitColor, new Color(0.10f, 0.12f, 0.16f), 0.45f));

        // Bacaklar
        leftLegPivot = CreatePivot("Sol_Bacak_Pivot", transform, new Vector3(-0.11f, 0.72f, 0f));
        CreateNoColliderLimb("Sol_Bacak", leftLegPivot, new Vector3(0f, -0.35f, 0f), new Vector3(0.16f, 0.36f, 0.16f), pantsMat);

        rightLegPivot = CreatePivot("Sag_Bacak_Pivot", transform, new Vector3(0.11f, 0.72f, 0f));
        CreateNoColliderLimb("Sag_Bacak", rightLegPivot, new Vector3(0f, -0.35f, 0f), new Vector3(0.16f, 0.36f, 0.16f), pantsMat);

        // Gövde grubu
        bodyGroup = CreatePivot("Govde_Grubu", transform, Vector3.zero);

        GameObject torso = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        torso.name = "Govde";
        RemoveColliderImmediate(torso);
        torso.transform.SetParent(bodyGroup, false);
        torso.transform.localPosition = new Vector3(0f, 1.06f, 0f);
        torso.transform.localScale = new Vector3(0.42f, 0.42f, 0.28f);
        torso.GetComponent<Renderer>().sharedMaterial = suitMat;

        GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        head.name = "Bas";
        RemoveColliderImmediate(head);
        head.transform.SetParent(bodyGroup, false);
        head.transform.localPosition = new Vector3(0f, 1.56f, 0f);
        head.transform.localScale = new Vector3(0.26f, 0.28f, 0.26f);
        head.GetComponent<Renderer>().sharedMaterial = skinMat;
        headTransform = head.transform;

        GameObject helmet = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        helmet.name = "ISG_Baret";
        RemoveColliderImmediate(helmet);
        helmet.transform.SetParent(headTransform, false);
        helmet.transform.localPosition = new Vector3(0f, 0.34f, 0f);
        helmet.transform.localScale = new Vector3(1.18f, 0.65f, 1.24f);
        helmet.GetComponent<Renderer>().sharedMaterial = helmetMat;

        // Kollar
        leftArmPivot = CreatePivot("Sol_Kol_Pivot", bodyGroup, new Vector3(-0.27f, 1.32f, 0f));
        CreateNoColliderLimb("Sol_Kol", leftArmPivot, new Vector3(0f, -0.25f, 0f), new Vector3(0.13f, 0.30f, 0.13f), suitMat);

        rightArmPivot = CreatePivot("Sag_Kol_Pivot", bodyGroup, new Vector3(0.27f, 1.32f, 0f));
        CreateNoColliderLimb("Sag_Kol", rightArmPivot, new Vector3(0f, -0.25f, 0f), new Vector3(0.13f, 0.30f, 0.13f), suitMat);
    }

    private static void RemoveColliderImmediate(GameObject go)
    {
        if (go == null) return;
        Collider col = go.GetComponent<Collider>();
        if (col != null)
        {
            col.enabled = false;
            Destroy(col);
        }
    }

    private static Transform CreatePivot(string name, Transform parent, Vector3 localPos)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        return go.transform;
    }

    private static void CreateNoColliderLimb(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = name;
        RemoveColliderImmediate(go);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        Renderer r = go.GetComponent<Renderer>();
        if (r != null) r.sharedMaterial = mat;
    }

    private static Material GetOrCreateMaterial(Color color)
    {
        Color32 key = color;
        if (SharedMaterials.TryGetValue(key, out Material cached) && cached != null)
            return cached;

        Material mat = RuntimeShaderProvider.CreateLitMaterial(color, 0.25f);
        SharedMaterials[key] = mat;
        return mat;
    }

    private void SnapToGroundImmediate()
    {
        if (TrySampleGroundY(transform.position, 2.0f, 6.0f, out float gy))
        {
            Vector3 p = transform.position;
            p.y = gy;
            transform.position = p;
            nextGroundY = gy;
            groundInitialized = true;
        }
        else
        {
            float fallbackY = transform.position.x < 2.8f ? -0.05f : 0.01f;
            Vector3 p = transform.position;
            p.y = fallbackY;
            transform.position = p;
            nextGroundY = fallbackY;
            groundInitialized = true;
        }
    }

    private static bool NameContainsKeyword(string lowerName, string[] keywords)
    {
        for (int i = 0; i < keywords.Length; i++)
        {
            if (lowerName.Contains(keywords[i]))
                return true;
        }
        return false;
    }

    private static bool IsNonFloorProp(Collider col)
    {
        if (col == null) return false;
        Transform t = col.transform;
        for (int depth = 0; depth < 3 && t != null; depth++, t = t.parent)
        {
            string lower = t.name.ToLowerInvariant();
            if (NameContainsKeyword(lower, NonFloorKeywords))
                return true;
        }
        return false;
    }

    private static bool IsFloorCollider(Collider col)
    {
        if (col == null) return false;
        Transform t = col.transform;
        for (int depth = 0; depth < 3 && t != null; depth++, t = t.parent)
        {
            string lower = t.name.ToLowerInvariant();
            if (NameContainsKeyword(lower, FloorKeywords))
                return true;
        }
        return false;
    }

    private static bool IsPlayerCollider(Collider col)
    {
        if (col == null) return false;
        string lower = col.name.ToLowerInvariant();
        return col.CompareTag("Player") ||
               col.GetComponentInParent<CharacterController>() != null ||
               lower.Contains("xr origin");
    }

    private static bool TrySampleGroundY(Vector3 worldPos, float upOffset, float maxDist, out float groundY)
    {
        groundY = worldPos.y;
        float startY = Mathf.Clamp(worldPos.y, -0.3f, 0.5f) + upOffset;
        float dist = Mathf.Max(maxDist, upOffset + 1.2f);
        int hitCount = Physics.RaycastNonAlloc(new Vector3(worldPos.x, startY, worldPos.z), Vector3.down, GroundHitBuffer, dist, ~0, QueryTriggerInteraction.Ignore);

        bool hasFloorHit = false;
        float bestFloorY = float.MinValue;
        bool hasFallbackHit = false;
        float bestFallbackY = float.MinValue;

        for (int i = 0; i < hitCount; i++)
        {
            Collider col = GroundHitBuffer[i].collider;
            if (col == null || IsPlayerCollider(col) || IsNonFloorProp(col))
                continue;

            if (GroundHitBuffer[i].normal.y < 0.65f)
                continue;

            float py = GroundHitBuffer[i].point.y;
            if (py < -0.45f || py > 0.35f)
                continue;

            if (IsFloorCollider(col))
            {
                if (!hasFloorHit || py > bestFloorY)
                {
                    hasFloorHit = true;
                    bestFloorY = py;
                }
            }
            else if (!hasFallbackHit || py > bestFallbackY)
            {
                hasFallbackHit = true;
                bestFallbackY = py;
            }
        }

        if (hasFloorHit)
        {
            groundY = bestFloorY;
            return true;
        }
        if (hasFallbackHit)
        {
            groundY = bestFallbackY;
            return true;
        }
        return false;
    }

    private static bool IsBodySpaceClear(Vector3 footPos)
    {
        Vector3 p0 = footPos + Vector3.up * 0.40f;
        Vector3 p1 = footPos + Vector3.up * 1.28f;
        int overlapCount = Physics.OverlapCapsuleNonAlloc(p0, p1, 0.38f, OverlapBuffer, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider col = OverlapBuffer[i];
            if (col == null || IsPlayerCollider(col) || IsFloorCollider(col))
                continue;

            Bounds b = col.bounds;
            if (b.max.y > footPos.y + 0.25f && b.min.y < footPos.y + 1.32f)
                return false;
        }
        return true;
    }

    private static Vector3 FindClearFloorPosition(Vector3 preferredPos)
    {
        if (TrySampleGroundY(preferredPos, 1.5f, 3.0f, out float baseGy))
        {
            Vector3 candidate = new Vector3(preferredPos.x, baseGy, preferredPos.z);
            if (IsBodySpaceClear(candidate))
                return candidate;
        }

        float[] radii = new float[] { 0.8f, 1.5f, 2.2f, 3.0f, 3.8f };
        for (int r = 0; r < radii.Length; r++)
        {
            float radius = radii[r];
            for (int a = 0; a < 12; a++)
            {
                float rad = (a * 30f) * Mathf.Deg2Rad;
                Vector3 testPos = new Vector3(
                    preferredPos.x + Mathf.Cos(rad) * radius,
                    preferredPos.y,
                    preferredPos.z + Mathf.Sin(rad) * radius);

                if (TrySampleGroundY(testPos, 1.5f, 3.0f, out float gy))
                {
                    Vector3 footCandidate = new Vector3(testPos.x, gy, testPos.z);
                    if (IsBodySpaceClear(footCandidate))
                        return footCandidate;
                }
            }
        }

        return preferredPos;
    }

    private void Update()
    {
        if (!groundInitialized) SnapToGroundImmediate();

        if (!isEvacuating && ISGGameManager.Instance != null && ISGGameManager.Instance.IsEvacuationActive)
        {
            StartEvacuation();
        }

        UpdateNameTag();

        if (isEvacuating)
        {
            UpdateEvacuation();
            return;
        }

        if (isDancing)
        {
            UpdateDiscoDance();
            return;
        }

        if (celebrateTimer > 0f)
        {
            celebrateTimer -= Time.deltaTime;
            FaceCameraHorizontally(9f);
            AnimateCelebration();
            return;
        }

        highFiveCooldown = Mathf.Max(0f, highFiveCooldown - Time.deltaTime);
        if (TryUpdateHighFiveAndWave())
        {
            return;
        }

        turnCooldown = Mathf.Max(0f, turnCooldown - Time.deltaTime);
        stateTimer -= Time.deltaTime;

        if (stateTimer <= 0f)
        {
            isWalking = !isWalking;
            if (isWalking)
            {
                stateTimer = Random.Range(3.5f, 7.5f);
                PickNewDirection();
            }
            else
            {
                stateTimer = Random.Range(1.5f, 3.5f);
            }
        }

        // Aktif yangınlara yaklaşmama kontrolü
        if (ISGGameManager.Instance != null && ISGGameManager.Instance.IsNearAnyActiveFire(transform.position, 2.8f, out Vector3 awayDir))
        {
            awayDir.y = 0f;
            if (awayDir.sqrMagnitude > 0.001f)
            {
                moveDir = awayDir.normalized;
                isWalking = true;
                stateTimer = Mathf.Max(stateTimer, 2.0f);
                turnCooldown = 0.6f;
            }
        }

        if (isWalking)
        {
            // Alan sınırı ve yangın öncesi bina içi kalma kontrolü
            Vector3 horizPos = new Vector3(transform.position.x, 0f, transform.position.z);
            Vector3 horizHome = new Vector3(homeCenter.x, 0f, homeCenter.z);
            Vector3 toHome = horizHome - horizPos;
            if (toHome.magnitude > wanderRadius && Vector3.Dot(moveDir, toHome) < 0.25f && turnCooldown <= 0f)
            {
                Vector3 jitter = Quaternion.Euler(0f, Random.Range(-35f, 35f), 0f) * toHome.normalized;
                moveDir = jitter.normalized;
                turnCooldown = 0.6f;
            }

            if (Time.time >= nextWanderProbeTime)
            {
                nextWanderProbeTime = Time.time + 0.08f;
                cachedPathClear = CanStepInsideWander(moveDir) && !HasObstacleAhead(moveDir) && HasSafeFloorAhead(moveDir);
                if (!cachedPathClear && turnCooldown <= 0f)
                {
                    PickClearDirection();
                    turnCooldown = 0.45f;
                    cachedPathClear = CanStepInsideWander(moveDir) && !HasObstacleAhead(moveDir) && HasSafeFloorAhead(moveDir);
                }

                if (cachedPathClear &&
                    TrySampleGroundY(transform.position, 0.8f, 2.5f, out float sampledY) &&
                    Mathf.Abs(sampledY - nextGroundY) <= 0.45f)
                {
                    nextGroundY = sampledY;
                }
            }

            if (cachedPathClear)
            {
                transform.position += moveDir * (walkSpeed * Time.deltaTime);

                Vector3 p = transform.position;
                p.y = Mathf.Lerp(p.y, nextGroundY, Time.deltaTime * 10f);
                transform.position = p;
            }
            else if (turnCooldown <= 0f)
            {
                PickClearDirection();
                turnCooldown = 0.35f;
            }

            if (moveDir.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 6.5f);
            }

            AnimateMove(true, false);
        }
        else
        {
            AnimateMove(false, false);
        }
    }

    private void UpdateEvacuation()
    {
        if (evacuationCompleted || evacuationWaypoints == null || evacuationWaypoints.Length == 0)
        {
            Vector3 toEntrance = new Vector3(
                rallyLookTarget.x - transform.position.x,
                0f,
                rallyLookTarget.z - transform.position.z);
            if (toEntrance.sqrMagnitude > 0.01f)
            {
                Quaternion faceEntrance = Quaternion.LookRotation(toEntrance.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, faceEntrance, Time.deltaTime * 5f);
            }
            AnimateMove(false, false);
            return;
        }

        Vector3 wp = evacuationWaypoints[evacWaypointIndex];
        Vector3 toWp = new Vector3(wp.x - transform.position.x, 0f, wp.z - transform.position.z);
        float reachDist = (evacWaypointIndex == evacuationWaypoints.Length - 1) ? 0.65f : 1.15f;

        if (toWp.magnitude <= reachDist)
        {
            evacWaypointIndex++;
            stuckCheckTimer = 0f;
            stuckTotalTimer = 0f;
            ghostSlipTimer = 0f;
            sideStepTimer = 0f;
            lastStuckCheckPos = transform.position;

            if (evacWaypointIndex >= evacuationWaypoints.Length)
            {
                evacuationCompleted = true;
                AnimateMove(false, false);
                return;
            }

            wp = evacuationWaypoints[evacWaypointIndex];
            toWp = new Vector3(wp.x - transform.position.x, 0f, wp.z - transform.position.z);
        }

        Vector3 desiredDir = toWp.sqrMagnitude > 0.0001f ? toWp.normalized : Vector3.left;

        // Kaçış sırasında yangın merkezlerinden hafifçe açıl
        if (ISGGameManager.Instance != null && ISGGameManager.Instance.IsNearAnyActiveFire(transform.position, 2.0f, out Vector3 awayDir))
        {
            Vector3 horizAway = new Vector3(awayDir.x, 0f, awayDir.z);
            if (horizAway.sqrMagnitude > 0.001f)
            {
                desiredDir = (desiredDir + horizAway.normalized * 0.45f).normalized;
            }
        }

        // Takılma tespiti ve kurtarma
        ghostSlipTimer = Mathf.Max(0f, ghostSlipTimer - Time.deltaTime);
        sideStepTimer = Mathf.Max(0f, sideStepTimer - Time.deltaTime);
        stuckCheckTimer += Time.deltaTime;
        if (stuckCheckTimer >= 0.85f)
        {
            Vector3 delta = new Vector3(
                transform.position.x - lastStuckCheckPos.x,
                0f,
                transform.position.z - lastStuckCheckPos.z);

            if (delta.magnitude < 0.35f)
            {
                stuckTotalTimer += stuckCheckTimer;
                sideStepTimer = 0.55f;
                sideStepDir = (Quaternion.Euler(0f, 80f * evacSidePreference, 0f) * desiredDir).normalized;
                evacSidePreference = -evacSidePreference;

                if (stuckTotalTimer >= 2.2f)
                {
                    ghostSlipTimer = 1.4f;
                    stuckTotalTimer = 0f;
                }
            }
            else
            {
                stuckTotalTimer = Mathf.Max(0f, stuckTotalTimer - 0.5f);
            }

            stuckCheckTimer = 0f;
            lastStuckCheckPos = transform.position;
        }

        Vector3 chosenDir = desiredDir;
        float speedMultiplier = 1f;

        if (ghostSlipTimer > 0f)
        {
            chosenDir = desiredDir;
        }
        else if (sideStepTimer > 0f && sideStepDir.sqrMagnitude > 0.001f && !HasObstacleAhead(sideStepDir, 0.70f))
        {
            chosenDir = sideStepDir;
        }
        else if (!HasObstacleAhead(desiredDir, 0.80f))
        {
            chosenDir = desiredDir;
        }
        else
        {
            bool foundClear = false;
            float[] rawAngles = new float[] { 25f, -25f, 50f, -50f, 75f, -75f, 105f, -105f };
            for (int i = 0; i < rawAngles.Length; i++)
            {
                Vector3 cand = (Quaternion.Euler(0f, rawAngles[i] * evacSidePreference, 0f) * desiredDir).normalized;
                if (!HasObstacleAhead(cand, 0.78f))
                {
                    chosenDir = cand;
                    foundClear = true;
                    break;
                }
            }

            if (!foundClear)
            {
                chosenDir = desiredDir;
                speedMultiplier = 0.45f;
            }
        }

        moveDir = chosenDir;
        float effectiveSpeed = runSpeed * speedMultiplier;
        transform.position += moveDir * (effectiveSpeed * Time.deltaTime);

        float targetY;
        if (TrySampleGroundY(transform.position, 0.8f, 2.2f, out float sampledY))
        {
            targetY = sampledY;
        }
        else
        {
            targetY = transform.position.x < 2.8f ? -0.05f : 0.01f;
        }
        nextGroundY = Mathf.Lerp(nextGroundY, targetY, Time.deltaTime * 10f);

        Vector3 p = transform.position;
        p.y = nextGroundY;
        transform.position = p;

        if (moveDir.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 11f);
        }

        AnimateMove(true, true);
    }

    private bool CanStepInsideWander(Vector3 dir)
    {
        return transform.position.x + dir.x * 1.0f >= minIndoorWanderX;
    }

    private void PickNewDirection()
    {
        Vector3 horizPos = new Vector3(transform.position.x, 0f, transform.position.z);
        Vector3 horizHome = new Vector3(homeCenter.x, 0f, homeCenter.z);
        Vector3 baseDir = (horizHome - horizPos).sqrMagnitude > (wanderRadius * wanderRadius * 0.45f)
            ? (horizHome - horizPos).normalized
            : moveDir;

        for (int attempt = 0; attempt < 8; attempt++)
        {
            float angle = Random.Range(-155f, 155f);
            Vector3 cand = (Quaternion.Euler(0f, angle, 0f) * baseDir).normalized;
            if (CanStepInsideWander(cand) && !HasObstacleAhead(cand) && HasSafeFloorAhead(cand))
            {
                moveDir = cand;
                return;
            }
        }
        moveDir = -moveDir;
    }

    private void PickClearDirection()
    {
        float[] testAngles = new float[] { 65f, -65f, 115f, -115f, 160f, -160f, 180f };
        for (int i = 0; i < testAngles.Length; i++)
        {
            Vector3 cand = (Quaternion.Euler(0f, testAngles[i], 0f) * moveDir).normalized;
            if (CanStepInsideWander(cand) && !HasObstacleAhead(cand) && HasSafeFloorAhead(cand))
            {
                moveDir = cand;
                return;
            }
        }
        moveDir = -moveDir;
    }

    private bool HasObstacleAhead(Vector3 dir, float lookDist = 1.05f)
    {
        Vector3 origin = transform.position + Vector3.up * 0.88f;
        float[] offsets = new float[] { 0f, 25f, -25f };
        for (int i = 0; i < offsets.Length; i++)
        {
            Vector3 rayDir = Quaternion.Euler(0f, offsets[i], 0f) * dir;
            int hitCount = Physics.SphereCastNonAlloc(origin, 0.22f, rayDir, ObstacleHitBuffer, lookDist, ~0, QueryTriggerInteraction.Ignore);
            for (int j = 0; j < hitCount; j++)
            {
                Collider col = ObstacleHitBuffer[j].collider;
                if (col == null || IsPlayerCollider(col) || IsFloorCollider(col))
                    continue;

                Bounds b = col.bounds;
                if (b.max.y <= transform.position.y + 0.25f)
                    continue;
                if (b.min.y >= transform.position.y + 1.32f)
                    continue;

                return true;
            }
        }
        return false;
    }

    private bool HasSafeFloorAhead(Vector3 dir)
    {
        Vector3 probe = transform.position + dir * 0.85f;
        if (!TrySampleGroundY(probe, 0.6f, 1.8f, out float aheadY))
            return false;
        return Mathf.Abs(aheadY - transform.position.y) <= 0.45f;
    }

    private void AnimateMove(bool moving, bool running)
    {
        if (moving)
        {
            float cycleSpeed = running ? runSpeed * 3.9f : walkSpeed * 5.2f;
            float maxLegAngle = running ? 46f : 28f;
            float maxArmAngle = running ? 44f : 22f;
            float maxBob = running ? 0.065f : 0.035f;
            float forwardLean = running ? 12f : 0f;

            walkCycle += Time.deltaTime * cycleSpeed;
            float legAngle = Mathf.Sin(walkCycle) * maxLegAngle;
            float armAngle = Mathf.Sin(walkCycle) * maxArmAngle;
            float bob = Mathf.Abs(Mathf.Sin(walkCycle)) * maxBob;

            if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.Euler(legAngle, 0f, 0f);
            if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.Euler(-legAngle, 0f, 0f);
            if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.Euler(-armAngle, 0f, 0f);
            if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.Euler(armAngle, 0f, 0f);
            if (bodyGroup != null)
            {
                bodyGroup.localPosition = new Vector3(0f, bob, 0f);
                bodyGroup.localRotation = Quaternion.Slerp(bodyGroup.localRotation, Quaternion.Euler(forwardLean, 0f, 0f), Time.deltaTime * 10f);
            }
            if (headTransform != null)
                headTransform.localRotation = Quaternion.Slerp(headTransform.localRotation, Quaternion.identity, Time.deltaTime * 6f);
        }
        else
        {
            float t = Time.deltaTime * 7f;
            if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.Slerp(leftLegPivot.localRotation, Quaternion.identity, t);
            if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.Slerp(rightLegPivot.localRotation, Quaternion.identity, t);
            if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.Slerp(leftArmPivot.localRotation, Quaternion.identity, t);
            if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.Slerp(rightArmPivot.localRotation, Quaternion.identity, t);
            if (bodyGroup != null)
            {
                bodyGroup.localPosition = Vector3.Lerp(bodyGroup.localPosition, Vector3.zero, t);
                bodyGroup.localRotation = Quaternion.Slerp(bodyGroup.localRotation, Quaternion.identity, t);
            }
            if (headTransform != null)
            {
                float lookYaw = Mathf.Sin(Time.time * 1.2f) * 18f;
                headTransform.localRotation = Quaternion.Slerp(headTransform.localRotation, Quaternion.Euler(0f, lookYaw, 0f), Time.deltaTime * 3f);
            }
        }
    }

    private void FaceCameraHorizontally(float turnSpeed)
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 toPlayer = new Vector3(
            cam.transform.position.x - transform.position.x,
            0f,
            cam.transform.position.z - transform.position.z);
        if (toPlayer.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * turnSpeed);
        }
    }

    private bool TryUpdateHighFiveAndWave()
    {
        if (highFiveCooldown > 0f)
        {
            isWaving = false;
            return false;
        }

        Camera cam = Camera.main;
        if (cam == null)
        {
            isWaving = false;
            return false;
        }

        Vector3 camPos = cam.transform.position;
        if (Mathf.Abs(camPos.y - transform.position.y) >= 2.2f)
        {
            isWaving = false;
            return false;
        }

        float horizDist = Vector2.Distance(
            new Vector2(camPos.x, camPos.z),
            new Vector2(transform.position.x, transform.position.z));

        float engageDist = isWaving ? 3.5f : 2.6f;
        if (horizDist > engageDist)
        {
            isWaving = false;
            return false;
        }

        isWaving = true;
        FaceCameraHorizontally(8f);
        AnimateWave();

        Vector3 npcHandPos = transform.position + Vector3.up * 1.48f + transform.forward * 0.34f + transform.right * 0.28f;
        FactoryFunManager.TryGetVrHandPositions(out Vector3 leftHandPos, out bool hasLeft, out Vector3 rightHandPos, out bool hasRight);

        bool matched = false;
        XRNode matchedNode = XRNode.RightHand;

        if (hasRight && Vector3.Distance(rightHandPos, npcHandPos) <= 0.52f)
        {
            matched = true;
            matchedNode = XRNode.RightHand;
        }
        else if (hasLeft && Vector3.Distance(leftHandPos, npcHandPos) <= 0.52f)
        {
            matched = true;
            matchedNode = XRNode.LeftHand;
        }
        else if (!hasRight && !hasLeft && horizDist <= 1.75f && Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
        {
            matched = true;
            matchedNode = XRNode.RightHand;
        }

        if (matched)
        {
            isWaving = false;
            celebrateTimer = 1.05f;
            highFiveCooldown = 8.0f;
            FactoryFunManager.TriggerHighFiveFeedback(npcHandPos, matchedNode);
        }

        return true;
    }

    private void AnimateWave()
    {
        float dt = Time.deltaTime;
        float waveZ = -18f + Mathf.Sin(Time.time * 9f) * 16f;

        if (rightArmPivot != null)
            rightArmPivot.localRotation = Quaternion.Slerp(rightArmPivot.localRotation, Quaternion.Euler(-138f, 0f, waveZ), dt * 10f);
        if (leftArmPivot != null)
            leftArmPivot.localRotation = Quaternion.Slerp(leftArmPivot.localRotation, Quaternion.identity, dt * 8f);
        if (leftLegPivot != null)
            leftLegPivot.localRotation = Quaternion.Slerp(leftLegPivot.localRotation, Quaternion.identity, dt * 8f);
        if (rightLegPivot != null)
            rightLegPivot.localRotation = Quaternion.Slerp(rightLegPivot.localRotation, Quaternion.identity, dt * 8f);
        if (bodyGroup != null)
        {
            bodyGroup.localPosition = Vector3.Lerp(bodyGroup.localPosition, Vector3.zero, dt * 8f);
            bodyGroup.localRotation = Quaternion.Slerp(bodyGroup.localRotation, Quaternion.identity, dt * 8f);
        }
        if (headTransform != null)
            headTransform.localRotation = Quaternion.Slerp(headTransform.localRotation, Quaternion.Euler(0f, 0f, 7f), dt * 6f);
    }

    private void AnimateCelebration()
    {
        float dt = Time.deltaTime;
        float hop = Mathf.Abs(Mathf.Sin(Time.time * 12f)) * 0.14f;
        float pump = Mathf.Sin(Time.time * 14f) * 18f;

        if (rightArmPivot != null)
            rightArmPivot.localRotation = Quaternion.Slerp(rightArmPivot.localRotation, Quaternion.Euler(-152f + pump, 0f, -15f), dt * 14f);
        if (leftArmPivot != null)
            leftArmPivot.localRotation = Quaternion.Slerp(leftArmPivot.localRotation, Quaternion.Euler(-152f - pump, 0f, 15f), dt * 14f);
        if (leftLegPivot != null)
            leftLegPivot.localRotation = Quaternion.Slerp(leftLegPivot.localRotation, Quaternion.Euler(Mathf.Sin(Time.time * 12f) * 18f, 0f, 0f), dt * 12f);
        if (rightLegPivot != null)
            rightLegPivot.localRotation = Quaternion.Slerp(rightLegPivot.localRotation, Quaternion.Euler(-Mathf.Sin(Time.time * 12f) * 18f, 0f, 0f), dt * 12f);
        if (bodyGroup != null)
        {
            bodyGroup.localPosition = new Vector3(0f, hop, 0f);
            bodyGroup.localRotation = Quaternion.Slerp(bodyGroup.localRotation, Quaternion.identity, dt * 10f);
        }
        if (headTransform != null)
            headTransform.localRotation = Quaternion.Slerp(headTransform.localRotation, Quaternion.Euler(-10f, 0f, 0f), dt * 8f);
    }

    private void UpdateDiscoDance()
    {
        if (!discoArrived)
        {
            Vector3 targetPos;
            if (discoUsingRoomExit && sideRoomExitPath != null && discoRoomExitIdx < sideRoomExitPath.Length)
            {
                targetPos = sideRoomExitPath[discoRoomExitIdx];
                Vector3 toExit = new Vector3(targetPos.x - transform.position.x, 0f, targetPos.z - transform.position.z);
                if (toExit.magnitude <= 1.05f)
                {
                    discoRoomExitIdx++;
                    if (discoRoomExitIdx >= sideRoomExitPath.Length)
                    {
                        discoUsingRoomExit = false;
                        targetPos = discoTargetSlot;
                    }
                    else
                    {
                        targetPos = sideRoomExitPath[discoRoomExitIdx];
                    }
                }
            }
            else
            {
                targetPos = discoTargetSlot;
            }

            Vector3 toTarget = new Vector3(targetPos.x - transform.position.x, 0f, targetPos.z - transform.position.z);
            if (!discoUsingRoomExit && toTarget.magnitude <= 0.55f)
            {
                discoArrived = true;
                AnimateDiscoBeat();
                return;
            }

            Vector3 desiredDir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : Vector3.forward;

            discoGhostTimer = Mathf.Max(0f, discoGhostTimer - Time.deltaTime);
            discoStuckTimer += Time.deltaTime;
            if (discoStuckTimer >= 0.8f)
            {
                Vector3 delta = new Vector3(
                    transform.position.x - discoLastPos.x,
                    0f,
                    transform.position.z - discoLastPos.z);
                if (delta.magnitude < 0.30f)
                {
                    discoGhostTimer = 1.6f;
                }
                discoStuckTimer = 0f;
                discoLastPos = transform.position;
            }

            Vector3 chosenDir = desiredDir;
            float speedMul = 1f;
            if (discoGhostTimer <= 0f && HasObstacleAhead(desiredDir, 0.78f))
            {
                bool found = false;
                float[] angles = new float[] { 35f, -35f, 75f, -75f, 110f, -110f };
                for (int i = 0; i < angles.Length; i++)
                {
                    Vector3 cand = (Quaternion.Euler(0f, angles[i] * evacSidePreference, 0f) * desiredDir).normalized;
                    if (!HasObstacleAhead(cand, 0.75f))
                    {
                        chosenDir = cand;
                        found = true;
                        break;
                    }
                }
                if (!found) speedMul = 0.55f;
            }

            moveDir = chosenDir;
            transform.position += moveDir * (runSpeed * 0.85f * speedMul * Time.deltaTime);

            float targetY = TrySampleGroundY(transform.position, 0.8f, 2.2f, out float sy)
                ? sy
                : (transform.position.x < 2.8f ? -0.05f : 0.01f);
            nextGroundY = Mathf.Lerp(nextGroundY, targetY, Time.deltaTime * 10f);

            Vector3 p = transform.position;
            p.y = nextGroundY;
            transform.position = p;

            if (moveDir.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir, Vector3.up), Time.deltaTime * 10f);
            }

            AnimateMove(true, true);
            return;
        }

        Vector3 toCenter = new Vector3(
            discoLookCenter.x - transform.position.x,
            0f,
            discoLookCenter.z - transform.position.z);
        if (toCenter.sqrMagnitude > 0.001f)
        {
            Quaternion lookCenterRot = Quaternion.LookRotation(toCenter.normalized, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookCenterRot, Time.deltaTime * 8f);
        }

        AnimateDiscoBeat();
    }

    private void AnimateDiscoBeat()
    {
        float dt = Time.deltaTime;
        float beat = Time.time * (122f / 60f) * Mathf.PI * 2f + dancePhaseOffset;
        float halfBeat = beat * 0.5f;
        float bounce = Mathf.Abs(Mathf.Sin(beat));

        Quaternion lArm = Quaternion.identity;
        Quaternion rArm = Quaternion.identity;
        Quaternion lLeg = Quaternion.identity;
        Quaternion rLeg = Quaternion.identity;
        Vector3 bodyPos = Vector3.zero;
        Quaternion bodyRot = Quaternion.identity;
        Quaternion headRot = Quaternion.identity;

        if (danceStyle == 0)
        {
            // Saturday Night Fever
            float pointBlend = (Mathf.Sin(halfBeat) + 1f) * 0.5f;
            rArm = Quaternion.Euler(Mathf.Lerp(-35f, -150f, pointBlend), 0f, Mathf.Lerp(35f, -25f, pointBlend));
            lArm = Quaternion.Euler(-45f, 0f, 32f + Mathf.Sin(beat) * 14f);
            lLeg = Quaternion.Euler(Mathf.Sin(beat) * 20f, 0f, 0f);
            rLeg = Quaternion.Euler(-Mathf.Sin(beat) * 20f, 0f, 0f);
            bodyPos = new Vector3(0f, bounce * 0.09f, 0f);
            bodyRot = Quaternion.Euler(4f, Mathf.Sin(halfBeat) * 14f, Mathf.Sin(beat) * 7f);
            headRot = Quaternion.Euler(Mathf.Sin(beat) * 10f, Mathf.Sin(halfBeat) * 12f, 0f);
        }
        else if (danceStyle == 1)
        {
            // Raise the Roof
            float pump = Mathf.Sin(beat) * 28f;
            lArm = Quaternion.Euler(-155f + pump, 0f, 16f);
            rArm = Quaternion.Euler(-155f + pump, 0f, -16f);
            float knee = Mathf.Sin(halfBeat);
            lLeg = Quaternion.Euler(Mathf.Max(0f, knee) * 34f, 0f, 0f);
            rLeg = Quaternion.Euler(Mathf.Max(0f, -knee) * 34f, 0f, 0f);
            bodyPos = new Vector3(0f, bounce * 0.11f, 0f);
            bodyRot = Quaternion.Euler(0f, 0f, Mathf.Sin(halfBeat) * 6f);
            headRot = Quaternion.Euler(-6f + Mathf.Sin(beat) * 12f, 0f, 0f);
        }
        else
        {
            // Funky Groove & Sway
            lArm = Quaternion.Euler(-75f + Mathf.Sin(beat) * 48f, 0f, 24f + Mathf.Cos(halfBeat) * 18f);
            rArm = Quaternion.Euler(-75f - Mathf.Sin(beat) * 48f, 0f, -24f - Mathf.Cos(halfBeat) * 18f);
            lLeg = Quaternion.Euler(Mathf.Sin(halfBeat) * 26f, 0f, 5f);
            rLeg = Quaternion.Euler(-Mathf.Sin(halfBeat) * 26f, 0f, -5f);
            bodyPos = new Vector3(Mathf.Sin(halfBeat) * 0.05f, bounce * 0.08f, 0f);
            bodyRot = Quaternion.Euler(3f, Mathf.Sin(halfBeat) * 22f, Mathf.Cos(halfBeat) * 8f);
            headRot = Quaternion.Euler(Mathf.Sin(beat) * 11f, 0f, Mathf.Sin(halfBeat) * 10f);
        }

        if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.Slerp(leftArmPivot.localRotation, lArm, dt * 14f);
        if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.Slerp(rightArmPivot.localRotation, rArm, dt * 14f);
        if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.Slerp(leftLegPivot.localRotation, lLeg, dt * 14f);
        if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.Slerp(rightLegPivot.localRotation, rLeg, dt * 14f);
        if (bodyGroup != null)
        {
            bodyGroup.localPosition = Vector3.Lerp(bodyGroup.localPosition, bodyPos, dt * 14f);
            bodyGroup.localRotation = Quaternion.Slerp(bodyGroup.localRotation, bodyRot, dt * 12f);
        }
        if (headTransform != null)
            headTransform.localRotation = Quaternion.Slerp(headTransform.localRotation, headRot, dt * 12f);
    }
}
