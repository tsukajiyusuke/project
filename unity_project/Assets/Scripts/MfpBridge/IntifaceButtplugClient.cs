using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Zero-dependency Buttplug Protocol v3 WebSocket client for Intiface Central
    /// (default endpoint: ws://127.0.0.1:12345).
    ///
    /// Uses strictly Unity + C# standard library (ClientWebSocket, Task, CancellationTokenSource).
    /// Features:
    ///   - Non-blocking background auto-connect / quiet reconnect loop (no log spam when Intiface is closed).
    ///   - Buttplug v3 array-wrapped JSON handshake: RequestServerInfo(v3) -> ServerInfo -> RequestDeviceList + StartScanning.
    ///   - Dynamic tracking of LinearCmd-capable devices (safely ignores vibrate-only / non-linear devices).
    ///   - Optional external-priority pause flag (IsPausedByExternalPriority) so MFP connection suppresses
    ///     polling/sending cleanly with zero double-send device conflicts.
    ///   - Latest-slot async send pump preventing overlapping SendAsync calls and stale BLE command queues.
    ///   - Deterministic CancellationTokenSource + Abort teardown in OnDisable/OnApplicationQuit/OnDestroy.
    /// </summary>
    public class IntifaceButtplugClient : MonoBehaviour
    {
        public readonly struct LinearDeviceInfo
        {
            public readonly int DeviceIndex;
            public readonly int ActuatorCount;
            public readonly string DeviceName;

            public LinearDeviceInfo(int deviceIndex, int actuatorCount, string deviceName)
            {
                DeviceIndex = deviceIndex;
                ActuatorCount = Math.Max(1, actuatorCount);
                DeviceName = deviceName ?? string.Empty;
            }
        }

        [Header("Intiface Central Endpoint (Buttplug v3)")]
        [SerializeField] private string serverUri = "ws://127.0.0.1:12345";
        [SerializeField] private string clientName = "UnityGameSync";
        [Range(1.0f, 15.0f)]
        [SerializeField] private float reconnectIntervalSec = 3.5f;
        [SerializeField] private bool autoConnectOnEnable = true;
        [Tooltip("Strictly drive only primary stroke actuator Index 0 (L0). Prevents multi-axis devices in Intiface Central from mixing L0 into secondary axes (Index >= 1).")]
        [SerializeField] private bool singleAxisL0Only = true;
        [Tooltip("Grace period (seconds) after detecting >= 1 LinearCmd device before automatically sending StopScanning to prevent continuous Windows BLE adapter jitter.")]
        [Range(0.05f, 30.0f)]
        [SerializeField] private float scanStopGraceSec = 4.0f;
        [SerializeField] private bool verboseLogging = false;

        private readonly object _lifecycleLock = new object();
        private readonly object _deviceLock = new object();
        private readonly object _sendSlotLock = new object();
        private readonly Dictionary<int, LinearDeviceInfo> _linearDevices = new Dictionary<int, LinearDeviceInfo>(4);

        private CancellationTokenSource _cts;
        private Task _workerTask;
        private ClientWebSocket _activeSocket;
        private SemaphoreSlim _sendSignal;

        private volatile bool _running;
        private volatile bool _isConnected;
        private volatile bool _isHandshakeComplete;
        private volatile bool _pausedByExternalPriority;
        private volatile int _maxPingTimeMs;

        // Latest-value pending LinearCmd slot + priority emergency stop & BLE scan control
        private bool _hasPendingLinearCmd;
        private bool _pendingStopAllDevices;
        private bool _pendingStartScanning;
        private bool _isScanning;
        private long _scanStopDeadlineTicks;
        private float _pendingPosition01 = 0.5f;
        private int _pendingDurationMs = 60;
        private int _nextMessageId = 10;

        // Diagnostic counters (thread-safe reads)
        private int _totalLinearCommandsSent;
        private int _totalStopAllDevicesSent;
        private int _totalStartScanningSent;
        private int _totalStopScanningSent;
        private float _lastSentPosition01 = 0.5f;
        private int _lastSentDurationMs;

        public string ServerUri => serverUri;
        public float ScanStopGraceSec
        {
            get => scanStopGraceSec;
            set => scanStopGraceSec = Mathf.Clamp(value, 0.05f, 30.0f);
        }
        public bool IsRunning => _running;
        public bool IsConnected => _isConnected;
        public bool IsHandshakeComplete => _isHandshakeComplete;
        public bool IsScanning { get { lock (_sendSlotLock) return _isScanning; } }
        public bool IsPausedByExternalPriority
        {
            get => _pausedByExternalPriority;
            set => _pausedByExternalPriority = value;
        }
        public int LinearDeviceCount
        {
            get { lock (_deviceLock) return _linearDevices.Count; }
        }
        public bool HasLinearDevice => LinearDeviceCount > 0;
        public int TotalLinearCommandsSent => Volatile.Read(ref _totalLinearCommandsSent);
        public int TotalStopAllDevicesSent => Volatile.Read(ref _totalStopAllDevicesSent);
        public int TotalStartScanningSent => Volatile.Read(ref _totalStartScanningSent);
        public int TotalStopScanningSent => Volatile.Read(ref _totalStopScanningSent);
        public float LastSentPosition01 => _lastSentPosition01;
        public int LastSentDurationMs => _lastSentDurationMs;

        private void OnEnable()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
            {
                if (Application.isPlaying)
                    enabled = false;
                return;
            }
            if (autoConnectOnEnable && Application.isPlaying)
                StartClient();
        }

        private void OnDisable()
        {
            StopClient();
        }

        private void OnApplicationQuit()
        {
            StopClient();
        }

        private void OnDestroy()
        {
            StopClient();
        }

        /// <summary>
        /// Programmatic configuration helper (useful for runtime settings or automated verification tests).
        /// </summary>
        public void Configure(string uri, float reconnectSec = 3.5f, string name = "UnityGameSync", bool verbose = false)
        {
            if (!string.IsNullOrWhiteSpace(uri))
                serverUri = uri.Trim();
            reconnectIntervalSec = Mathf.Clamp(reconnectSec, 0.1f, 15.0f);
            if (!string.IsNullOrWhiteSpace(name))
                clientName = name.Trim();
            verboseLogging = verbose;
        }

        public void StartClient()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return;

            lock (_lifecycleLock)
            {
                if (_running)
                    return;

                _cts = new CancellationTokenSource();
                _sendSignal = new SemaphoreSlim(0, 1);
                _running = true;
                _isConnected = false;
                _isHandshakeComplete = false;
                _maxPingTimeMs = 0;
                lock (_deviceLock) _linearDevices.Clear();
                lock (_sendSlotLock)
                {
                    _hasPendingLinearCmd = false;
                    _pendingStopAllDevices = false;
                    _pendingStartScanning = false;
                    _isScanning = false;
                    _scanStopDeadlineTicks = 0;
                }

                CancellationToken ct = _cts.Token;
                _workerTask = Task.Run(() => ConnectionSupervisorLoopAsync(ct), ct);
            }
        }

        public void StopClient()
        {
            // Best-effort emergency StopAllDevices flush via SendLoopAsync before socket teardown
            bool shouldFlushStop;
            lock (_lifecycleLock)
            {
                shouldFlushStop = _running && _isConnected && _isHandshakeComplete &&
                                  _activeSocket != null && _activeSocket.State == WebSocketState.Open;
            }
            if (shouldFlushStop)
            {
                int stopCountBefore = Volatile.Read(ref _totalStopAllDevicesSent);
                if (RequestStopAllDevices())
                {
                    long deadlineTicks = System.Diagnostics.Stopwatch.GetTimestamp() +
                                         (long)(0.12 * System.Diagnostics.Stopwatch.Frequency);
                    while (Volatile.Read(ref _totalStopAllDevicesSent) == stopCountBefore &&
                           System.Diagnostics.Stopwatch.GetTimestamp() < deadlineTicks &&
                           _isConnected)
                    {
                        Thread.Sleep(5);
                    }
                }
            }

            CancellationTokenSource ctsToDispose;
            ClientWebSocket wsToAbort;
            Task taskToWait;
            SemaphoreSlim signalToDispose;

            lock (_lifecycleLock)
            {
                if (!_running && _cts == null && _workerTask == null)
                    return;

                _running = false;
                _isConnected = false;
                _isHandshakeComplete = false;
                ctsToDispose = _cts;
                _cts = null;
                wsToAbort = _activeSocket;
                _activeSocket = null;
                taskToWait = _workerTask;
                _workerTask = null;
                signalToDispose = _sendSignal;
                _sendSignal = null;
            }

            try { ctsToDispose?.Cancel(); } catch { }
            try { wsToAbort?.Abort(); } catch { }

            if (taskToWait != null)
            {
                try { taskToWait.Wait(250); } catch { }
            }

            try { wsToAbort?.Dispose(); } catch { }
            try { ctsToDispose?.Dispose(); } catch { }
            try { signalToDispose?.Dispose(); } catch { }

            lock (_deviceLock) _linearDevices.Clear();
            lock (_sendSlotLock)
            {
                _hasPendingLinearCmd = false;
                _pendingStopAllDevices = false;
                _pendingStartScanning = false;
                _isScanning = false;
                _scanStopDeadlineTicks = 0;
            }
        }

        /// <summary>
        /// Enqueues a high-priority Buttplug v3 StopAllDevices command that immediately cancels any
        /// in-flight hardware LinearCmd interpolation (up to 5000ms) and drops any stale pending LinearCmd.
        /// Intentionally executes even if IsPausedByExternalPriority has just become true (e.g. MFP takeover).
        /// </summary>
        public bool RequestStopAllDevices()
        {
            if (!_running || !_isConnected || !_isHandshakeComplete)
                return false;

            SemaphoreSlim sig;
            lock (_sendSlotLock)
            {
                _hasPendingLinearCmd = false;
                _pendingStopAllDevices = true;
                sig = _sendSignal;
            }

            SignalSendPump(sig);
            return true;
        }

        private static void SignalSendPump(SemaphoreSlim sig)
        {
            if (sig == null) return;
            try
            {
                if (sig.CurrentCount == 0)
                    sig.Release();
            }
            catch { }
        }

        /// <summary>
        /// Enqueues a non-blocking LinearCmd update for all connected linear-capable devices.
        /// Returns false immediately if paused by MFP priority, disconnected, handshake incomplete,
        /// or no LinearCmd-capable device is present.
        /// </summary>
        public bool TrySendLinearCmd(float position01, int durationMs)
        {
            if (!_running || _pausedByExternalPriority || !_isConnected || !_isHandshakeComplete)
                return false;
            if (!HasLinearDevice)
                return false;

            float clampedPos = Mathf.Clamp01(position01);
            int clampedDur = Mathf.Clamp(durationMs, 15, 5000);

            SemaphoreSlim sig;
            lock (_sendSlotLock)
            {
                _pendingPosition01 = clampedPos;
                _pendingDurationMs = clampedDur;
                _hasPendingLinearCmd = true;
                sig = _sendSignal;
            }

            if (sig != null)
            {
                try
                {
                    if (sig.CurrentCount == 0)
                        sig.Release();
                }
                catch { }
            }
            return true;
        }

        public List<LinearDeviceInfo> GetLinearDevicesSnapshot()
        {
            lock (_deviceLock)
                return new List<LinearDeviceInfo>(_linearDevices.Values);
        }

        private async Task ConnectionSupervisorLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _running)
            {
                if (_pausedByExternalPriority)
                {
                    await DelayQuietlyAsync(250, ct).ConfigureAwait(false);
                    continue;
                }

                if (!Uri.TryCreate(serverUri, UriKind.Absolute, out Uri targetUri) ||
                    (targetUri.Scheme != "ws" && targetUri.Scheme != "wss"))
                {
                    await DelayQuietlyAsync((int)(reconnectIntervalSec * 1000f), ct).ConfigureAwait(false);
                    continue;
                }

                ClientWebSocket ws = null;
                try
                {
                    ws = new ClientWebSocket();
                    ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);

                    using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        connectCts.CancelAfter(2500);
                        await ws.ConnectAsync(targetUri, connectCts.Token).ConfigureAwait(false);
                    }

                    lock (_lifecycleLock)
                    {
                        if (!_running || ct.IsCancellationRequested)
                        {
                            try { ws.Abort(); } catch { }
                            return;
                        }
                        _activeSocket = ws;
                    }

                    _isConnected = true;
                    _isHandshakeComplete = false;
                    _maxPingTimeMs = 0;
                    lock (_deviceLock) _linearDevices.Clear();

                    if (verboseLogging)
                        Debug.Log($"[IntifaceButtplugClient] Connected to {targetUri}");

                    // Step 1: Buttplug v3 RequestServerInfo (array-wrapped)
                    using (var wsSendLock = new SemaphoreSlim(1, 1))
                    {
                        string safeName = EscapeJsonString(string.IsNullOrWhiteSpace(clientName) ? "UnityGameSync" : clientName);
                        string reqInfo = $"[{{\"RequestServerInfo\":{{\"Id\":1,\"ClientName\":\"{safeName}\",\"MessageVersion\":3}}}}]";
                        await SendTextAsync(ws, wsSendLock, reqInfo, ct).ConfigureAwait(false);

                        // Run concurrent receive & send loops on this session until disconnect or cancellation
                        using (var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            Task recvTask = ReceiveLoopAsync(ws, wsSendLock, sessionCts.Token);
                            Task sendTask = SendLoopAsync(ws, wsSendLock, sessionCts.Token);
                            await Task.WhenAny(recvTask, sendTask).ConfigureAwait(false);
                            try { sessionCts.Cancel(); } catch { }
                            try { await Task.WhenAll(recvTask, sendTask).ConfigureAwait(false); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    if (ct.IsCancellationRequested)
                        break;
                }
                catch (Exception ex)
                {
                    // Quietly ignore connection refused when Intiface Central is not running (no console spam!)
                    if (verboseLogging)
                        Debug.Log($"[IntifaceButtplugClient] Reconnect pending ({serverUri}): {ex.Message}");
                }
                finally
                {
                    _isConnected = false;
                    _isHandshakeComplete = false;
                    lock (_deviceLock) _linearDevices.Clear();
                    lock (_sendSlotLock)
                    {
                        _hasPendingLinearCmd = false;
                        _pendingStopAllDevices = false;
                        _pendingStartScanning = false;
                        _isScanning = false;
                        _scanStopDeadlineTicks = 0;
                    }

                    lock (_lifecycleLock)
                    {
                        if (ReferenceEquals(_activeSocket, ws))
                            _activeSocket = null;
                    }

                    if (ws != null)
                    {
                        try
                        {
                            if (ws.State == WebSocketState.Open)
                                ws.Abort();
                        }
                        catch { }
                        try { ws.Dispose(); } catch { }
                    }
                }

                if (!ct.IsCancellationRequested && _running)
                {
                    int waitMs = Math.Max(100, (int)Math.Round(reconnectIntervalSec * 1000f));
                    await DelayQuietlyAsync(waitMs, ct).ConfigureAwait(false);
                }
            }
        }

        private async Task ReceiveLoopAsync(ClientWebSocket ws, SemaphoreSlim wsSendLock, CancellationToken ct)
        {
            byte[] buffer = new byte[8192];
            using (var ms = new MemoryStream(8192))
            {
                while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                {
                    ms.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                            return;
                        if (result.Count > 0)
                            ms.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage && !ct.IsCancellationRequested);

                    if (result.MessageType != WebSocketMessageType.Text || ms.Length == 0)
                        continue;

                    string json = Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
                    await HandleIncomingMessageArrayAsync(ws, wsSendLock, json, ct).ConfigureAwait(false);
                }
            }
        }

        private async Task SendLoopAsync(ClientWebSocket ws, SemaphoreSlim wsSendLock, CancellationToken ct)
        {
            var sb = new StringBuilder(256);
            long lastPingTicks = System.Diagnostics.Stopwatch.GetTimestamp();

            while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                SemaphoreSlim sig = _sendSignal;
                if (sig == null)
                    return;

                int waitMs = _maxPingTimeMs > 0 ? Math.Max(100, _maxPingTimeMs / 3) : 500;
                lock (_sendSlotLock)
                {
                    if (_pendingStopAllDevices || _pendingStartScanning || _hasPendingLinearCmd)
                    {
                        waitMs = 0;
                    }
                    else if (_isScanning && _scanStopDeadlineTicks > 0)
                    {
                        double remainMs = (_scanStopDeadlineTicks - System.Diagnostics.Stopwatch.GetTimestamp()) * 1000.0 /
                                          System.Diagnostics.Stopwatch.Frequency;
                        int scanWait = remainMs <= 0.0 ? 0 : Math.Max(10, (int)Math.Ceiling(remainMs));
                        if (scanWait < waitMs)
                            waitMs = scanWait;
                    }
                }

                if (waitMs > 0)
                {
                    try
                    {
                        await sig.WaitAsync(waitMs, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                }
                else
                {
                    // Drain any pending semaphore token without blocking
                    try { sig.Wait(0); } catch { }
                }

                // Periodic Buttplug Ping keep-alive if server enforces MaxPingTime > 0
                if (_isHandshakeComplete && _maxPingTimeMs > 0)
                {
                    long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                    double elapsedMs = (nowTicks - lastPingTicks) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    if (elapsedMs >= _maxPingTimeMs * 0.5)
                    {
                        int pingId = Interlocked.Increment(ref _nextMessageId);
                        await SendTextAsync(ws, wsSendLock, $"[{{\"Ping\":{{\"Id\":{pingId}}}}}]", ct).ConfigureAwait(false);
                        lastPingTicks = nowTicks;
                    }
                }

                bool sendStopAll;
                bool sendStartScan = false;
                bool sendStopScan = false;
                bool hasCmd;
                float pos01;
                int durMs;
                long curTicks = System.Diagnostics.Stopwatch.GetTimestamp();
                lock (_sendSlotLock)
                {
                    sendStopAll = _pendingStopAllDevices;
                    _pendingStopAllDevices = false;

                    if (_isHandshakeComplete)
                    {
                        if (_pendingStartScanning)
                        {
                            _pendingStartScanning = false;
                            if (!_isScanning)
                            {
                                _isScanning = true;
                                _scanStopDeadlineTicks = 0;
                                sendStartScan = true;
                            }
                        }
                        else if (_isScanning && _scanStopDeadlineTicks > 0 && curTicks >= _scanStopDeadlineTicks)
                        {
                            _scanStopDeadlineTicks = 0;
                            if (HasLinearDevice)
                            {
                                _isScanning = false;
                                sendStopScan = true;
                            }
                        }
                    }

                    hasCmd = !sendStopAll && _hasPendingLinearCmd;
                    pos01 = _pendingPosition01;
                    durMs = _pendingDurationMs;
                    _hasPendingLinearCmd = false;
                }

                // Priority 1: Emergency StopAllDevices (ALWAYS executes even when paused by external priority)
                if (sendStopAll && _isHandshakeComplete)
                {
                    int stopId = Interlocked.Increment(ref _nextMessageId);
                    await SendTextAsync(ws, wsSendLock, $"[{{\"StopAllDevices\":{{\"Id\":{stopId}}}}}]", ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _totalStopAllDevicesSent);
                    if (verboseLogging)
                        Debug.Log("[IntifaceButtplugClient] Sent StopAllDevices");
                }

                // Priority 2: BLE Scanning lifecycle (stop after grace period once linear device detected; resume if 0 linear devices)
                if (sendStartScan && _isHandshakeComplete)
                {
                    int scanId = Interlocked.Increment(ref _nextMessageId);
                    await SendTextAsync(ws, wsSendLock, $"[{{\"StartScanning\":{{\"Id\":{scanId}}}}}]", ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _totalStartScanningSent);
                    if (verboseLogging)
                        Debug.Log("[IntifaceButtplugClient] Resumed BLE StartScanning (0 linear devices connected)");
                }
                else if (sendStopScan && _isHandshakeComplete)
                {
                    int stopScanId = Interlocked.Increment(ref _nextMessageId);
                    await SendTextAsync(ws, wsSendLock, $"[{{\"StopScanning\":{{\"Id\":{stopScanId}}}}}]", ct).ConfigureAwait(false);
                    Interlocked.Increment(ref _totalStopScanningSent);
                    if (verboseLogging)
                        Debug.Log("[IntifaceButtplugClient] Sent StopScanning after linear device grace period");
                }

                if (!hasCmd || _pausedByExternalPriority || !_isHandshakeComplete)
                    continue;

                List<LinearDeviceInfo> devices;
                lock (_deviceLock)
                {
                    if (_linearDevices.Count == 0)
                        continue;
                    devices = new List<LinearDeviceInfo>(_linearDevices.Values);
                }

                // Build single array-wrapped Buttplug v3 batch containing LinearCmd for each tracked linear device.
                // Strictly target Index 0 (L0 stroke axis) ONLY so multi-actuator devices never move secondary axes!
                sb.Length = 0;
                sb.Append('[');
                for (int i = 0; i < devices.Count; i++)
                {
                    LinearDeviceInfo dev = devices[i];
                    if (i > 0) sb.Append(',');
                    int msgId = Interlocked.Increment(ref _nextMessageId);
                    sb.Append("{\"LinearCmd\":{\"Id\":");
                    sb.Append(msgId);
                    sb.Append(",\"DeviceIndex\":");
                    sb.Append(dev.DeviceIndex);
                    sb.Append(",\"Vectors\":[");
                    int targetCount = singleAxisL0Only ? 1 : dev.ActuatorCount;
                    for (int a = 0; a < targetCount; a++)
                    {
                        if (a > 0) sb.Append(',');
                        sb.Append("{\"Index\":");
                        sb.Append(a);
                        sb.Append(",\"Duration\":");
                        sb.Append(durMs);
                        sb.Append(",\"Position\":");
                        sb.Append(pos01.ToString("0.####", CultureInfo.InvariantCulture));
                        sb.Append('}');
                    }
                    sb.Append("]}}");
                }
                sb.Append(']');

                await SendTextAsync(ws, wsSendLock, sb.ToString(), ct).ConfigureAwait(false);
                _lastSentPosition01 = pos01;
                _lastSentDurationMs = durMs;
                Interlocked.Increment(ref _totalLinearCommandsSent);
            }
        }

        private async Task HandleIncomingMessageArrayAsync(ClientWebSocket ws, SemaphoreSlim wsSendLock, string json, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(json))
                return;

            List<string> elements = SplitTopLevelArrayObjects(json);
            for (int i = 0; i < elements.Count; i++)
            {
                string elem = elements[i];
                if (TryExtractFirstObjectField(elem, out string msgType, out string bodyJson))
                {
                    if (string.Equals(msgType, "ServerInfo", StringComparison.Ordinal))
                    {
                        if (TryReadIntField(bodyJson, "MaxPingTime", out int maxPing) && maxPing > 0)
                            _maxPingTimeMs = maxPing;

                        if (!_isHandshakeComplete)
                        {
                            _isHandshakeComplete = true;
                            lock (_sendSlotLock)
                            {
                                _isScanning = true;
                                _scanStopDeadlineTicks = 0;
                                _pendingStartScanning = false;
                            }
                            // Step 2: RequestDeviceList + StartScanning (array-wrapped)
                            const string postHandshake = "[{\"RequestDeviceList\":{\"Id\":2}},{\"StartScanning\":{\"Id\":3}}]";
                            await SendTextAsync(ws, wsSendLock, postHandshake, ct).ConfigureAwait(false);
                            Interlocked.Increment(ref _totalStartScanningSent);
                        }
                    }
                    else if (string.Equals(msgType, "DeviceList", StringComparison.Ordinal))
                    {
                        ProcessDeviceList(bodyJson);
                        UpdateBleScanPolicyAfterDeviceChange();
                    }
                    else if (string.Equals(msgType, "DeviceAdded", StringComparison.Ordinal))
                    {
                        ProcessDeviceAdded(bodyJson);
                        UpdateBleScanPolicyAfterDeviceChange();
                    }
                    else if (string.Equals(msgType, "DeviceRemoved", StringComparison.Ordinal))
                    {
                        if (TryReadIntField(bodyJson, "DeviceIndex", out int removedIdx))
                        {
                            lock (_deviceLock)
                                _linearDevices.Remove(removedIdx);
                            if (verboseLogging)
                                Debug.Log($"[IntifaceButtplugClient] DeviceRemoved: index={removedIdx}");
                            UpdateBleScanPolicyAfterDeviceChange();
                        }
                    }
                    else if (string.Equals(msgType, "Error", StringComparison.Ordinal))
                    {
                        if (verboseLogging)
                            Debug.Log($"[IntifaceButtplugClient] Server Error frame: {bodyJson}");
                    }
                }
            }
        }

        private void UpdateBleScanPolicyAfterDeviceChange()
        {
            bool hasLinear = HasLinearDevice;
            SemaphoreSlim sig = null;
            lock (_sendSlotLock)
            {
                if (hasLinear)
                {
                    _pendingStartScanning = false;
                    if (_isScanning && _scanStopDeadlineTicks == 0)
                    {
                        float grace = Mathf.Clamp(scanStopGraceSec, 0.05f, 30.0f);
                        _scanStopDeadlineTicks = System.Diagnostics.Stopwatch.GetTimestamp() +
                                                 (long)(grace * System.Diagnostics.Stopwatch.Frequency);
                        sig = _sendSignal;
                    }
                }
                else
                {
                    _scanStopDeadlineTicks = 0;
                    if (!_isScanning)
                    {
                        _pendingStartScanning = true;
                        sig = _sendSignal;
                    }
                }
            }
            SignalSendPump(sig);
        }

        private void ProcessDeviceList(string bodyJson)
        {
            if (!TryExtractFieldRaw(bodyJson, "Devices", out string devicesArr) ||
                string.IsNullOrWhiteSpace(devicesArr))
                return;

            List<string> devObjs = SplitTopLevelArrayObjects(devicesArr);
            lock (_deviceLock)
            {
                _linearDevices.Clear();
                for (int i = 0; i < devObjs.Count; i++)
                {
                    if (TryParseLinearDevice(devObjs[i], out LinearDeviceInfo info))
                        _linearDevices[info.DeviceIndex] = info;
                }
            }
            if (verboseLogging)
                Debug.Log($"[IntifaceButtplugClient] DeviceList processed: linearDevices={LinearDeviceCount}");
        }

        private void ProcessDeviceAdded(string bodyJson)
        {
            if (TryParseLinearDevice(bodyJson, out LinearDeviceInfo info))
            {
                lock (_deviceLock)
                    _linearDevices[info.DeviceIndex] = info;
                if (verboseLogging)
                    Debug.Log($"[IntifaceButtplugClient] Linear DeviceAdded: index={info.DeviceIndex} name='{info.DeviceName}' actuators={info.ActuatorCount}");
            }
        }

        /// <summary>
        /// Parses a Buttplug v3 Device object and returns true ONLY if DeviceMessages advertises LinearCmd.
        /// Safely ignores vibrate-only / ScalarCmd / RotateCmd devices without throwing or logging errors.
        /// </summary>
        internal static bool TryParseLinearDevice(string deviceObjJson, out LinearDeviceInfo info)
        {
            info = default;
            if (string.IsNullOrWhiteSpace(deviceObjJson))
                return false;

            if (!TryReadIntField(deviceObjJson, "DeviceIndex", out int devIdx) || devIdx < 0)
                return false;

            if (!TryExtractFieldRaw(deviceObjJson, "DeviceMessages", out string messagesObj) ||
                string.IsNullOrWhiteSpace(messagesObj))
                return false;

            if (!TryExtractFieldRaw(messagesObj, "LinearCmd", out string linearRaw) ||
                string.IsNullOrWhiteSpace(linearRaw))
                return false;

            string trimmedLinear = linearRaw.Trim();
            int actuatorCount = 0;
            if (trimmedLinear.StartsWith("[", StringComparison.Ordinal))
            {
                List<string> actuators = SplitTopLevelArrayObjects(trimmedLinear);
                actuatorCount = actuators.Count;
            }
            else if (trimmedLinear.StartsWith("{", StringComparison.Ordinal))
            {
                // Fallback for alternate Buttplug schema representation with FeatureCount
                actuatorCount = TryReadIntField(trimmedLinear, "FeatureCount", out int fc) && fc > 0 ? fc : 1;
            }

            if (actuatorCount <= 0)
                return false;

            TryReadStringField(deviceObjJson, "DeviceName", out string devName);
            info = new LinearDeviceInfo(devIdx, actuatorCount, devName);
            return true;
        }

        private static async Task SendTextAsync(ClientWebSocket ws, SemaphoreSlim wsSendLock, string text, CancellationToken ct)
        {
            if (ws == null || ws.State != WebSocketState.Open)
                return;
            byte[] payload = Encoding.UTF8.GetBytes(text);
            await wsSendLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ws.State == WebSocketState.Open)
                    await ws.SendAsync(new ArraySegment<byte>(payload), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            }
            finally
            {
                wsSendLock.Release();
            }
        }

        private static async Task DelayQuietlyAsync(int ms, CancellationToken ct)
        {
            try { await Task.Delay(ms, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        // =========================================================================
        // Zero-Dependency Lightweight JSON Helpers (Buttplug v3 Safe)
        // =========================================================================

        private static List<string> SplitTopLevelArrayObjects(string json)
        {
            var result = new List<string>(4);
            if (string.IsNullOrEmpty(json))
                return result;

            int len = json.Length;
            int i = 0;
            while (i < len && char.IsWhiteSpace(json[i])) i++;
            if (i >= len || json[i] != '[')
                return result;
            i++;

            while (i < len)
            {
                while (i < len && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
                if (i >= len || json[i] == ']')
                    break;

                if (json[i] == '{')
                {
                    int start = i;
                    int end = FindMatchingBrace(json, start, '{', '}');
                    if (end < 0) break;
                    result.Add(json.Substring(start, end - start + 1));
                    i = end + 1;
                }
                else
                {
                    // Skip unexpected scalar element cleanly
                    int next = SkipJsonValue(json, i);
                    if (next <= i) break;
                    i = next;
                }
            }
            return result;
        }

        private static bool TryExtractFirstObjectField(string objJson, out string key, out string rawValue)
        {
            key = null;
            rawValue = null;
            if (string.IsNullOrEmpty(objJson))
                return false;

            int len = objJson.Length;
            int i = 0;
            while (i < len && char.IsWhiteSpace(objJson[i])) i++;
            if (i >= len || objJson[i] != '{')
                return false;
            i++;
            while (i < len && char.IsWhiteSpace(objJson[i])) i++;
            if (i >= len || objJson[i] != '"')
                return false;

            if (!TryReadJsonStringToken(objJson, ref i, out key))
                return false;
            while (i < len && char.IsWhiteSpace(objJson[i])) i++;
            if (i >= len || objJson[i] != ':')
                return false;
            i++;
            while (i < len && char.IsWhiteSpace(objJson[i])) i++;
            if (i >= len)
                return false;

            int valStart = i;
            int valEnd = SkipJsonValue(objJson, valStart);
            if (valEnd <= valStart)
                return false;
            rawValue = objJson.Substring(valStart, valEnd - valStart).Trim();
            return true;
        }

        private static bool TryExtractFieldRaw(string objJson, string targetKey, out string rawValue)
        {
            rawValue = null;
            if (string.IsNullOrEmpty(objJson) || string.IsNullOrEmpty(targetKey))
                return false;

            int len = objJson.Length;
            int i = 0;
            while (i < len && char.IsWhiteSpace(objJson[i])) i++;
            if (i >= len || objJson[i] != '{')
                return false;
            i++;

            while (i < len)
            {
                while (i < len && (char.IsWhiteSpace(objJson[i]) || objJson[i] == ',')) i++;
                if (i >= len || objJson[i] == '}')
                    break;
                if (objJson[i] != '"')
                    return false;

                if (!TryReadJsonStringToken(objJson, ref i, out string key))
                    return false;

                while (i < len && char.IsWhiteSpace(objJson[i])) i++;
                if (i >= len || objJson[i] != ':')
                    return false;
                i++;
                while (i < len && char.IsWhiteSpace(objJson[i])) i++;
                if (i >= len)
                    return false;

                int valStart = i;
                int valEnd = SkipJsonValue(objJson, valStart);
                if (valEnd <= valStart)
                    return false;

                if (string.Equals(key, targetKey, StringComparison.Ordinal))
                {
                    rawValue = objJson.Substring(valStart, valEnd - valStart).Trim();
                    return true;
                }
                i = valEnd;
            }
            return false;
        }

        private static bool TryReadIntField(string objJson, string targetKey, out int value)
        {
            value = 0;
            if (!TryExtractFieldRaw(objJson, targetKey, out string raw))
                return false;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryReadStringField(string objJson, string targetKey, out string value)
        {
            value = string.Empty;
            if (!TryExtractFieldRaw(objJson, targetKey, out string raw) || string.IsNullOrEmpty(raw))
                return false;
            int idx = 0;
            if (raw[0] == '"' && TryReadJsonStringToken(raw, ref idx, out string parsed))
            {
                value = parsed;
                return true;
            }
            return false;
        }

        private static bool TryReadJsonStringToken(string s, ref int idx, out string parsed)
        {
            parsed = null;
            if (idx >= s.Length || s[idx] != '"')
                return false;
            idx++;
            var sb = new StringBuilder(32);
            while (idx < s.Length)
            {
                char c = s[idx++];
                if (c == '"')
                {
                    parsed = sb.ToString();
                    return true;
                }
                if (c == '\\' && idx < s.Length)
                {
                    char esc = s[idx++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (idx + 4 <= s.Length &&
                                int.TryParse(s.Substring(idx, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp))
                            {
                                sb.Append((char)cp);
                                idx += 4;
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return false;
        }

        private static int FindMatchingBrace(string s, int openIdx, char openCh, char closeCh)
        {
            int depth = 0;
            bool inStr = false;
            for (int i = openIdx; i < s.Length; i++)
            {
                char c = s[i];
                if (inStr)
                {
                    if (c == '\\') { i++; continue; }
                    if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { inStr = true; continue; }
                if (c == openCh) depth++;
                else if (c == closeCh)
                {
                    depth--;
                    if (depth == 0)
                        return i;
                }
            }
            return -1;
        }

        private static int SkipJsonValue(string s, int idx)
        {
            int len = s.Length;
            if (idx >= len) return idx;
            char c = s[idx];
            if (c == '{')
            {
                int end = FindMatchingBrace(s, idx, '{', '}');
                return end >= 0 ? end + 1 : len;
            }
            if (c == '[')
            {
                int end = FindMatchingBrace(s, idx, '[', ']');
                return end >= 0 ? end + 1 : len;
            }
            if (c == '"')
            {
                int p = idx;
                return TryReadJsonStringToken(s, ref p, out _) ? p : len;
            }
            int k = idx;
            while (k < len && s[k] != ',' && s[k] != '}' && s[k] != ']' && !char.IsWhiteSpace(s[k]))
                k++;
            return k;
        }

        private static string EscapeJsonString(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
