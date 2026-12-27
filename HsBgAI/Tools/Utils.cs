using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using BepInEx.Logging;
using Hearthstone.Progression;
using HsBgAI.Ai;
using HsBgAI.Enums;
using HsBgAI.Mapping;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Assets.Global;

namespace HsBgAI.Tools
{
    public class Utils
    {
        /// <summary>
        /// 新版炉石自带的 Newtonsoft.Json 是精简版，缺少 SerializeObject(object, Formatting) 重载，
        /// 统一改用仍保留的 SerializeObject(object, JsonSerializerSettings) 并在这里固定缩进格式。
        /// </summary>
        public static readonly JsonSerializerSettings IndentedJsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented
        };

        /// <summary>Application.Quit 之后等待多久再强制结束进程（毫秒）</summary>
        private const int ForceKillDelayMs = 2500;

        /// <summary>
        /// 缓存 LogSource，避免每次日志调用都 Create/Remove（高频调用的性能优化）
        /// </summary>
        private static ManualLogSource _logSource;

        /// <summary>
        /// 在主程序日志文件中打印本插件日志
        /// </summary>
        /// <param name="level"></param>
        /// <param name="message"></param>
        public static void MyLogger(LogLevel level, object message)
        {
            _logSource ??= BepInEx.Logging.Logger.CreateLogSource(PluginInfo.PLUGIN_GUID);
            _logSource.Log(level, message);
        }

        /// <summary>
        /// 获取调用方法的名称。
        /// 由编译期注入的 CallerMemberName/CallerFilePath 直接得到「类名.方法名」，
        /// 避免原先每次日志都 new StackTrace() 走栈的高昂开销（高频调用的性能优化）。
        /// </summary>
        /// <returns></returns>
        public static string GetCallingMethod([CallerMemberName] string memberName = "", [CallerFilePath] string filePath = "")
        {
            var className = string.IsNullOrEmpty(filePath) ? "" : Path.GetFileNameWithoutExtension(filePath);
            var callingMethod = string.IsNullOrEmpty(className) ? memberName : $"{className}.{memberName}";
            if (string.IsNullOrEmpty(callingMethod))
            {
                return "UnknownMethod".PadRight(40);
            }
            return callingMethod.Length > 40 ? callingMethod.Substring(0, 40) : callingMethod.PadRight(40);
        }

        /// <summary>
        /// Monitor JSON 的写锁。SaveGameInfoAsync 在后台线程写、SaveErrorJsonData / FatalError
        /// 在主线程写，必须共用同一把锁，否则后写入者会覆盖前者的字段。
        /// </summary>
        internal static readonly object MonitorJsonLock = new object();

