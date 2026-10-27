using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class MissionTrigger : MonoBehaviour
{
    [Header("Görev Ayarları")]
    public int totalRequiredBarrels = 3;
    public int explosionThreshold = 2; // 2 kutu bırakıldıktan sonra kapıdan çıkınca patlar

    [Header("Arayüz (UI)")]
    public TextMeshProUGUI statusText;

    [Header("Patlama ve Yangın")]
    public GameObject fireObject;                  // 2. odadaki ateş objesi (FireHazard)
    public AudioSource explosionAudioSource;       // Ani ve yüksek patlama sesi

    private HashSet<int> collectedBarrels = new HashSet<int>();
    private bool readyForExplosion = false;
    private bool isExploded = false;

    private void Start()
    {
        UpdateUI();

        // Oyun başında ateş kapalı olsun
        if (fireObject != null)
        {
            fireObject.SetActive(false);
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // Sepete bırakılan kutunun tespiti
        if (other.CompareTag("MissionBox"))
        {
            int id = other.gameObject.GetInstanceID();

            if (!collectedBarrels.Contains(id))
            {
                collectedBarrels.Add(id);
                UpdateUI();

                // İstenen eşik miktarına (2 kutu) ulaşıldığında kapıdan çıkışı beklemeye al
                if (collectedBarrels.Count == explosionThreshold)
                {
                    readyForExplosion = true;
                    if (statusText != null)
                    {
                        statusText.text = "Son kutuyu almak için diğer odaya dönün!";
                    }
                }
            }
        }
    }

    // Kapı eşiğindeki DoorwayTrigger üzerinden çağrılır
    public void TriggerExplosionOnExit()
    {
        if (readyForExplosion && !isExploded)
        {
            isExploded = true;

            // 1. Ani ve yüksek patlama sesini çal
            if (explosionAudioSource != null)
            {
                explosionAudioSource.Play();
            }

            // 2. Yangın objesini aç ve arka plan alev sesini başlat
            if (fireObject != null)
            {
                fireObject.SetActive(true);

                AudioSource fireLoopAudio = fireObject.GetComponent<AudioSource>();
                if (fireLoopAudio != null)
                {
                    fireLoopAudio.Play();
                }
            }

            // 3. UI durum yazısını acil durum uyarısına çevir
            if (statusText != null)
            {
                statusText.text = "<color=red>DİKKAT! ATÖLYEDE PATLAMA ÇIKTI!</color>\nYangın tüpünü bulun!";
            }
        }
    }

    private void UpdateUI()
    {
        if (statusText != null && !readyForExplosion)
        {
            statusText.text = $"Taşınan Kutu: {collectedBarrels.Count} / {totalRequiredBarrels}";
        }
    }
}