using UnityEngine;

public class DoorwayTrigger : MonoBehaviour
{
    public MissionTrigger missionTrigger;

    private void OnTriggerEnter(Collider other)
    {
        // XR Karakteri, Controller veya Kamera geçtiğinde tetikle
        if (other.CompareTag("Player") || other.GetComponentInParent<CharacterController>() != null || other.name.Contains("Camera"))
        {
            if (missionTrigger != null)
            {
                missionTrigger.TriggerExplosionOnExit();
            }
        }
    }
}