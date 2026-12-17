using UnityEngine;

namespace Crystalforge.Gameplay.Enemies
{
    /// <summary>
    /// Clean world-space red health bar (#E53935 over dark backdrop) positioned neatly underneath each monster.
    /// Automatically compensates for parent scale so bars stay proportionate and readable during combat.
    /// </summary>
    public class EnemyHealthBar : MonoBehaviour
    {
        private static Material sharedBackdropMat;
        private static Material sharedFillMat;

        [SerializeField] private float barWidth = 1.55f;
        [SerializeField] private float barHeight = 0.22f;
        [SerializeField] private Vector3 worldOffsetUnderFeet = new Vector3(0f, 0.18f, -0.78f);

        private EnemyBase enemy;
        private Transform barRoot;
        private Transform fillTransform;

        public Transform BarRoot => barRoot;
        public Transform FillTransform => fillTransform;

        private void Awake()
        {
            enemy = GetComponent<EnemyBase>();
            EnsureBarCreated();
        }

        private void Start()
        {
            if (enemy == null) enemy = GetComponent<EnemyBase>();
            EnsureBarCreated();
            UpdateFill();
        }

        private void LateUpdate()
        {
            if (barRoot == null) return;
            if (enemy == null || !enemy.IsAlive)
            {
                barRoot.gameObject.SetActive(false);
                return;
            }

            // Position cleanly underneath the monster's feet (world-space offset independent of parent 2x scale)
            Vector3 worldPos = transform.position + worldOffsetUnderFeet;
            barRoot.position = worldPos;

            // Keep constant clean world scale regardless of parent transform scale or hit punch
            Vector3 parentScale = transform.lossyScale;
            barRoot.localScale = new Vector3(
                1f / Mathf.Max(0.05f, parentScale.x),
                1f / Mathf.Max(0.05f, parentScale.y),
                1f / Mathf.Max(0.05f, parentScale.z));

            Camera cam = Camera.main;
            if (cam != null)
            {
                barRoot.rotation = cam.transform.rotation;
            }

            UpdateFill();
        }

        private void EnsureBarCreated()
        {
            if (barRoot != null) return;
            EnsureSharedMaterials();

            var rootGo = new GameObject("EnemyHealthBar_Red");
            barRoot = rootGo.transform;
            barRoot.SetParent(transform, false);

            // Dark backdrop quad
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "HP_Backdrop";
            bg.transform.SetParent(barRoot, false);
            bg.transform.localPosition = Vector3.zero;
            bg.transform.localScale = new Vector3(barWidth + 0.08f, barHeight + 0.07f, 1f);
            Destroy(bg.GetComponent<Collider>());
            bg.GetComponent<MeshRenderer>().sharedMaterial = sharedBackdropMat;

            // Bright red HP fill (#E53935)
            var fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "HP_Fill_Red";
            fill.transform.SetParent(barRoot, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.015f);
            fill.transform.localScale = new Vector3(barWidth, barHeight, 1f);
            Destroy(fill.GetComponent<Collider>());
            fill.GetComponent<MeshRenderer>().sharedMaterial = sharedFillMat;
            fillTransform = fill.transform;
        }

        private void UpdateFill()
        {
            if (fillTransform == null || enemy == null || enemy.Stats == null) return;
            float maxHp = Mathf.Max(0.01f, enemy.Stats.MaxHealth);
            float ratio = Mathf.Clamp01(enemy.Stats.CurrentHealth / maxHp);

            fillTransform.localScale = new Vector3(barWidth * ratio, barHeight, 1f);
            fillTransform.localPosition = new Vector3(-barWidth * (1f - ratio) * 0.5f, 0f, -0.015f);
        }

        private static void EnsureSharedMaterials()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            if (sharedBackdropMat == null)
            {
                sharedBackdropMat = new Material(unlit);
                Color dark = new Color(0.08f, 0.09f, 0.11f, 0.92f);
                if (sharedBackdropMat.HasProperty("_BaseColor")) sharedBackdropMat.SetColor("_BaseColor", dark);
                sharedBackdropMat.color = dark;
            }
            if (sharedFillMat == null)
            {
                sharedFillMat = new Material(unlit);
                Color red = new Color(0.90f, 0.22f, 0.21f, 1f); // #E53935 crimson red
                if (sharedFillMat.HasProperty("_BaseColor")) sharedFillMat.SetColor("_BaseColor", red);
                sharedFillMat.color = red;
            }
        }
    }
}
