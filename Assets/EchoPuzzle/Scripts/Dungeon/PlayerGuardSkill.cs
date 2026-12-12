using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · 玩家技能】应急防护（第十三周）。
    ///
    /// ── 被动：按"有没有护盾"走两套逻辑 ────────────────────────────
    ///   · **有护盾**：每次受伤 → 以玩家为中心 4 米冲击波
    ///        清掉范围内所有怪物子弹，并对怪物造成 4 点伤害（每层 ×1.2）
    ///        如果这一下的伤害大于护盾量：溢出部分**免除**，按每点扣 10 蓝
    ///   · **没有护盾**：自动展开「次级防护罩」
    ///        白色环带，内径 1.0 / 外径 1.25 米，不与墙体碰撞
    ///        怪物子弹 / 爆炸波 / 地面伤害打进来由护罩吃掉，玩家不掉血
    ///        每 1 点伤害扣 10 蓝；蓝 ≤ 80 强制关闭
    ///        护盾一恢复，护罩立刻消失
    ///
    /// ── 主动：左 Alt 切换「蹲守姿态」（无 CD）────────────────────
    ///   · 不可移动
    ///   · 展开「高级防护罩」：内径 2.0 / 外径 2.5 米，白色环带，不与墙体碰撞
    ///        每次**受击**（一次伤害事件，不是每点）扣 1 点护盾
    ///        护盾扣完后，按伤害点数扣蓝（每点 5 蓝）
    ///        蓝 ≤ 80 强制退出蹲守
    ///   · 蹲守期间：武器蓝耗 ×0.8、射速 ×1.5
    ///
    /// ── 几个实现上的取舍 ──────────────────────────────────────
    ///   ★ 护罩**不做物理碰撞体**，但它是一个"软墙"：
    ///       · 怪物子弹进入护罩圆盘（半径 = 外半径）就被吃掉，不会飞到玩家身上
    ///       · 爆炸弹的冲击波 / 地面伤害场 / 范围技能只要**碰到护罩圆盘**就结算
    ///       · 怪物身体不参与（怪物照样能走进护罩里，玩家也能从怪堆里穿过去）
    ///     因为碰撞范围是**实心圆**而不是环，怪物贴脸开火时子弹一样先撞护罩。
    ///   ★ 其它伤害走 PlayerHealth.DamageIntercept（见 PlayerHealth 里的注释）。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Player Guard Skill")]
    public sealed class PlayerGuardSkill : MonoBehaviour
    {
        [Header("按键")]
        [Tooltip("蹲守姿态开关（和闪避 / 血条蹦迪一样走左 Alt，四选一互不冲突）")]
        public KeyCode crouchKey = KeyCode.LeftAlt;

        [Header("次级防护罩（无护盾时自动开启）")]
        [Min(0.1f)] public float secondaryInner = 1f;
        [Min(0.2f)] public float secondaryOuter = 1.25f;

        [Tooltip("次级护罩：每 1 点伤害扣多少蓝")]
        [Min(0f)] public float secondaryManaPerDamage = 10f;

        [Header("高级防护罩（蹲守姿态）")]
        [Min(0.2f)] public float advancedInner = 2f;
        [Min(0.4f)] public float advancedOuter = 2.5f;

        [Tooltip("高级护罩：每次受击扣多少点护盾")]
        [Min(0)] public int advancedShieldPerHit = 1;

        [Tooltip("护盾扣完后，每 1 点伤害扣多少蓝")]
        [Min(0f)] public float advancedManaPerDamage = 5f;

        [Tooltip("护罩受击后的无敌帧时长（秒）。需求：0.5\n\n" +
                 "★ 这段时间里护罩照样和怪物子弹 / 伤害碰撞并把它们吃掉，\n" +
                 "  但不再扣护盾、也不再扣蓝。")]
        [Min(0f)] public float shellHitInvulnSeconds = 0.5f;

        [Header("蹲守加成")]
        [Tooltip("蹲守时武器蓝耗倍率。需求：×0.5")]
        [Min(0.1f)] public float crouchManaCostMul = 0.5f;

        [Tooltip("蹲守时射速倍率（仍受 ×8 封顶）")]
        [Min(0.1f)] public float crouchFireRateMul = 1.5f;

        [Header("蹲守照亮")]
        [Tooltip("蹲守时持续照亮的半径（米）：范围内的怪物子弹 / 光球等一直显形（不算声波，不惊动怪物）")]
        [Min(0f)] public float crouchLightRadius = 12f;

        [Header("被动：造成伤害回护盾")]
        [Tooltip("每累计造成「当前层数普通怪基础生命 × 这个倍数」的伤害，恢复一次护盾。需求：4")]
        [Min(0.1f)] public float shieldRestoreDamageMul = 4f;

        [Tooltip("每次达标恢复多少点护盾。需求：1")]
        [Min(1)] public int shieldRestoreAmount = 1;

        [Header("有护盾时受击的冲击波")]
        [Min(0.1f)] public float shockwaveRadius = 4f;
        [Min(0)] public int shockwaveDamage = 4;

        [Header("通用")]
        [Tooltip("蓝量低于等于这个值时强制关闭护罩 / 退出蹲守")]
        [Min(0f)] public float manaStopThreshold = 80f;

        [Header("外观")]
        public Color shellColor = new Color(1f, 1f, 1f, 0.9f);

        [Tooltip("圆环的填充不透明度（环带有厚度，太实会挡住脚下的东西）")]
        [Range(0f, 1f)] public float shellFillAlpha = 0.35f;

        [Min(12)] public int shellSegments = 96;

        // ------------------------------------------------------------------ 运行时

        private PlayerHealth    m_Health;
        private PlayerController m_Player;
        private DungeonWeapon   m_Weapon;
        private DungeonMana     m_Mana;

        private bool m_Crouching;
        private bool m_SecondaryOn;
        private bool m_Hooked;

        /// <summary>正在由本技能代扣护盾 / 返算伤害时，屏蔽冲击波与递归拦截。</summary>
        private bool m_InternalCall;

        /// <summary>护罩外观：一个带厚度的环带（不是内外两条线）。</summary>
        private GameObject m_ShellBand;
        private MeshFilter m_BandFilter;
        private MeshRenderer m_BandRenderer;
        private Mesh m_BandMesh;
        private Material m_BandMat;

        private float m_BuiltInner = -1f;
        private float m_BuiltOuter = -1f;

        /// <summary>吸收伤害时的闪一下（0..1，逐帧衰减）。</summary>
        private float m_FlashFactor;

        /// <summary>护罩受击无敌帧的结束时刻（Time.time）。这之前受击只吃伤害不结算。</summary>
        private float m_ShellInvulnUntil;

        /// <summary>被动累计的"已造成伤害"，够一份就换 1 点护盾并扣掉。</summary>
        private float m_DealtAccum;

        /// <summary>本组件在常亮光源表里的 id（0 = 还没登记过）。</summary>
        private int m_LightId;

        public bool IsCrouching   => m_Crouching;
        public bool IsSecondaryOn => m_SecondaryOn;

        // ------------------------------------------------------------------ 对外：护罩几何

        /// <summary>
        /// 场上正在生效的护罩（没有就是 null）。子弹 / 地面伤害 / 范围技能都从这里取。
        ///
        /// ★ 用静态引用而不是每帧 FindObjectOfType：护罩每帧会被几百颗子弹查询。
        /// </summary>
        public static PlayerGuardSkill Active { get; private set; }

        /// <summary>护罩外半径（没开护罩返回 0）。★ 这就是"碰撞半径"，按实心圆算。</summary>
        public float ShellOuterRadius =>
            m_Crouching ? Mathf.Max(advancedInner, advancedOuter)
                        : (m_SecondaryOn ? Mathf.Max(secondaryInner, secondaryOuter) : 0f);

        /// <summary>护罩内半径（只影响外观：环的厚度）。</summary>
        public float ShellInnerRadius =>
            m_Crouching ? advancedInner
                        : (m_SecondaryOn ? secondaryInner : 0f);

        public bool ShellActive => ShellOuterRadius > 0f;

        /// <summary>给子弹 / 伤害场用的快捷入口：当前外半径，没开护罩返回 0。</summary>
        public static float WorldShellOuter => Active != null ? Active.ShellOuterRadius : 0f;

        private void OnEnable()
        {
            Active = this;
        }

        private void OnDisable()
        {
            if (Active == this) Active = null;
            if (m_ShellBand != null) m_ShellBand.SetActive(false);

            ClearCrouchLight();
        }

        /// <summary>
        /// 让护罩吃掉一次伤害（不会扣血）。
        ///
        /// ★ 这条路径**不过 PlayerHealth 的无敌帧** —— 护罩是一堵墙，
        ///   子弹只要碰到它就该结算，不该因为玩家刚被别的东西打了一下就白吃。
        /// </summary>
        /// <returns>true = 护罩吃掉了；false = 护罩不在 / 付不起代价，伤害请正常结算。</returns>
        public bool AbsorbShellHit(int amount)
        {
            if (amount <= 0) return false;

            // ★ 子弹可能在 Update 跑起来之前就碰到护罩（刚进关那一帧、组件刚挂上那一帧），
            //   所以这里自己补一次引用解析，别指望 Update 已经跑过。
            if (m_Health == null || m_Mana == null) ResolveRefs();

            if (m_Health == null || m_Mana == null) return false;
            if (m_Health.IsDead) return false;

            if (m_Crouching) return AbsorbAdvanced(amount);
            if (m_SecondaryOn) return AbsorbSecondary(amount);

            return false;
        }

        // ------------------------------------------------------------------ 生命周期

        /// <summary>战前准备里是否选中了「应急防护」。</summary>
        public static bool IsSelected => DungeonPreparation.IsGuard;

        /// <summary>
        /// 选中本技能后确保玩家身上挂着这个组件。
        ///
        /// ★ 和「血条蹦迪」完全一样的装配方式（见 DungeonHealthDanceSkill.EnsureInstance）：
        ///   组件挂在**玩家自己**身上，由 DungeonPreparation.Configure 统一调一次，幂等。
        /// </summary>
        public static void EnsureInstance()
        {
            // ★ 没选这个技能就别往玩家身上加（四选一，不能默认一起带进游戏）
            if (!IsSelected) return;

            PlayerHealth h = FindObjectOfType<PlayerHealth>();
            if (h == null) return;

            var skill = h.GetComponent<PlayerGuardSkill>();
            if (skill == null) skill = h.gameObject.AddComponent<PlayerGuardSkill>();

            skill.enabled = true;
        }

        private void Awake()
        {
            m_Health = GetComponent<PlayerHealth>();
            if (m_Health == null) m_Health = GetComponentInParent<PlayerHealth>();

            m_Player = GetComponent<PlayerController>();
            if (m_Player == null) m_Player = GetComponentInParent<PlayerController>();

            EnsureHooked();
        }

        /// <summary>每次开新一局时复位（准备界面点「开始」时调用）。</summary>
        public void ResetRun()
        {
            if (m_Crouching) ExitCrouch("重开一局");

            m_SecondaryOn = false;
            m_FlashFactor = 0f;
            m_ShellInvulnUntil = 0f;
            m_DealtAccum = 0f;

            ClearCrouchLight();

            RefreshShellBand();
        }

        /// <summary>
        /// 挂上伤害拦截。★ 这个组件可能被加在"不是玩家"的对象上
        /// （比如地牢的 bootstrap root），所以找不到就全场景找一次玩家。
        /// </summary>
        private void EnsureHooked()
        {
            if (m_Hooked || m_Health == null) return;

            m_Health.DamageIntercept += OnInterceptDamage;
            m_Health.DamageApplied   += OnDamageApplied;

            m_Hooked = true;
        }

        private void OnDestroy()
        {
            if (m_Health == null) return;

            m_Health.DamageIntercept -= OnInterceptDamage;
            m_Health.DamageApplied   -= OnDamageApplied;

            ClearCrouchStats();
            OnDestroyMaterials();
        }

        private void Update()
        {
            if (!GameUI.IsDungeonMode)
            {
                ClearCrouchLight();
                return;
            }

            if (!GameUI.PlayerControllable)
            {
                ClearCrouchLight();
                return;
            }

            // ★ 没选中就完全空转：组件和「血条蹦迪」一样是常驻的，
            //   但只有战前准备选了它才起作用（左 Alt 也不会被别人抢走）。
            if (!IsSelected)
            {
                if (m_Crouching) ExitCrouch("技能未选中");
                m_SecondaryOn = false;
                ClearCrouchLight();
                RefreshShellBand();
                return;
            }

            ResolveRefs();

            if (m_Health == null || m_Mana == null) return;

            // 死了 / 已经结束就收掉护罩，别留一圈白环钉在尸体上
            if (m_Health.IsDead)
            {
                m_SecondaryOn = false;
                ClearCrouchLight();
                RefreshShellBand();
                return;
            }

            HandleCrouchToggle();
            RefreshShellState();
            RefreshCrouchLight();

            if (m_FlashFactor > 0f) m_FlashFactor = Mathf.Max(0f, m_FlashFactor - Time.deltaTime * 5f);

            RefreshShellBand();
        }

        private void ResolveRefs()
        {
            // ★ 自己不在玩家身上时（挂在 bootstrap root 上），全场景找一次玩家
            if (m_Health == null)
            {
                m_Health = GetComponent<PlayerHealth>();
                if (m_Health == null) m_Health = GetComponentInParent<PlayerHealth>();
                if (m_Health == null) m_Health = FindObjectOfType<PlayerHealth>();

                if (m_Health != null) m_Hooked = false;   // 换了实例 -> 重新挂
            }

            if (m_Player == null)
            {
                m_Player = GetComponent<PlayerController>();
                if (m_Player == null) m_Player = GetComponentInParent<PlayerController>();
                if (m_Player == null) m_Player = FindObjectOfType<PlayerController>();
            }

            if (m_Weapon == null) m_Weapon = DungeonWeapon.Instance;
            if (m_Mana == null) m_Mana = DungeonMana.Instance;

            EnsureHooked();
        }

        /// <summary>玩家位置（自己不在玩家身上时用玩家坐标）。</summary>
        private Vector3 SelfPos
            => m_Player != null ? m_Player.transform.position : transform.position;

        // ------------------------------------------------------------------ 蹲守

        private void HandleCrouchToggle()
        {
            if (!Input.GetKeyDown(crouchKey)) return;

            if (m_Crouching)
            {
                ExitCrouch("手动关闭");
                return;
            }

            if (m_Mana.Current <= manaStopThreshold)
            {
                return;
            }

            EnterCrouch();
        }

        private void EnterCrouch()
        {
            m_Crouching = true;

            if (m_Player != null) m_Player.externalMoveLock = true;

            if (m_Weapon != null)
            {
                m_Weapon.ExternalManaCostMul = Mathf.Max(0.1f, crouchManaCostMul);
                m_Weapon.ExternalFireRateMul = Mathf.Max(0.1f, crouchFireRateMul);
            }
        }

        private void ExitCrouch(string reason)
        {
            if (!m_Crouching) return;

            m_Crouching = false;

            ClearCrouchStats();
            ClearCrouchLight();

        }

        private void ClearCrouchStats()
        {
            if (m_Player != null) m_Player.externalMoveLock = false;

            if (m_Weapon != null)
            {
                m_Weapon.ExternalManaCostMul = 1f;
                m_Weapon.ExternalFireRateMul = 1f;
            }
        }

        // ------------------------------------------------------------------ 蹲守照亮

        /// <summary>
        /// 蹲守时给玩家挂一个半径 <see cref="crouchLightRadius"/> 的常亮光源：
        /// 范围内的怪物子弹 / 护体光球等等一直显形（不用等声波扫过来）。
        ///
        /// ★ 每帧刷一次坐标（玩家蹲守时不可移动，但复活 / 传送时坐标会变）。
        /// ★ 光源不算声波：不会惊动怪物、不点亮触发区，见 <see cref="SonarIllumination"/>。
        /// </summary>
        private void RefreshCrouchLight()
        {
            if (!m_Crouching)
            {
                ClearCrouchLight();
                return;
            }

            if (m_LightId == 0) m_LightId = GetInstanceID();

            SonarIllumination.Set(m_LightId, true, SelfPos, crouchLightRadius);
        }

        /// <summary>收掉蹲守光源（重复调用无害）。</summary>
        private void ClearCrouchLight()
        {
            if (m_LightId == 0) return;

            SonarIllumination.Clear(m_LightId);
        }

        // ------------------------------------------------------------------ 被动：造成伤害回护盾

        /// <summary>
        /// 玩家造成伤害后调一次（由 PuzzleMonster.DungeonTakeDamage 统一发，overkill 不算）。
        ///
        /// ★ 规则：每累计造成「当前层数普通怪基础生命 × shieldRestoreDamageMul（2）」的伤害，
        ///   恢复 shieldRestoreAmount（1）点护盾。
        /// ★ "当前层数普通怪基础生命" = DungeonHealthDanceSkill.NormalMonsterBaseHealth
        ///   × DungeonBuffState.StageScale，和「血蓝转换」的每份伤害同一个口径。
        /// ★ 护盾已经满了也照常扣掉这份累计，不做囤积。
        /// </summary>
        public void NotifyDamageDealt(float amount)
        {
            if (!IsSelected || amount <= 0f) return;

            if (m_Health == null) ResolveRefs();
            if (m_Health == null || m_Health.IsDead) return;

            m_DealtAccum += amount;

            float cost = Mathf.Max(1f,
                DungeonHealthDanceSkill.NormalMonsterBaseHealth
                * DungeonBuffState.StageScale
                * Mathf.Max(0.1f, shieldRestoreDamageMul));

            while (m_DealtAccum >= cost)
            {
                m_DealtAccum -= cost;
                m_Health.AddShield(Mathf.Max(1, shieldRestoreAmount));
            }
        }

        // ------------------------------------------------------------------ 护罩状态

        private void RefreshShellState()
        {
            // 蹲守时用高级护罩，不显示次级护罩
            if (m_Crouching)
            {
                m_SecondaryOn = false;
                return;
            }

            // 蓝不够 -> 关
            if (m_Mana.Current <= manaStopThreshold)
            {
                m_SecondaryOn = false;
                return;
            }

            // 次级护罩只在**护盾为 0** 时出现；护盾一恢复就消失
            m_SecondaryOn = m_Health.Shield <= 0;
        }

        // ------------------------------------------------------------------ 伤害拦截

        /// <summary>返回 true = 这次伤害由护罩吃掉，不再扣血。</summary>
        private bool OnInterceptDamage(int amount)
        {
            if (m_InternalCall) return false;
            if (m_Health == null || m_Mana == null) return false;
            if (amount <= 0) return false;

            // 1) 蹲守：高级护罩
            if (m_Crouching) return AbsorbAdvanced(amount);

            // 2) 无护盾：次级护罩
            if (m_SecondaryOn) return AbsorbSecondary(amount);

            // 3) 有护盾、但这一下打穿了护盾 -> 溢出部分免除，改扣蓝
            if (m_Health.Shield > 0 && amount > m_Health.Shield)
                return AbsorbOverflow(amount);

            // 其它情况：正常受伤（DamageApplied 会触发冲击波）
            return false;
        }

        private bool AbsorbSecondary(int amount)
        {
            // ★ 无敌帧内：护罩照样把这一下吃掉（子弹被清掉、伤害不落地），
            //   但既不扣蓝也不闪 —— 需求："这段时间护罩仍然能与怪物子弹碰撞并将其清除"
            if (Time.time < m_ShellInvulnUntil) return true;

            float cost = amount * Mathf.Max(0f, secondaryManaPerDamage);

            if (m_Mana.Current < cost)
            {
                // 付不起 -> 护罩当场碎掉，这一下照常打到玩家身上
                m_SecondaryOn = false;

                return false;
            }

            m_Mana.TrySpend(cost);
            m_FlashFactor = 1f;

            // ★ 成功吃下一次伤害 -> 开 0.5s 无敌帧（下一次受击在这之前都不结算）
            m_ShellInvulnUntil = Time.time + Mathf.Max(0f, shellHitInvulnSeconds);

            if (m_Mana.Current <= manaStopThreshold) m_SecondaryOn = false;

            return true;
        }

        private bool AbsorbAdvanced(int amount)
        {
            // ★ 无敌帧内：护罩照样把这一下吃掉，但不扣护盾、不扣蓝、不闪
            if (Time.time < m_ShellInvulnUntil) return true;

            // 每次受击先扣护盾（不是每点）
            if (m_Health.Shield > 0)
            {
                m_InternalCall = true;
                m_Health.TakeDamage(Mathf.Max(1, advancedShieldPerHit));
                m_InternalCall = false;

                m_FlashFactor = 1f;

                // ★ 成功吃下一次伤害 -> 开 0.5s 无敌帧
                m_ShellInvulnUntil = Time.time + Mathf.Max(0f, shellHitInvulnSeconds);

                return true;
            }

            // 护盾空了 -> 按伤害点数扣蓝
            float cost = amount * Mathf.Max(0f, advancedManaPerDamage);

            if (m_Mana.Current < cost)
            {
                ExitCrouch("蓝不足");

                return false;
            }

            m_Mana.TrySpend(cost);
            m_FlashFactor = 1f;

            // ★ 成功吃下一次伤害 -> 开 0.5s 无敌帧
            m_ShellInvulnUntil = Time.time + Mathf.Max(0f, shellHitInvulnSeconds);

            if (m_Mana.Current <= manaStopThreshold) ExitCrouch("蓝量见底");

            return true;
        }

        private bool AbsorbOverflow(int amount)
        {
            int shield = m_Health.Shield;
            int overflow = Mathf.Max(0, amount - shield);

            // 先把护盾打光（TakeDamage(shield) 只会扣盾，remain = 0）
            m_InternalCall = true;
            m_Health.TakeDamage(shield);
            m_InternalCall = false;

            float cost = overflow * Mathf.Max(0f, secondaryManaPerDamage);

            if (m_Mana.Current >= cost)
            {
                m_Mana.TrySpend(cost);

                return true;
            }

            // 蓝不够付溢出部分 -> 付得起的先付，剩下的照常打进来
            float paid = m_Mana.Current;
            m_Mana.TrySpend(paid);


            return false;
        }

        // ------------------------------------------------------------------ 冲击波

        private void OnDamageApplied(int amount)
        {
            if (m_InternalCall) return;
            if (m_Health == null) return;

            // 任务书：只有"有护盾时受伤"才放冲击波
            if (m_Health.Shield <= 0) return;

            SpawnShockwave();
        }

        private void SpawnShockwave()
        {
            Vector3 center = SelfPos;

            // 1) 清掉范围内的怪物子弹
            MonsterBulletRenderer bullets = MonsterBulletRenderer.Instance;
            if (bullets != null)
                bullets.ClearArea(center, shockwaveRadius, 180f, Vector3.forward);

            // 2) 对范围内怪物造成伤害（每层 ×1.2，和回蓝同一条缩放）
            float scale = Mathf.Max(1f, DungeonBuffState.ManaStageScale);
            int damage = Mathf.Max(0, Mathf.RoundToInt(shockwaveDamage * scale));

            PuzzleMonster[] monsters = FindObjectsOfType<PuzzleMonster>();

            for (int i = 0; i < monsters.Length; i++)
            {
                PuzzleMonster m = monsters[i];
                if (m == null || m.DungeonIsDead) continue;

                Vector3 d = m.transform.position - center;
                d.y = 0f;

                if (d.sqrMagnitude > shockwaveRadius * shockwaveRadius) continue;

                m.DungeonTakeDamage(damage);
            }

            // 3) 表现：一颗白色的"爆炸球"（和怪物爆炸弹炸开时一样，只是染成白色）
            SpawnShockwaveBurst(center);
        }

        /// <summary>
        /// 冲击波的视觉：借怪物子弹渲染器放一颗**白色爆炸球** ——
        /// 和怪物爆炸弹炸开时是同一套东西（球体快速放大 + 淡出），只是颜色换成白色。
        /// ★ 这颗粒子 damage = 0、exploding 直接置位，只跑视觉，不会结算任何伤害。
        /// </summary>
        private void SpawnShockwaveBurst(Vector3 center)
        {
            MonsterBulletRenderer r = MonsterBulletRenderer.Instance;

            if (r == null)
            {
                var go = new GameObject("MonsterBulletRenderer");
                r = go.AddComponent<MonsterBulletRenderer>();
            }

            MonsterBulletRenderer.Body b = r.Fire(center + Vector3.up * 0.6f, Vector3.up, null);
            if (b == null) return;

            float baseRadius = Mathf.Max(0.15f, shockwaveRadius * 0.15f);

            b.damage          = 0;
            b.color           = new Color(1f, 1f, 1f, 1f);
            b.selfRadius      = baseRadius;
            b.alwaysVisible   = true;
            b.explodeSeconds  = 0.45f;
            b.explodeScaleMultiplier = Mathf.Max(1.5f, shockwaveRadius / baseRadius);
            b.explodeTimer    = 0f;
            b.alpha           = 1f;
            b.exploding       = true;
        }

        // ------------------------------------------------------------------ 护罩外观

        /// <summary>
        /// 护罩外观：一个有厚度的圆环（环带），不是内外两条线。
        /// 内半径 / 外半径直接用 Inspector 上那两个值 —— 换罩子（次级 / 高级）时重建网格。
        /// </summary>
        private void RefreshShellBand()
        {
            bool show = ShellActive;

            if (!show)
            {
                if (m_ShellBand != null && m_ShellBand.activeSelf) m_ShellBand.SetActive(false);
                return;
            }

            EnsureShellBand();

            float inner = Mathf.Max(0f, ShellInnerRadius);
            float outer = Mathf.Max(inner + 0.02f, ShellOuterRadius);

            if (Mathf.Abs(inner - m_BuiltInner) > 1e-4f || Mathf.Abs(outer - m_BuiltOuter) > 1e-4f)
                BuildShellBandMesh(inner, outer);

            m_ShellBand.SetActive(true);

            // 画在腰部高度：既不会被地板吃掉，也能看出"罩住整个角色"
            m_ShellBand.transform.position = SelfPos + Vector3.up * 0.5f;

            float flash = Mathf.Clamp01(m_FlashFactor);

            Color c = Color.Lerp(
                new Color(shellColor.r, shellColor.g, shellColor.b, shellFillAlpha),
                new Color(1f, 1f, 1f, Mathf.Min(1f, shellFillAlpha + 0.45f)),
                flash);

            if (m_BandMat != null)
            {
                if (m_BandMat.HasProperty("_Color")) m_BandMat.SetColor("_Color", c);
                if (m_BandMat.HasProperty("_BaseColor")) m_BandMat.SetColor("_BaseColor", c);
            }
        }

        private void EnsureShellBand()
        {
            if (m_ShellBand != null) return;

            m_ShellBand = new GameObject("护罩·圆环");
            m_ShellBand.transform.SetParent(transform, false);

            m_BandFilter = m_ShellBand.AddComponent<MeshFilter>();
            m_BandRenderer = m_ShellBand.AddComponent<MeshRenderer>();

            m_BandMesh = new Mesh { name = "GuardShellBand" };
            m_BandFilter.sharedMesh = m_BandMesh;

            m_ShellBand.transform.rotation = Quaternion.identity;

            m_BandMat = EchoRuntimeMaterials.AimOverlay(new Color(1f, 1f, 1f, shellFillAlpha));
            m_BandMat.SetInt("_ZWrite", 0);
            m_BandMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            m_BandRenderer.sharedMaterial = m_BandMat;
            m_BandRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_BandRenderer.receiveShadows = false;
        }

        /// <summary>生成环带网格（XZ 平面，双面）。</summary>
        private void BuildShellBandMesh(float inner, float outer)
        {
            int seg = Mathf.Clamp(shellSegments, 12, 180);

            var verts = new Vector3[seg * 2];
            var tris  = new int[seg * 12];   // 正反两面

            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                float cos = Mathf.Cos(a);
                float sin = Mathf.Sin(a);

                verts[i * 2]     = new Vector3(cos * inner, 0f, sin * inner);
                verts[i * 2 + 1] = new Vector3(cos * outer, 0f, sin * outer);
            }

            int t = 0;

            for (int i = 0; i < seg; i++)
            {
                int next = (i + 1) % seg;

                int i0 = i * 2;
                int i1 = i * 2 + 1;
                int n0 = next * 2;
                int n1 = next * 2 + 1;

                // 正面
                tris[t++] = i0; tris[t++] = n0; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = n0; tris[t++] = n1;

                // 反面（保证从任何角度、任何相机都看得见）
                tris[t++] = i1; tris[t++] = n0; tris[t++] = i0;
                tris[t++] = n1; tris[t++] = n0; tris[t++] = i1;
            }

            m_BandMesh.Clear();
            m_BandMesh.vertices = verts;
            m_BandMesh.triangles = tris;
            m_BandMesh.RecalculateBounds();

            m_BuiltInner = inner;
            m_BuiltOuter = outer;
        }

        private void OnDestroyMaterials()
        {
            if (m_BandMat != null) Destroy(m_BandMat);
            if (m_BandMesh != null) Destroy(m_BandMesh);
        }
    }
}