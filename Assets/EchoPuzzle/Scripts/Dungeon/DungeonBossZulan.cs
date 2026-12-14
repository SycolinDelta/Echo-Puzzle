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
    ///   转阶段只给"回蓝 + 护盾回满"，**不给回血**（组长已把回血删掉）。
    ///
    ///   主动技能（套用"每个技能独立冷却、互相解耦"的模板）：
    ///     · 重型火炮 —— 参考曼陀罗的毒液飞针：朝四周打一整圈子弹
    ///     · 轻型火炮 —— 参考陀罗轮转：朝四周持续开火 6 秒，**6 秒后才开始转 CD**
    ///     · 强力子母弹 —— **二阶段起**才会放：朝玩家打锥弹，飞行途中分裂
    ///   （爆弹陷阱按文档要求不做）
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 二、浮游炮（五台，和 boss 主动技能完全独立）
    /// ══════════════════════════════════════════════════════════════
    ///   每台浮游炮都有：内置编号、currentInstruction、三种状态（旋转 / 自由 / 指令）。
    ///   旋转状态下始终绕 boss **逆时针**旋转，回槽时按编号回到自己的槽位。
    ///
    ///   指令循环：开局随机 2~4 秒 → 随机发「全自动追击 / 突破阵型 / 旋转阵型」
    ///   → 保持一段时间（16~24 / 6~10 / 6~10 秒）→ 发「待命」
    ///   → 再随机 2~4 秒 → 再发下一条，如此循环。每次发指令都会覆盖所有浮游炮的 currentInstruction。
    ///
    ///   全自动追击：在玩家周围 6~8 米圆环上取点 → 飞过去 → 开火一次 → 随机 1~2 秒取下一个点；
    ///     开火 2~3 次（二阶段 2~4 次）后瞬移回 boss 旋转；若指令仍是追击，随机 2~4 秒后再出去。
    ///   突破阵型：瞬移到 boss 与玩家连线的中垂线上排成直线（间距 2 米），
    ///     中间那台瞄准玩家、其余平行；到位齐射一次，之后每 2 秒再齐射一次（位置不变）。
    ///   旋转阵型：保持旋转，每 2 秒全体齐射一次。
    ///
    ///   激光：发射前 1 秒显示轨迹，**只有发射那一帧造成伤害**。
    ///   二阶段起：子弹 3 发 → 5 发；激光宽度 +50%。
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
            Reloading,   // 自由状态：开完火 / 等下一次取点 / 等再次出击
            Formation,   // 突破阵型：站位不动，只调角度
        }

        // ================================================================== boss 节奏

        [Header("技能节奏（每个技能独立计时）")]
        [Min(0.2f)] public float intervalMin = 2.2f;
        [Min(0.3f)] public float intervalMax = 4f;

        [Range(0.3f, 1f)] public float phase2IntervalScale = 0.92f;

        [Min(0f)] public float minGapBetweenCasts = 0.45f;

        [Header("技能开关")]
        public bool enableHeavyCannon   = true;
        public bool enableLightCannon   = true;
        public bool enableClusterBullet = true;

        [Header("各技能冷却倍率")]
        [Min(0.1f)] public float intervalMulHeavy   = 1f;
        [Min(0.1f)] public float intervalMulLight   = 1f;
        [Min(0.1f)] public float intervalMulCluster = 1f;

        [Header("各技能占用窗口（秒）")]
        [Min(0f)] public float windowHeavy   = 1f;
        [Tooltip("轻型火炮要连续开火 6 秒，窗口必须覆盖这 6 秒")]
        [Min(0f)] public float windowLight   = 6f;
        [Min(0f)] public float windowCluster = 1.4f;

        [Min(0.1f)] public float busyWindowScale = 1f;

        // ================================================================== 阶段

        [Header("阶段（数值沿用 BossShaman）")]
        [Range(0.05f, 0.95f)] public float phase2Threshold = 0.6667f;
        [Range(0.05f, 0.95f)] public float phase3Threshold = 0.3334f;

        [Tooltip("每次进入新阶段给玩家的回蓝（会乘层缩放）")]
        [Min(0)] public int phaseManaGift = 80;

        [Header("击杀奖励")]
        [Min(0)] public int manaReward = 80;
        [Min(0)] public int goldReward = 60;

        // ================================================================== 游走

        [Header("游走")]
        [Min(0.5f)] public float wanderRadius = 9f;
        [Min(0.05f)] public float arriveRadius = 0.35f;
        public Vector2 sightPause = new Vector2(0.4f, 1f);

        // ================================================================== 重型火炮

        [Header("重型火炮（一圈子弹）")]
        [Min(4)] public int heavyCount   = 24;
        [Min(1)] public int heavyDamage  = 3;
        [Min(1f)] public float heavySpeed = 7f;
        [Tooltip("分几批打（每批转一点角度）")]
        [Min(1)] public int heavyWaves   = 2;
        [Min(0.02f)] public float heavyWaveGap = 0.3f;

        // ================================================================== 轻型火炮

        [Header("轻型火炮（持续 6 秒）")]
        [Min(0.5f)] public float lightSeconds = 6f;
        [Min(1)] public int lightArms        = 3;
        [Min(0.02f)] public float lightStep  = 0.13f;
        [Min(0.2f)] public float lightTurnDegPerSecond = 90f;
        [Min(1)] public int lightDamage      = 3;
        [Min(1f)] public float lightSpeed    = 6f;

        // ================================================================== 强力子母弹

        [Header("强力子母弹（二阶段起）")]
        [Min(1)] public int clusterCount      = 3;
        [Min(1)] public int clusterDamage     = 4;
        [Min(1f)] public float clusterSpeed   = 8f;
        [Min(0.1f)] public float clusterSplitDelay = 0.55f;
        [Min(1)] public int clusterSplitCount = 3;
        [Min(1)] public int clusterSplitDamage = 2;
        [Min(1f)] public float clusterSplitAngle = 20f;
        [Min(0.5f)] public float clusterSpreadDeg = 10f;

        // ================================================================== 浮游炮：外观 / 旋转

        [Header("浮游炮 · 基础")]
        [Min(1)] public int cannonCount = 5;

        [Tooltip("绕 boss 旋转的半径（米）")]
        [Min(0.5f)] public float orbitRadius = 2.4f;

        [Tooltip("逆时针旋转速度（度/秒，正数 = 逆时针）")]
        public float orbitDegPerSecond = 45f;

        [Min(0.2f)] public float cannonHeight = 2f;
        [Min(0.1f)] public float cannonSize = 0.55f;
        public Color cannonColor = new Color(1f, 0.85f, 0.25f, 1f);

        // ================================================================== 浮游炮：指令调度

        [Header("浮游炮 · 指令调度")]
        [Tooltip("开局等多久发第一条指令（秒）")]
        public Vector2 startDelay = new Vector2(2f, 4f);

        [Tooltip("发「待命」之后，隔多久发下一条指令（秒）")]
        public Vector2 standbyGap = new Vector2(2f, 4f);

        [Tooltip("全自动追击指令的持续时间（秒）")]
        public Vector2 autoChaseHold = new Vector2(16f, 24f);

        [Tooltip("突破阵型指令的持续时间（秒）")]
        public Vector2 breakthroughHold = new Vector2(6f, 10f);

        [Tooltip("旋转阵型指令的持续时间（秒）")]
        public Vector2 rotatingHold = new Vector2(6f, 10f);

        // ================================================================== 浮游炮：全自动追击

        [Header("浮游炮 · 全自动追击（自由状态）")]
        [Tooltip("在玩家周围这个半径区间里随机取点（米）")]
        public Vector2 chaseRing = new Vector2(6f, 8f);

        [Min(0.5f)] public float chaseMoveSpeed = 5f;

        [Tooltip("一次自由状态开火几次（一阶段）")]
        public Vector2Int chaseShots = new Vector2Int(2, 3);

        [Tooltip("一次自由状态开火几次（二阶段起）")]
        public Vector2Int chaseShotsPhase2 = new Vector2Int(2, 4);

        [Tooltip("两次取点之间的间隔（秒）")]
        public Vector2 chaseFireGap = new Vector2(1f, 2f);

        [Tooltip("回槽之后隔多久再进入自由状态（秒）")]
        public Vector2 chaseReturnGap = new Vector2(2f, 4f);

        // ================================================================== 浮游炮：阵型射击

        [Header("浮游炮 · 突破阵型")]
        [Tooltip("相邻两台浮游炮的间距（米）")]
        [Min(0.2f)] public float breakthroughSpacing = 2f;

        [Tooltip("阵型内每次齐射的间隔（秒）")]
        [Min(0.1f)] public float breakthroughFireInterval = 2f;

        [Header("浮游炮 · 旋转阵型")]
        [Min(0.1f)] public float rotatingFireInterval = 2f;

        // ================================================================== 浮游炮：开火

        [Header("浮游炮 · 开火")]
        [Tooltip("每台浮游炮一次开火打几发子弹（一阶段）")]
        [Min(1)] public int cannonBullets = 3;

        [Tooltip("二阶段的子弹数")]
        [Min(1)] public int cannonBulletsPhase2 = 5;

        [Tooltip("子弹扇形的总张角（度）")]
        [Min(0f)] public float cannonBulletSpread = 18f;

        [Min(1)] public int cannonBulletDamage = 2;
        [Min(1f)] public float cannonBulletSpeed = 8f;

        [Tooltip("每次开火有百分之几的几率改成打激光")]
        [Range(0f, 100f)] public float cannonLaserChance = 40f;

        [Tooltip("激光蓄力（显示轨迹）时间，文档要求 1 秒")]
        [Min(0.1f)] public float cannonLaserCharge = 1f;

        [Min(1)] public int cannonLaserDamage = 3;
        [Min(1f)] public float cannonLaserLength = 40f;
        [Min(0.05f)] public float cannonLaserWidth = 0.3f;

        [Tooltip("二阶段激光宽度倍率（文档要求 +50%）")]
        [Range(1f, 3f)] public float cannonLaserWidthPhase2 = 1.5f;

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

            // 突破阵型
            public float formationTimer;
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

        // 轻型火炮
        private bool  m_LightFiring;
        private float m_LightEndTime;
        private float m_LightAccum;
        private float m_LightArmAngle;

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
            UpdateBossSkills(dt);

            if (m_LightFiring) UpdateLightCannon(dt);
        }

        // ================================================================== 指令调度

        private void UpdateInstructionCycle(float dt)
        {
            m_InstructionTimer -= dt;

            if (m_InstructionTimer > 0f) return;

            if (m_Issued)
            {
                // 上一条指令到期 -> 发「待命」
                IssueInstruction(CannonInstruction.Standby);

                m_Issued = false;
                m_InstructionTimer = RandomRange(standbyGap);

                return;
            }

            // 待命间隔过去了 -> 随机发下一条指令
            CannonInstruction next = PickRandomInstruction();

            IssueInstruction(next);

            m_Issued = true;
            m_InstructionTimer = HoldSecondsOf(next);
        }

        private CannonInstruction PickRandomInstruction()
        {
            switch (Random.Range(0, 3))
            {
                case 0:  return CannonInstruction.AutoChase;
                case 1:  return CannonInstruction.Breakthrough;
                default: return CannonInstruction.Rotating;
            }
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
            c.state = CannonState.Rotating;
            c.angle = c.slotAngle;          // 回到自己的槽位
            c.pos   = OrbitPos(c.angle);
            c.timer = 0f;
            c.waitingRedeploy = false;

            if (c.go != null) c.go.transform.position = c.pos;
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

            float r = Random.Range(lo, hi);
            float a = Random.value * Mathf.PI * 2f;

            c.moveTarget = new Vector3(center.x + Mathf.Cos(a) * r,
                                       Mathf.Max(0.3f, cannonHeight),
                                       center.z + Mathf.Sin(a) * r);

            c.state = CannonState.Moving;
        }

        private void EnterFormation(Cannon c)
        {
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

            c.state          = CannonState.Formation;
            c.formationTimer = 0f;          // 到位立刻齐射一次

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

            // 旋转阵型：每隔一段时间全体齐射
            if (c.instruction == CannonInstruction.Rotating)
            {
                c.timer -= dt;

                if (c.timer <= 0f)
                {
                    c.timer = Mathf.Max(0.1f, rotatingFireInterval);
                    FireFromCannon(c, AimAtPlayerFrom(c.pos));
                }
            }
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

                FireFromCannon(c, AimAtPlayerFrom(c.pos));

                c.shotsDone++;
                c.timer = RandomRange(chaseFireGap);
                c.state = CannonState.Reloading;

                return;
            }

            c.pos += to.normalized * step;

            if (c.go != null) c.go.transform.position = c.pos;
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

            c.formationTimer -= dt;

            if (c.formationTimer > 0f) return;

            c.formationTimer = Mathf.Max(0.1f, breakthroughFireInterval);

            // ★ 突破阵型：只有中间那台对准玩家，其余全部**平行**于中间那台
            FireFromCannon(c, FormationAimDir());
        }

        /// <summary>突破阵型的公共瞄准方向（从中间那台指向玩家）。</summary>
        private Vector3 FormationAimDir()
        {
            PlayerController player = PlayerAt();
            if (player == null) return Vector3.forward;

            Vector3 bossPos   = transform.position;
            Vector3 playerPos = player.transform.position;

            Vector3 mid = (bossPos + playerPos) * 0.5f;

            Vector3 d = playerPos - mid;
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        // ================================================================== 浮游炮：开火

        private Vector3 AimAtPlayerFrom(Vector3 from)
        {
            PlayerController player = PlayerAt();

            if (player == null) return Vector3.forward;

            Vector3 target = player.transform.position + Vector3.up * 1f;

            Vector3 d = target - from;
            d.y = 0f;

            return d.sqrMagnitude < 1e-6f ? Vector3.forward : d.normalized;
        }

        private void FireFromCannon(Cannon c, Vector3 dir)
        {
            if (dir.sqrMagnitude < 1e-6f) return;

            bool useLaser = Random.value * 100f < Mathf.Clamp(cannonLaserChance, 0f, 100f);

            if (useLaser)
            {
                float width = Mathf.Max(0.05f, cannonLaserWidth);
                if (m_Phase2) width *= Mathf.Max(1f, cannonLaserWidthPhase2);

                float ang = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

                MonsterLaserBeam.Spawn(
                    c.pos, ang,
                    Mathf.Max(1f, cannonLaserLength), width,
                    Mathf.Max(1, cannonLaserDamage),
                    Mathf.Max(0.1f, cannonLaserCharge),   // 1 秒轨迹提示
                    0.12f,                                 // 开火只有一帧多
                    null, 0f,
                    new Color(1f, 0.75f, 0.2f, 1f),
                    maxDamageTicks: 1);                    // 只结算一次

                return;
            }

            int count = m_Phase2
                      ? Mathf.Max(1, cannonBulletsPhase2)
                      : Mathf.Max(1, cannonBullets);

            float spread    = Mathf.Max(0f, cannonBulletSpread);
            float baseAngle = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

            for (int i = 0; i < count; i++)
            {
                float t = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f);
                float ang = baseAngle + t * spread;

                Vector3 d = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad), 0f,
                                        Mathf.Cos(ang * Mathf.Deg2Rad));

                FireBulletFrom(c.pos, d, cannonBulletSpeed, cannonBulletDamage,
                               0.22f, cannonColor, true);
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

                    FireBullet(dir, heavySpeed, heavyDamage, 0.2f,
                               new Color(1f, 0.55f, 0.25f, 1f), true);
                }

                if (w < waves - 1)
                    yield return new WaitForSeconds(Mathf.Max(0.02f, heavyWaveGap));
            }
        }

        /// <summary>轻型火炮：朝四周持续开火 6 秒（参考陀罗轮转）。</summary>
        private void StartLightCannon()
        {
            m_LightFiring   = true;
            m_LightEndTime  = Time.time + Mathf.Max(0.5f, lightSeconds);
            m_LightAccum    = 0f;
            m_LightArmAngle = Random.value * 360f;
        }

        private void UpdateLightCannon(float dt)
        {
            if (Time.time >= m_LightEndTime)
            {
                m_LightFiring = false;
                return;
            }

            m_LightArmAngle += lightTurnDegPerSecond * dt;

            m_LightAccum += dt;

            float step = Mathf.Max(0.02f, lightStep);

            while (m_LightAccum >= step)
            {
                m_LightAccum -= step;

                int arms = Mathf.Max(1, lightArms);

                for (int i = 0; i < arms; i++)
                {
                    float ang = (m_LightArmAngle + i * (360f / arms)) * Mathf.Deg2Rad;

                    Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));

                    FireBullet(dir, lightSpeed, lightDamage, 0.22f,
                               new Color(1f, 0.65f, 0.3f, 1f), true);
                }
            }
        }

        /// <summary>强力子母弹：朝玩家打锥弹，飞行途中分裂。</summary>
        private IEnumerator ClusterRoutine()
        {
            Vector3 dir = FlatAimDir();

            int count = Mathf.Max(1, clusterCount);
            float baseAngle = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

            var dirs = new List<Vector3>(count);

            for (int i = 0; i < count; i++)
            {
                float t = count <= 1 ? 0f : (i / (float)(count - 1) - 0.5f);
                float ang = baseAngle + t * clusterSpreadDeg * 2f;

                Vector3 d = new Vector3(Mathf.Sin(ang * Mathf.Deg2Rad), 0f,
                                        Mathf.Cos(ang * Mathf.Deg2Rad));

                dirs.Add(d);

                FireBullet(d, clusterSpeed, clusterDamage, 0.28f,
                           new Color(1f, 0.4f, 0.55f, 1f), true);
            }

            yield return new WaitForSeconds(Mathf.Max(0.1f, clusterSplitDelay));

            float travelled = clusterSpeed * clusterSplitDelay;

            for (int i = 0; i < dirs.Count; i++)
            {
                Vector3 center = FireOrigin + dirs[i] * travelled;

                int splits = Mathf.Max(1, clusterSplitCount);

                for (int k = 0; k < splits; k++)
                {
                    float t = splits <= 1 ? 0f : (k / (float)(splits - 1) - 0.5f);
                    float ang = t * clusterSplitAngle * 2f;

                    Vector3 d = Quaternion.AngleAxis(ang, Vector3.up) * dirs[i];

                    FireBulletFrom(center, d, clusterSpeed * 0.7f, clusterSplitDamage,
                                   0.2f, new Color(1f, 0.6f, 0.7f, 1f), true);
                }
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

            if (debugLog) Debug.Log("[Boss] 巨像祖兰进入二阶段：解锁强力子母弹，浮游炮变密");
        }

        private void EnterPhase3()
        {
            if (m_Phase3) return;

            if (!m_Phase2) EnterPhase2();

            m_Phase3 = true;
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