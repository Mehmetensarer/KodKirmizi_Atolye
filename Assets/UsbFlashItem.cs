using UnityEngine;
using TMPro;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Alt kat ofisteki USBKey_Red objesine eklenir.
/// Oyuncu 2. aşamada USB'nin yanına yaklaştığında otomatik alınır ve sahneden kaybolur.
/// </summary>
public class UsbFlashItem : MonoBehaviour
{
    [Tooltip("VR oyuncusu bu mesafeye (metre) yaklaştığında Flash Disk otomatik alınır")]
    public float pickupDistance = 2.2f;

    private XRGrabInteractable grabInteractable;
    private TextMeshPro infoLabel;
    private bool collected = false;
    private float nextWarnTime = 0f;
    private bool appliedOverlayMaterial = false;

    private void Awake()
    {
        grabInteractable = GetComponent<XRGrabInteractable>();
        if (grabInteractable != null)
        {
            grabInteractable.enabled = false;
        }

        ConfigureLabel();
    }

    private void Start()
    {
        ConfigureLabel();
    }

    private void ConfigureLabel()
    {
        if (infoLabel == null)
        {
            Transform labelTr = transform.Find("USB_Bilgi_Yazisi");
            if (labelTr != null)
            {
                infoLabel = labelTr.GetComponent<TextMeshPro>();
            }
        }

        if (infoLabel != null)
        {
            infoLabel.transform.localPosition = new Vector3(0f, 0.42f, 0f);
            infoLabel.rectTransform.sizeDelta = new Vector2(1.8f, 0.6f);
            infoLabel.alignment = TextAlignmentOptions.Center;
            infoLabel.fontSize = 0.52f;
            infoLabel.enableWordWrapping = true;
            infoLabel.text = "Flash Disk\nAlmak için yanına yaklaş";

            if (!appliedOverlayMaterial)
            {
                ISGGameManager.MakeTmpAlwaysVisible(infoLabel);
                appliedOverlayMaterial = true;
            }

            // Görev henüz başlamadıysa oyun başında etiket görünmesin
            infoLabel.gameObject.SetActive(false);
        }
    }

    private void Update()
    {
        if (collected) return;

        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        ISGGameManager gm = ISGGameManager.Instance;

        if (infoLabel != null)
        {
            if (!appliedOverlayMaterial)
            {
                ConfigureLabel();
            }

            bool shouldShowLabel = (gm != null && gm.IsPhase2Active && gm.IsWorkerRescued && !collected);
            if (infoLabel.gameObject.activeSelf != shouldShowLabel)
            {
                infoLabel.gameObject.SetActive(shouldShowLabel);
            }

            if (shouldShowLabel)
            {
                if (!gm.IsOfficeFireExtinguished)
                    infoLabel.text = "<b>Flash Disk</b>\n<color=#55DDFF><size=78%>Önce kapıdaki elektrik panosu yangınını uygun tüple söndür</size></color>";
                else
                    infoLabel.text = "<color=#4CFF88><b>Flash Disk</b></color>\n<size=78%>Almak için yanına yaklaş</size>";

                // Tam 3 boyutlu olarak oyuncunun kamerasına dönük kal
                Vector3 lookDir = infoLabel.transform.position - camPos;
                if (lookDir.sqrMagnitude > 0.001f)
                    infoLabel.transform.rotation = Quaternion.LookRotation(lookDir);
            }
        }

        if (gm == null || !gm.IsPhase2Active)
            return;

        float heightDiff = Mathf.Abs(camPos.y - (transform.position.y + 1.0f));
        float horizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(transform.position.x, transform.position.z));

        if (heightDiff < 2.5f && horizDist <= pickupDistance)
        {
            if (!gm.IsWorkerRescued || gm.IsOfficeFireExtinguished)
            {
                gm.OnUsbAttemptedToCollect(this);
            }
            else if (Time.time >= nextWarnTime)
            {
                nextWarnTime = Time.time + 2.5f;
                gm.OnUsbAttemptedToCollect(this);
            }
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (collected) return;
        if (ISGGameManager.Instance == null || !ISGGameManager.Instance.IsPhase2Active) return;

        if (IsPlayerOrHand(other))
        {
            ISGGameManager.Instance.OnUsbAttemptedToCollect(this);
        }
    }

    private bool IsPlayerOrHand(Collider other)
    {
        if (other.CompareTag("Player")) return true;
        if (other.GetComponentInParent<CharacterController>() != null) return true;
        string n = other.name.ToLowerInvariant();
        return n.Contains("camera") || n.Contains("hand") || n.Contains("controller") || n.Contains("interactor") || n.Contains("xr origin");
    }

    public void MarkCollected()
    {
        collected = true;
        gameObject.SetActive(false);
    }
}
