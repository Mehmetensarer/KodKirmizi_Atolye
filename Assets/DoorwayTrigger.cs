using UnityEngine;

public class DoorwayTrigger : MonoBehaviour
{
    public MissionTrigger missionTrigger;

    private void Awake()
    {
        // VR'da ışınlanma (Teleport) veya hızlı yürüme sırasında ıskalamaması için kapı trigger kalınlığını artır
        if (transform.localScale.z < 1.2f)
        {
            Vector3 s = transform.localScale;
            s.z = 1.5f;
            transform.localScale = s;
        }
    }

    private void Update()
    {
        if (missionTrigger == null || !missionTrigger.IsReadyForExplosion || missionTrigger.IsExploded)
            return;

        if (Camera.main != null)
        {
            float dist = Vector3.Distance(Camera.main.transform.position, transform.position);
            if (dist <= 2.6f)
            {
                missionTrigger.TriggerExplosionOnExit();
            }
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // XR Karakteri, Controller veya Kamera geçtiğinde tetikle
        if (other.CompareTag("Player") || other.GetComponentInParent<CharacterController>() != null || other.name.Contains("Camera") || other.name.Contains("XR"))
        {
            if (missionTrigger != null)
            {
                missionTrigger.TriggerExplosionOnExit();
            }
        }
    }
}
