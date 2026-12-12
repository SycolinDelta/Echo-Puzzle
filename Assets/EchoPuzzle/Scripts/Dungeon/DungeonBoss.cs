using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · Boss 挑战】曼陀罗魔花（第十二周）。
    ///
    /// ── 原版机制（元气骑士）──────────────────────────────────
    ///   站桩不动的花型 boss，技能全部是原地弹幕：
    ///     · 魔花之毒：身边放毒圈，站在里面持续掉血
    ///     · 毒液飞针：朝玩家方向打出一排条形毒针（中毒）
    ///     · 陀罗轮转：四臂螺旋弹幕，边转边射
    ///     · 飞花流叶：向四周撒慢速泡泡弹
    ///   半血「愤怒」后追加：
    ///     · 愤怒之音：把玩家往自己身上拽
    ///     · 子母飞刺：四个斜向锥弹，飞行途中向两侧分裂出泡泡弹
    ///
    /// ── 和普通怪的区别（任务书要求）────────────────────────
    ///   ★ 技能池**不随层数扩充**
    ///   ★ 每个技能有**各自独立的冷却**（互不影响）
    ///       举例：A/B/C 三个技能各自随机 2~4 秒，
    ///       谁到点就放谁，放完各自重新掷 2~4 秒。
    ///   ★ 站桩不动、没有被动
    ///   ★ 初始 480 血，每层 ×1.25（由 PuzzleMonster.DungeonMaxHealth 自动算）
    ///   ★ 半血进二阶段：给玩家一次性 120 点回蓝
    ///   ★ 击杀奖励：80 回蓝 + 60 金币，回蓝随层 ×1.2、金币随层 ×1.25
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Boss")]
    public sealed class DungeonBoss : MonoBehaviour
    {
        private enum BossSkill
        {
            PoisonRing,     // 魔花之毒
            NeedleBarrage,  // 毒液飞针
            Spiral,         // 陀罗轮转
            FlowerRain,     // 飞花流叶
            Pull,           // 愤怒之音（二阶段）
            ClusterSpike,   // 子母飞刺（二阶段）
        }

        [Header("技能节奏（每个技能独立计时）")]
        [Tooltip("单个技能两次释放之间的最短间隔（秒）")]
        [Min(0.2f)] public float intervalMin = 2f;

        [Tooltip("单个技能两次释放之间的最长间隔（秒）")]
        [Min(0.3f)] public float intervalMax = 4f;

        [Tooltip("二阶段（愤怒）后间隔乘以这个系数，越小越密集")]
        [Range(0.3f, 1f)] public float phase2IntervalScale = 0.9f;

        [Tooltip("任意两次技能之间至少隔这么久（秒）。" +
                 "避免几个技能的计时器碰巧同时到点，一帧里糊玩家一脸")]
        [Min(0f)] public float minGapBetweenCasts = 0.45f;

        // =================================================================
        //   调参区（给组长用）
        //
        //   ★ 下面这些默认值就是"现在这版"，改哪个只影响哪个技能。
        //   ★ 频率 = intervalMin/Max × 该技能的 intervalMul（越大越少放）
        //   ★ 没有"占用窗口"这回事：一招在演的时候，别的技能照常起手，
        //     只有 minGapBetweenCasts 这个共享的最小间隙在限速。
        //   ★ 想彻底关掉某个技能：把它的 enable 勾掉即可（二阶段的关掉也不会解锁）
        // =================================================================

        [Header("技能开关")]
        public bool enablePoison = true;
        public bool enableNeedle = true;
        public bool enableSpiral = true;
        public bool enableRain = true;
        public bool enablePull = true;
        public bool enableCluster = true;

        [Header("各技能冷却倍率（1 = 用上面的 2~4 秒；2 = 间隔翻倍，更少放）")]
        [Min(0.1f)] public float intervalMulPoison  = 2f;
        [Min(0.1f)] public float intervalMulNeedle  = 2f;
        [Min(0.1f)] public float intervalMulSpiral  = 1f;
        [Min(0.1f)] public float intervalMulRain    = 0.5f;
        [Min(0.1f)] public float intervalMulPull    = 2f;
        [Min(0.1f)] public float intervalMulCluster = 2f;

        [Header("二阶段")]
        [Tooltip("血量低于这个比例进入二阶段")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;

        [Header("三阶段")]
        [Tooltip("血量低于这个比例进入三阶段（技能暂时和二阶段一样）")]
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Tooltip("每次进入新阶段时一次性给玩家的回蓝（会再乘层数缩放）")]
        [Min(0)] public int phase2ManaGift = 80;

        [Tooltip("【已停用】原本是转阶段回复的生命上限比例；现在转阶段只回蓝 + 满护盾，不再回血")]
        [Range(0f, 1f)] public float phaseHealRatio = 1f / 3f;

        [Header("击杀奖励")]
        [Tooltip("击杀回蓝（会再乘层数缩放）")]
        [Min(0)] public int manaReward = 80;

        [Tooltip("击杀金币（总数，会再乘层数缩放）")]
        [Min(0)] public int goldReward = 60;

        [Header("技能数值")]
        [Min(1)] public int needleCount = 21;
        [Min(1)] public int needleDamage = 4;
        [Min(1f)] public float needleSpeed = 10f;
        [Tooltip("毒针的弹体半径（米）")]
        [Min(0.01f)] public float needleRadius = 0.5f;
        [Tooltip("毒针扇形总张角（度）。360 = 以玩家方向为起点绕一圈均匀撒开")]
        [Min(0f)] public float needleSpreadAngle = 360f;

        [Min(1)] public int spiralArms = 4;
        [Tooltip("陀罗轮转每一拍之间的间隔（秒）—— 每拍四臂同时打一轮；陀罗锁定按拍数节流，跟着一起变")]
        [Min(0.02f)] public float spiralStep = 0.2f;
        [Min(0.2f)] public float spiralSeconds = 6f;
        [Min(1)] public int spiralDamage = 2;
        [Min(1f)] public float spiralSpeed = 7f;

        [Tooltip("三阶段追加「陀罗锁定」：每隔几拍朝玩家当前位置补一发陀罗弹（数值同陀罗轮转）")]
        public bool enableSpiralLock = true;

        [Tooltip("陀罗锁定每几拍打一发（1 = 每拍都打；4 = 每 4 拍一发）")]
        [Min(1)] public int spiralLockEveryTicks = 4;

        [Min(1)] public int rainCount = 12;
        [Min(1)] public int rainDamage = 1;

        [Tooltip("飞花流叶那圈泡泡弹的初速（米/秒）")]
        [Min(0f)] public float rainSpeedStart = 15f;

        [Tooltip("泡泡弹渐变完成后的速度（米/秒）")]
        [Min(0f)] public float rainSpeedEnd = 1f;

        [Tooltip("从初速线性减速到末速所用的时间（秒）")]
        [Min(0.01f)] public float rainSpeedRampSeconds = 1f;

        [Tooltip("泡泡弹在场上停留多久后消失（秒）——飞花流叶和子母飞刺共用")]
        [Min(0.1f)] public float rainLifeSeconds = 3f;

        [Min(0.5f)] public float poisonRadius = 3.2f;
        [Min(0.5f)] public float poisonSeconds = 5f;
        [Min(1)] public int poisonTickDamage = 2;

        [Tooltip("二阶段后，脚下毒光环半径每秒扩大多少米（0.03 米 / 0.1 秒 = 0.3 米 / 秒）")]
        [Min(0f)] public float poisonGrowPerSecondPhase2 = 0.3f;

        [Tooltip("脚下毒光环的不透明度")]
        [Range(0f, 1f)] public float poisonAlpha = 0.2f;

        [Header("二阶段 · 怪物光带（-1 = 沿用一阶段）")]
        [Tooltip("每次爆发的射线数。空 = 沿用一阶段")]
        public int p2TrailRaysPerBurst = -1;

        [Tooltip("爆发间隔（秒）")]
        public float p2TrailEmitInterval = -1f;

        [Tooltip("光带初始不透明度")]
        public float p2TrailInitialAlpha = -1f;

        [Tooltip("光带宽度")]
        public float p2TrailWidth = -1f;

        [Tooltip("光带身体段的淡化速度")]
        public float p2TrailBodyFadeSpeed = -1f;

        [Tooltip("光带头部的淡化速度")]
        public float p2TrailHeadFadeSpeed = -1f;

        [Tooltip("光带最远能跑多长（米）")]
        public float p2TrailMaxLength = 8f;

        [Tooltip("相邻射线的间距")]
        public float p2TrailSpacing = -1f;

        [Tooltip("光带的飞行速度")]
        public float p2TrailSpeed = -1f;

        [Header("三阶段 · 游走（复用普通怪的巡逻状态机）")]
        [Tooltip("三阶段是否解除站桩、开始在地面上游走（1 = 是）")]
        public int phase3Move = 1;

        [Tooltip("游走时以自身为圆心搜索“射击位”的半径（米）")]
        [Min(0.5f)] public float phase3WanderRadius = 12f;

        [Tooltip("到达射击位后的停顿区间（秒，min~max）")]
        public Vector2 phase3SightPause = new Vector2(1f, 4f);

        [Tooltip("“到达射击位”的判定半径（米）")]
        [Min(0.05f)] public float phase3ArriveRadius = 0.35f;

        [Min(1)] public int spikeDamage = 4;
        [Min(1f)] public float spikeSpeed = 9f;

        [Tooltip("子母飞刺的锥弹能在场上活多久（秒）")]
        [Min(1f)] public float spikeLifetime = 20f;

        [Tooltip("子母飞刺分裂泡泡弹的间隔（秒）——每颗锥弹按这个节奏吐一颗")]
        [Min(0.02f)] public float spikeSplitInterval = 0.4f;

        [Tooltip("子母飞刺分裂出的泡泡弹的**初速**（米/秒）——和飞花流叶那圈泡泡分开配")]
        [Min(0f)] public float spikeBubbleSpeedStart = 5f;

        [Header("三阶段 · 弹体特性")]
        [Tooltip("锥弹 / 泡泡弹撞墙最多反弹几次（三阶段）")]
        [Min(0)] public int phase3WallBounces = 2;

        [Min(0.1f)] public float pullSeconds = 0.1f;
        [Min(0f)] public float pullStrength = 6f;

        [Tooltip("发动愤怒之音时给玩家多久的无敌帧（秒）")]
        [Min(0f)] public float pullInvincibleSeconds = 1f;

        [Header("愤怒之音 · 光环特效")]
        [Tooltip("光环内径（米）")]
        [Min(0f)] public float pullRingInner = 12f;

        [Tooltip("光环外径（米）")]
        [Min(0.01f)] public float pullRingOuter = 14f;

        [Tooltip("光环最亮时的不透明度")]
        [Range(0f, 1f)] public float pullRingAlpha = 0.3f;

        [Tooltip("内外径向圆心收缩的速度（米/秒）")]
        [Min(0f)] public float pullRingShrinkSpeed = 20f;

        public Color pullRingColor = new Color(1f, 0.1f, 0.1f, 1f);

        [Header("出弹点")]
        [Tooltip("子弹从多高生成。boss 球心在 4 米，玩家只有 1 米多高，" +
                 "必须放低到胸口附近，否则子弹全在头顶飞过去")]
        [Min(0.2f)] public float fireHeight = 1.8f;

        // ------------------------------------------------------------------ 运行时

        private sealed class SkillSlot
        {
            public BossSkill skill;
            public float     timer;

            public bool      phase2Only;
        }

        private readonly List<SkillSlot> m_Slots = new List<SkillSlot>(8);

        private PuzzleMonster  m_Monster;
        private DungeonEnemy   m_Enemy;
        private PlayerController m_Player;
        private float          m_ManaScale = 1f;

        private bool  m_Phase2;
        private bool  m_Phase3;
        private bool  m_Rewarded;
        private float m_SpiralAngle;

        /// <summary>飞花流叶当前这一圈的整体偏转角（弧度），每轮累加 (180/rainCount)°。</summary>
        private float m_RainAngle;

        /// <summary>陀罗轮转已经打了多少拍（陀罗锁定按拍数节流用）。</summary>
        private int m_SpiralTick;

        /// <summary>陀罗轮转当前是不是正在演（间歇 / 常驻都算）。</summary>
        private bool m_SpiralActive;

        /// <summary>陀罗轮转是否已经切成常驻（进二阶段时置真）。</summary>
        private bool m_SpiralPermanent;

        /// <summary>脚下那圈常驻的毒光环。</summary>
        private MonsterDamageField m_PoisonField;

        /// <summary>下一次允许释放技能的时刻（技能之间留最小间隙）。</summary>
        private float m_NextCastAllowed;

        /// <summary>是否已经进入二阶段（给外部/UI 查询）。</summary>
        public bool IsPhase2 => m_Phase2;

        /// <summary>是否已经进入三阶段。</summary>
        public bool IsPhase3 => m_Phase3;

        // ------------------------------------------------------------------ 初始化

        /// <summary>
        /// 由 <see cref="MonsterWaveManager"/> 在刷出 boss 后调用。
        /// </summary>
        public void Setup(PuzzleMonster monster, DungeonEnemy enemy)
        {
            m_Monster = monster;
            m_Enemy   = enemy;

            m_ManaScale = DungeonBuffState.ManaStageScale;

            m_Slots.Clear();
            AddSlot(BossSkill.NeedleBarrage, false, enableNeedle);
            AddSlot(BossSkill.Spiral,        false, enableSpiral);
            AddSlot(BossSkill.FlowerRain,    false, enableRain);
            AddSlot(BossSkill.Pull,          false, enablePull);
            AddSlot(BossSkill.ClusterSpike,  true,  enableCluster);

            // ★ 魔花之毒现在是被动光环：开场就挂在 boss 脚下，不占技能位、没有冷却
            SpawnPoisonAura();

            // ★ 开场：每个技能**各自**抽一次完整的冷却（含 intervalMulXxx 系数），
            //   和战斗中的节奏完全一样。
            //   以前是"把首轮时间均匀铺在 intervalMin~intervalMax 上"，只有 2~4 秒，
            //   计时器会在无敌帧（1.5 秒）刚结束时几乎同时归零，
            //   表现成"一出场就把所有技能一起放出来"。祭师已经改成这套，这里同步。
            for (int i = 0; i < m_Slots.Count; i++)
                m_Slots[i].timer = NextInterval(m_Slots[i].skill);

            m_Player = FindObjectOfType<PlayerController>();

            // ★ 奖励 / 二阶段都挂在"血量变化"事件上，而不是每帧轮询。
            //   原因：PuzzleMonster.DungeonDie() 可能把物体 SetActive(false)，
            //   那样 Update 就不再执行，轮询会漏掉击杀奖励。
            m_Monster.DungeonHealthChanged += OnHealthChanged;
        }

        private void OnDestroy()
        {
            if (m_Monster != null)
                m_Monster.DungeonHealthChanged -= OnHealthChanged;
        }

        /// <summary>血量变化：判定二阶段与死亡奖励（事件在 DungeonDie 之前触发）。</summary>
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

        private void AddSlot(BossSkill skill, bool phase2Only, bool enabled)
        {
            if (!enabled) return;

            m_Slots.Add(new SkillSlot { skill = skill, phase2Only = phase2Only });
        }

        /// <summary>按技能找它在轮换表里的那一格（技能被关掉时返回 null）。</summary>
        private SkillSlot SlotOf(BossSkill skill)
        {
            for (int i = 0; i < m_Slots.Count; i++)
            {
                if (m_Slots[i].skill == skill) return m_Slots[i];
            }

            return null;
        }

        /// <summary>
        /// 越过抽签和冷却，立刻放一次某个技能，然后把它的冷却按正常规则重新起算。
        ///
        /// ★ 给阶段切换用：进二阶段马上来一发子母飞刺 / 进三阶段马上来一发愤怒之音。
        /// ★ 陀罗轮转单独处理：正在演就直接改成常驻，没在演就起一段常驻的。
        /// ★ 技能被开关关掉时什么都不做。
        /// </summary>
        private void ForceCast(BossSkill skill)
        {
            if (skill == BossSkill.Spiral)
            {
                if (!enableSpiral) return;

                if (m_SpiralActive)
                {
                    // 正在转：让这一段一直持续下去，不重启（否则两套叠在一起转速翻倍）
                    m_SpiralPermanent = true;
                    return;
                }

                StartCoroutine(SpiralRoutine(true));
                return;
            }

            SkillSlot slot = SlotOf(skill);
            if (slot == null) return;

            // 这一次算作正常释放：冷却从此重新掷一个间隔
            slot.timer = NextInterval(skill);

            m_NextCastAllowed = Time.time + Mathf.Max(0f, minGapBetweenCasts);

            Cast(skill);
        }

        // ------------------------------------------------------------------ 主循环

        private void Update()
        {
            if (m_Monster == null || m_Monster.DungeonIsDead)
            {
                if (!m_Rewarded && m_Monster != null && m_Monster.DungeonIsDead)
                {
                    m_Rewarded = true;
                    GrantKillRewards();
                }

                // 死了就把脚下的毒光环一起收掉（万一 boss 只是被隐藏而不是销毁）
                if (m_PoisonField != null)
                {
                    Destroy(m_PoisonField.gameObject);
                    m_PoisonField = null;
                }

                return;
            }

            // ★ 开局 1.5 秒无敌帧期间**不倒数**：所有技能的首轮冷却
            //   从无敌帧结束那一刻才开始算，而不是从刷出那一刻算。
            if (m_Enemy != null && m_Enemy.IsSpawnInvulnerable) return;

            CheckPhase2();

            float dt = Time.deltaTime;

            // ★★ 先各自倒数，再挑**最该放的那个** ★★
            //
            //   原来是"从前往后扫，第一个到点的就放" —— 结果排在后面的技能
            //   （愤怒之音 / 子母飞刺）几乎永远轮不到：
            //   每次忙完，前面那些技能总是先到期，后面的被饿死。
            //
            //   现在改成：所有到点的技能里挑 timer 最小的（也就是过期最久的）。
            SkillSlot best = null;

            for (int i = 0; i < m_Slots.Count; i++)
            {
                SkillSlot slot = m_Slots[i];

                if (slot.phase2Only && !m_Phase2) continue;

                // ★ 愤怒之音只属于三阶段：一、二阶段完全不进抽签池
                if (slot.skill == BossSkill.Pull && !m_Phase3) continue;

                // 三阶段陀罗轮转已经变成常驻特效，不再参与技能轮换
                if (slot.skill == BossSkill.Spiral && m_Phase2) continue;

                slot.timer -= dt;
                if (slot.timer > 0f) continue;

                if (best == null || slot.timer < best.timer) best = slot;
            }

            if (best == null) return;

            // 刚放过任何一招 —— 统一留一个最小间隙，避免同一帧糊两层
            if (Time.time < m_NextCastAllowed) return;

            // ★ 陀罗轮转这种有"持续时间"的技能：冷却从**演完**才开始算。
            //   计时器在演出期间照常倒数，所以把整段持续时间加进去就行。
            float cooldown = NextInterval(best.skill);

            if (best.skill == BossSkill.Spiral)
                cooldown += Mathf.Max(0f, spiralSeconds);

            best.timer = cooldown;

            m_NextCastAllowed = Time.time + Mathf.Max(0f, minGapBetweenCasts);

            Cast(best.skill);
        }

        /// <summary>
        /// 这个技能下一次释放的间隔：基础 2~4 秒 × 它自己的倍率，二阶段再整体加速。
        /// </summary>
        private float NextInterval(BossSkill skill)
        {
            float gap = Random.Range(intervalMin, Mathf.Max(intervalMin, intervalMax));

            gap *= IntervalMulOf(skill);

            if (m_Phase2) gap *= Mathf.Clamp(phase2IntervalScale, 0.3f, 1f);

            return Mathf.Max(0.2f, gap);
        }

        /// <summary>各技能的冷却倍率（越大越少放）。</summary>
        private float IntervalMulOf(BossSkill skill)
        {
            switch (skill)
            {
                case BossSkill.PoisonRing:    return Mathf.Max(0.1f, intervalMulPoison);
                case BossSkill.NeedleBarrage: return Mathf.Max(0.1f, intervalMulNeedle);
                case BossSkill.Spiral:        return Mathf.Max(0.1f, intervalMulSpiral);
                case BossSkill.FlowerRain:    return Mathf.Max(0.1f, intervalMulRain);
                case BossSkill.Pull:          return Mathf.Max(0.1f, intervalMulPull);
                case BossSkill.ClusterSpike:  return Mathf.Max(0.1f, intervalMulCluster);
                default:                      return 1f;
            }
        }

        private void CheckPhase2()
        {
            if (m_Monster == null) return;

            float r = m_Monster.DungeonHealth01;

            if (r <= 0.0001f) return;

            if (!m_Phase2 && r <= phase2Threshold) EnterPhase2();
            if (!m_Phase3 && r <= phase3Threshold) EnterPhase3();
        }

        private void EnterPhase2()
        {
            if (m_Phase2) return;

            m_Phase2 = true;

            // ★ 进入新阶段：回蓝 + 回满护盾 + 回 1/4 生命上限
            GrantPhaseReward("二阶段");

            // ★ 二阶段换一套怪物光带数值（没填的沿用一阶段）
            ApplyPhase2Trail();

            // ★ 二阶段的毒光环开始随时间变大
            if (m_PoisonField != null)
                m_PoisonField.growPerSecond = Mathf.Max(0f, poisonGrowPerSecondPhase2);

            // ★ 进二阶段立刻放一次子母飞刺，之后按正常冷却走
            ForceCast(BossSkill.ClusterSpike);

            // ★ 陀罗轮转从这一刻起常驻：
            //   正在演 -> 让这一段一直转下去；没在演 -> 立刻起一段。
            ForceCast(BossSkill.Spiral);
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            // 万一一下子打穿两个血线，先把二阶段那套补上
            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;

            // ★ 三阶段技能暂时和二阶段一样，只额外发一次阶段奖励
            GrantPhaseReward("三阶段");

            // ★ 陀罗轮转在二阶段就已经常驻了，这里不再重复启动

            // ★ 进三阶段立刻放一次愤怒之音，之后按正常冷却走
            ForceCast(BossSkill.Pull);

            // ★ 三阶段解除站桩：接上普通怪那套巡逻状态机（只走 A 分支）
            if (phase3Move != 0) EnablePhase3Roam();
        }

        /// <summary>
        /// 三阶段解除站桩，改成"绕着玩家换射击位"的游走。
        ///
        /// ★ 三件事必须同时做，少一件就出问题：
        ///   ① enemy.holdPosition = false —— 否则 PatrolTick 的站桩分支直接把
        ///      移动目标清掉，状态机根本不跑；
        ///   ② monster.dungeonHoldPosition = false —— 否则 UpdateDungeonMode
        ///      不调 MoveTowardTarget，坐标一动不动；
        ///   ③ monster.dungeonPinHeight = true —— 让竖直锁死，y 继续停在出场高度，
        ///      不然 MoveTowardTarget 里的重力 / 悬浮会把 boss 拉下去。
        ///
        /// ★ forceLineOfSight = true：视线恒通畅，只会走 A（挑射击位），不会贴脸。
        /// </summary>
        private void EnablePhase3Roam()
        {
            if (m_Enemy != null)
            {
                m_Enemy.holdPosition     = false;
                m_Enemy.forceLineOfSight = true;

                m_Enemy.wanderRadius = Mathf.Max(0.5f, phase3WanderRadius);
                m_Enemy.arriveRadius = Mathf.Max(0.05f, phase3ArriveRadius);

                float lo = Mathf.Max(0f, Mathf.Min(phase3SightPause.x, phase3SightPause.y));
                float hi = Mathf.Max(0f, Mathf.Max(phase3SightPause.x, phase3SightPause.y));
                m_Enemy.sightPause = new Vector2(lo, hi);

                m_Enemy.RefreshSnapshotNow();
            }

            if (m_Monster != null)
            {
                m_Monster.dungeonHoldPosition = false;
                m_Monster.dungeonPinHeight    = true;
            }

        }

        /// <summary>
        /// 进入新阶段时给玩家的一次性补给：
        ///   回蓝（基础值 × 层缩放）+ 护盾回满。
        /// ★ 第十三周改动：转阶段不再回血（<see cref="phaseHealRatio"/> 已停用）。
        /// </summary>
        private void GrantPhaseReward(string tag)
        {
            float scale = Mathf.Max(1f, m_ManaScale);

            int manaGain = Mathf.Max(0, Mathf.RoundToInt(phase2ManaGift * scale));

            DungeonMana mana = DungeonMana.Instance;
            if (mana != null) mana.Restore(manaGain);

            PlayerHealth health = FindObjectOfType<PlayerHealth>();
            if (health != null) health.SetShield(health.MaxShield);

        }

        private void GrantKillRewards()
        {
            float manaScale = Mathf.Max(1f, m_ManaScale);

            // ★ 回蓝：boss 的**总**回蓝 = manaReward × 层缩放。
            //   PuzzleMonster.DungeonDie() 之后会按普通怪给一份 EffectiveKillMana，
            //   这里只补差价（和下面金币同一个做法），避免两笔叠在一起变成
            //   "80 + 8" 这种莫名其妙的数。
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
                // PuzzleMonster.DungeonDie() 已经按普通怪给了一份（goldPerKill），
                // 这里补差价，保证 boss 的**总**收入就是 goldReward。
                // ★ 金币跟**血量那条 1.3** 的层缩放走，不跟回蓝的 1.2。
                float goldScale = Mathf.Max(1f, DungeonBuffState.StageScale);

                int already = Mathf.Max(0, gold.goldPerKill);
                gold.Add(Mathf.Max(0, Mathf.RoundToInt(goldReward * goldScale) - already));
            }

        }

        // ------------------------------------------------------------------ 被动毒圈 / 阶段切换

        /// <summary>魔花之毒改成常驻：在 boss 脚下铺一圈永久跟随的毒光环。</summary>
        private void SpawnPoisonAura()
        {
            if (!enablePoison || m_PoisonField != null) return;

            Vector3 ground = new Vector3(transform.position.x, 0.05f, transform.position.z);

            m_PoisonField = MonsterDamageField.Spawn(ground, transform, true);
            if (m_PoisonField == null) return;

            m_PoisonField.SetRadius(poisonRadius);
            m_PoisonField.tickInterval  = 1f;
            m_PoisonField.tickDamage    = poisonTickDamage;
            m_PoisonField.fieldColor    = new Color(0.45f, 0.9f, 0.35f, 1f);
            m_PoisonField.baseAlpha     = poisonAlpha;
            m_PoisonField.growPerSecond = 0f;

            // 挂在 boss 下面：boss 被清掉 / 被隐藏时，光环跟着一起走
            m_PoisonField.transform.SetParent(transform, true);
        }

        /// <summary>
        /// 二阶段的光带数值：每项 &gt;= 0 才覆盖，-1 表示沿用一阶段。
        /// </summary>
        private void ApplyPhase2Trail()
        {
            if (m_Monster == null) return;

            if (p2TrailRaysPerBurst   >= 0) m_Monster.dungeonRaysPerBurst      = Mathf.Max(1, p2TrailRaysPerBurst);
            if (p2TrailEmitInterval   >= 0f) m_Monster.dungeonEmitInterval     = Mathf.Max(0f, p2TrailEmitInterval);
            if (p2TrailInitialAlpha   >= 0f) m_Monster.dungeonTrailInitialAlpha = Mathf.Clamp01(p2TrailInitialAlpha);
            if (p2TrailWidth          >= 0f) m_Monster.dungeonTrailWidth        = Mathf.Max(0.001f, p2TrailWidth);
            if (p2TrailBodyFadeSpeed  >= 0f) m_Monster.dungeonTrailBodyFadeSpeed = p2TrailBodyFadeSpeed;
            if (p2TrailHeadFadeSpeed  >= 0f) m_Monster.dungeonTrailHeadFadeSpeed = p2TrailHeadFadeSpeed;
            if (p2TrailMaxLength      >= 0f) m_Monster.dungeonTrailMaxLength    = Mathf.Max(0.1f, p2TrailMaxLength);
            if (p2TrailSpacing        >= 0f) m_Monster.dungeonTrailSpacing      = Mathf.Max(0.05f, p2TrailSpacing);
            if (p2TrailSpeed          >= 0f) m_Monster.dungeonTrailSpeed        = Mathf.Max(0.1f, p2TrailSpeed);
        }

        // ------------------------------------------------------------------ 技能分发

        private void Cast(BossSkill skill)
        {

            switch (skill)
            {
                case BossSkill.PoisonRing:    CastPoisonRing();    break;
                case BossSkill.NeedleBarrage: CastNeedleBarrage(); break;
                case BossSkill.Spiral:        StartCoroutine(SpiralRoutine(false)); break;
                case BossSkill.FlowerRain:    CastFlowerRain();    break;
                case BossSkill.Pull:          StartCoroutine(PullRoutine());   break;
                case BossSkill.ClusterSpike:  StartCoroutine(ClusterRoutine()); break;
            }
        }

        // ------------------------------------------------------------------ 各技能

        /// <summary>魔花之毒：脚下一个毒圈，站里面每秒掉 1 血。</summary>
        private void CastPoisonRing()
        {
            // 毒圈是**地面**效果，必须放在 y≈0，不能放在 boss 球心（4 米）
            Vector3 ground = new Vector3(transform.position.x, 0.05f, transform.position.z);

            MonsterDamageField field = MonsterDamageField.Spawn(ground);
            if (field == null) return;

            field.radius       = poisonRadius;
            field.duration     = poisonSeconds;
            field.tickInterval = 1f;              // 每秒 1 次
            field.tickDamage   = poisonTickDamage;
            field.fieldColor   = new Color(0.45f, 0.9f, 0.35f, 1f);
        }

        /// <summary>毒液飞针：朝玩家方向打一排细长的针。</summary>
        private void CastNeedleBarrage()
        {
            Vector3 dir = AimDir();
            if (dir.sqrMagnitude < 1e-6f) return;

            int count = Mathf.Max(1, needleCount);

            for (int i = 0; i < count; i++)
            {
                // ★ 总张角 360° 时不能按「-0.5~0.5 等分」算：
                //   那样首尾两根会重叠成同一根。改成整圈等分，起点仍是玩家方向。
                float angle;

                if (needleSpreadAngle >= 359.9f)
                    angle = i * 360f / count;
                else
                    angle = (count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f)) * needleSpreadAngle;

                Vector3 d = Quaternion.Euler(0f, angle, 0f) * dir;

                FireBullet(d, needleSpeed, needleDamage, needleRadius,
                           new Color(0.7f, 0.95f, 0.4f, 1f));
            }
        }

        /// <summary>
        /// 陀罗轮转：四臂螺旋，边转边打。
        ///
        /// ★ permanent = false：限定 spiralSeconds 秒（一阶段那套间歇释放）。
        /// ★ permanent = true ：一直转下去（二阶段起常驻）。
        ///
        /// ★ 关键点：正在演的那一段可以被**中途改成常驻** ——
        ///   进二阶段时如果恰好有一段间歇陀罗还在转，把 m_SpiralPermanent 置真，
        ///   这层循环条件就会让它一直转下去，而不是等它演完再重新起一段。
        /// </summary>
        private IEnumerator SpiralRoutine(bool permanent)
        {
            m_SpiralActive = true;

            // 新的一段从第 0 拍开始数，锁定弹的节流跟着这一段走
            m_SpiralTick = 0;

            if (permanent) m_SpiralPermanent = true;

            float end = Time.time + Mathf.Max(0.2f, spiralSeconds);
            int arms = Mathf.Max(1, spiralArms);

            while ((m_SpiralPermanent || Time.time < end) &&
                   m_Monster != null && !m_Monster.DungeonIsDead)
            {
                m_SpiralAngle += 14f;
                if (m_SpiralAngle >= 360f) m_SpiralAngle -= 360f;

                for (int i = 0; i < arms; i++)
                {
                    float a = (m_SpiralAngle + i * (360f / arms)) * Mathf.Deg2Rad;
                    Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                    FireBullet(d, spiralSpeed, spiralDamage, 0.22f,
                               new Color(0.6f, 0.4f, 1f, 1f));
                }

                // ★ 三阶段「陀罗锁定」：四臂照旧每拍一轮，
                //   锁定弹每 spiralLockEveryTicks 拍补一发（默认 4 拍 × 0.2 秒 = 0.8 秒一发）。
                //   计数跟着四臂同一层循环走，所以开火时间点必然对齐，不会错拍。
                if (m_Phase3 && enableSpiralLock &&
                    m_SpiralTick % Mathf.Max(1, spiralLockEveryTicks) == 0)
                {
                    FireSpiralLockShot();
                }

                m_SpiralTick++;

                yield return new WaitForSeconds(Mathf.Max(0.02f, spiralStep));
            }

            m_SpiralActive = false;
        }

        /// <summary>
        /// 陀罗锁定：从 boss 球心朝玩家**此刻的位置**打一发陀罗弹。
        ///
        /// ★ 伤害 / 移速 / 弹径 / 节奏全部复用陀罗轮转那套字段，只有方向不同。
        /// ★ 由 SpiralRoutine 每个 tick 调用 —— 天生和四臂同拍，不会有相位漂移。
        /// ★ 瞄的是"开火这一瞬间玩家在哪"，打出来之后不再追踪，走位可以甩掉。
        /// </summary>
        private void FireSpiralLockShot()
        {
            Vector3 origin = transform.position;

            PlayerController player = PlayerAt();

            Vector3 target = player != null
                           ? player.transform.position + Vector3.up * 1f
                           : origin + transform.forward * 5f;

            Vector3 d = target - origin;
            if (d.sqrMagnitude < 1e-6f) d = Vector3.forward;

            FireBulletFrom(origin, d.normalized, spiralSpeed, spiralDamage,
                           0.22f, new Color(0.6f, 0.4f, 1f, 1f));
        }

        /// <summary>
        /// 飞花流叶：向四周撒一圈慢速泡泡弹。
        ///
        /// ★ 每一轮整体比上一轮偏转 (180 / rainCount) 度 —— 12 颗时就是 15°。
        ///   这样连续几轮下来，泡泡会绕着 12 个固定缝隙“错位”补进去，
        ///   而不是每轮都从同样的角度打出去。
        /// </summary>
        private void CastFlowerRain()
        {
            int count = Mathf.Max(1, rainCount);

            for (int i = 0; i < count; i++)
            {
                float a = m_RainAngle + i * Mathf.PI * 2f / count;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                FireBubble(FireOrigin, d, rainSpeedStart);
            }

            // 记下这一轮的偏转量，下一轮从这里接着转：(180 / count)° = π / count 弧度
            m_RainAngle += Mathf.PI / count;

            if (m_RainAngle >= Mathf.PI * 2f) m_RainAngle -= Mathf.PI * 2f;
        }

        /// <summary>愤怒之音：把玩家往 boss 身上拽。</summary>
        private IEnumerator PullRoutine()
        {
            // ★ 光环：内径 pullRingInner / 外径 pullRingOuter（默认 12 / 14）的红色环带，0.1 秒淡入、保持 0.1 秒、0.1 秒淡出，
            //   同时内外径一起往圆心收缩（默认 20 米/秒 = 每 0.1 秒 2 米）。
            MonsterRingAnnulusFx.Spawn(transform.position, pullRingColor,
                                       pullRingInner, pullRingOuter, pullRingAlpha, pullRingShrinkSpeed,
                                       0.1f, 0.1f, 0.1f);

            float end = Time.time + Mathf.Max(0.1f, pullSeconds);

            // ★ 发动瞬间给玩家一段无敌帧（和闪避那套同一个入口），
            //   拉扯期间不会被别的弹幕顺手带走。
            if (pullInvincibleSeconds > 0f)
            {
                PlayerHealth health = FindObjectOfType<PlayerHealth>();
                if (health != null) health.GrantInvincibility(pullInvincibleSeconds);
            }

            while (Time.time < end)
            {
                PlayerController player = PlayerAt();

                if (player != null)
                {
                    Vector3 toBoss = transform.position - player.transform.position;
                    toBoss.y = 0f;

                    float dist = toBoss.magnitude;

                    // ★ 站远也要有感觉：拉扯力度随距离上升（越远拽得越狠），
                    //   否则玩家在房间另一头几乎察觉不到。
                    if (dist > 0.6f)
                    {
                        float k = 1f + dist * 0.25f;
                        Vector3 step = toBoss.normalized * (pullStrength * k * Time.deltaTime);

                        CharacterController cc = player.GetComponent<CharacterController>();
                        if (cc != null) cc.Move(step);
                        else player.transform.position += step;
                    }
                }

                yield return null;
            }
        }

        /// <summary>子母飞刺：四个斜向锥弹，飞行途中按间隔依次吐出泡泡弹。</summary>
        private IEnumerator ClusterRoutine()
        {
            Vector3[] dirs =
            {
                new Vector3( 1f, 0f,  1f).normalized,
                new Vector3(-1f, 0f,  1f).normalized,
                new Vector3( 1f, 0f, -1f).normalized,
                new Vector3(-1f, 0f, -1f).normalized,
            };

            // 留一份锥弹引用，分裂时直接读它们的实时位置
            MonsterBulletRenderer.Body[] spikes = new MonsterBulletRenderer.Body[dirs.Length];

            for (int i = 0; i < dirs.Length; i++)
            {
                spikes[i] = FireBullet(dirs[i], spikeSpeed, spikeDamage, 0.28f,
                                       new Color(0.95f, 0.35f, 0.35f, 1f), true);

                // ★ 锥弹存活时间（各阶段统一）：spikeLifetime
                if (spikes[i] != null)
                {
                    spikes[i].maxLifetime = Mathf.Max(1f, spikeLifetime);

                    // ★ 三阶段：锥弹撞墙反弹
                    if (m_Phase3)
                        spikes[i].bouncesLeft = Mathf.Max(0, phase3WallBounces);
                }
            }

            // ★ 分裂节奏：从发射后开始，每 spikeSplitInterval 吐一颗泡泡弹；
            //   只要还有锥弹活着就一直吐，**没有总数上限**。
            //   每颗泡泡从「当前那颗锥弹的真实位置」往侧面飞出，左右交替。
            float interval = Mathf.Max(0.02f, spikeSplitInterval);
            while (true)
            {
                yield return new WaitForSeconds(interval);

                bool anyAlive = false;

                // ★ 每颗还活着的锥弹，这一刻同时朝左右两侧各吐一颗泡泡
                for (int i = 0; i < spikes.Length; i++)
                {
                    MonsterBulletRenderer.Body spike = spikes[i];
                    if (spike == null || spike.dead || spike.exploding) continue;

                    anyAlive = true;

                    // ★ 横向 = 相对「锥弹此刻的飞行方向」，不是相对发射时的初始方向。
                    //   三阶段锥弹会撞墙反弹，dir 会变；用实时 dir 才能保证泡泡始终
                    //   从它当前航向的左右两侧分离出去。
                    Vector3 fwd = spike.dir;

                    if (fwd.sqrMagnitude < 1e-6f) fwd = dirs[i];   // 兜底：理论不会发生
                    fwd = fwd.normalized;

                    Vector3 side = Vector3.Cross(Vector3.up, fwd);

                    // 近乎垂直飞（fwd 与 up 平行）时 cross 会退化成零向量，随便挑一个水平向
                    if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
                    side = side.normalized;

                    FireBubble(spike.pos, side, spikeBubbleSpeedStart);
                    FireBubble(spike.pos, -side, spikeBubbleSpeedStart);
                }

                if (!anyAlive) yield break;      // 四根锥弹全没了，收工
            }
        }

        // ------------------------------------------------------------------ 工具

        /// <summary>
        /// 子弹的生成点：boss 正上方那个球心太高（4 米），
        /// 从这里水平打出去的子弹会从玩家头顶飞过 —— 所以统一压到胸口高度。
        /// </summary>
        private Vector3 FireOrigin
            => new Vector3(transform.position.x, Mathf.Max(0.3f, fireHeight), transform.position.z);

        private PlayerController PlayerAt()
        {
            if (m_Player == null) m_Player = FindObjectOfType<PlayerController>();
            return m_Player;
        }

        /// <summary>
        /// 朝玩家的方向（带一点俯角，保证能打到 1 米多高的角色）。
        /// </summary>
        private Vector3 AimDir()
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;

            Vector3 d = target - FireOrigin;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        private MonsterBulletRenderer.Body FireBullet(Vector3 dir, float speed, int damage,
                                                      float radius, Color color,
                                                      bool alwaysVisible = false)
        {
            return FireBulletFrom(FireOrigin, dir, speed, damage, radius, color, alwaysVisible);
        }
        /// <summary>
        /// 泡泡弹：初速 <paramref name="speedStart"/>，rainSpeedRampSeconds 内线性减到 rainSpeedEnd，
        /// 在场上待 rainLifeSeconds 后消失（渐隐，不炸开）。
        ///
        /// ★ 初速按来源分开：飞花流叶用 rainSpeedStart，子母飞刺用 spikeBubbleSpeedStart，
        ///   减速曲线与存活时间则共用。
        /// </summary>
        private void FireBubble(Vector3 origin, Vector3 dir, float speedStart)
        {
            MonsterBulletRenderer.Body b = FireBulletFrom(origin, dir, speedStart, rainDamage,
                                                          0.34f, new Color(1f, 0.55f, 0.85f, 1f),
                                                          true);
            if (b == null) return;

            b.speedStart            = Mathf.Max(0f, speedStart);
            b.speedEnd              = Mathf.Max(0f, rainSpeedEnd);
            b.speedRampSeconds      = Mathf.Max(0.01f, rainSpeedRampSeconds);
            b.maxLifetime           = Mathf.Max(0.1f, rainLifeSeconds);

            // 到点消失时只原地渐隐，不要按爆炸那样放大
            b.explodeSeconds        = 0.2f;
            b.explodeScaleMultiplier = 1f;

            // ★ 三阶段：泡泡弹撞墙最多反弹 N 次
            if (m_Phase3)
                b.bouncesLeft = Mathf.Max(0, phase3WallBounces);
        }

        private MonsterBulletRenderer.Body FireBulletFrom(Vector3 origin, Vector3 dir, float speed,
                                                          int damage, float radius, Color color,
                                                          bool alwaysVisible = false)
        {
            MonsterBulletRenderer r = MonsterBulletRenderer.Instance;

            if (r == null)
            {
                var go = new GameObject("MonsterBulletRenderer");
                r = go.AddComponent<MonsterBulletRenderer>();
            }

            MonsterBulletRenderer.Body b = r.Fire(origin, dir, m_Enemy);
            if (b == null) return null;

            b.speed  = Mathf.Max(0.5f, speed);
            b.damage = Mathf.Max(1, damage);
            b.selfRadius = Mathf.Max(0.05f, radius);
            b.color  = color;

            // ★ 常亮弹体（锥弹 / 泡泡弹）：出场就全亮，不等声波扫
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
