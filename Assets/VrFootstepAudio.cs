using UnityEngine;

/// <summary>
/// Oyuncu sadece yatay düzlemde (X, Z) hareket ettiğinde / adım attığında yürüme sesi çalar.
/// Durduğu anda adım sesi kesilir. Işınlanma (Teleport) gibi ani büyük sıçramalarda hatalı ses çalmaz.
/// </summary>
public class VrFootstepAudio : MonoBehaviour
{
    [Header("Ses Ayarları")]
    [Tooltip("Yürüme / adım sesi klibi (Örn: Assets/SciFi Warehouse Kit/Demo/Audio/SFX/footstep.wav)")]
    public AudioClip footstepClip;

    [Tooltip("Adım sesi seviyesi (0 - 1)")]
    [Range(0f, 1f)]
    public float stepVolume = 0.85f;

    [Tooltip("Kaç metre yüründüğünde bir adım sesi çalacağı")]
    public float stepDistance = 0.65f;

    [Tooltip("Sesin çalması için gereken minimum yürüme hızı (m/s)")]
    public float minMoveSpeed = 0.25f;

    [Tooltip("Kafa sallanmasını filtrelemek için minimum kare başına hareket eşiği")]
    public float minFrameDelta = 0.004f;

    private AudioSource audioSource;
    private Vector3 lastHorizontalPos;
    private float accumulatedDistance = 0f;
    private bool initialized = false;

    private void Awake()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }
        audioSource.playOnAwake = false;
        audioSource.loop = false;
        audioSource.mute = false;
        audioSource.spatialBlend = 0f; // Oyuncunun kendi adımları 2D stereo
        if (stepVolume < 0.85f)
            stepVolume = 0.85f;
    }

    private void Update()
    {
        if (footstepClip == null) return;

        Transform tracked = Camera.main != null ? Camera.main.transform : transform;
        Vector3 currentHoriz = new Vector3(tracked.position.x, 0f, tracked.position.z);

        if (!initialized)
        {
            lastHorizontalPos = currentHoriz;
            initialized = true;
            return;
        }

        float deltaDist = Vector3.Distance(currentHoriz, lastHorizontalPos);
        lastHorizontalPos = currentHoriz;

        // Teleport gibi tek karede > 1.5m sıçramaları yürüme sayma
        if (deltaDist > 1.5f)
        {
            accumulatedDistance = 0f;
            return;
        }

        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
        float horizontalSpeed = deltaDist / dt;

        // Sadece oyuncu gerçekte yürürken adım mesafesini biriktir; durunca sıfırla
        if (horizontalSpeed > minMoveSpeed && deltaDist > minFrameDelta)
        {
            accumulatedDistance += deltaDist;
            if (accumulatedDistance >= stepDistance)
            {
                accumulatedDistance = 0f;
                audioSource.pitch = Random.Range(0.92f, 1.08f);
                audioSource.PlayOneShot(footstepClip, stepVolume);
            }
        }
        else
        {
            accumulatedDistance = 0f;
        }
    }
}
