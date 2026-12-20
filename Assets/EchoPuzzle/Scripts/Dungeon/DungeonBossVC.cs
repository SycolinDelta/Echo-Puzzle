using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · Boss 挑战】维C机甲（第十五周 · 尽量复刻原版）。
    ///
    /// ── 结构 ────────────────────────────────────────────────
    ///   血量 / 移速 / 碰撞 / 三阶段全部沿用 BossShaman 的 prefab 数值（代码不写死）。
    ///   转阶段只给"回蓝 + 护盾回满"，不回血（和组长改过的其它 boss 一致）。
    ///   主动技能走"每技能独立冷却、互不影响"的模板。
    ///
    /// ── 原版五个技能 ────────────────────────────────────────
    ///   1. 旋转炮：脸部的螺旋炮口连续打出圆形子弹（一阶段 26 发 / 二阶段 70 发，间隔更短）
    ///   2. 激光炮：停住不动，先摆成 50° 夹角，一只手打**持续激光**扫 45°，
    ///              另一只手同向跟着转；扫完后换另一只手反向再扫 45°
    ///              （二阶段激光变粗、扫射速度翻倍）
    ///   3. 机关炮：双手**轮流**打出椭圆形子弹，连续 2~4 轮（二阶段弹速翻倍）
    ///   4. 裂解炮：双手搓出一发**裂解弹**，短暂延迟后射向玩家；
    ///              裂解弹分裂成 **6 发大型弹**，每发大型弹再分裂成 **12 发圆形弹**
    ///              （一阶段 5 / 大型 3 / 圆形 2 伤害；二阶段搓弹更快）
    ///   5. 轰炸：持续锁定玩家，每 0.5 秒（二阶段 0.34 秒）在玩家附近放一个警示标志，
    ///           约 0.6 秒后原地爆炸（5 点伤害），连续 4~10 次；期间 boss 不移动
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Boss VC")]
    public sealed class DungeonBossVC : MonoBehaviour
    {
        private enum BossSkill
        {
            RotaryCannon,   // 旋转炮
            LaserCannon,    // 激光炮
            MachineGun,     // 机关炮
            SplitCannon,    // 裂解炮
            Bombing,        // 轰炸
        }

        // ================================================================== 节奏

        [Header("技能节奏（每个技能独立计时）")]
        [Min(0.2f)] public float intervalMin = 2.2f;
        [Min(0.3f)] public float intervalMax = 4f;

        [Range(0.3f, 1f)] public float phase2IntervalScale = 0.9f;

        [Min(0f)] public float minGapBetweenCasts = 0.45f;

        [Header("技能开关")]
        public bool enableRotaryCannon = true;
        public bool enableLaserCannon  = true;
        public bool enableMachineGun   = true;
        public bool enableSplitCannon  = true;
        public bool enableBombing      = true;

        [Header("各技能冷却倍率")]
        [Min(0.1f)] public float intervalMulRotary  = 1f;
        [Min(0.1f)] public float intervalMulLaser   = 1.2f;
        [Min(0.1f)] public float intervalMulMachine = 1f;
        [Min(0.1f)] public float intervalMulSplit   = 1.3f;
        [Min(0.1f)] public float intervalMulBombing = 1.1f;

        [Header("各技能占用窗口（秒）")]
        [Min(0f)] public float windowRotary  = 1.6f;
        [Min(0f)] public float windowLaser   = 3.2f;
        [Min(0f)] public float windowMachine = 1.4f;
        [Min(0f)] public float windowSplit   = 2.2f;
        [Min(0f)] public float windowBombing = 4.5f;

        [Min(0.1f)] public float busyWindowScale = 1f;

        // ================================================================== 阶段

        [Header("阶段（数值沿用 BossShaman）")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Min(0)] public int phaseManaGift = 80;

        [Header("击杀奖励")]
        [Min(0)] public int manaReward = 80;
        [Min(0)] public int goldReward = 60;

        // ================================================================== 游走

        [Header("游走")]
        [Min(0.5f)] public float wanderRadius = 9f;
        [Min(0.05f)] public float arriveRadius = 0.35f;
        public Vector2 sightPause = new Vector2(0.4f, 1f);

        // ================================================================== 旋转炮

        [Header("旋转炮")]
        [Min(1)] public int rotaryBullets = 26;
        [Tooltip("二阶段的发数")]
        [Min(1)] public int rotaryBulletsPhase2 = 70;
        [Min(1)] public int rotaryDamage = 3;
        [Min(1f)] public float rotarySpeed = 6f;
        [Tooltip("相邻两发之间转的角度（度）")]
        [Min(0.5f)] public float rotaryStepDeg = 14f;
        [Tooltip("相邻两发的间隔（秒）")]
        [Min(0.01f)] public float rotaryShotGap = 0.04f;
        [Tooltip("二阶段间隔倍率（更小 = 更密）")]
        [Range(0.3f, 1f)] public float rotaryGapPhase2 = 0.6f;

        // ================================================================== 激光炮

        [Header("激光炮")]
        [Min(1)] public int laserDamage = 5;
        [Tooltip("扫射角度（度）")]
        [Min(5f)] public float laserSweepDeg = 45f;
        [Tooltip("单次扫射时长（秒）")]
        [Min(0.2f)] public float laserSweepSeconds = 1.6f;
        [Min(0.1f)] public float laserCharge = 0.8f;
        [Min(0.05f)] public float laserWidth = 0.4f;
        [Min(1f)] public float laserLength = 40f;
        [Tooltip("二阶段激光宽度倍率")]
        [Range(1f, 3f)] public float laserWidthPhase2 = 1.5f;
        [Tooltip("二阶段扫射速度倍率")]
        [Range(1f, 3f)] public float laserSpeedPhase2 = 2f;
        [Tooltip("两只手离 boss 中心的横向距离（米）")]
        [Min(0.2f)] public float handOffset = 1.4f;

        [Tooltip("两只手开火前的朝向夹角（度）——原版是 50°")]
        [Range(5f, 120f)] public float laserHandSeparationDeg = 50f;

        // ================================================================== 机关炮

        [Header("机关炮")]
        [Min(1)] public int machineRoundsMin = 2;
        [Min(1)] public int machineRoundsMax = 4;
        [Min(1)] public int machineDamage = 3;
        [Min(1f)] public float machineSpeed = 8f;
        [Min(0.02f)] public float machineShotGap = 0.16f;
        [Tooltip("二阶段弹速倍率")]
        [Range(1f, 3f)] public float machineSpeedPhase2 = 2f;
        [Tooltip("椭圆形子弹的半径（比普通弹粗一点）")]
        [Min(0.05f)] public float machineRadius = 0.34f;

        // ================================================================== 裂解炮

        [Header("裂解炮")]
        [Min(1)] public int splitDamage = 5;
        [Min(0.1f)] public float splitCharge = 0.8f;
        [Tooltip("二阶段的搓弹时间（更短）")]
        [Min(0.1f)] public float splitChargePhase2 = 0.5f;
        [Min(1f)] public float splitSpeed = 7f;
        [Min(0.1f)] public float splitDelay = 0.55f;

        [Tooltip("裂解弹炸开后的大型弹数量（原版 6）")]
        [Min(1)] public int splitLargeCount = 6;
        [Min(1)] public int splitLargeDamage = 3;
        [Min(1f)] public float splitLargeSpeed = 5f;

        [Tooltip("每发大型弹再分裂的圆形弹数量（原版 12）")]
        [Min(1)] public int splitSmallCount = 12;
        [Min(1)] public int splitSmallDamage = 2;
        [Min(1f)] public float splitSmallSpeed = 4.5f;
        [Min(0.1f)] public float splitLargeDelay = 0.5f;

        // ================================================================== 轰炸

        [Header("轰炸")]
        [Min(1)] public int bombCountMin = 4;
        [Min(1)] public int bombCountMax = 10;

        // ★★ 第十五周修正：间隔必须 **大于** 爆炸延迟（0.8 秒），否则会连续覆盖就没法躲 ★★
        //   原版 0.5 秒 / 0.6 秒是因为原版爆炸范围小、角色移动快；
        //   我们这边半径 1.3、角色 4 m/s，0.6 秒只够跑 2.4 米，
        //   所以把间隔拉到 0.85，留出真正的安全窗口。
        [Tooltip("每隔多久放一个警示圈（秒）。★ 必须大于 bombDelay，否则会连续覆盖")]
        [Min(0.05f)] public float bombInterval = 0.85f;

        [Tooltip("二阶段的间隔（原版 0.34 秒；这里同样要留窗口，所以用 0.6）")]
        [Min(0.05f)] public float bombIntervalPhase2 = 0.6f;

        [Tooltip("警示标志到爆炸的延迟（秒）——玩家的反应时间")]
        [Min(0.1f)] public float bombDelay = 0.8f;
        [Min(1)] public int bombDamage = 5;
        [Tooltip("爆炸半径（米）")]
        [Min(0.3f)] public float bombRadius = 1.3f;
        [Tooltip("落点相对玩家的散布半径（米）——太大就等于整片覆盖，躲不掉")]
        [Min(0f)] public float bombSpread = 0.7f;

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

        private readonly List<SkillSlot> m_Slots = new List<SkillSlot>(6);

        private PuzzleMonster    m_Monster;
        private DungeonEnemy     m_Enemy;
        private PlayerController m_Player;

        private float m_ManaScale = 1f;

        private bool m_Phase2;
        private bool m_Phase3;
        private bool m_Rewarded;

        private float m_NextCastAllowed;
        private float m_BusyUntil;

        /// <summary>轰炸期间临时站桩，结束后恢复游走。</summary>
        private bool m_HoldForBombing;

        public bool IsPhase2 => m_Phase2;
        public bool IsPhase3 => m_Phase3;

        // ================================================================== 初始化

        public void Setup(PuzzleMonster monster, DungeonEnemy enemy)
        {
            m_Monster = monster;
            m_Enemy   = enemy;

            m_ManaScale = DungeonBuffState.ManaStageScale;

            m_Slots.Clear();
            AddSlot(BossSkill.RotaryCannon, enableRotaryCannon);
            AddSlot(BossSkill.LaserCannon,  enableLaserCannon);
            AddSlot(BossSkill.MachineGun,   enableMachineGun);
            AddSlot(BossSkill.SplitCannon,  enableSplitCannon);
            AddSlot(BossSkill.Bombing,      enableBombing);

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

        // ================================================================== 主循环

        private void Update()
        {
            if (m_Monster == null || m_Monster.DungeonIsDead) return;

            UpdateSkills(Time.deltaTime);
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
                case BossSkill.RotaryCannon: return Mathf.Max(0.1f, intervalMulRotary);
                case BossSkill.LaserCannon:  return Mathf.Max(0.1f, intervalMulLaser);
                case BossSkill.MachineGun:   return Mathf.Max(0.1f, intervalMulMachine);
                case BossSkill.SplitCannon:  return Mathf.Max(0.1f, intervalMulSplit);
                case BossSkill.Bombing:      return Mathf.Max(0.1f, intervalMulBombing);
                default:                     return 1f;
            }
        }

        private float DurationOf(BossSkill skill)
        {
            float w;

            switch (skill)
            {
                case BossSkill.RotaryCannon: w = windowRotary;  break;
                case BossSkill.LaserCannon:  w = windowLaser;   break;
                case BossSkill.MachineGun:   w = windowMachine; break;
                case BossSkill.SplitCannon:  w = windowSplit;   break;
                case BossSkill.Bombing:      w = windowBombing; break;
                default:                     w = 0.8f;          break;
            }

            return Mathf.Max(0f, w * Mathf.Max(0.1f, busyWindowScale));
        }

        private void Cast(BossSkill skill)
        {
            if (debugLog) Debug.Log($"[Boss] 维C机甲释放技能：{skill}");

            switch (skill)
            {
                case BossSkill.RotaryCannon: StartCoroutine(RotaryCannonRoutine()); break;
                case BossSkill.LaserCannon:  StartCoroutine(LaserCannonRoutine());  break;
                case BossSkill.MachineGun:   StartCoroutine(MachineGunRoutine());   break;
                case BossSkill.SplitCannon:  StartCoroutine(SplitCannonRoutine());  break;
                case BossSkill.Bombing:      StartCoroutine(BombingRoutine());      break;
            }
        }

        // ================================================================== 旋转炮

        /// <summary>
        /// 从面部呈螺旋状连续打圆形子弹（一阶段 26、二阶段 70，间隔更短）。
        /// </summary>
        private IEnumerator RotaryCannonRoutine()
        {
            int count = m_Phase2
                      ? Mathf.Max(1, rotaryBulletsPhase2)
                      : Mathf.Max(1, rotaryBullets);

            float gap = Mathf.Max(0.01f, rotaryShotGap);
            if (m_Phase2) gap *= Mathf.Clamp(rotaryGapPhase2, 0.3f, 1f);

            float angle = Random.value * 360f;

            for (int i = 0; i < count; i++)
            {
                angle += rotaryStepDeg;

                float rad = angle * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));

                FireBullet(dir, rotarySpeed, rotaryDamage, 0.26f,
                           new Color(0.6f, 0.9f, 1f, 1f), true);

                yield return new WaitForSeconds(gap);
            }
        }

        // ================================================================== 激光炮

        /// <summary>
        /// 停住不动，两只手先摆成 **50° 夹角**；然后一只手打持续激光扫 45°，
        /// 另一只手**同向跟随旋转**（不发光）；扫完激光停止，
        /// 换另一只手从它跟到的角度**反向**再扫 45°。
        ///
        /// ★ 扫射方向按原版规则：机甲面朝右侧时第一只手**顺时针**，
        ///   面朝左侧时**逆时针**。这里用"玩家在机甲的哪一侧"判断朝向。
        /// </summary>
        private IEnumerator LaserCannonRoutine()
        {
            SetHoldForCast(true);

            Vector3 aim = FlatAimDir();
            float baseAngle = Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg;

            Vector3 right = Vector3.Cross(Vector3.up, aim).normalized;

            Vector3 handA = HandPos(right, +1f);
            Vector3 handB = HandPos(right, -1f);

            float sweep = Mathf.Max(5f, laserSweepDeg);
            float seconds = Mathf.Max(0.2f, laserSweepSeconds);
            float sep   = Mathf.Clamp(laserHandSeparationDeg, 5f, 120f);

            float width = Mathf.Max(0.05f, laserWidth);
            if (m_Phase2) width *= Mathf.Max(1f, laserWidthPhase2);

            // 二阶段扫得更快
            float sweepSeconds = m_Phase2
                               ? seconds / Mathf.Max(1f, laserSpeedPhase2)
                               : seconds;

            // ★ 朝向判定：玩家在机甲右侧 -> 顺时针（= 角度递减）
            bool facingRight = Vector3.Dot(transform.right, aim) >= 0f;

            float dir = facingRight ? -1f : +1f;      // 第一只手的扫射方向

            float half = sep * 0.5f;

            // 两手初始朝向差 50°
            float aStart = baseAngle - half * dir;
            float bStart = baseAngle + half * dir;

            float rate = sweep / sweepSeconds;

            // ---- 第一只手：从 aStart 扫 sweep° ----
            MonsterLaserBeam.Spawn(
                handA, aStart,
                laserLength, width, laserDamage,
                laserCharge, sweepSeconds,
                null, dir * rate,
                new Color(1f, 0.55f, 0.3f, 1f),
                maxDamageTicks: 1);

            // 另一只手同向跟随旋转（不发光，只体现为它扫完后的落位）
            float aEnd = aStart + dir * sweep;
            float bEnd = bStart + dir * sweep;        // 跟随后仍保持 50° 夹角

            yield return new WaitForSeconds(laserCharge + sweepSeconds);

            // ---- 第二只手：从跟到的角度 bEnd 反向扫 sweep° ----
            MonsterLaserBeam.Spawn(
                handB, bEnd,
                laserLength, width, laserDamage,
                laserCharge, sweepSeconds,
                null, -dir * rate,
                new Color(1f, 0.55f, 0.3f, 1f),
                maxDamageTicks: 1);

            yield return new WaitForSeconds(laserCharge + sweepSeconds);

            _ = aEnd;

            SetHoldForCast(false);
        }

        // ================================================================== 机关炮

        /// <summary>双手轮流打出椭圆形子弹，连续 2~4 轮（二阶段弹速翻倍）。</summary>
        private IEnumerator MachineGunRoutine()
        {
            int rounds = Random.Range(
                Mathf.Max(1, Mathf.Min(machineRoundsMin, machineRoundsMax)),
                Mathf.Max(machineRoundsMin, machineRoundsMax) + 1);

            float speed = Mathf.Max(1f, machineSpeed);
            if (m_Phase2) speed *= Mathf.Max(1f, machineSpeedPhase2);

            Vector3 aim = FlatAimDir();
            Vector3 right = Vector3.Cross(Vector3.up, aim).normalized;

            bool leftHand = Random.value < 0.5f;

            for (int r = 0; r < rounds; r++)
            {
                for (int hand = 0; hand < 2; hand++)
                {
                    Vector3 from = HandPos(right, leftHand ? +1f : -1f);
                    leftHand = !leftHand;

                    Vector3 dir = AimFrom(from);

                    FireBulletFrom(from, dir, speed, machineDamage,
                                   Mathf.Max(0.05f, machineRadius),
                                   new Color(1f, 0.8f, 0.45f, 1f), true);

                    yield return new WaitForSeconds(Mathf.Max(0.02f, machineShotGap));
                }
            }
        }

        // ================================================================== 裂解炮

        /// <summary>
        /// 双手搓一发裂解弹 -> 射向玩家 -> 分裂成 6 发大型弹 -> 每发再分裂成 12 发圆形弹。
        /// ★ 原版是"被破坏时分裂"，本作玩家子弹打不掉怪物子弹，
        ///   所以改成"飞行固定时间后分裂"，分裂层级和数量完全照原版。
        /// </summary>
        private IEnumerator SplitCannonRoutine()
        {
            float charge = m_Phase2
                         ? Mathf.Max(0.1f, splitChargePhase2)
                         : Mathf.Max(0.1f, splitCharge);

            // 搓弹（这段时间双手不动，给玩家反应）
            yield return new WaitForSeconds(charge);

            Vector3 dir = FlatAimDir();

            FireBullet(dir, splitSpeed, splitDamage, 0.5f,
                       new Color(1f, 0.45f, 0.9f, 1f), true);

            yield return new WaitForSeconds(Mathf.Max(0.1f, splitDelay));

            Vector3 center = FireOrigin + dir * (splitSpeed * splitDelay);

            int larges = Mathf.Max(1, splitLargeCount);
            var largeDirs = new List<Vector3>(larges);

            for (int i = 0; i < larges; i++)
            {
                float ang = i * Mathf.PI * 2f / larges;
                Vector3 d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                largeDirs.Add(d);

                FireBulletFrom(center, d, splitLargeSpeed, splitLargeDamage,
                               0.36f, new Color(0.85f, 0.5f, 1f, 1f), true);
            }

            yield return new WaitForSeconds(Mathf.Max(0.1f, splitLargeDelay));

            // 每发大型弹再分裂成一圈圆形弹
            int smalls = Mathf.Max(1, splitSmallCount);

            for (int i = 0; i < largeDirs.Count; i++)
            {
                Vector3 at = center + largeDirs[i] * (splitLargeSpeed * splitLargeDelay);

                for (int k = 0; k < smalls; k++)
                {
                    float ang = k * Mathf.PI * 2f / smalls;
                    Vector3 d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    FireBulletFrom(at, d, splitSmallSpeed, splitSmallDamage,
                                   0.2f, new Color(0.7f, 0.75f, 1f, 1f), true);
                }
            }
        }

        // ================================================================== 轰炸

        /// <summary>
        /// 持续锁定玩家：每 0.5 秒（二阶段 0.34）在玩家附近放警示标志，
        /// 0.6 秒后原地爆炸；连续 4~10 次，期间 boss 不移动。
        /// </summary>
        private IEnumerator BombingRoutine()
        {
            SetHoldForCast(true);

            int count = Random.Range(
                Mathf.Max(1, Mathf.Min(bombCountMin, bombCountMax)),
                Mathf.Max(bombCountMin, bombCountMax) + 1);

            float interval = m_Phase2
                           ? Mathf.Max(0.05f, bombIntervalPhase2)
                           : Mathf.Max(0.05f, bombInterval);

            for (int i = 0; i < count; i++)
            {
                PlayerController player = PlayerAt();

                Vector3 center = player != null ? player.transform.position : transform.position;

                Vector2 off = Random.insideUnitCircle * Mathf.Max(0f, bombSpread);

                Vector3 target = new Vector3(center.x + off.x, 0.4f, center.z + off.y);

                StartCoroutine(BombAtRoutine(target));

                yield return new WaitForSeconds(interval);
            }

            // 等最后一发炸完再解除站桩
            yield return new WaitForSeconds(Mathf.Max(0.1f, bombDelay));

            SetHoldForCast(false);
        }

        private IEnumerator BombAtRoutine(Vector3 target)
        {
            float radius = Mathf.Max(0.3f, bombRadius);

            // 警示圈：从外收进来，收完爆炸
            MonsterRingAnnulusFx.Spawn(
                target,
                new Color(1f, 0.35f, 0.2f, 1f),
                radius * 0.15f, radius * 1.9f,
                0.9f,
                (radius * 1.9f - radius * 0.15f) / Mathf.Max(0.1f, bombDelay),
                0.06f, Mathf.Max(0.1f, bombDelay) * 0.6f, 0.2f);

            yield return new WaitForSeconds(Mathf.Max(0.1f, bombDelay));

            // 爆炸：用一颗立刻引爆的爆炸弹结算范围伤害
            MonsterBulletRenderer.Body b = FireBulletFrom(
                target + Vector3.up * 0.3f, Vector3.up, 0.4f, bombDamage,
                0.3f, new Color(1f, 0.4f, 0.2f, 1f), true);

            if (b == null) yield break;

            b.explosive   = true;
            b.blastRadius = radius;
            b.blastDamage = Mathf.Max(1, bombDamage);
            b.maxLifetime = 0.05f;
        }

        // ================================================================== 站桩控制

        private void SetHoldForCast(bool hold)
        {
            if (m_HoldForBombing == hold) return;
            m_HoldForBombing = hold;

            if (m_Enemy != null) m_Enemy.holdPosition = hold;
            if (m_Monster != null) m_Monster.dungeonHoldPosition = hold;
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
            }
        }

        private void EnterPhase2()
        {
            if (m_Phase2) return;

            m_Phase2 = true;
            GrantPhaseReward("二阶段");

            if (debugLog) Debug.Log("[Boss] 维C机甲进入二阶段（愤怒）：激光变粗、旋转炮变密、裂解更快");
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;
            GrantPhaseReward("三阶段");

            if (debugLog) Debug.Log("[Boss] 维C机甲进入三阶段（技能沿用二阶段）");
        }

        private void GrantPhaseReward(string tag)
        {
            float scale = Mathf.Max(1f, m_ManaScale);
            int manaGain = Mathf.Max(0, Mathf.RoundToInt(phaseManaGift * scale));

            DungeonMana mana = DungeonMana.Instance;
            if (mana != null) mana.Restore(manaGain);

            PlayerHealth health = FindObjectOfType<PlayerHealth>();
            if (health != null) health.SetShield(health.MaxShield);

            Debug.Log($"[Boss] 维C机甲进入{tag}：回蓝 {manaGain}，护盾回满（不回血）");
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

            Debug.Log($"[Boss] 维C机甲被击败：回蓝 {manaReward * manaScale:0}，金币 {goldReward:0}");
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

        /// <summary>左右手位置（side = +1 右手 / -1 左手）。</summary>
        private Vector3 HandPos(Vector3 right, float side)
        {
            Vector3 c = new Vector3(transform.position.x,
                                    Mathf.Max(0.3f, fireHeight) + 0.5f,
                                    transform.position.z);

            return c + right * (handOffset * side);
        }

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

        private Vector3 AimFrom(Vector3 from)
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;
            Vector3 d = target - from;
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