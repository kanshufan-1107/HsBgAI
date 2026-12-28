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
        /// 最近一次被判定为“暂封类”的战网错误码（0 表示没有）。
        /// OnFatalBnetError 里命中 ERROR_DENIED / ERROR_GAME_ACCOUNT_SUSPENDED / ERROR_GAME_ACCOUNT_BANNED
        /// 时记下，PatchAddFatal 据此判断，不再依赖中文文案匹配。
        /// </summary>
        private static BattleNetErrors _lastBanError;

        /// <summary>错误码是否属于“暂封类”（拒登 / 游戏账号暂停 / 游戏账号永封）</summary>
        private static bool IsBanError(BattleNetErrors error)
        {
            return error == BattleNetErrors.ERROR_GAME_ACCOUNT_SUSPENDED
                || error == BattleNetErrors.ERROR_GAME_ACCOUNT_BANNED
                || error == BattleNetErrors.ERROR_DENIED;
        }

        /// <summary>
        /// 添加账号暂封错误（错误码优先，文案兜底）
        /// </summary>
        /// <param name="parms"></param>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Error), nameof(Error.AddFatal), new Type[] { typeof(ErrorParams) })]
        public static void PatchAddFatal(ref ErrorParams parms)
        {
            try
            {
                // 1) 错误码优先：OnFatalBnetError 已经判定为暂封类（含 ERROR_DENIED 这类不显示“暂封”文案的情况），
                //    这里直接认；即使文案被改、英文/繁体客户端也一样能命中。
                var codeBan = _lastBanError != 0 && IsBanError(_lastBanError);
                var code = _lastBanError;
                _lastBanError = 0;
                if (codeBan)
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"AddFatal ## 按错误码判定暂封 => {code}");
                    MarkTemporarilyClosed("AddFatal:" + code);
                    return;
                }

                if (string.IsNullOrEmpty(parms?.m_message)) return;

                // 2) 文案兜底：没有经过 OnFatalBnetError 的暂封/永封提示（例如其它路径直接 AddFatal）。
                //    文案是 GameStrings.Format 过的本地化文本，不是资源键。
                var msg = parms.m_message;
                if (msg.Contains("你的账号已被暂封") || msg.Contains("你的账号已被永封") || msg.Contains("你的账号已被永久封禁"))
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
        /// 战网致命错误：把拒登/游戏账号暂停/游戏账号永封统一按“暂封”处理。
        /// 这几种错误都会导致该账号无法继续挂机，统一置暂封标志、写盘并退出，由中控停号并推送。
        /// </summary>
        [HarmonyPostfix]
        [HarmonyPatch(typeof(Network), "OnFatalBnetError")]
        public static void PatchOnFatalBnetError(BnetErrorInfo info)
        {
            try
            {
                if (info == null) return;
                var error = info.GetError();
                if (!IsBanError(error)) return;

                LogPrintUtils.Info(Utils.GetCallingMethod(), $"OnFatalBnetError ## 暂封类错误 => {error}");
                // 记下错误码供紧接着的 Error.AddFatal 使用（OnFatalBnetError 里 ERROR_DENIED 等会走
                // ShowConnectionFailureError -> Error.AddFatal）。
                _lastBanError = error;
                MarkTemporarilyClosed("OnFatalBnetError:" + error);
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