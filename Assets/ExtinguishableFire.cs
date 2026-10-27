using UnityEngine;

public class ExtinguishableFire : MonoBehaviour
{
    [Header("Yangın Ayarları")]
    public float fireHealth = 100f;
    private ParticleSystem[] particleSystems;
    private bool isExtinguished = false;

    private void Awake()
    {
        // Objedeki ve altındaki tüm alev/duman partiküllerini yakala
        particleSystems = GetComponentsInChildren<ParticleSystem>();
    }

    public void Extinguish(float amount)
    {
        if (isExtinguished) return;

        fireHealth -= amount;

        if (fireHealth <= 0f)
        {
            isExtinguished = true;
            foreach (var ps in particleSystems)
            {
                ps.Stop();
            }
            // Söndükten 2 saniye sonra dumanlar bitince objeyi yok et
            Destroy(gameObject, 2f);
        }
    }

    // Yangın tüpünden gelen köpük/parçacık çarptığında söndürmeyi tetikler
    private void OnParticleCollision(GameObject other)
    {
        if (other.CompareTag("ExtinguisherSpray"))
        {
            Extinguish(10f * Time.deltaTime * 60f);
        }
    }
}