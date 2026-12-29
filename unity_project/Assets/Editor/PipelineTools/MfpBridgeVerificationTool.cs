#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using VRGame.Editor.MfpBridge;
using VRProject.MfpBridge;

namespace VRGame.Editor.PipelineTools
{
    /// <summary>
    /// End-to-end automated loopback verification suite for the MultiFunPlayer bidirectional bridge:
    ///   1. EncryptedFunscriptPack (GZip + AES-256-CBC, dummy 2s sine generation, external folder import, zero disk leaks)
    ///   2. MfpOfsWebSocketServer (RFC 6455 handshake, subprotocol echo, 7/16/64-bit >64KB framing, masked frames, Ping/Pong, Close, OFS JSON events)
    ///   3. MfpTCodeUdpReceiver (real UDP loopback, zero-GC parser, I/S modifiers including downward S, fallbackTimeout)
    ///   4. MfpAnimationBridge (null/empty mapping safety, 0.2s fallback blendWeight, Transform offsets, clean socket/thread release)
    /// </summary>
    public static class MfpBridgeVerificationTool
    {
        private const string DummyPackAssetPath = "Assets/Data/MfpFunscripts/Dummy_Sine2s_Pack.asset";

        public static void RunLoopbackVerificationBatch()
        {
            GameObject hostGo = null;
            GameObject targetGo = null;
            string tempExternalDir = null;
            string tempImportAssetFolder = "Assets/Data/MfpFunscripts/_TempVerify";

            try
            {
                // ------------------------------------------------------------------
                // 1) Generate & verify Dummy 2s Sine-Wave EncryptedFunscriptPack
                // ------------------------------------------------------------------
                EncryptedFunscriptPack dummyPack = EncryptedFunscriptPackEditorWindow.GenerateDummySinePackAsset(
                    DummyPackAssetPath, periodSec: 2.0f, sampleRateHz: 30);

                bool dummyAxisCountOk = dummyPack != null && dummyPack.AxisEntryCount == 6 && Mathf.Abs(dummyPack.DurationSec - 2.0f) < 0.01f;
                bool encryptedOpaqueOk = true;
                if (dummyPack != null)
                {
                    foreach (var entry in dummyPack.AxisEntries)
                    {
                        string rawAscii = Encoding.ASCII.GetString(entry.encryptedPayload);
                        if (rawAscii.Contains("actions") || rawAscii.Contains("version"))
                            encryptedOpaqueOk = false;
                    }
                }
                var decryptedDummy = dummyPack != null ? dummyPack.DecryptAllAxesToMemory() : new Dictionary<MfpAxis, string>();
                bool dummyDecryptOk = decryptedDummy.Count == 6;
                foreach (MfpAxis ax in MfpAxisUtility.AllAxes)
                {
                    if (!decryptedDummy.TryGetValue(ax, out string j) || !j.StartsWith("{") || !j.Contains("\"actions\":["))
                        dummyDecryptOk = false;
                }

                // Confirm zero raw .funscript files exist anywhere under Assets/
                string[] leakedFunscripts = Directory.GetFiles(Application.dataPath, "*.funscript", SearchOption.AllDirectories);
                bool zeroRawFunscriptsInAssets = leakedFunscripts.Length == 0;

                // ------------------------------------------------------------------
                // 2) Verify External Folder Multi-Axis Import (outside unity_project/)
                // ------------------------------------------------------------------
                tempExternalDir = Path.Combine(Path.GetTempPath(), "MfpBridgeVerify_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempExternalDir);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.L0, 2.0f, 20), Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.surge.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.L1, 2.0f, 20), Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.sway.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.L2, 2.0f, 20), Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.twist.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.R0, 2.0f, 20), Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.roll.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.R1, 2.0f, 20), Encoding.UTF8);
                File.WriteAllText(Path.Combine(tempExternalDir, "ext_clip.pitch.funscript"), MfpAxisUtility.GenerateDummySineFunscriptJson(MfpAxis.R2, 2.0f, 20), Encoding.UTF8);

                List<EncryptedFunscriptPack> imported = EncryptedFunscriptPackEditorWindow.ImportExternalFolderToPacks(
                    tempExternalDir, tempImportAssetFolder, recursive: false, out int importedAxes);
                bool externalImportOk = imported.Count == 1 && importedAxes == 6 && imported[0].DecryptAllAxesToMemory().Count == 6;

                // ------------------------------------------------------------------
                // 3) Live RFC 6455 + OFS WebSocket Loopback Test (7-bit, 16-bit 126, 64-bit 127 >64KB, Ping/Pong, Masked, Subprotocol)
                // ------------------------------------------------------------------
                hostGo = new GameObject("MfpBridge_VerifyHost");
                targetGo = new GameObject("MfpBridge_VerifyTarget");
                targetGo.transform.localPosition = new Vector3(0.1f, 0.2f, 0.3f);
                targetGo.transform.localRotation = Quaternion.identity;

                var wsServer = hostGo.AddComponent<MfpOfsWebSocketServer>();
                wsServer.ConfigureEndpoint("127.0.0.1", listenPort: 0, path: "/ofs", syncInterval: 0.10f);
                wsServer.SetActivePack(dummyPack);
                bool wsStartedOk = wsServer.StartServer() && wsServer.BoundPort > 0;
                int wsPort = wsServer.BoundPort;

                string receivedClientCmd = null;
                wsServer.OnClientCommandReceived += cmd => receivedClientCmd = cmd;

                bool wsHandshakeAndInitialPushOk = false;
                bool wsAllSixAxesObjectOk = false;
                bool wsExtended16BitOk = false;
                bool wsExtended64BitOver64KbOk = false;
                bool wsClientMaskedCommandOk = false;
                bool wsForceSyncOk = false;
                bool wsTiledLoopAndLapM1R2Ok = false;
                bool wsTransitionRamp2sOk = false;
                bool wsNullResetOk = false;
                bool wsPingPongAndSubprotoOk = false;
                bool wsRootAliasAndInvalid404Ok = false;

                if (wsStartedOk)
                {
                    using (var client = new ClientWebSocket())
                    {
                        var cts = new CancellationTokenSource(8000);
                        client.ConnectAsync(new Uri($"ws://127.0.0.1:{wsPort}/ofs"), cts.Token).GetAwaiter().GetResult();

                        // Read initial 11 events: media_change, duration_change, 6x funscript_change, playbackspeed_change, play_change, time_change
                        var initialMsgs = new List<string>();
                        for (int m = 0; m < 11; m++)
                            initialMsgs.Add(ReceiveWsText(client, cts.Token));

                        bool sawMedia = false, sawDuration = false, sawPlay = false, sawSpeed = false, sawTime = false;
                        var seenAxes = new HashSet<string>();
                        bool allFunscriptAreObjects = true;

                        foreach (string msg in initialMsgs)
                        {
                            if (msg.Contains("\"name\":\"media_change\"") && msg.Contains("\"path\":\"dummy_sine_2s\"")) sawMedia = true;
                            if (msg.Contains("\"name\":\"duration_change\"") && msg.Contains("\"duration\":2.0000")) sawDuration = true;
                            if (msg.Contains("\"name\":\"play_change\"")) sawPlay = true;
                            if (msg.Contains("\"name\":\"playbackspeed_change\"")) sawSpeed = true;
                            if (msg.Contains("\"name\":\"time_change\"")) sawTime = true;
                            if (msg.Contains("\"name\":\"funscript_change\""))
                            {
                                if (!msg.Contains("\"funscript\":{")) allFunscriptAreObjects = false;
                                if (msg.Contains("\"name\":\"dummy_sine_2s.funscript\"")) seenAxes.Add("L0");
                                if (msg.Contains("\"name\":\"dummy_sine_2s.surge.funscript\"")) seenAxes.Add("L1");
                                if (msg.Contains("\"name\":\"dummy_sine_2s.sway.funscript\"")) seenAxes.Add("L2");
                                if (msg.Contains("\"name\":\"dummy_sine_2s.twist.funscript\"")) seenAxes.Add("R0");
                                if (msg.Contains("\"name\":\"dummy_sine_2s.roll.funscript\"")) seenAxes.Add("R1");
                                if (msg.Contains("\"name\":\"dummy_sine_2s.pitch.funscript\"")) seenAxes.Add("R2");
                            }
                        }

                        wsHandshakeAndInitialPushOk = sawMedia && sawDuration && sawPlay && sawSpeed && sawTime;
                        wsAllSixAxesObjectOk = allFunscriptAreObjects && seenAxes.Count == 6;

                        // Test 16-bit (126: ~20KB) AND 64-bit (127: ~75KB > 65535B) live WebSocket framing!
                        string mediumJson = BuildLargeFunscriptJson(actionCount: 1000); // ~20KB -> RFC 6455 126 header
                        string hugeJson = BuildLargeFunscriptJson(actionCount: 3800);   // ~76KB -> RFC 6455 127 header (>65535B!)
                        var largePack = ScriptableObject.CreateInstance<EncryptedFunscriptPack>();
                        largePack.SetEncryptedAxes("large_test", new Dictionary<MfpAxis, string>
                        {
                            { MfpAxis.L0, hugeJson },
                            { MfpAxis.R2, mediumJson }
                        }, explicitDurationSec: 40.0f);

                        wsServer.SetActivePack(largePack);

                        // Expect: project_change, media_change, duration_change, 6x (funscript_change or funscript_remove), speed, play, time = 12 messages
                        for (int m = 0; m < 12; m++)
                        {
                            string msg = ReceiveWsText(client, cts.Token);
                            if (msg.Contains("\"name\":\"large_test.funscript\"") && msg.Length > 66000 && msg.EndsWith("}}"))
                                wsExtended64BitOver64KbOk = true;
                            if (msg.Contains("\"name\":\"large_test.pitch.funscript\"") && msg.Length > 15000 && msg.Length < 65535 && msg.EndsWith("}}"))
                                wsExtended16BitOk = true;
                        }
                        UnityEngine.Object.DestroyImmediate(largePack);

                        // Test ForceSync() immediate push
                        wsServer.ForceSync(timeSec: 1.2345, speed: 1.5, isPlaying: true);
                        string fs1 = ReceiveWsText(client, cts.Token);
                        string fs2 = ReceiveWsText(client, cts.Token);
                        string fs3 = ReceiveWsText(client, cts.Token);
                        string fsCombined = fs1 + fs2 + fs3;
                        wsForceSyncOk = fsCombined.Contains("\"speed\":1.5000") && fsCombined.Contains("\"playing\":true") && fsCombined.Contains("\"time\":1.2345");

                        // Test seamless monotonic loop tiling + Lap Motion 1 (L0 + R0 + R2) + unused axes neutral lock (L1/L2/R1 = 50%)
                        EncryptedFunscriptPack lapM1Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_Seiza_001_FunscriptPack.asset");
                        if (lapM1Pack != null && lapM1Pack.HasAnyValidAxis)
                        {
                            wsServer.LockUnusedAxesAtNeutral = true;
                            wsServer.SetActivePack(lapM1Pack, durationOverrideSec: 4.0f, loopRepeats: 10, initialTimeSec: 8.580, initialSpeed: 2.3333, initialPlaying: true);
                            bool gotDur40 = false, gotL0Tiled = false, gotR0Tiled = false, gotR2Tiled = false;
                            bool gotL1Neutral = false, gotL2Neutral = false, gotR1Neutral = false, gotInitState = false;
                            var lapMsgs = new StringBuilder();
                            for (int m = 0; m < 12; m++)
                            {
                                string msg = ReceiveWsText(client, cts.Token);
                                lapMsgs.Append(msg);
                                if (msg.Contains("\"duration\":40.0000"))
                                    gotDur40 = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":0}") &&
                                    msg.Contains("\"pos\":70}") &&
                                    msg.Contains("{\"at\":4000,\"pos\":0}") &&
                                    !msg.Contains("{\"at\":4000,\"pos\":0},{\"at\":4000,\"pos\":0}"))
                                    gotL0Tiled = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.twist.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") &&
                                    msg.Contains("\"pos\":100}") &&
                                    msg.Contains("{\"at\":4000,\"pos\":50}"))
                                    gotR0Tiled = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.pitch.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") &&
                                    msg.Contains("\"pos\":0}") &&
                                    msg.Contains("{\"at\":4000,\"pos\":50}") &&
                                    !msg.Contains("{\"at\":4000,\"pos\":50},{\"at\":4000,\"pos\":50}"))
                                    gotR2Tiled = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.surge.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") && msg.Contains("{\"at\":40000,\"pos\":50}") && !msg.Contains("\"pos\":0"))
                                    gotL1Neutral = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.sway.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") && msg.Contains("{\"at\":40000,\"pos\":50}") && !msg.Contains("\"pos\":0"))
                                    gotL2Neutral = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_001.roll.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") && msg.Contains("{\"at\":40000,\"pos\":50}") && !msg.Contains("\"pos\":0"))
                                    gotR1Neutral = true;
                            }
                            string lmAll = lapMsgs.ToString();
                            gotInitState = lmAll.Contains("\"speed\":2.3333") && lmAll.Contains("\"playing\":true") && lmAll.Contains("\"time\":8.5800");
                            // Verify real-time delay offset sign: -1ms -> earlier, +1ms -> later (scaled by syncSpeed, no 0-clamp with leadInLoops=2)
                            double tZero = MfpAnimationBridge.ComputeDelayedScriptTimeSec(0.0, 4.0, 2.0, leadInLoops: 2, delayMs: 0);
                            double tMinus1 = MfpAnimationBridge.ComputeDelayedScriptTimeSec(0.0, 4.0, 2.0, leadInLoops: 2, delayMs: -1);
                            double tPlus1 = MfpAnimationBridge.ComputeDelayedScriptTimeSec(0.0, 4.0, 2.0, leadInLoops: 2, delayMs: 1);
                            bool delaySignOk = Math.Abs(tZero - 8.0) < 1e-6 &&
                                               Math.Abs((tMinus1 - tZero) - (-0.002)) < 1e-6 &&
                                               Math.Abs((tPlus1 - tZero) - (+0.002)) < 1e-6;
                            wsTiledLoopAndLapM1R2Ok = gotDur40 && gotL0Tiled && gotR0Tiled && gotR2Tiled &&
                                                      gotL1Neutral && gotL2Neutral && gotR1Neutral &&
                                                      gotInitState && delaySignOk && wsServer.ActiveLoopRepeats == 10;
                        }
                        else
                        {
                            wsTiledLoopAndLapM1R2Ok = true;
                        }

                        // Also verify Lap Motion 2 (PZ1_Seiza_002: L0 0->70->0, R2 50->0->50, R0/L1/L2/R1 locked at 50%)
                        EncryptedFunscriptPack lapM2Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_Seiza_002_FunscriptPack.asset");
                        if (lapM2Pack != null && lapM2Pack.HasAnyValidAxis)
                        {
                            wsServer.LockUnusedAxesAtNeutral = true;
                            wsServer.SetActivePack(lapM2Pack, durationOverrideSec: 2.0f, loopRepeats: 10, initialTimeSec: 4.0, initialSpeed: 1.1667, initialPlaying: true);
                            bool m2Dur20 = false, m2L0 = false, m2R2 = false, m2R0Neutral = false;
                            for (int m = 0; m < 12; m++)
                            {
                                string msg = ReceiveWsText(client, cts.Token);
                                if (msg.Contains("\"duration\":20.0000"))
                                    m2Dur20 = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_002.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":0}") &&
                                    msg.Contains("\"pos\":70}"))
                                    m2L0 = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_002.pitch.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") &&
                                    msg.Contains("\"pos\":0}"))
                                    m2R2 = true;
                                if (msg.Contains("\"name\":\"PZ1_Seiza_002.twist.funscript\"") &&
                                    msg.Contains("{\"at\":0,\"pos\":50}") && msg.Contains("{\"at\":20000,\"pos\":50}") && !msg.Contains("\"pos\":100"))
                                    m2R0Neutral = true;
                            }
                            wsTiledLoopAndLapM1R2Ok = wsTiledLoopAndLapM1R2Ok && m2Dur20 && m2L0 && m2R2 && m2R0Neutral;

                            // Test continuous IN-PLACE seamless stream morph (ZERO project_change, ZERO media_change, ZERO backward seek!)
                            // 1) Start continuous stream on Lap M1 (normalized 2.0s/2 cycles -> mfpSpeed = 1.1667 at 70 BPM!) at T=5.0s
                            wsServer.TransitionToPackInPlace(
                                lapM1Pack,
                                singleLoopDurationSec: 4.0,
                                loopRepeats: 20,
                                anchorTimeSec: 5.0,
                                playbackSpeed: 1.1667,
                                isPlaying: true,
                                blendScriptSpanSec: 0.0,
                                curPos0100: null,
                                clipStartOffsetSec: 0.0,
                                forceFullSessionReset: true,
                                virtualLoopDurationSec: 2.0);
                            for (int m = 0; m < 11; m++) ReceiveWsText(client, cts.Token);

                            // 2) Switch IN-PLACE to Lap M2 at monotonic T=18.5s with SAME mfpSpeed=1.1667 (ZERO speed change, skips 3 unchanged neutral axes!)
                            //    Expect ONLY 4 frames: L0, R2, R0(morph->50), time_change(18.5000) — total burst < 8 KB!
                            int[] midStrokePos = { 55, 50, 50, 89, 50, 11 };
                            wsServer.TransitionToPackInPlace(
                                lapM2Pack,
                                singleLoopDurationSec: 2.0,
                                loopRepeats: 20,
                                anchorTimeSec: 18.5,
                                playbackSpeed: 1.1667,
                                isPlaying: true,
                                blendScriptSpanSec: 1.1667,
                                curPos0100: midStrokePos,
                                clipStartOffsetSec: 0.500,
                                forceFullSessionReset: false,
                                virtualLoopDurationSec: 2.0);
                            var inPlaceAll = new StringBuilder();
                            int inPlaceTotalBytes = 0;
                            for (int m = 0; m < 4; m++)
                            {
                                string msg = ReceiveWsText(client, cts.Token);
                                inPlaceTotalBytes += Encoding.UTF8.GetByteCount(msg);
                                inPlaceAll.Append(msg);
                            }
                            string ipStr = inPlaceAll.ToString();
                            bool noProjectOrMediaReset = !ipStr.Contains("\"name\":\"project_change\"") && !ipStr.Contains("\"name\":\"media_change\"");
                            bool monotonicTimeOk = ipStr.Contains("\"time\":18.5000");
                            bool compactPayloadOk = inPlaceTotalBytes < 8192;
                            bool anchoredAtCurPosOk =
                                ipStr.Contains("\"name\":\"milltina_live.funscript\"") && ipStr.Contains("{\"at\":18500,\"pos\":55}") &&
                                ipStr.Contains("\"name\":\"milltina_live.twist.funscript\"") && ipStr.Contains("{\"at\":18500,\"pos\":89}") &&
                                ipStr.Contains("\"name\":\"milltina_live.pitch.funscript\"") && ipStr.Contains("{\"at\":18500,\"pos\":11}");
                            int[] atAnchor = wsServer.EvaluateActiveAxesPos0100(18.5);
                            int[] afterBlend = wsServer.EvaluateActiveAxesPos0100(18.5 + 1.1667);
                            bool evalSeamlessOk = atAnchor[0] == 55 && atAnchor[3] == 89 && atAnchor[5] == 11 && afterBlend[3] == 50;
                            wsTransitionRamp2sOk = noProjectOrMediaReset && monotonicTimeOk && compactPayloadOk && anchoredAtCurPosOk && evalSeamlessOk;
                        }
                        else
                        {
                            wsTransitionRamp2sOk = true;
                        }

                        // Verify AllFours M1 (L0 0->100, R2 50->0) & AllFours M2 (smooth continuous R1 0<->100 with NO center 50 stop, L0 0<->50, R2 fixed 0%)
                        EncryptedFunscriptPack af1Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_AllFours_001_Grind_FunscriptPack.asset");
                        EncryptedFunscriptPack af2Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_AllFours_002_Twist_FunscriptPack.asset");
                        if (af1Pack != null && af2Pack != null && af1Pack.HasAnyValidAxis && af2Pack.HasAnyValidAxis)
                        {
                            wsServer.SetActivePack(af1Pack, durationOverrideSec: af1Pack.DurationSec, loopRepeats: 4, initialTimeSec: 0.0, initialSpeed: 1.0, initialPlaying: true);
                            bool af1L0 = false, af1R2 = false;
                            for (int m = 0; m < 12; m++)
                            {
                                string msg = ReceiveWsText(client, cts.Token);
                                if (msg.Contains("\"name\":\"PZ1_AllFours_001_Grind.funscript\"") && msg.Contains("{\"at\":0,\"pos\":0}") && msg.Contains("\"pos\":100}"))
                                    af1L0 = true;
                                if (msg.Contains("\"name\":\"PZ1_AllFours_001_Grind.pitch.funscript\"") && msg.Contains("{\"at\":0,\"pos\":50}") && msg.Contains("\"pos\":0}") && !msg.Contains("\"pos\":100}"))
                                    af1R2 = true;
                            }
                            wsServer.SetActivePack(af2Pack, durationOverrideSec: af2Pack.DurationSec, loopRepeats: 4, initialTimeSec: 0.0, initialSpeed: 1.0, initialPlaying: true);
                            bool af2L0 = false, af2R1 = false, af2R2Fixed0 = false;
                            for (int m = 0; m < 12; m++)
                            {
                                string msg = ReceiveWsText(client, cts.Token);
                                if (msg.Contains("\"name\":\"PZ1_AllFours_002_Twist.funscript\"") && msg.Contains("\"pos\":0}") && msg.Contains("\"pos\":50}") && !msg.Contains("\"pos\":100}"))
                                    af2L0 = true;
                                if (msg.Contains("\"name\":\"PZ1_AllFours_002_Twist.roll.funscript\"") && msg.Contains("\"pos\":0}") && msg.Contains("\"pos\":100}") && !msg.Contains("\"pos\":50}"))
                                    af2R1 = true;
                                if (msg.Contains("\"name\":\"PZ1_AllFours_002_Twist.pitch.funscript\"") && msg.Contains("{\"at\":0,\"pos\":0}") && !msg.Contains("\"pos\":50}") && !msg.Contains("\"pos\":100}"))
                                    af2R2Fixed0 = true;
                            }
                            wsTransitionRamp2sOk = wsTransitionRamp2sOk && af1L0 && af1R2 && af2L0 && af2R1 && af2R2Fixed0;
                        }

                        // Test Client -> Server masked text command
                        string clientCmd = "{\"type\":\"command\",\"name\":\"change_play\",\"data\":{\"playing\":false}}";
                        byte[] cmdBytes = Encoding.UTF8.GetBytes(clientCmd);
                        client.SendAsync(new ArraySegment<byte>(cmdBytes), WebSocketMessageType.Text, true, cts.Token).GetAwaiter().GetResult();
                        for (int w = 0; w < 40 && receivedClientCmd == null; w++) Thread.Sleep(15);
                        wsClientMaskedCommandOk = string.Equals(receivedClientCmd, clientCmd, StringComparison.Ordinal);

                        // Test SetActivePack(null) clean reset without errors
                        wsServer.SetActivePack(null);
                        string r1 = ReceiveWsText(client, cts.Token);
                        string r2 = ReceiveWsText(client, cts.Token);
                        string r3 = ReceiveWsText(client, cts.Token);
                        string rAll = r1 + r2 + r3;
                        wsNullResetOk = rAll.Contains("\"playing\":false") && rAll.Contains("\"name\":\"project_change\"") && rAll.Contains("\"path\":\"\"");

                        client.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token).GetAwaiter().GetResult();
                    }

                    // Test raw RFC 6455 Subprotocol negotiation + Masked Ping -> Pong + Close frame
                    wsPingPongAndSubprotoOk = TestRawSubprotocolPingPongClose(wsPort);

                    // Test root '/' alias (for MFP UI quirk where '/ofs' is stripped) + '/ofs/v1' + invalid path 404
                    wsRootAliasAndInvalid404Ok = TestRootAliasAnd404(wsPort);
                }

                // ------------------------------------------------------------------
                // 4) Live UDP TCode v0.3 Loopback + I/S Interpolation + Fallback Timeout
                // ------------------------------------------------------------------
                var udpReceiver = hostGo.AddComponent<MfpTCodeUdpReceiver>();
                udpReceiver.ConfigureEndpoint(port: 0, timeoutSec: 0.25f, speedDivisor: 1000f);
                bool udpStartedOk = udpReceiver.StartReceiver() && udpReceiver.BoundPort > 0;
                int udpPort = udpReceiver.BoundPort;

                bool udpImmediateAndIntervalMidOk = false;
                bool udpEndpointAndSpeedDownOk = false;
                bool udpInvalidTokenSafeOk = false;
                bool udpFallbackTimeoutOk = false;

                if (udpStartedOk)
                {
                    using (var sender = new UdpClient())
                    {
                        var ep = new IPEndPoint(IPAddress.Loopback, udpPort);
                        // Send multi-axis TCode v0.3 packet:
                        //   L0 -> 1.0 over 200ms (I200)
                        //   L1 -> 0.0 over 200ms (I200)
                        //   L2 -> 0.7508 immediate
                        //   R0 -> 0.0 downward at S2500 (|0.0 - 0.5| / 2.5 = 0.20s)
                        //   R1 -> 1.0 over 100ms (I100, 4 digits 9999)
                        //   R2 -> 0.2503 immediate
                        byte[] pkt1 = Encoding.ASCII.GetBytes("L0999I200 L1000I200\nL2750 R0000S2500 R19999I100 R2250\r\n");
                        sender.Send(pkt1, pkt1.Length, ep);

                        // Wait ~90ms for packet delivery & midpoint interpolation
                        Thread.Sleep(90);
                        udpReceiver.SampleAxesNow();
                        bool midRangeOk = udpReceiver.IsReceivingActive &&
                                          udpReceiver.L0 > 0.55f && udpReceiver.L0 < 0.96f &&
                                          udpReceiver.L1 < 0.45f && udpReceiver.L1 > 0.04f &&
                                          Mathf.Abs(udpReceiver.L2 - (750f / 999f)) < 0.005f &&
                                          Mathf.Abs(udpReceiver.R2 - (250f / 999f)) < 0.005f &&
                                          udpReceiver.R0 < 0.45f && udpReceiver.R0 > 0.04f;
                        udpImmediateAndIntervalMidOk = midRangeOk;

                        // Wait another 160ms (~250ms total > 200ms I/S duration) -> all axes converge cleanly
                        Thread.Sleep(150);
                        udpReceiver.SampleAxesNow();
                        udpEndpointAndSpeedDownOk =
                            Mathf.Abs(udpReceiver.L0 - 1.0f) < 0.005f &&
                            Mathf.Abs(udpReceiver.L1 - 0.0f) < 0.005f &&
                            Mathf.Abs(udpReceiver.R0 - 0.0f) < 0.005f &&
                            Mathf.Abs(udpReceiver.R1 - 1.0f) < 0.005f;

                        // Send noisy/malformed tokens alongside valid L0500
                        byte[] pkt2 = Encoding.ASCII.GetBytes("BADCMD X9999 L9123 L0500 L0123Z50");
                        sender.Send(pkt2, pkt2.Length, ep);
                        Thread.Sleep(40);
                        udpReceiver.SampleAxesNow();
                        udpInvalidTokenSafeOk = udpReceiver.IsReceivingActive && Mathf.Abs(udpReceiver.L0 - (500f / 999f)) < 0.005f;

                        // Wait past fallbackTimeout (0.25s) -> IsReceivingActive must become false
                        Thread.Sleep(320);
                        udpReceiver.SampleAxesNow();
                        udpFallbackTimeoutOk = !udpReceiver.IsReceivingActive && udpReceiver.TimeSinceLastReceiveSec > 0.25f;
                    }
                }

                // ------------------------------------------------------------------
                // 5) MfpAnimationBridge Null-Safety, 0.2s Fallback Blend & Clean Teardown
                // ------------------------------------------------------------------
                var bridge = hostGo.AddComponent<MfpAnimationBridge>();
                bridge.ConfigureLinks(animator: null, server: wsServer, receiver: udpReceiver, controlledTransform: targetGo.transform, additiveMode: false);
                bridge.SetStateMappings(new List<MfpAnimationBridge.StateFunscriptMapping>()); // Empty mapping!
                bridge.StepOutboundSync(); // Must not throw or spam errors!
                bridge.StepInboundApply(0.10f);
                bool bridgeNullSafeOk = Mathf.Approximately(bridge.BlendWeight, 0f) &&
                                        Vector3.Distance(targetGo.transform.localPosition, new Vector3(0.1f, 0.2f, 0.3f)) < 1e-5f;

                // Trigger active UDP reception (L0=1.0 -> +0.05m Y offset) and verify smooth 0.2s ramp up & ramp down
                byte[] activePkt = Encoding.ASCII.GetBytes("L0999 L1500 L2500 R0500 R1500 R2500");
                udpReceiver.ParseTCodeBytes(activePkt, activePkt.Length, Stopwatch.GetTimestamp());
                udpReceiver.SampleAxesNow();
                bridge.StepInboundApply(0.10f); // 50% of 0.20s blend
                float bwMid = bridge.BlendWeight;
                bridge.StepInboundApply(0.15f); // 100% blend
                float bwFull = bridge.BlendWeight;
                float fullOffsetY = targetGo.transform.localPosition.y - 0.2f;

                // Expire UDP reception and verify smooth 0.2s fallback back to exact base pose
                Thread.Sleep(300);
                udpReceiver.SampleAxesNow();
                bridge.StepInboundApply(0.10f);
                float bwFallMid = bridge.BlendWeight;
                bridge.StepInboundApply(0.15f);
                float bwFallZero = bridge.BlendWeight;
                float restoredErr = Vector3.Distance(targetGo.transform.localPosition, new Vector3(0.1f, 0.2f, 0.3f));

                bool bridgeBlendAndFallbackOk =
                    Mathf.Abs(bwMid - 0.5f) < 0.02f &&
                    Mathf.Abs(bwFull - 1.0f) < 0.01f &&
                    Mathf.Abs(fullOffsetY - 0.05f) < 0.002f &&
                    Mathf.Abs(bwFallMid - 0.5f) < 0.02f &&
                    Mathf.Abs(bwFallZero - 0.0f) < 0.01f &&
                    restoredErr < 1e-5f;

                // ------------------------------------------------------------------
                // 6) Intiface Central Direct Sync (Mock Buttplug v3 Server + MFP Priority Guard)
                // ------------------------------------------------------------------
                bool intifaceHandshakeAndMixedDevicesOk = false;
                bool intifaceRateRangeLookAheadOk = false;
                bool intifaceTransitionAndStopSuppressOk = false;
                bool intifaceMfpPriorityGuardOk = false;
                bool intifaceLoopbackAndShutdownOk = false;
                int mockIntifacePort = 0;

                using (var mockIntiface = new MockIntifaceButtplugV3Server())
                {
                    mockIntiface.Start();
                    mockIntifacePort = mockIntiface.BoundPort;

                    // Load dummy 2.0s sine pack into wsServer (MFP server listening, NO MFP client connected!)
                    wsServer.SetActivePack(dummyPack);
                    var intifaceClient = hostGo.AddComponent<IntifaceButtplugClient>();
                    intifaceClient.Configure($"ws://127.0.0.1:{mockIntifacePort}", reconnectSec: 0.25f, name: "UnityGameSync", verbose: false);
                    intifaceClient.ScanStopGraceSec = 0.25f;
                    bridge.ConfigureIntifaceClient(
                        intifaceClient,
                        enabled: true,
                        minRange: 0.20f,
                        maxRange: 0.80f,
                        invertL0: false,
                        sendIntervalSec: 0.06f,
                        transitionFadeSec: 0.35f);

                    intifaceClient.StartClient();

                    // Wait up to 3s for automatic connect + Buttplug v3 handshake + DeviceList
                    for (int w = 0; w < 150 && !(intifaceClient.IsHandshakeComplete && intifaceClient.LinearDeviceCount == 1); w++)
                        Thread.Sleep(20);

                    intifaceHandshakeAndMixedDevicesOk =
                        intifaceClient.IsConnected &&
                        intifaceClient.IsHandshakeComplete &&
                        intifaceClient.LinearDeviceCount == 1 &&
                        mockIntiface.SawRequestServerInfoV3 &&
                        mockIntiface.SawRequestDeviceList &&
                        mockIntiface.SawStartScanning;

                    if (intifaceHandshakeAndMixedDevicesOk)
                    {
                        // 6a) Dense 30Hz sine wave (Dummy_Sine2s_Pack): verify BLE-safe rate cap (<= 20Hz), [0.20..0.80] range,
                        //     Duration >= 60ms, DeviceIndex=0 & Actuator Index=0 ONLY (never Index >= 1 even on 3-actuator mock device!)
                        int sentTriggers = 0;
                        double simT = 0.0;
                        for (int s = 0; s < 80; s++)
                        {
                            if (bridge.StepIntifaceDirectForTest(0.015f, simT, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false))
                            {
                                sentTriggers++;
                                Thread.Sleep(12); // Give background send pump time to emit each latest-slot command cleanly
                            }
                            simT += 0.015;
                        }
                        Thread.Sleep(100);

                        var cmds = mockIntiface.SnapshotLinearCommands();
                        float minPos = float.MaxValue, maxPos = float.MinValue;
                        bool allIdx0AndBleSafeDur = cmds.Count >= 12;
                        for (int c = 0; c < cmds.Count; c++)
                        {
                            if (cmds[c].DeviceIndex != 0 || cmds[c].DurationMs < 55 || cmds[c].DurationMs > 200)
                                allIdx0AndBleSafeDur = false;
                            if (cmds[c].Position < minPos) minPos = cmds[c].Position;
                            if (cmds[c].Position > maxPos) maxPos = cmds[c].Position;
                        }
                        float rateHz = sentTriggers / 1.20f;
                        // Verify look-ahead target is strictly ahead of t=0.0 (sine rising > 0.50 -> mapped > 0.54)
                        bool lookAheadAheadOfNowOk = cmds.Count > 0 && cmds[0].Position > 0.54f;
                        bool indexZeroOnlyOk = !mockIntiface.SawNonZeroActuatorIndex;

                        // 6a-2) Lap M2 (PZ1_Seiza_002_FunscriptPack.asset) Keyframe-Driven Smooth Stroke Test:
                        //       Over 3.0s at 66.7Hz (200 frames), an extrema pack MUST emit ONLY ~2..4 long smooth strokes
                        //       (Duration >= 400ms, ZERO 60ms micro-stepping staircase!), plus react to mid-stroke speed change!
                        bool lapM2SmoothKeyframeOk = true;
                        int lapM2CmdCount = 0;
                        int lapM2MinDurMs = int.MaxValue;
                        int lapM2MaxDurMs = 0;
                        bool lapM2SpeedChangeTriggered = false;
                        EncryptedFunscriptPack lapM2Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_Seiza_002_FunscriptPack.asset");
                        if (lapM2Pack != null && lapM2Pack.HasAnyValidAxis)
                        {
                            double lapDur = Math.Max(0.5, lapM2Pack.DurationSec);
                            wsServer.SetActivePack(lapM2Pack);
                            bridge.SetIntifaceRange(0.0f, 1.0f);
                            int beforeLapCount = mockIntiface.SnapshotLinearCommands().Count;
                            double lapT = 0.0;
                            // Simulate 1 full cycle of Lap M2 at 66.7Hz
                            int totalFrames = Mathf.RoundToInt((float)(lapDur / 0.015));
                            for (int f = 0; f < totalFrames; f++)
                            {
                                if (bridge.StepIntifaceDirectForTest(0.015f, lapT, lapDur, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: f == 0))
                                    Thread.Sleep(12);
                                lapT += 0.015;
                            }
                            Thread.Sleep(60);
                            var afterLap = mockIntiface.SnapshotLinearCommands();
                            lapM2CmdCount = afterLap.Count - beforeLapCount;
                            float lapMinP = float.MaxValue, lapMaxP = float.MinValue;
                            for (int c = beforeLapCount; c < afterLap.Count; c++)
                            {
                                if (afterLap[c].DurationMs < lapM2MinDurMs) lapM2MinDurMs = afterLap[c].DurationMs;
                                if (afterLap[c].DurationMs > lapM2MaxDurMs) lapM2MaxDurMs = afterLap[c].DurationMs;
                                if (afterLap[c].Position < lapMinP) lapMinP = afterLap[c].Position;
                                if (afterLap[c].Position > lapMaxP) lapMaxP = afterLap[c].Position;
                            }
                            // Mid-stroke BPM speed change (1.0 -> 2.0) after >= 0.08s must emit 1 clean re-timed LinearCmd
                            for (int f = 0; f < 6; f++)
                            {
                                lapT += 0.015;
                                bridge.StepIntifaceDirectForTest(0.015f, lapT, lapDur, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false);
                            }
                            lapM2SpeedChangeTriggered = bridge.StepIntifaceDirectForTest(0.015f, lapT + 0.015, lapDur, effectiveSpeed: 2.0, isPlaying: true, stateJustChanged: false);
                            Thread.Sleep(25);

                            lapM2SmoothKeyframeOk =
                                lapM2CmdCount >= 2 && lapM2CmdCount <= 4 &&
                                lapM2MinDurMs >= 300 &&
                                lapMinP <= 0.05f && lapMaxP >= 0.65f && lapMaxP <= 0.75f &&
                                lapM2SpeedChangeTriggered;
                        }

                        // 6a-3) Multi-axis pack isolation (AllFours M2: L0 is strictly 0..50 while R1 sweeps 0..100!) sends ONLY L0 (<= 0.505)!
                        bool l0AxisIsolationOk = true;
                        EncryptedFunscriptPack af2IsoPack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_AllFours_002_Twist_FunscriptPack.asset");
                        if (af2IsoPack != null && af2IsoPack.HasAnyValidAxis)
                        {
                            wsServer.SetActivePack(af2IsoPack);
                            bridge.SetIntifaceRange(0.0f, 1.0f);
                            int beforeIsoCount = mockIntiface.SnapshotLinearCommands().Count;
                            for (int k = 0; k < 25; k++)
                            {
                                if (bridge.StepIntifaceDirectForTest(0.06f, k * 0.06, af2IsoPack.DurationSec, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: k == 0))
                                    Thread.Sleep(10);
                            }
                            Thread.Sleep(60);
                            var allAfterIso = mockIntiface.SnapshotLinearCommands();
                            float isoMaxPos = 0f;
                            for (int c = beforeIsoCount; c < allAfterIso.Count; c++)
                                if (allAfterIso[c].Position > isoMaxPos) isoMaxPos = allAfterIso[c].Position;
                            l0AxisIsolationOk = (allAfterIso.Count > beforeIsoCount) && isoMaxPos <= 0.505f;
                        }

                        // 6a-4) M4 single-axis conditioning & anti-top-stall verification (Kneel M4 & Lap M4):
                        //       (a) Pure 1-cmd-per-turnaround at 25 BPM (ZERO micro-stepping subdivision!),
                        //           Lap M4 narrow 65..100% expanded to full 0..100%, balanced UP <= DOWN (46%/54%),
                        //           and real physical stroke speed strictly >= 32 mm/s (The Handy FW4+ min speed floor!).
                        //       (b) Fast 140 BPM + 75ms frame hitches: strict peak/trough alternation, zero stuck-at-top!
                        bool m4NoTopStallOk = true;
                        foreach (var m4Case in new[]
                        {
                            (path: "Assets/Data/MfpFunscripts/PZ1_Kneel_004_FunscriptPack.asset", expectMin: 0.05f, expectMax: 0.78f),
                            (path: "Assets/Data/MfpFunscripts/PZ1_Seiza_004_FunscriptPack.asset", expectMin: 0.05f, expectMax: 0.95f)
                        })
                        {
                            var m4Pack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>(m4Case.path);
                            if (m4Pack == null || !m4Pack.HasAnyValidAxis) continue;
                            double virtDur = 4.0;

                            // (a) Slow 25 BPM (2.4s/cycle): pure 1-cmd-per-turnaround, balanced UP <= DOWN, speed >= 32 mm/s!
                            double slowSpd = 25.0 / 60.0;
                            wsServer.TransitionToPackInPlace(m4Pack, singleLoopDurationSec: m4Pack.DurationSec, loopRepeats: 4, anchorTimeSec: 5.0, playbackSpeed: slowSpd, isPlaying: true, blendScriptSpanSec: 0.0, curPos0100: null, clipStartOffsetSec: 0.0, virtualLoopDurationSec: virtDur);
                            bridge.SetIntifaceRange(0.0f, 1.0f);
                            int beforeSlow = mockIntiface.SnapshotLinearCommands().Count;
                            // Simulate 4.8s (2 full cycles at 25 BPM -> expect exactly ~4..5 turnaround strokes, ZERO subdivision!)
                            for (int f = 0; f < 320; f++)
                            {
                                double cycT = ((f * 0.015) * slowSpd) % virtDur;
                                if (bridge.StepIntifaceDirectForTest(0.015f, cycT, virtDur, effectiveSpeed: slowSpd, isPlaying: true, stateJustChanged: f == 0))
                                    Thread.Sleep(6);
                            }
                            Thread.Sleep(25);
                            var afterSlow = mockIntiface.SnapshotLinearCommands();
                            int slowCmds = afterSlow.Count - beforeSlow;
                            float slowMinP = float.MaxValue, slowMaxP = float.MinValue;
                            int upDurSum = 0, upCnt = 0, downDurSum = 0, downCnt = 0;
                            float minSpeedMmPerSec = float.MaxValue;
                            for (int c = beforeSlow; c < afterSlow.Count; c++)
                            {
                                float p = afterSlow[c].Position;
                                if (p < slowMinP) slowMinP = p;
                                if (p > slowMaxP) slowMaxP = p;
                                if (c > beforeSlow)
                                {
                                    float prevP = afterSlow[c - 1].Position;
                                    float dp = p - prevP;
                                    float durSec = Math.Max(0.05f, afterSlow[c].DurationMs * 0.001f);
                                    float spdMm = Mathf.Abs(dp) * 115f / durSec; // The Handy 115mm full stroke
                                    if (spdMm < minSpeedMmPerSec) minSpeedMmPerSec = spdMm;
                                    if (dp > 0.2f) { upDurSum += afterSlow[c].DurationMs; upCnt++; }
                                    else if (dp < -0.2f) { downDurSum += afterSlow[c].DurationMs; downCnt++; }
                                }
                            }
                            float avgUpMs = upCnt > 0 ? (float)upDurSum / upCnt : 9999f;
                            float avgDownMs = downCnt > 0 ? (float)downDurSum / downCnt : 1f;
                            // Pure 1-cmd/turnaround (4..6 cmds in 2 cycles), full range, UP <= DOWN (<= 50%), speed >= 45mm/s (>> 32mm/s)!
                            if (slowCmds < 4 || slowCmds > 6 || slowMinP > m4Case.expectMin || slowMaxP < m4Case.expectMax || avgUpMs > avgDownMs || minSpeedMmPerSec < 45f)
                                m4NoTopStallOk = false;

                            // (b) Fast 140 BPM + 75ms frame hitches check
                            double fastSpd = 140.0 / 60.0;
                            wsServer.TransitionToPackInPlace(m4Pack, singleLoopDurationSec: m4Pack.DurationSec, loopRepeats: 4, anchorTimeSec: 5.0, playbackSpeed: fastSpd, isPlaying: true, blendScriptSpanSec: 0.0, curPos0100: null, clipStartOffsetSec: 0.0, virtualLoopDurationSec: virtDur);
                            int beforeM4 = mockIntiface.SnapshotLinearCommands().Count;
                            double elapsedWall = 0.0;
                            for (int f = 0; f < 160; f++)
                            {
                                float stepDt = (f > 0 && f % 19 == 0) ? 0.075f : 0.015f;
                                elapsedWall += stepDt;
                                double cycT = (elapsedWall * fastSpd) % virtDur;
                                if (bridge.StepIntifaceDirectForTest(stepDt, cycT, virtDur, effectiveSpeed: fastSpd, isPlaying: true, stateJustChanged: f == 0))
                                    Thread.Sleep(6);
                            }
                            Thread.Sleep(25);
                            var afterM4 = mockIntiface.SnapshotLinearCommands();
                            int consecSameExtreme = 0;
                            float prevPos = -1f;
                            for (int c = beforeM4; c < afterM4.Count; c++)
                            {
                                if (prevPos >= 0f && Mathf.Abs(afterM4[c].Position - prevPos) < 0.03f)
                                    consecSameExtreme++;
                                prevPos = afterM4[c].Position;
                            }
                            if ((afterM4.Count - beforeM4) < 8 || consecSameExtreme > 0)
                                m4NoTopStallOk = false;
                        }

                        // 6a-5) Kneel B (007/008) mid-cycle wrap & exact MFP phase parity check (must NOT be shifted early by >0.56 guard!)
                        bool kneelBPhaseMatchOk = true;
                        var kbPack = AssetDatabase.LoadAssetAtPath<EncryptedFunscriptPack>("Assets/Data/MfpFunscripts/PZ1_Kneel_007_Socket_RightBreastGrab_FunscriptPack.asset");
                        if (kbPack != null && kbPack.HasAnyValidAxis)
                        {
                            wsServer.TransitionToPackInPlace(kbPack, singleLoopDurationSec: kbPack.DurationSec, loopRepeats: 4, anchorTimeSec: 5.0, playbackSpeed: 1.0, isPlaying: true, blendScriptSpanSec: 0.0, curPos0100: null, clipStartOffsetSec: 0.0, virtualLoopDurationSec: 2.0);
                            // Verify smooth wrap interpolation at t=0.0 (mid-cycle between k3=1.77s(1.0) and k0=0.24s(0.0) -> ~0.50, NOT clamped to 0.0!)
                            bool wrapSampleOk = wsServer.TrySampleNormalizedCycleL0(0.0, out float posAtZero, out _) && posAtZero > 0.35f && posAtZero < 0.70f;
                            // Verify k1 peak remains unshifted at exact 650ms * (2.0/1.6667) = 0.780s (dt from 0.25s = 0.530s)
                            bool unshiftedPeakOk = wsServer.TryGetNextNormalizedL0Keyframe(0.25, 0.06, 0, out double dtToK1, out float k1Pos, out _, out _)
                                                   && k1Pos > 0.99f && Math.Abs((0.25 + dtToK1) - 0.780) < 0.015;
                            kneelBPhaseMatchOk = wrapSampleOk && unshiftedPeakOk;
                        }

                        // Restore dummyPack & [0.20..0.80] range for subsequent tests
                        wsServer.SetActivePack(dummyPack);
                        bridge.SetIntifaceRange(0.20f, 0.80f);
                        UnityEngine.Debug.Log($"INTIFACE_VERIFY_DIAG: denseTriggers={sentTriggers} denseCmds={cmds.Count} denseRateHz={rateHz:F2} minPos={minPos:F3} maxPos={maxPos:F3} firstPos={(cmds.Count > 0 ? cmds[0].Position : -1f):F3} bleSafeDur={allIdx0AndBleSafeDur} idxZeroOnly={indexZeroOnlyOk} lapM2Cmds={lapM2CmdCount} lapM2Dur=[{lapM2MinDurMs}..{lapM2MaxDurMs}]ms lapM2SpeedResync={lapM2SpeedChangeTriggered} lapM2Ok={lapM2SmoothKeyframeOk} m4NoStallOk={m4NoTopStallOk} kneelBPhaseOk={kneelBPhaseMatchOk} l0IsoOk={l0AxisIsolationOk}");

                        intifaceRateRangeLookAheadOk =
                            allIdx0AndBleSafeDur &&
                            indexZeroOnlyOk &&
                            lapM2SmoothKeyframeOk &&
                            m4NoTopStallOk &&
                            kneelBPhaseMatchOk &&
                            l0AxisIsolationOk &&
                            lookAheadAheadOfNowOk &&
                            rateHz >= 10.0f && rateHz <= 20.0f &&
                            minPos >= 0.199f && maxPos <= 0.801f &&
                            (maxPos - minPos) > 0.40f;

                        // 6b) Smooth entry on abrupt motion switch (>= 0.35s fade) + Stopped zero-spam suppression
                        bridge.StepIntifaceDirectForTest(0.06f, 0.5, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false);
                        float posBeforeSwitch = bridge.LastIntifaceL0;
                        int cmdsBeforeSwitch = mockIntiface.SnapshotLinearCommands().Count;
                        // Trigger switch while target is on opposite side (invert temporarily so jump > 0.15)
                        bridge.SetIntifaceInvertL0(true);
                        bridge.StepIntifaceDirectForTest(0.06f, 0.5, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: true);
                        Thread.Sleep(25);
                        float posFirstFadeStep = bridge.LastIntifaceL0;
                        var cmdsAfterSwitch = mockIntiface.SnapshotLinearCommands();
                        int switchEntryDurMs = cmdsAfterSwitch.Count > cmdsBeforeSwitch ? cmdsAfterSwitch[cmdsAfterSwitch.Count - 1].DurationMs : 0;
                        // Smooth entry must both ease LastIntifaceL0 AND send a gentle hardware duration (>= 300ms)!
                        bool fadeSmoothOk = Mathf.Abs(posFirstFadeStep - posBeforeSwitch) < 0.15f && switchEntryDurMs >= 300;
                        bridge.SetIntifaceInvertL0(false);
                        // First pause tick must immediately emit StopAllDevices (0 LinearCmds); all subsequent paused frames MUST send 0!
                        int stopAllBeforePause = mockIntiface.StopAllDevicesCount;
                        bridge.StepIntifaceDirectForTest(0.06f, 0.5, 2.0, effectiveSpeed: 0.0, isPlaying: false, stateJustChanged: false);
                        Thread.Sleep(50);
                        int stopAllAfterPause = mockIntiface.StopAllDevicesCount;
                        int stoppedCountBefore = mockIntiface.SnapshotLinearCommands().Count;
                        int stoppedTriggered = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            if (bridge.StepIntifaceDirectForTest(0.06f, 0.5, 2.0, effectiveSpeed: 0.0, isPlaying: false, stateJustChanged: false))
                                stoppedTriggered++;
                        }
                        Thread.Sleep(40);
                        int stoppedCountAfter = mockIntiface.SnapshotLinearCommands().Count;
                        int stopAllAfterIdle = mockIntiface.StopAllDevicesCount;
                        bool stopAllOnPauseOk = stopAllAfterPause > stopAllBeforePause && stopAllAfterIdle == stopAllAfterPause;
                        intifaceTransitionAndStopSuppressOk = fadeSmoothOk && stopAllOnPauseOk && stoppedTriggered == 0 && stoppedCountAfter == stoppedCountBefore;

                        // 6c) Priority-2 Inbound Loopback (MFP idle + Intiface driving -> targetTransform reflects LastIntifaceL0, L1..R2 neutral!)
                        bridge.StepIntifaceDirectForTest(0.06f, 0.5, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false);
                        bridge.StepInboundApply(0.25f);
                        float expectedYOffset = (bridge.LastIntifaceL0 - 0.5f) * 2f * 0.05f;
                        float actualYOffset = targetGo.transform.localPosition.y - 0.2f;
                        bool loopbackOk =
                            Mathf.Abs(bridge.BlendWeight - 1.0f) < 0.01f &&
                            Mathf.Abs(actualYOffset - expectedYOffset) < 0.002f &&
                            Mathf.Abs(targetGo.transform.localPosition.x - 0.1f) < 1e-4f &&
                            Mathf.Abs(targetGo.transform.localPosition.z - 0.3f) < 1e-4f;

                        // 6d) MFP Priority Guard (Double-Send Prevention): connect OFS WebSocket client -> Intiface MUST stop sending!
                        bool guardBlockedWhileMfpConnected = false;
                        bool resumedAfterMfpDisconnect = false;
                        using (var mfpSimClient = new ClientWebSocket())
                        using (var mfpCts = new CancellationTokenSource(5000))
                        {
                            mfpSimClient.ConnectAsync(new Uri($"ws://127.0.0.1:{wsPort}/ofs"), mfpCts.Token).GetAwaiter().GetResult();
                            for (int w = 0; w < 50 && !wsServer.IsClientConnected; w++) Thread.Sleep(15);

                            // Wait for any in-flight Intiface packet to finish, then snapshot count
                            Thread.Sleep(40);
                            int stopAllBeforeMfp = mockIntiface.StopAllDevicesCount;
                            int countBeforeGuard = mockIntiface.SnapshotLinearCommands().Count;
                            int triggersDuringMfp = 0;
                            for (int k = 0; k < 8; k++)
                            {
                                if (bridge.StepIntifaceDirectForTest(0.06f, 0.2 + k * 0.06, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false))
                                    triggersDuringMfp++;
                            }
                            Thread.Sleep(60);
                            int countAfterGuard = mockIntiface.SnapshotLinearCommands().Count;
                            int stopAllAfterMfp = mockIntiface.StopAllDevicesCount;
                            guardBlockedWhileMfpConnected =
                                wsServer.IsClientConnected &&
                                bridge.IsMfpPriorityActive &&
                                intifaceClient.IsPausedByExternalPriority &&
                                !bridge.IsIntifaceDirectDriving &&
                                stopAllAfterMfp > stopAllBeforeMfp &&
                                triggersDuringMfp == 0 &&
                                countAfterGuard == countBeforeGuard;

                            mfpSimClient.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", mfpCts.Token).GetAwaiter().GetResult();
                        }

                        // Wait for wsServer to process MFP client disconnect, then confirm Intiface resumes automatically!
                        for (int w = 0; w < 80 && wsServer.IsClientConnected; w++) Thread.Sleep(20);
                        int countBeforeResume = mockIntiface.SnapshotLinearCommands().Count;
                        for (int k = 0; k < 5; k++)
                        {
                            bridge.StepIntifaceDirectForTest(0.06f, 0.1 + k * 0.06, 2.0, effectiveSpeed: 1.0, isPlaying: true, stateJustChanged: false);
                            Thread.Sleep(15);
                        }
                        Thread.Sleep(50);
                        int countAfterResume = mockIntiface.SnapshotLinearCommands().Count;
                        resumedAfterMfpDisconnect = !bridge.IsMfpPriorityActive && !intifaceClient.IsPausedByExternalPriority && countAfterResume > countBeforeResume;
                        intifaceMfpPriorityGuardOk = guardBlockedWhileMfpConnected && resumedAfterMfpDisconnect;

                        // 6e) Verify automatic BLE StopScanning (after grace period) + StopAllDevices on teardown + loopback UDP default
                        for (int w = 0; w < 30 && !mockIntiface.SawStopScanning; w++)
                            Thread.Sleep(20);
                        bool autoStopScanOk = mockIntiface.SawStopScanning && !intifaceClient.IsScanning;
                        int stopAllBeforeClose = mockIntiface.StopAllDevicesCount;
                        intifaceClient.StopClient();
                        Thread.Sleep(30);
                        bool stopAllOnShutdownOk = mockIntiface.StopAllDevicesCount > stopAllBeforeClose;
                        bool udpLoopbackDefaultOk = string.Equals(udpReceiver.BindAddress, "127.0.0.1", StringComparison.Ordinal);
                        UnityEngine.Debug.Log($"INTIFACE_SAFETY_DIAG: autoStopScan={autoStopScanOk} stopAllOnShutdown={stopAllOnShutdownOk} totalStopAll={mockIntiface.StopAllDevicesCount} udpBind={udpReceiver.BindAddress}");
                        intifaceLoopbackAndShutdownOk = loopbackOk && autoStopScanOk && stopAllOnShutdownOk && udpLoopbackDefaultOk &&
                                                        !intifaceClient.IsRunning && !intifaceClient.IsConnected;
                    }
                    else
                    {
                        intifaceClient.StopClient();
                    }
                }

                // Clean shutdown & immediate port re-bind check (proves zero socket/thread leaks!)
                wsServer.StopServer();
                udpReceiver.StopReceiver();
                bool portsCleanlyReleasedOk = CanBindTcpPort(wsPort) && CanBindUdpPort(udpPort) && CanBindTcpPort(mockIntifacePort);

                bool allOk =
                    dummyAxisCountOk && encryptedOpaqueOk && dummyDecryptOk && zeroRawFunscriptsInAssets &&
                    externalImportOk && wsStartedOk && wsHandshakeAndInitialPushOk && wsAllSixAxesObjectOk &&
                    wsExtended16BitOk && wsExtended64BitOver64KbOk && wsClientMaskedCommandOk &&
                    wsForceSyncOk && wsTiledLoopAndLapM1R2Ok && wsTransitionRamp2sOk && wsNullResetOk && wsPingPongAndSubprotoOk && wsRootAliasAndInvalid404Ok &&
                    udpStartedOk && udpImmediateAndIntervalMidOk && udpEndpointAndSpeedDownOk &&
                    udpInvalidTokenSafeOk && udpFallbackTimeoutOk &&
                    bridgeNullSafeOk && bridgeBlendAndFallbackOk &&
                    intifaceHandshakeAndMixedDevicesOk && intifaceRateRangeLookAheadOk &&
                    intifaceTransitionAndStopSuppressOk && intifaceMfpPriorityGuardOk &&
                    intifaceLoopbackAndShutdownOk && portsCleanlyReleasedOk;

                string json = "{"
                    + $"\"ok\":{(allOk ? "true" : "false")},"
                    + $"\"dummyPack\":{(dummyAxisCountOk && encryptedOpaqueOk && dummyDecryptOk ? "true" : "false")},"
                    + $"\"zeroRawFunscriptsInAssets\":{(zeroRawFunscriptsInAssets ? "true" : "false")},"
                    + $"\"externalImport\":{(externalImportOk ? "true" : "false")},"
                    + $"\"wsHandshakeAndInitial\":{(wsHandshakeAndInitialPushOk ? "true" : "false")},"
                    + $"\"wsSixAxesAsJsonObjects\":{(wsAllSixAxesObjectOk ? "true" : "false")},"
                    + $"\"ws16BitFrame126\":{(wsExtended16BitOk ? "true" : "false")},"
                    + $"\"ws64BitFrame127Over64KB\":{(wsExtended64BitOver64KbOk ? "true" : "false")},"
                    + $"\"wsMaskedClientCmd\":{(wsClientMaskedCommandOk ? "true" : "false")},"
                    + $"\"wsForceSync\":{(wsForceSyncOk ? "true" : "false")},"
                    + $"\"wsTiledLoopAndLapM1R2\":{(wsTiledLoopAndLapM1R2Ok ? "true" : "false")},"
                    + $"\"wsTransitionRamp2s\":{(wsTransitionRamp2sOk ? "true" : "false")},"
                    + $"\"wsNullReset\":{(wsNullResetOk ? "true" : "false")},"
                    + $"\"wsSubprotoPingPongClose\":{(wsPingPongAndSubprotoOk ? "true" : "false")},"
                    + $"\"wsRootAliasAndInvalid404\":{(wsRootAliasAndInvalid404Ok ? "true" : "false")},"
                    + $"\"udpMidAndImmediate\":{(udpImmediateAndIntervalMidOk ? "true" : "false")},"
                    + $"\"udpEndpointAndSpeedDown\":{(udpEndpointAndSpeedDownOk ? "true" : "false")},"
                    + $"\"udpInvalidTokenSafe\":{(udpInvalidTokenSafeOk ? "true" : "false")},"
                    + $"\"udpFallbackTimeout\":{(udpFallbackTimeoutOk ? "true" : "false")},"
                    + $"\"bridgeNullSafe\":{(bridgeNullSafeOk ? "true" : "false")},"
                    + $"\"bridgeBlendAndFallback\":{(bridgeBlendAndFallbackOk ? "true" : "false")},"
                    + $"\"intifaceHandshakeAndMixedDevices\":{(intifaceHandshakeAndMixedDevicesOk ? "true" : "false")},"
                    + $"\"intifaceRateRangeLookAhead\":{(intifaceRateRangeLookAheadOk ? "true" : "false")},"
                    + $"\"intifaceTransitionAndStopSuppress\":{(intifaceTransitionAndStopSuppressOk ? "true" : "false")},"
                    + $"\"intifaceMfpPriorityGuard\":{(intifaceMfpPriorityGuardOk ? "true" : "false")},"
                    + $"\"intifaceLoopbackAndShutdown\":{(intifaceLoopbackAndShutdownOk ? "true" : "false")},"
                    + $"\"portsCleanlyReleased\":{(portsCleanlyReleasedOk ? "true" : "false")}"
                    + "}";

                UnityEngine.Debug.Log("MFP_BRIDGE_VERIFY: " + json);
                UnityEngine.Debug.Log("RESULT_JSON:" + json);

                // Clean up temporary verification objects & assets BEFORE EditorApplication.Exit (Exit terminates before finally!)
                CleanupTempObjects(ref hostGo, ref targetGo, tempExternalDir, tempImportAssetFolder);

                if (!allOk)
                    EditorApplication.Exit(1);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError("MFP_BRIDGE_VERIFY_ERROR: " + ex);
                CleanupTempObjects(ref hostGo, ref targetGo, tempExternalDir, tempImportAssetFolder);
                EditorApplication.Exit(1);
            }
            finally
            {
                CleanupTempObjects(ref hostGo, ref targetGo, tempExternalDir, tempImportAssetFolder);
            }
        }

        private static void CleanupTempObjects(
            ref GameObject hostGo,
            ref GameObject targetGo,
            string tempExternalDir,
            string tempImportAssetFolder)
        {
            if (hostGo != null) { UnityEngine.Object.DestroyImmediate(hostGo); hostGo = null; }
            if (targetGo != null) { UnityEngine.Object.DestroyImmediate(targetGo); targetGo = null; }
            if (!string.IsNullOrEmpty(tempExternalDir) && Directory.Exists(tempExternalDir))
            {
                try { Directory.Delete(tempExternalDir, recursive: true); } catch { }
            }
            if (!string.IsNullOrEmpty(tempImportAssetFolder) && AssetDatabase.IsValidFolder(tempImportAssetFolder))
            {
                AssetDatabase.DeleteAsset(tempImportAssetFolder);
                AssetDatabase.SaveAssets();
            }
        }

        private static string ReceiveWsText(ClientWebSocket client, CancellationToken ct)
        {
            byte[] buf = new byte[16384];
            using (var ms = new MemoryStream())
            {
                while (true)
                {
                    WebSocketReceiveResult res = client.ReceiveAsync(new ArraySegment<byte>(buf), ct).GetAwaiter().GetResult();
                    if (res.MessageType == WebSocketMessageType.Close)
                        return string.Empty;
                    ms.Write(buf, 0, res.Count);
                    if (res.EndOfMessage)
                        break;
                }
                return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        private static string BuildLargeFunscriptJson(int actionCount)
        {
            var sb = new StringBuilder(actionCount * 22 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");
            for (int i = 0; i < actionCount; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"at\":").Append(i * 10).Append(",\"pos\":").Append((i * 7) % 101).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static bool TestRawSubprotocolPingPongClose(int port)
        {
            using (var tcp = new TcpClient())
            {
                tcp.ReceiveTimeout = 3000;
                tcp.SendTimeout = 3000;
                tcp.Connect(IPAddress.Loopback, port);
                NetworkStream stream = tcp.GetStream();

                string key = "dGhlIHNhbXBsZSBub25jZQ==";
                string expectedAccept = MfpOfsWebSocketServer.ComputeWebSocketAcceptKey(key);
                string req =
                    "GET /ofs HTTP/1.1\r\n" +
                    $"Host: 127.0.0.1:{port}\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    $"Sec-WebSocket-Key: {key}\r\n" +
                    "Sec-WebSocket-Protocol: ofs.api.v1, custom\r\n" +
                    "Sec-WebSocket-Version: 13\r\n\r\n";
                byte[] reqBytes = Encoding.ASCII.GetBytes(req);
                stream.Write(reqBytes, 0, reqBytes.Length);
                stream.Flush();

                // Read HTTP 101 response
                byte[] respBuf = new byte[2048];
                int total = 0;
                int headerEnd = -1;
                while (total < respBuf.Length)
                {
                    int n = stream.Read(respBuf, total, respBuf.Length - total);
                    if (n <= 0) return false;
                    total += n;
                    string s = Encoding.ASCII.GetString(respBuf, 0, total);
                    int idx = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (idx >= 0) { headerEnd = idx + 4; break; }
                }
                if (headerEnd < 0) return false;
                string respHeader = Encoding.ASCII.GetString(respBuf, 0, headerEnd);
                bool handshakeOk =
                    respHeader.Contains("101 Switching Protocols") &&
                    respHeader.Contains($"Sec-WebSocket-Accept: {expectedAccept}") &&
                    respHeader.Contains("Sec-WebSocket-Protocol: ofs.api.v1");
                if (!handshakeOk) return false;

                // Send a masked Ping frame with payload "PING"
                byte[] pingPayload = Encoding.ASCII.GetBytes("PING");
                byte[] mask = { 0x12, 0x34, 0x56, 0x78 };
                byte[] pingFrame = new byte[2 + 4 + pingPayload.Length];
                pingFrame[0] = 0x89; // FIN + Ping
                pingFrame[1] = (byte)(0x80 | pingPayload.Length); // MASK + len
                Buffer.BlockCopy(mask, 0, pingFrame, 2, 4);
                for (int i = 0; i < pingPayload.Length; i++)
                    pingFrame[6 + i] = (byte)(pingPayload[i] ^ mask[i & 3]);
                stream.Write(pingFrame, 0, pingFrame.Length);
                stream.Flush();

                // Expect unmasked Pong frame echoing "PING" (note: pack is null so zero initial event frames precede it!)
                byte[] pongBuf = new byte[6];
                int readPong = 0;
                while (readPong < pongBuf.Length)
                {
                    int n = stream.Read(pongBuf, readPong, pongBuf.Length - readPong);
                    if (n <= 0) return false;
                    readPong += n;
                }
                bool pongOk = pongBuf[0] == 0x8A && pongBuf[1] == 4 &&
                              Encoding.ASCII.GetString(pongBuf, 2, 4) == "PING";

                // Send masked Close frame (code 1000) and expect unmasked Close reply (0x88)
                byte[] closeFrame = new byte[2 + 4 + 2];
                closeFrame[0] = 0x88;
                closeFrame[1] = 0x82;
                Buffer.BlockCopy(mask, 0, closeFrame, 2, 4);
                closeFrame[6] = (byte)(0x03 ^ mask[0]);
                closeFrame[7] = (byte)(0xE8 ^ mask[1]);
                stream.Write(closeFrame, 0, closeFrame.Length);
                stream.Flush();

                byte[] closeResp = new byte[4];
                int readClose = 0;
                while (readClose < closeResp.Length)
                {
                    int n = stream.Read(closeResp, readClose, closeResp.Length - readClose);
                    if (n <= 0) break;
                    readClose += n;
                }
                bool closeOk = readClose >= 2 && closeResp[0] == 0x88;
                return pongOk && closeOk;
            }
        }

        private static bool TestRootAliasAnd404(int port)
        {
            bool rootOk = false;
            using (var rootClient = new ClientWebSocket())
            using (var cts = new CancellationTokenSource(4000))
            {
                rootClient.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), cts.Token).GetAwaiter().GetResult();
                rootOk = rootClient.State == WebSocketState.Open;
                rootClient.CloseAsync(WebSocketCloseStatus.NormalClosure, "ok", cts.Token).GetAwaiter().GetResult();
            }

            bool invalid404Ok = false;
            using (var tcp = new TcpClient())
            {
                tcp.ReceiveTimeout = 2000;
                tcp.SendTimeout = 2000;
                tcp.Connect(IPAddress.Loopback, port);
                NetworkStream stream = tcp.GetStream();
                string req =
                    "GET /not_ofs_endpoint HTTP/1.1\r\n" +
                    $"Host: 127.0.0.1:{port}\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                    "Sec-WebSocket-Version: 13\r\n\r\n";
                byte[] reqBytes = Encoding.ASCII.GetBytes(req);
                stream.Write(reqBytes, 0, reqBytes.Length);
                stream.Flush();

                byte[] respBuf = new byte[512];
                int n = stream.Read(respBuf, 0, respBuf.Length);
                if (n > 0)
                {
                    string resp = Encoding.ASCII.GetString(respBuf, 0, n);
                    invalid404Ok = resp.Contains("404 Not Found");
                }
            }

            return rootOk && invalid404Ok;
        }

        private static bool CanBindTcpPort(int port)
        {
            if (port <= 0) return false;
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port);
                l.Start();
                l.Stop();
                return true;
            }
            catch { return false; }
        }

        private static bool CanBindUdpPort(int port)
        {
            if (port <= 0) return false;
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Bind(new IPEndPoint(IPAddress.Any, port));
                    return true;
                }
            }
            catch { return false; }
        }

        private readonly struct MockLinearRecord
        {
            public readonly int DeviceIndex;
            public readonly int DurationMs;
            public readonly float Position;

            public MockLinearRecord(int deviceIndex, int durationMs, float position)
            {
                DeviceIndex = deviceIndex;
                DurationMs = durationMs;
                Position = position;
            }
        }

        /// <summary>
        /// Minimal in-process RFC 6455 Mock Buttplug v3 WebSocket server on an ephemeral localhost port
        /// for deterministic automated verification of IntifaceButtplugClient + MFP double-send guard.
        /// </summary>
        private sealed class MockIntifaceButtplugV3Server : IDisposable
        {
            private readonly object _recLock = new object();
            private readonly List<MockLinearRecord> _linearRecords = new List<MockLinearRecord>(64);
            private TcpListener _listener;
            private Thread _thread;
            private volatile bool _running;

            public int BoundPort { get; private set; }
            public volatile bool SawRequestServerInfoV3;
            public volatile bool SawRequestDeviceList;
            public volatile bool SawStartScanning;
            public volatile bool SawStopScanning;
            public volatile bool SawNonZeroActuatorIndex;
            private int _stopAllDevicesCount;
            public int StopAllDevicesCount => Volatile.Read(ref _stopAllDevicesCount);

            public void Start()
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _running = true;
                _thread = new Thread(ServerLoop) { IsBackground = true, Name = "MockIntifaceV3_Verify" };
                _thread.Start();
            }

            public List<MockLinearRecord> SnapshotLinearCommands()
            {
                lock (_recLock) return new List<MockLinearRecord>(_linearRecords);
            }

            public void Dispose()
            {
                _running = false;
                try { _listener?.Stop(); } catch { }
                try { if (_thread != null && _thread.IsAlive) _thread.Join(300); } catch { }
            }

            private void ServerLoop()
            {
                while (_running)
                {
                    TcpClient tcp = null;
                    try
                    {
                        if (!_listener.Pending())
                        {
                            Thread.Sleep(10);
                            continue;
                        }
                        tcp = _listener.AcceptTcpClient();
                        HandleClient(tcp);
                    }
                    catch { }
                    finally
                    {
                        try { tcp?.Close(); } catch { }
                    }
                }
            }

            private void HandleClient(TcpClient tcp)
            {
                tcp.ReceiveTimeout = 200;
                tcp.SendTimeout = 1000;
                NetworkStream stream = tcp.GetStream();

                // Read HTTP Upgrade request
                byte[] headerBuf = new byte[4096];
                int hTotal = 0;
                string headerStr = string.Empty;
                int waitTries = 0;
                while (_running && hTotal < headerBuf.Length && waitTries < 20)
                {
                    try
                    {
                        int n = stream.Read(headerBuf, hTotal, headerBuf.Length - hTotal);
                        if (n <= 0) return;
                        hTotal += n;
                        headerStr = Encoding.ASCII.GetString(headerBuf, 0, hTotal);
                        if (headerStr.Contains("\r\n\r\n")) break;
                    }
                    catch (IOException) { waitTries++; }
                }
                if (!headerStr.Contains("\r\n\r\n")) return;

                string wsKey = null;
                foreach (string line in headerStr.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                    {
                        wsKey = line.Substring("Sec-WebSocket-Key:".Length).Trim();
                        break;
                    }
                }
                if (string.IsNullOrEmpty(wsKey)) return;

                string accept = MfpOfsWebSocketServer.ComputeWebSocketAcceptKey(wsKey);
                string resp =
                    "HTTP/1.1 101 Switching Protocols\r\n" +
                    "Upgrade: websocket\r\n" +
                    "Connection: Upgrade\r\n" +
                    $"Sec-WebSocket-Accept: {accept}\r\n\r\n";
                byte[] respBytes = Encoding.ASCII.GetBytes(resp);
                stream.Write(respBytes, 0, respBytes.Length);
                stream.Flush();

                while (_running)
                {
                    string text = ReadClientWsTextFrame(stream, out bool closed);
                    if (closed) break;
                    if (string.IsNullOrEmpty(text)) continue;

                    if (text.Contains("\"RequestServerInfo\"") && text.Contains("\"MessageVersion\":3"))
                    {
                        SawRequestServerInfoV3 = true;
                        WriteServerWsTextFrame(stream, "[{\"ServerInfo\":{\"Id\":1,\"ServerName\":\"MockIntiface\",\"MessageVersion\":3,\"MaxPingTime\":0}}]");
                    }
                    if (text.Contains("\"RequestDeviceList\""))
                    {
                        SawRequestDeviceList = true;
                        // Expose BOTH a vibrate-only device (idx 1) AND a 3-actuator linear device (idx 0: simulating OSR2/SR6)
                        // to prove IntifaceButtplugClient ignores vibrate-only AND drives strictly Index 0 (L0) ONLY!
                        const string devList =
                            "[{\"DeviceList\":{\"Id\":2,\"Devices\":[" +
                            "{\"DeviceName\":\"MockVibeOnly\",\"DeviceIndex\":1,\"DeviceMessages\":{\"ScalarCmd\":[{\"StepCount\":20,\"ActuatorType\":\"Vibrate\"}]}}," +
                            "{\"DeviceName\":\"MockMultiAxisLinear\",\"DeviceIndex\":0,\"DeviceMessages\":{\"LinearCmd\":[{\"StepCount\":100,\"ActuatorType\":\"Position\"},{\"StepCount\":100,\"ActuatorType\":\"Position\"},{\"StepCount\":100,\"ActuatorType\":\"Position\"}]}}" +
                            "]}}]";
                        WriteServerWsTextFrame(stream, devList);
                    }
                    if (text.Contains("\"StartScanning\""))
                    {
                        SawStartScanning = true;
                        WriteServerWsTextFrame(stream, "[{\"Ok\":{\"Id\":3}}]");
                    }
                    if (text.Contains("\"StopScanning\""))
                    {
                        SawStopScanning = true;
                        WriteServerWsTextFrame(stream, "[{\"Ok\":{\"Id\":4}}]");
                    }
                    if (text.Contains("\"StopAllDevices\""))
                    {
                        Interlocked.Increment(ref _stopAllDevicesCount);
                        WriteServerWsTextFrame(stream, "[{\"Ok\":{\"Id\":5}}]");
                    }
                    if (text.Contains("\"LinearCmd\""))
                    {
                        ParseAndRecordLinearCmd(text);
                    }
                }
            }

            private void ParseAndRecordLinearCmd(string json)
            {
                if (json.Contains("\"Index\":1") || json.Contains("\"Index\":2") || json.Contains("\"Index\":3"))
                    SawNonZeroActuatorIndex = true;
                int devIdx = ExtractIntAfter(json, "\"DeviceIndex\":", -1);
                int durMs = ExtractIntAfter(json, "\"Duration\":", -1);
                float pos = ExtractFloatAfter(json, "\"Position\":", -1f);
                if (devIdx >= 0 && durMs >= 0 && pos >= 0f)
                {
                    lock (_recLock)
                        _linearRecords.Add(new MockLinearRecord(devIdx, durMs, pos));
                }
            }

            private static int ExtractIntAfter(string s, string token, int fallback)
            {
                int i = s.IndexOf(token, StringComparison.Ordinal);
                if (i < 0) return fallback;
                i += token.Length;
                int j = i;
                while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '-')) j++;
                return int.TryParse(s.Substring(i, j - i), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : fallback;
            }

            private static float ExtractFloatAfter(string s, string token, float fallback)
            {
                int i = s.IndexOf(token, StringComparison.Ordinal);
                if (i < 0) return fallback;
                i += token.Length;
                int j = i;
                while (j < s.Length && (char.IsDigit(s[j]) || s[j] == '.' || s[j] == '-')) j++;
                return float.TryParse(s.Substring(i, j - i), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : fallback;
            }

            private string ReadClientWsTextFrame(NetworkStream stream, out bool closed)
            {
                closed = false;
                byte[] hdr = new byte[2];
                try
                {
                    if (!ReadExact(stream, hdr, 0, 2)) { closed = true; return null; }
                }
                catch (IOException) { return null; }

                int opcode = hdr[0] & 0x0F;
                bool masked = (hdr[1] & 0x80) != 0;
                long payloadLen = hdr[1] & 0x7F;
                if (payloadLen == 126)
                {
                    byte[] ext = new byte[2];
                    if (!ReadExact(stream, ext, 0, 2)) { closed = true; return null; }
                    payloadLen = (ext[0] << 8) | ext[1];
                }
                else if (payloadLen == 127)
                {
                    byte[] ext = new byte[8];
                    if (!ReadExact(stream, ext, 0, 8)) { closed = true; return null; }
                    payloadLen = 0;
                    for (int k = 0; k < 8; k++) payloadLen = (payloadLen << 8) | ext[k];
                }

                byte[] mask = null;
                if (masked)
                {
                    mask = new byte[4];
                    if (!ReadExact(stream, mask, 0, 4)) { closed = true; return null; }
                }

                byte[] payload = new byte[payloadLen];
                if (payloadLen > 0 && !ReadExact(stream, payload, 0, (int)payloadLen)) { closed = true; return null; }
                if (masked && mask != null)
                {
                    for (int i = 0; i < payload.Length; i++)
                        payload[i] ^= mask[i & 3];
                }

                if (opcode == 0x8) { closed = true; return null; }
                if (opcode == 0x9)
                {
                    // Pong reply
                    byte[] pong = new byte[2 + payload.Length];
                    pong[0] = 0x8A;
                    pong[1] = (byte)Math.Min(125, payload.Length);
                    if (payload.Length > 0 && payload.Length <= 125) Buffer.BlockCopy(payload, 0, pong, 2, payload.Length);
                    stream.Write(pong, 0, pong.Length);
                    return null;
                }
                return opcode == 0x1 ? Encoding.UTF8.GetString(payload) : null;
            }

            private static bool ReadExact(NetworkStream stream, byte[] buf, int offset, int count)
            {
                int read = 0;
                while (read < count)
                {
                    int n = stream.Read(buf, offset + read, count - read);
                    if (n <= 0) return false;
                    read += n;
                }
                return true;
            }

            private static void WriteServerWsTextFrame(NetworkStream stream, string text)
            {
                byte[] data = Encoding.UTF8.GetBytes(text);
                using (var ms = new MemoryStream(data.Length + 10))
                {
                    ms.WriteByte(0x81);
                    if (data.Length < 126)
                    {
                        ms.WriteByte((byte)data.Length);
                    }
                    else
                    {
                        ms.WriteByte(126);
                        ms.WriteByte((byte)((data.Length >> 8) & 0xFF));
                        ms.WriteByte((byte)(data.Length & 0xFF));
                    }
                    ms.Write(data, 0, data.Length);
                    byte[] frame = ms.ToArray();
                    stream.Write(frame, 0, frame.Length);
                    stream.Flush();
                }
            }
        }
    }
}
#endif
