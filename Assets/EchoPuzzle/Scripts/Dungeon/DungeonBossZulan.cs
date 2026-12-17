using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · Boss 挑战】巨像祖兰（第十四周 · 按组长补充文档重做）。
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 一、boss 本体
    /// ══════════════════════════════════════════════════════════════
    ///   血量 / 移速 / 碰撞范围 / 三阶段全部沿用 BossShaman 的 prefab 数值（不在代码里写死）。
    ///   ★ 代码里的字段默认值已经按 BossZulan.prefab 实际序列化的数字对齐（interval 2~4、
    ///     phase2IntervalScale 1、minGapBetweenCasts 0、wanderRadius 12、sightPause 1~4），
    ///     这样"直接 AddComponent 出来的新实例"和"拖 prefab 出来的实例"手感一致。
    ///   转阶段只给"回蓝 + 护盾回满"，**不给回血**（组长已把回血删掉）。
    ///
    ///   主动技能（套用"每个技能独立冷却、互相解耦"的模板）：
    ///     · 重型火炮 —— 参考曼陀罗的毒液飞针：朝四周打一整圈子弹（一波 18 发，弹体很粗）
    ///     · 轻型火炮 —— 每 0.1 秒朝一个随机方向打一发，持续 6 秒，**6 秒后才开始转 CD**；
    ///       **进入二阶段后取消冷却、永久持续**（参考曼陀罗进二阶段常驻的陀罗轮转），
    ///       三阶段起只在"朝向玩家的 180° 扇形"里选角度
    ///     · 强力子母弹 —— **二阶段起**才会放：打出一枚大型圆形子弹（伤害 4），
    ///       只要它还活着就一直朝四周吐 4 发小子弹（每发伤害 1），吐出的方向每圈偏转，
    ///       小子弹继承主弹的推进速度，形成陀罗轮转那样的旋涡；CD 系数 4
    ///   （爆弹陷阱按文档要求不做）
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 二、浮游炮（五台，和 boss 主动技能完全独立）
    /// ══════════════════════════════════════════════════════════════
    ///   每台浮游炮都有：内置编号、currentInstruction、三种状态（旋转 / 自由 / 指令）。
    ///   旋转状态下始终绕 boss **逆时针**旋转，回槽时按编号回到自己的槽位。
    ///
    ///   指令循环：开局随机 2~4 秒 → **第一条固定「全自动追击」**，
    ///   之后每次抽指令都**不与上一条真指令重复**（「待命」只是两条之间的过渡，不算）；
    ///   进入三阶段后，下一条非待命指令**强制**为全自动追击（只强制一次）。
    ///   → 全自动追击按时间收手（16~24 秒）；
    ///     突破 / 旋转**不看时间**，齐射打满次数（突破 2 轮 / 旋转 4 轮）后隔 1 秒自动发「待命」
    ///   → 再随机 2~4 秒 → 再发下一条，如此循环。每次发指令都会覆盖所有浮游炮的 currentInstruction。
    ///
    ///   全自动追击：在玩家周围 10~14 米圆环上取点 → 飞过去 → **停 0.5 秒** → 开火一次
    ///     → 一阶段 2~4 秒 / 二阶段 1~2 秒 / 三阶段 0.5~1 秒取下一个点；
    ///     开火 2~3 次（二阶段 2~4 次）后瞬移回 boss 旋转；若指令仍是追击，随机 2~4 秒后再出去。
    ///   突破阵型：瞬移到 boss 与玩家连线的中垂线上排成直线（间距 2 米），
    ///     **最中间那台按"自己 -> 玩家当前位置"当场对准（没有角速度、没有平滑），
    ///     其余几台与它平行**；进阵先停 1 秒，然后每隔 3 秒齐射一次（位置不变），
    ///     这一阵型的激光预警时间 1.5 秒。
    ///   旋转阵型：保持旋转，每 1.5 秒全体齐射一次，瞄准方向 = boss → 该浮游炮的射线（向外放射），
    ///     激光预警时间同为 1.5 秒。
    ///
    ///   ★ 浮游炮瞬移（回槽 / 进突破阵型）时会放两团纯红爆炸特效：
    ///     一团留在原位，一团挂在浮游炮身上跟着走；最大半径 0.8 米、持续 0.3 秒、不打伤害。
    ///
    ///   ★ 两种阵型的"一次开火"都是**全队同一帧一起打**，而且这一轮用子弹还是激光
    ///     只掷一次（全队统一）；同一条指令里的不同轮次可以不一样。
    ///     全自动追击不受这条约束，每台各自掷。
    ///
    ///   激光：发射前显示预警轨迹（追击 1 秒 / 突破与旋转 1.5 秒），**只有发射那一瞬造成伤害**；
    ///     光束显示 0.3 秒并在这段时间里渐渐淡出（纯红、初始完全不透明）。
    ///     旋转阵型的激光会跟着浮游炮一起转（预警线和射线一起扫过，同为逆时针）；
    ///     方向每帧按"boss → 这台浮游炮"的几何现算，boss 走动也不会错位。
    ///     全自动追击 / 突破阵型的激光一旦出现就不再改方向。
    ///   弹药概率：激光 / 子弹各 50%。
    ///   二阶段起：子弹 3 发 → 5 发；扇形总张角 60° → 120°（发间角恒为 30°）；
    ///     激光宽度 0.5 → 0.75。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Boss Zulan")]
    public sealed class DungeonBossZulan : MonoBehaviour
    {
        // ================================================================== 枚举

        private enum BossSkill
        {
            HeavyCannon,    // 重型火炮
            LightCannon,    // 轻型火炮
            ClusterBullet,  // 强力子母弹（二阶段）
        }

        /// <summary>浮游炮当前执行的指令。</summary>
        public enum CannonInstruction
        {
            Standby      = 0,   // 待命
            AutoChase    = 1,   // 全自动追击
            Breakthrough = 2,   // 突破阵型
            Rotating     = 3,   // 旋转阵型
        }

        /// <summary>浮游炮的三种状态。</summary>
        private enum CannonState
        {
            Rotating,    // 绕 boss 旋转
            Moving,      // 自由状态：正飞向取好的点
            Aiming,      // 自由状态：已到位，正在停这 0.5 秒（到点才开火）
            Reloading,   // 自由状态：开完火 / 等下一次取点 / 等再次出击
            Formation,   // 突破阵型：站位不动，只调角度
        }

        // ================================================================== boss 节奏

        [Header("技能节奏（每个技能独立计时）")]
        [Min(0.2f)] public float intervalMin = 2f;
        [Min(0.3f)] public float intervalMax = 4f;

        [Range(0.3f, 1f)] public float phase2IntervalScale = 1f;

        [Min(0f)] public float minGapBetweenCasts = 0f;

        [Header("技能开关")]
        public bool enableHeavyCannon   = true;
        public bool enableLightCannon   = true;
        public bool enableClusterBullet = true;

        [Header("各技能冷却倍率")]
        [Min(0.1f)] public float intervalMulHeavy   = 2f;
        [Min(0.1f)] public float intervalMulLight   = 2f;
        [Min(0.1f)] public float intervalMulCluster = 4f;   // ★ 子母弹 CD 系数改为 4

        [Header("各技能占用窗口（秒）")]
        [Tooltip("重型火炮一帧打完全部子弹，不占窗口")]
        [Min(0f)] public float windowHeavy   = 0f;
        [Tooltip("轻型火炮要连续开火 6 秒，窗口必须覆盖这 6 秒")]
        [Min(0f)] public float windowLight   = 6f;
        [Tooltip("强力子母弹只放一轮主弹，不占窗口")]
        [Min(0f)] public float windowCluster = 0f;

        [Min(0.1f)] public float busyWindowScale = 1f;

        // ================================================================== 阶段

        [Header("阶段（数值沿用 BossShaman）")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6666667f;
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3333333f;

        [Tooltip("每次进入新阶段给玩家的回蓝（会乘层缩放）")]
        [Min(0)] public int phaseManaGift = 80;

        [Header("击杀奖励")]
        [Tooltip("击杀回蓝（会再乘层数缩放）")]
        [Min(0)] public int manaReward = 80;

        [Tooltip("击杀金币（总数，固定不随层数增长）")]
        [Min(0)] public int goldReward = 60;

        // ================================================================== 游走

        [Header("游走")]
        [Min(0.5f)] public float wanderRadius = 12f;
        [Min(0.05f)] public float arriveRadius = 0.35f;
        public Vector2 sightPause = new Vector2(1f, 4f);

        // ================================================================== 重型火炮

        [Header("重型火炮（一圈子弹）")]
        [Min(4)] public int heavyCount   = 18;
        [Min(1)] public int heavyDamage  = 3;
        [Min(1f)] public float heavySpeed = 7f;

        [Tooltip("重型火炮子弹的颜色：深蓝")]
        public Color heavyBulletColor = new Color(0.10f, 0.25f, 0.85f, 1f);
        [Tooltip("分几批打（每批转一点角度）")]
        [Min(1)] public int heavyWaves   = 1;
        [Min(0.02f)] public float heavyWaveGap = 0.3f;

        // ================================================================== 轻型火炮

        [Header("轻型火炮（持续 6 秒，每发随机方向）")]
        [Min(0.5f)] public float lightSeconds = 6f;

        [Tooltip("相邻两发之间的间隔（秒）")]
        [Min(0.02f)] public float lightStep  = 0.1f;

        [Min(1)] public int lightDamage      = 1;
        [Min(1f)] public float lightSpeed    = 6f;

        [Tooltip("三阶段时轻型火炮的开火扇形角度（度，以朝向玩家的方向为中心）")]
        [Range(10f, 360f)] public float lightFanPhase3Deg = 180f;

        [Tooltip("轻型火炮子弹的颜色：淡蓝")]
        public Color lightBulletColor = new Color(0.55f, 0.82f, 1f, 1f);

        // ================================================================== 强力子母弹

        [Header("强力子母弹（二阶段起）")]
        [Tooltip("主弹（大型圆形子弹）的弹径（米）")]
        [Min(0.1f)] public float clusterBigRadius = 0.6f;

        [Tooltip("主弹的攻击力")]
        [Min(1)] public int clusterDamage = 4;

        [Tooltip("主弹的飞行速度（米/秒）")]
        [Min(1f)] public float clusterSpeed = 3f;

        [Tooltip("主弹飞行途中每隔多久吐一圈小子弹（秒）")]
        [Min(0.05f)] public float clusterEmitInterval = 0.4f;

        [Tooltip("主弹 / 小子弹的存活时间（秒）：到点自然消失")]
        [Min(1f)] public float clusterBulletSeconds = 18f;

        [Tooltip("每圈吐几发小子弹（= 旋涡的臂数）")]
        [Min(1)] public int clusterEmitArms = 4;

        [Tooltip("小子弹的攻击力")]
        [Min(1)] public int clusterEmitDamage = 1;

        [Tooltip("小子弹的飞行速度（米/秒）")]
        [Min(0.5f)] public float clusterEmitSpeed = 5f;

        [Tooltip("小子弹的弹径（米）")]
        [Min(0.05f)] public float clusterEmitRadius = 0.2f;

        [Tooltip("每吐一圈，旋涡整体偏转多少度（陀罗轮转那种边转边射）")]
        public float clusterSwirlStepDeg = 14f;

        [Tooltip("子母弹的颜色：粉色（主弹与小子弹共用）")]
        public Color clusterBulletColor = new Color(1f, 0.4f, 0.55f, 1f);

        // ================================================================== 浮游炮：外观 / 旋转

        [Header("浮游炮 · 基础")]
        [Min(1)] public int cannonCount = 5;

        [Tooltip("绕 boss 旋转的半径（米）")]
        [Min(0.5f)] public float orbitRadius = 2.4f;

        [Tooltip("逆时针旋转速度（度/秒，正数 = 逆时针）")]
        public float orbitDegPerSecond = 45f;

        [Min(0.2f)] public float cannonHeight = 2f;
        [Min(0.1f)] public float cannonSize = 0.55f;

        [Tooltip("浮游炮本体的颜色：纯红（子弹另有颜色，见下面 cannonBulletColor）")]
        public Color cannonColor = new Color(1f, 0f, 0f, 1f);

        // ================================================================== 浮游炮：指令调度

        [Header("浮游炮 · 指令调度")]
        [Tooltip("开局等多久发第一条指令（秒）")]
        public Vector2 startDelay = new Vector2(2f, 4f);

        [Tooltip("发「待命」之后，隔多久发下一条指令（秒）")]
        public Vector2 standbyGap = new Vector2(2f, 4f);

        [Tooltip("全自动追击指令的持续时间（秒）")]
        public Vector2 autoChaseHold = new Vector2(16f, 24f);

        [Tooltip("突破阵型指令的持续时间（秒）：任务书 8~12 秒")]
        public Vector2 breakthroughHold = new Vector2(8f, 12f);

        [Tooltip("旋转阵型指令的持续时间（秒）：任务书 8~12 秒")]
        public Vector2 rotatingHold = new Vector2(8f, 12f);

        // ================================================================== 浮游炮：全自动追击

        [Header("浮游炮 · 全自动追击（自由状态）")]
        [Tooltip("在玩家周围这个半径区间里随机取点（米）：任务书 10~14 米")]
        public Vector2 chaseRing = new Vector2(10f, 14f);

        [Min(0.5f)] public float chaseMoveSpeed = 15f;

        [Tooltip("飞抵新位置后先停多久再开火（秒）：任务书 0.5 秒")]
        [Min(0f)] public float chaseFireDelay = 0.5f;

        [Tooltip("一次自由状态开火几次（一阶段）")]
        public Vector2Int chaseShots = new Vector2Int(2, 3);

        [Tooltip("一次自由状态开火几次（二阶段起）")]
        public Vector2Int chaseShotsPhase2 = new Vector2Int(2, 4);

        [Tooltip("两次取点之间的间隔（秒，一阶段）：2~4 秒")]
        public Vector2 chaseFireGap = new Vector2(2f, 4f);

        [Tooltip("两次取点之间的间隔（秒，二阶段）：1~2 秒")]
        public Vector2 chaseFireGapPhase2 = new Vector2(1f, 2f);

        [Tooltip("两次取点之间的间隔（秒，三阶段）：0.5~1 秒")]
        public Vector2 chaseFireGapPhase3 = new Vector2(0.5f, 1f);

        [Tooltip("回槽之后隔多久再进入自由状态（秒）")]
        public Vector2 chaseReturnGap = new Vector2(2f, 4f);

        [Tooltip("取点至少离墙多远（米）：避免浮游炮卡在墙缝里")]
        [Min(0f)] public float chaseWallMargin = 0.8f;

        // ================================================================== 浮游炮：阵型射击

        [Header("浮游炮 · 突破阵型")]
        [Tooltip("相邻两台浮游炮的间距（米）")]
        [Min(0.2f)] public float breakthroughSpacing = 2f;

        [Tooltip("阵型内每次齐射的间隔（秒）：任务书 3 秒")]
        [Min(0.1f)] public float breakthroughFireInterval = 3f;

        [Tooltip("刚进入突破阵型后，隔多久才第一次齐射（秒）")]
        [Min(0f)] public float breakthroughFireDelay = 1f;

        [Tooltip("突破阵型齐射几次后自动收手（发待命）")]
        [Min(1)] public int breakthroughVolleys = 2;

        [Header("浮游炮 · 旋转阵型")]
        [Tooltip("每次齐射的间隔（秒）：任务书 1.5 秒")]
        [Min(0.1f)] public float rotatingFireInterval = 1.5f;

        [Tooltip("旋转阵型齐射几次后自动收手（发待命）")]
        [Min(1)] public int rotatingVolleys = 4;

        [Header("浮游炮 · 阵型收尾")]
        [Tooltip("齐射打满次数后，隔多久 boss 才发「待命」（秒）")]
        [Min(0f)] public float standbyAfterVolleysDelay = 1f;

        // ================================================================== 浮游炮：开火

        [Header("浮游炮 · 开火")]
        [Tooltip("每台浮游炮一次开火打几发子弹（一阶段）")]
        [Min(1)] public int cannonBullets = 3;

        [Tooltip("二阶段的子弹数")]
        [Min(1)] public int cannonBulletsPhase2 = 5;

        [Tooltip("子弹扇形的总张角（度，一阶段）：任务书 60°，5 发时相邻间隔 15°")]
        [Min(0f)] public float cannonBulletSpread = 60f;

        [Tooltip("子弹扇形的总张角（度，二阶段起）：任务书 120°")]
        [Min(0f)] public float cannonBulletSpreadPhase2 = 120f;

        [Min(1)] public int cannonBulletDamage = 1;
        [Min(1f)] public float cannonBulletSpeed = 8f;

        [Tooltip("浮游炮子弹的颜色：淡黄（和纯红的浮游炮本体区分开）")]
        public Color cannonBulletColor = new Color(1f, 0.95f, 0.55f, 1f);

        [Tooltip("每次开火是激光的几率（%）：激光 / 子弹各占一半")]
        [Range(0f, 100f)] public float cannonLaserChance = 50f;

        [Tooltip("激光蓄力（显示轨迹）时间，文档要求 1 秒")]
        [Min(0.1f)] public float cannonLaserCharge = 1f;

        [Tooltip("突破阵型下的激光预警时间（秒）：任务书 1.5 秒")]
        [Min(0.1f)] public float cannonLaserChargeBreakthrough = 1.5f;

        [Tooltip("旋转阵型下的激光预警时间（秒）：任务书 1.5 秒")]
        [Min(0.1f)] public float cannonLaserChargeRotating = 1.5f;

        [Min(1)] public int cannonLaserDamage = 3;
        [Min(1f)] public float cannonLaserLength = 40f;

        [Tooltip("激光宽度（米，一阶段）：任务书 0.5")]
        [Min(0.05f)] public float cannonLaserWidth = 0.5f;

        [Tooltip("二阶段激光宽度倍率（0.5 × 1.5 = 0.75）")]
        [Range(1f, 3f)] public float cannonLaserWidthPhase2 = 1.5f;

        [Tooltip("激光光束的显示时间（秒）：这段时间内渐渐淡出，伤害只结算生成那一瞬")]
        [Min(0.05f)] public float cannonLaserFireSeconds = 0.3f;

        // ================================================================== 浮游炮：瞬移爆炸

        [Header("浮游炮 · 瞬移爆炸特效")]
        [Tooltip("浮游炮瞬移时是否播爆炸特效")]
        public bool enableBlinkBlast = true;

        [Tooltip("爆炸特效的最大半径（米）")]
        [Min(0.1f)] public float blinkBlastRadius = 0.8f;

        [Tooltip("爆炸特效的核心半径（米）：从它一路长到最大半径")]
        [Min(0.02f)] public float blinkBlastCoreRadius = 0.4f;

        [Tooltip("爆炸特效的持续时间（秒）")]
        [Min(0.05f)] public float blinkBlastSeconds = 0.3f;

        [Tooltip("爆炸特效的颜色：纯红")]
        public Color blinkBlastColor = new Color(1f, 0f, 0f, 1f);

        [Tooltip("跟随浮游炮的那一团，球心比浮游炮中心高多少（米）")]
        public float blinkBlastFollowLift = 0.3f;

        // ================================================================== 其它

        [Header("出弹点")]
        [Min(0.2f)] public float fireHeight = 1.8f;

        [Header("调试")]
        public bool debugLog = true;

        // ================================================================== 运行时

        private sealed class SkillSlot
        {
            public BossSkill skill;
            public float     timer;
        }

        private sealed class Cannon
        {
            public int index;
            public GameObject go;

            public CannonInstruction instruction = CannonInstruction.Standby;
            public CannonState       state       = CannonState.Rotating;

            public float angle;              // 当前绕 boss 的角度（弧度）
            public float slotAngle;          // 自己的槽位角度

            public Vector3 pos;

            // 自由状态
            public Vector3 moveTarget;
            public int     shotsDone;
            public int     shotsTarget;
            public bool    waitingRedeploy;
            public float   timer;
        }

        private readonly List<SkillSlot> m_Slots   = new List<SkillSlot>(4);
        private readonly List<Cannon>    m_Cannons = new List<Cannon>(8);

        private PuzzleMonster    m_Monster;
        private DungeonEnemy     m_Enemy;
        private PlayerController m_Player;

        private float m_ManaScale = 1f;

        private bool  m_Phase2;
        private bool  m_Phase3;
        private bool  m_Rewarded;

        private float m_NextCastAllowed;
        private float m_BusyUntil;

        // 指令调度
        private float m_InstructionTimer;
        private bool  m_Issued;              // 当前这条指令是否已经发出
        private bool  m_AnyRealIssued;       // 是否已经发过至少一条真指令（用来固定第一条）
        private CannonInstruction m_LastReal = CannonInstruction.Standby;   // 上一条真指令
        private CannonInstruction m_CurrentReal = CannonInstruction.Standby;// 当前正在执行的真指令
        private bool  m_ForceAutoChaseNext;  // 三阶段：下一条真指令强制成全自动追击（只生效一次）

        // 阵型齐射次数收尾（突破 2 轮 / 旋转 4 轮）
        private int   m_VolleysDone;         // 当前这条阵型指令已经齐射了几轮
        private float m_PendingStandby = -1f;// >=0 表示"倒计时结束就发待命"

        // 阵型齐射（旋转阵型 / 突破阵型共用一个节拍）
        private float m_VolleyTimer;

        // 轻型火炮
        private bool  m_LightFiring;
        private float m_LightEndTime;
        private float m_LightAccum;

        // 轻型火炮是否已经切成"常驻"（进二阶段时置真，之后就再也不停，参考曼陀罗的陀罗轮转）
        private bool  m_LightPermanent;

        public bool IsPhase2 => m_Phase2;
        public bool IsPhase3 => m_Phase3;

        // ================================================================== 初始化

        public void Setup(PuzzleMonster monster, DungeonEnemy enemy)
        {
            m_Monster = monster;
            m_Enemy   = enemy;

            m_ManaScale = DungeonBuffState.ManaStageScale;

            m_Slots.Clear();
            AddSlot(BossSkill.HeavyCannon,   enableHeavyCannon);
            AddSlot(BossSkill.LightCannon,   enableLightCannon);
            AddSlot(BossSkill.ClusterBullet, enableClusterBullet);

            int n = m_Slots.Count;

            for (int i = 0; i < n; i++)
            {
                float t = (i + Random.value) / Mathf.Max(1, n);

                m_Slots[i].timer = Mathf.Lerp(intervalMin,
                                              Mathf.Max(intervalMin, intervalMax),
                                              t);
            }

            m_Player = FindObjectOfType<PlayerController>();

            EnableRoam();
            SpawnCannons();

            // 开局随机 2~4 秒后发第一条指令
            m_InstructionTimer = RandomRange(startDelay);

            // false = 到点时"该发新指令"（此时还没发过待命）
            m_Issued = false;

            // 指令序列：第一条固定全自动追击；之后每条都不与**上一条真指令**重复
            // （「待命」是两条真指令之间的过渡，不算"上一条指令"）
            m_AnyRealIssued = false;
            m_LastReal = CannonInstruction.Standby;
            m_CurrentReal = CannonInstruction.Standby;
            m_ForceAutoChaseNext = false;
            m_VolleysDone = 0;
            m_PendingStandby = -1f;

            m_Monster.DungeonHealthChanged += OnHealthChanged;
        }

        private void OnDestroy()
        {
            if (m_Monster != null)
                m_Monster.DungeonHealthChanged -= OnHealthChanged;

            DestroyCannons();
        }

        private void AddSlot(BossSkill skill, bool enabled)
        {
            if (!enabled) return;
            m_Slots.Add(new SkillSlot { skill = skill });
        }

        private static float RandomRange(Vector2 range)
        {
            float lo = Mathf.Min(range.x, range.y);
            float hi = Mathf.Max(range.x, range.y);

            return Random.Range(lo, hi);
        }

        private static int RandomRangeInt(Vector2Int range)
        {
            int lo = Mathf.Min(range.x, range.y);
            int hi = Mathf.Max(range.x, range.y);

            return Random.Range(lo, hi + 1);
        }

        // ================================================================== 浮游炮：生成

        private void SpawnCannons()
        {
            DestroyCannons();

            int count = Mathf.Max(1, cannonCount);

            for (int i = 0; i < count; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = $"[Boss] 浮游炮 {i + 1}";

                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);

                go.transform.localScale = Vector3.one * Mathf.Max(0.1f, cannonSize);

                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.material = EchoRuntimeMaterials.AimOverlay(cannonColor);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }

                // 按编号顺序逆时针排在 boss 周围
                float slot = i * Mathf.PI * 2f / count;

                var c = new Cannon
                {
                    index     = i,
                    go        = go,
                    slotAngle = slot,
                    angle     = slot,
                    pos       = OrbitPos(slot),
                    instruction = CannonInstruction.Standby,
                    state       = CannonState.Rotating,
                };

                go.transform.position = c.pos;

                m_Cannons.Add(c);
            }
        }

        private void DestroyCannons()
        {
            for (int i = 0; i < m_Cannons.Count; i++)
            {
                if (m_Cannons[i].go != null) Destroy(m_Cannons[i].go);
            }

            m_Cannons.Clear();
        }

        private Vector3 OrbitPos(float angle)
        {
            Vector3 c = new Vector3(transform.position.x,
                                    Mathf.Max(0.3f, cannonHeight),
                                    transform.position.z);

            return c + new Vector3(Mathf.Cos(angle) * orbitRadius, 0f, Mathf.Sin(angle) * orbitRadius);
        }

        // ================================================================== 主循环

        private void Update()
        {
            if (m_Monster == null || m_Monster.DungeonIsDead) return;

            float dt = Time.deltaTime;

            UpdateInstructionCycle(dt);
            UpdateCannons(dt);
            UpdateFormationVolley(dt);
            UpdateBossSkills(dt);

            if (m_LightFiring) UpdateLightCannon(dt);
        }

        // ================================================================== 指令调度

        private void UpdateInstructionCycle(float dt)
        {
            // ① 阵型齐射打满次数之后，等这 1 秒再发「待命」
            if (m_PendingStandby >= 0f)
            {
                m_PendingStandby -= dt;

                if (m_PendingStandby > 0f) return;

                m_PendingStandby = -1f;

                IssueInstruction(CannonInstruction.Standby);

                m_Issued = false;
                m_InstructionTimer = RandomRange(standbyGap);

                return;
            }

            // ② 正在执行一条真指令
            if (m_Issued)
            {
                // ★ 突破 / 旋转：由**齐射次数**决定什么时候收手，这里不按时间硬切
                if (m_CurrentReal == CannonInstruction.Breakthrough ||
                    m_CurrentReal == CannonInstruction.Rotating) return;

                m_InstructionTimer -= dt;

                if (m_InstructionTimer > 0f) return;

                // 全自动追赶到期 -> 发「待命」
                IssueInstruction(CannonInstruction.Standby);

                m_Issued = false;
                m_InstructionTimer = RandomRange(standbyGap);

                return;
            }

            // ③ 待命间隔过去了 -> 抽下一条指令
            m_InstructionTimer -= dt;

            if (m_InstructionTimer > 0f) return;

            CannonInstruction next = PickRandomInstruction();

            IssueInstruction(next);

            m_AnyRealIssued = true;
            m_LastReal = next;
            m_CurrentReal = next;
            m_VolleysDone = 0;

            m_Issued = true;
            m_InstructionTimer = HoldSecondsOf(next);
        }

        /// <summary>
        /// 抽下一条指令。
        /// ★ 第一条**固定**全自动追击；
        /// ★ 之后从另外两种里等概率抽，也就是**一定不会和上一条真指令重复**
        ///   （Standby 只是过渡，不算"上一条指令"）。
        /// </summary>
        private CannonInstruction PickRandomInstruction()
        {
            // ★ 三阶段：boss 的下一个非待命指令**一定**是全自动追击
            if (m_ForceAutoChaseNext)
            {
                m_ForceAutoChaseNext = false;
                return CannonInstruction.AutoChase;
            }

            if (!m_AnyRealIssued) return CannonInstruction.AutoChase;

            // 备选：AutoChase / Breakthrough / Rotating 里去掉上一条
            CannonInstruction a, b;

            switch (m_LastReal)
            {
                case CannonInstruction.AutoChase:    a = CannonInstruction.Breakthrough; b = CannonInstruction.Rotating;     break;
                case CannonInstruction.Breakthrough: a = CannonInstruction.AutoChase;    b = CannonInstruction.Rotating;     break;
                default:                             a = CannonInstruction.AutoChase;    b = CannonInstruction.Breakthrough; break;
            }

            return Random.Range(0, 2) == 0 ? a : b;
        }

        private float HoldSecondsOf(CannonInstruction instruction)
        {
            switch (instruction)
            {
                case CannonInstruction.AutoChase:    return RandomRange(autoChaseHold);
                case CannonInstruction.Breakthrough: return RandomRange(breakthroughHold);
                case CannonInstruction.Rotating:     return RandomRange(rotatingHold);
                default:                             return RandomRange(standbyGap);
            }
        }

        /// <summary>boss 发指令：每台浮游炮都被覆盖 currentInstruction。</summary>
        private void IssueInstruction(CannonInstruction instruction)
        {
            if (debugLog) Debug.Log($"[祖兰] 浮游炮指令：{instruction}");

            m_CurrentReal = instruction;

            for (int i = 0; i < m_Cannons.Count; i++)
                ApplyInstruction(m_Cannons[i], instruction);
        }

        private void ApplyInstruction(Cannon c, CannonInstruction instruction)
        {
            c.instruction = instruction;

            switch (instruction)
            {
                case CannonInstruction.Standby:
                case CannonInstruction.Rotating:
                    EnterRotating(c);
                    break;

                case CannonInstruction.AutoChase:
                    EnterFree(c);
                    break;

                case CannonInstruction.Breakthrough:
                    EnterFormation(c);
                    break;
            }
        }

        // ================================================================== 浮游炮：状态切换

        private void EnterRotating(Cannon c)
        {
            Vector3 from = c.pos;           // 瞬移前的位置（放"原位"那团爆炸用）

            c.state = CannonState.Rotating;
            c.angle = c.slotAngle;          // 回到自己的槽位
            c.pos   = OrbitPos(c.angle);
            c.timer = 0f;
            c.waitingRedeploy = false;

            if (c.go != null) c.go.transform.position = c.pos;

            // ★ 瞬移：原位炸一团，浮游炮身上再挂一团跟着走的
            EmitBlinkBlast(from, c.go != null ? c.go.transform : null);

            // ★ 旋转阵型：进阵立刻打第一轮（和以前一样）
            if (c.instruction == CannonInstruction.Rotating)
                m_VolleyTimer = 0f;
        }

        private void EnterFree(Cannon c)
        {
            c.shotsDone   = 0;
            c.shotsTarget = m_Phase2
                          ? RandomRangeInt(chaseShotsPhase2)
                          : RandomRangeInt(chaseShots);

            PickChasePoint(c);
        }

        private void PickChasePoint(Cannon c)
        {
            PlayerController player = PlayerAt();

            Vector3 center = player != null ? player.transform.position : transform.position;

            float lo = Mathf.Min(chaseRing.x, chaseRing.y);
            float hi = Mathf.Max(chaseRing.x, chaseRing.y);

            float bestAngle = 0f;
            float bestFree  = -1f;

            float r = 0f;
            float a = 0f;

            bool found = false;

            // ★ 取点不能落到房间外：先朝这个方向探一下墙，被墙挡住就把半径缩到墙内侧。
            //   缩完比内圈半径还小，说明这个角度根本放不下，换个角度重试。
            for (int attempt = 0; attempt < 12; attempt++)
            {
                a = Random.value * Mathf.PI * 2f;

                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                float allowed = RoomFreeDistance(center, dir, hi);

                if (allowed > bestFree)
                {
                    bestFree  = allowed;
                    bestAngle = a;
                }

                if (allowed < lo) continue;

                r = Random.Range(lo, allowed);
                found = true;

                break;
            }

            if (!found)
            {
                // 十二个方向都放不下整圈（玩家贴着墙角）：退到"最宽敞的那个方向能到的最远处"，
                // 但至少留 1.5 米，免得浮游炮直接贴到玩家脸上
                a = bestAngle;
                r = Mathf.Clamp(bestFree, 1.5f, hi);
            }

            c.moveTarget = new Vector3(center.x + Mathf.Cos(a) * r,
                                       Mathf.Max(0.3f, cannonHeight),
                                       center.z + Mathf.Sin(a) * r);

            c.state = CannonState.Moving;
        }

        /// <summary>
        /// 从 origin 沿 dir 最多能走多远还撞不到墙（米，已扣掉贴墙余量）。
        ///
        /// ★★ 为什么不用物理射线 ★★
        ///   浮游炮的探测起点就是玩家脚下（y ≈ 1），而地板立方体铺在 y = 0、顶面正好在 0.5，
        ///   探测球半径 0.5 → **一开始就和地板重叠**，SphereCast 对这种"起始重叠"一律返回距离 0，
        ///   于是每个方向都被判成"前方 0 米就是墙"，取点被压到 1.5~2 米 ——
        ///   这就是之前"全自动追击的取点位置特别近"的真正原因。
        ///
        ///   现在改成**直接查地图矩阵**：0 = 空 / 2 = 墙 / 其余（1、3、5、8、9）都是能站的格子，
        ///   纯几何、跟碰撞体、高度、贴地都没关系（世界坐标 = 格子坐标 × cellSize，1 格 = cellSize 米）。
        /// </summary>
        private float RoomFreeDistance(Vector3 origin, Vector3 dir, float maxDist)
        {
            if (maxDist <= 0.01f) return 0f;

            DungeonMapGenerator gen = DungeonMapGenerator.Instance;

            // 没有地图生成器（比如在别的场景里试验）：不做限制，按最远距离给
            if (gen == null) return Mathf.Max(0f, maxDist - chaseWallMargin);

            float s = gen.cellSize > 0.001f ? gen.cellSize : 1f;

            // 采样步长取 1/4 格：保证不会"跨过"一整格墙
            float step = Mathf.Max(0.1f, s * 0.25f);

            for (float d = step; d <= maxDist + 0.0001f; d += step)
            {
                Vector3 p = origin + dir * d;

                int cx = Mathf.RoundToInt(p.x / s);
                int cz = Mathf.RoundToInt(p.z / s);

                if (!IsWalkableCell(cx, cz))
                    return Mathf.Max(0f, d - step - chaseWallMargin);
            }

            return Mathf.Max(0f, maxDist - chaseWallMargin);
        }

        /// <summary>这个格子能不能站（0 = 模块之间的空 / 2 = 墙，其它值都是地板）。</summary>
        private static bool IsWalkableCell(int x, int z)
        {
            int v = DungeonMapGenerator.GetCell(x, z);

            return v != 0 && v != 2;
        }

        private void EnterFormation(Cannon c)
        {
            Vector3 from = c.pos;           // 瞬移前的位置（放"原位"那团爆炸用）

            PlayerController player = PlayerAt();

            Vector3 bossPos   = transform.position;
            Vector3 playerPos = player != null ? player.transform.position
                                               : bossPos + Vector3.forward * 10f;

            Vector3 d = playerPos - bossPos;
            d.y = 0f;

            if (d.sqrMagnitude < 0.01f) d = Vector3.forward;
            d.Normalize();

            // 中垂线方向
            Vector3 perp = Vector3.Cross(Vector3.up, d).normalized;

            Vector3 mid = (bossPos + playerPos) * 0.5f;

            int count  = Mathf.Max(1, m_Cannons.Count);
            float off  = (c.index - (count - 1) * 0.5f) * breakthroughSpacing;

            c.pos = new Vector3(mid.x, Mathf.Max(0.3f, cannonHeight), mid.z) + perp * off;

            // ★ 瞬移：原位炸一团，浮游炮身上再挂一团跟着走的
            EmitBlinkBlast(from, c.go != null ? c.go.transform : null);

            c.state = CannonState.Formation;

            // ★ 进阵后先停 breakthroughFireDelay（默认 1 秒）再打第一轮
            m_VolleyTimer = Mathf.Max(0f, breakthroughFireDelay);

            if (c.go != null) c.go.transform.position = c.pos;
        }

        // ================================================================== 浮游炮：每帧

        private void UpdateCannons(float dt)
        {
            for (int i = 0; i < m_Cannons.Count; i++)
                UpdateCannon(m_Cannons[i], dt);
        }

        private void UpdateCannon(Cannon c, float dt)
        {
            switch (c.state)
            {
                case CannonState.Rotating:  UpdateCannonRotating(c, dt);  break;
                case CannonState.Moving:    UpdateCannonMoving(c, dt);    break;
                case CannonState.Aiming:    UpdateCannonAiming(c, dt);    break;
                case CannonState.Reloading: UpdateCannonReloading(c, dt); break;
                case CannonState.Formation: UpdateCannonFormation(c, dt); break;
            }
        }

        private void UpdateCannonRotating(Cannon c, float dt)
        {
            // 逆时针绕 boss 转
            c.angle += Mathf.Deg2Rad * orbitDegPerSecond * dt;

            c.pos = OrbitPos(c.angle);

            if (c.go != null) c.go.transform.position = c.pos;

            // ★ 开火不在这里做：旋转阵型 / 突破阵型都由 UpdateFormationVolley
            //   统一按一个节拍齐射（弹药类型整轮统一）。
        }

        private void UpdateCannonMoving(Cannon c, float dt)
        {
            Vector3 to = c.moveTarget - c.pos;
            to.y = 0f;

            float step = Mathf.Max(0.1f, chaseMoveSpeed) * dt;

            if (to.magnitude <= step)
            {
                c.pos = c.moveTarget;
                if (c.go != null) c.go.transform.position = c.pos;

                // ★ 到位后先停 chaseFireDelay（默认 0.5 秒）再开火，不是刚落点就打
                c.timer = Mathf.Max(0f, chaseFireDelay);
                c.state = CannonState.Aiming;

                return;
            }

            c.pos += to.normalized * step;

            if (c.go != null) c.go.transform.position = c.pos;
        }

        private void UpdateCannonAiming(Cannon c, float dt)
        {
            c.timer -= dt;

            if (c.timer > 0f) return;

            // 停够了才开火：方向用"此刻的位置 -> 玩家当前位置"现算
            FireFromCannon(c, AimAtPlayerFrom(c.pos));

            c.shotsDone++;
            c.timer = ChaseGapSeconds();
            c.state = CannonState.Reloading;
        }

        /// <summary>
        /// 两次取点之间等多久：一阶段 3~6 秒，二阶段 2~4 秒，三阶段 1~2 秒。
        /// </summary>
        private float ChaseGapSeconds()
        {
            Vector2 range = m_Phase3 ? chaseFireGapPhase3
                          : m_Phase2 ? chaseFireGapPhase2
                                     : chaseFireGap;

            return RandomRange(range);
        }

        private void UpdateCannonReloading(Cannon c, float dt)
        {
            c.timer -= dt;

            if (c.timer > 0f) return;

            // 回槽之后再出击的等待
            if (c.waitingRedeploy)
            {
                c.waitingRedeploy = false;

                if (c.instruction == CannonInstruction.AutoChase)
                    EnterFree(c);
                else
                    EnterRotating(c);

                return;
            }

            // 开火次数够了 -> 瞬移回 boss
            if (c.shotsDone >= Mathf.Max(1, c.shotsTarget))
            {
                EnterRotating(c);

                // 指令仍是全自动追击 -> 过一会儿再出去
                if (c.instruction == CannonInstruction.AutoChase)
                {
                    c.state = CannonState.Reloading;
                    c.timer = RandomRange(chaseReturnGap);
                    c.waitingRedeploy = true;
                }

                return;
            }

            // 还不够 -> 取下一个点继续追
            PickChasePoint(c);
        }

        private void UpdateCannonFormation(Cannon c, float dt)
        {
            if (c.go != null) c.go.transform.position = c.pos;

            // ★ 站位不动，也不在这里算角度：
            //   每次齐射都由 UpdateFormationVolley 当场用"自己 -> 玩家当前位置"现算方向，
            //   所以不存在"角速度"跟不上玩家的问题（没有平滑插值，直接对准）。
        }

        // ================================================================== 浮游炮：瞬移爆炸

        /// <summary>
        /// 浮游炮瞬移时放两团"星陨落点"式的爆炸：
        ///   · 一团留在**原位**（不动）
        ///   · 一团挂在浮游炮身上，跟着它一起走
        /// 两团都是纯红、最大半径 1 米、**完全不结算伤害**。
        /// </summary>
        /// <param name="from">瞬移前的位置</param>
        /// <param name="followTarget">浮游炮的 transform（null = 只放原位那团）</param>
        private void EmitBlinkBlast(Vector3 from, Transform followTarget)
        {
            if (!enableBlinkBlast) return;

            SpawnBlinkBlast(from);      // 原位

            if (followTarget == null) return;

            MonsterBulletRenderer.Body follow =
                SpawnBlinkBlast(followTarget.position + Vector3.up * blinkBlastFollowLift);

            if (follow != null) StartCoroutine(FollowBlastRoutine(follow, followTarget));
        }

        /// <summary>
        /// 在 <paramref name="origin"/> 放一团爆炸 —— 参数照抄祭师「星陨落点爆炸」那一套
        /// （爆炸弹的球体表现：本体半径 selfRadius，视觉放大倍率，固定时长），
        /// 只改颜色、半径和"落地即炸"。
        ///
        /// ★ 纯视觉：damage = 0、explosive = false，不做任何伤害结算。
        /// </summary>
        private MonsterBulletRenderer.Body SpawnBlinkBlast(Vector3 origin)
        {
            float radius = Mathf.Max(0.1f, blinkBlastRadius);
            float core   = Mathf.Clamp(blinkBlastCoreRadius, 0.05f, radius);

            MonsterBulletRenderer.Body b =
                FireBulletFrom(origin, Vector3.up, 0.4f, 1, core, blinkBlastColor, false);

            if (b == null) return null;

            // ★ 速度归零：原地不动，也就不会去撞墙（位移为 0 时整段碰撞检测被跳过）
            b.speed                  = 0f;
            b.damage                 = 0;                       // 纯视觉
            b.explosive              = false;                   // 不做溅射
            b.blastRadius            = radius;
            b.blastDamage            = 0;
            b.explodeSeconds         = Mathf.Max(0.05f, blinkBlastSeconds);
            b.explodeScaleMultiplier = Mathf.Max(1f, radius / core);   // 长到最大半径
            b.maxLifetime            = 0.02f;                   // 出生即炸

            return b;
        }

        /// <summary>
        /// 让那团爆炸**跟着浮游炮走**：每帧把球心挪到浮游炮当前位置。
        ///
        /// ★ 爆炸的渲染每帧都用 Body.pos 重建顶点（见 MonsterBulletRenderer.LateUpdate），
        ///   而爆炸阶段（ExplodeTick）只改大小和透明度、不再改 pos，
        ///   所以这里持续写 pos 就是"特效跟着浮游炮移动"。
        /// </summary>
        private IEnumerator FollowBlastRoutine(MonsterBulletRenderer.Body b, Transform target)
        {
            float life = Mathf.Max(0.05f, blinkBlastSeconds);
            float t    = 0f;

            while (t < life + 0.05f)
            {
                if (b == null || b.dead || target == null) yield break;

                b.pos = target.position + Vector3.up * blinkBlastFollowLift;

                t += Time.deltaTime;

                yield return null;
            }
        }

        // ================================================================== 浮游炮：开火

        /// <summary>
        /// 旋转阵型 / 突破阵型的齐射节拍。
        ///
        /// ★ 全队共用一个计时器，所以"一次开火"就是**所有**浮游炮同一帧一起打；
        ///   这一轮用什么弹药（子弹 / 激光）也只掷一次，全队统一。
        /// ★ 旋转阵型瞄的是"boss -> 自己"的射线（向外放射）；
        ///   突破阵型瞄的是"自己 -> 玩家当前位置"（每台都实时对准玩家）。
        /// </summary>
        private void UpdateFormationVolley(float dt)
        {
            bool rotating  = false;
            bool formation = false;

            for (int i = 0; i < m_Cannons.Count; i++)
            {
                Cannon c = m_Cannons[i];

                if (c.state == CannonState.Formation)
                {
                    formation = true;
                }
                else if (c.state == CannonState.Rotating &&
                         c.instruction == CannonInstruction.Rotating)
                {
                    rotating = true;
                }
            }

            if (!rotating && !formation)
            {
                m_VolleyTimer = 0f;
                return;
            }

            m_VolleyTimer -= dt;

            if (m_VolleyTimer > 0f) return;

            m_VolleyTimer = formation
                          ? Mathf.Max(0.1f, breakthroughFireInterval)
                          : Mathf.Max(0.1f, rotatingFireInterval);

            // ★ 整轮齐射只掷一次弹药类型
            bool laser = Random.value * 100f < Mathf.Clamp(cannonLaserChance, 0f, 100f);

            // ★★ 突破阵型：先算一次"中间那台 -> 玩家当前位置"的方向，
            //    全队共用这一个方向（其余几台与中间那台**平行**）★★
            Vector3 formationDir = formation ? FormationAimDir() : Vector3.forward;

            for (int i = 0; i < m_Cannons.Count; i++)
            {
                Cannon c = m_Cannons[i];

                if (formation)
                {
                    if (c.state != CannonState.Formation) continue;

                    // ★ 突破阵型的激光预警 1.5 秒（比其他阵型长）
                    FireFromCannon(c, formationDir, laser, false, cannonLaserChargeBreakthrough);
                }
                else
                {
                    if (c.state != CannonState.Rotating ||
                        c.instruction != CannonInstruction.Rotating) continue;

                    // ★ 旋转阵型的激光要跟着浮游炮一起转（预警线也一起扫），预警 1.5 秒
                    FireFromCannon(c, AimOutwardFrom(c.pos), laser, true, cannonLaserChargeRotating);
                }
            }

            // ★★ 阵型靠"齐射次数"收尾：突破 2 轮 / 旋转 4 轮打完后，
            //    隔 standbyAfterVolleysDelay（1 秒）boss 自动发「待命」，不再用计时器硬切 ★★
            m_VolleysDone++;

            int need = formation ? Mathf.Max(1, breakthroughVolleys)
                                 : Mathf.Max(1, rotatingVolleys);

            if (m_VolleysDone >= need && m_PendingStandby < 0f)
            {
                m_PendingStandby = Mathf.Max(0f, standbyAfterVolleysDelay);

                if (debugLog)
                    Debug.Log($"[祖兰] 阵型齐射收尾：{m_VolleysDone}/{need} 轮，{m_PendingStandby:F1} 秒后发待命");
            }
        }

        /// <summary>
        /// 旋转阵型的瞄准方向：以 boss 为起点、穿过这台浮游炮的射线（向外）。
        /// ★ 五台浮游炮均分在圆周上，所以齐射出来是一个等角的放射状弹幕。
        /// </summary>
        private Vector3 AimOutwardFrom(Vector3 from)
        {
            Vector3 d = from - transform.position;
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        /// <summary>
        /// 突破阵型的瞄准方向：**最中间那台浮游炮 -> 玩家当前位置**。
        /// 其余几台用同一个方向开火，于是整排是平行的。
        ///
        /// ★ 这里没有任何角速度 / 插值：每次齐射都当场重算，
        ///   玩家跑到哪儿，中间那台就立刻指到哪儿（其余几台跟着一起转）。
        /// </summary>
        private Vector3 FormationAimDir()
        {
            Cannon mid = null;

            int midIndex = Mathf.Max(0, (m_Cannons.Count - 1) / 2);

            for (int i = 0; i < m_Cannons.Count; i++)
            {
                if (m_Cannons[i].index == midIndex) { mid = m_Cannons[i]; break; }
            }

            if (mid != null) return AimAtPlayerFrom(mid.pos);

            // 还没生成浮游炮（理论上不会走到）—— 退回按 boss 自己算
            return AimAtPlayerFrom(transform.position);
        }

        private Vector3 AimAtPlayerFrom(Vector3 from)
        {
            PlayerController player = PlayerAt();

            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;

            Vector3 d = target - from;
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        /// <summary>
        /// 一台浮游炮开一次火。
        /// </summary>
        /// <param name="laser">
        /// 这一发打不打激光。null = 自己掷（全自动追击用，各打各的）；
        /// 旋转阵型 / 突破阵型会传整轮齐射共用的那个结果。
        /// </param>
        /// <param name="rotateWithCannon">
        /// 激光是否跟着浮游炮一起转（只有旋转阵型为 true：
        /// 起点跟随浮游炮、方向按同一个角速度扫，预警线也是边转边示警）。
        /// </param>
        private void FireFromCannon(Cannon c, Vector3 dir, bool? laser = null,
                                    bool rotateWithCannon = false, float? chargeSeconds = null)
        {
            if (dir.sqrMagnitude < 1e-6f) return;

            bool useLaser = laser.HasValue
                          ? laser.Value
                          : Random.value * 100f < Mathf.Clamp(cannonLaserChance, 0f, 100f);

            if (useLaser)
            {
                float width = Mathf.Max(0.05f, cannonLaserWidth);
                if (m_Phase2) width *= Mathf.Max(1f, cannonLaserWidthPhase2);

                float ang = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

                // ★ 旋转阵型：起点跟着这台浮游炮走，方向**每帧按"boss -> 浮游炮"的几何重算**，
                //   所以预警线和光束始终是从浮游炮向外的那根线，boss 移动也不会错位。
                //   全自动追击 / 突破阵型：follow 为 null、不转 -> 预警线一旦出现就不再改方向。
                Transform follow = rotateWithCannon && c.go != null ? c.go.transform : null;
                Transform center = rotateWithCannon ? transform : null;

                MonsterLaserBeam.Spawn(
                    c.pos, ang,
                    Mathf.Max(1f, cannonLaserLength), width,
                    Mathf.Max(1, cannonLaserDamage),
                    Mathf.Max(0.1f, chargeSeconds ?? cannonLaserCharge),   // 预警：默认 1 秒，突破阵型 1.5 秒
                    Mathf.Max(0.05f, cannonLaserFireSeconds),  // 光束显示 0.3 秒并渐渐淡出
                    follow,
                    0f,                                        // 方向交给 spinCenter 几何重算
                    new Color(1f, 0f, 0f, 1f),                 // 纯红、不透明
                    maxDamageTicks: 1,                         // 只在生成那一刻结算一次伤害
                    spinCenter: center);

                return;
            }

            int count = m_Phase2
                      ? Mathf.Max(1, cannonBulletsPhase2)
                      : Mathf.Max(1, cannonBullets);

            // ★ 张角：一阶段 60°（3 发 -> 间隔 30°），二阶段 120°（5 发 -> 间隔 30°）
            float spread    = Mathf.Max(0f, m_Phase2 ? cannonBulletSpreadPhase2 : cannonBulletSpread);
            float baseAngle = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

            for (int i = 0; i < count; i++)
            {
                float t = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f);
                float ang = baseAngle + t * spread;

                Vector3 d = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad), 0f,
                                        Mathf.Cos(ang * Mathf.Deg2Rad));

                FireBulletFrom(c.pos, d, cannonBulletSpeed, cannonBulletDamage,
                               0.22f, cannonBulletColor, true);
            }
        }

        // ================================================================== boss 主动技能

        private void UpdateBossSkills(float dt)
        {
            SkillSlot best = null;

            for (int i = 0; i < m_Slots.Count; i++)
            {
                SkillSlot slot = m_Slots[i];

                // 强力子母弹：二阶段才会放
                if (slot.skill == BossSkill.ClusterBullet && !m_Phase2) continue;

                // ★ 二阶段起轻型火炮已经变成常驻弹幕，不再参与技能轮换
                //   （和曼陀罗的陀罗轮转进二阶段后常驻是同一套处理）
                if (slot.skill == BossSkill.LightCannon && m_Phase2) continue;

                slot.timer -= dt;
                if (slot.timer > 0f) continue;

                if (best == null || slot.timer < best.timer) best = slot;
            }

            if (best == null) return;

            if (Time.time < m_BusyUntil) return;
            if (Time.time < m_NextCastAllowed) return;

            float cooldown = NextInterval(best.skill);

            // ★ 轻型火炮：6 秒持续射击，射完才开始转 CD（文档要求）
            if (best.skill == BossSkill.LightCannon)
                cooldown += Mathf.Max(0f, lightSeconds);

            best.timer = cooldown;

            m_NextCastAllowed = Time.time + Mathf.Max(0f, minGapBetweenCasts);

            Cast(best.skill);

            m_BusyUntil = Time.time + DurationOf(best.skill);
        }

        private float NextInterval(BossSkill skill)
        {
            float gap = Random.Range(intervalMin, Mathf.Max(intervalMin, intervalMax));

            gap *= IntervalMulOf(skill);

            if (m_Phase2) gap *= Mathf.Clamp(phase2IntervalScale, 0.3f, 1f);

            return Mathf.Max(0.2f, gap);
        }

        private float IntervalMulOf(BossSkill skill)
        {
            switch (skill)
            {
                case BossSkill.HeavyCannon:   return Mathf.Max(0.1f, intervalMulHeavy);
                case BossSkill.LightCannon:   return Mathf.Max(0.1f, intervalMulLight);
                case BossSkill.ClusterBullet: return Mathf.Max(0.1f, intervalMulCluster);
                default:                      return 1f;
            }
        }

        private float DurationOf(BossSkill skill)
        {
            float w;

            switch (skill)
            {
                case BossSkill.HeavyCannon:   w = windowHeavy;   break;
                case BossSkill.LightCannon:   w = windowLight;   break;
                case BossSkill.ClusterBullet: w = windowCluster; break;
                default:                      w = 0.8f;          break;
            }

            return Mathf.Max(0f, w * Mathf.Max(0.1f, busyWindowScale));
        }

        private void Cast(BossSkill skill)
        {
            if (debugLog) Debug.Log($"[Boss] 巨像祖兰释放技能：{skill}");

            switch (skill)
            {
                case BossSkill.HeavyCannon:   StartCoroutine(HeavyCannonRoutine()); break;
                case BossSkill.LightCannon:   StartLightCannon();                   break;
                case BossSkill.ClusterBullet: StartCoroutine(ClusterRoutine());     break;
            }
        }

        /// <summary>重型火炮：朝四周打一整圈子弹（参考毒液飞针）。</summary>
        private IEnumerator HeavyCannonRoutine()
        {
            int count = Mathf.Max(4, heavyCount);
            int waves = Mathf.Max(1, heavyWaves);

            for (int w = 0; w < waves; w++)
            {
                float offset = w * (Mathf.PI / count);

                for (int i = 0; i < count; i++)
                {
                    float ang = offset + i * Mathf.PI * 2f / count;

                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    // ★ 半径 0.5：比其它技能的弹都粗一圈
                    FireBullet(dir, heavySpeed, heavyDamage, 0.5f,
                               heavyBulletColor, true);
                }

                if (w < waves - 1)
                    yield return new WaitForSeconds(Mathf.Max(0.02f, heavyWaveGap));
            }
        }

        /// <summary>轻型火炮：每 0.1 秒朝一个随机方向打一发，持续 6 秒。</summary>
        private void StartLightCannon()
        {
            m_LightPermanent = false;
            m_LightFiring  = true;
            m_LightEndTime = Time.time + Mathf.Max(0.5f, lightSeconds);
            m_LightAccum   = 0f;
        }

        /// <summary>
        /// 二阶段起：轻型火炮**取消冷却、永久持续**（参考曼陀罗进二阶段后常驻的陀罗轮转）。
        /// ★ 正在打就直接改成常驻，不重开一段（否则计时器叠在一起，节奏会翻倍）。
        /// </summary>
        private void StartLightCannonPermanent()
        {
            m_LightPermanent = true;
            m_LightFiring    = true;
            m_LightEndTime   = float.MaxValue;
        }

        private void UpdateLightCannon(float dt)
        {
            // ★ 常驻之后没有结束时刻（m_LightEndTime = float.MaxValue），这段判定自然不成立
            if (!m_LightPermanent && Time.time >= m_LightEndTime)
            {
                m_LightFiring = false;
                return;
            }

            m_LightAccum += dt;

            float step = Mathf.Max(0.02f, lightStep);

            while (m_LightAccum >= step)
            {
                m_LightAccum -= step;

                // ★ 每发都重新随机一个水平方向，不再按三条臂固定角度开火
                float ang;

                if (m_Phase3)
                {
                    // ★★ 三阶段：只在"朝向玩家的 120° 扇形"内选角度 ★★
                    //   扇形中心 = boss 这一刻指向玩家的方向（每发都现算，玩家可以绕着他跑）
                    Vector3 aim = FlatAimDir();
                    float center = Mathf.Atan2(aim.z, aim.x);          // (cos, sin) 约定下的角度

                    float half = Mathf.Clamp(lightFanPhase3Deg, 0f, 360f) * 0.5f;

                    ang = center + Random.Range(-half, half) * Mathf.Deg2Rad;
                }
                else
                {
                    ang = Random.value * Mathf.PI * 2f;
                }

                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                FireBullet(dir, lightSpeed, lightDamage, 0.22f,
                           lightBulletColor, true);
            }
        }

        /// <summary>强力子母弹：先打出一枚大型圆形子弹，飞行途中不断朝四周吐小子弹，方向持续偏转形成旋涡。</summary>
        private IEnumerator ClusterRoutine()
        {
            Vector3 dir = FlatAimDir();

            // ★ 主弹：一发大型圆形子弹（伤害、弹径都大），粉色
            MonsterBulletRenderer.Body big = FireBullet(dir, clusterSpeed, clusterDamage,
                                                        clusterBigRadius, clusterBulletColor, true);

            if (big == null) yield break;

            // ★ 主弹存活 18 秒（默认），不是渲染器默认的 6 秒
            big.maxLifetime = Mathf.Max(1f, clusterBulletSeconds);

            int arms = Mathf.Max(1, clusterEmitArms);

            // 旋涡相位每吐一圈就往前推，所以四臂方向一直在变，看起来是转着喷射
            float swirl = Random.value * 360f;

            // ★ 只要主弹还活着就一直吐，没有时间上限（炸了 / 撞没了才停）
            while (big != null && !big.dead && !big.exploding)
            {
                // ★★ 小子弹要**继承主弹的推进速度** ★★
                //   以前是纯径向速度，主弹会径直从自己吐出的每一圈里穿出去，
                //   看起来就像"主弹比小子弹快很多"（其实是圈子被落在原地了）。
                //   现在 速度 = 径向(clusterEmitSpeed) + 主弹前进方向(主弹速度)，
                //   整团旋涡跟着主弹一起推进。
                Vector3 carry = big.dir * big.speed;

                for (int i = 0; i < arms; i++)
                {
                    float a = (swirl + i * (360f / arms)) * Mathf.Deg2Rad;

                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                    Vector3 v = d * clusterEmitSpeed + carry;

                    // ★ 从主弹**当前所在位置**吐出去，跟着主弹一路飞一路撒
                    MonsterBulletRenderer.Body small =
                        FireBulletFrom(big.pos, v, v.magnitude, clusterEmitDamage,
                                       clusterEmitRadius, clusterBulletColor, true);

                    // ★ 小子弹和主弹同寿命（18 秒），否则飞不到一半就自己消失了
                    if (small != null) small.maxLifetime = Mathf.Max(1f, clusterBulletSeconds);
                }

                swirl += clusterSwirlStepDeg;
                if (swirl >= 360f) swirl -= 360f;

                yield return new WaitForSeconds(Mathf.Max(0.02f, clusterEmitInterval));
            }
        }

        // ================================================================== 阶段 / 奖励

        private void OnHealthChanged(float current, float max)
        {
            if (m_Monster == null) return;

            if (current > 0.0001f && max > 0.001f)
            {
                if (!m_Phase2 && current / max <= phase2Threshold) EnterPhase2();
                if (!m_Phase3 && current / max <= phase3Threshold) EnterPhase3();
            }

            if (current <= 0.0001f && !m_Rewarded)
            {
                m_Rewarded = true;
                GrantKillRewards();
                DestroyCannons();
            }
        }

        private void EnterPhase2()
        {
            if (m_Phase2) return;

            m_Phase2 = true;
            GrantPhaseReward("二阶段");

            // ★ 进入二阶段：轻型火炮取消冷却，改成永久持续的弹幕
            StartLightCannonPermanent();

            if (debugLog) Debug.Log("[Boss] 巨像祖兰进入二阶段：解锁强力子母弹，轻型火炮转为常驻，浮游炮变密");
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;

            // ★ 三阶段后的下一条非待命指令，强制是全自动追击（只强制一次）
            m_ForceAutoChaseNext = true;

            GrantPhaseReward("三阶段");

            if (debugLog) Debug.Log("[Boss] 巨像祖兰进入三阶段（技能沿用二阶段）");
        }

        /// <summary>转阶段补给：回蓝 + 护盾回满（组长已删掉回血）。</summary>
        private void GrantPhaseReward(string tag)
        {
            float scale = Mathf.Max(1f, m_ManaScale);
            int manaGain = Mathf.Max(0, Mathf.RoundToInt(phaseManaGift * scale));

            DungeonMana mana = DungeonMana.Instance;
            if (mana != null) mana.Restore(manaGain);

            PlayerHealth health = FindObjectOfType<PlayerHealth>();
            if (health != null) health.SetShield(health.MaxShield);

            Debug.Log($"[Boss] 巨像祖兰进入{tag}：回蓝 {manaGain}，护盾回满（不回血）");
        }

        private void GrantKillRewards()
        {
            float manaScale = Mathf.Max(1f, m_ManaScale);

            DungeonMana mana = DungeonMana.Instance;

            if (mana != null)
            {
                float total   = Mathf.Max(0f, manaReward * manaScale);
                float already = DungeonWeapon.Instance != null
                              ? DungeonWeapon.Instance.EffectiveKillMana
                              : 0f;
                float topUp   = Mathf.Max(0f, total - already);

                if (topUp > 0f) mana.Restore(topUp);
            }

            DungeonCurrency gold = DungeonCurrency.Instance;
            if (gold != null)
            {
                // ★ 击杀金币不随层数增长：祖兰固定给 goldReward（默认 60），
                //   PuzzleMonster.DungeonDie() 已经按普通怪发过一份 goldPerKill，这里只补差价。
                int already = Mathf.Max(0, gold.goldPerKill);
                gold.Add(Mathf.Max(0, goldReward - already));
            }

            Debug.Log($"[Boss] 巨像祖兰被击败：回蓝 {manaReward * manaScale:0}，金币 {goldReward:0}");
        }

        // ================================================================== 游走

        private void EnableRoam()
        {
            if (m_Enemy != null)
            {
                m_Enemy.holdPosition     = false;
                m_Enemy.forceLineOfSight = true;

                m_Enemy.wanderRadius = Mathf.Max(0.5f, wanderRadius);
                m_Enemy.arriveRadius = Mathf.Max(0.05f, arriveRadius);

                float lo = Mathf.Max(0f, Mathf.Min(sightPause.x, sightPause.y));
                float hi = Mathf.Max(0f, Mathf.Max(sightPause.x, sightPause.y));
                m_Enemy.sightPause = new Vector2(lo, hi);

                m_Enemy.RefreshSnapshotNow();
            }

            if (m_Monster != null)
            {
                m_Monster.dungeonHoldPosition = false;
                m_Monster.dungeonPinHeight    = true;
            }
        }

        // ================================================================== 工具

        private Vector3 FireOrigin
            => new Vector3(transform.position.x, Mathf.Max(0.3f, fireHeight), transform.position.z);

        private PlayerController PlayerAt()
        {
            if (m_Player == null) m_Player = FindObjectOfType<PlayerController>();
            return m_Player;
        }

        private Vector3 FlatAimDir()
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 d = player.transform.position - transform.position;
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        private MonsterBulletRenderer.Body FireBullet(Vector3 dir, float speed, int damage,
                                                      float radius, Color color, bool alwaysVisible)
            => FireBulletFrom(FireOrigin, dir, speed, damage, radius, color, alwaysVisible);

        private MonsterBulletRenderer.Body FireBulletFrom(Vector3 origin, Vector3 dir, float speed,
                                                          int damage, float radius, Color color,
                                                          bool alwaysVisible)
        {
            MonsterBulletRenderer r = MonsterBulletRenderer.Instance;

            if (r == null)
            {
                var go = new GameObject("MonsterBulletRenderer");
                r = go.AddComponent<MonsterBulletRenderer>();
            }

            MonsterBulletRenderer.Body b = r.Fire(origin, dir, m_Enemy);
            if (b == null) return null;

            b.speed      = Mathf.Max(0.5f, speed);
            b.damage     = Mathf.Max(1, damage);
            b.selfRadius = Mathf.Max(0.05f, radius);
            b.color      = color;

            if (alwaysVisible)
            {
                b.alwaysVisible = true;
                b.fade          = MonsterBulletRenderer.Fade.Holding;
                b.fadeTimer     = 0f;
                b.alpha         = 1f;
            }

            return b;
        }
    }
}