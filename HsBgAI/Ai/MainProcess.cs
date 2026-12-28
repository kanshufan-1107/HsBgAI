using System.Threading;
using Blizzard.T5.Services;
using Cysharp.Threading.Tasks;
using Hearthstone.Progression;
using HsBgAI.Enums;
using HsBgAI.Firestone;
using HsBgAI.Mapping;
using HsBgAI.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static HsBgAI.PluginConfig;

namespace HsBgAI.Ai
{
    public class MainProcess
    {
        public static MainProcess Instance
        {
            get
            {
                _instance ??= new MainProcess();
                return _instance;
            }
        }
        public bool Running = false;
        public GameInfo gameInfo;


        private static MainProcess _instance;
        private GameBattleState _state;
        private GameBattleState _preState;
        private GameBattleState _nextState;
        private int _curStateTimes = 0;
        private bool _hasOpitonToDo = true;
        /// <summary>上次检查手牌是否有可出牌的时间（招募回合循环 300ms 一次，按时间节流）</summary>
        private DateTime _lastActionCheckUtc = DateTime.MinValue;
        /// <summary>上次输出“已无操作可执行”日志的时间（避免 300ms 循环刷屏）</summary>
        private DateTime _lastNoActionLogUtc = DateTime.MinValue;
        /// <summary>连续多少次结算未完成（拿不到结算按钮，或点击后仍停留在对局结束状态）</summary>
        private int _gameOverStuckTimes = 0;
        /// <summary>第一次结算未完成的时间，用于计算已经卡了多久</summary>
        private DateTime _gameOverStuckSince = DateTime.MinValue;
        /// <summary>判定结算流程卡死后，忽略 GameState 残留的对局结束标志</summary>
        private bool _ignoreStaleGameOver = false;
        /// <summary>已经请求过重启游戏，避免重复 QuitAfter</summary>
        private bool _gameRestartRequested = false;
        /// <summary>本局是否已经触发过维持分段自动投降（进入招募回合后投降，每局只触发一次）</summary>
        private bool _autoConcedeRequested = false;
        /// <summary>连续多少次结算未完成，就忽略残留的对局结束标志</summary>
        private const int GameOverStuckLimit = 3;
        /// <summary>结算流程超过这么久仍未完成，就直接重启游戏（中控会重新拉起）</summary>
        private static readonly TimeSpan GameOverStuckRestartAfter = TimeSpan.FromMinutes(10);
        /// <summary>
        /// 结算收尾后若仍停留在对局结束状态，再等待它离开的最长时间。
        /// 结算切回主界面需要加载场景，实测点击后约 10~15 秒状态才会清除。
        /// </summary>
        private static readonly TimeSpan GameOverLeaveWait = TimeSpan.FromSeconds(10);
        private static readonly string JsonFilePath = Path.Combine(HsBgAI.pluginMainPath, $"Monitor{HsBgAI.monitorSuffix}.json");
        // 与 Utils.SaveErrorJsonData 共用同一把锁，避免后台保存与致命错误保存互相覆盖
        private static readonly object _saveLock = Utils.MonitorJsonLock;
        private DateTime _lastSaveTime = DateTime.MinValue;
        private bool _isDirty = false;
        private CancellationTokenSource _delaySaveCts;

        /// <summary>
        /// 初始化新对局的全局状态标志
        /// </summary>
        private static void InitNewGame()
        {
            HsBgAI.xpChangedFirstSave = true;
            HsBgAI.endGameScreenFirstSave = true;
            HsBgAI.findingGameFirstSave = false;
            HsBgAI.lazzyGameCount = 0;
        }

        /// <summary>
        /// 确保 GameUid 已生成
        /// </summary>
        private static void EnsureGameUid()
        {
            if (string.IsNullOrEmpty(HsBgAI.GameUid))
                HsBgAI.GameUid = Utils.GenerateJavaCompatibleUuid();
        }

        private MainProcess()
        {
            _state = GameBattleState.INVALID;
            _nextState = GameBattleState.INVALID;
            _preState = GameBattleState.INVALID;

            gameInfo = new GameInfo();
            LoadGameInfo();
        }

        /// <summary>
        /// 加载游戏信息
        /// </summary>
        private void LoadGameInfo()
        {
            try
            {
                if (!Directory.Exists(HsBgAI.pluginMainPath))
                    Directory.CreateDirectory(HsBgAI.pluginMainPath);

                if (File.Exists(JsonFilePath))
                {
                    var json = Utils.ReadAllTextShared(JsonFilePath);
                    var jsonObj = JObject.Parse(json);
                    // 兼容过渡版本把任务存成字符串的 Monitor 文件，避免反序列化失败导致历史统计读不回来
                    foreach (var key in new[] { "DailyQuests", "WeeklyQuests", "JourneyQuests" })
                    {
                        if (jsonObj[key] != null && jsonObj[key].Type != JTokenType.Array)
                            jsonObj.Remove(key);
                    }
                    var gameInfoObj = jsonObj.ToObject<GameInfo>();
                    if (gameInfoObj != null)
                    {
                        gameInfo.AllRunTime = gameInfoObj.AllRunTime;
                        gameInfo.AllGetXp = gameInfoObj.AllGetXp;
                        gameInfo.DailyQuests = gameInfoObj.DailyQuests ?? new List<QuestInfo>();
                        gameInfo.WeeklyQuests = gameInfoObj.WeeklyQuests ?? new List<QuestInfo>();
                        gameInfo.JourneyQuests = gameInfoObj.JourneyQuests ?? new List<QuestInfo>();
                        // 状态诊断字段（中控命令通道用）；Paused 不持久化，重启后恢复未暂停
                        gameInfo.State = gameInfoObj.State ?? "";
                        gameInfo.LastProgressAt = gameInfoObj.LastProgressAt ?? "";
                        gameInfo.StuckCount = gameInfoObj.StuckCount;
                        gameInfo.LastError = gameInfoObj.LastError ?? "";
                        gameInfo.CommandAckSeq = gameInfoObj.CommandAckSeq;
                        gameInfo.LastCommand = gameInfoObj.LastCommand ?? "";
                        // 恢复暂封/更新标志：重启插件后如果中控还没处理，标志不能被内存默认值覆盖掉
                        gameInfo.TemporarilyClosed = gameInfoObj.TemporarilyClosed;
                        HsBgAI.temporarilyClosed = gameInfoObj.TemporarilyClosed;
                        gameInfo.UpdateRequired = gameInfoObj.UpdateRequired;
                        HsBgAI.updateRequired = gameInfoObj.UpdateRequired;
                    }
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "游戏信息加载成功");
                }
            }
            catch (Exception ex)
            {
                LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
            }
        }

