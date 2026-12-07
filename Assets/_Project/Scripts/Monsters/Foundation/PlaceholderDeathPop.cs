using UnityEngine;
using UnityEngine.Rendering;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Minimal self-destroying primitive visual cue spawned when an enemy is defeated in combat.
    /// Uses a single colliderless Unity Sphere primitive — placeholder only.
    /// </summary>
    public class PlaceholderDeathPop : MonoBehaviour
    {
        private float duration = 0.22f;
        private float elapsed;
        private Vector3 startScale;

        public static void Spawn(Vector3 worldPosition, Material sourceMaterial, float initialScale = 0.65f)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "PLACEHOLDER_DeathPop";
            go.transform.position = worldPosition + Vector3.up * 0.55f;
            go.transform.localScale = Vector3.one * initialScale;

            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                Destroy(col);
            }

            Renderer rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                if (sourceMaterial != null)
                {
                    rend.sharedMaterial = sourceMaterial;
                }
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }

            PlaceholderDeathPop pop = go.AddComponent<PlaceholderDeathPop>();
            pop.startScale = go.transform.localScale;
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // Brief pop expansion followed by rapid shrink-out
            float scaleFactor = t < 0.3f
                ? Mathf.Lerp(1f, 1.35f, t / 0.3f)
                : Mathf.Lerp(1.35f, 0f, (t - 0.3f) / 0.7f);

            transform.localScale = startScale * scaleFactor;

            if (t >= 1f)
            {
                Destroy(gameObject);
            }
        }
    }
}
