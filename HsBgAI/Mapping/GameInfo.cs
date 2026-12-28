namespace HsBgAI.Mapping
{
    /// <summary>每日/每周任务表格的一行（任务说明、进度、奖励）；旅途任务额外带 Title/Note/Objectives</summary>
    public class QuestInfo
    {
        public string Description = "";
        public string Progress = "";
        public string Reward = "";
        /// <summary>旅途任务标题（如「荡平战场」）；每日/每周任务为空</summary>
        public string Title = "";
        /// <summary>旅途任务附加说明（如「(计数加成：...)」）；每日/每周任务为空</summary>
        public string Note = "";
        /// <summary>旅途任务分项目标：每个目标含进度/说明，分隔项（或/和）放在 Connector；每日/每周任务为空列表</summary>
        public System.Collections.Generic.List<JourneyObjective> Objectives = new System.Collections.Generic.List<JourneyObjective>();
    }

    /// <summary>旅途任务的一个目标项或连接词（或/和）</summary>
    public class JourneyObjective
    {
        public string Progress = "";
        public string Description = "";
        /// <summary>非空表示这是目标之间的连接词（或/和），Progress/Description 为空</summary>
        public string Connector = "";
    }

    public class GameInfo
    {
        public bool UpdateRequired = false;
        public bool TemporarilyClosed = false;
        /// <summary>连续「无法通过暴雪战网服务进行登录」次数（跨重启累计，登录成功后清零）</summary>
        public int Level = 0;
        public int Xp = 0;
        public int XpNeeded = 0;
        public int AllXp = 0;
        public int FullXpNeeded = 0;
        public int AllXpNeeded = 602200;
        public string FullTimeNeeded = "";
        public string Collection = "";
        public string PassportEnd = "";
        public string BattlegroundsInfo = "";
        public string StandardInfo = "";
        public string WildInfo = "";
        public string TwistInfo = "";
        /// <summary>每日任务列表（任务说明 / 进度 / 奖励）</summary>
        public System.Collections.Generic.List<QuestInfo> DailyQuests = new System.Collections.Generic.List<QuestInfo>();
        /// <summary>每周任务列表（任务说明 / 进度 / 奖励）</summary>
        public System.Collections.Generic.List<QuestInfo> WeeklyQuests = new System.Collections.Generic.List<QuestInfo>();
        /// <summary>旅途任务列表（Seasonal Player Journey / SPJ，任务说明 / 进度 / 奖励）</summary>
        public System.Collections.Generic.List<QuestInfo> JourneyQuests = new System.Collections.Generic.List<QuestInfo>();

        // 以下为给中控（HsBot）做状态/健康诊断用的字段；插件是 Monitor JSON 的唯一写入方
        /// <summary>当前状态机状态（如「我方回合」「游戏结束」）</summary>
        public string State = "";
        /// <summary>最近一次状态推进时间（yyyy-MM-dd HH:mm:ss）；暂停时不更新</summary>
        public string LastProgressAt = "";
        /// <summary>连续结算未完成次数（与插件内部卡死计数一致）</summary>
        public int StuckCount = 0;
        /// <summary>最近一次错误/结算未完成原因；恢复正常后清空</summary>
        public string LastError = "";
        /// <summary>是否处于中控命令暂停状态</summary>
        public bool Paused = false;
        /// <summary>最后已执行的命令 Seq，用于持久化命令去重（防止重启后重复执行旧命令）</summary>
        public long CommandAckSeq = 0;
        /// <summary>最后执行的命令名（调试用）</summary>
        public string LastCommand = "";

        private long _allRunTime = 0;
        private int _perHourXp = 0;
        private int _allGetXp = 0;
        public long AllRunTime
        {
            get => _allRunTime;
            set
            {
                _allRunTime = value;
                float t = value / 3600;
                if (t > 0) PerHourXp = (int)(AllGetXp / t);
                else PerHourXp = 0;
                if (PerHourXp <= 10) PerHourXp = 500;
                PerHourXpStr = $"{PerHourXp}/小时";
                AllRunTimeText = (value / 3600).ToString("F2");
            }
        }
        public string AllRunTimeText = "";
        public int PerHourXp
        {
            get => _perHourXp;
            set
            {
                _perHourXp = value;
                if (_perHourXp <= 10) _perHourXp = 500;
                PerHourXpStr = $"{_perHourXp}/小时";
            }
        }
        public string PerHourXpStr = "";
        public int AllGetXp
        {
            get => _allGetXp;
            set
            {
                _allGetXp = value;
                float t = (float)AllRunTime / 3600;
                if (t > 0) PerHourXp = (int)(_allGetXp / t);
                else PerHourXp = 0;
                if (PerHourXp <= 10) PerHourXp = 500;
            }
        }
    }
}