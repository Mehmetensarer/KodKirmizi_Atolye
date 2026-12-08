using UnityEngine;
using TMPro;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Üst kat mutfakta mahsur kalan çalışanın (Mahsur_Kalan_Calisan) üzerinde bulunur.
/// VR'da yanına yaklaşarak veya etkileşimle kurtarmayı destekler.
/// </summary>
public class TrappedWorkerTrigger : MonoBehaviour
{
    [Tooltip("Çalışanın başının üzerindeki durum yazısı")]
    public TextMeshPro overheadText;

    [Tooltip("VR oyuncusu bu mesafeye (metre) yaklaştığında otomatik kurtarır")]
    public float rescueDistance = 2.6f;

    private XRBaseInteractable interactable;
    private bool rescued = false;
    private float nextWarnTime = 0f;
    private bool appliedOverlayMaterial = false;

    private void Awake()
    {
        interactable = GetComponent<XRBaseInteractable>();
        if (interactable == null)
        {
            interactable = gameObject.AddComponent<XRSimpleInteractable>();
        }
    }

    private void Start()
    {
        ConfigureOverheadLabel();
    }

    private void ConfigureOverheadLabel()
    {
        if (overheadText == null) return;

        overheadText.transform.localPosition = new Vector3(0f, 2.55f, 0f);
        overheadText.rectTransform.sizeDelta = new Vector2(2.4f, 0.8f);
        overheadText.alignment = TextAlignmentOptions.Center;
        overheadText.fontSize = 0.9f;
        overheadText.enableWordWrapping = true;

        if (!appliedOverlayMaterial)
        {
            ISGGameManager.MakeTmpAlwaysVisible(overheadText);
            appliedOverlayMaterial = true;
        }
    }

    private void OnEnable()
    {
        if (interactable != null)
        {
            interactable.selectEntered.AddListener(OnInteracted);
            interactable.activated.AddListener(OnActivated);
        }
    }

    private void OnDisable()
    {
        if (interactable != null)
        {
            interactable.selectEntered.RemoveListener(OnInteracted);
            interactable.activated.RemoveListener(OnActivated);
        }
    }

    private void Update()
    {
        if (rescued) return;

        ISGGameManager gm = ISGGameManager.Instance;

        if (overheadText != null)
        {
            if (!appliedOverlayMaterial)
            {
                ConfigureOverheadLabel();
            }

            if (gm != null)
            {
                if (gm.requireUpperFireExtinguishedForRescue && !gm.IsUpperFireExtinguished)
                {
                    overheadText.text = "<b>Mahsur Kalan Çalışan</b>\n<color=#FFD54F><size=78%>Önce mutfaktaki sıvı/yağ yangınını uygun tüple söndür</size></color>";
                }
                else
                {
                    overheadText.text = "<color=#4CFF88><b>Mahsur Kalan Çalışan</b></color>\n<size=78%>Kurtarmak için yanına yaklaş</size>";
                }
            }
        }

        Camera cam = Camera.main;
        if (cam != null)
        {
            Vector3 camPos = cam.transform.position;
            float heightDiff = Mathf.Abs(camPos.y - (transform.position.y + 1.2f));
            float horizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(transform.position.x, transform.position.z));

            if (heightDiff < 2.5f && horizDist <= rescueDistance)
            {
                if (gm != null)
                {
                    bool blockedByFire = gm.requireUpperFireExtinguishedForRescue && !gm.IsUpperFireExtinguished;
                    if (!blockedByFire)
                    {
                        gm.TryRescueWorker();
                    }
                    else if (Time.time >= nextWarnTime)
                    {
                        nextWarnTime = Time.time + 2.5f;
                        gm.TryRescueWorker();
                    }
                }
            }

            // Tam 3 boyutlu olarak VR kameraya dönük kal
            if (overheadText != null)
            {
                Vector3 lookDir = overheadText.transform.position - camPos;
                if (lookDir.sqrMagnitude > 0.001f)
                    overheadText.transform.rotation = Quaternion.LookRotation(lookDir);
            }
        }
    }

    private void OnInteracted(UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs args)
    {
        if (ISGGameManager.Instance != null)
            ISGGameManager.Instance.TryRescueWorker();
    }

    private void OnActivated(UnityEngine.XR.Interaction.Toolkit.ActivateEventArgs args)
    {
        if (ISGGameManager.Instance != null)
            ISGGameManager.Instance.TryRescueWorker();
    }

    private void OnTriggerEnter(Collider other)
    {
        if (rescued) return;

        if (IsPlayerOrHand(other))
        {
            if (ISGGameManager.Instance != null)
                ISGGameManager.Instance.TryRescueWorker();
        }
    }

    private bool IsPlayerOrHand(Collider other)
    {
        if (other.CompareTag("Player")) return true;
        if (other.GetComponentInParent<CharacterController>() != null) return true;
        string n = other.name.ToLowerInvariant();
        return n.Contains("camera") || n.Contains("hand") || n.Contains("controller") || n.Contains("xr origin");
    }

    public void MarkRescuedVisuals()
    {
        rescued = true;
        if (overheadText != null)
        {
            overheadText.text = "Çalışan Kurtarıldı";
            overheadText.color = Color.green;
        }
        Invoke(nameof(HideWorker), 1.5f);
    }

    private void HideWorker()
    {
        gameObject.SetActive(false);
    }
}
