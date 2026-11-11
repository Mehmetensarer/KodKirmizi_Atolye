using UnityEngine;
using TMPro;

public class ExtinguishableFire : MonoBehaviour
{
    [Header("Doğru Müdahale Ayarları")]
    [Tooltip("Bu yangını söndürecek doğru tüpün Tag adı (Örn: KirmiziTup veya SariTup)")]
    public string correctExtinguisherTag = "KirmiziTup";
    
    [Tooltip("Yangının tamamen sönmesi için gereken süre (saniye)")]
    public float extinguishDuration = 3.0f;
    private float currentExtinguishTime = 0f;

    [Header("Yanlış Müdahale (Ceza) Ayarları")]
    [Tooltip("İşaretliyse yanlış tüp sıkıldığında patlama olur (Üst Oda). İşaretsizse alevler büyür ve yayılır (1. Oda).")]
    public bool explodeOnWrongTube = false;

    [Tooltip("Yanlış tüp sıkıldığında devreye girecek 2. alev/yayılma objesi (Örn: fireeffect)")]
    public GameObject spreadOrExplosionObject;

    [Tooltip("Yanlış tüp patlama sesi (Üst oda için)")]
    public AudioSource explosionAudioSource;

    [Header("Arayüz (UI) Bildirimi")]
    public TextMeshProUGUI statusText;

    private bool isExtinguished = false;
    private bool penaltyTriggered = false;

    private void OnTriggerStay(Collider other)
    {
        if (isExtinguished) return;

        // 1. DOĞRU TÜP İLE MÜDAHALE EDİLİYORSA
        if (other.CompareTag(correctExtinguisherTag))
        {
            currentExtinguishTime += Time.deltaTime;

            // Alevi kademeli olarak küçült
            float scaleRatio = Mathf.Clamp01(1f - (currentExtinguishTime / extinguishDuration));
            transform.localScale = Vector3.one * Mathf.Max(scaleRatio, 0.1f);

            if (statusText != null)
            {
                statusText.text = "Doğru tüp! Yangın söndürülüyor...";
            }

            if (currentExtinguishTime >= extinguishDuration)
            {
                ExtinguishCompletely();
            }
        }
        // 2. YANLIŞ TÜP İLE MÜDAHALE EDİLİYORSA
        else if (IsWrongExtinguisher(other.tag) && !penaltyTriggered)
        {
            TriggerWrongExtinguisherPenalty();
        }
    }

    private bool IsWrongExtinguisher(string tagToCheck)
    {
        // Sahnedeki 3 tüp etiketinden biri mi kontrol et
        bool isAnyTube = (tagToCheck == "KirmiziTup" || tagToCheck == "SariTup" || tagToCheck == "SiyahTup");
        return isAnyTube && (tagToCheck != correctExtinguisherTag);
    }

    private void TriggerWrongExtinguisherPenalty()
    {
        penaltyTriggered = true;

        // Yayılan alevi (fireeffect) veya patlama efektini aktif et
        if (spreadOrExplosionObject != null)
        {
            spreadOrExplosionObject.SetActive(true);
        }

        if (explodeOnWrongTube)
        {
            // ÜST ODA: Doğrudan Patlama!
            if (explosionAudioSource != null)
            {
                explosionAudioSource.Play();
            }

            transform.localScale *= 2.5f; // Alev aniden devasa boyuta ulaşır

            if (statusText != null)
            {
                statusText.text = "HATA! Kimyasal yangına yanlış tüple müdahale ettin, PATLAMA OLDU!";
            }
        }
        else
        {
            // 1. ODA: Alevlerin Büyümesi ve Çevreye Sıçraması!
            transform.localScale *= 1.6f; // Mevcut alev büyür
            extinguishDuration += 3.0f;   // Artık söndürmek daha uzun sürer

            if (statusText != null)
            {
                statusText.text = "DİKKAT! Yanlış tüp kullandın, alevler çevredeki nesnelere sıçradı!";
            }
        }
    }

    private void ExtinguishCompletely()
    {
        isExtinguished = true;

        // Eğer yanlış tüple büyüyen 2. alev (fireeffect) açıldıysa onu da kapat
        if (spreadOrExplosionObject != null)
        {
            spreadOrExplosionObject.SetActive(false);
        }

        if (statusText != null)
        {
            statusText.text = "Tebrikler! Yangın doğru tüple güvenli şekilde söndürüldü.";
        }

        gameObject.SetActive(false);
    }
}