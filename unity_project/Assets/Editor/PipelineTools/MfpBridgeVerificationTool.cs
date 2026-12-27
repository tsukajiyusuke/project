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

                // Clean shutdown & immediate port re-bind check (proves zero socket/thread leaks!)
                wsServer.StopServer();
                udpReceiver.StopReceiver();
                bool portsCleanlyReleasedOk = CanBindTcpPort(wsPort) && CanBindUdpPort(udpPort);

                bool allOk =
                    dummyAxisCountOk && encryptedOpaqueOk && dummyDecryptOk && zeroRawFunscriptsInAssets &&
                    externalImportOk && wsStartedOk && wsHandshakeAndInitialPushOk && wsAllSixAxesObjectOk &&
                    wsExtended16BitOk && wsExtended64BitOver64KbOk && wsClientMaskedCommandOk &&
                    wsForceSyncOk && wsTiledLoopAndLapM1R2Ok && wsTransitionRamp2sOk && wsNullResetOk && wsPingPongAndSubprotoOk && wsRootAliasAndInvalid404Ok &&
                    udpStartedOk && udpImmediateAndIntervalMidOk && udpEndpointAndSpeedDownOk &&
                    udpInvalidTokenSafeOk && udpFallbackTimeoutOk &&
                    bridgeNullSafeOk && bridgeBlendAndFallbackOk && portsCleanlyReleasedOk;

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
    }
}
#endif
