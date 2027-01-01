using System;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Background-thread UDP receiver and zero-GC TCode v0.3 parser/interpolator for
    /// limiter-clamped output streamed back from MultiFunPlayer (default UDP port 8889).
    ///
    /// Supports all 6 standard axes (L0, L1, L2, R0, R1, R2; neutral 0.5f), variable-digit
    /// TCode v0.3 normalization, interval modifier 'I' (ms), speed modifier 'S', and
    /// thread-safe fallback timeout detection using a monotonic Stopwatch clock.
    /// </summary>
    public class MfpTCodeUdpReceiver : MonoBehaviour
    {
        private const int ReceiveBufferBytes = 4096;
        private const int SocketPollTimeoutMs = 200;

        // Precomputed (10^digits - 1) table for 1..9 TCode value digits (zero Pow / float rounding overhead).
        private static readonly double[] Pow10Minus1 =
        {
            1.0,            // 0 (unused)
            9.0,            // 1 digit  (0..9)
            99.0,           // 2 digits (00..99)
            999.0,          // 3 digits (000..999)
            9999.0,         // 4 digits (0000..9999)
            99999.0,        // 5 digits
            999999.0,       // 6 digits
            9999999.0,      // 7 digits
            99999999.0,     // 8 digits
            999999999.0     // 9 digits
        };

        [Header("UDP Endpoint (Matches MFP UDP Output Default)")]
        [SerializeField] private string bindAddress = "127.0.0.1";
        [SerializeField] private int listenPort = 8889;
        [SerializeField] private bool autoStartOnEnable = true;

        [Header("Interpolation & Fallback")]
        [Tooltip("Seconds without valid TCode UDP data before IsReceivingActive becomes false.")]
        [Min(0.05f)] [SerializeField] private float fallbackTimeout = 0.5f;
        [Tooltip("Divisor for TCode 'S' speed modifier (1000 = BusDriver units/sec full-range scale; 100 = raw TCode v0.3 units/100ms).")]
        [Min(1f)] [SerializeField] private float speedModifierDivisor = 1000f;
        [SerializeField] private bool verboseLogging = false;

        private struct AxisTransition
        {
            public float StartValue;
            public float EndValue;
            public double StartTimeSec;
            public double EndTimeSec;
        }

        private readonly object _lifecycleLock = new object();
        private readonly object _axesLock = new object();
        private readonly AxisTransition[] _transitions = new AxisTransition[MfpAxisUtility.AxisCount];
        private readonly float[] _sampledValues = new float[MfpAxisUtility.AxisCount];
        private readonly byte[] _recvBuffer = new byte[ReceiveBufferBytes];

        private Socket _udpSocket;
        private Thread _receiveThread;
        private volatile bool _running;
        private long _lastReceiveTicks;
        private long _packetsReceived;
        private long _commandsParsed;

        public bool IsRunning => _running;
        public string BindAddress => bindAddress;
        public int BoundPort { get; private set; }
        public float FallbackTimeout => fallbackTimeout;
        public bool IsReceivingActive { get; private set; }
        public float TimeSinceLastReceiveSec { get; private set; } = float.PositiveInfinity;
        public long PacketsReceivedCount => Interlocked.Read(ref _packetsReceived);
        public long CommandsParsedCount => Interlocked.Read(ref _commandsParsed);

        public float L0 => _sampledValues[0];
        public float L1 => _sampledValues[1];
        public float L2 => _sampledValues[2];
        public float R0 => _sampledValues[3];
        public float R1 => _sampledValues[4];
        public float R2 => _sampledValues[5];

        private void Awake()
        {
            ResetAxesToNeutral();
        }

        private void OnEnable()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
            {
                if (Application.isPlaying)
                    enabled = false;
                return;
            }
            if (autoStartOnEnable && Application.isPlaying)
                StartReceiver();
        }

        private void Update()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return;
            SampleAxesNow();
        }

        private void OnDisable()
        {
            StopReceiver();
        }

        private void OnApplicationQuit()
        {
            StopReceiver();
        }

        private void OnDestroy()
        {
            StopReceiver();
        }

        public void ConfigureEndpoint(int port, float timeoutSec = 0.5f, float speedDivisor = 1000f)
        {
            listenPort = Mathf.Clamp(port, 0, 65535);
            fallbackTimeout = Mathf.Max(0.05f, timeoutSec);
            speedModifierDivisor = Mathf.Max(1f, speedDivisor);
        }

        public void ConfigureEndpoint(string address, int port, float timeoutSec = 0.5f, float speedDivisor = 1000f)
        {
            bindAddress = string.IsNullOrWhiteSpace(address) ? "127.0.0.1" : address.Trim();
            ConfigureEndpoint(port, timeoutSec, speedDivisor);
        }

        public float GetAxis(MfpAxis axis)
        {
            int idx = (int)axis;
            return (idx >= 0 && idx < _sampledValues.Length) ? _sampledValues[idx] : 0.5f;
        }

        public void ResetAxesToNeutral()
        {
            double now = GetMonotonicSeconds();
            lock (_axesLock)
            {
                for (int i = 0; i < MfpAxisUtility.AxisCount; i++)
                {
                    _transitions[i] = new AxisTransition
                    {
                        StartValue = 0.5f,
                        EndValue = 0.5f,
                        StartTimeSec = now,
                        EndTimeSec = now
                    };
                    _sampledValues[i] = 0.5f;
                }
            }
            Interlocked.Exchange(ref _lastReceiveTicks, 0);
            IsReceivingActive = false;
            TimeSinceLastReceiveSec = float.PositiveInfinity;
        }

        public bool StartReceiver()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return false;

            lock (_lifecycleLock)
            {
                if (_running)
                    return true;

                try
                {
                    ResetAxesToNeutral();

                    if (!IPAddress.TryParse(bindAddress, out IPAddress ip))
                        ip = IPAddress.Loopback;

                    _udpSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                    _udpSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    _udpSocket.ReceiveTimeout = SocketPollTimeoutMs;
                    _udpSocket.Bind(new IPEndPoint(ip, listenPort));

                    BoundPort = ((IPEndPoint)_udpSocket.LocalEndPoint).Port;
                    _running = true;

                    _receiveThread = new Thread(ReceiveLoop)
                    {
                        Name = "MfpTCodeUdpReceiver_Loop",
                        IsBackground = true
                    };
                    _receiveThread.Start();

                    if (verboseLogging)
                        UnityEngine.Debug.Log($"[MfpTCodeUdpReceiver] Listening on UDP {ip}:{BoundPort}");

                    return true;
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[MfpTCodeUdpReceiver] Failed to bind UDP port {listenPort}: {ex.Message}");
                    StopReceiverInternal();
                    return false;
                }
            }
        }

        public void StopReceiver()
        {
            lock (_lifecycleLock)
            {
                StopReceiverInternal();
            }
        }

        private void StopReceiverInternal()
        {
            _running = false;

            Socket sock = _udpSocket;
            _udpSocket = null;
            if (sock != null)
            {
                try { sock.Close(); }
                catch { }
            }

            Thread t = _receiveThread;
            _receiveThread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                try { t.Join(350); }
                catch { }
            }

            BoundPort = 0;
            IsReceivingActive = false;
        }

        /// <summary>
        /// Evaluates all 6 axis interpolations at the current monotonic timestamp and updates IsReceivingActive.
        /// Called automatically in Update() and callable directly in deterministic batch verification.
        /// </summary>
        public void SampleAxesNow()
        {
            SampleAxesAt(Stopwatch.GetTimestamp());
        }

        public void SampleAxesAt(long stopwatchTicks)
        {
            double nowSec = stopwatchTicks / (double)Stopwatch.Frequency;
            lock (_axesLock)
            {
                for (int i = 0; i < MfpAxisUtility.AxisCount; i++)
                    _sampledValues[i] = EvaluateTransition(ref _transitions[i], nowSec);
            }

            long lastTicks = Interlocked.Read(ref _lastReceiveTicks);
            if (lastTicks <= 0)
            {
                TimeSinceLastReceiveSec = float.PositiveInfinity;
                IsReceivingActive = false;
            }
            else
            {
                double elapsed = (stopwatchTicks - lastTicks) / (double)Stopwatch.Frequency;
                if (elapsed < 0.0) elapsed = 0.0;
                TimeSinceLastReceiveSec = (float)elapsed;
                IsReceivingActive = elapsed <= fallbackTimeout;
            }
        }

        /// <summary>
        /// Parses an ASCII TCode v0.3 byte buffer with ZERO heap allocations and updates axis transitions.
        /// Returns the number of valid axis commands parsed.
        /// </summary>
        public int ParseTCodeBytes(byte[] buffer, int length, long receiveTicks)
        {
            if (buffer == null || length <= 0)
                return 0;

            double nowSec = receiveTicks / (double)Stopwatch.Frequency;
            float speedDiv = speedModifierDivisor > 1f ? speedModifierDivisor : 1000f;
            int parsedCount = 0;
            int i = 0;

            lock (_axesLock)
            {
                while (i < length)
                {
                    // Skip whitespace delimiters (space, tab, CR, LF)
                    while (i < length && IsAsciiWhitespace(buffer[i]))
                        i++;
                    if (i >= length)
                        break;

                    int tokenStart = i;
                    while (i < length && !IsAsciiWhitespace(buffer[i]))
                        i++;
                    int tokenEnd = i;

                    if (TryParseTCodeToken(buffer, tokenStart, tokenEnd, out int axisIdx, out float targetValue, out byte modType, out int modValue))
                    {
                        float currentValue = EvaluateTransition(ref _transitions[axisIdx], nowSec);
                        double durationSec = 0.0;

                        if (modType == (byte)'I')
                        {
                            durationSec = modValue * 0.001;
                        }
                        else if (modType == (byte)'S')
                        {
                            double ratePerSec = modValue / (double)speedDiv;
                            if (ratePerSec > 1e-6)
                                durationSec = Math.Abs(targetValue - currentValue) / ratePerSec;
                        }

                        _transitions[axisIdx] = new AxisTransition
                        {
                            StartValue = currentValue,
                            EndValue = targetValue,
                            StartTimeSec = nowSec,
                            EndTimeSec = nowSec + durationSec
                        };
                        parsedCount++;
                    }
                }
            }

            if (parsedCount > 0)
            {
                Interlocked.Exchange(ref _lastReceiveTicks, receiveTicks);
                Interlocked.Add(ref _commandsParsed, parsedCount);
            }
            return parsedCount;
        }

        private void ReceiveLoop()
        {
            EndPoint remoteEp = new IPEndPoint(IPAddress.Any, 0);

            while (_running)
            {
                Socket sock = _udpSocket;
                if (sock == null)
                    break;

                try
                {
                    int bytesRead = sock.ReceiveFrom(_recvBuffer, 0, _recvBuffer.Length, SocketFlags.None, ref remoteEp);
                    if (bytesRead > 0)
                    {
                        long nowTicks = Stopwatch.GetTimestamp();
                        Interlocked.Increment(ref _packetsReceived);
                        ParseTCodeBytes(_recvBuffer, bytesRead, nowTicks);
                    }
                }
                catch (SocketException sockEx) when (sockEx.SocketErrorCode == SocketError.TimedOut)
                {
                    // Expected periodic wake-up to inspect _running cleanly.
                    continue;
                }
                catch (SocketException sockEx) when (sockEx.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Windows UDP ICMP Port Unreachable noise — safe to ignore.
                    continue;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!_running) break;
                    if (verboseLogging)
                        UnityEngine.Debug.LogWarning($"[MfpTCodeUdpReceiver] Receive loop warning: {ex.Message}");
                }
            }
        }

        private static bool TryParseTCodeToken(
            byte[] buf,
            int start,
            int end,
            out int axisIndex,
            out float normalizedValue,
            out byte modifierType,
            out int modifierValue)
        {
            axisIndex = -1;
            normalizedValue = 0.5f;
            modifierType = 0;
            modifierValue = 0;

            if (end - start < 3)
                return false;

            byte axisGroup = buf[start];
            int groupBase;
            if (axisGroup == (byte)'L' || axisGroup == (byte)'l')
                groupBase = 0;
            else if (axisGroup == (byte)'R' || axisGroup == (byte)'r')
                groupBase = 3;
            else
                return false;

            byte axisDigit = buf[start + 1];
            if (axisDigit < (byte)'0' || axisDigit > (byte)'2')
                return false;
            axisIndex = groupBase + (axisDigit - (byte)'0');

            // Parse 1..9 value digits
            int p = start + 2;
            int rawVal = 0;
            int digits = 0;
            while (p < end && buf[p] >= (byte)'0' && buf[p] <= (byte)'9')
            {
                if (digits < 9)
                {
                    rawVal = rawVal * 10 + (buf[p] - (byte)'0');
                    digits++;
                }
                p++;
            }

            if (digits == 0)
                return false;

            double denom = Pow10Minus1[digits];
            double norm = rawVal / denom;
            if (norm < 0.0) norm = 0.0;
            else if (norm > 1.0) norm = 1.0;
            normalizedValue = (float)norm;

            // Optional 'I' (interval ms) or 'S' (speed) modifier
            if (p < end)
            {
                byte modChar = buf[p];
                if (modChar == (byte)'I' || modChar == (byte)'i')
                    modifierType = (byte)'I';
                else if (modChar == (byte)'S' || modChar == (byte)'s')
                    modifierType = (byte)'S';
                else
                    return false; // Unexpected trailing garbage in token

                p++;
                int modVal = 0;
                int modDigits = 0;
                while (p < end && buf[p] >= (byte)'0' && buf[p] <= (byte)'9')
                {
                    if (modDigits < 9)
                    {
                        modVal = modVal * 10 + (buf[p] - (byte)'0');
                        modDigits++;
                    }
                    p++;
                }

                if (modDigits == 0 || p != end)
                    return false;

                modifierValue = modVal;
            }

            return true;
        }

        private static float EvaluateTransition(ref AxisTransition tr, double timeSec)
        {
            double span = tr.EndTimeSec - tr.StartTimeSec;
            if (span <= 1e-7)
                return tr.EndValue;

            if (timeSec <= tr.StartTimeSec)
                return tr.StartValue;
            if (timeSec >= tr.EndTimeSec)
                return tr.EndValue;

            float t = (float)((timeSec - tr.StartTimeSec) / span);
            return tr.StartValue + (tr.EndValue - tr.StartValue) * t;
        }

        private static bool IsAsciiWhitespace(byte b)
        {
            return b == (byte)' ' || b == (byte)'\t' || b == (byte)'\r' || b == (byte)'\n';
        }

        public static double GetMonotonicSeconds()
        {
            return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        }
    }
}
