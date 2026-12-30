using TMPro;
using UnityEngine;

namespace VRGame.UI
{
    /// <summary>
    /// Attaches a localization key to any static TMP_Text in the Settings Menu UI.
    /// Automatically applies text from UiLocalizationManager at startup and on live reload.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TMP_Text))]
    public class UiLocalizedText : MonoBehaviour
    {
        [SerializeField] private string localizationKey = string.Empty;
        [SerializeField] private bool allowAutoFit = true;

        private TMP_Text _tmp;
        private string _defaultFallback;

        public string LocalizationKey => localizationKey;

        private void Awake()
        {
            CacheReferences();
            ApplyLocalization();
        }

        private void OnEnable()
        {
            CacheReferences();
            UiLocalizationManager.OnLocalizationReloaded += ApplyLocalization;
            ApplyLocalization();
        }

        private void OnDisable()
        {
            UiLocalizationManager.OnLocalizationReloaded -= ApplyLocalization;
        }

        public void ApplyLocalization()
        {
            CacheReferences();
            if (_tmp == null || string.IsNullOrEmpty(localizationKey))
                return;

            UiLocalizationManager.ApplyKey(_tmp, localizationKey, _defaultFallback, allowAutoFit);
        }

        public void SetKey(string key, bool autoFit = true)
        {
            localizationKey = key ?? string.Empty;
            allowAutoFit = autoFit;
            CacheReferences();
            ApplyLocalization();
        }

        private void CacheReferences()
        {
            if (_tmp == null)
                _tmp = GetComponent<TMP_Text>();
            if (_defaultFallback == null && _tmp != null)
                _defaultFallback = _tmp.text;
        }
    }
}