        /// <summary>
        /// 异步保存游戏信息
        /// </summary>
        /// <param name="forceSave"></param>
        /// <returns></returns>
        /// <summary>
        /// 同步保存游戏信息（用于退出等异步不可用的场景）
        /// </summary>
        public void SaveGameInfoSync()
        {
            lock (_saveLock)
            {
                try
                {
                    // 新版炉石自带的 Newtonsoft.Json 是精简版，没有 SerializeObject(object, Formatting) 重载，
                    // 改用仍保留的 SerializeObject(object, JsonSerializerSettings) 并设置 Formatting
                    var json = JsonConvert.SerializeObject(gameInfo, Utils.IndentedJsonSettings);
                    Utils.WriteTextAtomic(JsonFilePath, json);
                }
                catch (Exception ex)
                {
                    LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                }
            }
        }

        public async UniTask SaveGameInfoAsync(bool forceSave = false)
        {
            if (!forceSave && !_isDirty) return;

            var now = DateTime.Now;
            if (!forceSave && (now - _lastSaveTime).TotalSeconds < 5) return; // 5秒内只保存一次

            await UniTask.RunOnThreadPool(() =>
            {
                lock (_saveLock)
                {
                    try
                    {
                        string json = JsonConvert.SerializeObject(gameInfo, Utils.IndentedJsonSettings);
                        if (Utils.WriteTextAtomic(JsonFilePath, json))
                        {
                            _lastSaveTime = now;
                            _isDirty = false;

                            LogPrintUtils.Info(Utils.GetCallingMethod(), "游戏信息已保存");
                        }
                    }
                    catch (Exception ex)
                    {
                        LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                    }
                }
            });
        }

        /// <summary>
        /// 标记数据为脏数据，需要保存。
        /// 重复调用会取消上一次延迟，重新计时，避免叠加多个 UniTask。
        /// </summary>
        public void MarkDirty()
        {
            _isDirty = true;
            _delaySaveCts?.Cancel();
            _delaySaveCts = new CancellationTokenSource();
            _ = DelaySave(_delaySaveCts.Token);
        }

        /// <summary>
        /// 延迟保存（带取消令牌）
        /// </summary>
        private async UniTask DelaySave(CancellationToken ct)
        {
            try
            {
                await UniTask.Delay(2000, cancellationToken: ct);
                await SaveGameInfoAsync();
            }
            catch (OperationCanceledException)
            {
                // 被新的 MarkDirty 调用取消，属正常流程，忽略
            }
        }

        /// <summary>
        /// 开始
        /// </summary>
        /// <returns></returns>
        public async UniTaskVoid Start()
        {
            try
            {
                // 4 份策略 JSON 的反序列化放到后台线程，避免点「开始」瞬间主线程掉帧
                await UniTask.RunOnThreadPool(() => { _ = FirestoneClient.Instance; });
                while (Running)
                {
                    try
                    {
                        // 中控 Pause 命令：保留循环与连接，只是不推进状态机；Resume 后继续
                        if (!HsBgAI.paused)
                            await NextStep();
                    }
                    catch (Exception ex)
                    {
                        // NextStep 内部的 try 只包住状态 switch，前置判断（GameState/SceneMgr）抛异常时
                        // 会直接结束本循环，导致 AI 静默停摆（只能手动 F9 重启）。这里兜底并留日志。
                        LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                        SetMonitorError($"{ex.GetType().Name}: {ex.Message}");
                    }
                    // 招募回合操作多、节奏快，间隔缩到 300ms；其它状态保持 1 秒；
                    // 提交操作后会等服务器下发新选项包再继续（见 OwnTurn），不会重复提交过期选项
                    var delayMs = HsBgAI.paused ? 500
                        : _state == GameBattleState.OWN_TURN ? 300 : 1000;
                    await UniTask.Delay(delayMs);
                }
                if (!Running)
                {
                    _state = GameBattleState.INVALID;
                    _nextState = GameBattleState.INVALID;
                    _preState = GameBattleState.INVALID;
                    // 程序停止时强制保存
                    await SaveGameInfoAsync(true);
                }
            }
            catch (Exception ex)
            {
                // 兜底：UniTaskVoid 的异常无人观察，会以 UnobservedTaskException 抛到客户端日志，
                // 这里统一处理掉（策略数据加载失败、保存失败等）
                LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
            }
        }

        /// <summary>投降次数过多时临时抬高的分段，只影响本次运行，不写回配置文件</summary>
        private int _levelCapExtra;

        /// <summary>实际生效的维持分段（配置值 + 临时抬高量），&lt; 0 表示不限制</summary>
        private int EffectiveLevelCap => battlegroundsLevelCap.Value < 0
            ? battlegroundsLevelCap.Value
            : battlegroundsLevelCap.Value + _levelCapExtra;

