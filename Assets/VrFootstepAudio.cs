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

    [Tooltip("Adım sesi seviyesi (1.5x artırılmış seviye)")]
    [Range(0f, 2f)]
    public float stepVolume = 1.30f;

    [Tooltip("Kaç metre yüründüğünde bir adım sesi çalacağı")]
    public float stepDistance = 0.65f;

    [Tooltip("Sesin çalması için gereken minimum yürüme hızı (m/s)")]
    public float minMoveSpeed = 0.25f;

    [Tooltip("Kafa sallanmasını filtrelemek için minimum kare başına hareket eşiği")]
    public float minFrameDelta = 0.004f;

    private AudioSource audioSource;
    private AudioClip boostedFootstepClip;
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
        audioSource.volume = 1.0f;
        if (stepVolume < 1.25f)
            stepVolume = 1.30f;

        if (footstepClip != null)
        {
            boostedFootstepClip = BuildBoostedClip(footstepClip, 1.5f);
        }
    }

    private void OnDestroy()
    {
        if (boostedFootstepClip != null)
        {
            Destroy(boostedFootstepClip);
            boostedFootstepClip = null;
        }
    }

    private static AudioClip BuildBoostedClip(AudioClip sourceClip, float gain)
    {
        if (sourceClip == null) return null;

        try
        {
            if (sourceClip.loadState != AudioDataLoadState.Loaded)
            {
                sourceClip.LoadAudioData();
            }

            int totalSamples = sourceClip.samples * sourceClip.channels;
            if (totalSamples <= 0) return null;

            float[] data = new float[totalSamples];
            if (!sourceClip.GetData(data, 0)) return null;

            for (int i = 0; i < data.Length; i++)
            {
                float amplified = data[i] * gain;
                if (amplified > 0.85f || amplified < -0.85f)
                {
                    amplified = (float)System.Math.Tanh(amplified);
                }
                data[i] = Mathf.Clamp(amplified, -0.98f, 0.98f);
            }

            AudioClip boosted = AudioClip.Create(
                sourceClip.name + "_Boosted1_5x",
                sourceClip.samples,
                sourceClip.channels,
                sourceClip.frequency,
                false);
            boosted.SetData(data, 0);
            return boosted;
        }
        catch
        {
            return null;
        }
    }

    private void Update()
    {
        AudioClip clipToPlay = boostedFootstepClip != null ? boostedFootstepClip : footstepClip;
        if (clipToPlay == null) return;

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
                audioSource.PlayOneShot(clipToPlay, Mathf.Clamp01(stepVolume));
            }
        }
        else
        {
            accumulatedDistance = 0f;
        }
    }
}
