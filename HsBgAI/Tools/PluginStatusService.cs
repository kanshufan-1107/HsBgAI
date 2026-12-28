using System.Diagnostics;
using HsBgAI.Ai;
using HsBgAI.Mapping;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HsBgAI.Tools
{
    /// <summary>
    /// 账号专属状态文件 BepInEx\HsAI\Status-{hsunitid}.json：
    /// 每 5 秒心跳一次，状态/卡死/暂停/命令确认变化时立即写入，供中控做健康检查与异常诊断。
    /// 每账号独立文件，不像 BepInEx\LogOutput.log 会被多开实例共享/轮转。
    /// </summary>
    public static class PluginStatusService
    {
        private const double HeartbeatSeconds = 5;
        private const string LogTag = "HsBgAI.Tools.PluginStatusService";
        private static DateTime _nextHeartbeatUtc = DateTime.MinValue;
        private static DateTime _nextCheckUtc = DateTime.MinValue;
        private static string _startedAt = "";
        private static bool _writeFailedLogged;
        private static bool _lastPaused;
        private static bool _lastRunning;
        private static string _lastState = null;
        private static int _lastStuck;
        private static string _lastError = null;
        private static long _lastAck;
        private static string _lastCommand = null;

        public static string StatusFilePath =>
            Path.Combine(HsBgAI.pluginMainPath, $"Status{HsBgAI.monitorSuffix}.json");

        /// <summary>由 HsBgAI.Update 每帧调用：状态变化立即写，否则最多每 5 秒心跳一次。</summary>
        public static void Update()
        {
            try
            {
                var now = DateTime.UtcNow;
                // 每帧只做轻量检查（每 0.25 秒最多比对一次字段，避免每帧反射/分配）
                if (now < _nextCheckUtc) return;
                _nextCheckUtc = now.AddMilliseconds(250);

                var mp = MainProcess.Instance;
                var gi = mp.gameInfo;
                var changed = HsBgAI.paused != _lastPaused
                    || mp.Running != _lastRunning
                    || gi.StuckCount != _lastStuck
                    || gi.CommandAckSeq != _lastAck
                    || !string.Equals(gi.State, _lastState)
                    || !string.Equals(gi.LastError, _lastError)
                    || !string.Equals(gi.LastCommand, _lastCommand);
                if (!changed && now < _nextHeartbeatUtc) return;
                if (!WriteNow(mp, gi)) return;

                _lastPaused = HsBgAI.paused;
                _lastRunning = mp.Running;
                _lastState = gi.State;
                _lastStuck = gi.StuckCount;
                _lastError = gi.LastError;
                _lastAck = gi.CommandAckSeq;
                _lastCommand = gi.LastCommand;
                _nextHeartbeatUtc = now.AddSeconds(HeartbeatSeconds);
            }
            catch (Exception ex)
            {
                if (!_writeFailedLogged)
                {
                    _writeFailedLogged = true;
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"写状态文件失败：{ex.Message}");
                }
            }
        }

        /// <summary>
        /// 立即写一次状态文件（不依赖 Update 的每帧检查与心跳节流），
        /// 用于暂封/更新等退出路径，确保中控立刻从 Status 读到标志。
        /// 只能在 Unity 主线程调用。
        /// </summary>
        public static void ForceWrite()
        {
            try
            {
                var mp = MainProcess.Instance;
                WriteNow(mp, mp.gameInfo);
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(LogTag.PadRight(40), $"写状态文件失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 组装状态 JSON（Status 文件与实时通道共用同一份字段）。
        /// 只能在 Unity 主线程调用（读取 MainProcess.Instance 与游戏字段）。
        /// </summary>
        public static JObject BuildPayload()
        {
            if (string.IsNullOrEmpty(_startedAt))
                _startedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            int pid = 0;
            try { pid = Process.GetCurrentProcess().Id; } catch { }
            var mp = MainProcess.Instance;
            var gi = mp.gameInfo;

            return new JObject
            {
                { "ProcessId", pid },
                { "PluginVersion", PluginInfo.PLUGIN_VERSION },
                { "StartedAt", _startedAt },
                { "HeartbeatAt", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") },
                { "HeartbeatUnixMs", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
                { "Running", mp.Running },
                { "Paused", HsBgAI.paused },
                { "State", gi.State ?? "" },
                { "LastProgressAt", gi.LastProgressAt ?? "" },
                { "StuckCount", gi.StuckCount },
                { "LastError", gi.LastError ?? "" },
                { "CommandAckSeq", gi.CommandAckSeq },
                { "LastCommand", gi.LastCommand ?? "" },
                { "AIPort", PluginChannelServer.Port },
                { "UpdateRequired", HsBgAI.updateRequired },
                { "TemporarilyClosed", HsBgAI.temporarilyClosed }
            };
        }

        private static bool WriteNow(MainProcess mp, GameInfo gi)
        {
            var payload = BuildPayload();
            var ok = Utils.WriteTextAtomic(StatusFilePath, payload.ToString(Formatting.Indented));
            if (!ok && !_writeFailedLogged)
            {
                _writeFailedLogged = true;
                LogPrintUtils.Warning(LogTag.PadRight(40), $"写入状态文件失败：{StatusFilePath}");
            }
            return ok;
        }
    }
}
