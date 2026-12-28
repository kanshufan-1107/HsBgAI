using Blizzard.GameService.SDK.Client.Integration;
using HarmonyLib;
using HsBgAI.Ai;
using HsBgAI.Tools;

namespace HsBgAI.Patchers
{
    public class MainHubPatcher
    {
        /// <summary>
        /// 显示介绍弹窗
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(LoginManager), "ShowIntroPopups")]
        public static void PatchShowIntroPopups()
        {
            HsBgAI.loginCompleted = true;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"ShowIntroPopups ## loginCompleted => {HsBgAI.loginCompleted}");
        }

        /// <summary>
        /// 重连到游戏
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ReconnectMgr), "StartReconnectingToGame")]
        public static void PatchStartReconnectingToGame()
        {
            HsBgAI.loginCompleted = true;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"StartReconnectingToGame ## loginCompleted => {HsBgAI.loginCompleted}");
        }

        /// <summary>
        /// 连接超时
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(ReconnectMgr), "OnGameReconnectTimeout")]
        public static void PatchOnGameReconnectTimeout()
        {
            HsBgAI.loginCompleted = true;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"OnGameReconnectTimeout ## loginCompleted => {HsBgAI.loginCompleted}");
        }

        /// <summary>
        /// 炉石不可用
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(NetCache), "OnHearthstoneUnavailable")]
        public static void PatchOnHearthstoneUnavailable()
        {
            HsBgAI.loginCompleted = true;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"OnHearthstoneUnavailable ## loginCompleted => {HsBgAI.loginCompleted}");
        }

        /// <summary>
        /// 添加账号暂封错误（文案判定，出现一次即按暂封处理）
        /// </summary>
        /// <param name="parms"></param>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Error), nameof(Error.AddFatal), new Type[] { typeof(ErrorParams) })]
        public static void PatchAddFatal(ref ErrorParams parms)
        {
            try
            {
                if (string.IsNullOrEmpty(parms?.m_message)) return;

                // 文案是 GameStrings.Format 过的本地化文本，不是资源键。
                var msg = parms.m_message;
                if (msg.Contains("你的账号已被暂封") || msg.Contains("你的账号已被永封") || msg.Contains("你的账号已被永久封禁")
                    || msg.Contains("无法通过暴雪战网服务进行登录"))
                {
                    MarkTemporarilyClosed("AddFatal:message");
                }
            }
            catch (Exception ex)
            {
                LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
            }
        }

        /// <summary>
        /// 标记账号暂封并退出：写 Monitor + Status，退出放到后台避免阻塞。
        /// </summary>
        private static void MarkTemporarilyClosed(string source)
        {
            if (HsBgAI.temporarilyClosed) return;

            HsBgAI.temporarilyClosed = true;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"{source} ## temporarilyClosed => {HsBgAI.temporarilyClosed}");

            // 立刻把标志写回 Monitor 与 Status：退出路径里的 SaveGameInfoSync / SaveErrorJsonData 会用
            // 内存里的 gameInfo，如果这里不同步，退出时会把 true 用旧值 false 覆盖回去。
            Utils.SaveErrorJsonData();

            var mp = MainProcess.Instance;
            if (mp != null)
            {
                mp.gameInfo.TemporarilyClosed = true;
                mp.SaveGameInfoSync();
            }
            // 立刻刷一次 Status 文件：中控每 2 秒检查 Status/Monitor 的 TemporarilyClosed，
            // 不依赖 5 秒心跳，避免退出窗口内读不到。
            PluginStatusService.ForceWrite();

            // 延迟退出放到后台线程，避免阻塞主线程（这段时间游戏仍可正常显示提示）
            Utils.QuitAfter(11451, 114514);
        }
    }
}