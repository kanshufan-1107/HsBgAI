namespace HsBgAI.Tools
{
    public class GameInfoUtils
    {
        public static int[] AllNeedXpArr => GameConstants.AllNeedXpArr;
        public static int[] LevelExperienceThresholds => GameConstants.LevelExperienceThresholds;
        /// <summary>
        /// 是否在游戏中
        /// </summary>
        public static bool IsPlaying => SceneMgr.Get()?.GetMode() == SceneMgr.Mode.GAMEPLAY;
        /// <summary>
        /// 是否为购物阶段
        /// </summary>
        public static bool IsBattlegroundShoppingPhase => ZoneMgr.Get()?.IsBattlegroundShoppingPhase() == true && FreezeButtonCard != null;
        /// <summary>
        /// 是否为对战状态
        /// </summary>
        public static bool IsBattlegroundBattlePhase => ZoneMgr.Get()?.IsBattlegroundBattlePhase() == true && FreezeButtonCard == null;
        /// <summary>
        /// 冰冻按钮卡牌
        /// </summary>
        public static Card FreezeButtonCard => (GameState.Get()?.GetGameEntity() as TB_BaconShop)?.GetFreezeButtonCard();
        /// <summary>
        /// 刷新按钮卡牌
        /// </summary>
        public static Card RefreshButtonCard => (GameState.Get()?.GetGameEntity() as TB_BaconShop)?.GetRefreshButtonCard();
        /// <summary>
        /// 升级按钮卡牌
        /// </summary>
        public static Card UpgradeButtonCard => (GameState.Get()?.GetGameEntity() as TB_BaconShop)?.GetTavernUpgradeButtonCard();
        /// <summary>
        /// 己方英雄酒馆等级
        /// </summary>
        public static int OwnTavernTier => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.PLAYER_TECH_LEVEL) ?? 0;
        /// <summary>
        /// 当前回合数
        /// </summary>
        public static int TurnCounter => GameState.Get()?.GetGameEntity()?.GetTag(GAME_TAG.TURN) ?? 0;
        /// <summary>
        /// 战旗回合数
        /// </summary>
        public static int BattleTurnCounter => (TurnCounter + 1) / 2;
        /// <summary>
        /// 己方场面随从
        /// </summary>
        public static List<Card> OwnMinions => GameState.Get()?.GetFriendlySidePlayer()?.GetBattlefieldZone()?.GetCards();
        /// <summary>
        /// 敌方场面随从
        /// </summary>
        public static List<Card> EnemyMinions => GameState.Get()?.GetOpposingSidePlayer()?.GetBattlefieldZone()?.GetCards();
        /// <summary>
        /// 己方手牌
        /// </summary>
        public static List<Card> OwnHands => GameState.Get()?.GetFriendlySidePlayer()?.GetHandZone()?.GetCards();
        /// <summary>
        /// 敌方手牌
        /// </summary>
        public static List<Card> EnemyHands => GameState.Get()?.GetOpposingSidePlayer()?.GetHandZone()?.GetCards();
        /// <summary>
        /// 己方武器
        /// </summary>
        public static Entity OwnWeapon => GameState.Get()?.GetFriendlySidePlayer()?.GetWeaponCard()?.GetEntity();
        /// <summary>
        /// 敌方武器
        /// </summary>
        public static Entity EnemyWeapon => GameState.Get()?.GetOpposingSidePlayer()?.GetWeaponCard()?.GetEntity();
        /// <summary>
        /// 己方英雄技能
        /// </summary>
        public static Card OwnHeroAbility => GameState.Get()?.GetFriendlySidePlayer()?.GetHeroPowerCard();
        /// <summary>
        /// 敌方英雄技能
        /// </summary>
        public static Card EnemyHeroAbility => GameState.Get()?.GetOpposingSidePlayer()?.GetHeroPowerCard();
        /// <summary>
        /// 己方玩家
        /// </summary>
        public static Player OwnPlayer => GameState.Get()?.GetFriendlySidePlayer();
        /// <summary>
        /// 敌方玩家
        /// </summary>
        public static Player EnemyPlayer => GameState.Get()?.GetOpposingSidePlayer();
        /// <summary>
        /// 己方英雄
        /// </summary>
        public static Entity OwnHero => GameState.Get()?.GetFriendlySidePlayer()?.GetHero();
        /// <summary>
        /// 敌方英雄
        /// </summary>
        public static Entity EnemyHero => GameState.Get()?.GetOpposingSidePlayer()?.GetHero();
        /// <summary>
        /// 己方可用法力值
        /// </summary>
        public static int OwnMana => GameState.Get()?.GetFriendlySidePlayer()?.GetNumAvailableResources() ?? 0;
        /// <summary>
        /// 敌方可用法力值
        /// </summary>
        public static int EnemyMana => GameState.Get()?.GetOpposingSidePlayer()?.GetNumAvailableResources() ?? 0;
        /// <summary>
        /// 己方最大法力值
        /// </summary>
        public static int OwnMaxMana => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.RESOURCES) ?? 0;
        /// <summary>
        /// 敌方最大法力值
        /// </summary>
        public static int EnemyMaxMana => GameState.Get()?.GetOpposingSidePlayer()?.GetTag(GAME_TAG.RESOURCES) ?? 0;
        /// <summary>
        /// 己方疲劳值
        /// </summary>
        public static int OwnFatigue => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.FATIGUE) ?? 0;
        /// <summary>
        /// 敌方疲劳值
        /// </summary>
        public static int EnemyFatigue => GameState.Get()?.GetOpposingSidePlayer()?.GetTag(GAME_TAG.FATIGUE) ?? 0;
        /// <summary>
        /// 己方抽牌数
        /// </summary>
        public static int OwnDrawnCards => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.NUM_CARDS_DRAWN_THIS_TURN) ?? 0;
        /// <summary>
        /// 敌方抽牌数
        /// </summary>
        public static int EnemyDrawnCards => GameState.Get()?.GetOpposingSidePlayer()?.GetTag(GAME_TAG.NUM_CARDS_DRAWN_THIS_TURN) ?? 0;
        /// <summary>
        /// 己方尸体数量
        /// </summary>
        public static int OwnCorpses => GameState.Get()?.GetFriendlySidePlayer()?.GetNumAvailableCorpses() ?? 0;
        /// <summary>
        /// 敌方尸体数量
        /// </summary>
        public static int EnemyCorpses => GameState.Get()?.GetOpposingSidePlayer()?.GetNumAvailableCorpses() ?? 0;
        /// <summary>
        /// 己方当回合已打出卡牌数
        /// </summary>
        public static int CardsPlayedThisTurn => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.NUM_CARDS_PLAYED_THIS_TURN) ?? 0;
        /// <summary>
        /// 己方当回合已打出随从数
        /// </summary>
        public static int MinionsPlayedThisTurn => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.NUM_MINIONS_PLAYED_THIS_TURN) ?? 0;
        /// <summary>
        /// 己方过载法力值
        /// </summary>
        public static int OverloadOwed => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.OVERLOAD_OWED) ?? 0;
        /// <summary>
        /// 己方过载锁定法力值
        /// </summary>
        public static int OverloadLocked => GameState.Get()?.GetFriendlySidePlayer()?.GetTag(GAME_TAG.OVERLOAD_LOCKED) ?? 0;
        /// <summary>
        /// 己方卡组
        /// </summary>
        public static List<Entity> OwnDeck => GameState.Get()?.GetFriendlySidePlayer()?.GetDeckZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 敌方卡组
        /// </summary>
        public static List<Entity> EnemyDeck => GameState.Get()?.GetOpposingSidePlayer()?.GetDeckZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 己方奥秘
        /// </summary>
        public static List<Entity> OwnSecrets => GameState.Get()?.GetFriendlySidePlayer()?.GetSecretZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 敌方奥秘
        /// </summary>
        public static List<Entity> EnemySecrets => GameState.Get()?.GetOpposingSidePlayer()?.GetSecretZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 己方墓地
        /// </summary>
        public static List<Entity> OwnGraveyards => GameState.Get()?.GetFriendlySidePlayer()?.GetGraveyardZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 敌方墓地
        /// </summary>
        public static List<Entity> EnemyGraveyards => GameState.Get()?.GetOpposingSidePlayer()?.GetGraveyardZone()?.GetCards()?.Select(card => card.GetEntity()).ToList() ?? new List<Entity>();
        /// <summary>
        /// 当前回合数
        /// </summary>
        public static int CurrTurn => GameState.Get()?.GetTurn() ?? 0;

        /// <summary>
        /// 转化战旗种族
        /// </summary>
        /// <param name="races"></param>
        /// <returns></returns>
        public static List<string> ConvertRaceCN(List<TAG_RACE> races)
        {
            List<string> racesCN = new List<string>();
            foreach (var race in races)
            {
                switch (race)
                {
                    case TAG_RACE.UNDEAD:
                        racesCN.Add("亡灵");
                        break;
                    case TAG_RACE.MURLOC:
                        racesCN.Add("鱼人");
                        break;
                    case TAG_RACE.DEMON:
                        racesCN.Add("恶魔");
                        break;
                    case TAG_RACE.MECHANICAL:
                        racesCN.Add("机械");
                        break;
                    case TAG_RACE.ELEMENTAL:
                        racesCN.Add("元素");
                        break;
                    case TAG_RACE.BEAST:
                        racesCN.Add("野兽");
                        break;
                    case TAG_RACE.PIRATE:
                        racesCN.Add("海盗");
                        break;
                    case TAG_RACE.DRAGON:
                        racesCN.Add("龙");
                        break;
                    case TAG_RACE.QUILBOAR:
                        racesCN.Add("野猪人");
                        break;
                    case TAG_RACE.NAGA:
                        racesCN.Add("娜迦");
                        break;
                    default:
                        racesCN.Add("未知战旗种族");
                        break;
                }
            }
            return racesCN;
        }

        /// <summary>
        /// 获取购买或出售的卡牌
        /// </summary>
        /// <param name="slot"></param>
        /// <returns></returns>
        public static List<Card> GetBuyOrSellCards(int slot)
        {
            var zoneMgr = ZoneMgr.Get();
            if (zoneMgr == null)
                return null;

            List<ZoneMoveMinionHoverTarget> list = zoneMgr.FindZonesOfType<ZoneMoveMinionHoverTarget>(Player.Side.FRIENDLY);
            if (list == null || list.Count == 0)
                return null;
            List<ZoneMoveMinionHoverTarget> slotList = [.. list.Where(zone => zone.m_Slot == slot)];
            List<Card> moveMinionHoverTargets = new List<Card>();
            slotList.ForEach(delegate (ZoneMoveMinionHoverTarget z)
            {
                moveMinionHoverTargets.AddRange(z.GetCards());
            });
            return moveMinionHoverTargets;
        }

        /// <summary>
        /// 根据卡牌获取选项索引
        /// </summary>
        /// <param name="options"></param>
        /// <param name="card"></param>
        /// <returns></returns>
        public static int GetOptionIndexFromCard(List<Network.Options.Option> options, Card card)
        {
            for (int i = 0; i < options.Count; i++)
            {
                var main = options[i].Main;
                if (main.ID == card.GetEntity().GetEntityId())
                {
                    return i;
                }
            }
            return -1;
        }

        /// <summary>
        /// 选择目标
        /// </summary>
        /// <param name="option"></param>
        /// <param name="targetEntityId"></param>
        /// <param name="subOptionId"></param>
        /// <param name="targetSelector"></param>
        /// <returns></returns>
        public static bool PlayOption(Network.Options.Option option, out int targetEntityId, out int subOptionId,
            Func<List<Card>, (bool, Card)> targetSelector)
        {
            targetEntityId = 0;
            subOptionId = -1;
            // 这个牌不能用
            if (option.Main.PlayErrorInfo.PlayError != PlayErrors.ErrorType.NONE)
                return false;
            // 如果有subOption
            if (option.Subs != null && option.Subs.Count != 0)
            {
                for (int i = 0; i < option.Subs.Count; i++)
                {
                    subOptionId = i;
                    // 如果不需要目标，直接释放
                    if (option.Subs[i].Targets.Count == 0)
                        return true;

                    // 需要目标：先收集该子选项所有合法目标，交给 targetSelector 选最合适的
                    var subCards = new List<Card>();
                    int firstValidId = 0;
                    foreach (var target in option.Subs[i].Targets)
                    {
                        if (!option.Subs[i].IsValidTarget(target.ID))
                            continue;
                        if (firstValidId == 0) firstValidId = target.ID;
                        var card = GameState.Get()?.GetEntity(target.ID)?.GetCard();
                        if (card != null) subCards.Add(card);
                    }
                    if (subCards.Count > 0 && targetSelector != null)
                    {
                        var (subValid, subCard) = targetSelector(subCards);
                        if (subValid && subCard != null)
                        {
                            targetEntityId = subCard.GetEntity().GetEntityId();
                            return true;
                        }
                        // selector 明确拒绝（例如增益牌只剩敌方/酒馆目标）：跳过这个子选项
                        continue;
                    }
                    if (firstValidId != 0)
                    {
                        targetEntityId = firstValidId;
                        return true;
                    }
                }
                return false;
            }

            // 没有 Main.Targets：不需要目标的牌
            if (option.Main.Targets == null || option.Main.Targets.Count == 0)
                return true;

            List<Card> targets = new List<Card>();
            foreach (Network.Options.Option.TargetOption target in option.Main.Targets)
            {
                if (!option.Main.IsValidTarget(target.ID))
                    continue;
                Card card = GameState.Get()?.GetEntity(target.ID)?.GetCard();
                if (card == null)
                    continue;

                targets.Add(card);
            }
            // 需要目标却没有任何有效目标：不能提交 target=0，直接视为当前不可出
            if (targets.Count == 0)
                return false;
            if (targetSelector == null)
            {
                targetEntityId = targets[0].GetEntity().GetEntityId();
                return true;
            }
            var (isValid, selectedCard) = targetSelector(targets);
            if (!isValid || selectedCard == null)
                return false;
            targetEntityId = selectedCard.GetEntity().GetEntityId();
            return true;
        }

        /// <summary>
        /// 给需要选目标的卡牌选择目标：
        /// - 默认只选己方目标：己方场面随从 &gt; 己方手牌随从 &gt; 其它己方目标；没有可用己方目标时返回 null
        ///   （宁可跳过这张牌，也不把增益打到对方或酒馆商店的随从上）。
        /// - 牌面文本明确写「酒馆中的随从 / 酒馆随从 / 鲍勃」或「敌方 / 敌人 / 对手」时，才优先非己方目标。
        /// - 多个同类目标按增益类型打分：加攻击优先高攻、加生命优先高血、默认看攻+血；
        ///   牌面给圣盾/嘲讽/复生/风怒/剧毒时，目标已有该词条会降权。
        /// </summary>
        public static Card ChooseBestTarget(Card sourceCard, List<Card> targets)
        {
            if (targets == null || targets.Count == 0) return null;

            string text = "";
            try { text = sourceCard?.GetEntity()?.GetCardTextInHand() ?? ""; } catch { }
            if (text.Length > 0)
                text = System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");

            bool wantsTavern = text.Contains("酒馆中的随从") || text.Contains("酒馆里的随从")
                || text.Contains("酒馆随从") || text.Contains("鲍勃");
            bool wantsEnemy = text.Contains("敌方") || text.Contains("敌人") || text.Contains("对手");
            bool wantsFriendly = text.Contains("友方") || text.Contains("己方");
            // 明确指定酒馆或敌方的牌才允许选非己方目标
            bool allowOutside = (wantsTavern || wantsEnemy) && !wantsFriendly;

            var ownBoardIds = new HashSet<int>();
            var ownHandIds = new HashSet<int>();
            var ownMinions = OwnMinions;
            if (ownMinions != null)
            {
                foreach (var m in ownMinions)
                {
                    var id = m?.GetEntity()?.GetEntityId() ?? 0;
                    if (id != 0) ownBoardIds.Add(id);
                }
            }
            var ownHands = OwnHands;
            if (ownHands != null)
            {
                foreach (var m in ownHands)
                {
                    var id = m?.GetEntity()?.GetEntityId() ?? 0;
                    if (id != 0) ownHandIds.Add(id);
                }
            }

            int GroupOf(Card card)
            {
                var entity = card?.GetEntity();
                if (entity == null) return 99;
                var id = entity.GetEntityId();
                bool friendly = card.GetControllerSide() == Player.Side.FRIENDLY;
                int baseGroup;
                if (ownBoardIds.Contains(id)) baseGroup = 0;      // 己方场面
                else if (ownHandIds.Contains(id)) baseGroup = 1;  // 己方手牌
                else if (entity.IsMinion() && entity.GetRealTimeZone() == TAG_ZONE.PLAY)
                    baseGroup = 3;                                // 场上的非己方随从：酒馆商店 / 敌方
                else if (friendly) baseGroup = 2;                 // 己方其它
                else baseGroup = 3;                               // 对方 / 中立
                if (allowOutside)
                    return baseGroup == 3 ? 0 : 10 + baseGroup;
                return baseGroup;
            }

            double ScoreOf(Card card)
            {
                var e = card.GetEntity();
                if (e == null) return double.MinValue;
                int atk = e.GetRealTimeAttack();
                int hp = e.GetCurrentHealth();
                if (hp <= 0) hp = e.GetHealth();
                bool atkOnly = text.Contains("攻击力") && !text.Contains("生命值");
                bool hpOnly = text.Contains("生命值") && !text.Contains("攻击力");
                double score = atkOnly ? atk * 2.0 + hp : hpOnly ? atk + hp * 2.0 : atk + hp;
                score += e.GetTechLevel() * 0.1;
                if (text.Contains("圣盾") && e.HasDivineShield()) score -= 100;
                if (text.Contains("嘲讽") && e.HasTaunt()) score -= 50;
                if (text.Contains("复生") && e.HasReborn()) score -= 50;
                if (text.Contains("风怒") && e.HasWindfury()) score -= 50;
                if (text.Contains("剧毒") && e.IsPoisonous()) score -= 50;
                return score;
            }

            Card best = null;
            int bestGroup = int.MaxValue;
            double bestScore = double.MinValue;
            foreach (var card in targets)
            {
                if (card?.GetEntity() == null) continue;
                int group = GroupOf(card);
                // 普通增益/效果牌绝不选非己方目标
                if (!allowOutside && group >= 3) continue;
                double score = ScoreOf(card);
                if (group < bestGroup || (group == bestGroup && score > bestScore))
                {
                    best = card;
                    bestGroup = group;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>日志用：描述目标所在区域（己方场面 / 己方手牌 / 对方或酒馆）</summary>
        public static string DescribeTargetPosition(Card card)
        {
            if (card?.GetEntity() == null) return "";
            int id = card.GetEntity().GetEntityId();
            var ownMinions = OwnMinions;
            if (ownMinions != null && ownMinions.Any(m => m?.GetEntity()?.GetEntityId() == id))
                return "己方场面";
            var ownHands = OwnHands;
            if (ownHands != null && ownHands.Any(m => m?.GetEntity()?.GetEntityId() == id))
                return "己方手牌";
            if (card.GetControllerSide() == Player.Side.FRIENDLY)
                return "己方";
            return "对方/酒馆";
        }

        /// <summary>
        /// 判断目标是否属于己方：只认己方场面随从、己方手牌随从和己方非随从角色（英雄等）；
        /// 场上的非己方随从（酒馆商店随从 / 对方随从）一律不算己方。
        /// </summary>
        public static bool IsFriendlyTarget(Card card)
        {
            var entity = card?.GetEntity();
            if (entity == null) return false;
            int id = entity.GetEntityId();
            var ownMinions = OwnMinions;
            if (ownMinions != null && ownMinions.Any(m => m?.GetEntity()?.GetEntityId() == id))
                return true;
            var ownHands = OwnHands;
            if (ownHands != null && ownHands.Any(m => m?.GetEntity()?.GetEntityId() == id))
                return true;
            // 场上的随从不在己方场面里就只能是酒馆商店或对方随从，不能按控制方判断（酒馆随从可能显示为友方色）
            if (entity.IsMinion()) return false;
            return card.GetControllerSide() == Player.Side.FRIENDLY;
        }

        private static string GetCardTextSafe(Card card)
        {
            try
            {
                var text = card?.GetEntity()?.GetCardTextInHand() ?? "";
                return System.Text.RegularExpressions.Regex.Replace(text, "<[^>]+>", "");
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// 按英雄技能文本过滤合法目标侧别：
        /// - 厨师曲奇（把随从投入锅中）：只吃非己方随从（酒馆随从），不吃自己的随从；
        /// - 文本提到「酒馆 / 鲍勃」或「敌方 / 敌人 / 对手」且没提到友方：只取非己方目标；
        /// - 文本提到「友方 / 己方 / 你的随从」：只取己方目标；
        /// - 文本没有说明侧别：优先己方目标，己方没有合法目标时才退回非己方目标。
        /// </summary>
        private static List<Card> FilterHeroPowerTargets(Card heroPower, string cardId, List<Card> targets)
        {
            var friendly = new List<Card>();
            var outside = new List<Card>();
            foreach (var card in targets)
            {
                if (card?.GetEntity() == null) continue;
                if (IsFriendlyTarget(card)) friendly.Add(card);
                else outside.Add(card);
            }

            if (cardId == "BG21_HERO_020p")
                return outside;

            string text = GetCardTextSafe(heroPower);
            bool wantsTavern = text.Contains("酒馆") || text.Contains("鲍勃");
            bool wantsEnemy = text.Contains("敌方") || text.Contains("敌人") || text.Contains("对手");
            bool wantsFriendly = text.Contains("友方") || text.Contains("己方") || text.Contains("你的随从");

            if ((wantsTavern || wantsEnemy) && !wantsFriendly)
                return outside;
            if (wantsFriendly && !wantsTavern && !wantsEnemy)
                return friendly;
            return friendly.Count > 0 ? friendly : outside;
        }

        /// <summary>
        /// 根据英雄技能选择目标
        /// </summary>
        /// <param name="targets"></param>
        /// <returns></returns>
        public static Card GetBestTargetByUseHeroPower(List<Card> targets)
        {
            if (targets == null || targets.Count == 0)
                return null;
            // 根据对应英雄技能选择对应的目标
            var heroPower = GameState.Get()?.GetFriendlySidePlayer()?.GetHeroPowerCard();
            if (heroPower == null)
                return ChooseBestTarget(null, targets);

            string cardId = heroPower.GetEntity()?.GetCardId() ?? "";
            // 先按技能文本过滤目标侧别：增益/友方效果技能只选己方目标，酒馆/敌方技能才选非己方目标，
            // 避免把技能打到酒馆商店或对方随从上；没有任何合法候选时宁可跳过本次技能
            List<Card> candidates = FilterHeroPowerTargets(heroPower, cardId, targets);
            if (candidates.Count == 0)
                return null;

            switch (cardId)
            {
                case "TB_BaconShop_HP_010":// 堕落的乔治
                    // 选择攻击+血量最高的己方随从
                    return candidates.Where(x => IsFriendlyTarget(x))
                        .OrderByDescending(x => x.GetEntity().GetRealTimeAttack() + x.GetEntity().GetHealth()).FirstOrDefault();
                case "TB_BaconShop_HP_046":// 雷诺·杰克逊（使一个友方随从变为金色，不能点到酒馆/敌方随从）
                    // 选择星级最高的己方随从
                    return candidates.Where(x => IsFriendlyTarget(x))
                        .OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                case "BG21_HERO_020p":// 厨师曲奇（投入酒馆随从）
                    return candidates.OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                case "BG20_HERO_101p":// 泽瑞拉
                case "TB_BaconShop_HP_075":// 钩牙船长
                case "TB_BaconShop_HP_052":// 玛里苟斯
                case "TB_BaconShop_HP_011":// 迦拉克隆
                case "TB_BaconShop_HP_049":// 巫妖巴兹亚尔
                case "TB_BaconShop_HP_702":// 典狱长
                case "TB_BaconShop_HP_014":// 辛达苟萨
                case "BG20_HERO_102p":// 萨鲁法尔大王
                case "TB_BaconShop_HP_068"://玛维·影歌
                case "TB_BaconShop_HP_036":// 加拉克苏斯大王
                    return candidates.OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                case "TB_BaconShop_HP_001":// 艾德温·范克里夫
                case "BG21_HERO_030p":// 斯尼德
                    return candidates.Where(x => IsFriendlyTarget(x))
                        .OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                case "TB_BaconShop_HP_024":// 巫妖王
                case "BG25_HERO_103p": // 塔隆·血魔
                    var deathrattle = candidates.Where(x => IsFriendlyTarget(x) && x.GetEntity().HasDeathrattle()).ToList();
                    if (deathrattle.Count > 0)
                        return deathrattle.OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                    return candidates.Where(x => IsFriendlyTarget(x))
                        .OrderByDescending(x => x.GetEntity().GetTechLevel()).FirstOrDefault();
                case "BG20_HERO_301p"://吞噬者穆坦努斯
                    // 先按星级降序，再按攻击+血量降序（原来第二个 OrderByDescending 会完全覆盖第一个，改用 ThenByDescending）
                    return candidates.OrderByDescending(x => x.GetEntity().GetTechLevel()).ThenByDescending(x => x.GetEntity().GetRealTimeAttack() + x.GetEntity().GetHealth()).FirstOrDefault();
                case "BG20_HERO_201p":// 沃金
                    return candidates.OrderByDescending(x => x.GetEntity().GetRealTimeAttack()).FirstOrDefault();
                case "TB_BaconShop_HP_040":// 疯狂金字塔
                    return candidates.Where(x => IsFriendlyTarget(x)).OrderByDescending(x => x.GetEntity().GetRealTimeAttack()).FirstOrDefault();
                case "BG26_HERO_102p":// 因葛，钢铁颂歌
                    return candidates.Where(x => IsFriendlyTarget(x)).OrderByDescending(x => x.GetEntity().GetHealth()).FirstOrDefault();
                case "BG26_HERO_102p2":// 因葛，钢铁颂歌
                    return candidates.Where(x => IsFriendlyTarget(x)).OrderByDescending(x => x.GetEntity().GetRealTimeAttack()).FirstOrDefault();
                case "TB_BaconShop_HP_084":// 詹迪斯·巴罗夫
                    // 先按星级升序，再按攻击+血量升序（原来第二个 OrderBy 会完全覆盖第一个，改用 ThenBy）
                    return candidates.OrderBy(x => x.GetEntity().GetTechLevel()).ThenBy(x => x.GetEntity().GetRealTimeAttack() + x.GetEntity().GetHealth()).FirstOrDefault();
                default:
                    // 未单独适配的英雄技能：按技能文本过滤后的候选里选最优（优先己方，按身材打分，已有词条降权）
                    return ChooseBestTarget(heroPower, candidates);
            }
        }

        /// <summary>
        /// 判断卡牌是否可以使用
        /// </summary>
        /// <param name="card"></param>
        /// <returns></returns>
        public static bool CardIsCanBeUsed(Card card)
        {
            Actor actor = card.GetActor();
            if (actor != null)
            {
                if (actor.GetActorStateType() != ActorStateType.CARD_PLAYABLE && actor.GetActorStateType() != ActorStateType.CARD_COMBO && actor.GetActorStateType() != ActorStateType.CARD_PLAYABLE_MOUSE_OVER)
                {
                    return actor.GetActorStateType() == ActorStateType.CARD_COMBO_MOUSE_OVER;
                }
                return true;
            }
            return false;
        }
    }
}