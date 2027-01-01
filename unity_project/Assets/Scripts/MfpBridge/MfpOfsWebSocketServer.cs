using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using UnityEngine;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Lightweight RFC 6455 WebSocket server emulating the OpenFunscripter (OFS) WebSocket API
    /// (MultiFunPlayer OfsMediaSource compatible: default ws://127.0.0.1:8080/ofs).
    ///
    /// Streams decrypted multi-axis Funscript JSON objects (L0..R2) and playback state strictly
    /// from memory without ever writing raw .funscript files to disk. Uses only standard C# BCL
    /// APIs (TcpListener, SHA1, NetworkStream, Thread) with full RFC 6455 7-bit, 16-bit (126),
    /// and 64-bit (127) payload framing, client unmasking, and Ping/Pong/Close handling.
    /// </summary>
    public class MfpOfsWebSocketServer : MonoBehaviour
    {
        private const string WebSocketMagicGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        private const int MaxHandshakeHeaderBytes = 16 * 1024;
        private const int MaxIncomingFrameBytes = 4 * 1024 * 1024;
        private const int ClientReadPollTimeoutMs = 250;
        private const int ClientSendTimeoutMs = 1500;

        public const byte OpcodeContinuation = 0x0;
        public const byte OpcodeText = 0x1;
        public const byte OpcodeBinary = 0x2;
        public const byte OpcodeClose = 0x8;
        public const byte OpcodePing = 0x9;
        public const byte OpcodePong = 0xA;

        [Header("Server Endpoint (Matches MFP OfsMediaSource Default)")]
        [SerializeField] private string bindAddress = "127.0.0.1";
        [SerializeField] private int port = 8080;
        [SerializeField] private string endpointPath = "/ofs";
        [Tooltip("Also accept WebSocket connections to '/' (MultiFunPlayer UI sometimes strips '/ofs' when editing the OFS URI).")]
        [SerializeField] private bool acceptRootPathAlias = true;
        [Tooltip("Optional preferred subprotocol. Only echoed when the client requests Sec-WebSocket-Protocol.")]
        [SerializeField] private string preferredSubProtocol = string.Empty;

        [Header("Sync & Lifecycle")]
        [Range(0.05f, 0.50f)]
        [SerializeField] private float timeSyncIntervalSec = 0.15f;
        [SerializeField] private bool autoStartOnEnable = true;
        [Tooltip("When true, sends a flat 50% neutral hold Funscript for axes not included in the active pack so MultiFunPlayer MotionProviders / LinkAxis cannot move unused axes.")]
        [SerializeField] private bool lockUnusedAxesAtNeutral = true;
        [SerializeField] private bool verboseLogging = false;

        /// <summary>Optional callback invoked on background thread when MFP sends a JSON command frame.</summary>
        public event Action<string> OnClientCommandReceived;

        private sealed class ClientSession
        {
            public readonly int Id;
            public readonly TcpClient Tcp;
            public readonly NetworkStream Stream;
            public readonly object SendLock = new object();
            public Thread ReadThread;
            public volatile bool Closed;

            public ClientSession(int id, TcpClient tcp, NetworkStream stream)
            {
                Id = id;
                Tcp = tcp;
                Stream = stream;
            }
        }

        private readonly object _lifecycleLock = new object();
        private readonly object _clientsLock = new object();
        private readonly object _stateLock = new object();
        private readonly List<ClientSession> _clients = new List<ClientSession>(4);

        private TcpListener _listener;
        private Thread _acceptThread;
        private volatile bool _running;
        private int _nextClientId;

        // Cached in-memory active pack & playback state (sent immediately on new client connection)
        private bool _hasActivePack;
        private string _activeMediaId = string.Empty;
        private double _activeDurationSec;
        private int _activeLoopRepeats = 1;
        private readonly Dictionary<MfpAxis, string> _activeAxesJson = new Dictionary<MfpAxis, string>(MfpAxisUtility.AxisCount);
        private readonly Dictionary<MfpAxis, List<(long atMs, int pos)>> _activeAxesKeyframes = new Dictionary<MfpAxis, List<(long atMs, int pos)>>(MfpAxisUtility.AxisCount);
        private readonly List<(double timeSec, float pos01)> _activeNormalizedL0Cycle = new List<(double timeSec, float pos01)>(128);
        private double _activeNormalizedL0CycleDurSec;
        private readonly int[] _axisConstantHoldValue = { -1, -1, -1, -1, -1, -1 };
        private double _lastTimeSec;
        private double _lastBroadcastTimeSec;
        private double _lastSpeed = 1.0;
        private bool _lastPlaying;
        private long _lastTimeBroadcastTicks;
        private bool _hasSentPlaybackState;

        public bool IsRunning => _running;
        public int BoundPort { get; private set; }
        public string EndpointPath => NormalizeEndpointPath(endpointPath);
        public string ActiveMediaId { get { lock (_stateLock) return _activeMediaId; } }
        public bool HasActivePack { get { lock (_stateLock) return _hasActivePack; } }
        public int ActiveLoopRepeats { get { lock (_stateLock) return _activeLoopRepeats; } }
        public bool LockUnusedAxesAtNeutral { get => lockUnusedAxesAtNeutral; set => lockUnusedAxesAtNeutral = value; }
        public int ConnectedClientCount
        {
            get { lock (_clientsLock) return _clients.Count; }
        }
        public bool IsClientConnected => ConnectedClientCount > 0;

        private void OnEnable()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
            {
                if (Application.isPlaying)
                    enabled = false;
                return;
            }
            if (autoStartOnEnable && Application.isPlaying)
                StartServer();
        }

        private void OnDisable()
        {
            StopServer();
        }

        private void OnApplicationQuit()
        {
            StopServer();
        }

        private void OnDestroy()
        {
            StopServer();
        }

        /// <summary>
        /// Configures endpoint parameters before calling StartServer() (useful for tests or runtime config).
        /// </summary>
        public void ConfigureEndpoint(string address, int listenPort, string path = "/ofs", float syncInterval = 0.15f)
        {
            bindAddress = string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim();
            port = Mathf.Clamp(listenPort, 0, 65535);
            endpointPath = string.IsNullOrWhiteSpace(path) ? "/ofs" : path.Trim();
            timeSyncIntervalSec = Mathf.Clamp(syncInterval, 0.05f, 0.50f);
        }

        public bool StartServer()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return false;

            lock (_lifecycleLock)
            {
                if (_running)
                    return true;

                try
                {
                    if (!IPAddress.TryParse(bindAddress, out IPAddress ip))
                        ip = IPAddress.Loopback;

                    if (port > 0)
                        WarnIfPortAlreadyHasActiveListener(port);

                    _listener = new TcpListener(ip, port);
                    _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    _listener.Start();

                    BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
                    _running = true;

                    _acceptThread = new Thread(AcceptLoop)
                    {
                        Name = "MfpOfsWebSocketServer_Accept",
                        IsBackground = true
                    };
                    _acceptThread.Start();

                    Debug.Log($"[MfpOfsWebSocketServer] Listening on ws://{ip}:{BoundPort}{EndpointPath} (rootAlias={(acceptRootPathAlias ? "on" : "off")})");

                    return true;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[MfpOfsWebSocketServer] Failed to start on {bindAddress}:{port}: {ex.Message}");
                    StopServerInternal();
                    return false;
                }
            }
        }

        public void StopServer()
        {
            lock (_lifecycleLock)
            {
                StopServerInternal();
            }
        }

        private void StopServerInternal()
        {
            _running = false;

            TcpListener listenerToStop = _listener;
            _listener = null;
            if (listenerToStop != null)
            {
                try { listenerToStop.Stop(); }
                catch { }
            }

            List<ClientSession> snapshot;
            lock (_clientsLock)
            {
                snapshot = new List<ClientSession>(_clients);
                _clients.Clear();
            }

            for (int i = 0; i < snapshot.Count; i++)
                CloseClientSession(snapshot[i], sendCloseFrame: true);

            Thread acceptT = _acceptThread;
            _acceptThread = null;
            if (acceptT != null && acceptT.IsAlive && acceptT != Thread.CurrentThread)
            {
                try { acceptT.Join(300); }
                catch { }
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                Thread rt = snapshot[i].ReadThread;
                if (rt != null && rt.IsAlive && rt != Thread.CurrentThread)
                {
                    try { rt.Join(300); }
                    catch { }
                }
            }

            BoundPort = 0;
        }

        /// <summary>
        /// Decrypts the given EncryptedFunscriptPack strictly in memory and broadcasts all present axes
        /// (plus 50% neutral-lock or funscript_remove for absent axes) to all connected MultiFunPlayer clients.
        /// When rampDurationSec &gt; 0 and rampStartPos0100 != null, prepends a smooth ramp from each axis's
        /// current position (t=0ms) to the incoming motion's exact initial position (t=rampMs) followed by
        /// seamless tiled repetitions, so the stroker glides gently to the new initial pose with zero jerk.
        /// </summary>
        public void SetActivePack(
            EncryptedFunscriptPack pack,
            float durationOverrideSec = -1f,
            int loopRepeats = 1,
            double initialTimeSec = -1.0,
            double initialSpeed = -1.0,
            bool? initialPlaying = null,
            float rampDurationSec = 0f,
            int[] rampStartPos0100 = null,
            double startOffsetSec = 0.0)
        {
            List<string> outgoingEvents;
            int safeRepeats = Mathf.Clamp(loopRepeats, 1, 1200);
            double safeRampSec = rampDurationSec > 0.01f ? rampDurationSec : 0.0;
            double safeStartOffsetSec = Math.Max(0.0, startOffsetSec);

            lock (_stateLock)
            {
                if (pack == null || !pack.HasAnyValidAxis)
                {
                    bool hadPack = _hasActivePack;
                    _hasActivePack = false;
                    _activeMediaId = string.Empty;
                    _activeDurationSec = 0.0;
                    _activeLoopRepeats = 1;
                    _activeAxesJson.Clear();
                    _activeAxesKeyframes.Clear();
                    _activeNormalizedL0Cycle.Clear();
                    _activeNormalizedL0CycleDurSec = 0.0;
                    ResetConstantHoldTrackingLocked();
                    _lastPlaying = false;
                    _hasSentPlaybackState = false;

                    if (!hadPack)
                        return;

                    outgoingEvents = new List<string>(3)
                    {
                        BuildEventJson("play_change", "{\"playing\":false}"),
                        BuildEventJson("project_change", "{}"),
                        BuildEventJson("media_change", "{\"path\":\"\"}")
                    };
                }
                else
                {
                    // Decrypt purely in memory — never touch disk.
                    Dictionary<MfpAxis, string> decrypted = pack.DecryptAllAxesToMemory();
                    string newMediaId = pack.MediaId;
                    double singleLoopDuration = durationOverrideSec > 0.001f ? durationOverrideSec : pack.DurationSec;
                    if (singleLoopDuration <= 0.001)
                        singleLoopDuration = 1.0;

                    int effectiveRepeats = safeRepeats;
                    if (effectiveRepeats > 1)
                    {
                        // Cap tiled action count per axis (~12,000 actions max) so dense packs stay lightweight.
                        int maxLoopActions = 1;
                        foreach (var kv in decrypted)
                        {
                            if (EncryptedFunscriptPack.ValidateFunscriptJson(kv.Value, out int cnt, out _, out _) && cnt > maxLoopActions)
                                maxLoopActions = cnt;
                        }
                        int cap = Math.Max(1, 12000 / Math.Max(1, maxLoopActions));
                        if (effectiveRepeats > cap)
                            effectiveRepeats = cap;
                    }

                    double clampedStartOffset = safeStartOffsetSec % singleLoopDuration;
                    double totalDurationSec = safeRampSec + Math.Max(singleLoopDuration, singleLoopDuration * effectiveRepeats - clampedStartOffset);
                    _hasActivePack = decrypted.Count > 0;
                    _activeMediaId = newMediaId;
                    _activeLoopRepeats = effectiveRepeats;
                    _activeDurationSec = Math.Max(0.0, totalDurationSec);
                    _activeAxesJson.Clear();
                    _activeAxesKeyframes.Clear();
                    _activeNormalizedL0Cycle.Clear();
                    _activeNormalizedL0CycleDurSec = singleLoopDuration;
                    ResetConstantHoldTrackingLocked();

                    for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                    {
                        MfpAxis axis = MfpAxisUtility.AllAxes[i];
                        int startPos = (rampStartPos0100 != null && i < rampStartPos0100.Length)
                            ? Mathf.Clamp(rampStartPos0100[i], 0, 100)
                            : 50;

                        if (decrypted.TryGetValue(axis, out string rawJson) && !string.IsNullOrWhiteSpace(rawJson))
                        {
                            if (axis == MfpAxis.L0)
                                CacheNormalizedL0CycleLocked(rawJson, singleLoopDuration, singleLoopDuration);
                            string finalJson = (effectiveRepeats > 1 || safeRampSec > 0.001 || clampedStartOffset > 0.001)
                                ? TileFunscriptWithRampInMemory(rawJson, singleLoopDuration, effectiveRepeats, safeRampSec, startPos, out List<(long atMs, int pos)> kfs, clampedStartOffset)
                                : ParseAndPassThrough(rawJson, out kfs);
                            _activeAxesJson[axis] = finalJson;
                            _activeAxesKeyframes[axis] = kfs;
                        }
                        else if (lockUnusedAxesAtNeutral)
                        {
                            string holdJson = BuildNeutralRampAndHoldFunscriptJson(totalDurationSec, safeRampSec, startPos, stepMs: 2000, out List<(long atMs, int pos)> kfs);
                            _activeAxesJson[axis] = holdJson;
                            _activeAxesKeyframes[axis] = kfs;
                        }
                    }

                    if (initialTimeSec >= 0.0)
                    {
                        _lastTimeSec = initialTimeSec;
                        _lastBroadcastTimeSec = initialTimeSec;
                    }
                    if (initialSpeed > 0.001)
                        _lastSpeed = Math.Max(0.01, initialSpeed);
                    if (initialPlaying.HasValue)
                        _lastPlaying = initialPlaying.Value;
                    _lastTimeBroadcastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                    _hasSentPlaybackState = true;

                    outgoingEvents = BuildFullStateEventBatchLocked(includeProjectReset: true);
                }
            }

            BroadcastTextBatch(outgoingEvents);
        }

        /// <summary>
        /// Continuously transitions the active MultiFunPlayer OFS stream to a new pack IN-PLACE at monotonic
        /// stream timestamp anchorTimeSec without sending project_change, media_change, or seeking backward!
        ///
        /// Keeps each burst ultra-compact (&lt; ~6 KB: caps live window to &lt;= 30 loops, emits &lt;= 6 points for
        /// constant/neutral axes, skips unchanged neutral axes, and sends active animated axes FIRST) so
        /// MultiFunPlayer parses all axes in &lt; 1 ms with zero secondary-axis lag.
        /// Supports optional virtualLoopDurationSec scaling (e.g., 1.0s/cycle) so all motions stream near speed ~1.0.
        /// </summary>
        public void TransitionToPackInPlace(
            EncryptedFunscriptPack pack,
            double singleLoopDurationSec,
            int loopRepeats,
            double anchorTimeSec,
            double playbackSpeed,
            bool isPlaying,
            double blendScriptSpanSec,
            int[] curPos0100,
            double clipStartOffsetSec,
            bool forceFullSessionReset = false,
            string streamMediaId = "milltina_live",
            double virtualDurationSec = 86400.0,
            double virtualLoopDurationSec = -1.0)
        {
            if (pack == null || !pack.HasAnyValidAxis)
            {
                TransitionToNeutralInPlace(anchorTimeSec, playbackSpeed, isPlaying, blendScriptSpanSec, curPos0100, forceFullSessionReset, streamMediaId, virtualDurationSec);
                return;
            }

            string stableMediaId = MfpAxisUtility.SanitizeMediaStem(string.IsNullOrWhiteSpace(streamMediaId) ? "milltina_live" : streamMediaId);
            double rawSingleDur = singleLoopDurationSec > 0.001 ? singleLoopDurationSec : Math.Max(0.001, pack.DurationSec);
            double streamSingleDur = virtualLoopDurationSec > 0.001 ? virtualLoopDurationSec : rawSingleDur;
            double safeAnchorSec = Math.Max(0.0, anchorTimeSec);
            double safeSpeed = Math.Max(0.01, playbackSpeed);
            double safeBlendSpanSec = Math.Max(0.0, blendScriptSpanSec);
            double safeClipStartSec = Math.Max(0.0, clipStartOffsetSec) % streamSingleDur;
            // Keep live streaming bursts lean (<= 30 loops ~= 60-90s; MfpAnimationBridge extends seamlessly in-place)
            int safeRepeats = Mathf.Clamp(loopRepeats, 1, 30);
            double safeTotalDur = Math.Max(virtualDurationSec, safeAnchorSec + safeBlendSpanSec + streamSingleDur * safeRepeats + 60.0);

            List<string> outgoingEvents;
            lock (_stateLock)
            {
                bool needFullSessionInit = forceFullSessionReset || !_hasActivePack || !string.Equals(_activeMediaId, stableMediaId, StringComparison.Ordinal);
                if (needFullSessionInit)
                    ResetConstantHoldTrackingLocked();

                Dictionary<MfpAxis, string> decrypted = pack.DecryptAllAxesToMemory();
                int effectiveRepeats = safeRepeats;

                _hasActivePack = decrypted.Count > 0;
                _activeMediaId = stableMediaId;
                _activeLoopRepeats = effectiveRepeats;
                _activeDurationSec = safeTotalDur;
                _activeAxesJson.Clear();
                _activeAxesKeyframes.Clear();
                _activeNormalizedL0Cycle.Clear();
                _activeNormalizedL0CycleDurSec = streamSingleDur;

                var activeAnimatedAxes = new List<MfpAxis>(MfpAxisUtility.AxisCount);
                var changedConstantAxes = new List<MfpAxis>(MfpAxisUtility.AxisCount);

                for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                {
                    MfpAxis axis = MfpAxisUtility.AllAxes[i];
                    int startPos = (curPos0100 != null && i < curPos0100.Length)
                        ? Mathf.Clamp(curPos0100[i], 0, 100)
                        : (_axisConstantHoldValue[i] >= 0 ? _axisConstantHoldValue[i] : 50);

                    if (decrypted.TryGetValue(axis, out string rawJson) && !string.IsNullOrWhiteSpace(rawJson))
                    {
                        if (axis == MfpAxis.L0)
                            CacheNormalizedL0CycleLocked(rawJson, rawSingleDur, streamSingleDur);
                        if (TryDetectConstantFunscriptPos(rawJson, out int constPos))
                        {
                            bool alreadySameConst = !needFullSessionInit && _axisConstantHoldValue[i] == constPos && startPos == constPos;
                            string constJson = BuildSeamlessConstantMorphFunscriptInMemory(
                                safeTotalDur,
                                safeAnchorSec,
                                alreadySameConst ? 0.0 : safeBlendSpanSec,
                                startPos,
                                constPos,
                                out List<(long atMs, int pos)> kfs);
                            _activeAxesJson[axis] = constJson;
                            _activeAxesKeyframes[axis] = kfs;
                            _axisConstantHoldValue[i] = constPos;
                            if (!alreadySameConst)
                                changedConstantAxes.Add(axis);
                        }
                        else
                        {
                            string morphedJson = BuildSeamlessMorphFunscriptInMemory(
                                rawJson,
                                rawSingleDur,
                                effectiveRepeats,
                                safeAnchorSec,
                                safeBlendSpanSec,
                                startPos,
                                safeClipStartSec,
                                out List<(long atMs, int pos)> kfs,
                                virtualLoopDurationSec: streamSingleDur);
                            _activeAxesJson[axis] = morphedJson;
                            _activeAxesKeyframes[axis] = kfs;
                            _axisConstantHoldValue[i] = -1;
                            activeAnimatedAxes.Add(axis);
                        }
                    }
                    else if (lockUnusedAxesAtNeutral)
                    {
                        bool alreadySameNeutral = !needFullSessionInit && _axisConstantHoldValue[i] == 50 && startPos == 50;
                        string holdJson = BuildSeamlessConstantMorphFunscriptInMemory(
                            safeTotalDur,
                            safeAnchorSec,
                            alreadySameNeutral ? 0.0 : safeBlendSpanSec,
                            startPos,
                            targetPos: 50,
                            out List<(long atMs, int pos)> kfs);
                        _activeAxesJson[axis] = holdJson;
                        _activeAxesKeyframes[axis] = kfs;
                        _axisConstantHoldValue[i] = 50;
                        if (!alreadySameNeutral)
                            changedConstantAxes.Add(axis);
                    }
                    else
                    {
                        _axisConstantHoldValue[i] = -1;
                        changedConstantAxes.Add(axis);
                    }
                }

                bool speedChanged = needFullSessionInit || !_hasSentPlaybackState || Math.Abs(_lastSpeed - safeSpeed) > 0.005;
                bool playChanged = needFullSessionInit || !_hasSentPlaybackState || _lastPlaying != isPlaying;
                _lastTimeSec = safeAnchorSec;
                _lastBroadcastTimeSec = safeAnchorSec;
                _lastSpeed = safeSpeed;
                _lastPlaying = isPlaying;
                _lastTimeBroadcastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                _hasSentPlaybackState = true;

                if (needFullSessionInit)
                {
                    outgoingEvents = BuildFullStateEventBatchLocked(includeProjectReset: false);
                }
                else
                {
                    // Ultra-compact IN-PLACE update: ZERO project_change, ZERO media_change, ZERO backward seek!
                    // Send ACTIVE animated axes FIRST, then only constant axes whose target/state actually changed.
                    outgoingEvents = new List<string>(activeAnimatedAxes.Count + changedConstantAxes.Count + 3);
                    for (int ai = 0; ai < activeAnimatedAxes.Count; ai++)
                    {
                        MfpAxis axis = activeAnimatedAxes[ai];
                        string scriptName = MfpAxisUtility.GetOfsScriptName(_activeMediaId, axis);
                        outgoingEvents.Add(BuildFunscriptChangeEvent(scriptName, _activeAxesJson[axis]));
                    }
                    for (int ci = 0; ci < changedConstantAxes.Count; ci++)
                    {
                        MfpAxis axis = changedConstantAxes[ci];
                        string scriptName = MfpAxisUtility.GetOfsScriptName(_activeMediaId, axis);
                        if (_activeAxesJson.TryGetValue(axis, out string axisJson) && !string.IsNullOrWhiteSpace(axisJson))
                            outgoingEvents.Add(BuildFunscriptChangeEvent(scriptName, axisJson));
                        else
                            outgoingEvents.Add(BuildFunscriptRemoveEvent(scriptName));
                    }
                    if (speedChanged)
                        outgoingEvents.Add(BuildPlaybackSpeedEvent(safeSpeed));
                    if (playChanged)
                        outgoingEvents.Add(BuildPlayChangeEvent(isPlaying));
                    outgoingEvents.Add(BuildTimeChangeEvent(safeAnchorSec));
                }
            }

            BroadcastTextBatch(outgoingEvents);
        }

        /// <summary>
        /// Continuously morphs all 6 axes IN-PLACE from curPos0100 at anchorTimeSec smoothly to 50% neutral
        /// over blendScriptSpanSec and holds flat 50% without project_change or backward seek.
        /// </summary>
        public void TransitionToNeutralInPlace(
            double anchorTimeSec,
            double playbackSpeed,
            bool isPlaying,
            double blendScriptSpanSec,
            int[] curPos0100,
            bool forceFullSessionReset = false,
            string streamMediaId = "milltina_live",
            double virtualDurationSec = 86400.0)
        {
            string stableMediaId = MfpAxisUtility.SanitizeMediaStem(string.IsNullOrWhiteSpace(streamMediaId) ? "milltina_live" : streamMediaId);
            double safeAnchorSec = Math.Max(0.0, anchorTimeSec);
            double safeSpeed = Math.Max(0.01, playbackSpeed);
            double safeBlendSpanSec = Math.Max(0.0, blendScriptSpanSec);
            double safeTotalDur = Math.Max(virtualDurationSec, safeAnchorSec + safeBlendSpanSec + 120.0);

            List<string> outgoingEvents;
            lock (_stateLock)
            {
                bool needFullSessionInit = forceFullSessionReset || !_hasActivePack || !string.Equals(_activeMediaId, stableMediaId, StringComparison.Ordinal);
                if (needFullSessionInit)
                    ResetConstantHoldTrackingLocked();

                _hasActivePack = true;
                _activeMediaId = stableMediaId;
                _activeLoopRepeats = 1;
                _activeDurationSec = safeTotalDur;
                _activeAxesJson.Clear();
                _activeAxesKeyframes.Clear();
                _activeNormalizedL0Cycle.Clear();
                _activeNormalizedL0CycleDurSec = 0.0;

                var changedAxes = new List<MfpAxis>(MfpAxisUtility.AxisCount);
                for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                {
                    MfpAxis axis = MfpAxisUtility.AllAxes[i];
                    int startPos = (curPos0100 != null && i < curPos0100.Length)
                        ? Mathf.Clamp(curPos0100[i], 0, 100)
                        : (_axisConstantHoldValue[i] >= 0 ? _axisConstantHoldValue[i] : 50);
                    bool alreadyNeutral = !needFullSessionInit && _axisConstantHoldValue[i] == 50 && startPos == 50;
                    string holdJson = BuildSeamlessConstantMorphFunscriptInMemory(
                        safeTotalDur,
                        safeAnchorSec,
                        alreadyNeutral ? 0.0 : safeBlendSpanSec,
                        startPos,
                        targetPos: 50,
                        out List<(long atMs, int pos)> kfs);
                    _activeAxesJson[axis] = holdJson;
                    _activeAxesKeyframes[axis] = kfs;
                    _axisConstantHoldValue[i] = 50;
                    if (!alreadyNeutral)
                        changedAxes.Add(axis);
                }

                bool speedChanged = needFullSessionInit || !_hasSentPlaybackState || Math.Abs(_lastSpeed - safeSpeed) > 0.005;
                bool playChanged = needFullSessionInit || !_hasSentPlaybackState || _lastPlaying != isPlaying;
                _lastTimeSec = safeAnchorSec;
                _lastBroadcastTimeSec = safeAnchorSec;
                _lastSpeed = safeSpeed;
                _lastPlaying = isPlaying;
                _lastTimeBroadcastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                _hasSentPlaybackState = true;

                if (needFullSessionInit)
                {
                    outgoingEvents = BuildFullStateEventBatchLocked(includeProjectReset: false);
                }
                else
                {
                    outgoingEvents = new List<string>(changedAxes.Count + 3);
                    for (int ci = 0; ci < changedAxes.Count; ci++)
                    {
                        MfpAxis axis = changedAxes[ci];
                        string scriptName = MfpAxisUtility.GetOfsScriptName(_activeMediaId, axis);
                        outgoingEvents.Add(BuildFunscriptChangeEvent(scriptName, _activeAxesJson[axis]));
                    }
                    if (speedChanged)
                        outgoingEvents.Add(BuildPlaybackSpeedEvent(safeSpeed));
                    if (playChanged)
                        outgoingEvents.Add(BuildPlayChangeEvent(isPlaying));
                    outgoingEvents.Add(BuildTimeChangeEvent(safeAnchorSec));
                }
            }

            BroadcastTextBatch(outgoingEvents);
        }

        private void ResetConstantHoldTrackingLocked()
        {
            for (int i = 0; i < _axisConstantHoldValue.Length; i++)
                _axisConstantHoldValue[i] = -1;
        }

        private static bool TryDetectConstantFunscriptPos(string rawJson, out int constantPos)
        {
            constantPos = 50;
            var parsed = ParseFunscriptActions(rawJson);
            if (parsed.Count == 0)
                return false;
            int p0 = parsed[0].pos;
            for (int i = 1; i < parsed.Count; i++)
            {
                if (parsed[i].pos != p0)
                    return false;
            }
            constantPos = p0;
            return true;
        }

        /// <summary>
        /// Streams a smooth 6-axis ramp from rampStartPos0100 back to 50% neutral over rampDurationSec
        /// (used when switching to an unmapped motion so the stroker glides gently to neutral instead of snapping).
        /// </summary>
        public void SetNeutralRampPack(
            string mediaId,
            float rampDurationSec,
            int[] rampStartPos0100)
        {
            double safeRamp = Math.Max(0.25, rampDurationSec);
            List<string> outgoingEvents;
            lock (_stateLock)
            {
                _hasActivePack = true;
                _activeMediaId = MfpAxisUtility.SanitizeMediaStem(string.IsNullOrWhiteSpace(mediaId) ? "neutral_transition" : mediaId);
                _activeLoopRepeats = 1;
                _activeDurationSec = safeRamp + 2.0;
                _activeAxesJson.Clear();
                _activeAxesKeyframes.Clear();
                _activeNormalizedL0Cycle.Clear();
                _activeNormalizedL0CycleDurSec = 0.0;
                ResetConstantHoldTrackingLocked();

                for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                {
                    MfpAxis axis = MfpAxisUtility.AllAxes[i];
                    int startPos = (rampStartPos0100 != null && i < rampStartPos0100.Length)
                        ? Mathf.Clamp(rampStartPos0100[i], 0, 100)
                        : 50;
                    string json = BuildNeutralRampAndHoldFunscriptJson(_activeDurationSec, safeRamp, startPos, stepMs: 2000, out List<(long atMs, int pos)> kfs);
                    _activeAxesJson[axis] = json;
                    _activeAxesKeyframes[axis] = kfs;
                }

                _lastTimeSec = 0.0;
                _lastBroadcastTimeSec = 0.0;
                _lastSpeed = 1.0;
                _lastPlaying = true;
                _lastTimeBroadcastTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                _hasSentPlaybackState = true;
                outgoingEvents = BuildFullStateEventBatchLocked(includeProjectReset: true);
            }

            BroadcastTextBatch(outgoingEvents);
        }

        /// <summary>
        /// Evaluates the exact current 6-axis positions (0..100) on the active streamed Funscripts at timeSec
        /// so any motion switch (even interrupting mid-ramp!) begins seamlessly from the stroker's live position.
        /// </summary>
        public int[] EvaluateActiveAxesPos0100(double timeSec)
        {
            int[] result = { 50, 50, 50, 50, 50, 50 };
            long queryMs = Math.Max(0L, (long)Math.Round(Math.Max(0.0, timeSec) * 1000.0));
            lock (_stateLock)
            {
                if (!_hasActivePack)
                    return result;

                for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
                {
                    MfpAxis axis = MfpAxisUtility.AllAxes[i];
                    if (_activeAxesKeyframes.TryGetValue(axis, out List<(long atMs, int pos)> kfs) && kfs != null && kfs.Count > 0)
                        result[i] = EvaluateKeyframesAtMs(kfs, queryMs);
                }
            }
            return result;
        }

        /// <summary>
        /// Zero-GC linear-interpolation sampler over the already-decrypted, 1.0s/cycle-normalized
        /// single-loop L0 waveform cached in memory (reused directly by Intiface look-ahead transmission
        /// without re-decrypting EncryptedFunscriptPack).
        /// </summary>
        public bool TrySampleNormalizedCycleL0(double cycleTimeSec, out float pos01, out double cycleDurationSec)
        {
            pos01 = 0.5f;
            cycleDurationSec = 0.0;
            lock (_stateLock)
            {
                int count = _activeNormalizedL0Cycle.Count;
                if (!_hasActivePack || count == 0 || _activeNormalizedL0CycleDurSec <= 1e-6)
                    return false;

                cycleDurationSec = _activeNormalizedL0CycleDurSec;
                double t = cycleTimeSec % cycleDurationSec;
                if (t < 0.0) t += cycleDurationSec;

                if (count == 1)
                {
                    pos01 = _activeNormalizedL0Cycle[0].pos01;
                    return true;
                }
                int last = count - 1;
                if (t <= _activeNormalizedL0Cycle[0].timeSec)
                {
                    // Mid-cycle start clips (e.g. Kneel B 007/008 starting at 200ms) wrap smoothly across t=0 from last keyframe
                    double tPrev = _activeNormalizedL0Cycle[last].timeSec - cycleDurationSec;
                    double tNext = _activeNormalizedL0Cycle[0].timeSec;
                    if (tNext > tPrev + 1e-6 && _activeNormalizedL0Cycle[0].timeSec > 1e-4)
                    {
                        double uWrap0 = (t - tPrev) / (tNext - tPrev);
                        pos01 = (float)(_activeNormalizedL0Cycle[last].pos01 +
                                        (_activeNormalizedL0Cycle[0].pos01 - _activeNormalizedL0Cycle[last].pos01) * uWrap0);
                    }
                    else
                    {
                        pos01 = _activeNormalizedL0Cycle[0].pos01;
                    }
                    return true;
                }
                if (t >= _activeNormalizedL0Cycle[last].timeSec)
                {
                    double t0 = _activeNormalizedL0Cycle[last].timeSec;
                    double t1 = _activeNormalizedL0Cycle[0].timeSec + cycleDurationSec;
                    if (t1 > t0 + 1e-6)
                    {
                        double uWrap = (t - t0) / (t1 - t0);
                        pos01 = (float)(_activeNormalizedL0Cycle[last].pos01 +
                                        (_activeNormalizedL0Cycle[0].pos01 - _activeNormalizedL0Cycle[last].pos01) * uWrap);
                    }
                    else
                    {
                        pos01 = _activeNormalizedL0Cycle[last].pos01;
                    }
                    return true;
                }

                int lo = 0, hi = last;
                while (lo + 1 < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (_activeNormalizedL0Cycle[mid].timeSec <= t) lo = mid;
                    else hi = mid;
                }
                double a0 = _activeNormalizedL0Cycle[lo].timeSec;
                double a1 = _activeNormalizedL0Cycle[hi].timeSec;
                if (a1 <= a0 + 1e-9)
                {
                    pos01 = _activeNormalizedL0Cycle[hi].pos01;
                    return true;
                }
                double u = (t - a0) / (a1 - a0);
                pos01 = (float)(_activeNormalizedL0Cycle[lo].pos01 +
                                (_activeNormalizedL0Cycle[hi].pos01 - _activeNormalizedL0Cycle[lo].pos01) * u);
                return true;
            }
        }

        /// <summary>
        /// Zero-GC lookup of the next upcoming L0 keyframe/turnaround strictly ahead of cycleTimeSec
        /// (wrapping periodically modulo _activeNormalizedL0CycleDurSec).
        /// Enables keyframe-driven LinearCmd transmission for Intiface Central / The Handy (FW4+) so
        /// sparse extrema strokes execute as single smooth hardware-interpolated strokes instead of
        /// choppy 60ms micro-steps, while dense curves are automatically decimated to minDeltaCycleSec.
        /// </summary>
        public bool TryGetNextNormalizedL0Keyframe(
            double cycleTimeSec,
            double minDeltaCycleSec,
            int excludeKeyframeIndex,
            out double deltaCycleSec,
            out float targetPos01,
            out int keyframeIndex,
            out int uniqueKeyframeCount)
        {
            deltaCycleSec = 0.0;
            targetPos01 = 0.5f;
            keyframeIndex = -1;
            uniqueKeyframeCount = 0;

            lock (_stateLock)
            {
                int n = _activeNormalizedL0Cycle.Count;
                double T = _activeNormalizedL0CycleDurSec;
                if (!_hasActivePack || n == 0 || T <= 1e-6)
                    return false;

                bool dupEndWrap = n >= 2
                    && _activeNormalizedL0Cycle[0].timeSec <= 1e-4
                    && Math.Abs(_activeNormalizedL0Cycle[n - 1].timeSec - T) <= 1e-4
                    && Math.Abs(_activeNormalizedL0Cycle[n - 1].pos01 - _activeNormalizedL0Cycle[0].pos01) <= 0.005f;
                int uCount = dupEndWrap ? (n - 1) : n;
                uniqueKeyframeCount = uCount;

                if (uCount <= 1)
                {
                    deltaCycleSec = Math.Max(Math.Max(1e-3, minDeltaCycleSec), T);
                    targetPos01 = _activeNormalizedL0Cycle[0].pos01;
                    keyframeIndex = 0;
                    return true;
                }

                double t = cycleTimeSec % T;
                if (t < 0.0) t += T;
                double minDelta = Math.Max(1e-4, Math.Min(minDeltaCycleSec, T * 0.45));
                // Keep exclude tolerance tight (<= 45% of average segment) so fast multi-cycle clips (e.g. 4-cycle M4) never skip the next turnaround
                double avgSeg = T / Math.Max(2, uCount);
                double excludeTol = Math.Min(Math.Max(minDelta, 0.02), avgSeg * 0.45);

                int startIdx = 0;
                for (int i = 0; i < uCount; i++)
                {
                    if (_activeNormalizedL0Cycle[i].timeSec > t + 1e-5)
                    {
                        startIdx = i;
                        break;
                    }
                }

                int fallbackIdx = startIdx;
                double fallbackDt = T;
                for (int step = 0; step < uCount; step++)
                {
                    int idx = (startIdx + step) % uCount;
                    double dt = _activeNormalizedL0Cycle[idx].timeSec - t;
                    if (dt <= 1e-5) dt += T;

                    fallbackIdx = idx;
                    fallbackDt = dt;

                    // Skip the exact keyframe we just finished gliding to if cycleTimeSec is still a hair before it
                    if (idx == excludeKeyframeIndex && dt < excludeTol)
                        continue;

                    // NEVER skip a true turnaround extremum (peak/trough) due to minDelta — otherwise fast asymmetric
                    // down-strokes (e.g. Lap M4 / Kneel M4) can be skipped and chain TOP -> TOP!
                    int prevIdx = (idx + uCount - 1) % uCount;
                    int nextIdx = (idx + 1) % uCount;
                    float dIn = _activeNormalizedL0Cycle[idx].pos01 - _activeNormalizedL0Cycle[prevIdx].pos01;
                    float dOut = _activeNormalizedL0Cycle[nextIdx].pos01 - _activeNormalizedL0Cycle[idx].pos01;
                    bool isTurnaround = (dIn * dOut) < -1e-5f ||
                                        (Math.Abs(dIn) >= 0.02f && Math.Abs(dOut) < 1e-4f) ||
                                        (Math.Abs(dIn) < 1e-4f && Math.Abs(dOut) >= 0.02f);

                    if (dt >= minDelta || (isTurnaround && dt > 0.005))
                    {
                        deltaCycleSec = dt;
                        targetPos01 = _activeNormalizedL0Cycle[idx].pos01;
                        keyframeIndex = idx;
                        return true;
                    }
                }

                deltaCycleSec = Math.Max(1e-3, fallbackDt);
                targetPos01 = _activeNormalizedL0Cycle[fallbackIdx].pos01;
                keyframeIndex = fallbackIdx;
                return true;
            }
        }

        private void CacheNormalizedL0CycleLocked(string rawL0Json, double rawDurationSec, double normalizedDurationSec)
        {
            _activeNormalizedL0Cycle.Clear();
            double safeRaw = Math.Max(0.001, rawDurationSec);
            double safeNorm = Math.Max(0.001, normalizedDurationSec);
            _activeNormalizedL0CycleDurSec = safeNorm;

            List<(long atMs, int pos)> parsed = ParseFunscriptActions(rawL0Json);
            if (parsed == null || parsed.Count == 0)
                return;

            double scale = safeNorm / safeRaw;
            for (int i = 0; i < parsed.Count; i++)
            {
                double tSec = Math.Max(0.0, (parsed[i].atMs * 0.001) * scale);
                float p01 = Mathf.Clamp01(parsed[i].pos * 0.01f);
                _activeNormalizedL0Cycle.Add((tSec, p01));
            }

            ConditionNormalizedL0ForSingleAxisLocked();
        }

        /// <summary>
        /// Conditions the Intiface-direct-only L0 cache (MFP OFS WebSocket axes stay 100% untouched!):
        ///   1) Expands narrow upper-only strokes (0.05 <= span < 0.45, e.g. Lap M4's 65..100%) to full [0..1]
        ///      so single-axis strokers (The Handy FW4+, min speed ~32mm/s) never stall below minimum hardware speed.
        ///   2) Balances strongly asymmetric slow-rise/fast-fall extrema (upFrac > 0.52 -> 0.46 up / 0.54 down,
        ///      e.g. Lap M4 &amp; Kneel M4) to counteract Intiface Central 3.2.2's Handy FW4+ stop_on_target:true
        ///      early-arrival top-stall (buttplug #893) while preserving pure 1-command-per-turnaround smoothness.
        /// </summary>
        private void ConditionNormalizedL0ForSingleAxisLocked()
        {
            int n = _activeNormalizedL0Cycle.Count;
            double T = _activeNormalizedL0CycleDurSec;
            if (n < 2 || T <= 1e-6)
                return;

            bool dupEndWrap = _activeNormalizedL0Cycle[0].timeSec <= 1e-4
                && Math.Abs(_activeNormalizedL0Cycle[n - 1].timeSec - T) <= 1e-4
                && Math.Abs(_activeNormalizedL0Cycle[n - 1].pos01 - _activeNormalizedL0Cycle[0].pos01) <= 0.005f;
            int uCount = dupEndWrap ? (n - 1) : n;

            // Only condition sparse turnaround-extrema waves; dense curves (e.g. 30Hz sine) stay untouched
            if (uCount < 2 || uCount > 16)
                return;

            // 1) Expand narrow single-axis span (e.g. Lap M4 65..100% => 0..100%) while leaving >= 0.45 spans untouched
            float minP = float.MaxValue;
            float maxP = float.MinValue;
            for (int i = 0; i < uCount; i++)
            {
                float p = _activeNormalizedL0Cycle[i].pos01;
                if (p < minP) minP = p;
                if (p > maxP) maxP = p;
            }
            float rawSpan = maxP - minP;
            if (rawSpan >= 0.05f && rawSpan < 0.45f)
            {
                for (int i = 0; i < n; i++)
                {
                    var pt = _activeNormalizedL0Cycle[i];
                    float expanded = Mathf.Clamp01((pt.pos01 - minP) / rawSpan);
                    _activeNormalizedL0Cycle[i] = (pt.timeSec, expanded);
                }
            }

            // 2) Re-center strongly asymmetric slow-rise peaks ONLY (upFrac > 0.545 -> 0.46, e.g. all 4 cycles of Lap M4 & Kneel M4)
            //    so near-symmetric motions like Kneel B (51.5..54.0%) & Supine M2 (49.1..54.3%) stay 100% phase-identical to MFP!
            for (int idx = 1; idx < uCount; idx++)
            {
                int prevIdx = (idx + uCount - 1) % uCount;
                int nextIdx = (idx + 1) % uCount;
                float pCur = _activeNormalizedL0Cycle[idx].pos01;
                float pPrev = _activeNormalizedL0Cycle[prevIdx].pos01;
                float pNext = _activeNormalizedL0Cycle[nextIdx].pos01;
                if (pCur <= pPrev + 0.05f || pCur <= pNext + 0.05f)
                    continue;

                double tPeak = _activeNormalizedL0Cycle[idx].timeSec;
                double tPrev = _activeNormalizedL0Cycle[prevIdx].timeSec;
                if (tPrev >= tPeak) tPrev -= T;
                double tNext = _activeNormalizedL0Cycle[nextIdx].timeSec;
                if (tNext <= tPeak) tNext += T;

                double segSpan = tNext - tPrev;
                if (segSpan <= 1e-4)
                    continue;

                double upFrac = (tPeak - tPrev) / segSpan;
                if (upFrac > 0.545)
                {
                    double balancedT = tPrev + segSpan * 0.46;
                    if (balancedT > 0.001 && balancedT < T - 0.001)
                        _activeNormalizedL0Cycle[idx] = (balancedT, pCur);
                }
            }
        }

        /// <summary>
        /// Updates playback state (time, speed, play/pause) and streams changes to MFP.
        /// play_change and playbackspeed_change emit immediately on delta; time_change is throttled
        /// to timeSyncIntervalSec (0.1..0.25s). Call ForceSync() on seek or animation loop rewind.
        /// </summary>
        public void UpdatePlaybackState(double timeSec, double speed, bool isPlaying)
        {
            double clampedTime = Math.Max(0.0, timeSec);
            double clampedSpeed = Math.Max(0.01, speed);
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();

            List<string> toSend = null;

            lock (_stateLock)
            {
                if (!_hasActivePack)
                    return;

                bool playingChanged = !_hasSentPlaybackState || (_lastPlaying != isPlaying);
                bool speedChanged = !_hasSentPlaybackState || Math.Abs(_lastSpeed - clampedSpeed) > 0.005;
                double elapsedSinceTimeSync = _lastTimeBroadcastTicks > 0
                    ? (nowTicks - _lastTimeBroadcastTicks) / (double)System.Diagnostics.Stopwatch.Frequency
                    : double.MaxValue;
                // Drift-gated steady sync: let MultiFunPlayer's jitter-free internal clock run smoothly between
                // corrections (eliminates micro-stutter on fast strokes like Lap M2!), only emitting time_change
                // when drift >= 35ms, speed/play changes, or on a relaxed 1.5s heartbeat.
                double predictedMfpTime = _lastBroadcastTimeSec + (isPlaying ? elapsedSinceTimeSync * _lastSpeed : 0.0);
                double driftSec = Math.Abs(clampedTime - predictedMfpTime);
                bool timeDue = !_hasSentPlaybackState ||
                               (isPlaying && elapsedSinceTimeSync >= Math.Max(0.25, timeSyncIntervalSec) && driftSec >= 0.035) ||
                               (isPlaying && elapsedSinceTimeSync >= 1.5);

                _lastTimeSec = clampedTime;
                _lastSpeed = clampedSpeed;
                _lastPlaying = isPlaying;

                if (!playingChanged && !speedChanged && !timeDue)
                    return;

                toSend = new List<string>(3);
                if (speedChanged)
                    toSend.Add(BuildPlaybackSpeedEvent(clampedSpeed));
                if (playingChanged)
                    toSend.Add(BuildPlayChangeEvent(isPlaying));
                if (timeDue || playingChanged || speedChanged)
                {
                    toSend.Add(BuildTimeChangeEvent(clampedTime));
                    _lastBroadcastTimeSec = clampedTime;
                    _lastTimeBroadcastTicks = nowTicks;
                }
                _hasSentPlaybackState = true;
            }

            if (toSend != null)
                BroadcastTextBatch(toSend);
        }

        /// <summary>
        /// Immediately pushes a time update (plus any play/speed delta) without waiting for
        /// timeSyncIntervalSec. Useful for live delay slider adjustments without resending unchanged speed/play.
        /// </summary>
        public void PushTimeUpdateImmediate(double timeSec, double speed, bool isPlaying)
        {
            double clampedTime = Math.Max(0.0, timeSec);
            double clampedSpeed = Math.Max(0.01, speed);
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();

            List<string> toSend;
            lock (_stateLock)
            {
                if (!_hasActivePack)
                    return;

                bool playingChanged = !_hasSentPlaybackState || (_lastPlaying != isPlaying);
                bool speedChanged = !_hasSentPlaybackState || Math.Abs(_lastSpeed - clampedSpeed) > 0.005;

                _lastTimeSec = clampedTime;
                _lastBroadcastTimeSec = clampedTime;
                _lastSpeed = clampedSpeed;
                _lastPlaying = isPlaying;
                _lastTimeBroadcastTicks = nowTicks;
                _hasSentPlaybackState = true;

                toSend = new List<string>(3);
                if (speedChanged)
                    toSend.Add(BuildPlaybackSpeedEvent(clampedSpeed));
                if (playingChanged)
                    toSend.Add(BuildPlayChangeEvent(isPlaying));
                toSend.Add(BuildTimeChangeEvent(clampedTime));
            }

            BroadcastTextBatch(toSend);
        }

        /// <summary>
        /// Immediately pushes current time, speed, and play state (bypassing periodic throttling).
        /// Call on seek, clip change, or animation loop wrap-around.
        /// </summary>
        public void ForceSync(double timeSec, double speed, bool isPlaying)
        {
            double clampedTime = Math.Max(0.0, timeSec);
            double clampedSpeed = Math.Max(0.01, speed);
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();

            List<string> toSend;
            lock (_stateLock)
            {
                _lastTimeSec = clampedTime;
                _lastSpeed = clampedSpeed;
                _lastPlaying = isPlaying;

                if (!_hasActivePack)
                    return;

                _lastBroadcastTimeSec = clampedTime;
                _lastTimeBroadcastTicks = nowTicks;
                _hasSentPlaybackState = true;
                toSend = new List<string>(3)
                {
                    BuildPlaybackSpeedEvent(clampedSpeed),
                    BuildPlayChangeEvent(isPlaying),
                    BuildTimeChangeEvent(clampedTime)
                };
            }

            BroadcastTextBatch(toSend);
        }

        /// <summary>
        /// Immediately re-syncs using the last recorded playback state.
        /// </summary>
        public void ForceSync()
        {
            double t, s;
            bool p;
            lock (_stateLock)
            {
                t = _lastTimeSec;
                s = _lastSpeed;
                p = _lastPlaying;
            }
            ForceSync(t, s, p);
        }

        private List<string> BuildFullStateEventBatchLocked(bool includeProjectReset)
        {
            var events = new List<string>(12);
            if (includeProjectReset)
                events.Add(BuildEventJson("project_change", "{}"));

            if (!_hasActivePack)
                return events;

            events.Add(BuildMediaChangeEvent(_activeMediaId));
            events.Add(BuildDurationChangeEvent(_activeDurationSec));

            // Push all present axes as raw JSON objects inside funscript_change.
            // For unused axes: either send a compact 50% neutral-lock script (prevents MFP MotionProviders/LinkAxis
            // from moving unspecified axes) or funscript_remove if lockUnusedAxesAtNeutral is disabled.
            string lazyNeutralHoldJson = null;

            for (int i = 0; i < MfpAxisUtility.AllAxes.Length; i++)
            {
                MfpAxis axis = MfpAxisUtility.AllAxes[i];
                string scriptName = MfpAxisUtility.GetOfsScriptName(_activeMediaId, axis);
                if (_activeAxesJson.TryGetValue(axis, out string axisJson) && !string.IsNullOrWhiteSpace(axisJson))
                {
                    events.Add(BuildFunscriptChangeEvent(scriptName, axisJson));
                }
                else if (lockUnusedAxesAtNeutral)
                {
                    if (lazyNeutralHoldJson == null)
                        lazyNeutralHoldJson = BuildSeamlessConstantMorphFunscriptInMemory(_activeDurationSec, 0.0, 0.0, 50, 50, out _);
                    events.Add(BuildFunscriptChangeEvent(scriptName, lazyNeutralHoldJson));
                }
                else
                {
                    events.Add(BuildFunscriptRemoveEvent(scriptName));
                }
            }

            events.Add(BuildPlaybackSpeedEvent(Math.Max(0.01, _lastSpeed)));
            events.Add(BuildPlayChangeEvent(_lastPlaying));
            events.Add(BuildTimeChangeEvent(Math.Max(0.0, _lastTimeSec)));
            return events;
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                TcpClient tcp = null;
                try
                {
                    TcpListener listener = _listener;
                    if (listener == null)
                        break;

                    tcp = listener.AcceptTcpClient();
                }
                catch (SocketException)
                {
                    if (!_running) break;
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_running && verboseLogging)
                        Debug.LogWarning($"[MfpOfsWebSocketServer] Accept error: {ex.Message}");
                    continue;
                }

                if (!_running)
                {
                    try { tcp.Close(); } catch { }
                    break;
                }

                HandleNewTcpConnection(tcp);
            }
        }

        private void HandleNewTcpConnection(TcpClient tcp)
        {
            try
            {
                tcp.NoDelay = true;
                tcp.ReceiveTimeout = 2000;
                tcp.SendTimeout = ClientSendTimeoutMs;
                NetworkStream stream = tcp.GetStream();

                if (!PerformServerHandshake(stream, out string rejectReason))
                {
                    Debug.LogWarning($"[MfpOfsWebSocketServer] Rejected connection: {rejectReason}");
                    try { tcp.Close(); } catch { }
                    return;
                }

                // Switch to bounded poll read timeout so StopServer() exits immediately without blocking.
                tcp.ReceiveTimeout = ClientReadPollTimeoutMs;

                int id = Interlocked.Increment(ref _nextClientId);
                var session = new ClientSession(id, tcp, stream);

                lock (_clientsLock)
                {
                    if (!_running)
                    {
                        CloseClientSession(session, sendCloseFrame: false);
                        return;
                    }
                    _clients.Add(session);
                }

                // Push full active media + multi-axis scripts + playback state immediately upon connect.
                List<string> initialEvents;
                lock (_stateLock)
                {
                    initialEvents = BuildFullStateEventBatchLocked(includeProjectReset: false);
                }
                SendTextBatchToSession(session, initialEvents);

                session.ReadThread = new Thread(() => ClientReadLoop(session))
                {
                    Name = $"MfpOfsWebSocketServer_Client_{id}",
                    IsBackground = true
                };
                session.ReadThread.Start();
            }
            catch (Exception ex)
            {
                if (verboseLogging && _running)
                    Debug.LogWarning($"[MfpOfsWebSocketServer] Client handshake exception: {ex.Message}");
                try { tcp.Close(); } catch { }
            }
        }

        private bool PerformServerHandshake(NetworkStream stream, out string rejectReason)
        {
            rejectReason = null;
            byte[] headerBuf = new byte[MaxHandshakeHeaderBytes];
            int totalRead = 0;
            int headerEndIndex = -1;

            while (totalRead < MaxHandshakeHeaderBytes)
            {
                int n;
                try
                {
                    n = stream.Read(headerBuf, totalRead, MaxHandshakeHeaderBytes - totalRead);
                }
                catch
                {
                    rejectReason = "Timed out or disconnected while reading HTTP Upgrade header.";
                    return false;
                }

                if (n <= 0)
                {
                    rejectReason = "EOF before HTTP Upgrade header completed.";
                    return false;
                }

                int searchStart = Math.Max(0, totalRead - 3);
                totalRead += n;
                for (int i = searchStart; i <= totalRead - 4; i++)
                {
                    if (headerBuf[i] == '\r' && headerBuf[i + 1] == '\n' &&
                        headerBuf[i + 2] == '\r' && headerBuf[i + 3] == '\n')
                    {
                        headerEndIndex = i + 4;
                        break;
                    }
                }
                if (headerEndIndex > 0)
                    break;
            }

            if (headerEndIndex <= 0)
            {
                WriteSimpleHttpResponse(stream, "400 Bad Request");
                rejectReason = "Malformed HTTP Upgrade header.";
                return false;
            }

            string headerText = Encoding.ASCII.GetString(headerBuf, 0, headerEndIndex);
            string[] lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0)
            {
                WriteSimpleHttpResponse(stream, "400 Bad Request");
                rejectReason = "Empty HTTP request line.";
                return false;
            }

            // Parse request line: GET /ofs HTTP/1.1
            string[] reqParts = lines[0].Split(' ');
            if (reqParts.Length < 2 || !string.Equals(reqParts[0], "GET", StringComparison.OrdinalIgnoreCase))
            {
                WriteSimpleHttpResponse(stream, "405 Method Not Allowed");
                rejectReason = $"Unsupported HTTP method '{lines[0]}'.";
                return false;
            }

            string reqPath = NormalizeEndpointPath(reqParts[1]);
            string expectedPath = NormalizeEndpointPath(endpointPath);
            if (!IsAcceptedEndpointPath(reqPath, expectedPath, acceptRootPathAlias))
            {
                WriteSimpleHttpResponse(stream, "404 Not Found");
                rejectReason = $"Path mismatch: requested '{reqPath}' (raw '{reqParts[1]}'), expected '{expectedPath}'{(acceptRootPathAlias ? " or '/'" : string.Empty)}.";
                return false;
            }

            string secWebSocketKey = null;
            string secWebSocketProtocol = null;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) continue;

                string hName = lines[i].Substring(0, colon).Trim();
                string hVal = lines[i].Substring(colon + 1).Trim();
                if (string.Equals(hName, "Sec-WebSocket-Key", StringComparison.OrdinalIgnoreCase))
                    secWebSocketKey = hVal;
                else if (string.Equals(hName, "Sec-WebSocket-Protocol", StringComparison.OrdinalIgnoreCase))
                    secWebSocketProtocol = hVal;
            }

            if (string.IsNullOrWhiteSpace(secWebSocketKey))
            {
                WriteSimpleHttpResponse(stream, "400 Bad Request");
                rejectReason = "Missing Sec-WebSocket-Key header.";
                return false;
            }

            string acceptKey = ComputeWebSocketAcceptKey(secWebSocketKey);
            var resp = new StringBuilder(256);
            resp.Append("HTTP/1.1 101 Switching Protocols\r\n");
            resp.Append("Upgrade: websocket\r\n");
            resp.Append("Connection: Upgrade\r\n");
            resp.Append("Sec-WebSocket-Accept: ").Append(acceptKey).Append("\r\n");

            // RFC 6455: Only include Sec-WebSocket-Protocol if the client requested one.
            if (!string.IsNullOrWhiteSpace(secWebSocketProtocol))
            {
                string negotiated = SelectSubProtocol(secWebSocketProtocol, preferredSubProtocol);
                if (!string.IsNullOrEmpty(negotiated))
                    resp.Append("Sec-WebSocket-Protocol: ").Append(negotiated).Append("\r\n");
            }
            resp.Append("\r\n");

            byte[] respBytes = Encoding.ASCII.GetBytes(resp.ToString());
            stream.Write(respBytes, 0, respBytes.Length);
            stream.Flush();
            return true;
        }

        private void ClientReadLoop(ClientSession session)
        {
            byte[] header2 = new byte[2];
            byte[] extLenBuf = new byte[8];
            byte[] maskKey = new byte[4];
            MemoryStream fragmentedMsg = null;

            try
            {
                while (_running && !session.Closed)
                {
                    if (!ReadExact(session.Stream, header2, 2))
                        break;

                    bool fin = (header2[0] & 0x80) != 0;
                    byte opcode = (byte)(header2[0] & 0x0F);
                    bool masked = (header2[1] & 0x80) != 0;
                    ulong payloadLen = (ulong)(header2[1] & 0x7F);

                    if (payloadLen == 126)
                    {
                        if (!ReadExact(session.Stream, extLenBuf, 2))
                            break;
                        payloadLen = ((ulong)extLenBuf[0] << 8) | extLenBuf[1];
                    }
                    else if (payloadLen == 127)
                    {
                        if (!ReadExact(session.Stream, extLenBuf, 8))
                            break;
                        payloadLen =
                            ((ulong)extLenBuf[0] << 56) |
                            ((ulong)extLenBuf[1] << 48) |
                            ((ulong)extLenBuf[2] << 40) |
                            ((ulong)extLenBuf[3] << 32) |
                            ((ulong)extLenBuf[4] << 24) |
                            ((ulong)extLenBuf[5] << 16) |
                            ((ulong)extLenBuf[6] << 8) |
                            extLenBuf[7];
                    }

                    if (payloadLen > MaxIncomingFrameBytes)
                    {
                        SendFrameToSession(session, OpcodeClose, BuildClosePayload(1009));
                        break;
                    }

                    if (masked)
                    {
                        if (!ReadExact(session.Stream, maskKey, 4))
                            break;
                    }

                    int lenInt = (int)payloadLen;
                    byte[] payload = lenInt > 0 ? new byte[lenInt] : Array.Empty<byte>();
                    if (lenInt > 0)
                    {
                        if (!ReadExact(session.Stream, payload, lenInt))
                            break;

                        if (masked)
                        {
                            for (int i = 0; i < lenInt; i++)
                                payload[i] ^= maskKey[i & 3];
                        }
                    }

                    switch (opcode)
                    {
                        case OpcodeClose:
                            SendFrameToSession(session, OpcodeClose, BuildClosePayload(1000));
                            return;

                        case OpcodePing:
                            // RFC 6455 §5.5.3: Respond immediately with Pong carrying identical payload.
                            SendFrameToSession(session, OpcodePong, payload);
                            break;

                        case OpcodePong:
                            break;

                        case OpcodeText:
                            if (fin)
                            {
                                DispatchIncomingText(Encoding.UTF8.GetString(payload));
                            }
                            else
                            {
                                fragmentedMsg?.Dispose();
                                fragmentedMsg = new MemoryStream(lenInt);
                                fragmentedMsg.Write(payload, 0, lenInt);
                            }
                            break;

                        case OpcodeContinuation:
                            if (fragmentedMsg != null)
                            {
                                if (fragmentedMsg.Length + lenInt > MaxIncomingFrameBytes)
                                {
                                    SendFrameToSession(session, OpcodeClose, BuildClosePayload(1009));
                                    return;
                                }
                                fragmentedMsg.Write(payload, 0, lenInt);
                                if (fin)
                                {
                                    string text = Encoding.UTF8.GetString(fragmentedMsg.GetBuffer(), 0, (int)fragmentedMsg.Length);
                                    fragmentedMsg.Dispose();
                                    fragmentedMsg = null;
                                    DispatchIncomingText(text);
                                }
                            }
                            break;

                        case OpcodeBinary:
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_running && !session.Closed && verboseLogging)
                    Debug.LogWarning($"[MfpOfsWebSocketServer] Client #{session.Id} read loop ended: {ex.Message}");
            }
            finally
            {
                fragmentedMsg?.Dispose();
                RemoveAndCloseSession(session);
            }
        }

        private void DispatchIncomingText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return;

            if (verboseLogging)
                Debug.Log($"[MfpOfsWebSocketServer] Received command from MFP: {text}");

            try
            {
                OnClientCommandReceived?.Invoke(text);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[MfpOfsWebSocketServer] OnClientCommandReceived listener threw: {ex.Message}");
            }
        }

        private bool ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                if (!_running)
                    return false;

                try
                {
                    int n = stream.Read(buffer, offset, count - offset);
                    if (n <= 0)
                        return false;
                    offset += n;
                }
                catch (IOException ioEx) when (ioEx.InnerException is SocketException sockEx && sockEx.SocketErrorCode == SocketError.TimedOut)
                {
                    // Normal poll timeout so we re-check _running promptly on shutdown.
                    continue;
                }
                catch (SocketException sockEx) when (sockEx.SocketErrorCode == SocketError.TimedOut)
                {
                    continue;
                }
                catch
                {
                    return false;
                }
            }
            return true;
        }

        private void BroadcastTextBatch(List<string> messages)
        {
            if (!_running || messages == null || messages.Count == 0)
                return;

            ClientSession[] snapshot;
            lock (_clientsLock)
            {
                if (_clients.Count == 0)
                    return;
                snapshot = _clients.ToArray();
            }

            // Encode each RFC 6455 frame once and send to all connected clients.
            var frames = new byte[messages.Count][];
            for (int i = 0; i < messages.Count; i++)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(messages[i]);
                frames[i] = BuildServerFrame(OpcodeText, utf8);
            }

            for (int ci = 0; ci < snapshot.Length; ci++)
            {
                ClientSession session = snapshot[ci];
                if (session == null || session.Closed)
                    continue;

                bool ok = true;
                lock (session.SendLock)
                {
                    if (session.Closed) continue;
                    try
                    {
                        for (int fi = 0; fi < frames.Length; fi++)
                            session.Stream.Write(frames[fi], 0, frames[fi].Length);
                        session.Stream.Flush();
                    }
                    catch
                    {
                        ok = false;
                    }
                }

                if (!ok)
                    RemoveAndCloseSession(session);
            }
        }

        private void SendTextBatchToSession(ClientSession session, List<string> messages)
        {
            if (session == null || session.Closed || messages == null || messages.Count == 0)
                return;

            bool ok = true;
            lock (session.SendLock)
            {
                if (session.Closed) return;
                try
                {
                    for (int i = 0; i < messages.Count; i++)
                    {
                        byte[] utf8 = Encoding.UTF8.GetBytes(messages[i]);
                        byte[] frame = BuildServerFrame(OpcodeText, utf8);
                        session.Stream.Write(frame, 0, frame.Length);
                    }
                    session.Stream.Flush();
                }
                catch
                {
                    ok = false;
                }
            }

            if (!ok)
                RemoveAndCloseSession(session);
        }

        private void SendFrameToSession(ClientSession session, byte opcode, byte[] payload)
        {
            if (session == null || session.Closed)
                return;

            byte[] frame = BuildServerFrame(opcode, payload ?? Array.Empty<byte>());
            bool ok = true;
            lock (session.SendLock)
            {
                if (session.Closed) return;
                try
                {
                    session.Stream.Write(frame, 0, frame.Length);
                    session.Stream.Flush();
                }
                catch
                {
                    ok = false;
                }
            }

            if (!ok)
                RemoveAndCloseSession(session);
        }

        private void RemoveAndCloseSession(ClientSession session)
        {
            if (session == null)
                return;

            lock (_clientsLock)
            {
                _clients.Remove(session);
            }
            CloseClientSession(session, sendCloseFrame: false);
        }

        private static void CloseClientSession(ClientSession session, bool sendCloseFrame)
        {
            if (session == null)
                return;

            bool shouldClose = false;
            lock (session.SendLock)
            {
                if (!session.Closed)
                {
                    shouldClose = true;
                    if (sendCloseFrame)
                    {
                        try
                        {
                            byte[] closeFrame = BuildServerFrame(OpcodeClose, BuildClosePayload(1000));
                            session.Stream.Write(closeFrame, 0, closeFrame.Length);
                            session.Stream.Flush();
                        }
                        catch { }
                    }
                    session.Closed = true;
                }
            }

            if (shouldClose)
            {
                try { session.Stream.Close(); } catch { }
                try { session.Tcp.Close(); } catch { }
            }
        }

        /// <summary>
        /// Builds an unmasked RFC 6455 server-to-client frame with complete 7-bit (&lt;=125),
        /// 16-bit (126: 126..65535), and 64-bit (127: &gt;=65536) payload length encoding.
        /// </summary>
        public static byte[] BuildServerFrame(byte opcode, byte[] payload)
        {
            int len = payload != null ? payload.Length : 0;
            int headerLen;
            if (len <= 125)
                headerLen = 2;
            else if (len <= 65535)
                headerLen = 4;
            else
                headerLen = 10;

            byte[] frame = new byte[headerLen + len];
            frame[0] = (byte)(0x80 | (opcode & 0x0F));

            if (len <= 125)
            {
                frame[1] = (byte)len;
            }
            else if (len <= 65535)
            {
                frame[1] = 126;
                frame[2] = (byte)((len >> 8) & 0xFF);
                frame[3] = (byte)(len & 0xFF);
            }
            else
            {
                ulong ulen = (ulong)len;
                frame[1] = 127;
                frame[2] = (byte)((ulen >> 56) & 0xFF);
                frame[3] = (byte)((ulen >> 48) & 0xFF);
                frame[4] = (byte)((ulen >> 40) & 0xFF);
                frame[5] = (byte)((ulen >> 32) & 0xFF);
                frame[6] = (byte)((ulen >> 24) & 0xFF);
                frame[7] = (byte)((ulen >> 16) & 0xFF);
                frame[8] = (byte)((ulen >> 8) & 0xFF);
                frame[9] = (byte)(ulen & 0xFF);
            }

            if (len > 0)
                Buffer.BlockCopy(payload, 0, frame, headerLen, len);

            return frame;
        }

        public static string ComputeWebSocketAcceptKey(string secWebSocketKey)
        {
            byte[] combined = Encoding.ASCII.GetBytes(secWebSocketKey.Trim() + WebSocketMagicGuid);
            using (var sha1 = SHA1.Create())
            {
                return Convert.ToBase64String(sha1.ComputeHash(combined));
            }
        }

        private static byte[] BuildClosePayload(ushort statusCode)
        {
            return new[]
            {
                (byte)((statusCode >> 8) & 0xFF),
                (byte)(statusCode & 0xFF)
            };
        }

        private static void WriteSimpleHttpResponse(NetworkStream stream, string statusLine)
        {
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {statusLine}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch { }
        }

        private static string SelectSubProtocol(string clientHeader, string preferred)
        {
            string[] requested = clientHeader.Split(',');
            string firstValid = null;
            for (int i = 0; i < requested.Length; i++)
            {
                string tok = requested[i].Trim();
                if (string.IsNullOrEmpty(tok)) continue;
                if (firstValid == null) firstValid = tok;
                if (!string.IsNullOrWhiteSpace(preferred) &&
                    string.Equals(tok, preferred.Trim(), StringComparison.OrdinalIgnoreCase))
                    return tok;
            }
            return firstValid;
        }

        private static bool IsAcceptedEndpointPath(string reqPath, string expectedPath, bool allowRootAlias)
        {
            if (string.Equals(reqPath, expectedPath, StringComparison.OrdinalIgnoreCase))
                return true;
            if (allowRootAlias && string.Equals(reqPath, "/", StringComparison.Ordinal))
                return true;
            if (!string.IsNullOrEmpty(expectedPath) && expectedPath != "/" &&
                reqPath.StartsWith(expectedPath + "/", StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        private static void WarnIfPortAlreadyHasActiveListener(int targetPort)
        {
            try
            {
                IPEndPoint[] listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                for (int i = 0; i < listeners.Length; i++)
                {
                    if (listeners[i].Port == targetPort)
                    {
                        Debug.LogWarning(
                            $"[MfpOfsWebSocketServer] TCP port {targetPort} already has an active listener ({listeners[i]}). " +
                            "If MultiFunPlayer receives HTTP 404, another application is occupying port " + targetPort + ".");
                        break;
                    }
                }
            }
            catch
            {
                // Best-effort diagnostic only; never block server startup.
            }
        }

        private static string NormalizeEndpointPath(string rawPath)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                return "/ofs";

            string p = rawPath.Trim();
            if (p.IndexOf("://", StringComparison.Ordinal) > 0 && Uri.TryCreate(p, UriKind.Absolute, out Uri parsedUri))
                p = parsedUri.AbsolutePath;

            int hashIdx = p.IndexOf('#');
            if (hashIdx >= 0)
                p = p.Substring(0, hashIdx);

            int qIdx = p.IndexOf('?');
            if (qIdx >= 0)
                p = p.Substring(0, qIdx);

            if (string.IsNullOrEmpty(p))
                return "/";

            if (!p.StartsWith("/"))
                p = "/" + p;
            if (p.Length > 1 && p.EndsWith("/"))
                p = p.TrimEnd('/');
            return p;
        }

        // --- OFS JSON Event Builders (Exact MultiFunPlayer OfsMediaSource.cs Schema) ---

        private static string BuildEventJson(string eventName, string rawDataJson)
        {
            return "{\"type\":\"event\",\"name\":\"" + eventName + "\",\"data\":" + rawDataJson + "}";
        }

        private static string BuildMediaChangeEvent(string virtualPath)
        {
            return BuildEventJson("media_change", "{\"path\":\"" + EscapeJson(virtualPath) + "\"}");
        }

        private static string BuildDurationChangeEvent(double durationSec)
        {
            return BuildEventJson("duration_change", "{\"duration\":" + durationSec.ToString("F4", CultureInfo.InvariantCulture) + "}");
        }

        private static string BuildTimeChangeEvent(double timeSec)
        {
            return BuildEventJson("time_change", "{\"time\":" + timeSec.ToString("F4", CultureInfo.InvariantCulture) + "}");
        }

        private static string BuildPlayChangeEvent(bool playing)
        {
            return BuildEventJson("play_change", playing ? "{\"playing\":true}" : "{\"playing\":false}");
        }

        private static string BuildPlaybackSpeedEvent(double speed)
        {
            return BuildEventJson("playbackspeed_change", "{\"speed\":" + speed.ToString("F4", CultureInfo.InvariantCulture) + "}");
        }

        private static string BuildFunscriptChangeEvent(string scriptName, string rawFunscriptJsonObject)
        {
            // OfsMediaSource.cs requires data.funscript to be a nested JSON object (TryGetObject("funscript")), NOT a string.
            return "{\"type\":\"event\",\"name\":\"funscript_change\",\"data\":{\"name\":\""
                + EscapeJson(scriptName)
                + "\",\"funscript\":"
                + rawFunscriptJsonObject
                + "}}";
        }

        private static string BuildFunscriptRemoveEvent(string scriptName)
        {
            return "{\"type\":\"event\",\"name\":\"funscript_remove\",\"data\":{\"name\":\""
                + EscapeJson(scriptName)
                + "\"}}";
        }

        /// <summary>
        /// Tiles a single-loop Funscript JSON's "actions" array seamlessly across repeatCount loops
        /// strictly in memory (zero disk I/O), skipping duplicate boundary points at cycle seams so
        /// timestamps stay strictly monotonic for MultiFunPlayer.
        /// </summary>
        public static string TileFunscriptJsonInMemory(string singleLoopJson, double loopDurationSec, int repeatCount)
        {
            return TileFunscriptWithRampInMemory(singleLoopJson, loopDurationSec, repeatCount, rampDurationSec: 0.0, rampStartPos: 50, out _);
        }

        /// <summary>
        /// Prepends an optional smooth ramp (0ms = rampStartPos -> rampMs = incoming pose at startOffsetSec)
        /// and tiles the single-loop Funscript starting from startOffsetSec across repeatCount seamless loops
        /// strictly in memory.
        /// </summary>
        public static string TileFunscriptWithRampInMemory(
            string singleLoopJson,
            double loopDurationSec,
            int repeatCount,
            double rampDurationSec,
            int rampStartPos,
            out List<(long atMs, int pos)> emittedKeyframes,
            double startOffsetSec = 0.0)
        {
            var kfsList = new List<(long atMs, int pos)>(64);
            emittedKeyframes = kfsList;
            if (string.IsNullOrWhiteSpace(singleLoopJson))
                return singleLoopJson;

            var parsed = ParseFunscriptActions(singleLoopJson);
            if (parsed.Count == 0)
                return singleLoopJson;

            int safeRepeats = Math.Max(1, repeatCount);
            long periodMs = Math.Max(1L, (long)Math.Round(Math.Max(0.001, loopDurationSec) * 1000.0));
            long rampMs = rampDurationSec > 0.001 ? Math.Max(10L, (long)Math.Round(rampDurationSec * 1000.0)) : 0L;
            long startOffMs = Math.Max(0L, (long)Math.Round(Math.Max(0.0, startOffsetSec) * 1000.0)) % periodMs;

            bool skipZeroOnSubsequent = parsed.Count > 1 && parsed[0].atMs == 0 && parsed[parsed.Count - 1].atMs >= periodMs - 2;
            int approxCount = (rampMs > 0 ? 2 : 1) + parsed.Count + (safeRepeats - 1) * (skipZeroOnSubsequent ? parsed.Count - 1 : parsed.Count);
            kfsList.Capacity = approxCount;

            var sb = new StringBuilder(approxCount * 24 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");

            bool first = true;
            long lastEmittedAt = -1;

            void Emit(long atMs, int pos)
            {
                if (atMs <= lastEmittedAt)
                    return;
                int clampedPos = Math.Max(0, Math.Min(100, pos));
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(clampedPos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
                lastEmittedAt = atMs;
                kfsList.Add((atMs, clampedPos));
            }

            if (rampMs > 0)
            {
                Emit(0L, rampStartPos);
                int targetStartPos = EvaluateKeyframesAtMs(parsed, startOffMs);
                Emit(rampMs, targetStartPos);
            }
            else if (startOffMs > 0)
            {
                int targetStartPos = EvaluateKeyframesAtMs(parsed, startOffMs);
                Emit(0L, targetStartPos);
            }

            for (int cycle = 0; cycle < safeRepeats; cycle++)
            {
                long offsetMs = rampMs + cycle * periodMs - startOffMs;
                int startIdx = (cycle > 0 && skipZeroOnSubsequent) ? 1 : 0;
                for (int i = startIdx; i < parsed.Count; i++)
                {
                    long t = offsetMs + parsed[i].atMs;
                    if (t < rampMs)
                        continue;
                    Emit(t, parsed[i].pos);
                }
            }

            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// Builds an in-place continuous Funscript anchored at anchorSec (pos = curPos) that morphs via a C1
        /// cubic Hermite S-curve over blendScriptSpanSec directly onto the LIVE playing incoming Funscript
        /// (continuing from clipStartOffsetSec + blendScriptSpanSec) and tiles sparse extrema forward.
        /// Never seeks backward and never detours through the incoming motion's initial pose!
        /// </summary>
        public static string BuildSeamlessMorphFunscriptInMemory(
            string singleLoopJson,
            double loopDurationSec,
            int repeatCount,
            double anchorSec,
            double blendScriptSpanSec,
            int curPos,
            double clipStartOffsetSec,
            out List<(long atMs, int pos)> emittedKeyframes,
            double virtualLoopDurationSec = -1.0)
        {
            var kfsList = new List<(long atMs, int pos)>(64);
            emittedKeyframes = kfsList;
            if (string.IsNullOrWhiteSpace(singleLoopJson))
                return singleLoopJson;

            var rawParsed = ParseFunscriptActions(singleLoopJson);
            if (rawParsed.Count == 0)
                return singleLoopJson;

            int safeRepeats = Math.Max(1, repeatCount);
            double rawDurSec = Math.Max(0.001, loopDurationSec);
            double outDurSec = virtualLoopDurationSec > 0.001 ? virtualLoopDurationSec : rawDurSec;
            double timeScale = outDurSec / rawDurSec;

            List<(long atMs, int pos)> parsed;
            if (Math.Abs(timeScale - 1.0) > 1e-4)
            {
                parsed = new List<(long atMs, int pos)>(rawParsed.Count);
                for (int i = 0; i < rawParsed.Count; i++)
                    parsed.Add(((long)Math.Round(rawParsed[i].atMs * timeScale), rawParsed[i].pos));
            }
            else
            {
                parsed = rawParsed;
            }

            long periodMs = Math.Max(1L, (long)Math.Round(outDurSec * 1000.0));
            long anchorMs = Math.Max(0L, (long)Math.Round(Math.Max(0.0, anchorSec) * 1000.0));
            long blendMs = blendScriptSpanSec > 0.005 ? Math.Max(20L, (long)Math.Round(blendScriptSpanSec * 1000.0)) : 0L;
            long clipStartMs = ((long)Math.Round(Math.Max(0.0, clipStartOffsetSec) * 1000.0)) % periodMs;
            int clampedCur = Math.Max(0, Math.Min(100, curPos));

            bool skipZeroOnSubsequent = parsed.Count > 1 && parsed[0].atMs == 0 && parsed[parsed.Count - 1].atMs >= periodMs - 2;
            int morphSteps = blendMs > 0 ? Math.Max(4, Math.Min(12, (int)Math.Ceiling(blendMs / 100.0))) : 0;
            int approxCount = 16 + morphSteps + (safeRepeats + 2) * (skipZeroOnSubsequent ? parsed.Count - 1 : parsed.Count);
            kfsList.Capacity = approxCount;

            var sb = new StringBuilder(approxCount * 24 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");

            bool first = true;
            long lastEmittedAt = -1;

            void Emit(long atMs, int pos)
            {
                if (atMs <= lastEmittedAt)
                    return;
                int clampedPos = Math.Max(0, Math.Min(100, pos));
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(clampedPos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
                lastEmittedAt = atMs;
                kfsList.Add((atMs, clampedPos));
            }

            int startLivePos = EvaluatePeriodicKeyframesAtMs(parsed, clipStartMs, periodMs);
            int anchorPos = blendMs > 0 ? clampedCur : startLivePos;

            long blendEndMs = anchorMs + blendMs;
            if (blendMs > 0)
            {
                // Minimal pre-anchor context for live switch (keep curPos continuous up to anchorMs)
                if (anchorMs > 0)
                    Emit(0L, anchorPos);
                Emit(anchorMs, anchorPos);

                // Clean C1 cubic Hermite S-curve morph (~100ms spacing) directly onto the LIVE moving incoming wave
                for (int s = 1; s <= morphSteps; s++)
                {
                    double u = s / (double)morphSteps;
                    double smooth = u * u * (3.0 - 2.0 * u);
                    long dtMs = (long)Math.Round(u * blendMs);
                    long tStream = anchorMs + dtMs;
                    long tClip = (clipStartMs + dtMs) % periodMs;
                    int liveWavePos = EvaluatePeriodicKeyframesAtMs(parsed, tClip, periodMs);
                    int blendedPos = (int)Math.Round(clampedCur + (liveWavePos - clampedCur) * smooth);
                    Emit(tStream, blendedPos);
                }
            }
            else if (anchorMs > 0)
            {
                // Initial start or horizon extend: tile up to 2 pre-anchor periodic cycles before anchorMs so
                // MultiFunPlayer NEVER sees a flat 0..anchorMs gap (even with negative Delay or GlobalOffset)!
                long preStartMs = Math.Max(0L, anchorMs - 2 * periodMs);
                long preStartClipMs = ((clipStartMs - (anchorMs - preStartMs)) % periodMs + periodMs) % periodMs;
                int preStartPos = EvaluatePeriodicKeyframesAtMs(parsed, preStartClipMs, periodMs);
                if (preStartMs > 0)
                    Emit(0L, preStartPos);
                Emit(preStartMs, preStartPos);

                for (int preCycle = -2; preCycle <= 0; preCycle++)
                {
                    long offsetMs = anchorMs + preCycle * periodMs - clipStartMs;
                    for (int i = 0; i < parsed.Count; i++)
                    {
                        long t = offsetMs + parsed[i].atMs;
                        if (t <= preStartMs || t >= anchorMs)
                            continue;
                        Emit(t, parsed[i].pos);
                    }
                }
                // Only emit an explicit point at anchorMs if a real keyframe sits near it (preserves smooth R1 center pass!)
                long distToLast = anchorMs - lastEmittedAt;
                if (distToLast > 0)
                {
                    // Check if any parsed keyframe lands on anchorMs; if not, let the periodic segment bridge cleanly
                    bool hasExactAnchorKf = false;
                    for (int i = 0; i < parsed.Count; i++)
                    {
                        if (Math.Abs(parsed[i].atMs - clipStartMs) <= 2)
                        {
                            hasExactAnchorKf = true;
                            break;
                        }
                    }
                    if (hasExactAnchorKf)
                        Emit(anchorMs, anchorPos);
                }
            }
            else
            {
                Emit(0L, anchorPos);
            }

            // Seamless sparse extrema continuation strictly after blendEndMs
            for (int cycle = 0; cycle < safeRepeats; cycle++)
            {
                long offsetMs = anchorMs + cycle * periodMs - clipStartMs;
                int startIdx = (cycle > 0 && skipZeroOnSubsequent) ? 1 : 0;
                for (int i = startIdx; i < parsed.Count; i++)
                {
                    long t = offsetMs + parsed[i].atMs;
                    if (t < blendEndMs || (blendMs > 0 && t == blendEndMs))
                        continue;
                    Emit(t, parsed[i].pos);
                }
            }

            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>
        /// Evaluates a periodic single-loop keyframe list at queryMs in [0..periodMs), properly wrapping
        /// across the loop seam (lastKeyframe - periodMs) &lt;-&gt; (firstKeyframe) even when the loop has
        /// no explicit midpoint keyframe at at=0 / at=periodMs (e.g., smooth continuous R1 roll!).
        /// </summary>
        private static int EvaluatePeriodicKeyframesAtMs(List<(long atMs, int pos)> kfs, long queryMs, long periodMs)
        {
            if (kfs == null || kfs.Count == 0) return 50;
            if (kfs.Count == 1) return kfs[0].pos;
            long q = ((queryMs % periodMs) + periodMs) % periodMs;

            int last = kfs.Count - 1;
            if (q < kfs[0].atMs)
            {
                long t0 = kfs[last].atMs - periodMs;
                long t1 = kfs[0].atMs;
                if (t1 <= t0) return kfs[0].pos;
                double u = (q - t0) / (double)(t1 - t0);
                return (int)Math.Round(kfs[last].pos + (kfs[0].pos - kfs[last].pos) * u);
            }
            if (q > kfs[last].atMs)
            {
                long t0 = kfs[last].atMs;
                long t1 = kfs[0].atMs + periodMs;
                if (t1 <= t0) return kfs[last].pos;
                double u = (q - t0) / (double)(t1 - t0);
                return (int)Math.Round(kfs[last].pos + (kfs[0].pos - kfs[last].pos) * u);
            }
            return EvaluateKeyframesAtMs(kfs, q);
        }

        /// <summary>
        /// Ultra-compact constant/neutral morph Funscript (&lt;= 6 keyframes, ~160 bytes) replacing
        /// multi-thousand-point neutral holds so secondary axes parse instantaneously in MultiFunPlayer.
        /// </summary>
        public static string BuildSeamlessConstantMorphFunscriptInMemory(
            double horizonSec,
            double anchorSec,
            double blendScriptSpanSec,
            int curPos,
            int targetPos,
            out List<(long atMs, int pos)> emittedKeyframes)
        {
            var kfsList = new List<(long atMs, int pos)>(8);
            emittedKeyframes = kfsList;

            long anchorMs = Math.Max(0L, (long)Math.Round(Math.Max(0.0, anchorSec) * 1000.0));
            long blendMs = blendScriptSpanSec > 0.005 ? Math.Max(20L, (long)Math.Round(blendScriptSpanSec * 1000.0)) : 0L;
            long endMs = Math.Max(anchorMs + blendMs + 10000L, (long)Math.Round(Math.Max(1.0, horizonSec) * 1000.0));
            int clampedCur = Math.Max(0, Math.Min(100, curPos));
            int clampedTarget = Math.Max(0, Math.Min(100, targetPos));

            var sb = new StringBuilder(220);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");

            bool first = true;
            long lastEmittedAt = -1;

            void Emit(long atMs, int pos)
            {
                if (atMs <= lastEmittedAt)
                    return;
                int clampedPos = Math.Max(0, Math.Min(100, pos));
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(clampedPos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
                lastEmittedAt = atMs;
                kfsList.Add((atMs, clampedPos));
            }

            if (blendMs > 0 && clampedCur != clampedTarget)
            {
                if (anchorMs > 0)
                    Emit(0L, clampedCur);
                Emit(anchorMs, clampedCur);
                const int morphSteps = 3;
                for (int s = 1; s <= morphSteps; s++)
                {
                    double u = s / (double)morphSteps;
                    double smooth = u * u * (3.0 - 2.0 * u);
                    long tStream = anchorMs + (long)Math.Round(u * blendMs);
                    int blendedPos = (int)Math.Round(clampedCur + (clampedTarget - clampedCur) * smooth);
                    Emit(tStream, blendedPos);
                }
                Emit(endMs, clampedTarget);
            }
            else
            {
                Emit(0L, clampedTarget);
                Emit(endMs, clampedTarget);
            }

            sb.Append("]}");
            return sb.ToString();
        }

        public static string BuildSeamlessNeutralMorphFunscriptInMemory(
            double horizonSec,
            double anchorSec,
            double blendScriptSpanSec,
            int curPos,
            int stepMs,
            out List<(long atMs, int pos)> emittedKeyframes)
        {
            var kfsList = new List<(long atMs, int pos)>(64);
            emittedKeyframes = kfsList;

            long anchorMs = Math.Max(0L, (long)Math.Round(Math.Max(0.0, anchorSec) * 1000.0));
            long blendMs = blendScriptSpanSec > 0.005 ? Math.Max(20L, (long)Math.Round(blendScriptSpanSec * 1000.0)) : 0L;
            long endMs = Math.Max(anchorMs + blendMs + 2000L, (long)Math.Round(Math.Max(1.0, horizonSec) * 1000.0));
            long safeStep = Math.Max(500L, stepMs);
            int clampedCur = Math.Max(0, Math.Min(100, curPos));

            var sb = new StringBuilder(256);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");

            bool first = true;
            long lastEmittedAt = -1;

            void Emit(long atMs, int pos)
            {
                if (atMs <= lastEmittedAt)
                    return;
                int clampedPos = Math.Max(0, Math.Min(100, pos));
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(clampedPos.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
                lastEmittedAt = atMs;
                kfsList.Add((atMs, clampedPos));
            }

            int anchorPos = blendMs > 0 ? clampedCur : 50;
            if (anchorMs > 0)
            {
                Emit(0L, anchorPos);
                if (anchorMs > 2000L)
                    Emit(anchorMs - 2000L, anchorPos);
            }
            Emit(anchorMs, anchorPos);

            long blendEndMs = anchorMs + blendMs;
            if (blendMs > 0)
            {
                const int morphSteps = 8;
                for (int s = 1; s <= morphSteps; s++)
                {
                    double u = s / (double)morphSteps;
                    double smooth = u * u * (3.0 - 2.0 * u);
                    long tStream = anchorMs + (long)Math.Round(u * blendMs);
                    int blendedPos = (int)Math.Round(clampedCur + (50 - clampedCur) * smooth);
                    Emit(tStream, blendedPos);
                }
            }

            long t = blendEndMs + safeStep;
            while (t < endMs)
            {
                Emit(t, 50);
                t += safeStep;
            }
            Emit(endMs, 50);

            sb.Append("]}");
            return sb.ToString();
        }

        private static string ParseAndPassThrough(string rawJson, out List<(long atMs, int pos)> kfs)
        {
            kfs = ParseFunscriptActions(rawJson);
            return rawJson;
        }

        private static int EvaluateKeyframesAtMs(List<(long atMs, int pos)> kfs, long queryMs)
        {
            if (kfs == null || kfs.Count == 0) return 50;
            if (queryMs <= kfs[0].atMs) return kfs[0].pos;
            int last = kfs.Count - 1;
            if (queryMs >= kfs[last].atMs) return kfs[last].pos;

            int lo = 0, hi = last;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (kfs[mid].atMs <= queryMs) lo = mid;
                else hi = mid;
            }

            long t0 = kfs[lo].atMs;
            long t1 = kfs[hi].atMs;
            if (t1 <= t0) return kfs[hi].pos;
            double u = (queryMs - t0) / (double)(t1 - t0);
            return (int)Math.Round(kfs[lo].pos + (kfs[hi].pos - kfs[lo].pos) * u);
        }

        /// <summary>
        /// Builds a flat 50% neutral Funscript JSON spanning totalDurationSec with periodic anchor
        /// points every stepMs (<= 2000ms) so MultiFunPlayer never treats the span as a gap and
        /// keeps unspecified axes 100% stationary.
        /// </summary>
        public static string BuildNeutralHoldFunscriptJson(double totalDurationSec, int stepMs = 2000)
        {
            return BuildNeutralRampAndHoldFunscriptJson(totalDurationSec, rampDurationSec: 0.0, rampStartPos: 50, stepMs: stepMs, out _);
        }

        /// <summary>
        /// Builds a neutral-hold Funscript with an optional smooth initial ramp from rampStartPos (0ms)
        /// to 50% neutral (rampMs), followed by periodic 50% anchors every stepMs through totalDurationSec.
        /// </summary>
        public static string BuildNeutralRampAndHoldFunscriptJson(
            double totalDurationSec,
            double rampDurationSec,
            int rampStartPos,
            int stepMs,
            out List<(long atMs, int pos)> emittedKeyframes)
        {
            long totalMs = Math.Max(1000L, (long)Math.Round(Math.Max(0.0, totalDurationSec) * 1000.0));
            long rampMs = rampDurationSec > 0.001 ? Math.Min(totalMs, Math.Max(10L, (long)Math.Round(rampDurationSec * 1000.0))) : 0L;
            int safeStep = Math.Max(250, stepMs);
            int maxPoints = 2400;
            if ((totalMs - rampMs) / safeStep > maxPoints)
                safeStep = (int)Math.Ceiling((double)(totalMs - rampMs) / maxPoints);

            var kfsList = new List<(long atMs, int pos)>((int)((totalMs - rampMs) / safeStep + 4));
            emittedKeyframes = kfsList;
            var sb = new StringBuilder(kfsList.Capacity * 22 + 96);
            sb.Append("{\"version\":\"1.0\",\"inverted\":false,\"range\":100,\"actions\":[");

            bool first = true;
            long lastAt = -1;
            void Emit(long atMs, int pos)
            {
                if (atMs <= lastAt) return;
                int cp = Math.Max(0, Math.Min(100, pos));
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"at\":");
                sb.Append(atMs.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pos\":");
                sb.Append(cp.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
                lastAt = atMs;
                kfsList.Add((atMs, cp));
            }

            if (rampMs > 0)
            {
                Emit(0L, rampStartPos);
                Emit(rampMs, 50);
            }
            else
            {
                Emit(0L, 50);
            }

            long t = rampMs + safeStep;
            while (t < totalMs)
            {
                Emit(t, 50);
                t += safeStep;
            }
            Emit(totalMs, 50);
            sb.Append("]}");
            return sb.ToString();
        }

        private static List<(long atMs, int pos)> ParseFunscriptActions(string json)
        {
            var result = new List<(long atMs, int pos)>(16);
            int actionsKey = json.IndexOf("\"actions\"", StringComparison.OrdinalIgnoreCase);
            if (actionsKey < 0)
                return result;

            int arrStart = json.IndexOf('[', actionsKey);
            if (arrStart < 0)
                return result;
            int arrEnd = json.IndexOf(']', arrStart);
            if (arrEnd < 0)
                arrEnd = json.Length;

            int idx = arrStart;
            while (idx < arrEnd)
            {
                int objStart = json.IndexOf('{', idx);
                if (objStart < 0 || objStart >= arrEnd)
                    break;
                int objEnd = json.IndexOf('}', objStart);
                if (objEnd < 0 || objEnd > arrEnd)
                    break;

                if (TryExtractLongField(json, objStart, objEnd, "\"at\"", out long atVal) &&
                    TryExtractLongField(json, objStart, objEnd, "\"pos\"", out long posVal))
                {
                    result.Add((Math.Max(0L, atVal), (int)Math.Max(0L, Math.Min(100L, posVal))));
                }
                idx = objEnd + 1;
            }
            return result;
        }

        private static bool TryExtractLongField(string s, int start, int end, string key, out long value)
        {
            value = 0;
            int found = s.IndexOf(key, start, end - start, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
                return false;

            int p = found + key.Length;
            while (p < end && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n'))
                p++;
            if (p >= end || s[p] != ':')
                return false;
            p++;
            while (p < end && (s[p] == ' ' || s[p] == '\t' || s[p] == '\r' || s[p] == '\n'))
                p++;

            int numStart = p;
            while (p < end && ((s[p] >= '0' && s[p] <= '9') || s[p] == '.' || s[p] == '-'))
                p++;
            if (p <= numStart)
                return false;

            if (double.TryParse(s.Substring(numStart, p - numStart), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
            {
                value = (long)Math.Round(d);
                return true;
            }
            return false;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s))
                return string.Empty;

            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
