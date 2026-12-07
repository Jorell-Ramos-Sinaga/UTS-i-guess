using System.Collections;
using UnityEngine;

namespace Crystalforge.Gameplay.Base
{
    /// <summary>
    /// Minimal placeholder world-space Base HP indicator attached to PLACEHOLDER_Base.
    /// Updates the existing PLACEHOLDER_BaseLabel TextMesh whenever Base HP changes and
    /// switches to a clear BASE DEFEATED readout when HP reaches zero.
    /// Uses zero external assets or imported fonts.
    /// </summary>
    public class BaseHealthDisplay : MonoBehaviour
    {
        private static readonly int BaseColorPropertyId = Shader.PropertyToID("_BaseColor");

        [Header("References")]
        [SerializeField] private PlayerBaseHealth baseHealth;
        [SerializeField] private TextMesh worldLabel;
        [SerializeField] private Renderer crystalRenderer;

        [Header("Placeholder Colors")]
        [SerializeField] private Color healthyColor = new Color(0.45f, 0.85f, 1.0f, 1.0f);
        [SerializeField] private Color warningColor = new Color(1.0f, 0.78f, 0.28f, 1.0f);
        [SerializeField] private Color criticalColor = new Color(1.0f, 0.32f, 0.32f, 1.0f);
        [SerializeField] private Color damageFlashColor = new Color(1.0f, 0.25f, 0.25f, 1.0f);
        [SerializeField] private Color defeatedCrystalColor = new Color(0.45f, 0.12f, 0.12f, 1.0f);
        [SerializeField] private float damageFlashDuration = 0.18f;

        private MaterialPropertyBlock crystalBlock;
        private Coroutine flashCoroutine;

        public string CurrentLabelText => worldLabel != null ? worldLabel.text : string.Empty;

        private void Awake()
        {
            CacheReferences();
        }

        private void OnEnable()
        {
            CacheReferences();

            if (baseHealth != null)
            {
                baseHealth.OnHealthChanged += HandleHealthChanged;
                baseHealth.OnDamageApplied += HandleDamageApplied;
                baseHealth.OnBaseDefeated += HandleBaseDefeated;
            }

            RefreshLabel();
        }

        private void OnDisable()
        {
            if (baseHealth != null)
            {
                baseHealth.OnHealthChanged -= HandleHealthChanged;
                baseHealth.OnDamageApplied -= HandleDamageApplied;
                baseHealth.OnBaseDefeated -= HandleBaseDefeated;
            }
        }

        private void Start()
        {
            RefreshLabel();
        }

        public void RefreshLabel()
        {
            if (worldLabel == null || baseHealth == null) return;

            if (baseHealth.IsDefeated)
            {
                worldLabel.text = $"BASE DEFEATED\nHP: {baseHealth.CurrentHp} / {baseHealth.MaxHp}";
                worldLabel.color = criticalColor;
                ApplyCrystalColor(defeatedCrystalColor);
                return;
            }

            worldLabel.text = $"BASE HP: {baseHealth.CurrentHp} / {baseHealth.MaxHp}";

            float ratio = baseHealth.MaxHp > 0 ? (float)baseHealth.CurrentHp / baseHealth.MaxHp : 0f;
            if (ratio <= 0.25f)
            {
                worldLabel.color = criticalColor;
            }
            else if (ratio <= 0.55f)
            {
                worldLabel.color = warningColor;
            }
            else
            {
                worldLabel.color = healthyColor;
            }
        }

        private void HandleHealthChanged(int currentHp, int maxHp)
        {
            RefreshLabel();
        }

        private void HandleDamageApplied(int appliedDamage, int currentHp, int maxHp)
        {
            if (crystalRenderer == null || !isActiveAndEnabled) return;
            if (baseHealth != null && baseHealth.IsDefeated) return;

            if (flashCoroutine != null)
            {
                StopCoroutine(flashCoroutine);
            }
            flashCoroutine = StartCoroutine(DamageFlashRoutine());
        }

        private void HandleBaseDefeated()
        {
            if (flashCoroutine != null)
            {
                StopCoroutine(flashCoroutine);
                flashCoroutine = null;
            }

            RefreshLabel();
        }

        private IEnumerator DamageFlashRoutine()
        {
            ApplyCrystalColor(damageFlashColor);
            yield return new WaitForSeconds(damageFlashDuration);

            if (baseHealth != null && baseHealth.IsDefeated)
            {
                ApplyCrystalColor(defeatedCrystalColor);
            }
            else if (crystalRenderer != null)
            {
                crystalRenderer.SetPropertyBlock(null);
            }

            flashCoroutine = null;
        }

        private void ApplyCrystalColor(Color color)
        {
            if (crystalRenderer == null) return;
            crystalBlock ??= new MaterialPropertyBlock();
            crystalBlock.SetColor(BaseColorPropertyId, color);
            crystalRenderer.SetPropertyBlock(crystalBlock);
        }

        private void CacheReferences()
        {
            if (baseHealth == null)
            {
                baseHealth = GetComponent<PlayerBaseHealth>();
            }

            if (worldLabel == null)
            {
                Transform labelTransform = transform.Find("PLACEHOLDER_BaseLabel");
                if (labelTransform != null)
                {
                    worldLabel = labelTransform.GetComponent<TextMesh>();
                }
            }

            if (crystalRenderer == null)
            {
                Transform crystalTransform = transform.Find("PLACEHOLDER_BaseCrystal");
                if (crystalTransform != null)
                {
                    crystalRenderer = crystalTransform.GetComponent<Renderer>();
                }
            }
        }
    }
}
