using System.Diagnostics;
using Hearthstone.UI;
using HsBgAI.Ai;
using Newtonsoft.Json.Linq;

namespace HsBgAI.Tools
{
    /// <summary>
    /// 中控（HsBot）与插件之间的命令通道：
    /// HsBot 写 BepInEx\HsAI\Command-{hsunitid}.json（Commands 数组，每条带递增 Seq），
    /// 插件每 0.5 秒轮询一次，执行完把最后处理的 Seq 写回 Monitor JSON 的 CommandAckSeq。
    /// 插件是 Monitor JSON 的唯一写入方，避免中控直接改 Monitor 与插件保存互相覆盖。
    /// </summary>
    public static class PluginCommandService
    {
        private const double PollIntervalSeconds = 0.5;
        private const string LogTag = "HsBgAI.Tools.PluginCommandService";
        private static DateTime _lastPollUtc = DateTime.MinValue;
        private static bool _initialized;
        private static long _lastSeq;
        private static long _processStartMs;

        private static string CommandFilePath =>
            Path.Combine(HsBgAI.pluginMainPath, $"Command{HsBgAI.monitorSuffix}.json");

        /// <summary>
        /// 由 HsBgAI.Update 每帧调用，内部按 0.5 秒节流。
        /// </summary>
        public static void Poll()
        {
            try
            {
                var now = DateTime.UtcNow;
                if (_initialized && (now - _lastPollUtc).TotalSeconds < PollIntervalSeconds) return;
                _lastPollUtc = now;
                if (!_initialized) Initialize();

                var path = CommandFilePath;
                if (!File.Exists(path)) return;

                string text;
                try { text = Utils.ReadAllTextShared(path); }
                catch { return; }
                if (string.IsNullOrWhiteSpace(text)) return;

                JObject obj;
                try { obj = JObject.Parse(text); }
                catch { return; }
                var commands = obj["Commands"] as JArray;
                if (commands == null || commands.Count == 0) return;

                var processed = 0;
                var maxSeq = _lastSeq;
                var executed = new List<string>();
                foreach (var item in commands)
                {
                    var cmd = item as JObject;
                    if (cmd == null) continue;
                    // 新版炉石自带的 Newtonsoft.Json 精简版没有 LINQ 扩展 Value<T>()，用 JToken.ToObject<T>()
                    var seq = cmd["Seq"]?.ToObject<long>() ?? 0;
                    if (seq <= _lastSeq) continue;
                    if (processed >= 20) break;

                    var name = ((string)cmd["Name"] ?? "").Trim();
                    var args = cmd["Args"] as JObject;
                    if (seq > maxSeq) maxSeq = seq;
                    Execute(name, args, out _);
                    executed.Add(name);
                    processed++;
                }
                if (processed == 0) return;

                _lastSeq = maxSeq;
                var mp = MainProcess.Instance;
                mp.gameInfo.CommandAckSeq = _lastSeq;
                mp.gameInfo.LastCommand = string.Join(",", executed);
                mp.RefreshMonitorDiagnostics(false);
                mp.SaveGameInfoSync();
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(LogTag.PadRight(40), $"处理插件命令失败：{ex.Message}");
            }
        }

        private static void Initialize()
        {
            _initialized = true;
            try
            {
                var startLocal = Process.GetCurrentProcess().StartTime;
                _processStartMs = new DateTimeOffset(startLocal).ToUnixTimeMilliseconds();
            }
            catch
            {
                _processStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            long ackSeq = 0;
            try { ackSeq = MainProcess.Instance.gameInfo.CommandAckSeq; } catch { }
            // 进程启动前写入的旧命令（上一局残留）一律不执行；只接受本进程启动后下发的命令
            _lastSeq = Math.Max(ackSeq, _processStartMs - 1);
        }

        /// <summary>
        /// 实时通道（PluginChannelServer）收到命令后，在 Unity 主线程调用：
        /// 按 Seq 去重后执行，更新 CommandAckSeq / LastCommand 并保存 Monitor，返回执行结果供回 ack。
        /// </summary>
        public static bool ExecuteFromChannel(long seq, string name, JObject args, out bool ok, out string message)
        {
            message = "";
            ok = false;
            try
            {
                if (!_initialized) Initialize();
                if (seq <= 0)
                {
                    message = "无效的命令序号";
                    return false;
                }
                if (seq <= _lastSeq)
                {
                    ok = true;
                    message = "重复或过期的命令，已忽略";
                    return true;
                }
                _lastSeq = seq;
                ok = Execute(name, args, out message);
                var mp = MainProcess.Instance;
                mp.gameInfo.CommandAckSeq = seq;
                mp.gameInfo.LastCommand = name;
                mp.RefreshMonitorDiagnostics(false);
                mp.SaveGameInfoSync();
                return ok;
            }
            catch (Exception ex)
            {
                message = $"执行命令失败：{ex.Message}";
                LogPrintUtils.Warning(LogTag.PadRight(40), message);
                return false;
            }
        }

        private static bool Execute(string name, JObject args, out string message)
        {
            message = "";
            switch (name.ToLowerInvariant())
            {
                case "reloadconfig":
                    if (PluginConfig.ReloadFromDisk(out var err))
                    {
                        LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：重载配置成功");
                        message = "重载配置成功";
                        return true;
                    }
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"收到中控命令：重载配置失败：{err}");
                    message = $"重载配置失败：{err}";
                    return false;
                case "pause":
                    HsBgAI.Instance?.PauseByCommand();
                    message = "已暂停挂机";
                    return true;
                case "resume":
                    HsBgAI.Instance?.ResumeByCommand();
                    message = "已恢复挂机";
                    return true;
                case "resetstats":
                    ResetStats();
                    message = "累计挂机信息已重置";
                    return true;
                case "concedenow":
                    ConcedeNow();
                    message = "已执行立即投降";
                    return true;
                case "clearupdaterequired":
                    HsBgAI.updateRequired = false;
                    MainProcess.Instance.gameInfo.UpdateRequired = false;
                    LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：清除更新标志");
                    message = "已清除更新标志";
                    return true;
                case "cleartemporarilyclosed":
                    HsBgAI.temporarilyClosed = false;
                    MainProcess.Instance.gameInfo.TemporarilyClosed = false;
                    LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：清除暂封标志");
                    message = "已清除暂封标志";
                    return true;
                case "requestdump":
                    LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：保存诊断快照（保存 Monitor JSON）");
                    message = "已保存诊断快照";
                    return true;
                default:
                    LogPrintUtils.Warning(LogTag.PadRight(40), $"收到未知命令：{name}");
                    message = $"未知命令：{name}";
                    return false;
            }
        }

        private static void ResetStats()
        {
            try
            {
                var mp = MainProcess.Instance;
                mp.gameInfo.AllGetXp = 0;
                mp.gameInfo.AllRunTime = 0;
                LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：累计挂机信息已重置");
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(LogTag.PadRight(40), $"重置累计挂机信息失败：{ex.Message}");
            }
        }

        private static void ConcedeNow()
        {
            try
            {
                var gs = GameState.Get();
                if (gs == null || !GameInfoUtils.IsPlaying)
                {
                    LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：立即投降被跳过（当前不在对局中）");
                    return;
                }
                if (gs.IsGameOverNowOrPending() || gs.WasConcedeRequested())
                {
                    LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：立即投降被跳过（对局已结束或已请求投降）");
                    return;
                }
                gs.Concede();
                LogPrintUtils.Info(LogTag.PadRight(40), "收到中控命令：立即投降");
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(LogTag.PadRight(40), $"立即投降失败：{ex.Message}");
            }
        }
    }
}
