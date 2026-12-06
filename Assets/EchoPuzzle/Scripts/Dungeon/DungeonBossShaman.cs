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
    ///     · 技能池换成祭师的四个技能（岩浆飞弹 / 子母光球 / 护体光球 / 星陨）
    ///     · **全程随机游走**（曼陀罗是一二阶段站桩、三阶段才走）
    ///
    /// ── 原版技能（元气骑士）────────────────────────────────
    ///   · 岩浆飞弹：法杖敲地，四周放 6 发漩涡弹，随后各自分裂成 3 发
    ///   · 子母光球：一发穿透弹，飞行途中不断留下"分身"，分身向两侧射条弹
    ///   · 护体光球：召唤光球绕身，碰到掉血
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
            GuardOrbs,     // 护体光球
            Meteor,        // 星陨
        }

        /// <summary>星陨落点的三种摆法（见 <see cref="meteorLayout"/>）。</summary>
        public enum MeteorLayout
        {
            AimPlusRing = 0,   // 一颗砸玩家，其余散开
            Ring        = 1,   // 全部等角散开
            Random      = 2,   // 玩家附近随机撒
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
        public bool enableGuardOrbs   = true;
        public bool enableMeteor      = true;

        [Header("各技能冷却倍率（1 = 用上面的 2~4 秒；2 = 间隔翻倍）")]
        [Min(0.1f)] public float intervalMulLavaMissile = 1f;
        [Min(0.1f)] public float intervalMulSplitOrb    = 1f;
        [Min(0.1f)] public float intervalMulGuardOrbs   = 1f;
        [Min(0.1f)] public float intervalMulMeteor      = 1f;

        [Header("各技能占用窗口（秒）——这一招演完之前不放别的")]
        [Min(0f)] public float windowLavaMissile = 1.2f;
        [Min(0f)] public float windowSplitOrb    = 2.2f;
        [Min(0f)] public float windowGuardOrbs   = 5f;
        [Min(0f)] public float windowMeteor      = 1.4f;

        [Tooltip("所有窗口的统一缩放：<1 更紧凑，>1 更宽松")]
        [Min(0.1f)] public float busyWindowScale = 1f;

        // ------------------------------------------------------------------ 阶段

        [Header("阶段")]
        [Tooltip("血量低于这个比例进入二阶段")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;

        [Tooltip("血量低于这个比例进入三阶段（技能暂时和二阶段一样）")]
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Tooltip("每次进入新阶段时一次性给玩家的回蓝（会乘层缩放）")]
        [Min(0)] public int phaseManaGift = 80;

        [Tooltip("每次进入新阶段时回复的生命上限比例（1/3，向上取整）")]
        [Range(0f, 1f)] public float phaseHealRatio = 1f / 3f;

        // ------------------------------------------------------------------ 奖励

        [Header("击杀奖励")]
        [Min(0)] public int manaReward = 80;
        [Min(0)] public int goldReward = 60;

        // ------------------------------------------------------------------ 游走（全程）

        [Header("游走（祭师全程移动）")]
        [Min(0.5f)] public float wanderRadius = 9f;
        [Min(0.05f)] public float arriveRadius = 0.35f;

        [Tooltip("两次换射击位之间的停顿区间（秒）")]
        public Vector2 sightPause = new Vector2(0.4f, 1.0f);

        // ------------------------------------------------------------------ 技能数值

        [Header("岩浆飞弹")]
        [Min(1)] public int lavaCount = 6;
        [Min(1)] public int lavaDamage = 3;
        [Min(1f)] public float lavaSpeed = 6.5f;
        [Tooltip("放出后多久分裂成三发")]
        [Min(0.1f)] public float lavaSplitDelay = 0.6f;
        [Min(1)] public int lavaSplitCount = 3;
        [Min(1)] public int lavaSplitDamage = 2;
        [Min(1f)] public float lavaSplitSpeed = 5f;
        [Tooltip("分裂时两侧的偏角（度）")]
        [Min(1f)] public float lavaSplitAngle = 22f;

        [Header("子母光球")]
        [Min(1)] public int orbDamage = 3;
        [Min(1f)] public float orbSpeed = 7f;
        [Tooltip("沿路径留下几次分身")]
        [Min(1)] public int orbCloneCount = 3;
        [Tooltip("每隔多久留一次分身（秒）")]
        [Min(0.1f)] public float orbCloneInterval = 0.7f;
        [Tooltip("分身向两侧打出的条弹")]
        [Min(1)] public int orbBarDamage = 2;
        [Min(1f)] public float orbBarSpeed = 6f;
        [Tooltip("每个分身打几轮条弹")]
        [Min(1)] public int orbBarBursts = 3;
        [Min(0.1f)] public float orbBarInterval = 0.45f;

        [Header("护体光球")]
        [Min(1)] public int guardOrbCount = 2;
        [Min(1)] public int guardOrbDamage = 4;
        [Min(0.2f)] public float guardOrbSeconds = 5f;
        [Min(0.3f)] public float guardOrbRadius = 1.8f;
        [Tooltip("光球绕身转一圈要几秒")]
        [Min(0.1f)] public float guardOrbTurnSeconds = 3f;

        [Header("星陨")]
        [Tooltip("落点摆法：\n" +
                 "  AimPlusRing = 第 1 颗砸玩家脚下，其余等角散开（最接近原版手感）\n" +
                 "  Ring        = 全部等角散在圆周上，中间留空（好躲，但站着不动能全躲）\n" +
                 "  Random      = 玩家周围随机撒点（圈容易重叠）")]
        public MeteorLayout meteorLayout = MeteorLayout.AimPlusRing;

        [Min(1)] public int meteorCount = 3;
        [Tooltip("二阶段之后用的陨石数量")]
        [Min(1)] public int meteorCountPhase2 = 5;
        [Min(1)] public int meteorDamage = 5;
        [Tooltip("散开那几颗离玩家多远（米）。N 个落点等角铺在这个半径上，\n" +
                 "相邻间距 = 2 × 这个值 × sin(180°/N)，建议 ≥ 爆炸半径 × 2 才不重叠")]
        [Min(0f)] public float meteorSpread = 3.5f;

        [Tooltip("落点半径的随机抖动（米），避免每轮都像钟表一样整齐")]
        [Min(0f)] public float meteorRingJitter = 0.35f;
        [Min(0.2f)] public float meteorBlastRadius = 1.8f;

        [Tooltip("预警圈收缩多久之后爆炸（秒）——玩家靠这个时间躲")]
        [Min(0.1f)] public float meteorWarnSeconds = 0.9f;

        [Tooltip("三颗**同时**砸下来（原版手感）。\n" +
                 "★ 同时落地时伤害由代码统计命中颗数、一次性结算，不会被受击无敌吞掉。\n" +
                 "关掉 = 按 meteorStaggerSeconds 一颗一颗落（各自结算，视觉上更散）")]
        public bool meteorSimultaneous = true;

        [Tooltip("命中几颗就算几颗的伤害（3 颗全中 = 15）。\n" +
                 "关掉 = 不管砸中几颗都只算 1 颗的伤害")]
        public bool meteorStackDamage = true;

        [Tooltip("仅当 meteorSimultaneous = false 时生效：相邻两颗的落地间隔（秒）。\n" +
                 "★ 必须 ≥ 玩家的受击无敌（PlayerHealth.invincibleDuration，默认 0.5）")]
        [Min(0f)] public float meteorStaggerSeconds = 0.6f;

        [Tooltip("勾上则额外从高空丢一颗下坠弹做视觉（默认关：房间只有 6 米高，\n" +
                 "从 6 米外生成的子弹可能卡在天花板里 / 穿地板，导致落点伤害失效）")]
        public bool meteorUseFallingRock = false;

        [Min(0.5f)] public float meteorSpeed = 22f;

        [Header("出弹点")]
        [Tooltip("子弹从多高生成（boss 球心 4 米太高，会从玩家头顶飞过）")]
        [Min(0.2f)] public float fireHeight = 1.8f;

        [Header("调试")]
        public bool debugLog = true;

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

        private float m_NextCastAllowed;
        private float m_BusyUntil;

        /// <summary>最近一次星陨命中了玩家几颗（只用于日志）。</summary>
        private int m_LastMeteorHits;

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
            AddSlot(BossSkill.GuardOrbs,   enableGuardOrbs);
            AddSlot(BossSkill.Meteor,      enableMeteor);

            // ★ 开场把首轮时间均匀铺开，避免几招同时砸下来
            int n = m_Slots.Count;

            for (int i = 0; i < n; i++)
            {
                float t = (i + Random.value) / Mathf.Max(1, n);

                m_Slots[i].timer = Mathf.Lerp(intervalMin,
                                              Mathf.Max(intervalMin, intervalMax),
                                              t);
            }

            m_Player = FindObjectOfType<PlayerController>();

            // ★ 祭师**全程**游走：一开场就解除站桩
            EnableRoam();

            m_Monster.DungeonHealthChanged += OnHealthChanged;
        }

        private void OnDestroy()
        {
            if (m_Monster != null)
                m_Monster.DungeonHealthChanged -= OnHealthChanged;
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

            // 任务书：三阶段技能暂时与二阶段相同，所以这里只是加速 + 发奖励
            Debug.Log("[Boss] 哥布林祭师进入二阶段");
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;
            GrantPhaseReward("三阶段");

            Debug.Log("[Boss] 哥布林祭师进入三阶段（技能沿用二阶段）");
        }

        /// <summary>进入新阶段：回蓝 + 护盾回满 + 回 1/3 生命上限。</summary>
        private void GrantPhaseReward(string tag)
        {
            float scale = Mathf.Max(1f, m_ManaScale);
            int manaGain = Mathf.Max(0, Mathf.RoundToInt(phaseManaGift * scale));

            DungeonMana mana = DungeonMana.Instance;
            if (mana != null) mana.Restore(manaGain);

            int healed = 0;

            PlayerHealth health = FindObjectOfType<PlayerHealth>();
            if (health != null)
            {
                health.SetShield(health.MaxShield);

                healed = Mathf.CeilToInt(health.maxHealth * Mathf.Clamp01(phaseHealRatio));
                health.Heal(healed);
            }

            Debug.Log($"[Boss] 哥布林祭师进入{tag}：回蓝 {manaGain}，护盾回满，回血 {healed}");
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

            Debug.Log($"[Boss] 哥布林祭师被击败：回蓝 {manaReward * manaScale:0}，金币 {goldReward:0}");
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
            if (m_Monster == null || m_Monster.DungeonIsDead) return;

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

            // 上一个技能还在演 -> 排队等
            if (Time.time < m_BusyUntil) return;
            if (Time.time < m_NextCastAllowed) return;

            best.timer = NextInterval(best.skill);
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
                case BossSkill.LavaMissile: return Mathf.Max(0.1f, intervalMulLavaMissile);
                case BossSkill.SplitOrb:    return Mathf.Max(0.1f, intervalMulSplitOrb);
                case BossSkill.GuardOrbs:   return Mathf.Max(0.1f, intervalMulGuardOrbs);
                case BossSkill.Meteor:      return Mathf.Max(0.1f, intervalMulMeteor);
                default:                    return 1f;
            }
        }

        private float DurationOf(BossSkill skill)
        {
            float w;

            switch (skill)
            {
                case BossSkill.LavaMissile: w = windowLavaMissile; break;
                case BossSkill.SplitOrb:    w = windowSplitOrb;    break;
                case BossSkill.GuardOrbs:   w = windowGuardOrbs;   break;
                case BossSkill.Meteor:      w = windowMeteor;      break;
                default:                    w = 0.6f;              break;
            }

            return Mathf.Max(0f, w * Mathf.Max(0.1f, busyWindowScale));
        }

        // ------------------------------------------------------------------ 技能分发

        private void Cast(BossSkill skill)
        {
            if (debugLog) Debug.Log($"[Boss] 哥布林祭师释放技能：{skill}");

            switch (skill)
            {
                case BossSkill.LavaMissile: StartCoroutine(LavaMissileRoutine()); break;
                case BossSkill.SplitOrb:    StartCoroutine(SplitOrbRoutine());    break;
                case BossSkill.GuardOrbs:   StartCoroutine(GuardOrbsRoutine());   break;
                case BossSkill.Meteor:      CastMeteor();                         break;
            }
        }

        // ------------------------------------------------------------------ 岩浆飞弹

        /// <summary>
        /// 四周放 N 发漩涡弹，delay 后各自分裂成 3 发（中间沿原方向，两侧偏一个角）。
        /// </summary>
        private IEnumerator LavaMissileRoutine()
        {
            int count = Mathf.Max(1, lavaCount);

            var dirs = new List<Vector3>(count);

            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));

                dirs.Add(d);

                FireBullet(d, lavaSpeed, lavaDamage, 0.3f,
                           new Color(1f, 0.45f, 0.2f, 1f), true);
            }

            yield return new WaitForSeconds(Mathf.Max(0.1f, lavaSplitDelay));

            // 分裂点按"速度 × 时间"推，不依赖子弹对象的实时坐标
            float travelled = lavaSpeed * lavaSplitDelay;

            for (int i = 0; i < dirs.Count; i++)
            {
                Vector3 center = FireOrigin + dirs[i] * travelled;
                Vector3 axis   = Vector3.Cross(Vector3.up, dirs[i]).normalized;

                int splits = Mathf.Max(1, lavaSplitCount);

                for (int k = 0; k < splits; k++)
                {
                    float t = splits <= 1 ? 0f : (k / (float)(splits - 1) - 0.5f);
                    float angle = t * lavaSplitAngle * 2f;

                    Vector3 d = Quaternion.AngleAxis(angle, Vector3.up) * dirs[i];

                    FireBulletFrom(center, d, lavaSplitSpeed, lavaSplitDamage,
                                   0.24f, new Color(1f, 0.62f, 0.3f, 1f), true);
                }

                _ = axis;
            }
        }

        // ------------------------------------------------------------------ 子母光球

        /// <summary>
        /// 一发朝玩家的穿透弹；飞行途中每隔一段时间在原地"留一个分身"，
        /// 分身在短暂时间里向垂直于飞行方向的两侧打条弹。
        /// </summary>
        private IEnumerator SplitOrbRoutine()
        {
            Vector3 dir = AimDir();
            if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;

            FireBullet(dir, orbSpeed, orbDamage, 0.32f,
                       new Color(0.55f, 0.75f, 1f, 1f), true);

            int clones = Mathf.Max(1, orbCloneCount);
            float interval = Mathf.Max(0.1f, orbCloneInterval);

            for (int c = 1; c <= clones; c++)
            {
                yield return new WaitForSeconds(interval);

                Vector3 at = FireOrigin + dir * (orbSpeed * interval * c);

                StartCoroutine(OrbBarRoutine(at, Vector3.Cross(Vector3.up, dir).normalized));
            }
        }

        /// <summary>分身：向两侧各打几轮条弹。</summary>
        private IEnumerator OrbBarRoutine(Vector3 origin, Vector3 side)
        {
            int bursts = Mathf.Max(1, orbBarBursts);

            for (int i = 0; i < bursts; i++)
            {
                FireBulletFrom(origin, side,  orbBarSpeed, orbBarDamage,
                               0.22f, new Color(0.7f, 0.85f, 1f, 1f), true);
                FireBulletFrom(origin, -side, orbBarSpeed, orbBarDamage,
                               0.22f, new Color(0.7f, 0.85f, 1f, 1f), true);

                yield return new WaitForSeconds(Mathf.Max(0.1f, orbBarInterval));
            }
        }

        // ------------------------------------------------------------------ 护体光球

        /// <summary>
        /// 光球绕身：简化实现 —— 在一个绕 boss 旋转的发射点上不断打出切向子弹，
        /// 视觉上就是"光球绕着 boss 转、碰到会掉血"。
        /// </summary>
        private IEnumerator GuardOrbsRoutine()
        {
            float seconds = Mathf.Max(0.2f, guardOrbSeconds);
            float turn    = Mathf.Max(0.1f, guardOrbTurnSeconds);

            float end = Time.time + seconds;

            float angle = 0f;
            float step  = 0.25f;

            int orbs = Mathf.Max(1, guardOrbCount);

            while (Time.time < end)
            {
                for (int i = 0; i < orbs; i++)
                {
                    float a = angle + i * (Mathf.PI * 2f / orbs);

                    Vector3 offset = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * guardOrbRadius;
                    Vector3 origin = FireOrigin + offset;

                    // 切向方向：绕着 boss 转
                    Vector3 tangent = new Vector3(-Mathf.Sin(a), 0f, Mathf.Cos(a));

                    FireBulletFrom(origin, tangent, 3.5f, guardOrbDamage,
                                   0.3f, new Color(1f, 0.85f, 0.4f, 1f), true);
                }

                angle += Mathf.PI * 2f * (step / turn);

                yield return new WaitForSeconds(step);
            }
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
            PlayerController player = PlayerAt();

            Vector3 center = player != null
                           ? player.transform.position
                           : transform.position;

            int count = m_Phase2 ? Mathf.Max(1, meteorCountPhase2) : Mathf.Max(1, meteorCount);

            var targets = new List<Vector3>(count);

            float ring = Mathf.Max(0f, meteorSpread);

            // ★★ 按 meteorLayout 决定摆法 ★★
            //
            //   原版（元气骑士）只写"在玩家附近召唤 3 颗/愤怒 5 颗 + 有明显的落点提示"，
            //   没规定摆位，所以这里给三种，默认用最像原版手感的那种。
            float baseAngle = Random.value * Mathf.PI * 2f;

            switch (meteorLayout)
            {
                // ---- 一颗砸玩家，其余等角散开 ----
                case MeteorLayout.AimPlusRing:
                {
                    targets.Add(new Vector3(center.x, 0.4f, center.z));

                    int rest = count - 1;

                    for (int i = 0; i < rest; i++)
                    {
                        float a = baseAngle + i * (Mathf.PI * 2f / Mathf.Max(1, rest));

                        targets.Add(PointOnRing(center, a, ring));
                    }

                    break;
                }

                // ---- 全部等角散开，中间留空 ----
                case MeteorLayout.Ring:
                {
                    for (int i = 0; i < count; i++)
                    {
                        float a = baseAngle + i * (Mathf.PI * 2f / Mathf.Max(1, count));

                        targets.Add(PointOnRing(center, a, ring));
                    }

                    break;
                }

                // ---- 玩家周围随机撒点（圈容易重叠）----
                default:
                {
                    for (int i = 0; i < count; i++)
                    {
                        Vector2 off = Random.insideUnitCircle * ring;

                        targets.Add(new Vector3(center.x + off.x, 0.4f, center.z + off.y));
                    }

                    break;
                }
            }

            // ★★ 落地方式 ★★
            //
            //   原版是**三颗同时砸下来**（一波）。但本作的 PlayerHealth 有 0.5 秒受击无敌，
            //   如果三颗各自走子弹爆炸结算，后两颗的伤害会被直接吞掉（只有 5 点生效）。
            //
            //   所以：
            //     · 视觉上仍然同时落地（预警圈同时收完）
            //     · 伤害由我们自己统计"砸中几颗"，一次性结算：
            //         命中 1 颗 = 5，命中 2 颗 = 10，命中 3 颗 = 15（可关）
            //   这样既是"同时砸"，又不会因为无敌帧少算伤害。
            if (meteorSimultaneous)
            {
                StartCoroutine(MeteorVolleyRoutine(targets));
            }
            else
            {
                // 兜底：想看成"一颗一颗落"的话用这条（每颗隔 stagger 秒，各自结算）
                float stagger = Mathf.Max(0f, meteorStaggerSeconds);

                for (int i = 0; i < targets.Count; i++)
                    StartCoroutine(MeteorOneRoutine(targets[i], i * stagger));
            }
        }

        // ------------------------------------------------------------------ 星陨：落点 / 结算

        /// <summary>同时落地的一波陨石。</summary>
        private IEnumerator MeteorVolleyRoutine(List<Vector3> targets)
        {
            float warn   = Mathf.Max(0.1f, meteorWarnSeconds);
            float radius = Mathf.Max(0.5f, meteorBlastRadius);

            for (int i = 0; i < targets.Count; i++)
                SpawnWarnRing(targets[i], warn, radius);

            if (meteorUseFallingRock)
            {
                for (int i = 0; i < targets.Count; i++)
                    SpawnFallingRock(targets[i]);
            }

            yield return new WaitForSeconds(warn);

            ResolveMeteorDamage(targets, radius);

            if (debugLog)
            {
                yield return null;
                LogMeteorResult(targets.Count);
            }
        }

        /// <summary>预警环：从外圈收到圆心，收完就是爆炸时刻。</summary>
        private void SpawnWarnRing(Vector3 target, float warn, float radius)
        {
            float outer  = radius * 1.9f;
            float inner  = radius * 0.15f;
            float shrink = (outer - inner) / Mathf.Max(0.05f, warn);

            MonsterRingAnnulusFx.Spawn(
                target,
                new Color(1f, 0.42f, 0.15f, 1f),
                inner, outer, 0.9f, shrink,
                0.08f, warn * 0.6f, 0.25f);
        }

        /// <summary>可选的下坠弹（纯视觉，伤害由 <see cref="ResolveMeteorDamage"/> 结算）。</summary>
        private void SpawnFallingRock(Vector3 target)
        {
            FireBulletFrom(target + Vector3.up * 3.5f, Vector3.down, meteorSpeed,
                           meteorDamage, 0.4f, new Color(1f, 0.35f, 0.2f, 1f), true);
        }

        /// <summary>
        /// 结算一波陨石的伤害：先统计命中几颗，再**一次性**扣血。
        /// ★ 一次性扣，就不会被 0.5 秒受击无敌吞掉后面的颗数。
        /// </summary>
        private int ResolveMeteorDamage(List<Vector3> points, float radius)
        {
            PlayerHealth ph = FindObjectOfType<PlayerHealth>();

            Vector2 playerPos = ph != null
                              ? new Vector2(ph.transform.position.x, ph.transform.position.z)
                              : Vector2.zero;

            int hits = 0;

            for (int i = 0; i < points.Count; i++)
            {
                // 爆炸表现（伤害由下面统一结算，所以这里的 blastDamage 设为 0）
                SpawnBlastVisual(points[i]);

                if (ph == null) continue;

                float d = Vector2.Distance(
                    playerPos, new Vector2(points[i].x, points[i].z));

                if (d <= radius) hits++;
            }

            if (ph != null && hits > 0)
            {
                int total = meteorStackDamage
                          ? Mathf.Max(1, meteorDamage) * hits
                          : Mathf.Max(1, meteorDamage);

                ph.TakeDamage(total);
            }

            m_LastMeteorHits = hits;
            return hits;
        }

        /// <summary>落点的爆炸表现（不动伤害）。</summary>
        private void SpawnBlastVisual(Vector3 ground)
        {
            MonsterBulletRenderer.Body b = FireBulletFrom(
                ground + Vector3.up * 0.3f, Vector3.up, 0.4f, 1,
                0.35f, new Color(1f, 0.35f, 0.2f, 1f), true);

            if (b == null) return;

            b.explosive   = true;
            b.blastRadius = Mathf.Max(0.5f, meteorBlastRadius);
            b.blastDamage = 0;          // ★ 伤害已由 ResolveMeteorDamage 结算
            b.maxLifetime = 0.05f;      // 立刻到寿命 -> 当帧触发爆炸表现
        }

        private void LogMeteorResult(int count)
        {
            PlayerHealth ph = FindObjectOfType<PlayerHealth>();
            if (ph == null) return;

            Debug.Log($"[Boss] 星陨落地：{count} 颗，命中 {m_LastMeteorHits} 颗，" +
                      $"本次伤害 {Mathf.Max(1, meteorDamage) * Mathf.Max(m_LastMeteorHits, 1)}，" +
                      $"玩家护盾 {ph.Shield}/{ph.MaxShield}，生命 {ph.Current}");
        }

        /// <summary>一颗陨石（非同时模式）：等自己的起手延迟，单独砸一次。</summary>
        private IEnumerator MeteorOneRoutine(Vector3 target, float startDelay)
        {
            if (startDelay > 0f)
                yield return new WaitForSeconds(startDelay);

            float warn   = Mathf.Max(0.1f, meteorWarnSeconds);
            float radius = Mathf.Max(0.5f, meteorBlastRadius);

            SpawnWarnRing(target, warn, radius);

            if (meteorUseFallingRock) SpawnFallingRock(target);

            yield return new WaitForSeconds(warn);

            ResolveMeteorDamage(new List<Vector3> { target }, radius);

            if (debugLog)
            {
                yield return null;
                LogMeteorResult(1);
            }
        }

        /// <summary>圆周上的一个落点（带半径抖动）。</summary>
        private Vector3 PointOnRing(Vector3 center, float angle, float baseRadius)
        {
            float jitter = meteorRingJitter > 0f
                         ? Random.Range(-meteorRingJitter, meteorRingJitter)
                         : 0f;

            float r = Mathf.Max(0f, baseRadius + jitter);

            return new Vector3(center.x + Mathf.Cos(angle) * r,
                               0.4f,
                               center.z + Mathf.Sin(angle) * r);
        }

        // ------------------------------------------------------------------ 旧版星陨实现已删除
        //
        //   旧版把三颗陨石做成"一颗一条协程、先后落地"，并靠 BlastAt 各放一颗爆炸弹。
        //   现在统一走 MeteorVolleyRoutine + ResolveMeteorDamage：
        //     · 三颗同时落地
        //     · 命中几颗就扣 5×几（一次性结算，绕开受击无敌）

        // ------------------------------------------------------------------ 工具

        private Vector3 FireOrigin
            => new Vector3(transform.position.x, Mathf.Max(0.3f, fireHeight), transform.position.z);

        private PlayerController PlayerAt()
        {
            if (m_Player == null) m_Player = FindObjectOfType<PlayerController>();
            return m_Player;
        }

        private Vector3 AimDir()
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;

            Vector3 d = target - FireOrigin;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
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

            return b;
        }
    }
}