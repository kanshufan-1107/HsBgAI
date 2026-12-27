using System.Reflection;
using System.Text;
using Assets;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using Hearthstone.DataModels;
using Hearthstone.Progression;
using Hearthstone.UI;
using HsBgAI.Enums;
using HsBgAI.Mapping;
using HsBgAI.Firestone;
using HsFirestone.Models;
using PegasusShared;
using PegasusUtil;

namespace HsBgAI.Tools
{
    public class BotUtils
    {
        /// <summary>上一次打印的手牌签名（用于只在手牌变化时输出手牌列表，避免重复刷日志）</summary>
        private static string _lastHandLogSignature = "";

        /// <summary>
        /// 判断当前是否投降
        /// </summary>
        /// <param name="score"></param>
        /// <param name="base_rank"></param>
        /// <returns></returns>
        public static ConcedeState CheckConcedeState(int score, out int base_rank)
        {
            // 基准分段的起点
            int baseSegment = score / 500 * 500;
            int upperLimit = baseSegment + 350;  // 当段基准+350
            int lowerLimit = baseSegment + 100;  // 基准值
            base_rank = baseSegment;
            if (score >= upperLimit)
            {
                return ConcedeState.START;  // 大于当段基准+350，开始投降
            }
            else if (score <= lowerLimit)
            {
                return ConcedeState.STOP;   // 低于基准，停止投降
            }
            else
            {
                return ConcedeState.CONTINUE;  // 其余情况保持状态
            }
        }

