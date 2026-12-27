using System.Text;
using BepInEx;
using BepInEx.Configuration;

namespace HsBgAI
{
    public class PluginConfig
    {
        /// <summary>
        /// 是否启用插件
        /// </summary>
        public static ConfigEntry<bool> enablePlugin;
        /// <summary>
        /// 是否启用自动运行
        /// </summary>
        public static ConfigEntry<bool> enableAutoRun;
        /// <summary>
        /// 前四摆烂
        /// </summary>
        public static ConfigEntry<bool> lazzyAfterTop4;
        /// <summary>
        /// 是否启用自动领取奖励
        /// </summary>
        public static ConfigEntry<bool> enableClaimReward;
        /// <summary>
        /// 维持分段，-1表示不维持
        /// </summary>
        public static ConfigEntry<int> battlegroundsLevelCap;

        /// <summary>
        /// 设置绑定
        /// </summary>
        /// <param name="config"></param>
        public static void ConfigBind(ConfigFile config)
        {
            enablePlugin = config.Bind($"{PluginInfo.PLUGIN_GUID}配置", "EnablePlugin", true, "是否启用插件");
            enableAutoRun = config.Bind($"{PluginInfo.PLUGIN_GUID}配置", "EnableAutoRun", false, "是否启用自动运行");
            lazzyAfterTop4 = config.Bind($"战旗配置", "LazzyAfterTop4", false, "前四摆烂");
            enableClaimReward = config.Bind($"{PluginInfo.PLUGIN_GUID}配置", "EnableClaimReward", false, "是否启用自动领取奖励");
            battlegroundsLevelCap = config.Bind($"战旗配置", "BattlegroundsLevelCap", -1, "维持分段");
        }

        /// <summary>
        /// 热重载配置：由 HsBot 写入 cfg 后发 ReloadConfig 命令触发，读取
        /// {炉石目录}\BepInEx\config\{hsunitid}\HsBgAI.cfg（无 hsunitid 时为默认路径），
        /// 只更新运行时可动态生效的项（EnableAutoRun / LazzyAfterTop4 / EnableClaimReward / BattlegroundsLevelCap）。
        /// EnablePlugin 涉及补丁加载，必须重启游戏才能生效，这里不热更新。
        /// </summary>
        public static bool ReloadFromDisk(out string error)
        {
            error = null;
            try
            {
                var suffix = string.IsNullOrEmpty(HsBgAI.hsUnitID) ? "" : HsBgAI.hsUnitID;
                var path = suffix.Length == 0
                    ? Path.Combine(Paths.ConfigPath, PluginInfo.PLUGIN_GUID + ".cfg")
                    : Path.Combine(Paths.ConfigPath, suffix, PluginInfo.PLUGIN_GUID + ".cfg");
                if (!File.Exists(path))
                {
                    error = $"配置文件不存在：{path}";
                    return false;
                }

                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";") || line.StartsWith("["))
                        continue;
                    var idx = line.IndexOf('=');
                    if (idx <= 0) continue;
                    values[line.Substring(0, idx).Trim()] = line.Substring(idx + 1).Trim();
                }

                if (values.TryGetValue("EnableAutoRun", out var autoRun) && bool.TryParse(autoRun, out var autoRunVal))
                    enableAutoRun.Value = autoRunVal;
                if (values.TryGetValue("LazzyAfterTop4", out var lazzy) && bool.TryParse(lazzy, out var lazzyVal))
                    lazzyAfterTop4.Value = lazzyVal;
                if (values.TryGetValue("EnableClaimReward", out var claim) && bool.TryParse(claim, out var claimVal))
                    enableClaimReward.Value = claimVal;
                if (values.TryGetValue("BattlegroundsLevelCap", out var cap) && int.TryParse(cap, out var capVal))
                    battlegroundsLevelCap.Value = capVal;

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
