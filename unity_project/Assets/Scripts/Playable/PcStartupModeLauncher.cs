using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// Launch mode selected by the user (or CLI flag) on Windows PC Standalone startup.
    /// </summary>
    public enum PcStartupLaunchMode
    {
        AskUser = 0,
        Vr = 1,
        Pc = 2,
        Cancel = 3
    }

    /// <summary>
    /// Localized labels shown in the Windows PC startup mode selection dialog.
    /// Optional translator overrides can be provided under "startup.*" in Localization/&lt;lang&gt;.json.
    /// </summary>
    public struct PcStartupDialogTexts
    {
        public string WindowTitle;
        public string MainInstruction;
        public string Content;
        public string VrButtonTitle;
        public string VrButtonDescription;
        public string PcButtonTitle;
        public string PcButtonDescription;
        public string FallbackMessageBoxPrompt;
        public string VrFailedInstruction;
        public string VrFailedContent;
        public string RetryVrButtonTitle;
        public string RetryVrButtonDescription;
    }

    /// <summary>
    /// Windows PC Standalone startup launcher that prompts the user to choose between
    /// VR mode (OpenXR) and PC mode (Desktop) BEFORE loading MilltinaPlayableScene or
    /// starting any OpenXR runtime (SteamVR / Meta Quest Link / Virtual Desktop).
    ///
    /// Platform isolation:
    ///   - Quest 3 / Android: completely inactive (Android keeps XR InitManagerOnStart = true).
    ///   - Unity Editor / Batchmode: never displays native dialogs or blocks automation.
    ///   - Windows PC Standalone (PzSim.exe): shows native Win32 TaskDialogIndirect with
    ///     Command Link buttons (graceful MessageBoxW fallback), supports CLI flags (--vr / --pc),
    ///     initializes OpenXR on-demand when VR is selected, and tears down OpenXR cleanly on exit.
    /// </summary>
    public static class PcStartupModeLauncher
    {
        public static PcStartupLaunchMode SelectedMode { get; private set; } = PcStartupLaunchMode.AskUser;
        public static bool IsXrInitializedByLauncher { get; private set; }

        /// <summary>
        /// Parses optional command-line overrides (--vr / -vr / --openxr or --pc / -pc / --desktop).
        /// Returns AskUser when no explicit flag is provided.
        /// </summary>
        public static PcStartupLaunchMode ParseCommandLineOverride(string[] args)
        {
            if (args == null)
                return PcStartupLaunchMode.AskUser;

            for (int i = 0; i < args.Length; i++)
            {
                string raw = args[i];
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string token = raw.Trim();
                if (string.Equals(token, "--vr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "-vr", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "--openxr", StringComparison.OrdinalIgnoreCase))
                {
                    return PcStartupLaunchMode.Vr;
                }
                if (string.Equals(token, "--pc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "-pc", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "--desktop", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "--novr", StringComparison.OrdinalIgnoreCase))
                {
                    return PcStartupLaunchMode.Pc;
                }
            }
            return PcStartupLaunchMode.AskUser;
        }

        /// <summary>
        /// Resolves localized startup dialog strings without touching TMP_Settings (safe in BeforeSplashScreen).
        /// Reads optional "startup.*" keys from Localization/&lt;lang&gt;.json when present, otherwise uses
        /// clean Japanese defaults (or English defaults when languageCode starts with "en").
        /// </summary>
        public static PcStartupDialogTexts ResolveDialogTexts(string languageCode = null, string localizationDirOverride = null)
        {
            string lang = string.IsNullOrWhiteSpace(languageCode)
                ? UiLocalizationManager.DefaultLanguageCode
                : languageCode.Trim();
            bool isEnglishFallback = lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);

            string appTitle = string.IsNullOrWhiteSpace(Application.productName) ? "PzSim" : Application.productName;
            var texts = isEnglishFallback
                ? new PcStartupDialogTexts
                {
                    WindowTitle = appTitle,
                    MainInstruction = "Select Launch Mode",
                    Content = "Choose whether to launch in VR (OpenXR) or PC (Desktop) mode.",
                    VrButtonTitle = "Launch in VR Mode (OpenXR)",
                    VrButtonDescription = "Play with a VR headset (SteamVR / Meta Quest Link / Virtual Desktop, etc.)",
                    PcButtonTitle = "Launch in PC Mode (Desktop)",
                    PcButtonDescription = "Play on a standard PC monitor with mouse and keyboard",
                    FallbackMessageBoxPrompt =
                        "Select Launch Mode:\n\n" +
                        "[Yes]  VR Mode (OpenXR)\n" +
                        "[No]   PC Mode (Desktop)\n" +
                        "[Cancel] Exit",
                    VrFailedInstruction = "Could not initialize VR (OpenXR)",
                    VrFailedContent = "Please check that your VR headset and OpenXR runtime (SteamVR / Meta Quest Link / Virtual Desktop, etc.) are running and connected.",
                    RetryVrButtonTitle = "Retry VR Mode (OpenXR)",
                    RetryVrButtonDescription = "Try initializing OpenXR again"
                }
                : new PcStartupDialogTexts
                {
                    WindowTitle = appTitle,
                    MainInstruction = "起動モードを選択してください",
                    Content = "VR（OpenXR）または PC（デスクトップ）のどちらで起動するか選択してください。",
                    VrButtonTitle = "VR モードで起動 (OpenXR)",
                    VrButtonDescription = "VR ヘッドセット（SteamVR / Meta Quest Link / Virtual Desktop 等）でプレイします",
                    PcButtonTitle = "PC モードで起動 (デスクトップ)",
                    PcButtonDescription = "通常の PC モニターとマウス・キーボードでプレイします",
                    FallbackMessageBoxPrompt =
                        "起動モードを選択してください。\n\n" +
                        "「はい」：VR モードで起動 (OpenXR)\n" +
                        "「いいえ」：PC モードで起動 (デスクトップ)\n" +
                        "「キャンセル」：終了",
                    VrFailedInstruction = "VR（OpenXR）を初期化できませんでした",
                    VrFailedContent = "VR ヘッドセットまたは OpenXR ランタイム（SteamVR / Meta Quest Link / Virtual Desktop 等）が起動・接続されているか確認してください。",
                    RetryVrButtonTitle = "再試行（VR モードで起動）",
                    RetryVrButtonDescription = "OpenXR の初期化をもう一度試します"
                };

            string locDir = !string.IsNullOrEmpty(localizationDirOverride)
                ? localizationDirOverride
                : UiLocalizationManager.GetStreamingLocalizationDir();
            string jsonPath = Path.Combine(locDir, lang + ".json");

            if (!string.IsNullOrEmpty(jsonPath) && File.Exists(jsonPath))
            {
                string raw = UiLocalizationManager.TryReadUtf8File(jsonPath);
                if (!string.IsNullOrEmpty(raw))
                {
                    try
                    {
                        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
                        var parser = new UiLocalizationManager.FlatJsonParser(raw);
                        parser.ParseRootObject(parsed);

                        ApplyOverride(parsed, "startup.title", ref texts.WindowTitle);
                        ApplyOverride(parsed, "startup.header", ref texts.MainInstruction);
                        ApplyOverride(parsed, "startup.message", ref texts.Content);
                        ApplyOverride(parsed, "startup.vr_button", ref texts.VrButtonTitle);
                        ApplyOverride(parsed, "startup.vr_desc", ref texts.VrButtonDescription);
                        ApplyOverride(parsed, "startup.pc_button", ref texts.PcButtonTitle);
                        ApplyOverride(parsed, "startup.pc_desc", ref texts.PcButtonDescription);
                        ApplyOverride(parsed, "startup.vr_failed_header", ref texts.VrFailedInstruction);
                        ApplyOverride(parsed, "startup.vr_failed_message", ref texts.VrFailedContent);
                        ApplyOverride(parsed, "startup.retry_vr_button", ref texts.RetryVrButtonTitle);
                        ApplyOverride(parsed, "startup.retry_vr_desc", ref texts.RetryVrButtonDescription);
                    }
                    catch
                    {
                        // Ignore malformed JSON here; UiLocalizationManager handles formal error logging.
                    }
                }
            }

            return texts;
        }

        private static void ApplyOverride(Dictionary<string, string> parsed, string key, ref string target)
        {
            if (parsed.TryGetValue(key, out string val) && !string.IsNullOrWhiteSpace(val))
                target = val.Trim();
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        // =========================================================================
        // Win32 Native TaskDialogIndirect (comctl32 v6, Pack=1 exact SDK layout)
        // =========================================================================

        private const uint TDF_ALLOW_DIALOG_CANCELLATION = 0x0008;
        private const uint TDF_USE_COMMAND_LINKS = 0x0010;
        private const uint TDCBF_CANCEL_BUTTON = 0x0008;
        private const int IDCANCEL = 2;
        private const int IDYES = 6;
        private const int IDNO = 7;
        private const int BtnIdVr = 1001;
        private const int BtnIdPc = 1002;
        private const int BtnIdRetryVr = 1003;
        private const uint MB_YESNOCANCEL = 0x00000003;
        private const uint MB_ICONQUESTION = 0x00000020;
        private const uint MB_ICONWARNING = 0x00000030;
        private const uint MB_TOPMOST = 0x00040000;
        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;

        // MAKEINTRESOURCEW(-1) == (IntPtr)0xFFFF (zero-extended 16-bit resource ID on x64/x86)
        private static readonly IntPtr TdWarningIcon = new IntPtr(0xFFFF);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct TASKDIALOG_BUTTON
        {
            public int nButtonID;
            public IntPtr pszButtonText;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct TASKDIALOGCONFIG
        {
            public uint cbSize;
            public IntPtr hwndParent;
            public IntPtr hInstance;
            public uint dwFlags;
            public uint dwCommonButtons;
            public IntPtr pszWindowTitle;
            public IntPtr hMainIcon;
            public IntPtr pszMainInstruction;
            public IntPtr pszContent;
            public uint cButtons;
            public IntPtr pButtons;
            public int nDefaultButton;
            public uint cRadioButtons;
            public IntPtr pRadioButtons;
            public int nDefaultRadioButton;
            public IntPtr pszVerificationText;
            public IntPtr pszExpandedInformation;
            public IntPtr pszExpandedControlText;
            public IntPtr pszCollapsedControlText;
            public IntPtr hFooterIcon;
            public IntPtr pszFooter;
            public IntPtr pfCallback;
            public IntPtr lpCallbackData;
            public uint cxWidth;
        }

        public static int TaskDialogConfigStructSize => Marshal.SizeOf<TASKDIALOGCONFIG>();
        public static int TaskDialogButtonStructSize => Marshal.SizeOf<TASKDIALOG_BUTTON>();
#endif

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("comctl32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int TaskDialogIndirect(
            ref TASKDIALOGCONFIG pTaskConfig,
            out int pnButton,
            out int pnRadioButton,
            out bool pfVerificationFlagChecked);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentProcessId();

        private static bool _promptCompleted;
        private static bool _deferredToBeforeSceneLoad;
        private static uint _enumTargetPid;
        private static IntPtr _foundUnityHwnd;

        [AOT.MonoPInvokeCallback(typeof(EnumWindowsProc))]
        private static bool EnumUnityWindowCallback(IntPtr hWnd, IntPtr lParam)
        {
            GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid != _enumTargetPid)
                return true;

            var sb = new System.Text.StringBuilder(64);
            if (GetClassNameW(hWnd, sb, sb.Capacity) > 0 &&
                string.Equals(sb.ToString(), "UnityWndClass", StringComparison.Ordinal))
            {
                _foundUnityHwnd = hWnd;
                return false;
            }
            return true;
        }

        private static IntPtr FindUnityPlayerWindow()
        {
            try
            {
                _enumTargetPid = GetCurrentProcessId();
                _foundUnityHwnd = IntPtr.Zero;
                EnumWindows(EnumUnityWindowCallback, IntPtr.Zero);
                return _foundUnityHwnd;
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void OnBeforeSplashScreen()
        {
            if (Application.isBatchMode)
                return;

            // Ensure XRGeneralSettings preloaded instance is ready; otherwise defer cleanly to BeforeSceneLoad.
            if (XRGeneralSettings.Instance == null || XRGeneralSettings.Instance.Manager == null)
            {
                _deferredToBeforeSceneLoad = true;
                return;
            }

            RunInteractiveLaunchFlow();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void OnBeforeSceneLoad()
        {
            if (Application.isBatchMode)
                return;

            if (_deferredToBeforeSceneLoad && !_promptCompleted)
            {
                _deferredToBeforeSceneLoad = false;
                RunInteractiveLaunchFlow();
            }

            if (SelectedMode == PcStartupLaunchMode.Vr && IsXrInitializedByLauncher)
            {
                XRManagerSettings manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
                if (manager != null && manager.activeLoader != null)
                {
                    manager.StartSubsystems();
                    Debug.Log($"PC_STARTUP_MODE: VR (OpenXR) subsystems started (isDeviceActive={XRSettings.isDeviceActive})");
                }
            }
            else if (SelectedMode == PcStartupLaunchMode.Pc)
            {
                Debug.Log($"PC_STARTUP_MODE: PC (Desktop) mode active (XR skipped, isDeviceActive={XRSettings.isDeviceActive})");
            }
        }

        private static void RunInteractiveLaunchFlow()
        {
            if (_promptCompleted)
                return;
            _promptCompleted = true;

            PcStartupLaunchMode cliChoice = ParseCommandLineOverride(Environment.GetCommandLineArgs());
            string langCode = UiLocalizationManager.DefaultLanguageCode;
            if (AdvancedSettingsController.TryReadPersistedLanguageCode(out string persistedLang))
                langCode = persistedLang;
            PcStartupDialogTexts texts = ResolveDialogTexts(langCode);

            IntPtr unityHwnd = FindUnityPlayerWindow();
            bool hidUnityWindow = false;
            if (cliChoice == PcStartupLaunchMode.AskUser && unityHwnd != IntPtr.Zero && IsWindowVisible(unityHwnd))
            {
                ShowWindow(unityHwnd, SW_HIDE);
                hidUnityWindow = true;
            }

            PcStartupLaunchMode choice = cliChoice != PcStartupLaunchMode.AskUser
                ? cliChoice
                : ShowModeSelectionDialog(texts);

            if (choice == PcStartupLaunchMode.Cancel)
            {
                DeinitializeXrSafe();
                ExitCleanlyBeforeLaunch();
                return;
            }

            if (choice == PcStartupLaunchMode.Vr)
            {
                while (true)
                {
                    if (TryInitializeXrLoader())
                    {
                        SelectedMode = PcStartupLaunchMode.Vr;
                        IsXrInitializedByLauncher = true;
                        Application.quitting -= HandleApplicationQuitting;
                        Application.quitting += HandleApplicationQuitting;
                        break;
                    }

                    DeinitializeXrSafe();

                    if (cliChoice == PcStartupLaunchMode.Vr)
                    {
                        Debug.LogWarning("PC_STARTUP_MODE: CLI --vr requested, but OpenXR failed to initialize; falling back to PC mode.");
                        SelectedMode = PcStartupLaunchMode.Pc;
                        break;
                    }

                    PcStartupLaunchMode retryChoice = ShowVrInitFailedDialog(texts);
                    if (retryChoice == PcStartupLaunchMode.Vr)
                        continue;
                    if (retryChoice == PcStartupLaunchMode.Pc)
                    {
                        SelectedMode = PcStartupLaunchMode.Pc;
                        break;
                    }

                    ExitCleanlyBeforeLaunch();
                    return;
                }
            }
            else
            {
                DeinitializeXrSafe();
                SelectedMode = PcStartupLaunchMode.Pc;
            }

            if (hidUnityWindow && unityHwnd != IntPtr.Zero)
            {
                ShowWindow(unityHwnd, SW_SHOW);
                SetForegroundWindow(unityHwnd);
            }
        }

        private static bool TryInitializeXrLoader()
        {
            try
            {
                XRGeneralSettings general = XRGeneralSettings.Instance;
                XRManagerSettings manager = general != null ? general.Manager : null;
                if (manager == null)
                {
                    Debug.LogError("PC_STARTUP_MODE: XRGeneralSettings.Instance.Manager is null.");
                    return false;
                }

                if (manager.activeLoader == null)
                    manager.InitializeLoaderSync();

                if (manager.activeLoader == null)
                {
                    Debug.LogWarning("PC_STARTUP_MODE: OpenXR InitializeLoaderSync failed (activeLoader is null).");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"PC_STARTUP_MODE: Exception during OpenXR initialization: {ex.Message}");
                return false;
            }
        }

        private static void HandleApplicationQuitting()
        {
            DeinitializeXrSafe();
        }

        private static void DeinitializeXrSafe()
        {
            try
            {
                XRGeneralSettings general = XRGeneralSettings.Instance;
                XRManagerSettings manager = general != null ? general.Manager : null;
                if (manager != null && manager.activeLoader != null)
                {
                    manager.StopSubsystems();
                    manager.DeinitializeLoader();
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"PC_STARTUP_MODE: Ignored exception during XR teardown: {ex.Message}");
            }
            finally
            {
                IsXrInitializedByLauncher = false;
            }
        }

        private static void ExitCleanlyBeforeLaunch()
        {
            SelectedMode = PcStartupLaunchMode.Cancel;
            try { Application.Quit(); }
            catch { }
            Environment.Exit(0);
        }

        private static PcStartupLaunchMode ShowModeSelectionDialog(PcStartupDialogTexts texts)
        {
            string vrBtnText = texts.VrButtonTitle + "\n" + texts.VrButtonDescription;
            string pcBtnText = texts.PcButtonTitle + "\n" + texts.PcButtonDescription;

            if (TryShowTwoButtonCommandLinkDialog(
                    texts.WindowTitle,
                    texts.MainInstruction,
                    texts.Content,
                    IntPtr.Zero,
                    BtnIdVr, vrBtnText,
                    BtnIdPc, pcBtnText,
                    BtnIdVr,
                    out int pressedButton))
            {
                if (pressedButton == BtnIdVr) return PcStartupLaunchMode.Vr;
                if (pressedButton == BtnIdPc) return PcStartupLaunchMode.Pc;
                return PcStartupLaunchMode.Cancel;
            }

            int mbResult = MessageBoxW(
                IntPtr.Zero,
                texts.FallbackMessageBoxPrompt,
                texts.WindowTitle,
                MB_YESNOCANCEL | MB_ICONQUESTION | MB_TOPMOST);
            if (mbResult == IDYES) return PcStartupLaunchMode.Vr;
            if (mbResult == IDNO) return PcStartupLaunchMode.Pc;
            return PcStartupLaunchMode.Cancel;
        }

        private static PcStartupLaunchMode ShowVrInitFailedDialog(PcStartupDialogTexts texts)
        {
            string retryText = texts.RetryVrButtonTitle + "\n" + texts.RetryVrButtonDescription;
            string pcText = texts.PcButtonTitle + "\n" + texts.PcButtonDescription;

            if (TryShowTwoButtonCommandLinkDialog(
                    texts.WindowTitle,
                    texts.VrFailedInstruction,
                    texts.VrFailedContent,
                    TdWarningIcon,
                    BtnIdRetryVr, retryText,
                    BtnIdPc, pcText,
                    BtnIdPc,
                    out int pressedButton))
            {
                if (pressedButton == BtnIdRetryVr) return PcStartupLaunchMode.Vr;
                if (pressedButton == BtnIdPc) return PcStartupLaunchMode.Pc;
                return PcStartupLaunchMode.Cancel;
            }

            int mbResult = MessageBoxW(
                IntPtr.Zero,
                texts.VrFailedInstruction + "\n\n" + texts.VrFailedContent + "\n\n" + texts.FallbackMessageBoxPrompt,
                texts.WindowTitle,
                MB_YESNOCANCEL | MB_ICONWARNING | MB_TOPMOST);
            if (mbResult == IDYES) return PcStartupLaunchMode.Vr;
            if (mbResult == IDNO) return PcStartupLaunchMode.Pc;
            return PcStartupLaunchMode.Cancel;
        }

        private static bool TryShowTwoButtonCommandLinkDialog(
            string title,
            string mainInstruction,
            string content,
            IntPtr mainIcon,
            int button1Id,
            string button1Text,
            int button2Id,
            string button2Text,
            int defaultButtonId,
            out int pressedButton)
        {
            pressedButton = IDCANCEL;
            IntPtr pTitle = IntPtr.Zero;
            IntPtr pInstr = IntPtr.Zero;
            IntPtr pContent = IntPtr.Zero;
            IntPtr pBtn1Text = IntPtr.Zero;
            IntPtr pBtn2Text = IntPtr.Zero;
            IntPtr pButtons = IntPtr.Zero;

            try
            {
                pTitle = Marshal.StringToHGlobalUni(title ?? "PzSim");
                pInstr = Marshal.StringToHGlobalUni(mainInstruction ?? string.Empty);
                pContent = Marshal.StringToHGlobalUni(content ?? string.Empty);
                pBtn1Text = Marshal.StringToHGlobalUni(button1Text ?? string.Empty);
                pBtn2Text = Marshal.StringToHGlobalUni(button2Text ?? string.Empty);

                int btnSize = Marshal.SizeOf<TASKDIALOG_BUTTON>();
                pButtons = Marshal.AllocHGlobal(btnSize * 2);

                var btn1 = new TASKDIALOG_BUTTON { nButtonID = button1Id, pszButtonText = pBtn1Text };
                var btn2 = new TASKDIALOG_BUTTON { nButtonID = button2Id, pszButtonText = pBtn2Text };
                Marshal.StructureToPtr(btn1, pButtons, false);
                Marshal.StructureToPtr(btn2, IntPtr.Add(pButtons, btnSize), false);

                var cfg = new TASKDIALOGCONFIG
                {
                    cbSize = (uint)Marshal.SizeOf<TASKDIALOGCONFIG>(),
                    hwndParent = IntPtr.Zero,
                    hInstance = IntPtr.Zero,
                    dwFlags = TDF_USE_COMMAND_LINKS | TDF_ALLOW_DIALOG_CANCELLATION,
                    dwCommonButtons = TDCBF_CANCEL_BUTTON,
                    pszWindowTitle = pTitle,
                    hMainIcon = mainIcon,
                    pszMainInstruction = pInstr,
                    pszContent = pContent,
                    cButtons = 2,
                    pButtons = pButtons,
                    nDefaultButton = defaultButtonId,
                    cxWidth = 0
                };

                int hr = TaskDialogIndirect(ref cfg, out pressedButton, out _, out _);
                if (hr < 0)
                {
                    Debug.LogWarning($"PC_STARTUP_MODE: TaskDialogIndirect returned HRESULT 0x{hr:X8}; falling back to MessageBoxW.");
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"PC_STARTUP_MODE: TaskDialogIndirect unavailable ({ex.Message}); falling back to MessageBoxW.");
                return false;
            }
            finally
            {
                if (pButtons != IntPtr.Zero) Marshal.FreeHGlobal(pButtons);
                if (pBtn2Text != IntPtr.Zero) Marshal.FreeHGlobal(pBtn2Text);
                if (pBtn1Text != IntPtr.Zero) Marshal.FreeHGlobal(pBtn1Text);
                if (pContent != IntPtr.Zero) Marshal.FreeHGlobal(pContent);
                if (pInstr != IntPtr.Zero) Marshal.FreeHGlobal(pInstr);
                if (pTitle != IntPtr.Zero) Marshal.FreeHGlobal(pTitle);
            }
        }
#endif
    }
}
