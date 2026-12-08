using UnityEngine;

/// <summary>
/// Fabrika dış bahçe çıkış kapısına (Wall Corridor) / Dis_zemin çıkış alanına eklenir.
/// Oyuncu dışarı çıktığında ISGGameManager'a haber verir.
/// </summary>
public class CourtyardExitTrigger : MonoBehaviour
{
    private Vector3 doorwayCenter = new Vector3(3.05f, 1.5f, 67.94f);
    private float cooldownTimer = 0f;

    private void Awake()
    {
        AlignToMainDoor();
    }

    private void Start()
    {
        AlignToMainDoor();
    }

    /// <summary>
    /// Bahçe çıkış trigger alanını Wall Corridor ana çıkış kapısına hizalar.
    /// </summary>
    public void AlignToMainDoor()
    {
        GameObject wallCorridor = GameObject.Find("Wall Corridor");
        if (wallCorridor != null)
        {
            doorwayCenter = wallCorridor.transform.TransformPoint(new Vector3(0.05f, 1.5f, 3.0f));
            transform.position = wallCorridor.transform.TransformPoint(new Vector3(-0.80f, 1.8f, 3.0f));
        }
        else
        {
            doorwayCenter = new Vector3(3.05f, 1.5f, 67.94f);
            transform.position = new Vector3(2.2f, 1.8f, 67.94f);
        }

        BoxCollider box = GetComponent<BoxCollider>();
        if (box == null) box = gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(5.5f, 4.5f, 7.5f);
    }

    private void Update()
    {
        if (cooldownTimer > 0f)
        {
            cooldownTimer -= Time.deltaTime;
            return;
        }

        if (ISGGameManager.Instance == null || ISGGameManager.Instance.IsGameOver || ISGGameManager.Instance.IsMissionComplete)
            return;

        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        float horizDist = Vector2.Distance(new Vector2(camPos.x, camPos.z), new Vector2(doorwayCenter.x, doorwayCenter.z));
        float heightDiff = Mathf.Abs(camPos.y - doorwayCenter.y);

        bool nearDoorwayOutside = (heightDiff < 3.0f && horizDist <= 3.6f && camPos.x <= 3.5f);
        bool steppedThroughDoor = (heightDiff < 4.0f && camPos.x < 2.6f && camPos.z > 62f && camPos.z < 74f);

        if (nearDoorwayOutside || steppedThroughDoor)
        {
            cooldownTimer = 0.5f;
            ISGGameManager.Instance.OnPlayerReachedCourtyard();
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        if (IsPlayer(other))
        {
            if (ISGGameManager.Instance != null)
            {
                ISGGameManager.Instance.OnPlayerReachedCourtyard();
            }
        }
    }

    private bool IsPlayer(Collider other)
    {
        if (other.CompareTag("Player")) return true;
        if (other.GetComponentInParent<CharacterController>() != null) return true;
        string n = other.name.ToLowerInvariant();
        return n.Contains("camera") || n.Contains("xr origin") || n.Contains("player");
    }
}
