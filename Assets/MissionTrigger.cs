using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class MissionTrigger : MonoBehaviour
{
    [Header("Görev Ayarlarý")]
    public int requiredBoxCount = 6;

    [Header("Arayüz (UI)")]
    public TextMeshProUGUI statusText;

    [Header("Patlama ve Yangýn Referanslarý")]
    public GameObject fireObject;
    public AudioSource explosionAudio;

    private HashSet<int> collectedBarrels = new HashSet<int>();
    private bool isMissionCompleted = false;

    private void Start()
    {
        UpdateUI();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("MissionBox") && !isMissionCompleted)
        {
            int instanceId = other.gameObject.GetInstanceID();

            if (!collectedBarrels.Contains(instanceId))
            {
                collectedBarrels.Add(instanceId);
                UpdateUI();

                if (collectedBarrels.Count >= requiredBoxCount)
                {
                    isMissionCompleted = true;
                    if (statusText != null)
                    {
                        statusText.text = "<color=red>TEHLÝKE! PATLAMA OLUÞTU!</color>";
                    }
                    StartMissionSequence();
                }
            }
        }
    }

    void UpdateUI()
    {
        if (statusText != null)
        {
            statusText.text = $"Taþýnan Varil: {collectedBarrels.Count} / {requiredBoxCount}";
        }
    }

    void StartMissionSequence()
    {
        if (fireObject != null)
        {
            fireObject.SetActive(true);
        }

        if (explosionAudio != null)
        {
            explosionAudio.Play();
        }
    }
}