        /// <summary>
        /// 共享读取文本：允许写方同时打开/替换文件（HsBot 中控会持续读取 Monitor*.json）。
        /// </summary>
        internal static string ReadAllTextShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        /// <summary>
        /// 原子写入文本：先写同目录 .tmp，再用 File.Replace/Move 替换目标。
        /// 目标文件可能正被 HsBot 读取，而 Windows 上读句柄未共享删除时
        /// File.Delete/Move/Replace 会抛 IOException（日志中的 "being used by another process"），
        /// 因此失败后短暂重试。重试仍失败只记一条警告，保留 .tmp 供下次覆盖。
        /// </summary>
        internal static bool WriteTextAtomic(string path, string content, int retries = 5, int retryDelayMs = 100)
        {
            string tmp = path + ".tmp";
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(tmp, content, new UTF8Encoding(false));

                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (File.Exists(path))
                            File.Replace(tmp, path, null);   // 原子替换，不再先 Delete
                        else
                            File.Move(tmp, path);
                        return true;
                    }
                    catch (IOException) when (attempt < retries)
                    {
                        Thread.Sleep(retryDelayMs);
                    }
                    catch (UnauthorizedAccessException) when (attempt < retries)
                    {
                        Thread.Sleep(retryDelayMs);
                    }
                }
            }
            catch (Exception ex)
            {
                MyLogger(LogLevel.Warning, $"写入 {Path.GetFileName(path)} 失败：{ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 保存错误监控信息
        /// </summary>
        public static void SaveErrorJsonData()
        {
            var jsonFile = Path.Combine(HsBgAI.pluginMainPath, $"Monitor{HsBgAI.monitorSuffix}.json");
            try
            {
                if (!Directory.Exists(HsBgAI.pluginMainPath)) Directory.CreateDirectory(HsBgAI.pluginMainPath);

                // 与 MainProcess.SaveGameInfoAsync 共用锁：先读旧统计字段，再合并错误标志，
                // 避免“读 → 删 → 写”期间被后台保存覆盖（或反过来覆盖后台保存的统计）。
                lock (MonitorJsonLock)
                {
                    GameInfo gameInfo;
                    if (File.Exists(jsonFile))
                    {
                        string jsonStr = ReadAllTextShared(jsonFile);
                        // 兼容过渡版本把任务存成字符串的 Monitor 文件，避免反序列化失败导致错误标志写不进去
                        var jsonObj = JObject.Parse(jsonStr);
                        foreach (var key in new[] { "DailyQuests", "WeeklyQuests", "JourneyQuests" })
                        {
                            if (jsonObj[key] != null && jsonObj[key].Type != JTokenType.Array)
                                jsonObj.Remove(key);
                        }
                        gameInfo = jsonObj.ToObject<GameInfo>() ?? new GameInfo();
                    }
                    else
                    {
                        gameInfo = new GameInfo();
                    }
                    gameInfo.UpdateRequired = HsBgAI.updateRequired;
                    gameInfo.TemporarilyClosed = HsBgAI.temporarilyClosed;

                    LogPrintUtils.Info(GetCallingMethod(), $"保存异常信息到Monitor{HsBgAI.monitorSuffix}.json");
                    // 新版炉石自带的 Newtonsoft.Json 是精简版，没有 SerializeObject(object, Formatting) 重载
                    WriteTextAtomic(jsonFile, JsonConvert.SerializeObject(gameInfo, Utils.IndentedJsonSettings));
                }
            }
            catch (Exception ex)
            {
                // 这里位于 FatalError / 更新退出流程，读写失败不能再把异常抛回调用方
                MyLogger(LogLevel.Warning, $"保存异常信息失败：{ex.Message}");
            }
        }

        /// <summary>
        /// 转化战旗状态为中文
        /// </summary>
        /// <param name="battleGroundState"></param>
        /// <returns></returns>
        public static string TranslateBattleGroundState(GameBattleState battleGroundState)
        {
            switch (battleGroundState)
            {
                case GameBattleState.INVALID:
                    goto default;
                case GameBattleState.FINDING_GAME:
                    return "寻找游戏";
                case GameBattleState.CHOOSE_HERO:
                    return "选择英雄";
                case GameBattleState.WAITING_FOR_OWN_TURN:
                    return "等待我方回合";
                case GameBattleState.OWN_TURN:
                    return "我方回合";
                case GameBattleState.BATTLE_TURN:
                    return "对战回合";
                case GameBattleState.GAME_OVER:
                    return "游戏结束";
                case GameBattleState.FATAL_ERROR:
                    return "游戏错误";
                default:
                    return "无效";
            }
        }

        /// <summary>
        /// 计算通行证经验
        /// </summary>
        /// <param name="preLevel"></param>
        /// <param name="preXp"></param>
        /// <param name="curLevel"></param>
        /// <param name="curXp"></param>
        /// <param name="rewardTrackType"></param>
        /// <returns></returns>
        public static int CalculateIntroXpGained(int preLevel, int preXp, int curLevel, int curXp, RewardTrackType rewardTrackType)
        {
            RewardTrack rewardTrack = RewardTrackManager.Get().GetRewardTrack(rewardTrackType);
            bool leveledUp = preLevel < curLevel;

            // 本级已获得的经验：若升级则计入本级剩余经验，否则直接用当前经验差
            int preLevelXpNeeded = rewardTrack.GetRewardTrackLevelRecord(preLevel).XpNeeded;
            int totalXpGained = (leveledUp ? preLevelXpNeeded : curXp) - preXp;

            // 跨多级时，累加中间每级的满级经验
            if (curLevel > preLevel + 1)
            {
                for (int level = preLevel + 1; level < curLevel; level++)
                {
                    int? midLevelXpNeeded = rewardTrack?.GetRewardTrackLevelRecord(level)?.XpNeeded;
                    totalXpGained += midLevelXpNeeded.GetValueOrDefault();
                }
            }

            // 最终加上当前等级已经累积的经验
            if (leveledUp) totalXpGained += curXp;
            return totalXpGained;
        }

        /// <summary>
        /// 退出游戏
        /// </summary>
        /// <param name="exitCode"></param>
        public static void Quit(int exitCode = 0)
        {
            try
            {
                // 尝试保存游戏状态
                try { Ai.MainProcess.Instance.SaveGameInfoSync(); }
                catch (Exception ex) { MyLogger(LogLevel.Error, $"退出前保存游戏信息失败：{ex.Message}"); }
                MyLogger(LogLevel.Info, $"HsBgAI 退出中, exitCode={exitCode}");
                UnityEngine.Application.Quit(exitCode);
            }
            catch (Exception ex)
            {
                MyLogger(LogLevel.Error, $"调用退出失败：{ex.Message}");
            }

            // 兜底：后台等一小会儿再强制结束，不再在调用线程（通常是主线程）上 Sleep 卡住
            StartForceKillWatchdog(ForceKillDelayMs);
        }

        /// <summary>
        /// 延迟一段时间后在后台退出，不阻塞调用线程（游戏在这段时间内仍可正常显示提示）
        /// </summary>
        public static void QuitAfter(int delayMilliseconds, int exitCode = 0)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(delayMilliseconds);
                    Quit(exitCode);
                }
                catch
                {
                    // 退出流程本身失败时兜底强杀
                    try { Process.GetCurrentProcess().Kill(); } catch { }
                }
            })
            {
                IsBackground = true,
                Name = "HsBgAI.QuitAfter"
            };
            thread.Start();
        }

        /// <summary>强制结束进程的兜底看门狗</summary>
        private static void StartForceKillWatchdog(int delayMilliseconds)
        {
            var thread = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(delayMilliseconds);
                    Process.GetCurrentProcess().Kill();
                }
                catch
                {
                    // 忽略：进程可能已经退出
                }
            })
            {
                IsBackground = true,
                Name = "HsBgAI.ForceKill"
            };
            thread.Start();
        }

        /// <summary>
        /// 生成UUID
        /// </summary>
        /// <returns></returns>
        public static string GenerateJavaCompatibleUuid()
        {
            Guid guid = Guid.NewGuid();
            return guid.ToString().ToUpper().Replace("-", "");
        }

        /// <summary>
        /// 批量分解多余的金卡
        /// </summary>
        public static void DisenchantExtraGoldenCards()
        {
            int totalSell = 0;
            int disenchantCount = 0;
            Network network = Network.Get();

            // 注册网络处理器
            network.RegisterNetHandler(PegasusUtil.BoughtSoldCard.PacketID.ID,
                new Network.NetHandler(DisenchantExtraGoldenCardsCallback), null);

            Dictionary<string, CraftingPendingTransaction> pendingTransactions =
                new Dictionary<string, CraftingPendingTransaction>();

            // 获取所有可制作的卡牌记录
            var allCards = CollectionManager.Get().GetOwnedCards();
            var recordList = allCards
                .Where(record => record != null && record.IsCraftable && record.OwnedCount > 0)
                .ToList();

            // 按卡牌ID分组，处理同一卡牌的不同品质
            var cardGroups = recordList
                .GroupBy(record => record.CardId)
                .ToList();

            foreach (var cardGroup in cardGroups)
            {
                string cardId = cardGroup.Key;

                // 获取金卡分解价值，排除金卡分解价值为1的卡牌
                // 新版接口多了 variantId 参数，0 表示默认卡牌变体
                CraftingManager.Get().TryGetCardSellValue(cardId, TAG_PREMIUM.GOLDEN, 0, out int goldenSellValue);

                // 排除分解价值为1的卡牌（通常是基础卡牌）
                if (goldenSellValue <= 1) continue;

                // 获取卡牌信息以判断是否为传说
                var cardDef = DefLoader.Get().GetEntityDef(cardId);
                if (cardDef == null) continue;

                bool isLegendary = cardDef.GetRarity() == TAG_RARITY.LEGENDARY;

                // 获取各种品质的卡牌数量
                int normalCount = CollectionManager.Get().GetNumCopiesInCollection(cardId, TAG_PREMIUM.NORMAL, 0);
                int goldenCount = CollectionManager.Get().GetNumCopiesInCollection(cardId, TAG_PREMIUM.GOLDEN, 0);
                    
                // 判断是否需要分解金卡
                int goldenDisenchantCount = 0;

                if (isLegendary)
                {
                    // 传说卡牌：已有1张普通+1张金卡，分解金卡
                    if (normalCount >= 1 && goldenCount >= 1)
                    {
                        goldenDisenchantCount = goldenCount; // 分解所有金卡
                    }
                }
                else
                {
                    // 非传说卡牌：已有2张普通卡，分解所有金卡
                    int maxNormalCopies = 2; // 非传说卡牌最大保留2张普通卡
                    if (normalCount >= maxNormalCopies && goldenCount > 0)
                    {
                        goldenDisenchantCount = goldenCount; // 分解所有金卡
                    }
                }

                // 如果有金卡需要分解，创建交易
                if (goldenDisenchantCount > 0)
                {
                    if (!pendingTransactions.ContainsKey(cardId))
                    {
                        CraftingPendingTransaction transaction = new CraftingPendingTransaction
                        {
                            CardID = cardId,
                            Premium = TAG_PREMIUM.GOLDEN, // 分解金卡
                            NormalDisenchantCount = 0,
                            GoldenDisenchantCount = goldenDisenchantCount,
                            SignatureDisenchantCount = 0,
                            DiamondDisenchantCount = 0
                        };
                        pendingTransactions[cardId] = transaction;
                    }
                }
            }

            // 发送所有分解交易
            foreach (var transaction in pendingTransactions.Values)
            {
                if (transaction == null || transaction.GoldenDisenchantCount <= 0) continue;

                // 获取卡牌信息用于日志
                var cardDef = DefLoader.Get().GetEntityDef(transaction.CardID);
                string cardName = cardDef?.GetName() ?? transaction.CardID;
                bool isLegendary = cardDef?.GetRarity() == TAG_RARITY.LEGENDARY;

                // 计算粉尘价值
                CraftingManager.Get().TryGetCardSellValue(transaction.CardID, TAG_PREMIUM.GOLDEN, 0, out int goldenSellValue);
                int sellValue = -(goldenSellValue * transaction.GoldenDisenchantCount);
                totalSell += -sellValue;
                disenchantCount += transaction.GoldenDisenchantCount;

                // 获取当前收藏数量
                int numNormalCopies = CollectionManager.Get().GetNumCopiesInCollection(transaction.CardID, TAG_PREMIUM.NORMAL, 0);
                int numGoldenCopies = CollectionManager.Get().GetNumCopiesInCollection(transaction.CardID, TAG_PREMIUM.GOLDEN, 0);
                int numSignatureCopies = CollectionManager.Get().GetNumCopiesInCollection(transaction.CardID, TAG_PREMIUM.SIGNATURE, 0);
                int numDiamondCopies = CollectionManager.Get().GetNumCopiesInCollection(transaction.CardID, TAG_PREMIUM.DIAMOND, 0);

                // 发送分解请求
                network.CraftingTransaction(transaction, sellValue,
                    numNormalCopies, numGoldenCopies, numSignatureCopies, numDiamondCopies);

                MyLogger(LogLevel.Info,
                    $"分解{(isLegendary ? "传说" : "非传说")}卡牌：{cardName}，" +
                    $"分解{transaction.GoldenDisenchantCount}张金卡，获得{-sellValue}粉尘。");
            }

            // 显示结果
            if (disenchantCount > 0)
            {
                MyLogger(LogLevel.Warning,
                    $"分解完成：共分解{disenchantCount}张金卡，获得{totalSell}粉尘。");
                UIStatus.Get().AddInfo(
                    $"分解完成：共分解{disenchantCount}张金卡，获得{totalSell}粉尘。");
            }
            else
            {
                MyLogger(LogLevel.Info, "没有符合分解条件的金卡。");
                UIStatus.Get().AddInfo("没有符合分解条件的金卡。");
            }
        }

        /// <summary>
        /// 分解回调方法
        /// </summary>
        public static void DisenchantExtraGoldenCardsCallback()
        {
            Network.CardSaleResult cardSaleResult = Network.Get().GetCardSaleResult();
            if (cardSaleResult.Action == Network.CardSaleResult.SaleResult.CARD_WAS_BOUGHT)
            {
                MyLogger(LogLevel.Info, "正在购买卡牌，跳过分解检查");
            }
            else if (cardSaleResult.Action != Network.CardSaleResult.SaleResult.CARD_WAS_SOLD)
            {
                MyLogger(LogLevel.Warning, $"分解失败：{cardSaleResult.Action}");
                UIStatus.Get().AddInfo("分解失败");
            }
            else
            {
                MyLogger(LogLevel.Warning, "分解成功");
            }
        }
    }
}