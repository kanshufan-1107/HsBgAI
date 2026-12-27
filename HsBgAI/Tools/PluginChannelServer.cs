using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using HsBgAI.Ai;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HsBgAI.Tools
{
    /// <summary>
    /// 中控（HsBot）与插件之间的实时双向通道（本地回环 TCP 长连接，按账号独立端口）：
    /// - 插件作为服务端监听 127.0.0.1:端口（默认 42000 + hsunitid % 1800，可用启动参数 --aiport 指定），
    ///   端口被占用时顺延；实际端口写入 Status JSON 的 AIPort 字段与 Port-{hsunitid}.txt 供中控发现。
    /// - 中控连接后，插件每 3 秒推送一次 status 心跳，状态/卡死计数/暂停等变化立即推送；
    /// - 中控下发的命令通过长连接即时到达（不等 0.5 秒文件轮询），执行后在 Unity 主线程回 ack 和最新 status。
    /// 文件通道（Command/Status/Monitor JSON）保持原样，作为通道不可用或旧版中控的降级方案。
    /// 协议：每行一个 JSON（UTF-8，\n 分隔）。
    ///   中控 → 插件：{"t":"hello","role":"controller","v":1,"unit":"..."}
    ///                {"t":"cmd","id":1234567890000,"name":"ResetStats","args":{}}
    ///   插件 → 中控：{"t":"status", ...与 Status 文件相同的字段..., "ts":1234567890000}
    ///                {"t":"ack","id":1234567890000,"name":"ResetStats","ok":true,"msg":"..."}
    /// </summary>
    public static class PluginChannelServer
    {
        private const string LogTag = "HsBgAI.Tools.PluginChannelServer";
        private const double StatusIntervalSeconds = 3;
        private const double StatusCheckIntervalSeconds = 0.25;

        private sealed class ChannelCommand
        {
            public long Id;
            public string Name = "";
            public JObject Args = new JObject();
        }

        /// <summary>当前实际监听端口；未启动时为 0</summary>
        public static int Port { get; private set; }

        private static TcpListener _listener;
        private static Thread _acceptThread;
        private static TcpClient _client;
        private static StreamWriter _writer;
        private static Thread _readerThread;
        private static readonly object _sendLock = new object();
        private static readonly ConcurrentQueue<ChannelCommand> _incoming = new ConcurrentQueue<ChannelCommand>();
        private static volatile bool _running;
        private static volatile bool _clientReady;
        private static volatile bool _needsInitialStatus;
        private static DateTime _nextStatusCheckUtc = DateTime.MinValue;
        private static DateTime _lastStatusSentUtc = DateTime.MinValue;
        private static string _lastStatusBodyJson = "";
        private static bool _sendFailedLogged;

        /// <summary>默认端口：与 HsBot 侧 PluginChannelService.DefaultPort 保持一致</summary>
        public static int DefaultPort(string hsunitid)
        {
            if (long.TryParse(hsunitid, out var v))
                return 42000 + (int)(Math.Abs(v) % 1800);
            return 43123;
        }

        public static void Start()
        {
            if (_running) return;
            try
            {
                var desired = DefaultPort(HsBgAI.hsUnitID);
                try
                {
                    if (ArguUtils.Instance.Exists("aiport"))
                    {
                        var arg = ArguUtils.Instance.Single("aiport");
                        if (int.TryParse(arg, out var argPort) && argPort > 1024 && argPort < 65535)
                            desired = argPort;
                    }
                }
                catch { }

                TcpListener listener = null;
                var bound = 0;
                for (var i = 0; i < 10; i++)
                {
                    var candidate = desired + i;
                    if (candidate >= 65535) break;
                    try
                    {
                        var l = new TcpListener(IPAddress.Loopback, candidate);
                        l.Start();
                        listener = l;
                        bound = candidate;
                        break;
                    }
                    catch
                    {
                        // 端口被占用，尝试下一个
                    }
                }
                if (listener == null)
                {
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"实时通道启动失败：端口 {desired}~{desired + 9} 均被占用，降级为文件通道");
                    return;
                }

                Port = bound;
                _listener = listener;
                _running = true;
                _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "HsBgAI.Channel.Accept" };
                _acceptThread.Start();
                LogPrintUtils.Info(LogTag.PadRight(40), $"实时通道已监听 127.0.0.1:{Port}");
                WritePortFile();
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(LogTag.PadRight(40), $"实时通道启动失败：{ex.Message}");
            }
        }

        public static void Stop()
        {
            _running = false;
            _clientReady = false;
            try { _listener?.Stop(); } catch { }
            _listener = null;
            lock (_sendLock)
            {
                try { _writer?.Dispose(); } catch { }
                try { _client?.Close(); } catch { }
                _client = null;
                _writer = null;
            }
            Port = 0;
        }

        /// <summary>由 HsBgAI.Update 每帧调用（Unity 主线程）：执行已收到的命令、推送状态。</summary>
        public static void Update()
        {
            if (!_running) return;
            try
            {
                // 1) 在主线程执行中控命令并回 ack
                var processed = 0;
                while (processed < 20 && _incoming.TryDequeue(out var cmd))
                {
                    processed++;
                    PluginCommandService.ExecuteFromChannel(cmd.Id, cmd.Name, cmd.Args, out var ok, out var message);
                    var ack = new JObject
                    {
                        { "t", "ack" },
                        { "id", cmd.Id },
                        { "name", cmd.Name ?? "" },
                        { "ok", ok },
                        { "msg", message ?? "" }
                    };
                    SendLine(ack.ToString(Formatting.None));
                    _needsInitialStatus = true;
                }

                if (!_clientReady) return;

                // 2) 推送 status：变化立即推，否则 3 秒心跳
                var now = DateTime.UtcNow;
                if (!_needsInitialStatus && now < _nextStatusCheckUtc) return;
                _nextStatusCheckUtc = now.AddSeconds(StatusCheckIntervalSeconds);

                var payload = PluginStatusService.BuildPayload();
                var bodyJson = payload.ToString(Formatting.None);
                var sinceLast = (now - _lastStatusSentUtc).TotalSeconds;
                if (!_needsInitialStatus && bodyJson == _lastStatusBodyJson && sinceLast < StatusIntervalSeconds)
                    return;

                payload["t"] = "status";
                payload["ts"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (SendLine(payload.ToString(Formatting.None)))
                {
                    _lastStatusBodyJson = bodyJson;
                    _lastStatusSentUtc = now;
                    _needsInitialStatus = false;
                }
            }
            catch (Exception ex)
            {
                if (!_sendFailedLogged)
                {
                    _sendFailedLogged = true;
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"实时通道处理失败：{ex.Message}");
                }
            }
        }

        private static void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    var client = _listener.AcceptTcpClient();
                    client.NoDelay = true;
                    lock (_sendLock)
                    {
                        try { _writer?.Dispose(); } catch { }
                        try { _client?.Close(); } catch { }
                        _client = client;
                        _writer = new StreamWriter(client.GetStream(), new UTF8Encoding(false))
                        {
                            AutoFlush = true,
                            NewLine = "\n"
                        };
                        _clientReady = true;
                        _needsInitialStatus = true;
                        _lastStatusBodyJson = "";
                    }
                    _readerThread = new Thread(() => ReadLoop(client)) { IsBackground = true, Name = "HsBgAI.Channel.Read" };
                    _readerThread.Start();
                    LogPrintUtils.Info(LogTag.PadRight(40), "中控已连接实时通道");
                }
                catch (SocketException)
                {
                    if (!_running) break;
                    Thread.Sleep(200);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!_running) break;
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"接收实时通道连接失败：{ex.Message}");
                    Thread.Sleep(500);
                }
            }
        }

        private static void ReadLoop(TcpClient client)
        {
            try
            {
                using (var reader = new StreamReader(client.GetStream(), Encoding.UTF8))
                {
                    string line;
                    while (_running && (line = reader.ReadLine()) != null)
                    {
                        if (string.IsNullOrWhiteSpace(line)) continue;
                        JObject obj;
                        try { obj = JObject.Parse(line); }
                        catch { continue; }
                        var t = (string)obj["t"] ?? "";
                        if (t == "cmd")
                        {
                            var cmd = new ChannelCommand
                            {
                                Id = obj["id"]?.ToObject<long>() ?? 0,
                                Name = ((string)obj["name"] ?? "").Trim(),
                                Args = (obj["args"] as JObject) ?? new JObject()
                            };
                            if (cmd.Id > 0 && cmd.Name.Length > 0)
                                _incoming.Enqueue(cmd);
                        }
                        // hello 仅用于握手，实际信息由插件主动推送 status
                    }
                }
            }
            catch
            {
                // 连接断开或插件卸载
            }
            finally
            {
                OnClientClosed(client);
            }
        }

        private static void OnClientClosed(TcpClient client)
        {
            var wasCurrent = false;
            lock (_sendLock)
            {
                if (ReferenceEquals(_client, client))
                {
                    wasCurrent = true;
                    try { _writer?.Dispose(); } catch { }
                    try { _client?.Close(); } catch { }
                    _client = null;
                    _writer = null;
                    _clientReady = false;
                    _needsInitialStatus = false;
                    _lastStatusBodyJson = "";
                }
            }
            if (wasCurrent)
                LogPrintUtils.Info(LogTag.PadRight(40), "中控实时通道已断开");
        }

        private static bool SendLine(string line)
        {
            lock (_sendLock)
            {
                if (_client == null || _writer == null)
                    return false;
                try
                {
                    _writer.WriteLine(line);
                    return true;
                }
                catch
                {
                    try { _writer.Dispose(); } catch { }
                    try { _client.Close(); } catch { }
                    _client = null;
                    _writer = null;
                    _clientReady = false;
                    return false;
                }
            }
        }

        private static void WritePortFile()
        {
            try
            {
                if (string.IsNullOrEmpty(HsBgAI.pluginMainPath)) return;
                if (!Directory.Exists(HsBgAI.pluginMainPath))
                    Directory.CreateDirectory(HsBgAI.pluginMainPath);
                var path = Path.Combine(HsBgAI.pluginMainPath, $"Port{HsBgAI.monitorSuffix}.txt");
                Utils.WriteTextAtomic(path, Port.ToString());
            }
            catch
            {
                // 端口文件仅用于中控发现端口，写失败不影响 Status 中的 AIPort
            }
        }
    }
}
