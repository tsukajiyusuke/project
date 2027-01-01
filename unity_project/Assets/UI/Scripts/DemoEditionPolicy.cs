namespace VRGame.UI
{
    /// <summary>
    /// Single source of truth for PzSimDemo (Trial / Demo Edition) gating across PC and Quest 3.
    /// Full edition builds (without PZSIM_TRIAL defined) remain 100% bit-identical.
    ///
    /// Demo Edition rules:
    ///   - Identity: productName = "PzSimDemo", packageId = "com.bakunyu.PzSim.Demo"
    ///   - Menu UI: Tab 3 (詳細設定) ONLY; Tabs 0/1/2 (シーン・モーション / 自動遷移 / キャラクター) omitted
    ///   - Content: Initial scene/motion, initial body variant, initial outfit (cap OFF), initial hairstyle ONLY
    ///   - Voices: Idle-category (VoiceCategory.Idling) ONLY; Cum effect &amp; Climax countdown completely omitted
    ///   - Inputs &amp; VR Controller Guide: Speed/BPM, Scene/Motion cycling, and Cum trigger/clear omitted
    /// </summary>
    public static class DemoEditionPolicy
    {
        public const string DefineSymbol = "PZSIM_TRIAL";
        public const string DemoCompanyName = "bakunyu";
        public const string DemoProductName = "PzSimDemo";
        public const string DemoPackageId = "com.bakunyu.PzSim.Demo";
        public const int DemoAllowedTabIndex = 3; // Tab 3: 詳細設定

        /// <summary>EditMode / automated test hook so Demo behavior can be verified without recompiling defines.</summary>
        public static bool? DemoOverrideForTesting { get; set; }

        public static bool IsDemoEdition =>
            DemoOverrideForTesting ??
#if PZSIM_TRIAL
            true;
#else
            false;
#endif
    }
}