        /// <summary>
        /// 进入酒馆战旗
        /// </summary>
        public static void EnterBattleGrounds(bool running)
        {
            if (SceneMgr.Get().GetMode() != SceneMgr.Mode.HUB && SceneMgr.Get().GetMode() != SceneMgr.Mode.BACON)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "当前不在主页面");
                return;
            }
            if (GameMgr.Get().IsFindingGame())
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "已在搜索游戏");
                return;
            }
            if (!running)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "用户主动停止插件运行...");
                return;
            }
            GameMgr.Get().FindGame(GameType.GT_BATTLEGROUNDS, FormatType.FT_WILD, 3459, 0, 0L, null, null, false, null, null, 0L, GameType.GT_UNKNOWN, 0);
            return;
        }

        /// <summary>
        /// 选择英雄
        /// </summary>
        /// <returns></returns>
        public static async UniTask<bool> ChooseHero()
        {
            var mulliganManager = MulliganManager.Get();
            if (mulliganManager == null)
                return false;
            var cards = mulliganManager.GetStartingCards();
            if (cards == null || cards.Count == 0)
                return false;
            var gameState = GameState.Get();
            if (gameState == null)
            {
                LogPrintUtils.Warning(Utils.GetCallingMethod(), "GameState is null（对局尚未开始或已结束）");
                return false;
            }
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"英雄池【{string.Join(", ", cards.Select(card => card.GetEntity().GetName()))}】");
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"种族池【{string.Join(", ", GameInfoUtils.ConvertRaceCN(gameState.GetAvailableRacesInBattlegroundsExcludingAmalgam()))}】");
            string[] heroCardIdArr = [.. cards
                .Where(x => !x.GetEntity().HasTag(GAME_TAG.BACON_LOCKED_MULLIGAN_HERO))
                .Select(x => x.GetEntity().GetCardId())];
            var HeroPickStatsParams = new BattlegroundsHeroPickStatsParams
            {
                heroCardIds = [.. heroCardIdArr],
                battlegroundsRaces = [.. gameState.GetAvailableRacesInBattlegroundsExcludingAmalgam().Select(x => (int)x)]
            };
            // 获取英雄选择数据
            var BattlegroundsHeroPickStats = FirestoneClient.Instance.GetHeroPickStats(HeroPickStatsParams);
            if (BattlegroundsHeroPickStats == null)
            {
                if (cards[1].GetEntity().IsHero())
                {
                    mulliganManager.ToggleHoldState(cards[1]);
                    var methodInfo = typeof(MulliganManager).GetMethod("OnMulliganButtonReleased", BindingFlags.NonPublic | BindingFlags.Instance);
                    methodInfo.Invoke(MulliganManager.Get(), [null]);
                    Traverse.Create(mulliganManager).Method("OnMulliganButtonReleased", new object[] { null }).GetValue();
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"英雄选择【{cards[1].GetEntity().GetName()}】");
                }
            }
            else
            {
                var list = new List<(Card card, float? AveragePosition, float? AveragePositionByTribe)>();
                foreach (var x in BattlegroundsHeroPickStats)
                {
                    var card = cards.Where(y => y.GetEntity().GetCardId() == x.heroCardId).FirstOrDefault();
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"英雄【{card.GetEntity().GetName()}】 平均排名【{x.averagePosition}】 当前种族平均排名【{x.averagePositionByTribe}】");
                    list.Add((card, x.averagePosition, x.conservativePositionEstimate));
                }
                var bestHero = list.OrderBy(x => x.AveragePosition).ThenBy(x => x.AveragePositionByTribe).FirstOrDefault();
                if (!bestHero.Equals(default((Card card, double AveragePosition, double AveragePositionByTribe))))
                {
                    mulliganManager.ToggleHoldState(bestHero.card);
                    await UniTask.Delay(3000);
                    var methodInfo = typeof(MulliganManager).GetMethod("OnMulliganButtonReleased", BindingFlags.NonPublic | BindingFlags.Instance);
                    methodInfo.Invoke(MulliganManager.Get(), [null]);
                    Traverse.Create(mulliganManager).Method("OnMulliganButtonReleased", new object[] { null }).GetValue();
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"英雄选择【{bestHero.card.GetEntity()?.GetName()}】");
                }
            }
            return false;
        }

        /// <summary>
        /// 选择卡牌
        /// </summary>
        /// <returns></returns>
        public static bool ChooseBattlegroundCard()
        {
            GameState gameState = GameState.Get();
            if (gameState == null || !gameState.IsInChoiceMode())
                return false;
            var entities = gameState.GetFriendlyEntityChoices()?.Entities?
                .Select(id => gameState.GetEntity(id))
                .Where(e => e != null) // 过滤无效实体
                .ToList() ?? new List<Entity>();
            if (entities.Count >= 1)
            {
                var entity = FirestoneClient.Instance.GetBestCard(entities);
                var nameList = entities.Select(entity => entity.GetName()).ToList();
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"卡牌多选一 [{string.Join(",", nameList)}] => 选择【{entity.GetName()}】");
                gameState.AddChosenEntity(entity);
                gameState.SendChoices();
            }
            else LogPrintUtils.Info(Utils.GetCallingMethod(), "卡牌多选一不存在!");
            return true;
        }

        /// <summary>
        /// 卖出所有卡牌
        /// </summary>
        /// <returns></returns>
        public static bool SellAllCard()
        {
            GameState gameState = GameState.Get();
            if (gameState == null)
            {
                LogPrintUtils.Warning(Utils.GetCallingMethod(), "GameState is null（对局尚未开始或已结束）");
                return false;
            }
            List<Card> sellCards = GameInfoUtils.GetBuyOrSellCards(2);
            if (sellCards == null || sellCards.Count == 0)
                return false;
            if (GameInfoUtils.OwnMinions == null || GameInfoUtils.OwnHands == null)
                return false;
            var options = gameState.GetOptionsPacket()?.List;
            if (options == null) return false;

            bool anySold = false;
            foreach (Card card in sellCards)
            {
                if (TrySellCard(gameState, options, card))
                    anySold = true;
            }
            return anySold;
        }

        /// <summary>
        /// 升本
        /// </summary>
        /// <returns></returns>
        public static bool Upgrade()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            if (GameInfoUtils.UpgradeButtonCard == null) return false;
            bool canUpgrade = FirestoneClient.Instance.DetermineUpgradeRound(GameInfoUtils.BattleTurnCounter, GameInfoUtils.OwnTavernTier);
            if (!canUpgrade)
            {
                if (HsBgAI.upgradePrintTurn1 != GameInfoUtils.BattleTurnCounter)
                {
                    HsBgAI.upgradePrintTurn1 = GameInfoUtils.BattleTurnCounter;
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"当前第{GameInfoUtils.BattleTurnCounter}回合，不是{GameInfoUtils.OwnHero.GetName()}的最佳升{GameInfoUtils.OwnTavernTier + 1}本回合...");
                }
                return false;
            }
            if (HsBgAI.upgradePrintTurn2 != GameInfoUtils.BattleTurnCounter)
            {
                HsBgAI.upgradePrintTurn2 = GameInfoUtils.BattleTurnCounter;
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"可用:{GameInfoUtils.OwnMana} 需求:{GameInfoUtils.UpgradeButtonCard.GetEntity().GetCost()} 可升本:{GameInfoUtils.UpgradeButtonCard.HasEnoughManaToPlay()}");
            }
            if (!GameInfoUtils.UpgradeButtonCard.HasEnoughManaToPlay())
                return false;
            int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, GameInfoUtils.UpgradeButtonCard);
            if (optionIndex == -1)
                return false;
            SubmitOption(gameState, optionIndex);
            return true;
        }

        /// <summary>获取卡牌 Firestone 评分（averagePlacement，越低越好）；无数据返回 null</summary>
        private static double? GetCardRating(Card card)
            => FirestoneClient.Instance.GetCardRating(card?.GetEntity()?.GetCardId());

        private static string FormatRating(double? rating)
            => rating.HasValue ? $"（评分 {rating.Value:F2}）" : "";

        private static List<TAG_RACE> GetRacesSafe(Entity entity)
        {
            try { return entity?.GetRaces() ?? new List<TAG_RACE>(); }
            catch { return new List<TAG_RACE>(); }
        }

        /// <summary>
        /// 购买优先级评分（越低越优先）：优先买 Firestone 评分高的牌；
        /// 与场上已有种族（至少 2 个同种族随从）配合的随从略微加分；没评分数据的牌用中性值。
        /// </summary>
        private static double GetPurchaseScore(Card card)
        {
            var entity = card?.GetEntity();
            double score = GetCardRating(card) ?? 4.2;
            if (entity != null && entity.IsMinion())
            {
                var races = GetRacesSafe(entity);
                if (races.Count > 0)
                {
                    var ownMinions = GameInfoUtils.OwnMinions;
                    if (ownMinions != null)
                    {
                        foreach (var race in races)
                        {
                            int same = ownMinions.Count(m =>
                            {
                                var me = m?.GetEntity();
                                if (me == null || me == entity) return false;
                                return GetRacesSafe(me).Contains(race);
                            });
                            if (same >= 2) score -= 0.2;
                        }
                    }
                }
            }
            return score;
        }

        /// <summary>
        /// 明显不值得买的牌：评分很差（后 5% 左右），且当前已是中后期、场面已有一定数量随从时不再买，
        /// 把铸币留给刷新。前期或场面少时仍允许买来填场面。
        /// </summary>
        private static bool IsWorthlessPurchase(double? rating)
        {
            if (!rating.HasValue) return false;
            if (rating.Value < 4.3) return false;
            var ownMinions = GameInfoUtils.OwnMinions;
            if ((ownMinions?.Count ?? 0) < 5) return false;
            return GameInfoUtils.BattleTurnCounter >= 6;
        }

        /// <summary>
        /// 购买卡牌
        /// </summary>
        /// <returns></returns>
        public static bool BuyCard()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            List<Card> buyCards = GameInfoUtils.GetBuyOrSellCards(1);
            if (buyCards == null || buyCards.Count == 0)
                return false;

            // 按质量排序后再买，不再从商店左边第一个无脑点
            var candidates = buyCards
                .Select((card, index) => new { card, index, rating = GetCardRating(card), score = GetPurchaseScore(card) })
                .OrderBy(x => x.score)
                .ThenBy(x => x.index)
                .ToList();

            foreach (var candidate in candidates)
            {
                var card = candidate.card;
                if (IsWorthlessPurchase(candidate.rating))
                    continue;
                int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, card);
                if (optionIndex < 0)
                    continue;
                int subOptionId = -1;
                if (!GameInfoUtils.PlayOption(options[optionIndex], out int targetEntityId, out subOptionId, cardsList =>
                {
                    var result_card = cardsList.FirstOrDefault();
                    return (result_card != null, result_card);
                }))
                {
                    continue;
                }
                var targetEntity = gameState.GetEntity(targetEntityId);
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"购买卡牌【{targetEntity.GetName()}】{FormatRating(candidate.rating)}");
                SubmitOption(gameState, optionIndex, targetEntityId, subOptionId);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 满场面卖随从
        /// </summary>
        /// <returns></returns>
        public static bool SellCardWhenFull()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            List<Card> sellCards = GameInfoUtils.GetBuyOrSellCards(2);
            if (sellCards == null) return false;
            List<Card> ownMinions = GameInfoUtils.OwnMinions;
            List<Card> ownHands = GameInfoUtils.OwnHands;
            if (ownMinions == null || ownHands == null) return false;
            if (ownMinions.Count < 7 || !ownHands.Any(x => x.GetEntity().IsMinion()))
                return false;

            // 优先从最不值得留的随从开始尝试卖出（身材差、评分低、无关键词）
            foreach (Card card in sellCards.OrderBy(GetSellPriority))
            {
                if (TrySellCard(gameState, options, card))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 卖出优先级评分（越低越先卖）：身材越小越先卖；评分高的核心牌、带圣盾/嘲讽/亡语/复生/剧毒/风怒的随从
        /// 加权保留，避免只按攻+血把核心怪卖掉。
        /// </summary>
        private static double GetSellPriority(Card card)
        {
            var e = card?.GetEntity();
            if (e == null) return double.MaxValue;
            int atk = e.GetRealTimeAttack();
            int hp = e.GetCurrentHealth();
            if (hp <= 0) hp = e.GetHealth();
            double score = atk + hp;
            var rating = FirestoneClient.Instance.GetCardRating(e.GetCardId());
            if (rating.HasValue)
                score += (4.0 - rating.Value) * 2.0;
            if (e.HasDivineShield()) score += 2;
            if (e.HasTaunt()) score += 1;
            if (e.HasDeathrattle()) score += 2;
            if (e.HasReborn()) score += 1.5;
            if (e.IsPoisonous()) score += 2;
            if (e.HasWindfury()) score += 2;
            return score;
        }

        /// <summary>
        /// 尝试卖出指定卡牌（卖身材最差、评分最低的随从）
        /// </summary>
        /// <param name="gameState"></param>
        /// <param name="options"></param>
        /// <param name="card"></param>
        /// <returns></returns>
        private static bool TrySellCard(GameState gameState, List<Network.Options.Option> options, Card card)
        {
            int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, card);
            if (optionIndex < 0) return false;

            // 卖怪优先卖身材小、评分低、没有关键词的随从，尽量保住核心牌
            if (!GameInfoUtils.PlayOption(options[optionIndex], out int targetEntityId, out int subOptionId, cardsList =>
            {
                cardsList = [.. cardsList.OrderBy(GetSellPriority)];
                var result = cardsList.FirstOrDefault();
                return (result != null, result);
            }))
            {
                return false;
            }

            var targetEntity = gameState.GetEntity(targetEntityId);
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"卖出卡牌【{targetEntity.GetName()}】");
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"剩余铸币：{GameInfoUtils.OwnMana}");
            SubmitOption(gameState, optionIndex, targetEntityId, subOptionId);
            return true;
        }

        /// <summary>
        /// 出牌
        /// </summary>
        /// <returns></returns>
        public static bool PlayCard()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            List<Card> ownHands = GameInfoUtils.OwnHands;
            if (ownHands == null) return false;
            var ownMinions = GameInfoUtils.OwnMinions;
            if (ownMinions == null || GameInfoUtils.EnemyMinions == null)
                return false;
            // 按 Firestone 评分从好到差出牌，同评分保持原手牌顺序
            var handCandidates = ownHands
                .Where(c => c != null)
                .Select((c, index) => new { card = c, index, rating = GetCardRating(c) })
                .OrderBy(x => x.rating ?? double.MaxValue)
                .ThenBy(x => x.index)
                .ToList();
            foreach (var candidate in handCandidates)
            {
                Card ownHandCard = candidate.card;
                var entity = ownHandCard.GetEntity();
                if (entity == null)
                {
                    LogPrintUtils.Error(Utils.GetCallingMethod(), $"发现空实体手牌: {ownHandCard}");
                    continue;
                }
                if (ownMinions.Count >= 7 && entity.IsMinion())
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "场面满了，先卖一个随从");
                    // 卖出后本轮的 options 快照已过期，先返回，下一轮重新取选项再出牌
                    if (SellCardWhenFull())
                        return true;
                }

                int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, ownHandCard);
                if (optionIndex < 0)
                    continue;

                if (!GameInfoUtils.PlayOption(options[optionIndex], out int targetEntityId, out int subOptionId, cards =>
                {
                    // 优先己方场面/手牌目标，按增益类型挑收益最高的；没有可用己方目标时返回 null 跳过该牌，
                    // 避免把增益打到对方或酒馆商店的随从上
                    var result = GameInfoUtils.ChooseBestTarget(ownHandCard, cards);
                    return (result != null, result);
                }))
                {
                    continue;
                }
                var targetEntity = gameState.GetEntity(targetEntityId);
                var targetCard = targetEntity?.GetCard();
                var targetInfo = targetEntity != null
                    ? $" 目标【{targetEntity.GetName()}·{GameInfoUtils.DescribeTargetPosition(targetCard)}】"
                    : "";
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"使用卡牌【{entity.GetName()}】{FormatRating(candidate.rating)}{targetInfo}");
                SubmitOption(gameState, optionIndex, targetEntityId, subOptionId);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 刷新商店
        /// </summary>
        /// <returns></returns>
        public static bool Refresh()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            if (GameInfoUtils.RefreshButtonCard == null) return false;
            List<Card> enemyMinions = GameInfoUtils.EnemyMinions;
            if (enemyMinions == null) return false;
            if (enemyMinions.Count > 0 || GameInfoUtils.OwnMana - GameInfoUtils.RefreshButtonCard.GetEntity().GetCost() <= 0)
                return false;
            int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, GameInfoUtils.RefreshButtonCard);
            if (optionIndex < 0)
                return false;
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"刷新商店...");
            SubmitOption(gameState, optionIndex);
            return true;
        }

        /// <summary>
        /// 使用英雄技能
        /// </summary>
        /// <returns></returns>
        public static bool UseHeroPower()
        {
            if (!TryGetOptions(out var gameState, out var options)) return false;
            var ownHeroAbility = GameInfoUtils.OwnHeroAbility;
            if (ownHeroAbility == null) return false;
            int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, ownHeroAbility);
            if (optionIndex == -1) return false;
            if (ownHeroAbility.GetEntity().GetTag(GAME_TAG.EXHAUSTED) != 0 || GameInfoUtils.OwnMana < ownHeroAbility.GetEntity().GetRealTimeCost()) return false;
            if (!GameInfoUtils.PlayOption(options[optionIndex], out int targetEntityId, out int subOptionId, cards =>
            {
                var result = GameInfoUtils.GetBestTargetByUseHeroPower(cards);
                return (result != null, result);
            }))
            {
                return false;
            }
            if (ownHeroAbility.GetEntity().GetCardId() == "BG20_HERO_301p" && options.Count < 2)
                return false;
            var targetEntity = gameState.GetEntity(targetEntityId);
            var targetPos = targetEntity != null ? $"（{GameInfoUtils.DescribeTargetPosition(targetEntity.GetCard())}）" : "";
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"使用英雄技能【{ownHeroAbility.GetEntity().GetName()}】 目标 【{targetEntity?.GetName()}】{targetPos}");
            SubmitOption(gameState, optionIndex, targetEntityId, -1);
            return true;
        }

        /// <summary>
        /// 判断己方有能打出的卡牌
        /// </summary>
        /// <returns></returns>
        public static bool HandCardCanPlay()
        {
            GameState gameState = GameState.Get();
            if (gameState == null)
            {
                LogPrintUtils.Warning(Utils.GetCallingMethod(), "GameState is null（对局尚未开始或已结束）");
                return false;
            }
            var hands = GameInfoUtils.OwnHands;
            if (hands == null || hands.Count == 0) return false;

            // 只在手牌变化时打印手牌，避免每次检测都重复输出
            var handSignature = string.Join(",", hands.Select(item => item?.GetEntity()?.GetCardId() ?? ""));
            if (handSignature != _lastHandLogSignature)
            {
                _lastHandLogSignature = handSignature;
                foreach (var item in hands)
                {
                    var entity = item.GetEntity();
                    if (entity == null) continue;
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"手牌 {entity.GetCardId()} {entity.GetName()}");
                }
            }

            var optionsPacket = gameState.GetOptionsPacket();
            if (optionsPacket == null) return false;
            var options = optionsPacket.List;
            if (options == null) return false;

            foreach (var ownHandCard in hands)
            {
                if (!GameInfoUtils.CardIsCanBeUsed(ownHandCard)) continue;
                int optionIndex = GameInfoUtils.GetOptionIndexFromCard(options, ownHandCard);
                if (optionIndex < 0) continue;

                // 与 PlayCard 使用同一套判断：需要目标时必须能选到可用的己方目标才算能出，
                // 避免只有对方/酒馆目标时误判“有牌可出”而空转到回合结束
                if (GameInfoUtils.PlayOption(options[optionIndex], out _, out _, cards =>
                    {
                        var target = GameInfoUtils.ChooseBestTarget(ownHandCard, cards);
                        return (target != null, target);
                    }))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 获取当前进行中的任务（每日/每周），供 Monitor JSON 与通知表格展示。
        /// 每项包含任务说明、进度、奖励；取不到任务数据时返回空列表，由调用方保留上一次的值。
        /// </summary>
        public static List<QuestInfo> GetQuestInfos(QuestPool.QuestPoolType poolType)
        {
            var quests = new List<QuestInfo>();
            try
            {
                QuestManager questManager = QuestManager.Get();
                if (questManager == null) return quests;
                QuestListDataModel questList = questManager.CreateActiveQuestsDataModel(
                    poolType, QuestPool.RewardTrackType.GLOBAL, true);
                if (questList?.Quests == null) return quests;

                foreach (QuestDataModel item in questList.Quests)
                {
                    if (item == null || item.QuestId <= 0 || item.Quota <= 0) continue;

                    var desc = CleanQuestCell(item.Description);
                    if (desc.Length == 0) desc = CleanQuestCell(item.Name);
                    if (desc.Length == 0) continue;

                    var progress = CleanQuestCell(item.ProgressMessage);
                    if (progress.Length == 0) progress = $"{item.Progress}/{item.Quota}";

                    // 奖励优先用奖励列表的本地化描述；有奖励轨道经验时补上，已包含经验数字则不重复
                    var reward = CleanQuestCell(item.Rewards?.Description);
                    if (item.RewardTrackXp > 0)
                    {
                        var xpText = $"{item.RewardTrackXp} 经验";
                        if (reward.Length == 0)
                            reward = xpText;
                        else if (reward.IndexOf(item.RewardTrackXp.ToString(), StringComparison.Ordinal) < 0)
                            reward += "、" + xpText;
                    }
                    if (reward.Length == 0) reward = "—";

                    quests.Add(new QuestInfo { Description = desc, Progress = progress, Reward = reward });
                }
            }
            catch (Exception ex)
            {
                LogPrintUtils.Warning(Utils.GetCallingMethod(), $"获取任务信息失败：{ex.Message}");
            }
            return quests;
        }

        /// <summary>
        /// 获取当前进行中的「旅途」任务（Seasonal Player Journey / SPJ，任务说明 / 进度 / 奖励）。
        /// 旅途任务不在每日/每周任务池里，需要从 SpjManager 的 NetCache 状态逐个 story
        /// 调 SpjUtils.CreateMissionDataModelFromState 构建数据模型。
        /// 读取成功时 ok=true（没有旅途任务时列表为空）；数据未就绪或异常时 ok=false，由调用方沿用上一次结果。
        /// </summary>
        public static List<QuestInfo> GetJourneyQuestInfos(out bool ok)
        {
            var quests = new List<QuestInfo>();
            ok = false;
            try
            {
                SpjManager spjManager = SpjManager.Get();
                if (spjManager == null) return quests;
                var spjState = spjManager.GetNetCacheSpjState();
                if (spjState?.Stories == null) return quests;

                ok = true;
                var anyError = false;
                foreach (var storyState in spjState.Stories.Values.OrderBy(s => s?.StoryId ?? 0))
                {
                    if (storyState == null) continue;
                    try
                    {
                        var model = SpjUtils.CreateMissionDataModelFromState(storyState);
                        if (model == null) continue;

                        // 已完成/已结算的旅途故事不再展示；选择下一个任务/可领奖的状态保留并标注
                        var state = model.MissionState;
                        if (state == SpjMissionState.COMPLETED
                            || state == SpjMissionState.FINALIZED
                            || state == SpjMissionState.INVALID)
                            continue;

                        var titleText = CleanQuestCell(model.Name);
                        // 任务说明取各目标的 StatProgress 描述（ProgressText[1]，如「将10张套牌之外的牌置入你的手牌。」），
                        // 「或 / 和」分隔项（Type=OR/AND）保留在目标之间；model.Description 是故事旁白，不是任务要求，不再使用
                        var objectives = new List<JourneyObjective>();
                        var objectiveParts = new List<string>();
                        var progressParts = new List<string>();
                        if (model.Stats != null)
                        {
                            foreach (var stat in model.Stats)
                            {
                                if (stat?.ProgressText == null || stat.ProgressText.Count == 0) continue;
                                var progressText = CleanQuestCell(stat.ProgressText[0]);
                                bool isConnector = stat.Type == "OR" || stat.Type == "AND";
                                if (isConnector)
                                {
                                    // 校验器分隔项：ProgressText 只有「或」/「和」
                                    if (progressText.Length > 0)
                                    {
                                        objectives.Add(new JourneyObjective { Connector = progressText });
                                        progressParts.Add(progressText);
                                        objectiveParts.Add(progressText);
                                    }
                                    continue;
                                }

                                var descriptor = stat.ProgressText.Count > 1
                                    ? CleanQuestCell(stat.ProgressText[1])
                                    : "";
                                if (progressText.Length == 0 && descriptor.Length == 0) continue;
                                objectives.Add(new JourneyObjective
                                {
                                    Progress = progressText,
                                    Description = descriptor
                                });
                                if (progressText.Length > 0)
                                    progressParts.Add(progressText);
                                if (descriptor.Length > 0)
                                    objectiveParts.Add(descriptor);
                            }
                        }
                        var objectiveDesc = string.Join(" ", objectiveParts);
                        string desc;
                        if (titleText.Length > 0 && objectiveDesc.Length > 0)
                            desc = $"{titleText}：{objectiveDesc}";
                        else if (titleText.Length > 0)
                            desc = titleText;
                        else if (objectiveDesc.Length > 0)
                            desc = objectiveDesc;
                        else
                            desc = "旅途任务";

                        // 进度：各 StatProgress 的 "当前/目标"（Validator 的 AND/OR 分隔项带「或」/「和」），用空格连接
                        var progress = string.Join(" ", progressParts);
                        var stateText = state switch
                        {
                            SpjMissionState.SELECTION_AVAILABLE => "待选择任务",
                            SpjMissionState.COMPLETION_AVAILABLE_SUCCESS => "可领奖",
                            SpjMissionState.COMPLETION_AVAILABLE_FAILURE => "已失败，待确认",
                            _ => ""
                        };
                        if (progress.Length == 0)
                            progress = stateText.Length > 0 ? stateText : "进行中";
                        else if (stateText.Length > 0)
                            progress += $"（{stateText}）";

                        var rewards = new List<string>();
                        if (model.MissionRewards != null)
                        {
                            foreach (var rewardList in model.MissionRewards)
                            {
                                var rewardText = CleanQuestCell(rewardList?.Description);
                                if (rewardText.Length > 0 && !rewards.Contains(rewardText))
                                    rewards.Add(rewardText);
                            }
                        }
                        var reward = rewards.Count > 0 ? string.Join("、", rewards) : "—";

                        // 旅途任务补充说明（计数加成等，例如「(计数加成：黑暗帝国+1，乱斗模式+1，排名对战+1)」）
                        var noteText = CleanQuestCell(model.MultiQuotaContextDescription);

                        quests.Add(new QuestInfo
                        {
                            Description = desc,
                            Progress = progress,
                            Reward = reward,
                            Title = titleText,
                            Note = noteText,
                            Objectives = objectives
                        });
                    }
                    catch (Exception ex)
                    {
                        anyError = true;
                        LogPrintUtils.Warning(Utils.GetCallingMethod(),
                            $"读取旅途任务失败（story={storyState.StoryId}, mission={storyState.MissionId}）：{ex.Message}");
                    }
                }
                if (anyError) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                LogPrintUtils.Warning(Utils.GetCallingMethod(), $"获取旅途任务失败：{ex.Message}");
            }
            return quests;
        }

        /// <summary>清理任务表格单元格：去首尾空白、换行和竖线（避免破坏 Markdown 表格）。</summary>
        private static string CleanQuestCell(string text)
            => (text ?? "").Trim().Replace("\r", " ").Replace("\n", " ").Replace("|", "｜");

        /// <summary>
        /// 刷新未完成的任务
        /// </summary>
        public async static UniTask RefreshUnfinishedQuest()
        {
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"刷新未完成的任务...");
            QuestManager quest = QuestManager.Get();
            Random random = new Random();
            if (quest != null)
            {
                // 每日任务
                QuestListDataModel questDay = quest.CreateActiveQuestsDataModel(QuestPool.QuestPoolType.DAILY, QuestPool.RewardTrackType.GLOBAL, true);

                // 筛选0进度每日任务
                List<QuestDataModel> questValidDay = new List<QuestDataModel>();
                foreach (QuestDataModel item in questDay.Quests)
                {
                    if (item == null) break;
                    if (item.QuestId > 0 && item.Progress == 0 && item.Quota > 0 && item.RerollCount > 0)
                    {
                        questValidDay.Add(item);
                    }
                }

                // 随机更换1个每日任务
                if (questValidDay.Count > 0)
                {
                    int idx = random.Next(questValidDay.Count);
                    QuestDataModel questRe = questValidDay[idx];
                    quest.RerollQuest(questRe.QuestId);
                    await UniTask.Delay(2000);
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"随机更换无法完成的每日任务{questRe.QuestId}：{questRe.Description}");
                }

                // 每周任务
                QuestListDataModel quesWeek = quest.CreateActiveQuestsDataModel(QuestPool.QuestPoolType.WEEKLY, QuestPool.RewardTrackType.GLOBAL, true);

                // 筛选0进度每周任务
                List<QuestDataModel> questValidWeek = new List<QuestDataModel>();
                foreach (QuestDataModel item in quesWeek.Quests)
                {
                    if (item == null) break;
                    if (item.QuestId > 0 && item.Progress == 0 && item.Quota > 0 && item.RerollCount > 0)
                    {
                        questValidWeek.Add(item);
                    }
                }

                // 随机更换1个每周任务
                if (questValidWeek.Count > 0)
                {
                    int idx = random.Next(questValidWeek.Count);
                    QuestDataModel questRe = questValidWeek[idx];
                    quest.RerollQuest(questRe.QuestId);
                    await UniTask.Delay(2000);
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"随机更换无法完成的每周任务{questRe.QuestId}：{questRe.Description}");
                }
            }
        }

        /// <summary>
        /// 领取成就
        /// </summary>
        public async static UniTask ClaimAchievementReward()
        {
            LogPrintUtils.Info(Utils.GetCallingMethod(), "领取成就...");
            DataModelList<AchievementDataModel> dataModelList = AchievementManager.Get().GetRecentlyCompletedAchievements().GetCurrentSortedAchievements().SortByStatusThenClaimedDate().ToDataModelList<AchievementDataModel>();
            var completedList = dataModelList.Where(achievement => achievement.Status == AchievementManager.AchievementStatus.COMPLETED).ToList();
            foreach (AchievementDataModel achievementDataModel in completedList)
            {
                var chooseOneRewardItemId = 0;
                RewardListDataModel rewardListDataModel = achievementDataModel.RewardList;
                if (rewardListDataModel != null && rewardListDataModel.ChooseOne)
                {
                    foreach (RewardItemDataModel rewardItemDataModel in rewardListDataModel.Items)
                    {
                        RewardItemDbfRecord rewardItemDbfRecord = GameDbf.RewardItem.GetRecord(rewardItemDataModel.AssetId);
                        var isClaimed = rewardItemDataModel.Card?.Owned ?? false;
                        LogPrintUtils.Info(Utils.GetCallingMethod(), $"[领取成就] 多选一 => assetid:{rewardItemDataModel.AssetId} type:{rewardItemDbfRecord.RewardType} name:{rewardItemDbfRecord.CardRecord?.Name.GetString()} {(isClaimed ? "已领取" : "未领取")}");
                        if (!isClaimed) chooseOneRewardItemId = rewardItemDataModel.AssetId;
                    }
                }
                AchievementManager.Get().ClaimAchievementReward(achievementDataModel.ID, chooseOneRewardItemId);
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"[领取成就] {achievementDataModel.ID}:{achievementDataModel.Name} 选择:{chooseOneRewardItemId}");
                await UniTask.Delay(2000);
            }
        }

        /// <summary>
        /// 领取战令奖励
        /// </summary>
        /// <returns></returns>
        public static async UniTask ClaimBattlePassReward()
        {
            LogPrintUtils.Info(Utils.GetCallingMethod(), "领取战令奖励...");
            foreach (Global.RewardTrackType rewardTrackType in Enum.GetValues(typeof(Global.RewardTrackType)))
            {
                // NONE 不是有效奖励轨道，查询它会触发 RewardTrackManager 的错误日志
                if (rewardTrackType == Global.RewardTrackType.NONE) continue;

                var reward = RewardTrackManager.Get()?.GetRewardTrack(rewardTrackType);
                if (null != reward)
                {
                    // 付费免费
                    foreach (RewardTrackPaidType paidType in ProgressUtils.AllValidRewardTrackPaidType)
                    {
                        // 校验是否有付费免费授权
                        if (false == reward.HasOwnedRewardTrackPaidType(paidType))
                            continue;
                        // 每等级遍历
                        for (int i = 1; i <= reward.TrackDataModel.Level; ++i)
                        {
                            var levelReward = reward.GetRewardTrackLevelRecord(i);
                            RewardListDbfRecord rewardListRecord = ProgressUtils.GetRewardListRecord(levelReward, paidType);
                            ProgressUtils.GetRewardListAssetId(levelReward, paidType);
                            //如果本级没有奖励 过
                            if (null == rewardListRecord || rewardListRecord.RewardItems.Count <= 0 || rewardListRecord.Locked)
                                continue;

                            //如果领取过了 过
                            var m_rewardTrackLevelState = (PlayerState<PlayerRewardTrackLevelState>)Traverse.Create(reward).Field("m_rewardTrackLevelState").GetValue();
                            PlayerRewardTrackLevelState state = m_rewardTrackLevelState.GetState(levelReward.Level);
                            if (ProgressUtils.HasClaimedRewardTrackReward(ProgressUtils.GetRewardStatus(state, paidType)))
                            {
                                continue;
                            }
                            int chooseOneRewardItemId = 0;
                            RewardListDataModel rewardListDataModel = RewardUtils.CreateRewardListDataModelFromRewardListId(rewardListRecord.ID);
                            if (rewardListDataModel != null && rewardListDataModel.ChooseOne)
                            {
                                foreach (RewardItemDataModel rewardItemDataModel in rewardListDataModel.Items)
                                {
                                    RewardItemDbfRecord rewardItemDbfRecord = GameDbf.RewardItem.GetRecord(rewardItemDataModel.AssetId);
                                    var isClaimed = rewardItemDataModel.Card?.Owned ?? false;
                                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"[领取成就] 多选一 => assetid:{rewardItemDataModel.AssetId} type:{rewardItemDbfRecord.RewardType} name:{rewardItemDbfRecord.CardRecord?.Name.GetString()} {(isClaimed ? "已领取" : "未领取")}");
                                    if (!isClaimed) chooseOneRewardItemId = rewardItemDataModel.AssetId;
                                }
                            }
                            reward.ClaimReward(reward.RewardTrackId, levelReward.Level, paidType, chooseOneRewardItemId);
                            LogPrintUtils.Info(Utils.GetCallingMethod(), $"[奖励领取] 领取奖励 通行证[{rewardTrackType}] 付费类型[{paidType}] 等级{i} {rewardListRecord.Description.GetString()} {ProgressUtils.GetRewardStatus(m_rewardTrackLevelState.GetState(levelReward.Level), paidType)} 选择:{chooseOneRewardItemId}");
                            await UniTask.Delay(2000);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 获取当前段位信息
        /// </summary>
        /// <param name="visualsFormatType"></param>
        /// <returns></returns>
        public static string GetRankInfo(VisualsFormatType visualsFormatType)
        {
            string result = "未知";

            RankMgr rank = RankMgr.Get();
            if (rank != null)
            {
                MedalInfoTranslator translator = rank.GetLocalPlayerMedalInfo();
                TranslatedMedalInfo medalInfoData;
                switch (visualsFormatType)
                {
                    case VisualsFormatType.VFT_STANDARD:
                        medalInfoData = translator.GetCurrentMedal(FormatType.FT_STANDARD);
                        break;
                    case VisualsFormatType.VFT_WILD:
                        medalInfoData = translator.GetCurrentMedal(FormatType.FT_WILD);
                        break;
                    case VisualsFormatType.VFT_TWIST:
                        medalInfoData = translator.GetCurrentMedal(FormatType.FT_TWIST);
                        break;
                    default:
                        medalInfoData = translator.GetCurrentMedal(FormatType.FT_WILD);
                        break;
                }
                StringBuilder stringBuilder = new StringBuilder();
                string text = medalInfoData.GetRankName();
                string text2 = medalInfoData.IsLegendRank() ? medalInfoData.legendIndex + "名" : $" {medalInfoData.earnedStars}星";
                stringBuilder.Append($"{text}{text2} {medalInfoData.seasonWins}(W) {medalInfoData.seasonGames - medalInfoData.seasonWins}(L) {((medalInfoData.seasonGames > 0) ? $"{100f * (float)medalInfoData.seasonWins / (float)medalInfoData.seasonGames:0.00}%" : "0.00%")}");
                result = stringBuilder.ToString();
            }
            return result;
        }

        /// <summary>
        /// 获取并验证 GameState 与 OptionsPacket
        /// </summary>
        private static bool TryGetOptions(out GameState gameState, out List<Network.Options.Option> options)
        {
            gameState = GameState.Get();
            if (gameState == null)
            {
                LogPrintUtils.Warning(Utils.GetCallingMethod(), "GameState is null（对局尚未开始或已结束）");
                options = null;
                return false;
            }
            var packet = gameState.GetOptionsPacket();
            if (packet == null)
            {
                options = null;
                return false;
            }
            options = packet.List;
            return options != null && options.Count > 0;
        }

        /// <summary>
        /// 提交选项并发送
        /// </summary>
        private static void SubmitOption(GameState gameState, int optionIndex, int targetEntityId = 0, int subOption = -1, int position = 0)
        {
            gameState.SetSelectedOption(optionIndex);
            gameState.SetSelectedSubOption(subOption);
            gameState.SetSelectedOptionTarget(targetEntityId);
            gameState.SetSelectedOptionPosition(position);
            gameState.SendOption();
        }
    }
}