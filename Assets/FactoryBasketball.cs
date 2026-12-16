using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

/// <summary>
/// Atölye basketbol sahası için tutularak fırlatılabilen basketbol topu.
/// Ana görev sisteminden (FoamSprayer / MissionBox / A Zıplama) tamamen bağımsızdır.
/// </summary>
public class FactoryBasketball : MonoBehaviour
{
    public static FactoryBasketball CurrentlyHeld { get; private set; }

    public Transform hoopRimCenter;
    public Vector3 homeRackPosition;

    private Rigidbody rb;
    private SphereCollider sphereCol;
    private bool isHeld = false;
    private XRNode heldNode = XRNode.RightHand;
    private bool heldByDesktop = false;
    private float nextInteractTime = 0f;
    private float lastReleaseTime = -10f;
    private Vector3 releaseOrigin;
    private bool scoredThisShot = false;
    private float enteredTopTime = -10f;
    private float nextBounceSoundTime = 0f;
    private int rackSlotIndex = -1;
    private bool isThrown = false;
    private bool hasVacatedRackSlot = false;
    private const float ThrownLifetimeSeconds = 10.0f;

    private readonly Vector3[] velSamples = new Vector3[5];
    private int velSampleIndex = 0;
    private Vector3 prevHeldWorldPos;
    private bool prevRightGrab = false;
    private bool prevLeftGrab = false;
    private bool prevDesktopE = false;

    public bool IsHeld => isHeld;
    public Vector3 ReleaseOrigin => releaseOrigin;
    public float LastReleaseTime => lastReleaseTime;