        /// <summary>
        /// 下一步执行
        /// </summary>
        /// <returns></returns>
        public async UniTask NextStep()
        {
            if (!Running) return;
            var gameState = GameState.Get();
            if (gameState?.IsGameOverNowOrPending() == true)
            {
                if (_ignoreStaleGameOver)
                {
                    // 结算界面已经确认拿不到，GameState 却仍报告对局结束：
                    // 继续走 GAME_OVER 会每轮重入结算流程（日志里表现为
                    // “游戏结束/领取战令”无限重复且再也不开局），这里直接跳过，
                    // 让状态机回去寻找新对局。
                    _nextState = GameBattleState.INVALID;
                }
                else
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到回合结束逻辑");
                    _nextState = GameBattleState.GAME_OVER;
                }
            }
            else
            {
                // GameState 不再报告对局结束，说明结算流程已恢复（回到主界面或新对局已开始），
                // 清空卡死计数与忽略标志。之前只有置了忽略标志才清零，导致跨对局累计：
                // 上一局失败 1 次后正常打十几分钟，下一次失败时“已持续”直接超过 10 分钟
                // 触发兜底重启。
                // GameState 为 null 可能只是场景切换瞬间，不能据此清零。
                if (gameState != null)
                    ClearGameOverStuck();
                if (SceneMgr.Get()?.GetMode() == SceneMgr.Mode.FATAL_ERROR)
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到报错逻辑");
                    _nextState = GameBattleState.FATAL_ERROR;
                }
            }
            if (_state != _nextState)
            {
                _preState = _state;
                _state = _nextState;
                _curStateTimes = 0;
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"现在是 {Utils.TranslateBattleGroundState(_state)} 状态");
                // 状态推进即写 Monitor 的 State / LastProgressAt / StuckCount，供中控做健康诊断
                RefreshMonitorDiagnostics(true);
            }
            else
            {
                _curStateTimes += 1;
            }
            try
            {
                if (Running)
                {
                    switch (_state)
                    {
                        case GameBattleState.INVALID:
                            await FindingBattlegroundsGame();
                            break;
                        case GameBattleState.FINDING_GAME:
                            await FindingBattlegroundsGame();
                            break;
                        case GameBattleState.CHOOSE_HERO:
                            InitNewGame();
                            HsBgAI.GameUid = Utils.GenerateJavaCompatibleUuid();
                            await ChooseHero();
                            break;
                        case GameBattleState.WAITING_FOR_OWN_TURN:
                            InitNewGame();
                            EnsureGameUid();
                            await WaittingForOwnTurn();
                            break;
                        case GameBattleState.OWN_TURN:
                            InitNewGame();
                            EnsureGameUid();
                            await OwnTurn();
                            break;
                        case GameBattleState.BATTLE_TURN:
                            InitNewGame();
                            EnsureGameUid();
                            await BattleTurn();
                            break;
                        case GameBattleState.GAME_OVER:
                            HsBgAI.findingGameFirstSave = false;
                            HsBgAI.lazzyGameFirstPrint = false;
                            HsBgAI.lazzyGameCount = 0;
                            await GameOver();
                            break;
                        case GameBattleState.FATAL_ERROR:
                            FatalError();
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                _nextState = GameBattleState.INVALID;
            }
        }

        /// <summary>
        /// 战旗对战-寻找游戏
        /// </summary>
        /// <returns></returns>
        private async UniTask FindingBattlegroundsGame()
        {
            _nextState = GameBattleState.FINDING_GAME;
            if (!HsBgAI.findingGameFirstSave)
            {
                HsBgAI.findingGameFirstSave = true;
                gameInfo = GetGameInfo();
                // 标记需要保存
                MarkDirty();
            }
            var gameMgr = GameMgr.Get();
            if (GameInfoUtils.IsPlaying)
            {
                if (_ignoreStaleGameOver && GameState.Get()?.IsGameOverNowOrPending() == true)
                {
                    // 已判定 GameState 残留对局结束标志，但场景仍停留在对局中
                    // （结算界面拿不到、客户端也没退回主界面）：跳过 GAME_OVER 只会让
                    // 这里反复误报“进入选择英雄状态”，既开不了新局，也把中控的
                    // 结算空转检测刷成正常。直接重启游戏，由中控重新拉起。
                    if (!_gameRestartRequested)
                    {
                        _gameRestartRequested = true;
                        LogPrintUtils.Warning(Utils.GetCallingMethod(),
                            "忽略残留的对局结束状态后仍停留在对局场景，重启游戏");
                        Utils.QuitAfter(5000);
                    }
                    _nextState = GameBattleState.INVALID;
                    return;
                }
                _nextState = GameBattleState.CHOOSE_HERO;
                LogPrintUtils.Info(Utils.GetCallingMethod(), "进入选择英雄状态");
                return;
            }
            if (!gameMgr.IsFindingGame())
            {
                await UniTask.Delay(8000);
                // 维持分段
                BaconLobbyMgr baconLobbyMgr = BaconLobbyMgr.Get();
                if (baconLobbyMgr != null)
                {
                    int gameRank = baconLobbyMgr.GetBattlegroundsActiveGameModeRating();
                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"战旗当前分数{gameRank}");
                    if (EffectiveLevelCap >= 0)
                    {
                        switch (BotUtils.CheckConcedeState(Math.Max(EffectiveLevelCap, gameRank), out int base_rank))
                        {
                            case ConcedeState.START:
                                HsBgAI.needConcede = true;
                                break;
                            case ConcedeState.STOP:
                                HsBgAI.needConcede = false;
                                break;
                        }
                        LogPrintUtils.Info(Utils.GetCallingMethod(), $"[分数维持] 当前分数[{gameRank}]，当前基准[{base_rank}]，投降状态[{(HsBgAI.needConcede ? "投降" : "不投降")}]");
                    }
                }

                LogPrintUtils.Info(Utils.GetCallingMethod(), "开始寻找战棋游戏");
                // 注意：这里不再 ClearGameOverStuck()。若此时 GameState 仍残留对局结束标志，
                // 清零后下一轮 NextStep 会立刻重新进入 GAME_OVER；改为等 GameState 真正
                // 不再报告对局结束（见 NextStep）时再清零。
                // 新的一局允许再次触发维持分段自动投降
                _autoConcedeRequested = false;
                HsBgAI.matchFirstRecord = true;
                LogPrintUtils.Info(Utils.GetCallingMethod(), "查找比赛......");
                BotUtils.EnterBattleGrounds(Running);
                if (_ignoreStaleGameOver)
                {
                    // 处于“忽略残留对局结束标志”的状态时，必须确认找局真的启动了；
                    // 若场景还没回到主界面等原因导致没进队列，继续循环只会反复打印
                    // “开始寻找战棋游戏”并把中控的结算空转检测刷成正常，直接重启游戏。
                    await UniTask.Delay(1000);
                    if (!gameMgr.IsFindingGame() && !_gameRestartRequested)
                    {
                        _gameRestartRequested = true;
                        LogPrintUtils.Warning(Utils.GetCallingMethod(),
                            $"忽略残留的对局结束状态后仍未成功开始寻找对局（当前场景：{SceneMgr.Get()?.GetMode()}），重启游戏");
                        Utils.QuitAfter(5000);
                    }
                }
                return;
            }
            else if (gameMgr.IsFindingGame() && _curStateTimes % 5 == 0)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "正在寻找战棋游戏");
                return;
            }
        }

        /// <summary>
        /// 战旗对战-选择英雄
        /// </summary>
        /// <returns></returns>
        private async UniTask ChooseHero()
        {
            // 维持分段不再在选英雄阶段直接投降：此时对局还没真正开始，
            // Concede() 不会弹出结算界面，插件会反复进入「游戏结束」流程。
            // 改为选完英雄、进入我方招募回合后在 OwnTurn 里再投降（见 TryHandleAutoConcede）。
            _nextState = GameBattleState.CHOOSE_HERO;
            await AsyncUtil.WaitForAsync(async () =>
            {
                var gameState = GameState.Get();
                if (gameState?.GetOptionsPacket() != null)
                {
                    return true;
                }
                if (gameState != null && gameState.IsInChoiceMode())
                {
                    var mulliganManager = MulliganManager.Get();
                    if (mulliganManager != null)
                    {
                        var cards = mulliganManager.GetStartingCards();
                        if (cards != null && cards.Count > 0)
                        {
                            LogPrintUtils.Info("HsBgAI.Ai.ProcessTree.ChooseHero".PadRight(40), "选择英雄");
                            await UniTask.Delay(3000);
                            HsBgAI.chooseHeroPrev = true;
                            await BotUtils.ChooseHero();
                            return true;
                        }
                    }
                    else
                    {
                        LogPrintUtils.Info("HsBgAI.Ai.ProcessTree.ChooseHero".PadRight(40), "选择卡牌");
                        return true;
                    }
                }
                return false;
            }, TimeSpan.FromSeconds(15)).SuppressCancellationThrow();
            LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到等待我方回合状态");
            _nextState = GameBattleState.WAITING_FOR_OWN_TURN;
            _hasOpitonToDo = true;
            return;
        }

        /// <summary>
        /// 等待己方回合开始
        /// </summary>
        /// <returns></returns>
        private async UniTask WaittingForOwnTurn()
        {
            _nextState = GameBattleState.WAITING_FOR_OWN_TURN;
            await UniTask.Delay(3000);
            if (HsBgAI.chooseHeroPrev)
            {
                HsBgAI.chooseHeroPrev = false;
                if (GameState.Get() != null && GameState.Get().IsMulliganManagerActive())
                {
                    _nextState = GameBattleState.CHOOSE_HERO;
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到选择英雄状态");
                }
                else if (GameInfoUtils.IsBattlegroundShoppingPhase)
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到我方回合状态");
                    _nextState = GameBattleState.OWN_TURN;
                    return;
                }
            }
            else
            {
                if (GameInfoUtils.IsBattlegroundShoppingPhase)
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到我方回合状态");
                    _nextState = GameBattleState.OWN_TURN;
                    return;
                }
                else if (GameInfoUtils.IsBattlegroundBattlePhase)
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到对战回合状态");
                    _nextState = GameBattleState.BATTLE_TURN;
                    return;
                }
            }
        }

        /// <summary>
        /// 战旗对战-己方回合
        /// </summary>
        /// <returns></returns>
        private async UniTask OwnTurn()
        {
            _nextState = GameBattleState.OWN_TURN;

            // 维持分段自动投降：等选完英雄、进入我方招募回合（对局真正开始）后再投降，
            // 这样客户端会正常弹出结算界面并按第 8 名结算
            if (TryHandleAutoConcede()) return;

            // 状态切换检查
            if (TrySwitchToBattlePhase()) return;

            // 选择模式处理
            if (TryHandleChoiceMode())
            {
                await UniTask.Delay(3000);
                return;
            }

            // 摆烂逻辑处理
            if (lazzyAfterTop4.Value && TryLazzyAfterTop4()) return;

            // 操作可行性检查
            if (!ShouldExecuteActions()) return;

            // 执行游戏操作；成功提交后等服务器下发新选项包（ID 变化）再进入下一步
            int optionsPacketId = GetOptionsPacketId();
            if (ExecuteGameActions())
            {
                await WaitForOptionsRefresh(optionsPacketId);
            }
        }

        private static int GetOptionsPacketId()
        {
            try { return GameState.Get()?.GetOptionsPacket()?.ID ?? -1; }
            catch { return -1; }
        }

        /// <summary>
        /// 提交操作后等待选项包刷新（选项包 ID 变化），最多等 1.5 秒。
        /// 正常服务器 100~300ms 内就会下发新选项，比固定 1 秒更快，也避免用过期选项重复提交。
        /// </summary>
        private async UniTask WaitForOptionsRefresh(int previousPacketId)
        {
            if (previousPacketId < 0) return;
            const int maxWaitMs = 1500;
            int waited = 0;
            try
            {
                while (Running && !HsBgAI.paused && _nextState == GameBattleState.OWN_TURN && waited < maxWaitMs)
                {
                    var packet = GameState.Get()?.GetOptionsPacket();
                    if (packet == null || packet.ID != previousPacketId) return;
                    await UniTask.Delay(100);
                    waited += 100;
                }
            }
            catch
            {
                // 场景切换/对局结束瞬间查不到选项包，直接返回由下一轮状态机处理
            }
        }

        /// <summary>
        /// 维持分段自动投降：对局真正开始（进入我方招募回合）后再调用 Concede，
        /// 让游戏走正常的结算界面与名次结算；选英雄阶段直接 Concede 不会结束对局，
        /// 会导致反复等不到结算界面最后重启游戏。
        /// </summary>
        /// <returns>本回合已触发投降时返回 true</returns>
        private bool TryHandleAutoConcede()
        {
            if (!HsBgAI.needConcede) return false;
            // 同一局只触发一次（避免结算界面还没出现时下一轮又进来重复计数/重复 Concede）
            if (_autoConcedeRequested) return false;
            _autoConcedeRequested = true;

            if (HsBgAI.gameStartConcedeTimes > 10)
            {
                HsBgAI.gameStartConcedeTimes = 0;
                int prevCap = EffectiveLevelCap;
                // 只抬高运行期使用的值，不写回 HsBgAI.cfg（避免静默改用户配置）
                _levelCapExtra += 500;
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"[对局中] 投降次数超过10次，维持分段临时提升 [ {prevCap} ▲ {EffectiveLevelCap} ]（仅本次运行生效）");
            }
            else
            {
                HsBgAI.gameStartConcedeTimes++;
            }

            _nextState = GameBattleState.GAME_OVER;
            LogPrintUtils.Info(Utils.GetCallingMethod(), "[对局中] 触发自动投降");
            GameState.Get()?.Concede();
            return true;
        }

        /// <summary>
        /// 状态切换检查
        /// </summary>
        /// <returns></returns>
        private bool TrySwitchToBattlePhase()
        {
            if (!GameInfoUtils.IsBattlegroundBattlePhase) return false;

            LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到对战回合状态");
            _nextState = GameBattleState.BATTLE_TURN;
            return true;
        }

        /// <summary>
        /// 选择模式处理
        /// </summary>
        /// <returns></returns>
        private bool TryHandleChoiceMode()
        {
            if (GameState.Get()?.IsInChoiceMode() != true) return false;

            if (MulliganManager.Get() != null)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "选择英雄");
                _nextState = GameBattleState.CHOOSE_HERO;
            }
            else
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "选择卡牌");
                BotUtils.ChooseBattlegroundCard();
            }
            return true;
        }

        /// <summary>
        /// 摆烂逻辑处理
        /// </summary>
        /// <returns></returns>
        private bool TryLazzyAfterTop4()
        {
            // 摆烂一轮后投降
            if (HsBgAI.lazzyGameCount >= 1)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "卖完卡牌之后，一轮没死，投降！");
                GameState.Get()?.Concede();
                return true;
            }

            // 检查淘汰玩家
            var leaderboard = PlayerLeaderboardManager.Get();
            if (leaderboard == null) return false;

            int deadCount = leaderboard.GetAllTiles().Count(p => p.Entity?.GetCurrentHealth() <= 0);
            if (deadCount < 4) return false;

            // 执行摆烂操作
            if (GameInfoUtils.OwnMinions.Count > 0 && BotUtils.SellAllCard())
            {
                if (!HsBgAI.lazzyGameFirstPrint)
                {
                    HsBgAI.lazzyGameFirstPrint = true;
                    HsBgAI.lazzyGameCount++;
                    LogPrintUtils.Info(Utils.GetCallingMethod(),
                        $"当前已有{deadCount}人淘汰，开始摆烂...{HsBgAI.lazzyGameCount}");
                }
                return true;
            }
            return false;
        }

        /// <summary>
        /// 操作可行性检查
        /// </summary>
        /// <returns></returns>
        private bool ShouldExecuteActions()
        {
            if (_hasOpitonToDo) return true;

            // 招募回合主循环约 300ms 一次，按时间节流：约 0.8 秒最多检查一次手牌，
            // 不再用“每 10 次循环才检查”的计数方式（原来 1 秒一次等于 10 秒才检查一次）
            var now = DateTime.UtcNow;
            if ((now - _lastActionCheckUtc).TotalMilliseconds < 800) return false;
            _lastActionCheckUtc = now;

            bool hasAction = GameInfoUtils.OwnHands.Any(item =>
                item.GetEntity()?.GetCard() is { } card &&
                GameInfoUtils.CardIsCanBeUsed(card)
            );

            if (hasAction)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"检测到可操作手牌，数量: {GameInfoUtils.OwnHands.Count}");
                _hasOpitonToDo = true;
                return true;
            }

            if ((now - _lastNoActionLogUtc).TotalSeconds >= 10)
            {
                _lastNoActionLogUtc = now;
                LogPrintUtils.Info(Utils.GetCallingMethod(), $"已无操作可执行{_curStateTimes}");
            }
            return false;
        }

        /// <summary>
        /// 执行游戏操作
        /// </summary>
        /// <returns>成功提交了一个操作时返回 true</returns>
        private bool ExecuteGameActions()
        {
            try
            {
                var actions = new Func<bool>[]
                {
                    () =>
                    BotUtils.Upgrade(),
                    BotUtils.BuyCard,
                    BotUtils.SellCardWhenFull,
                    BotUtils.PlayCard,
                    BotUtils.Refresh,
                    BotUtils.UseHeroPower
                };

                foreach (var action in actions)
                {
                    if (!action.Invoke()) continue;

                    LogPrintUtils.Info(Utils.GetCallingMethod(), $"{action.Method.Name} <== 成功");
                    return true;
                }

                // 无操作可执行
                if (!BotUtils.HandCardCanPlay())
                {
                    LogPrintUtils.Info(Utils.GetCallingMethod(), "等待回合结束...");
                    _hasOpitonToDo = false;
                }
                return false;
            }
            catch (NullReferenceException ex)
            {
                LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                LogPrintUtils.Info(Utils.GetCallingMethod(), "状态异常，切换到对战回合");
                _nextState = GameBattleState.BATTLE_TURN;
                return false;
            }
        }

        /// <summary>
        /// 战旗对战-战斗回合
        /// </summary>
        /// <returns></returns>
        private async UniTask BattleTurn()
        {
            _nextState = GameBattleState.BATTLE_TURN;
            LogPrintUtils.Info(Utils.GetCallingMethod(), "进入战斗回合");
            gameInfo.AllRunTime += (long)HsBgAI.stopwatch.Elapsed.TotalSeconds;
            gameInfo = GetGameInfo();
            // 标记需要保存
            MarkDirty();
            HsBgAI.stopwatch.Restart();
            var (isCanceled, _) = await AsyncUtil.WaitForAsync(async UniTask<bool> () =>
            {
                try
                {
                    if (GameInfoUtils.IsBattlegroundShoppingPhase)
                    {
                        LogPrintUtils.Info("HsBgAI.Ai.ProcessTree.BattleTurn".PadRight(40), "切换到我方回合状态");
                        _nextState = GameBattleState.OWN_TURN;
                        _hasOpitonToDo = true;
                        await UniTask.Delay(3000);
                        return true;
                    }
                    // GameState 在对局结束/断线重连的瞬间可能为 null（日志里表现为
                    // BattleTurn 的 lambda 抛 NullReferenceException），此时继续等待即可
                    if (GameState.Get()?.IsGameOverNowOrPending() == true)
                    {
                        LogPrintUtils.Info("HsBgAI.Ai.ProcessTree.BattleTurn".PadRight(40), "切换到游戏结束状态");
                        _nextState = GameBattleState.GAME_OVER;
                        return true;
                    }
                    return false;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 对局结束/场景切换的瞬间，Unity 对象可能已被销毁（MissingReferenceException），
                    // 或 GameState 内部状态不完整；此时继续等待即可，不要让异常穿透 WaitForAsync
                    // 导致整个轮询提前结束、AI 卡在 BATTLE_TURN。
                    LogPrintUtils.Warning(Utils.GetCallingMethod(),
                        $"战斗回合轮询异常，继续等待：{ex.GetType().Name} {ex.Message}");
                    return false;
                }
            }, TimeSpan.FromMinutes(2)).SuppressCancellationThrow();
            if (isCanceled)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "战斗回合方法超时");
            }
        }

        /// <summary>
        /// 游戏结束
        /// </summary>
        /// <returns></returns>
        private async UniTask GameOver()
        {
            _nextState = GameBattleState.GAME_OVER;
            LogPrintUtils.Info(Utils.GetCallingMethod(), "游戏结束");
            await UniTask.Delay(3000);
            LogPrintUtils.Info(Utils.GetCallingMethod(), $"matchFirstRecord: {HsBgAI.matchFirstRecord}");
            var (isCanceled, hitbox) = await AsyncUtil.WaitForSync(
                () => EndGameScreen.Get()?.m_hitbox,
                TimeSpan.FromSeconds(30)).SuppressCancellationThrow();
            var clicked = false;
            if (hitbox != null)
            {
                // 记录一些信息
                if (HsBgAI.matchFirstRecord)
                {
                    HsBgAI.matchFirstRecord = false;
                    gameInfo.AllRunTime += (long)HsBgAI.stopwatch.Elapsed.TotalSeconds;
                    gameInfo = GetGameInfo();
                    // 标记需要保存
                    MarkDirty();
                    HsBgAI.stopwatch.Restart();
                }
                await UniTask.Delay(3000);

                // 这 3 秒里结算界面可能已经关闭（组件被 Unity 销毁），
                // 直接点旧的 m_hitbox 会在 PegUIElement.IsScrolling() 里抛
                // NullReferenceException（Component.get_gameObject）。
                // 因此延迟后重新取一次，并确认对象仍然有效再点击。
                try
                {
                    var clickTarget = EndGameScreen.Get()?.m_hitbox;
                    if (clickTarget != null && clickTarget.isActiveAndEnabled)
                    {
                        clickTarget.TriggerPress();
                        clickTarget.TriggerRelease();
                        clicked = true;
                    }
                    else
                    {
                        LogPrintUtils.Info(Utils.GetCallingMethod(), "结算按钮已失效，跳过点击");
                    }
                }
                catch (Exception ex)
                {
                    LogPrintUtils.Exception(Utils.GetCallingMethod(), ex);
                }
            }
            if (isCanceled)
            {
                LogPrintUtils.Info(Utils.GetCallingMethod(), "游戏结束方法超时");
            }
            else
            {
                // 等待游戏离开EndGameScreen
                await UniTask.Delay(3000);
            }
            // 刷新未完成的任务
            await BotUtils.RefreshUnfinishedQuest();
            if (enableClaimReward.Value)
            {
                // 领取成就奖励
                await BotUtils.ClaimAchievementReward();
                // 领取战令奖励
                await BotUtils.ClaimBattlePassReward();
            }

            // 结算收尾做完后再确认是否真正离开对局结束状态（此时距点击已过去约 6~10 秒，
            // 正常结算通常已切回主界面，轮询会立刻返回；不再额外拖慢每次结算）。
            // 拿到并点击了按钮不代表结算真的完成：如果 GameState 仍报告对局结束，
            // 下一轮 NextStep 还会回到 GAME_OVER。此时不能清零卡死计数，否则每轮
            // “点击成功”都会把计数清零，兜底永远触发不了。
            if (hitbox == null)
            {
                // 30 秒内没有拿到结算界面按钮：GameState 报告对局结束，但界面上
                // 根本没有结算按钮可点。下一轮 NextStep 又会因为同一个结束状态
                // 回到 GAME_OVER，形成“游戏结束/领取战令”无限循环且永不开始新对局。
                MarkGameOverStuck("未取到结算界面");
            }
            else if (!clicked)
            {
                MarkGameOverStuck("点击时结算按钮已失效");
            }
            else if (await WaitForLeaveGameOver())
            {
                ClearGameOverStuck();
            }
            else
            {
                MarkGameOverStuck("点击结算按钮后仍停留在对局结束状态");
            }
            LogPrintUtils.Info(Utils.GetCallingMethod(), "切换到无效状态");
            _nextState = GameBattleState.INVALID;
        }

        /// <summary>
        /// 点击结算按钮后，等待游戏真正离开“对局结束”状态。
        /// GameState 短暂取不到时按“尚未离开”处理，避免误判后过早清零卡死计数。
        /// </summary>
        private static async UniTask<bool> WaitForLeaveGameOver()
        {
            var interval = TimeSpan.FromMilliseconds(500);
            var deadline = DateTime.UtcNow + GameOverLeaveWait;
            while (true)
            {
                try
                {
                    var gameState = GameState.Get();
                    if (gameState != null && !gameState.IsGameOverNowOrPending())
                        return true;
                }
                catch
                {
                    // 场景切换瞬间 GameState 可能不完整，继续等待
                }

                var remain = deadline - DateTime.UtcNow;
                if (remain <= TimeSpan.Zero) return false;
                await UniTask.Delay(remain < interval ? remain : interval);
            }
        }

        /// <summary>
        /// 结算未完成时的处理：累计次数并记录卡了多久；连续失败达到上限后忽略
        /// GameState 残留的对局结束标志，长时间仍卡住则重启游戏（由中控重新拉起）。
        /// </summary>
        private void MarkGameOverStuck(string reason)
        {
            _gameOverStuckTimes += 1;
            if (_gameOverStuckSince == DateTime.MinValue)
                _gameOverStuckSince = DateTime.Now;

            var stuckFor = DateTime.Now - _gameOverStuckSince;
            LogPrintUtils.Warning(Utils.GetCallingMethod(),
                $"结算未完成（{reason}，第 {_gameOverStuckTimes} 次，已持续 {stuckFor.TotalSeconds:F0} 秒）");

            // 把卡死次数与原因写入 Monitor，中控可直接据此判定「结算空转」，无需再扫日志
            gameInfo.StuckCount = _gameOverStuckTimes;
            gameInfo.LastError = $"结算未完成（{reason}，第 {_gameOverStuckTimes} 次）";
            SaveGameInfoSync();

            if (!_ignoreStaleGameOver && _gameOverStuckTimes >= GameOverStuckLimit)
            {
                _ignoreStaleGameOver = true;
                LogPrintUtils.Warning(Utils.GetCallingMethod(),
                    $"连续 {_gameOverStuckTimes} 次结算未完成，忽略残留的对局结束状态，重新寻找对局");
            }

            if (!_gameRestartRequested && stuckFor >= GameOverStuckRestartAfter)
            {
                _gameRestartRequested = true;
                LogPrintUtils.Warning(Utils.GetCallingMethod(),
                    $"结算流程已卡住 {stuckFor.TotalMinutes:F0} 分钟，重启游戏");
                Utils.QuitAfter(5000);
            }
        }

        /// <summary>
        /// 结算成功或已开始新对局时，清空卡死计数与忽略标志。
        /// </summary>
        private void ClearGameOverStuck()
        {
            var hadVisibleState = _gameOverStuckTimes != 0 || gameInfo.StuckCount != 0
                || !string.IsNullOrEmpty(gameInfo.LastError);
            _gameOverStuckTimes = 0;
            _gameOverStuckSince = DateTime.MinValue;
            _ignoreStaleGameOver = false;
            if (hadVisibleState)
            {
                gameInfo.StuckCount = 0;
                gameInfo.LastError = "";
                SaveGameInfoSync();
            }
        }

        /// <summary>
        /// 刷新 Monitor JSON 里给中控做诊断的字段（State / LastProgressAt / StuckCount / Paused）。
        /// stateChanged=true 时更新 LastProgressAt；只在该字段确实变化时落盘，避免主循环每轮重写文件。
        /// </summary>
        public void RefreshMonitorDiagnostics(bool stateChanged)
        {
            var changed = false;
            var stateText = Utils.TranslateBattleGroundState(_state);
            if (gameInfo.State != stateText)
            {
                gameInfo.State = stateText;
                changed = true;
            }
            if (gameInfo.Paused != HsBgAI.paused)
            {
                gameInfo.Paused = HsBgAI.paused;
                changed = true;
            }
            if (gameInfo.StuckCount != _gameOverStuckTimes)
            {
                gameInfo.StuckCount = _gameOverStuckTimes;
                changed = true;
            }
            if (stateChanged && !HsBgAI.paused)
            {
                gameInfo.LastProgressAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                changed = true;
            }
            if (changed)
                SaveGameInfoSync();
        }

        /// <summary>
        /// 记录最近一次异常到 Monitor（内容相同不重复落盘）
        /// </summary>
        public void SetMonitorError(string error)
        {
            error = error ?? "";
            if (gameInfo.LastError == error) return;
            gameInfo.LastError = error;
            gameInfo.StuckCount = _gameOverStuckTimes;
            SaveGameInfoSync();
        }

        /// <summary>
        /// 游戏报错
        /// </summary>
        /// <returns></returns>
        private void FatalError()
        {
            LogPrintUtils.Info(Utils.GetCallingMethod(), "游戏出现错误");
            HsBgAI.updateRequired = ReconnectMgr.Get().UpdateRequired;
            if (HsBgAI.updateRequired)
                Utils.SaveErrorJsonData();
            // 延迟退出放到后台线程，避免阻塞主线程（这段时间游戏仍可正常显示提示）
            Utils.QuitAfter(11451, 114514);
        }

        /// <summary>
        /// 获取游戏信息
        /// </summary>
        /// <returns></returns>
        public GameInfo GetGameInfo()
        {
            GameInfo newObj = new GameInfo();
            // 保留给中控诊断/命令通道用的字段
            newObj.State = gameInfo.State;
            newObj.LastProgressAt = gameInfo.LastProgressAt;
            newObj.StuckCount = gameInfo.StuckCount;
            newObj.LastError = gameInfo.LastError;
            newObj.Paused = HsBgAI.paused;
            newObj.CommandAckSeq = gameInfo.CommandAckSeq;
            newObj.LastCommand = gameInfo.LastCommand;
            NetCache netCacheData = NetCache.Get();
            var gold = (int)(ServiceManager.Get<CurrencyManager>()?.GetBalance(CurrencyType.GOLD) ?? 0);
            if (netCacheData != null)
            {
                newObj.Collection = $"金币({gold}) 粉尘({netCacheData.GetArcaneDustBalance()}) 门票({netCacheData.GetArenaTicketBalance()})";
            }
            RewardTrackManager rewardTrackManager = RewardTrackManager.Get();
            if (rewardTrackManager != null)
            {
                RewardTrack rewardTrack = rewardTrackManager.GetRewardTrack(Assets.Global.RewardTrackType.GLOBAL);
                if (rewardTrack != null)
                {
                    newObj.Level = rewardTrack.TrackDataModel.Level;
                    newObj.Xp = rewardTrack.TrackDataModel.Xp;
                    newObj.XpNeeded = rewardTrack.TrackDataModel.XpNeeded;
                }
            }
            newObj.StandardInfo = BotUtils.GetRankInfo(VisualsFormatType.VFT_STANDARD);
            newObj.WildInfo = BotUtils.GetRankInfo(VisualsFormatType.VFT_WILD);
            newObj.TwistInfo = BotUtils.GetRankInfo(VisualsFormatType.VFT_TWIST);
            if (newObj.Level > 0)
            {
                int total;
                if (newObj.Level > 130)
                    total = GameInfoUtils.AllNeedXpArr[129] + (newObj.Level - 130) * 1500 + newObj.Xp;
                else
                    total = GameInfoUtils.AllNeedXpArr[newObj.Level - 1] + newObj.Xp;
                newObj.AllRunTime = gameInfo.AllRunTime;
                newObj.AllGetXp = gameInfo.AllGetXp;
                newObj.PerHourXp = gameInfo.PerHourXp <= 10 ? 500 : gameInfo.PerHourXp;
                newObj.AllXp = total;
                newObj.FullXpNeeded = newObj.AllXpNeeded - newObj.AllXp;
                int hour = newObj.FullXpNeeded / (gameInfo.PerHourXp <= 10 ? 500 : gameInfo.PerHourXp);
                newObj.FullTimeNeeded = hour == 0 ? "恭喜满级" : $"{hour / 24}天{hour % 24}小时";
                TimeSpan ts1 = DateTime.Now - Convert.ToDateTime(PluginInfo.GAME_VERSION_START_TIME);
                TimeSpan ts2 = Convert.ToDateTime(PluginInfo.GAME_VERSION_END_TIME) - DateTime.Now;
                newObj.PassportEnd = $"{PluginInfo.CURRENT_VERSION_DURATION_STR} 已过{ts1.Days}天{ts1.Hours}小时{ts1.Minutes}分 还剩{ts2.Days}天";
                GameSaveDataManager.Get().GetSubkeyValue(GameSaveKeyId.BACON, GameSaveKeySubkeyId.BACON_HEROES_PICKED_COUNT, out List<long> HeroesPickedCount);
                GameSaveDataManager.Get().GetSubkeyValue(GameSaveKeyId.BACON, GameSaveKeySubkeyId.BACON_TOP_4_FINISHES, out long Top4Finishes);
                int top4Finishes = (int)Top4Finishes - 1;
                int rating = BaconLobbyMgr.Get()?.GetBattlegroundsActiveGameModeRating() ?? 0;
                newObj.BattlegroundsInfo = $"{rating} {HeroesPickedCount.Sum()}场 前四: {top4Finishes}";
                // 每日/每周任务（任务说明 / 进度 / 奖励）；取不到时沿用上一次结果，避免被空列表覆盖
                var dailyQuests = BotUtils.GetQuestInfos(Assets.QuestPool.QuestPoolType.DAILY);
                newObj.DailyQuests = dailyQuests.Count > 0 ? dailyQuests : (gameInfo.DailyQuests ?? new List<QuestInfo>());
                var weeklyQuests = BotUtils.GetQuestInfos(Assets.QuestPool.QuestPoolType.WEEKLY);
                newObj.WeeklyQuests = weeklyQuests.Count > 0 ? weeklyQuests : (gameInfo.WeeklyQuests ?? new List<QuestInfo>());
                // 旅途任务（SPJ）：读取成功但当前没有旅途任务时存空列表（活动结束后要能消失），读取失败才沿用旧值
                var journeyQuests = BotUtils.GetJourneyQuestInfos(out var journeyOk);
                newObj.JourneyQuests = journeyOk ? journeyQuests : (gameInfo.JourneyQuests ?? new List<QuestInfo>());
            }
            return newObj;
        }
    }
}