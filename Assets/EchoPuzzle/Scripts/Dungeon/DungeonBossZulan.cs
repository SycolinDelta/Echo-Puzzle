using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · Boss 挑战】巨像祖兰（第十四周）。
    ///
    /// ── 和哥布林祭师（<see cref="DungeonBossShaman"/>）的关系 ────────
    ///   结构完全照抄：三阶段、每技能独立冷却、占用窗口、阶段奖励、击杀奖励、全程游走。
    ///   只把技能换成祖兰的五种攻击：
    ///
    /// ── 原版技能（元气骑士）──────────────────────────────────
    ///   · 十字弹幕：朝上下左右四个方向打出圆形弹幕
    ///   · 长条弹幕：一整圈条状弹幕，"无死角"
    ///   · 平行激光：静止蓄力后打出几条**平行**激光（高伤）
    ///   · 五重旋转激光：5 道大激光顺时针旋转，期间伴随少量子弹
    ///   · 浮游炮：5 只浮游炮浮空点射 —— 用五个**黄色光球**表现（任务书要求）
    ///
    /// ── 数值一律不在代码里写死 ──────────────────────────────────
    ///   血量 / 伤害 / 冷却全部读 prefab 上的字段，代码只管行为。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Boss Zulan")]
    public sealed class DungeonBossZulan : MonoBehaviour
    {
        private enum BossSkill
        {
            CrossBarrage,   // 十字弹幕
            LongBarrage,    // 长条弹幕（无死角）
            ParallelLaser,  // 平行激光
            RotatingLaser,  // 五重旋转激光
        }

        // ------------------------------------------------------------------ 节奏

        [Header("技能节奏（每个技能独立计时）")]
        [Min(0.2f)] public float intervalMin = 2.2f;
        [Min(0.3f)] public float intervalMax = 4f;

        [Tooltip("二阶段之后间隔乘以这个系数")]
        [Range(0.3f, 1f)] public float phase2IntervalScale = 0.92f;

        [Min(0f)] public float minGapBetweenCasts = 0.45f;

        [Header("技能开关")]
        public bool enableCrossBarrage  = true;
        public bool enableLongBarrage   = true;
        public bool enableParallelLaser = true;
        public bool enableRotatingLaser = true;

        [Header("各技能冷却倍率（1 = 用上面的区间；2 = 间隔翻倍）")]
        [Min(0.1f)] public float intervalMulCross  = 1f;
        [Min(0.1f)] public float intervalMulLong   = 1f;
        [Min(0.1f)] public float intervalMulParallel = 1f;
        [Min(0.1f)] public float intervalMulRotating = 1.2f;

        [Header("各技能占用窗口（秒）")]
        [Min(0f)] public float windowCross    = 1f;
        [Min(0f)] public float windowLong     = 1.2f;
        [Min(0f)] public float windowParallel = 1.6f;
        [Min(0f)] public float windowRotating = 2.6f;

        [Min(0.1f)] public float busyWindowScale = 1f;

        // ------------------------------------------------------------------ 阶段

        [Header("阶段")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Min(0)] public int phaseManaGift = 80;
        [Range(0f, 1f)] public float phaseHealRatio = 1f / 3f;

        [Header("击杀奖励")]
        [Min(0)] public int manaReward = 80;
        [Min(0)] public int goldReward = 60;

        // ------------------------------------------------------------------ 游走

        [Header("游走（祖兰全程移动）")]
        [Min(0.5f)] public float wanderRadius = 9f;
        [Min(0.05f)] public float arriveRadius = 0.35f;
        public Vector2 sightPause = new Vector2(0.4f, 1f);

        // ------------------------------------------------------------------ 十字弹幕

        [Header("十字弹幕")]
        [Tooltip("四个方向，每个方向打几发")]
        [Min(1)] public int crossBulletsPerArm = 3;
        [Min(1)] public int crossDamage = 3;
        [Min(1f)] public float crossSpeed = 7f;
        [Tooltip("同一个方向相邻两发的间隔（秒）")]
        [Min(0.02f)] public float crossStagger = 0.12f;
        [Tooltip("每一轮十字整体旋转的角度（度），避免每次都一模一样")]
        public float crossAngleStep = 22.5f;

        // ------------------------------------------------------------------ 长条弹幕

        [Header("长条弹幕（无死角一圈）")]
        [Min(4)] public int longBarCount = 24;
        [Min(1)] public int longBarDamage = 2;
        [Min(1f)] public float longBarSpeed = 6f;
        [Tooltip("打几轮（每轮转一点角度，形成缝隙错位）")]
        [Min(1)] public int longBarWaves = 2;
        [Min(0.05f)] public float longBarWaveGap = 0.35f;

        // ------------------------------------------------------------------ 激光

        [Header("平行激光")]
        [Min(1)] public int parallelCount = 3;
        [Min(1)] public int parallelDamage = 6;
        [Min(0.1f)] public float parallelCharge = 0.85f;
        [Min(0.1f)] public float parallelFire = 0.45f;
        [Tooltip("相邻两道激光的间距（米）")]
        [Min(0.2f)] public float parallelSpacing = 1.6f;
        [Min(0.05f)] public float laserWidth = 0.4f;
        [Min(1f)] public float laserLength = 40f;

        [Header("五重旋转激光")]
        [Min(1)] public int rotatingCount = 5;
        [Tooltip("每道激光对玩家只结算一次（扫过去就是一下），所以这个值别按 0.25 秒连乘")]
        [Min(1)] public int rotatingDamage = 3;
        [Min(0.2f)] public float rotatingSeconds = 2.2f;
        [Tooltip("顺时针旋转速度（度/秒，负数 = 逆时针）。越接近 0 越慢、越好躲")]
        public float rotatingDegPerSecond = -38f;
        [Tooltip("旋转激光期间同时撒的子弹数量（每轮）")]
        [Min(0)] public int rotatingBullets = 6;
        [Min(1)] public int rotatingBulletDamage = 2;

        // ------------------------------------------------------------------ 浮游炮

        [Header("浮游炮（五个黄色光球）")]
        [Min(1)] public int orbCount = 5;

        [Tooltip("光球绕 boss 转的半径（米）")]
        [Min(0.5f)] public float orbRadius = 2.4f;

        [Tooltip("光球绕一圈要几秒")]
        [Min(0.2f)] public float orbTurnSeconds = 6f;

        [Tooltip("光球离地高度（米）")]
        [Min(0.2f)] public float orbHeight = 2f;

        [Tooltip("光球多大（直径，米）")]
        [Min(0.1f)] public float orbSize = 0.55f;

        [Tooltip("每只光球多久打一次（秒）")]
        [Min(0.1f)] public float orbFireInterval = 1.8f;

        [Min(1)] public int orbDamage = 2;
        [Min(1f)] public float orbBulletSpeed = 9f;

        [Tooltip("二阶段起光球的射击间隔乘以这个系数（越小越密）")]
        [Range(0.3f, 1f)] public float orbPhase2IntervalScale = 0.85f;

        public Color orbColor = new Color(1f, 0.85f, 0.25f, 1f);

        // ------------------------------------------------------------------ 其它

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

        private sealed class OrbSlot
        {
            public GameObject go;
            public float      angle;
            public float      timer;
        }

        private readonly List<SkillSlot> m_Slots = new List<SkillSlot>(6);
        private readonly List<OrbSlot>   m_Orbs  = new List<OrbSlot>(8);

        private PuzzleMonster    m_Monster;
        private DungeonEnemy     m_Enemy;
        private PlayerController m_Player;

        private float m_ManaScale = 1f;

        private bool  m_Phase2;
        private bool  m_Phase3;
        private bool  m_Rewarded;

        private float m_NextCastAllowed;
        private float m_BusyUntil;

        private float m_CrossAngle;

        public bool IsPhase2 => m_Phase2;
        public bool IsPhase3 => m_Phase3;

        // ================================================================== 初始化

        public void Setup(PuzzleMonster monster, DungeonEnemy enemy)
        {
            m_Monster = monster;
            m_Enemy   = enemy;

            m_ManaScale = DungeonBuffState.ManaStageScale;

            m_Slots.Clear();
            AddSlot(BossSkill.CrossBarrage,  enableCrossBarrage);
            AddSlot(BossSkill.LongBarrage,   enableLongBarrage);
            AddSlot(BossSkill.ParallelLaser, enableParallelLaser);
            AddSlot(BossSkill.RotatingLaser, enableRotatingLaser);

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
            SpawnOrbs();

            m_Monster.DungeonHealthChanged += OnHealthChanged;
        }

        private void OnDestroy()
        {
            if (m_Monster != null)
                m_Monster.DungeonHealthChanged -= OnHealthChanged;

            DestroyOrbs();
        }

        private void AddSlot(BossSkill skill, bool enabled)
        {
            if (!enabled) return;
            m_Slots.Add(new SkillSlot { skill = skill });
        }

        // ================================================================== 浮游炮

        private void SpawnOrbs()
        {
            DestroyOrbs();

            int count = Mathf.Max(1, orbCount);

            for (int i = 0; i < count; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = $"[Boss] 浮游炮 {i + 1}";

                // 只做视觉，不要碰撞体
                Collider col = go.GetComponent<Collider>();
                if (col != null) Destroy(col);

                go.transform.localScale = Vector3.one * Mathf.Max(0.1f, orbSize);

                MeshRenderer mr = go.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.material = EchoRuntimeMaterials.AimOverlay(orbColor);
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }

                m_Orbs.Add(new OrbSlot
                {
                    go = go,
                    angle = i * Mathf.PI * 2f / count,
                    // 错开首次开火，避免五只同时打
                    timer = Random.Range(0.3f, Mathf.Max(0.4f, orbFireInterval)),
                });
            }
        }

        private void DestroyOrbs()
        {
            for (int i = 0; i < m_Orbs.Count; i++)
            {
                if (m_Orbs[i].go != null) Destroy(m_Orbs[i].go);
            }

            m_Orbs.Clear();
        }

        // ================================================================== 主循环

        private void Update()
        {
            if (m_Monster == null || m_Monster.DungeonIsDead) return;

            float dt = Time.deltaTime;

            UpdateOrbs(dt);
            UpdateSkills(dt);
        }

        private void UpdateOrbs(float dt)
        {
            if (m_Orbs.Count == 0) return;

            float turn = Mathf.Max(0.2f, orbTurnSeconds);
            float step = Mathf.PI * 2f / turn * dt;

            float interval = Mathf.Max(0.1f, orbFireInterval);
            if (m_Phase2) interval *= Mathf.Clamp01(orbPhase2IntervalScale);

            Vector3 orbitCenter = new Vector3(transform.position.x,
                                              Mathf.Max(0.3f, orbHeight),
                                              transform.position.z);

            for (int i = 0; i < m_Orbs.Count; i++)
            {
                OrbSlot orb = m_Orbs[i];

                orb.angle += step;

                Vector3 pos = orbitCenter + new Vector3(
                    Mathf.Cos(orb.angle) * orbRadius, 0f, Mathf.Sin(orb.angle) * orbRadius);

                if (orb.go != null) orb.go.transform.position = pos;

                orb.timer -= dt;

                if (orb.timer <= 0f)
                {
                    orb.timer = interval;
                    FireOrbShot(pos);
                }
            }
        }

        private void FireOrbShot(Vector3 from)
        {
            Vector3 dir = AimDirFrom(from);
            if (dir.sqrMagnitude < 1e-6f) return;

            FireBulletFrom(from, dir, orbBulletSpeed, orbDamage,
                           0.24f, orbColor, true);
        }

        private void UpdateSkills(float dt)
        {
            SkillSlot best = null;

            for (int i = 0; i < m_Slots.Count; i++)
            {
                SkillSlot slot = m_Slots[i];

                slot.timer -= dt;
                if (slot.timer > 0f) continue;

                if (best == null || slot.timer < best.timer) best = slot;
            }

            if (best == null) return;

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
                case BossSkill.CrossBarrage:  return Mathf.Max(0.1f, intervalMulCross);
                case BossSkill.LongBarrage:   return Mathf.Max(0.1f, intervalMulLong);
                case BossSkill.ParallelLaser: return Mathf.Max(0.1f, intervalMulParallel);
                case BossSkill.RotatingLaser: return Mathf.Max(0.1f, intervalMulRotating);
                default:                      return 1f;
            }
        }

        private float DurationOf(BossSkill skill)
        {
            float w;

            switch (skill)
            {
                case BossSkill.CrossBarrage:  w = windowCross;    break;
                case BossSkill.LongBarrage:   w = windowLong;     break;
                case BossSkill.ParallelLaser: w = windowParallel; break;
                case BossSkill.RotatingLaser: w = windowRotating; break;
                default:                      w = 0.8f;           break;
            }

            return Mathf.Max(0f, w * Mathf.Max(0.1f, busyWindowScale));
        }

        // ================================================================== 阶段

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

                // ★ 浮游炮是独立 GameObject，boss 死了要一起清掉
                DestroyOrbs();
            }
        }

        private void EnterPhase2()
        {
            if (m_Phase2) return;

            m_Phase2 = true;
            GrantPhaseReward("二阶段");

            if (debugLog) Debug.Log("[Boss] 巨像祖兰进入二阶段：浮游炮射击变密");
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;
            GrantPhaseReward("三阶段");

            if (debugLog) Debug.Log("[Boss] 巨像祖兰进入三阶段（技能沿用二阶段）");
        }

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

            Debug.Log($"[Boss] 巨像祖兰进入{tag}：回蓝 {manaGain}，护盾回满，回血 {healed}");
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

        // ================================================================== 技能

        private void Cast(BossSkill skill)
        {
            if (debugLog) Debug.Log($"[Boss] 巨像祖兰释放技能：{skill}");

            switch (skill)
            {
                case BossSkill.CrossBarrage:  StartCoroutine(CrossBarrageRoutine());  break;
                case BossSkill.LongBarrage:   StartCoroutine(LongBarrageRoutine());   break;
                case BossSkill.ParallelLaser: StartCoroutine(ParallelLaserRoutine()); break;
                case BossSkill.RotatingLaser: StartCoroutine(RotatingLaserRoutine()); break;
            }
        }

        /// <summary>十字弹幕：上下左右四个方向各打 N 发，整轮带一点旋转。</summary>
        private IEnumerator CrossBarrageRoutine()
        {
            int arms = 4;
            int per  = Mathf.Max(1, crossBulletsPerArm);

            m_CrossAngle += crossAngleStep;

            float baseAngle = m_CrossAngle * Mathf.Deg2Rad;

            for (int shot = 0; shot < per; shot++)
            {
                for (int a = 0; a < arms; a++)
                {
                    float ang = baseAngle + a * Mathf.PI * 0.5f;

                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    FireBullet(dir, crossSpeed, crossDamage, 0.3f,
                               new Color(0.55f, 0.85f, 1f, 1f), true);
                }

                yield return new WaitForSeconds(Mathf.Max(0.02f, crossStagger));
            }
        }

        /// <summary>长条弹幕：一整圈，无死角；打两轮，第二轮转动半个间隔。</summary>
        private IEnumerator LongBarrageRoutine()
        {
            int count = Mathf.Max(4, longBarCount);
            int waves = Mathf.Max(1, longBarWaves);

            for (int w = 0; w < waves; w++)
            {
                float offset = w * (Mathf.PI / count);   // 第二轮错开半个间隔

                for (int i = 0; i < count; i++)
                {
                    float ang = offset + i * Mathf.PI * 2f / count;

                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    // "长条"：小半径 + 高速，看起来是一条条细长的弹
                    // ★ 用青色：和曼陀罗的粉色泡泡（飞花流叶）区分开，
                    //   免得排查时把两招搞混
                    FireBullet(dir, longBarSpeed, longBarDamage, 0.18f,
                               new Color(0.35f, 1f, 0.95f, 1f), true);
                }

                if (w < waves - 1)
                    yield return new WaitForSeconds(Mathf.Max(0.05f, longBarWaveGap));
            }
        }

        /// <summary>平行激光：蓄力后从 boss 前方打出 N 道平行光束。</summary>
        private IEnumerator ParallelLaserRoutine()
        {
            int count = Mathf.Max(1, parallelCount);

            Vector3 center = SelfPos;
            Vector3 fwd = FlatAimDir();

            int baseAngle = Mathf.RoundToInt(AngleOf(fwd));

            for (int i = 0; i < count; i++)
            {
                float t = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f);

                Vector3 side = Vector3.Cross(Vector3.up, fwd).normalized;
                Vector3 origin = center + side * (t * parallelSpacing * (count - 1));

                MonsterLaserBeam.Spawn(
                    origin, baseAngle,
                    laserLength, laserWidth, parallelDamage,
                    parallelCharge, parallelFire,
                    null, 0f,
                    new Color(1f, 0.4f, 0.35f, 1f),
                    maxDamageTicks: 1);
            }

            yield return null;
        }

        /// <summary>五重旋转激光：N 道激光绕 boss 顺时针扫过，期间撒一些子弹。</summary>
        private IEnumerator RotatingLaserRoutine()
        {
            int count = Mathf.Max(1, rotatingCount);
            float seconds = Mathf.Max(0.2f, rotatingSeconds);

            Vector3 center = SelfPos;
            float baseAngle = Random.value * 360f;

            for (int i = 0; i < count; i++)
            {
                float ang = baseAngle + i * (360f / count);

                MonsterLaserBeam.Spawn(
                    center, ang,
                    laserLength, laserWidth, rotatingDamage,
                    0.6f, seconds,
                    transform, rotatingDegPerSecond,
                    new Color(1f, 0.5f, 0.25f, 1f),
                    maxDamageTicks: 1);
            }

            // 期间撒子弹
            float end = Time.time + seconds;

            while (Time.time < end)
            {
                int bullets = Mathf.Max(0, rotatingBullets);

                for (int b = 0; b < bullets; b++)
                {
                    float ang = Random.value * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    FireBullet(dir, longBarSpeed, rotatingBulletDamage, 0.2f,
                               new Color(1f, 0.7f, 0.4f, 1f), true);
                }

                yield return new WaitForSeconds(0.35f);
            }
        }

        // ================================================================== 工具

        private Vector3 SelfPos => transform.position;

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

        /// <summary>从某个点朝玩家的方向（给浮游炮用）。</summary>
        private Vector3 AimDirFrom(Vector3 from)
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;
            Vector3 d = target - from;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        /// <summary>水平面上的朝向（激光用）。</summary>
        private Vector3 FlatAimDir()
        {
            Vector3 d = AimDir();
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        private static float AngleOf(Vector3 dir)
            => Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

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