    public void Initialize(Vector3 rackPos, Transform rimCenter, Material ballMat, PhysicMaterial physMat, int slotIndex = -1)
    {
        homeRackPosition = rackPos;
        hoopRimCenter = rimCenter;
        rackSlotIndex = slotIndex;
        isThrown = false;
        hasVacatedRackSlot = false;
        gameObject.tag = "Untagged";

        transform.position = rackPos;
        transform.localScale = Vector3.one * 0.25f;

        Renderer rend = GetComponent<Renderer>();
        if (rend != null && ballMat != null)
        {
            rend.sharedMaterial = ballMat;
        }

        sphereCol = GetComponent<SphereCollider>();
        if (sphereCol == null)
        {
            sphereCol = gameObject.AddComponent<SphereCollider>();
        }
        sphereCol.radius = 0.5f;
        sphereCol.isTrigger = false;
        if (physMat != null)
        {
            sphereCol.sharedMaterial = physMat;
        }

        rb = GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = gameObject.AddComponent<Rigidbody>();
        }
        rb.mass = 0.62f;
        rb.drag = 0.08f;
        rb.angularDrag = 0.45f;
        rb.useGravity = true;
        rb.isKinematic = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        CharacterController[] controllers = FindObjectsOfType<CharacterController>(true);
        for (int i = 0; i < controllers.Length; i++)
        {
            if (controllers[i] != null)
            {
                Physics.IgnoreCollision(sphereCol, controllers[i], true);
            }
        }
    }

    public void MarkEnteredTopTrigger()
    {
        if (!isHeld)
        {
            enteredTopTime = Time.time;
            scoredThisShot = false;
        }
    }

    public bool TryConsumeScoreTrigger()
    {
        if (isHeld || scoredThisShot) return false;
        if (Time.time - enteredTopTime > 1.1f) return false;
        if (rb == null || rb.velocity.y >= -0.15f) return false;

        scoredThisShot = true;
        return true;
    }

    public static void ReleaseCurrentlyHeld()
    {
        if (CurrentlyHeld != null)
        {
            CurrentlyHeld.ForceRelease();
        }
    }

    public void ForceRelease()
    {
        if (!isHeld) return;
        ReleaseOnEquipmentSwap();
    }

    public void ResetToRack()
    {
        if (isHeld)
        {
            isHeld = false;
            if (CurrentlyHeld == this) CurrentlyHeld = null;
        }

        if (sphereCol != null) sphereCol.enabled = true;
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }

        transform.position = homeRackPosition;
        transform.rotation = Quaternion.identity;
        transform.localScale = Vector3.one * 0.25f;
        isThrown = false;
        hasVacatedRackSlot = false;
        scoredThisShot = false;
        enteredTopTime = -10f;
    }

    private void NotifySlotVacatedIfNeeded()
    {
        if (rackSlotIndex >= 0 && !hasVacatedRackSlot)
        {
            hasVacatedRackSlot = true;
            FactoryFunManager.NotifyRackSlotVacated(rackSlotIndex);
        }
    }

    private void ReleaseOnEquipmentSwap()
    {
        isHeld = false;
        if (CurrentlyHeld == this) CurrentlyHeld = null;
        if (sphereCol != null) sphereCol.enabled = true;
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.velocity = Vector3.zero;
        }
        isThrown = true;
        lastReleaseTime = Time.time;
        heldByDesktop = false;
        NotifySlotVacatedIfNeeded();
        FactoryFunManager.RegisterThrownBall(this);
    }

    private void OnDisable()
    {
        if (CurrentlyHeld == this)
        {
            CurrentlyHeld = null;
        }
        isHeld = false;
    }

    private void Update()
    {
        bool missionEnded = ISGGameManager.Instance != null &&
            (ISGGameManager.Instance.IsGameOver || ISGGameManager.Instance.IsMissionComplete);

        // Yangın içine atılan top patlasın ve ses + efekt versin
        if (!isHeld && ISGGameManager.Instance != null &&
            ISGGameManager.Instance.IsPointInsideActiveFire(transform.position, 1.35f))
        {
            NotifySlotVacatedIfNeeded();
            FactoryFunManager.TriggerBasketballFireExplosion(transform.position);
            Destroy(gameObject);
            return;
        }

        // Oyun bittiyse veya ana İSG görev ekipmanı tutuluyorsa basket topunu bırak
        if (missionEnded || FoamSprayer.CurrentlyEquipped != null || MissionTrigger.IsHoldingMissionBox)
        {
            if (isHeld)
            {
                ReleaseOnEquipmentSwap();
            }
            else if (isThrown)
            {
                HandleLifetimeAndRackVacancy();
            }
            UpdatePreviousInputStates();
            return;
        }

        FactoryFunManager.GetHandGrabState(
            XRNode.RightHand,
            out Vector3 rightPos,
            out Quaternion rightRot,
            out Vector3 rightVel,
            out bool hasRight,
            out bool rightGrab);

        FactoryFunManager.GetHandGrabState(
            XRNode.LeftHand,
            out Vector3 leftPos,
            out Quaternion leftRot,
            out Vector3 leftVel,
            out bool hasLeft,
            out bool leftGrab);

        bool desktopEPressed = Keyboard.current != null && Keyboard.current.eKey.isPressed;
        bool desktopEJustPressed = desktopEPressed && !prevDesktopE;
        bool desktopFireJustPressed = Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;

        if (!isHeld)
        {
            HandleGrabCheck(
                rightPos, hasRight, rightGrab,
                leftPos, hasLeft, leftGrab,
                desktopEJustPressed);

            HandleLifetimeAndRackVacancy();
        }
        else
        {
            Vector3 handPos = heldNode == XRNode.LeftHand ? leftPos : rightPos;
            Quaternion handRot = heldNode == XRNode.LeftHand ? leftRot : rightRot;
            Vector3 handVel = heldNode == XRNode.LeftHand ? leftVel : rightVel;
            bool hasTrackedHand = heldNode == XRNode.LeftHand ? hasLeft : hasRight;
            bool stillGrabbing = heldNode == XRNode.LeftHand ? leftGrab : rightGrab;

            UpdateHeldTransform(handPos, handRot, hasTrackedHand);

            if (Time.time >= nextInteractTime)
            {
                if (heldByDesktop)
                {
                    if (desktopEJustPressed || desktopFireJustPressed)
                    {
                        ThrowBall(Vector3.zero);
                    }
                }
                else if (hasTrackedHand && !stillGrabbing)
                {
                    ThrowBall(handVel);
                }
            }
        }

        prevRightGrab = rightGrab;
        prevLeftGrab = leftGrab;
        prevDesktopE = desktopEPressed;
    }

    private void UpdatePreviousInputStates()
    {
        FactoryFunManager.GetHandGrabState(XRNode.RightHand, out _, out _, out _, out _, out bool rightGrab);
        FactoryFunManager.GetHandGrabState(XRNode.LeftHand, out _, out _, out _, out _, out bool leftGrab);
        prevRightGrab = rightGrab;
        prevLeftGrab = leftGrab;
        prevDesktopE = Keyboard.current != null && Keyboard.current.eKey.isPressed;
    }

    private void HandleGrabCheck(
        Vector3 rightPos, bool hasRight, bool rightGrab,
        Vector3 leftPos, bool hasLeft, bool leftGrab,
        bool desktopEJustPressed)
    {
        if (CurrentlyHeld != null || Time.time < nextInteractTime) return;

        bool rightJustPressed = rightGrab && !prevRightGrab;
        bool leftJustPressed = leftGrab && !prevLeftGrab;

        if (hasRight && rightJustPressed && CanHandGrabBall(rightPos))
        {
            PickUp(XRNode.RightHand, false);
            return;
        }

        if (hasLeft && leftJustPressed && CanHandGrabBall(leftPos))
        {
            PickUp(XRNode.LeftHand, false);
            return;
        }

        if (desktopEJustPressed && IsCameraLookingAtBall(3.4f, 18f))
        {
            PickUp(XRNode.RightHand, true);
        }
    }

    private bool CanHandGrabBall(Vector3 handWorldPos)
    {
        if (Vector3.Distance(handWorldPos, transform.position) <= 0.72f)
            return true;

        return IsCameraLookingAtBall(3.4f, 16f);
    }

    private bool IsCameraLookingAtBall(float maxDistance, float maxAngleDeg)
    {
        Camera cam = Camera.main;
        if (cam == null) return false;

        Vector3 toBall = transform.position - cam.transform.position;
        float dist = toBall.magnitude;
        if (dist > maxDistance || dist < 0.05f) return false;

        return Vector3.Angle(cam.transform.forward, toBall.normalized) <= maxAngleDeg;
    }

    private void PickUp(XRNode node, bool byDesktop)
    {
        isHeld = true;
        isThrown = false;
        heldNode = node;
        heldByDesktop = byDesktop;
        CurrentlyHeld = this;
        nextInteractTime = Time.time + 0.16f;
        scoredThisShot = false;
        transform.localScale = Vector3.one * 0.25f;
        NotifySlotVacatedIfNeeded();

        if (sphereCol != null) sphereCol.enabled = false;
        if (rb != null)
        {
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;
        }

        for (int i = 0; i < velSamples.Length; i++)
        {
            velSamples[i] = Vector3.zero;
        }
        velSampleIndex = 0;
        prevHeldWorldPos = transform.position;

        if (!byDesktop)
        {
            ISGGameManager.SendHaptic(node, 0.22f, 0.06f);
        }
    }

    private void UpdateHeldTransform(Vector3 handPos, Quaternion handRot, bool hasTrackedHand)
    {
        Vector3 targetPos;
        Quaternion targetRot;

        if (!heldByDesktop && hasTrackedHand)
        {
            Vector3 handForward = handRot * Vector3.forward;
            targetPos = handPos + handForward * 0.14f;
            targetRot = handRot;
        }
        else
        {
            Camera cam = Camera.main;
            if (cam != null)
            {
                targetPos = cam.transform.position + cam.transform.forward * 0.65f - cam.transform.up * 0.18f + cam.transform.right * 0.20f;
                targetRot = cam.transform.rotation;
            }
            else
            {
                targetPos = transform.position;
                targetRot = transform.rotation;
            }
        }

        float dt = Mathf.Max(Time.deltaTime, 0.004f);
        velSamples[velSampleIndex] = (targetPos - prevHeldWorldPos) / dt;
        velSampleIndex = (velSampleIndex + 1) % velSamples.Length;
        prevHeldWorldPos = targetPos;

        transform.position = targetPos;
        transform.rotation = targetRot;
    }

    private void ThrowBall(Vector3 deviceWorldVel)
    {
        isHeld = false;
        if (CurrentlyHeld == this) CurrentlyHeld = null;
        nextInteractTime = Time.time + 0.20f;

        Vector3 avgVel = Vector3.zero;
        for (int i = 0; i < velSamples.Length; i++)
        {
            avgVel += velSamples[i];
        }
        avgVel /= velSamples.Length;

        Vector3 launchVel = deviceWorldVel.sqrMagnitude > avgVel.sqrMagnitude ? deviceWorldVel : avgVel;
        if (launchVel.magnitude < 1.1f)
        {
            Camera cam = Camera.main;
            Vector3 dir = cam != null ? cam.transform.forward : Vector3.forward;
            launchVel = dir * 5.6f + Vector3.up * 4.7f;
        }
        else
        {
            launchVel = launchVel * 1.32f + Vector3.up * 0.85f;
            if (launchVel.magnitude > 14.5f)
            {
                launchVel = launchVel.normalized * 14.5f;
            }
        }

        // Potaya doğru atışlarda hafif ve doğal yön düzeltme yardımı
        if (hoopRimCenter != null)
        {
            Vector3 toHoop = hoopRimCenter.position - transform.position;
            Vector3 flatToHoop = new Vector3(toHoop.x, 0f, toHoop.z);
            Vector3 flatVel = new Vector3(launchVel.x, 0f, launchVel.z);
            float horizDist = flatToHoop.magnitude;

            if (horizDist >= 1.2f && horizDist <= 11.5f && flatVel.magnitude >= 1.5f)
            {
                float angle = Vector3.Angle(flatVel.normalized, flatToHoop.normalized);
                if (angle < 22f)
                {
                    Vector3 steeredFlat = Vector3.Lerp(flatVel.normalized, flatToHoop.normalized, 0.28f).normalized * flatVel.magnitude;
                    launchVel.x = steeredFlat.x;
                    launchVel.z = steeredFlat.z;
                }
            }
        }

        if (sphereCol != null) sphereCol.enabled = true;
        if (rb != null)
        {
            rb.isKinematic = false;
            rb.useGravity = true;
            rb.velocity = launchVel;
            Vector3 spinAxis = Vector3.Cross(Vector3.up, launchVel.normalized);
            if (spinAxis.sqrMagnitude > 0.001f)
            {
                rb.angularVelocity = spinAxis.normalized * -6.5f;
            }
        }

        releaseOrigin = transform.position;
        lastReleaseTime = Time.time;
        isThrown = true;
        scoredThisShot = false;
        NotifySlotVacatedIfNeeded();
        FactoryFunManager.RegisterThrownBall(this);

        if (!heldByDesktop)
        {
            ISGGameManager.SendHaptic(heldNode, 0.25f, 0.06f);
        }
        heldByDesktop = false;
    }

    private void HandleLifetimeAndRackVacancy()
    {
        if (!isThrown)
        {
            if (rackSlotIndex >= 0 && !hasVacatedRackSlot &&
                Vector3.Distance(transform.position, homeRackPosition) > 0.70f)
            {
                NotifySlotVacatedIfNeeded();
                isThrown = true;
                lastReleaseTime = Time.time;
                FactoryFunManager.RegisterThrownBall(this);
            }
            return;
        }

        if (transform.position.y < -1.5f || Vector3.Distance(transform.position, homeRackPosition) > 22f)
        {
            Destroy(gameObject);
            return;
        }

        float elapsed = Time.time - lastReleaseTime;
        if (elapsed >= ThrownLifetimeSeconds)
        {
            Destroy(gameObject);
            return;
        }

        if (elapsed >= ThrownLifetimeSeconds - 0.25f)
        {
            if (sphereCol != null) sphereCol.enabled = false;
            float fadeScale = Mathf.Clamp01((ThrownLifetimeSeconds - elapsed) / 0.25f) * 0.25f;
            transform.localScale = Vector3.one * fadeScale;
        }
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (isHeld || Time.time < nextBounceSoundTime) return;
        float speed = collision.relativeVelocity.magnitude;
        if (speed <= 1.1f) return;

        nextBounceSoundTime = Time.time + 0.08f;
        FactoryFunManager.PlayBasketballBounce(transform.position, speed);
    }
}
