using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · 玩家技能】血蓝转换（第十三周）。
    ///
    /// ── 被动：生命未满时自动"以蓝换血" ────────────────────────────
    ///   · 每秒扣 40 蓝，回 1 血
    ///   · 蓝 ≤ 120 时停止
    ///   · ★ 如果本来满血（或蓝不够），等**扣了血 / 蓝回到 120 以上**之后，
    ///     还要**先等 1 秒**再开始回血（任务书原文）
    ///
    /// ── 被动：造成伤害回蓝 ─────────────────────────────────────
    ///   · 每累计造成「普通怪基础血量 × 层数缩放」的伤害，回 10 蓝
    ///   · 这 10 点**不吃**每层 ×1.2 的回蓝加成
    ///
    /// ── 主动：左 Alt（无 CD）────────────────────────────────────
    ///   · 扣 1 血，回 30 蓝
    ///   · 血量为 1 时不可使用
    ///
    /// ★ 扣血走 PlayerHealth.PayHealthDirect：无视护盾、无视无敌帧 ——
    ///   "自己付出的代价"不该被护盾挡住。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Player Blood Mana Skill")]
    public sealed class PlayerBloodManaSkill : MonoBehaviour
    {
        [Header("按键")]
        [Tooltip("主动：扣 1 血回 30 蓝（和闪避 / 血条蹦迪一样走左 Alt，四选一互不冲突）")]
        public KeyCode convertKey = KeyCode.LeftAlt;

        [Header("被动：以蓝换血")]
        [Tooltip("每隔多久回 1 血（秒）")]
        [Min(0.05f)] public float healInterval = 1f;

        [Tooltip("每回 1 血扣多少蓝")]
        [Min(0f)] public float healManaCost = 40f;

        [Tooltip("蓝量高于这个值才会自动回血")]
        [Min(0f)] public float healManaThreshold = 120f;

        [Tooltip("条件恢复后要等多久才开始回血（秒）——任务书要求 1 秒")]
        [Min(0f)] public float resumeDelay = 1f;

        [Header("主动：以血换蓝")]
        [Tooltip("扣多少血")]
        [Min(1)] public int convertHealthCost = 1;

        [Tooltip("回多少蓝")]
        [Min(0f)] public float convertManaGain = 30f;

        [Tooltip("血量低于等于这个值时不能用（任务书：血量为 1 时不可使用）")]
        [Min(0)] public int convertMinHealth = 1;

        [Header("被动：造成伤害回蓝")]
        [Tooltip("每累计造成「普通怪基础血量 × 层数缩放」这么多伤害，回这么多蓝。\n" +
                 "★ 这是固定值，不吃每层 ×1.2 的回蓝加成。")]
        [Min(0f)] public float dealtDamageManaGain = 10f;

        [Header("调试")]
        public bool debugLog = true;

        // ------------------------------------------------------------------ 运行时

        private PlayerHealth m_Health;
        private DungeonMana   m_Mana;

        private float m_Accum;

        /// <summary>被动「造成伤害回蓝」攒了多少伤害。</summary>
        private float m_DealtAccum;

        /// <summary>什么时候才允许重新开始被动回血（条件刚恢复时会推后 resumeDelay）。</summary>
        private float m_ReadyAt;

        /// <summary>上一帧被动条件是否成立，用来检测"刚恢复"。</summary>
        private bool m_WasActive;

        /// <summary>场上这一份实例（和「血条蹦迪」的 Instance 一个用法）。</summary>
        public static PlayerBloodManaSkill Instance { get; private set; }

        /// <summary>战前准备里是否选中了「血蓝转换」。</summary>
        public static bool IsSelected => DungeonPreparation.IsBloodMana;

        /// <summary>
        /// 选中本技能后确保玩家身上挂着这个组件。
        ///
        /// ★ 和「血条蹦迪」完全一样的装配方式（见 DungeonHealthDanceSkill.EnsureInstance）：
        ///   组件挂在**玩家自己**身上，由 DungeonPreparation.Configure 统一调一次，幂等。
        /// </summary>
        public static void EnsureInstance()
        {
            if (Instance != null) return;

            // ★ 没选这个技能就别往玩家身上加（四选一，不能默认一起带进游戏）
            if (!IsSelected) return;

            PlayerHealth h = FindObjectOfType<PlayerHealth>();
            if (h == null) return;

            var skill = h.GetComponent<PlayerBloodManaSkill>();
            if (skill == null) skill = h.gameObject.AddComponent<PlayerBloodManaSkill>();

            skill.enabled = true;
        }

        private void Awake()
        {
            Instance = this;
            m_Health = GetComponent<PlayerHealth>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>每次开新一局时重置计时（准备界面点「开始」时调用）。</summary>
        public void ResetRun()
        {
            m_Accum   = 0f;
            m_WasActive = false;
            m_ReadyAt = 0f;
            m_DealtAccum = 0f;
        }

        /// <summary>
        /// 玩家造成伤害后调一次（overkill 不算，由 PuzzleMonster.DungeonTakeDamage 统一发）。
        ///
        /// ★ 规则：每累计造成「普通怪基础血量 × 层数缩放」的伤害，回 10 蓝；
        ///   这个 10 是**固定值**，不吃每层 ×1.2 的回蓝加成（不能用 ManaStageScale 去乘）。
        /// </summary>
        public void NotifyDamageDealt(float amount)
        {
            if (!IsSelected || amount <= 0f) return;

            if (m_Mana == null) m_Mana = DungeonMana.Instance;
            if (m_Mana == null) return;

            m_DealtAccum += amount;

            float cost = Mathf.Max(1f,
                DungeonHealthDanceSkill.NormalMonsterBaseHealth * DungeonBuffState.StageScale);

            while (m_DealtAccum >= cost)
            {
                m_DealtAccum -= cost;
                m_Mana.Restore(Mathf.Max(0f, dealtDamageManaGain));
            }
        }

        private void Update()
        {
            if (!GameUI.IsDungeonMode) return;
            if (!GameUI.PlayerControllable) return;

            // ★ 没选中就完全空转（组件常驻，靠这里门控，和「血条蹦迪」一致）
            if (!IsSelected) return;

            ResolveRefs();

            if (m_Health == null || m_Mana == null) return;
            if (m_Health.IsDead) return;

            HandleActive();

            UpdatePassive();
        }

        private void ResolveRefs()
        {
            if (m_Health == null)
            {
                m_Health = GetComponent<PlayerHealth>();
                if (m_Health == null) m_Health = GetComponentInParent<PlayerHealth>();
                if (m_Health == null) m_Health = FindObjectOfType<PlayerHealth>();
            }

            if (m_Mana == null) m_Mana = DungeonMana.Instance;
        }

        // ------------------------------------------------------------------ 主动

        private void HandleActive()
        {
            if (!Input.GetKeyDown(convertKey)) return;

            if (m_Health.Current <= convertMinHealth)
            {
                return;
            }

            // ★ 蓝已经满了就别用：白白掉 1 血换不到任何蓝
            if (m_Mana.Current >= m_Mana.Max - 0.001f)
            {
                return;
            }

            m_Health.PayHealthDirect(Mathf.Max(1, convertHealthCost));
            m_Mana.Restore(Mathf.Max(0f, convertManaGain));

            if (debugLog)
            {
            }
        }

        // ------------------------------------------------------------------ 被动

        private void UpdatePassive()
        {
            bool conditionOk = m_Health.Current < m_Health.maxHealth
                            && m_Mana.Current > healManaThreshold;

            // ★ 条件由"不成立"变成"成立"：先等 resumeDelay 秒再开始（任务书要求）
            if (conditionOk && !m_WasActive)
                m_ReadyAt = Time.timeSinceLevelLoad + Mathf.Max(0f, resumeDelay);

            m_WasActive = conditionOk;

            if (!conditionOk || Time.timeSinceLevelLoad < m_ReadyAt)
            {
                m_Accum = 0f;
                return;
            }

            m_Accum += Time.deltaTime;

            float interval = Mathf.Max(0.05f, healInterval);

            while (m_Accum >= interval)
            {
                m_Accum -= interval;

                // 蓝不够就停下来（等蓝回上去再继续）
                if (m_Mana.Current <= healManaThreshold) { m_Accum = 0f; return; }
                if (m_Mana.Current < healManaCost)       { m_Accum = 0f; return; }
                if (m_Health.Current >= m_Health.maxHealth) { m_Accum = 0f; return; }

                m_Mana.TrySpend(healManaCost);
                m_Health.Heal(1);

                if (debugLog)
                {
                }
            }
        }
    }
}