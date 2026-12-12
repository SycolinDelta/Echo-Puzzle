using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · Boss 挑战】哥布林祭师（第十三周）。
    ///
    /// ── 和曼陀罗魔花（<see cref="DungeonBoss"/>）的关系 ──────────────
    ///   结构照抄：三阶段、每技能独立冷却、占用窗口、阶段奖励、击杀奖励。
    ///   区别只有两处：
    ///     · 技能池换成祭师的三个技能（岩浆飞弹 / 子母光球 / 星陨），
    ///       外加**全程常驻**的护体光球（不占冷却、不是技能位）
    ///     · **全程随机游走**（曼陀罗是一二阶段站桩、三阶段才走）
    ///
    /// ── 原版技能（元气骑士）────────────────────────────────
    ///   · 岩浆飞弹：法杖敲地，四周放 6 发漩涡弹，随后各自分裂成 3 发
    ///   · 子母光球：正反两发穿透弹，**发射点**先留一个分身，飞行途中不断再留分身，
    ///       分身向两侧射条弹（分身本身是有实体的，能撞）
    ///   · 护体光球：**全程常驻**的光球绕身，碰到掉血（二阶段开始再加一圈外圈）
    ///   · 星陨：在玩家附近召唤陨石，落地爆炸
    ///
    /// ── 数值一律不在代码里写死 ──────────────────────────────────
    ///   ★ 上一版我在 SpawnBoss 里强制覆写血量，导致 Inspector 改不动。
    ///     这次**所有数值都由 prefab / Inspector 决定**，代码只读不写。
    ///   ★ 下面这些 public 字段的默认值只是"没在 Inspector 上填时的兜底"，
    ///     想调直接改 prefab 上的组件。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Boss Shaman")]
    public sealed class DungeonBossShaman : MonoBehaviour
    {
        private enum BossSkill
        {
            LavaMissile,   // 岩浆飞弹
            SplitOrb,      // 子母光球
            Meteor,        // 星陨
        }

        // ------------------------------------------------------------------ 节奏

        [Header("技能节奏（每个技能独立计时）")]
        [Min(0.2f)] public float intervalMin = 2f;
        [Min(0.3f)] public float intervalMax = 4f;

        [Tooltip("二阶段之后间隔乘以这个系数")]
        [Range(0.3f, 1f)] public float phase2IntervalScale = 0.9f;

        [Tooltip("任意两次技能之间的最小间隙（秒）")]
        [Min(0f)] public float minGapBetweenCasts = 0.45f;

        [Header("技能开关")]
        public bool enableLavaMissile = true;
        public bool enableSplitOrb    = true;
        public bool enableMeteor      = true;

        [Header("各技能冷却倍率（1 = 用上面的 2~4 秒；2 = 间隔翻倍）")]
        [Min(0.1f)] public float intervalMulLavaMissile = 2f;
        [Tooltip("星陨的冷却倍率")]
        [Min(0.1f)] public float intervalMulMeteor      = 2.5f;

        [Header("子母光球：固定冷却（秒，不吃上面的基础区间与倍率）")]
        [Min(0.2f)] public float splitOrbIntervalPhase1 = 9f;
        [Min(0.2f)] public float splitOrbIntervalPhase2 = 6f;
        [Min(0.2f)] public float splitOrbIntervalPhase3 = 4.5f;

        // ------------------------------------------------------------------ 阶段

        [Header("阶段")]
        [Tooltip("血量低于这个比例进入二阶段")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;

        [Tooltip("血量低于这个比例进入三阶段（技能暂时和二阶段一样）")]
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Tooltip("每次进入新阶段时一次性给玩家的回蓝（会乘层缩放）")]
        [Min(0)] public int phaseManaGift = 80;

        [Tooltip("【已停用】原本是转阶段回复的生命上限比例；现在转阶段只回蓝 + 满护盾，不再回血")]
        [Range(0f, 1f)] public float phaseHealRatio = 1f / 3f;

        // ------------------------------------------------------------------ 奖励

        [Header("击杀奖励")]
        [Min(0)] public int manaReward = 80;
        [Min(0)] public int goldReward = 60;

        // ------------------------------------------------------------------ 游走（全程）

        [Header("游走（祭师全程移动）")]
        [Tooltip("★ 与曼陀罗三阶段（phase3WanderRadius）保持一致")]
        [Min(0.5f)] public float wanderRadius = 12f;
        [Min(0.05f)] public float arriveRadius = 0.35f;

        [Tooltip("两次换射击位之间的停顿区间（秒）\n★ 与曼陀罗三阶段（phase3SightPause）保持一致")]
        public Vector2 sightPause = new Vector2(1f, 4f);

        // ------------------------------------------------------------------ 技能数值

        [Header("岩浆飞弹")]
        [Min(1)] public int lavaCount = 12;
        [Min(1)] public int lavaDamage = 4;
        [Min(1f)] public float lavaSpeed = 8f;
        [Tooltip("放出后多久分裂成扇形弹幕")]
        [Min(0.1f)] public float lavaSplitDelay = 1.2f;
        [Tooltip("一颗主弹分裂成几发（7 发 = 6 个间隔）")]
        [Min(1)] public int lavaSplitCount = 7;
        [Min(1)] public int lavaSplitDamage = 2;
        [Min(1f)] public float lavaSplitSpeed = 8f;
        [Tooltip("扇形的**单侧半角**（度）：总张角 = 2 × 该值。\n" +
                 "相邻两发的夹角 = 2 × 该值 ÷ (lavaSplitCount - 1)。\n" +
                 "当前 15 度、7 发 => 相邻 5 度、总张角 30 度。")]
        [Min(1f)] public float lavaSplitAngle = 15f;

        [Header("子母光球")]
        [Min(1)] public int orbDamage = 3;
        [Min(1f)] public float orbSpeed = 10f;
        [Tooltip("每隔多久留一次分身（秒）；穿透弹活着就一直留，不限次数")]
        [Min(0.1f)] public float orbCloneInterval = 0.7f;
        [Tooltip("分身向两侧打出的条弹")]
        [Min(1)] public int orbBarDamage = 1;
        [Min(1f)] public float orbBarSpeed = 6f;
        [Tooltip("每个分身打几轮条弹（每轮左右各 1 发，所以 15 轮 = 30 发）")]
        [Min(1)] public int orbBarBursts = 15;
        [Tooltip("二阶段：每个分身打几轮条弹（每轮左右各 1 发，所以 15 轮 = 30 发）")]
        [Min(1)] public int orbBarBurstsPhase2 = 15;
        [Tooltip("三阶段：每个分身打几轮条弹（每轮左右各 1 发，所以 15 轮 = 30 发）")]
        [Min(1)] public int orbBarBurstsPhase3 = 15;
        [Min(0.1f)] public float orbBarInterval = 0.6f;

        [Header("护体光球（全程常驻，不占技能位；第一圈）")]
        [Min(1)] public int guardOrbCount = 2;
        [Min(1)] public int guardOrbDamage = 2;
        [Tooltip("光球绕 boss 转的半径（米）")]
        [Min(0.3f)] public float guardOrbRadius = 3f;
        [Tooltip("光球绕身转一圈要几秒")]
        [Min(0.1f)] public float guardOrbTurnSeconds = 6f;

        [Header("二阶段：第二圈护体光球（顺时针）")]
        [Tooltip("二阶段开始后**额外**加一圈的光球数量；0 = 不加")]
        [Min(0)] public int guardOrbRing2Count = 4;
        [Tooltip("第二圈半径（米）")]
        [Min(0.5f)] public float guardOrbRing2Radius = 9f;
        [Tooltip("第二圈光球转一圈要几秒")]
        [Min(0.1f)] public float guardOrbRing2TurnSeconds = 18f;

        [Header("三阶段：第三圈护体光球")]
        [Tooltip("三阶段开始后**额外**加一圈的光球数量；0 = 不加")]
        [Min(0)] public int guardOrbRing3Count = 6;
        [Tooltip("第三圈半径（米）")]
        [Min(0.5f)] public float guardOrbRing3Radius = 15f;
        [Tooltip("第三圈光球转一圈要几秒")]
        [Min(0.1f)] public float guardOrbRing3TurnSeconds = 30f;

        [Header("护体光球的圆心漂移（三圈共用一个看不见的圆心）")]
        [Tooltip("圆心追 boss 的加速度（米/秒²）——越小起步越肉、越跟不上（2 大约 0.6 秒才提到上限）")]
        [Min(0.1f)] public float guardCenterAccel = 2f;
        [Tooltip("圆心速度上限（米/秒）——必须明显小于 boss 的 moveSpeed（5.5），才会一直被甩在后面")]
        [Min(0.1f)] public float guardCenterMaxSpeed = 1.2f;

        [Tooltip("护体光球是否要被声波光带照亮才显形（淡入 / 维持 / 淡出）；现在是关的，球始终全亮")]
        public bool guardOrbSonarFade = false;

        // ------------------------------------------------------------------ 二阶段怪物光带
        //
        // ★ 一阶段的光带参数在 PuzzleMonster 组件上（dungeonEmitInterval / dungeonRaysPerBurst /
        //   dungeonTrailWidth ...）。进二阶段时，下面这些**填了才覆盖**，填 -1 表示沿用一阶段。
        //   数值与曼陀罗（DungeonBoss.p2Trail*）完全一致：
        //   只覆盖单条光带的最大长度 26 -> 8 米，其余沿用 prefab 上的原值。

        [Header("二阶段怪物光带（-1 = 沿用一阶段；数值与曼陀罗一致）")]
        [Tooltip("-1 = 沿用。每次发几根")]
        public int p2TrailRaysPerBurst = -1;

        [Tooltip("-1 = 沿用。发射间隔（秒）")]
        public float p2TrailEmitInterval = -1f;

        [Tooltip("-1 = 沿用。初始不透明度")]
        public float p2TrailInitialAlpha = -1f;

        [Tooltip("-1 = 沿用。光带粗细（米）")]
        public float p2TrailWidth = -1f;

        [Tooltip("-1 = 沿用。本体淡出速度")]
        public float p2TrailBodyFadeSpeed = -1f;

        [Tooltip("-1 = 沿用。波前淡出速度")]
        public float p2TrailHeadFadeSpeed = -1f;

        [Tooltip("-1 = 沿用。单条光带最长铺多远（米）。默认 8 = 二阶段光带拉长到 8 米")]
        public float p2TrailMaxLength = 8f;

        [Tooltip("-1 = 沿用。采样间距（米）")]
        public float p2TrailSpacing = -1f;

        [Tooltip("-1 = 沿用。波前推进速度（米/秒）")]
        public float p2TrailSpeed = -1f;

        [Header("星陨")]
        [Min(1)] public int meteorCount = 3;
        [Tooltip("二阶段之后用的陨石数量")]
        [Min(1)] public int meteorCountPhase2 = 4;
        [Tooltip("三阶段之后用的陨石数量")]
        [Min(1)] public int meteorCountPhase3 = 5;

        [Tooltip("星陨的主题色：**预警圈**和**落点爆炸**共用这一个颜色，保证两边一致")]
        public Color meteorColor = new Color(1f, 0.42f, 0.15f, 1f);

        [Min(1)] public int meteorDamage = 4;
        [Tooltip("每颗落点的取点半径（米）：以玩家为心的圆内随机")]
        [Min(0f)] public float meteorSpread = 2.5f;

        [Tooltip("星陨半径（米）：伤害判定半径、预警圈半径、爆炸特效半径都用这一个值")]
        [Min(0.2f)] public float meteorBlastRadius = 3.5f;

        [Tooltip("预警圈出现到落地的时间（秒）——玩家靠这个时间躲；预警圈的持续时间也用这个值")]
        [Min(0.1f)] public float meteorWarnSeconds = 3f;

        [Tooltip("相邻两颗星陨的投放间隔（秒）")]
        [Min(0f)] public float meteorStaggerSeconds = 0.6f;

        [Header("出弹点")]
        [Tooltip("子弹从多高生成（boss 球心 4 米太高，会从玩家头顶飞过）")]
        [Min(0.2f)] public float fireHeight = 1.8f;

        // ------------------------------------------------------------------ 运行时

        private sealed class SkillSlot
        {
            public BossSkill skill;
            public float     timer;
            public bool      phase2Only;
        }

        private readonly List<SkillSlot> m_Slots = new List<SkillSlot>(6);

        private PuzzleMonster    m_Monster;
        private DungeonEnemy     m_Enemy;
        private PlayerController m_Player;

        private float m_ManaScale = 1f;

        private bool  m_Phase2;
        private bool  m_Phase3;
        private bool  m_Rewarded;

        /// <summary>是否已经解除站桩、切进游走状态机（无敌帧结束后才置 true）。</summary>
        private bool  m_RoamEnabled;

        private float m_NextCastAllowed;

        /// <summary>当前在场上的护体光球（全程常驻，只会在 boss 被销毁时收掉）。</summary>
        private readonly List<GuardOrb> m_GuardOrbs = new List<GuardOrb>(4);

        /// <summary>护体光球判碰撞用的玩家生命组件（缓存，失效时重新查找）。</summary>
        private PlayerHealth m_PlayerHealth;

        /// <summary>二阶段的第二圈光球是否已经建过（只建一次）。</summary>
        private bool m_GuardRing2Built;

        /// <summary>三阶段的第三圈光球是否已经建过（只建一次）。</summary>
        private bool m_GuardRing3Built;

        /// <summary>
        /// 护体光球那个**看不见的圆心**：三圈全都绕它转，它自己一直在追 boss。
        /// ★ 它和 boss 的位置是两回事：boss 一个位移，圆心要加速追上来，
        ///   而且速度有上限（默认 2.5，远小于 boss 的 5.5），所以永远追不齐 —— 光球会拖在身后。
        /// </summary>
        private Vector3 m_GuardCenter;

        /// <summary>圆心当前的水平速度（米/秒）。</summary>
        private Vector3 m_GuardCenterVel;

        /// <summary>圆心是否已经就位（第一次建球时把它放在 boss 身上）。</summary>
        private bool m_GuardCenterReady;

        public bool IsPhase2 => m_Phase2;
        public bool IsPhase3 => m_Phase3;

        // ------------------------------------------------------------------ 初始化

        /// <summary>由 <see cref="MonsterWaveManager"/> 在刷出 boss 后调用。</summary>
        public void Setup(PuzzleMonster monster, DungeonEnemy enemy)
        {
            m_Monster = monster;
            m_Enemy   = enemy;

            m_ManaScale = DungeonBuffState.ManaStageScale;

            m_Slots.Clear();
            AddSlot(BossSkill.LavaMissile, enableLavaMissile);
            AddSlot(BossSkill.SplitOrb,    enableSplitOrb);
            AddSlot(BossSkill.Meteor,      enableMeteor);

            // ★ 开场：每个技能**各自**抽一次完整的冷却（含 intervalMulXxx 系数），
            //   和战斗中的节奏完全一样。
            //   以前是"把首轮时间均匀铺在 intervalMin~intervalMax 上"，只有 2~4 秒，
            //   四个技能的计时器会在无敌帧（1.5 秒）刚结束时几乎同时归零，
            //   表现成"一出场就把所有技能一起放出来"。
            for (int i = 0; i < m_Slots.Count; i++)
                m_Slots[i].timer = NextInterval(m_Slots[i].skill);

            m_Player = FindObjectOfType<PlayerController>();

            // ★ 祭师**全程**游走，但解除站桩的时机放在无敌帧结束之后
            //   （见 Update 里的 m_RoamEnabled）。
            //   刷出后先和曼陀罗一阶段一样站桩 1.5 秒，再切进游走状态机，
            //   避免"冻结结束那一帧突然起跑"看起来像瞬移。

            m_Monster.DungeonHealthChanged += OnHealthChanged;
        }

        private void OnDestroy()
        {
            if (m_Monster != null)
                m_Monster.DungeonHealthChanged -= OnHealthChanged;

            // ★ 护体光球是运行时建的 GameObject，boss 被销毁时必须一起收掉
            ClearGuardOrbs();
        }

        /// <summary>
        /// boss 被 SetActive(false)（Hide 把它"删除"）时也要收掉护体光球：
        /// 那些球是**独立的根物体**，不会跟着 boss 一起被隐藏，会留在原地飘着。
        /// 下次重新启用时 <see cref="TickGuardOrbs"/> 会重新建一批。
        /// </summary>
        private void OnDisable()
        {
            ClearGuardOrbs();
        }

        private void AddSlot(BossSkill skill, bool enabled)
        {
            if (!enabled) return;

            m_Slots.Add(new SkillSlot { skill = skill });
        }

        // ------------------------------------------------------------------ 血量 / 阶段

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
            }
        }

        private void EnterPhase2()
        {
            if (m_Phase2) return;

            m_Phase2 = true;
            GrantPhaseReward("二阶段");

            // ★ 二阶段换一套怪物光带数值（没填的沿用一阶段），与曼陀罗完全一致
            ApplyPhase2Trail();

            // 任务书：三阶段技能暂时与二阶段相同，所以这里只是加速 + 发奖励
        }

        /// <summary>
        /// 二阶段的光带数值：每项 &gt;= 0 才覆盖，-1 表示沿用一阶段。
        /// 字段与曼陀罗（<see cref="DungeonBoss"/>）一一对应，两边的二阶段光带长得一样。
        /// </summary>
        private void ApplyPhase2Trail()
        {
            if (m_Monster == null) return;

            if (p2TrailRaysPerBurst   >= 0) m_Monster.dungeonRaysPerBurst       = Mathf.Max(1, p2TrailRaysPerBurst);
            if (p2TrailEmitInterval   >= 0f) m_Monster.dungeonEmitInterval      = Mathf.Max(0f, p2TrailEmitInterval);
            if (p2TrailInitialAlpha   >= 0f) m_Monster.dungeonTrailInitialAlpha = Mathf.Clamp01(p2TrailInitialAlpha);
            if (p2TrailWidth          >= 0f) m_Monster.dungeonTrailWidth        = Mathf.Max(0.001f, p2TrailWidth);
            if (p2TrailBodyFadeSpeed  >= 0f) m_Monster.dungeonTrailBodyFadeSpeed = p2TrailBodyFadeSpeed;
            if (p2TrailHeadFadeSpeed  >= 0f) m_Monster.dungeonTrailHeadFadeSpeed = p2TrailHeadFadeSpeed;
            if (p2TrailMaxLength      >= 0f) m_Monster.dungeonTrailMaxLength    = Mathf.Max(0.1f, p2TrailMaxLength);
            if (p2TrailSpacing        >= 0f) m_Monster.dungeonTrailSpacing      = Mathf.Max(0.05f, p2TrailSpacing);
            if (p2TrailSpeed          >= 0f) m_Monster.dungeonTrailSpeed        = Mathf.Max(0.1f, p2TrailSpeed);
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;
            GrantPhaseReward("三阶段");

        }

        /// <summary>
        /// 进入新阶段：回蓝 + 护盾回满。
        /// ★ 第十三周改动：转阶段不再回血（<see cref="phaseHealRatio"/> 已停用）。
        /// </summary>
        private void GrantPhaseReward(string tag)
        {
            float scale = Mathf.Max(1f, m_ManaScale);
            int manaGain = Mathf.Max(0, Mathf.RoundToInt(phaseManaGift * scale));

            DungeonMana mana = DungeonMana.Instance;
            if (mana != null) mana.Restore(manaGain);

            PlayerHealth health = FindObjectOfType<PlayerHealth>();
            if (health != null) health.SetShield(health.MaxShield);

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
                float goldScale = Mathf.Max(1f, DungeonBuffState.StageScale);

                int already = Mathf.Max(0, gold.goldPerKill);
                gold.Add(Mathf.Max(0, Mathf.RoundToInt(goldReward * goldScale) - already));
            }

        }

        // ------------------------------------------------------------------ 游走

        /// <summary>
        /// 解除站桩，接上普通怪那套"绕着玩家换射击位"的状态机。
        ///
        /// ★ 三个开关必须一起开（照抄曼陀罗三阶段的做法）：
        ///   ① enemy.holdPosition = false
        ///   ② monster.dungeonHoldPosition = false
        ///   ③ monster.dungeonPinHeight = true（竖直锁死，别被重力拉下去）
        /// </summary>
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

        // ------------------------------------------------------------------ 主循环

        private void Update()
        {
            if (m_Monster == null || m_Monster.DungeonIsDead)
            {
                // ★ 护体光球是独立根物体，boss 死了（或对象没了）就立刻收掉，
                //   否则会有一排光球停在原地一直转。
                ClearGuardOrbs();
                return;
            }

            // ★ 开局 1.5 秒无敌帧期间**不倒数**：所有技能的首轮冷却
            //   从无敌帧结束那一刻才开始算，而不是从刷出那一刻算。
            if (m_Enemy != null && m_Enemy.IsSpawnInvulnerable) return;

            // ★ 解除站桩放在**无敌帧结束之后**，和曼陀罗一阶段一样：
            //   刷出到无敌帧结束这段时间 boss 完全站桩（holdPosition 保持 true），
            //   不参与"找射击位 / 靠近"那套游走状态机，也就没有移动目标、
            //   不会在暂停结束时突然开始跑。
            //   1.5 秒一到，这一帧才切到游走状态，并用当前玩家位置刷新一次快照。
            if (!m_RoamEnabled)
            {
                m_RoamEnabled = true;
                EnableRoam();

                // ★ 无敌帧一结束先来一发星陨（"开场立威"）：不等技能轮转的自然冷却。
                //   这一发同时把星陨自己的冷却重新起算，所以不会紧接着再出一发。
                CastImmediate(BossSkill.Meteor);
            }

            // ★ 护体光球全程常驻：无敌帧结束后的第一帧建出来，之后每帧跟身，
            //   不再是一项技能（没有冷却、没有持续时间）。
            TickGuardOrbs();

            float dt = Time.deltaTime;

            // 挑"过期最久"的那个技能（避免排在后面的被饿死）
            SkillSlot best = null;

            for (int i = 0; i < m_Slots.Count; i++)
            {
                SkillSlot slot = m_Slots[i];

                slot.timer -= dt;
                if (slot.timer > 0f) continue;

                if (best == null || slot.timer < best.timer) best = slot;
            }

            if (best == null) return;

            // ★ 每招各走各的计时器：只有"任意两次技能之间的最小间隙"是共享的，
            //   一招在演的过程中，别的技能照常可以起手（没有占用窗口这回事）。
            if (Time.time < m_NextCastAllowed) return;

            best.timer = NextInterval(best.skill);

            m_NextCastAllowed = Time.time + Mathf.Max(0f, minGapBetweenCasts);

            Cast(best.skill);
        }

        private float NextInterval(BossSkill skill)
        {
            // ★ 子母光球走"固定冷却"：不吃 2~4 秒的基础区间，也不乘任何系数，
            //   一/二/三阶段各一个写死的秒数（见 splitOrbInterval*）。
            if (skill == BossSkill.SplitOrb) return SplitOrbCooldown();

            float gap = Random.Range(intervalMin, Mathf.Max(intervalMin, intervalMax));

            gap *= IntervalMulOf(skill);

            if (m_Phase2) gap *= Mathf.Clamp(phase2IntervalScale, 0.3f, 1f);

            return Mathf.Max(0.2f, gap);
        }

        /// <summary>子母光球当前的固定冷却（秒），按阶段取值。</summary>
        private float SplitOrbCooldown()
        {
            float s = m_Phase3 ? splitOrbIntervalPhase3
                    : m_Phase2 ? splitOrbIntervalPhase2
                               : splitOrbIntervalPhase1;

            return Mathf.Max(0.2f, s);
        }

        private float IntervalMulOf(BossSkill skill)
        {
            switch (skill)
            {
                case BossSkill.LavaMissile: return Mathf.Max(0.1f, intervalMulLavaMissile);
                case BossSkill.Meteor:      return Mathf.Max(0.1f, intervalMulMeteor);
                default:                    return 1f;
            }
        }

        // ------------------------------------------------------------------ 技能分发

        /// <summary>
        /// 立刻放一招，**不等轮转**（开场那发星陨用）。
        ///
        /// ★ 和 <see cref="Update"/> 里轮转发起手时的处理保持一致：
        ///   把这一招自己的计时器重置成一整个冷却、刷新"两次技能最小间隙"，
        ///   所以放完之后它会按正常节奏排队，不会连着放第二发。
        /// </summary>
        private void CastImmediate(BossSkill skill)
        {
            bool enabled = false;

            for (int i = 0; i < m_Slots.Count; i++)
            {
                if (m_Slots[i].skill != skill) continue;

                m_Slots[i].timer = NextInterval(skill);
                enabled = true;
                break;
            }

            // ★ 这一招在 prefab 上没勾（enableXxx = false）时根本不在轮转里，
            //   那就不强行放，免得出现"关掉的技能照样出招"
            if (!enabled) return;

            m_NextCastAllowed = Time.time + Mathf.Max(0f, minGapBetweenCasts);

            Cast(skill);
        }

        private void Cast(BossSkill skill)
        {

            switch (skill)
            {
                case BossSkill.LavaMissile: StartCoroutine(LavaMissileRoutine()); break;

                case BossSkill.SplitOrb:
                    // ★ 三阶段连发两次：同一帧起两条协程 = 两次同时发射
                    //   （SplitOrbRoutine 发完弹就 yield break，不占着协程，所以能立刻再发一遍）
                    // ★ 暂时关闭：把下面那行注释放开即可恢复
                    StartCoroutine(SplitOrbRoutine());
                    // if (m_Phase3) StartCoroutine(SplitOrbRoutine());
                    break;

                case BossSkill.Meteor:      CastMeteor();                         break;
            }
        }

        // ------------------------------------------------------------------ 岩浆飞弹

        /// <summary>
        /// 四周放 N 发漩涡弹，delay 后各自在**自己此刻的位置**分裂成一组扇形弹。
        /// </summary>
        private IEnumerator LavaMissileRoutine()
        {
            int count = Mathf.Max(1, lavaCount);

            var dirs    = new List<Vector3>(count);
            var bullets = new MonsterBulletRenderer.Body[count];

            // ★ 整圈先随机转一个角度：6 发的相对夹角还是 60°，只是这一轮的"起始朝向"随机
            float baseAngle = Random.value * Mathf.PI * 2f;

            for (int i = 0; i < count; i++)
            {
                float a = baseAngle + i * Mathf.PI * 2f / count;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                dirs.Add(d);

                // ★ 不常亮：和普通怪物子弹一样，只有被声波光带照亮才显形
                bullets[i] = FireBullet(d, lavaSpeed, lavaDamage, 0.3f,
                                        new Color(1f, 0.45f, 0.2f, 1f), false);
            }

            yield return new WaitForSeconds(Mathf.Max(0.1f, lavaSplitDelay));

            int splits = Mathf.Max(1, lavaSplitCount);

            for (int i = 0; i < count; i++)
            {
                MonsterBulletRenderer.Body main = bullets[i];

                // ★ 主弹在路上被墙挡掉 / 被手刀清掉就不分裂了
                if (main == null || main.dead || main.exploding) continue;

                // ★ 分裂点取**主弹此刻的真实位置**（不再按"速度 × 时间"预估）
                Vector3 center = main.pos;

                Vector3 dir = main.dir.sqrMagnitude > 1e-6f ? main.dir.normalized : dirs[i];

                for (int k = 0; k < splits; k++)
                {
                    float t = splits <= 1 ? 0f : (k / (float)(splits - 1) - 0.5f);
                    float angle = t * lavaSplitAngle * 2f;

                    Vector3 d = Quaternion.AngleAxis(angle, Vector3.up) * dir;

                    // ★ 分裂弹同样不常亮
                    MonsterBulletRenderer.Body split =
                        FireBulletFrom(center, d, lavaSplitSpeed, lavaSplitDamage,
                                       0.24f, new Color(1f, 0.62f, 0.3f, 1f), false);

                    if (split == null) continue;

                    // ★★ 继承主弹"分裂前"的可见状态 ★★
                    //   不能让它按刚出生的 Fade.Hidden 重来一遍 —— 那样主弹一炸，
                    //   分裂弹会整片消失、再等声波扫到才重新淡入，看起来像凭空蒸发。
                    //   fade / fadeTimer / alpha 三个一起抄，下一帧的状态机输出和主弹完全一致：
                    //   · 主弹正淡入（半透明）  -> 分裂弹从同一个 fadeTimer 接着淡入，透明度一模一样
                    //   · 主弹正全亮维持        -> 分裂弹 alpha 1，维持计时从主弹已数到的地方继续往下数
                    split.fade      = main.fade;
                    split.fadeTimer = main.fadeTimer;
                    split.alpha     = main.alpha;
                }

                // ★ 主弹分裂完就消失，不再继续往前飞
                main.dead = true;
            }
        }

        // ------------------------------------------------------------------ 子母光球

        /// <summary>
        /// 朝一个**完全随机**的水平方向发两枚穿透弹（正反各一枚，方向不朝向玩家）。
        /// **发射点**先留一个分身，之后每枚弹飞行途中每隔 <see cref="orbCloneInterval"/> 秒
        /// 在原地再留一个分身，分身在短暂时间里向垂直于飞行方向的两侧打条弹。
        ///
        /// ★ 分身**没有数量上限**：只要这颗穿透弹还活着（没被手刀清掉、没撞墙、没过 6 秒寿命），
        ///   就每 1 秒留一个。弹的本体寿命就是天然的上限。
        /// </summary>
        private IEnumerator SplitOrbRoutine()
        {
            // ★★ 发射方向完全随机 ★★
            //   不再朝玩家瞄准：随便取一个水平方位角，两颗主弹沿这条线的正反方向射出，
            //   所以落到哪里完全看运气（分身也就跟着出现在随机位置）。
            float yaw = Random.Range(0f, 360f);
            Vector3 dir = Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward;

            // ★ 发射点也留一个分身：两颗主弹是从同一个点射出的，
            //   所以这里只立一颗，位置就是主弹的出生点（FireOrigin）。
            //   它在原地一边挨打一边往两侧打条弹，等于把"出招点"变成一个小火力点。
            SpawnOrbClone(FireOrigin, dir);

            StartCoroutine(SingleOrbRoutine(dir));
            StartCoroutine(SingleOrbRoutine(-dir));

            yield break;
        }

        /// <summary>单枚穿透弹 + 沿途分身。</summary>
        private IEnumerator SingleOrbRoutine(Vector3 dir)
        {
            MonsterBulletRenderer.Body orb = FireBullet(dir, orbSpeed, orbDamage, 0.32f,
                                                        new Color(1f, 0.55f, 0.85f, 1f), true);

            // ★ 主弹是**穿透弹**：打到玩家只扣一次血，弹体不消失，直接从人身上穿过去。
            //   （分身不是穿透弹：它是停在原地的实体，碰到人就该炸。）
            if (orb != null) orb.piercePlayer = true;

            float interval = Mathf.Max(0.1f, orbCloneInterval);

            while (true)
            {
                yield return new WaitForSeconds(interval);

                // ★ 分身留在**穿透弹此刻的真实位置**上，不是按"速度 × 时间"预估的点。
                //   预估点在匀速直线飞行时恰好重合，可一旦这颗弹被手刀清掉、被墙挡住、
                //   或者速度被改过，就会在空地上凭空冒出一个分身 —— 所以这里直接读 b.pos。
                if (orb == null || orb.dead || orb.exploding) yield break;

                // ★★ 分身是有实体的弹体 ★★
                //
                //   需求："子母光球在原地留下的分身应当也是有实体的，能被玩家撞到后消失并造成伤害"
                //
                //   ★ 以前这里只记了一个坐标、然后从这个坐标往外打条弹，
                //     分身本身在场上根本不存在 —— 玩家从它身上走过去什么都不发生。
                //   ★ 现在直接生成一颗 **速度 0 的弹体**：它停在原地不飞，但
                //     碰撞、伤害、被手刀清掉、到时消失，全都走子弹那一套逻辑。
                SpawnOrbClone(orb.pos, dir);
            }
        }

        /// <summary>
        /// 在 <paramref name="pos"/> 立一颗"分身"：速度 0 的实体弹，原地不动，
        /// 同时向垂直于 <paramref name="dir"/> 的两侧打条弹。
        ///
        /// ★ 分身**没有数量上限**：主弹还活着就每隔 <see cref="orbCloneInterval"/> 秒留一颗，
        ///   弹的本体寿命就是天然的上限。
        /// ★ 条弹轮数按阶段走：一阶段 <see cref="orbBarBursts"/>（15 轮 = 30 发）、
        ///   二阶段 <see cref="orbBarBurstsPhase2"/>（15 轮 = 30 发）、
        ///   三阶段 <see cref="orbBarBurstsPhase3"/>（15 轮 = 30 发）。
        /// </summary>
        private MonsterBulletRenderer.Body SpawnOrbClone(Vector3 pos, Vector3 dir)
        {
            int bursts = m_Phase3 ? Mathf.Max(1, orbBarBurstsPhase3)
                       : m_Phase2 ? Mathf.Max(1, orbBarBurstsPhase2)
                                  : Mathf.Max(1, orbBarBursts);

            // 分身活到"最后一轮条弹打完"，所以寿命必须跟着轮数一起变
            float life = Mathf.Max(0.4f, bursts * Mathf.Max(0.1f, orbBarInterval) + 0.2f);

            MonsterBulletRenderer.Body clone =
                FireBulletFrom(pos, dir, 0.4f, orbDamage, 0.32f,
                               new Color(1f, 0.55f, 0.85f, 1f), true);

            if (clone == null) return null;

            clone.speed                  = 0f;      // 原地不动
            clone.maxLifetime            = life;    // 条弹打完就消散
            clone.explodeSeconds         = 0.2f;    // 消失/被打掉时只原地缩一下
            clone.explodeScaleMultiplier = 1f;

            StartCoroutine(OrbBarRoutine(clone, Vector3.Cross(Vector3.up, dir).normalized, bursts));

            return clone;
        }

        /// <summary>分身：向两侧各打几轮条弹；分身在场上被撞掉 / 到时消失后就不打了。</summary>
        private IEnumerator OrbBarRoutine(MonsterBulletRenderer.Body clone, Vector3 side, int bursts)
        {
            for (int i = 0; i < bursts; i++)
            {
                // ★ 分身被打掉（玩家撞到 / 手刀清掉 / 到时消散）就不再往外打条弹
                if (clone == null || clone.dead || clone.exploding) yield break;

                Vector3 origin = clone.pos;

                Color barColor = new Color(1f, 0.55f, 0.85f, 1f);

                FireBulletFrom(origin, side, orbBarSpeed, orbBarDamage, 0.22f, barColor, true);
                FireBulletFrom(origin, -side, orbBarSpeed, orbBarDamage, 0.22f, barColor, true);

                yield return new WaitForSeconds(Mathf.Max(0.1f, orbBarInterval));
            }
        }

        // ------------------------------------------------------------------ 护体光球

        /// <summary>护体光球本体半径（米）：画出来多大、就判多远（球体 scale = 半径 × 2）。</summary>
        private const float GuardOrbVisualRadius = 0.8f;

        /// <summary>玩家胶囊体的水平半径：判"球碰到人"时要加上它。</summary>
        private const float PlayerBodyRadius = 0.5f;

        /// <summary>同一颗球碰到玩家之后的冷却（秒）：这 1 秒内它不再碰玩家。</summary>
        private const float GuardOrbContactCooldown = 1f;

        /// <summary>护体光球离地高度（贴玩家胸口，别埋进地板）。</summary>
        private const float GuardOrbHeight = 1.2f;

        /// <summary>护体光球的颜色：球体本身和"碰到人时那团爆炸"共用这一个色。</summary>
        private static readonly Color GuardOrbColor = new Color(1f, 0.85f, 0.4f, 1f);

        /// <summary>护体光球碰到人时那团爆炸的视觉半径（米）。</summary>
        private const float GuardOrbBlastRadius = 1.5f;

        /// <summary>
        /// 护体光球的淡入时长（秒）。
        /// ★ 光球是自建的球体 GameObject，不是子弹 Body，所以它不读 Body.fadeInSeconds，
        ///   单独在这里写一份；数值和岩浆弹保持一致（0.3 秒）。
        /// </summary>
        private const float GuardOrbFadeInSeconds = 0.3f;

        /// <summary>一颗护体光球：绕 boss 转的实体球，不再是子弹。</summary>
        private sealed class GuardOrb
        {
            public GameObject go;
            public Transform  tr;
            public Material   mat;
            public float      angle;
            public float      cooldown;

            /// <summary>这一颗的环绕半径（米）。外圈和内圈各自不同。</summary>
            public float      radius;

            /// <summary>这一颗的角速度（弧度/秒）。</summary>
            public float      spin;

            /// <summary>被声波光带照亮的淡入淡出状态（和子弹同一套状态机）。</summary>
            public MonsterBulletRenderer.Fade fade = MonsterBulletRenderer.Fade.Hidden;
            public float      fadeTimer;
            public float      alpha;
        }

        /// <summary>
        /// 护体光球：一圈球绕 boss 转，**不往外射任何子弹**，从无敌帧结束起**全程常驻**。
        ///
        /// ★ 只有玩家自己撞上去才掉血；撞到之后球**不消失**，
        ///   只是这一颗进入 1 秒冷却，冷却期间不再和玩家结算碰撞。
        /// ★ 球是运行时建的球体（不带碰撞体），位置每帧跟着 boss 转。
        /// ★ 不再是"技能"：没有持续时间、没有冷却，第一帧建出来以后一直转到 boss 死。
        /// ★ 二阶段开始后**再加一圈**（顺时针）：数量 / 半径 / 转速见 guardOrbRing2*，内圈完全不变。
        /// ★ 三阶段再加一圈（逆时针）：见 guardOrbRing3*。
        /// </summary>
        private void TickGuardOrbs()
        {
            // ★ 圆心第一次就位：直接放在 boss 身上（开局不该出现"从原点飞过去"的怪画面）
            if (!m_GuardCenterReady)
            {
                m_GuardCenter      = transform.position;
                m_GuardCenterVel   = Vector3.zero;
                m_GuardCenterReady = true;
            }

            EnsureGuardOrbs();

            // 玩家可能被销毁重建（换场景 / 复活），缓存失效时重新找一次
            if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();

            PlayerHealth ph = m_PlayerHealth;

            float dt = Time.deltaTime;

            // ★ 圆心先走，再按新圆心算每颗球的位置（同一帧内球和圆心不会差一帧）
            TickGuardOrbCenter(dt);

            for (int i = 0; i < m_GuardOrbs.Count; i++)
            {
                GuardOrb orb = m_GuardOrbs[i];
                if (orb == null || orb.go == null || orb.tr == null) continue;

                orb.angle    += orb.spin * dt;
                orb.cooldown -= dt;

                Vector3 center = GuardOrbCenter(orb.angle, orb.radius);
                orb.tr.position = center;

                // ★ 光球也要被声波光带照亮才显形（和怪物子弹同样的淡入 / 维持 / 淡出）
                //   —— 这个效果目前是关的（guardOrbSonarFade = false），光球始终全亮。
                if (guardOrbSonarFade) TickGuardOrbFade(orb, center, dt);

                // ★ 无敌帧里的玩家不和护体光球发生任何碰撞：既不结算伤害，也不触发这颗球的冷却
                if (ph == null || ph.IsInvincible || orb.cooldown > 0f) continue;

                Vector2 d = new Vector2(ph.transform.position.x - center.x,
                                        ph.transform.position.z - center.z);

                if (d.magnitude > GuardOrbVisualRadius + PlayerBodyRadius) continue;

                // ★ 碰到人：球不消失，只让这一颗进入 1 秒冷却；同时在球心放一团爆炸特效
                ph.TakeDamage(guardOrbDamage);
                orb.cooldown = GuardOrbContactCooldown;

                SpawnGuardOrbBlast(center);
            }
        }

        /// <summary>
        /// 护体光球的"被声波照亮"状态机：和 <see cref="MonsterBulletRenderer"/> 里子弹那套
        /// （Hidden -> FadingIn -> Holding -> FadingOut）逐条对应，时长也读同一组全局值。
        ///
        /// ★ 判定用 <see cref="MonsterBulletRenderer.IsSonarNear"/>，就是子弹自己用的那个函数，
        ///   所以同一时刻子弹亮、光球也亮，不会出现两套判定各亮各的。
        /// ★ 光球是自建球体（不是子弹），所以这里只能自己算 alpha，再写进材质颜色。
        /// </summary>
        private void TickGuardOrbFade(GuardOrb orb, Vector3 center, float dt)
        {
            bool lit = MonsterBulletRenderer.IsSonarNear(center, DungeonMonsterBullet.sonarDetectRadius);

            switch (orb.fade)
            {
                case MonsterBulletRenderer.Fade.Hidden:
                    if (lit)
                    {
                        orb.fade      = MonsterBulletRenderer.Fade.FadingIn;
                        orb.fadeTimer = 0f;
                    }
                    break;

                case MonsterBulletRenderer.Fade.FadingIn:
                    orb.fadeTimer += dt;
                    orb.alpha = Mathf.Clamp01(orb.fadeTimer / Mathf.Max(0.01f, GuardOrbFadeInSeconds));

                    if (orb.fadeTimer >= GuardOrbFadeInSeconds)
                    {
                        orb.alpha     = 1f;
                        orb.fade      = MonsterBulletRenderer.Fade.Holding;
                        orb.fadeTimer = 0f;
                    }
                    break;

                case MonsterBulletRenderer.Fade.Holding:
                    orb.alpha = 1f;
                    orb.fadeTimer += dt;

                    if (orb.fadeTimer >= Mathf.Max(0f, DungeonMonsterBullet.holdSeconds))
                    {
                        // 还泡在光带里就继续保持全亮
                        if (lit)
                        {
                            orb.fadeTimer = 0f;
                            break;
                        }

                        orb.fade      = MonsterBulletRenderer.Fade.FadingOut;
                        orb.fadeTimer = 0f;
                    }
                    break;

                case MonsterBulletRenderer.Fade.FadingOut:
                    // 淡出途中又被扫到 -> 直接回到全亮
                    if (lit)
                    {
                        orb.alpha     = 1f;
                        orb.fade      = MonsterBulletRenderer.Fade.Holding;
                        orb.fadeTimer = 0f;
                        break;
                    }

                    orb.fadeTimer += dt;
                    orb.alpha = 1f - Mathf.Clamp01(orb.fadeTimer / Mathf.Max(0.01f, DungeonMonsterBullet.fadeOutSeconds));

                    if (orb.fadeTimer >= DungeonMonsterBullet.fadeOutSeconds)
                    {
                        orb.alpha = 0f;
                        orb.fade  = MonsterBulletRenderer.Fade.Hidden;
                    }
                    break;
            }

            ApplyGuardOrbAlpha(orb);
        }

        /// <summary>把当前的 alpha 写进这颗球自己的材质（每颗球都有独立材质，不会互相影响）。</summary>
        private void ApplyGuardOrbAlpha(GuardOrb orb)
        {
            if (orb.mat == null) return;

            Color c = GuardOrbColor;
            c.a = orb.alpha;

            if (orb.mat.HasProperty("_Color"))     orb.mat.SetColor("_Color", c);
            if (orb.mat.HasProperty("_BaseColor")) orb.mat.SetColor("_BaseColor", c);
        }

        /// <summary>
        /// 建光圈：第一圈在第一帧建，第二圈进入二阶段后补上、第三圈进入三阶段后补上
        /// （各建一次，不重复建）。
        ///
        /// ★ 转向：第一圈逆时针、第二圈顺时针（和第一圈对着转）、第三圈又回到逆时针。
        /// </summary>
        private void EnsureGuardOrbs()
        {
            if (m_GuardOrbs.Count == 0)
                AddGuardOrbRing(guardOrbCount, guardOrbRadius, guardOrbTurnSeconds, false);

            if (m_Phase2 && !m_GuardRing2Built)
            {
                m_GuardRing2Built = true;
                AddGuardOrbRing(guardOrbRing2Count, guardOrbRing2Radius, guardOrbRing2TurnSeconds, true);
            }

            if (m_Phase3 && !m_GuardRing3Built)
            {
                m_GuardRing3Built = true;
                AddGuardOrbRing(guardOrbRing3Count, guardOrbRing3Radius, guardOrbRing3TurnSeconds, false);
            }
        }

        /// <summary>往场上加一圈光球。</summary>
        private void AddGuardOrbRing(int count, float radius, float turnSeconds, bool clockwise)
        {
            count = Mathf.Max(0, count);
            if (count <= 0) return;

            float spin = Mathf.PI * 2f / Mathf.Max(0.1f, turnSeconds);
            if (clockwise) spin = -spin;

            for (int i = 0; i < count; i++)
                m_GuardOrbs.Add(CreateGuardOrb(i * (Mathf.PI * 2f / count), radius, spin));
        }

        /// <summary>光球在 <paramref name="angle"/> 角度、半径 <paramref name="radius"/> 上的世界坐标。</summary>
        private Vector3 GuardOrbCenter(float angle, float radius)
        {
            // ★ 绕的是那个"看不见、一直在追 boss 的圆心"，不是 boss 本人。
            return m_GuardCenter
                 + Vector3.up * GuardOrbHeight
                 + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
        }

        /// <summary>
        /// 看不见的圆心追 boss：有加速度、有速度上限，所以**永远慢半拍**。
        ///
        /// ★ 速度上限（默认 1.2 米/秒）远小于 boss 的 moveSpeed（5.5），
        ///   所以 boss 一动，圆心就被甩在后面，三圈光球跟着掉队。
        /// ★ 用 √(2·a·d) 当"刹车曲线"：快到 boss 时自动减速，不会冲过头再来回抖。
        /// ★ 没有任何"到了就算追上"的距离死区：只要没重合就一直往 boss 挪，
        ///   停下时它会一点点蹭到正中心（1.2 米/秒，不会突然吸过去）。
        /// </summary>
        private void TickGuardOrbCenter(float dt)
        {
            if (dt <= 0f) return;

            Vector3 boss = transform.position;

            Vector3 to = boss - m_GuardCenter;
            to.y = 0f;                                  // 只在水平面上追，高度由 boss 自己决定

            float dist = to.magnitude;

            // ★ 只留数值上的防抖阈值（2 厘米），不是"到达半径"
            if (dist <= 0.02f)
            {
                m_GuardCenter    = boss;
                m_GuardCenterVel = Vector3.zero;
                return;
            }

            float accel    = Mathf.Max(0.1f, guardCenterAccel);
            float maxSpeed = Mathf.Max(0.1f, guardCenterMaxSpeed);

            Vector3 dir = to / dist;

            // 想要的速度：上限和"现在开始一直刹车刚好停在 boss 上"取小的那个
            float desired = Mathf.Min(maxSpeed, Mathf.Sqrt(2f * accel * dist));

            // 速度朝目标速度靠，每秒最多改 accel —— 这就是"明显的加速度"
            m_GuardCenterVel = Vector3.MoveTowards(m_GuardCenterVel, dir * desired, accel * dt);

            m_GuardCenter += m_GuardCenterVel * dt;

            // 大 dt 时一步可能跨过 boss：判一下是不是已经越过去了，越过去就贴住
            //   （注意：这里不是"追上就归位"，只有真的从它身上穿过去才会触发）
            Vector3 left = boss - m_GuardCenter;
            left.y = 0f;

            if (Vector3.Dot(left, dir) <= 0f)
            {
                m_GuardCenter    = boss;
                m_GuardCenterVel = Vector3.zero;
            }
        }

        /// <summary>
        /// 护体光球撞到玩家时，在**球心**放一团爆炸特效。
        ///
        /// ★ 纯视觉：伤害已经由 <see cref="guardOrbDamage"/> 那一句结算过了，
        ///   这里 damage / blastDamage 都必须为 0，否则一次碰撞会扣两次血。
        ///   （PlayerHealth.TakeDamage 对 amount &lt;= 0 直接返回，不会骗出无敌帧。）
        /// ★ 颜色用 <see cref="GuardOrbColor"/>，和球体本身一致；视觉半径 1.5 米。
        /// </summary>
        private void SpawnGuardOrbBlast(Vector3 center)
        {
            const float core = 1f;      // 本体半径 1 米，倍率就是视觉半径

            MonsterBulletRenderer.Body b = FireBulletFrom(
                center, Vector3.up, 0.4f, 1, core, GuardOrbColor, false);

            if (b == null) return;

            b.speed                  = 0f;                       // 原地不动
            b.damage                 = 0;                        // 纯视觉
            b.explosive              = false;                    // 不做溅射
            b.blastRadius            = GuardOrbBlastRadius;
            b.blastDamage            = 0;
            b.explodeSeconds         = 0.3f;
            b.explodeScaleMultiplier = GuardOrbBlastRadius / core;
            b.maxLifetime            = 0.05f;                    // 生成即炸
        }

        /// <summary>建一颗光球：球体 + 和子弹同款的透明材质，碰撞全靠自己的距离判定。</summary>
        private GuardOrb CreateGuardOrb(float angle, float radius, float spin)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "GuardOrb";

            // ★ 不用物理：碰撞由上面的水平距离判定，球体本身不参与任何 Collider 检测
            Collider col = go.GetComponent<Collider>();
            if (col != null) Destroy(col);

            go.transform.position   = GuardOrbCenter(angle, radius);
            go.transform.localScale = Vector3.one * (GuardOrbVisualRadius * 2f);

            Material mat = null;
            var mr = go.GetComponent<MeshRenderer>();

            if (mr != null)
            {
                mat = EchoRuntimeMaterials.AimOverlay(GuardOrbColor);

                if (mat != null)
                {
                    // 透明队列、不写深度。
                    // ★ 注意：AimOverlay 这个 shader 在 Pass 里把 ZTest 硬编码成 Always 了，
                    //   所以下面这句 SetInt 其实改不动它 —— 光球目前**会透过墙画出来**。
                    mat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                    mat.SetInt("_ZWrite", 0);
                    mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

                    mr.sharedMaterial = mat;
                }

                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows    = false;
            }

            GuardOrb orb = new GuardOrb
            {
                go     = go,
                tr     = go.transform,
                mat    = mat,
                angle  = angle,
                radius = radius,
                spin   = spin,

                // ★ 淡入淡出关掉时出生就直接全亮；开着才从 alpha 0 等声波扫过来
                alpha  = guardOrbSonarFade ? 0f : 1f,
                fade   = guardOrbSonarFade ? MonsterBulletRenderer.Fade.Hidden
                                           : MonsterBulletRenderer.Fade.Holding,
            };

            // ★ 把上面定的初始 alpha 写进材质（关掉淡入淡出时这一步就是"出生即全亮"）
            ApplyGuardOrbAlpha(orb);

            return orb;
        }

        /// <summary>收掉所有护体光球（连运行时材质一起销毁，别留下泄漏的 Material）。</summary>
        private void ClearGuardOrbs()
        {
            for (int i = 0; i < m_GuardOrbs.Count; i++)
            {
                GuardOrb orb = m_GuardOrbs[i];
                if (orb == null) continue;

                if (orb.go != null) Destroy(orb.go);
                if (orb.mat != null) Destroy(orb.mat);
            }

            m_GuardOrbs.Clear();

            // ★ 圆心也要复位：下次重建光球时它重新落在 boss 身上，
            //   而不是从上一局死掉的位置慢慢飘过来
            m_GuardCenterReady = false;
            m_GuardCenterVel   = Vector3.zero;

            // 球收干净了，"哪几圈已建"的标记也要跟着复位，下次重建时按当时阶段重新补圈
            m_GuardRing2Built = false;
            m_GuardRing3Built = false;
        }

        // ------------------------------------------------------------------ 星陨

        /// <summary>
        /// 星陨：在玩家附近标出落点（收缩的预警环），warn 秒后落点爆炸。
        ///
        /// ★ 为什么不用"从天而降的子弹"：
        ///   房间只有 6 米高，从 +6 米生成的子弹会卡在天花板里、或者直接穿地板，
        ///   最后在空气里爆炸，玩家一点事都没有（上一版的 bug 就在这）。
        ///   ★ 现在改为：环带预警 -> 到点直接在**落点**引爆一颗爆炸弹，
        ///     伤害走 MonsterBulletRenderer 现成的 blastRadius / blastDamage。
        /// </summary>
        private void CastMeteor()
        {
            int count = m_Phase3 ? Mathf.Max(1, meteorCountPhase3)
                      : m_Phase2 ? Mathf.Max(1, meteorCountPhase2)
                                 : Mathf.Max(1, meteorCount);

            StartCoroutine(MeteorSequentialRoutine(count));
        }

        /// <summary>
        /// 逐个投放的星陨：相邻两颗间隔 <see cref="meteorStaggerSeconds"/> 秒，
        /// 每颗落点 = 玩家当前位置 + 半径 <see cref="meteorSpread"/> 的圆内随机点。
        /// </summary>
        private IEnumerator MeteorSequentialRoutine(int count)
        {
            float gap = Mathf.Max(0f, meteorStaggerSeconds);

            for (int i = 0; i < count; i++)
            {
                if (m_Monster == null || m_Monster.DungeonIsDead) yield break;

                PlayerController player = PlayerAt();

                Vector3 c = player != null
                          ? player.transform.position
                          : transform.position;

                Vector2 off = Random.insideUnitCircle * Mathf.Max(0f, meteorSpread);

                Vector3 target = new Vector3(c.x + off.x, 0.4f, c.z + off.y);

                StartCoroutine(MeteorOneRoutine(target, 0f));

                if (i < count - 1 && gap > 0f)
                    yield return new WaitForSeconds(gap);
            }
        }

        // ------------------------------------------------------------------ 星陨：落点 / 结算

        /// <summary>
        /// 预警特效：两层叠在一起。
        ///   · 主圈（实心圆盘，inner = 0）：半径从 <paramref name="radius"/> 一路收到 0，
        ///     收完就是爆炸时刻；
        ///   · 边缘圈（细圆环）：半径**固定**在 <paramref name="radius"/>，颜色比主圈浅一点，
        ///     标出爆炸的真实范围；寿命刚好等于 warn —— 落地爆炸那一刻一起消失。
        /// </summary>
        private void SpawnWarnRing(Vector3 target, float warn, float radius)
        {
            float outer  = radius;
            float inner  = 0f;                   // 实心：不留内孔
            float shrink = (outer - inner) / Mathf.Max(0.05f, warn);

            // ★ 淡入 / 保持 / 淡出加起来必须覆盖整个 warn，否则预警圈会比爆炸早消失。
            //   （以前 hold 写死 warn*0.6，warn 拉到 1.8 秒时圈会在爆炸前 0.4 秒就看不见了。）
            const float fadeIn  = 0.08f;
            const float fadeOut = 0.25f;

            float hold = Mathf.Max(0f, warn - fadeIn - fadeOut);

            MonsterRingAnnulusFx.Spawn(
                target,
                meteorColor,
                inner, outer, 0.9f, shrink,
                fadeIn, hold, fadeOut);

            // ---- 边缘静态圈：不收缩，半径固定，颜色与主圈一致 ----
            const float edgeWidth = 0.12f;

            Color edgeColor = meteorColor;

            MonsterRingAnnulusFx edge = MonsterRingAnnulusFx.Spawn(
                target,
                edgeColor,
                Mathf.Max(0f, radius - edgeWidth), radius,
                0.55f, 0f,
                fadeIn, hold, fadeOut);

            // 压低 1 厘米，避免和主圈完全共面
            if (edge != null)
            {
                Vector3 p = edge.transform.position;
                p.y -= 0.01f;
                edge.transform.position = p;
            }
        }

        /// <summary>
        /// 结算一颗陨石的伤害：落点在 <paramref name="radius"/> 内（含护罩外沿）就扣一次。
        /// </summary>
        private bool ResolveMeteorDamage(Vector3 point, float radius)
        {
            // 爆炸表现（伤害单独结算，所以这里的 blastDamage 设为 0）
            SpawnBlastVisual(point);

            PlayerHealth ph = FindObjectOfType<PlayerHealth>();
            if (ph == null) return false;

            // ★ 落点爆炸碰到护罩就算命中
            float shell = PlayerGuardSkill.WorldShellOuter;

            float d = Vector2.Distance(
                new Vector2(ph.transform.position.x, ph.transform.position.z),
                new Vector2(point.x, point.z));

            bool hit = d <= radius + shell;

            if (hit) ph.TakeDamage(Mathf.Max(1, meteorDamage));

            return hit;
        }

        /// <summary>
        /// 落点的爆炸表现：**原样照抄怪物「爆炸弹」的爆炸数据**，只改颜色和半径。
        ///
        /// 爆炸弹那边（DungeonMonsterSkills.DoExplosiveShot）决定"这团爆炸长什么样"的只有三样：
        ///   · 本体半径 selfRadius = explosiveBulletRadius（1 米）
        ///   · 视觉倍率  explodeScaleMultiplier = 视觉半径 / 本体半径
        ///   · 时长      explodeSeconds = DungeonMonsterBullet.explodeSeconds（0.5 秒）
        /// 这里一个字都不改：本体仍是 1 米，倍率 = meteorBlastRadius / 1，时长仍是 0.5 秒，
        /// 只把颜色换成 meteorColor（跟预警圈同色）、视觉半径换成 meteorBlastRadius。
        ///
        /// ★ 唯一和爆炸弹不同的地方：maxLifetime = 0.05 —— 爆炸弹要飞出去撞东西才炸，
        ///   这里要**落地就炸**。其余字段（含 alwaysVisible）一律不动。
        ///   ★ 顺带说明 why 不需要 alwaysVisible：Body 出生时是 fade = Hidden、alpha = 0，
        ///     但 `Explode()` 会把 alpha 直接置 1，而且 exploding 期间 Update 只跑 ExplodeTick、
        ///     完全不进 FadeTick —— 所以**爆炸这一瞬间从来不受声波影响**，
        ///     给它加 alwaysVisible 是多余的。
        /// ★ 这一团**完全不打伤害**：damage = 0、explosive = false。
        ///   陨石伤害统一由 ResolveMeteorDamage 一次性结算，
        ///   否则这团视觉会在落点再补一次直击/溅射，等于双倍扣血。
        /// </summary>
        private void SpawnBlastVisual(Vector3 ground)
        {
            float radius = Mathf.Max(0.5f, meteorBlastRadius);

            float core = 1f;                                            // 爆炸弹本体半径 1 米

            MonsterBulletRenderer.Body b = FireBulletFrom(
                ground + Vector3.up * 0.3f, Vector3.up, 0.4f, 1,
                core, meteorColor, false);

            if (b == null) return;

            // ★ 纯视觉，原地不动：速度归零后位移检测整段跳过，
            //   这一团就不会在第一帧被"起始球体压在地板里"的假命中打断。
            b.speed                  = 0f;
            b.damage                 = 0;                              // 纯视觉
            b.explosive              = false;                          // 不做溅射
            b.blastRadius            = radius;
            b.blastDamage            = 0;
            b.explodeSeconds         = 0.5f;                           // = DungeonMonsterBullet.explodeSeconds
            b.explodeScaleMultiplier = Mathf.Max(1f, radius / core);    // 3.5 / 1 = 3.5 倍
            b.maxLifetime            = 0.05f;                          // 落地即炸
        }

        /// <summary>一颗陨石：选好落点后单独砸一次。</summary>
        private IEnumerator MeteorOneRoutine(Vector3 target, float startDelay)
        {
            if (startDelay > 0f)
                yield return new WaitForSeconds(startDelay);

            float warn   = Mathf.Max(0.1f, meteorWarnSeconds);
            float radius = Mathf.Max(0.5f, meteorBlastRadius);

            SpawnWarnRing(target, warn, radius);

            yield return new WaitForSeconds(warn);

            ResolveMeteorDamage(target, radius);
        }

        // ------------------------------------------------------------------ 工具

        private Vector3 FireOrigin
            => new Vector3(transform.position.x, Mathf.Max(0.3f, fireHeight), transform.position.z);

        private PlayerController PlayerAt()
        {
            if (m_Player == null) m_Player = FindObjectOfType<PlayerController>();
            return m_Player;
        }

        private MonsterBulletRenderer.Body FireBullet(Vector3 dir, float speed, int damage,
                                                      float radius, Color color, bool alwaysVisible)
        {
            return FireBulletFrom(FireOrigin, dir, speed, damage, radius, color, alwaysVisible);
        }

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
            else
            {
                // ★ 交给声波光带：出生时 Fade.Hidden / alpha 0（Body 默认值），
                //   等波前进入 sonarDetectRadius 才淡入 -> 维持 -> 淡出。
                //   三个时长全部读普通怪物子弹的全局值，和它们完全同步。
                b.fadeInSeconds  = DungeonMonsterBullet.fadeInSeconds;
                b.holdSeconds    = DungeonMonsterBullet.holdSeconds;
                b.fadeOutSeconds = DungeonMonsterBullet.fadeOutSeconds;
            }

            return b;
        }
    }
}