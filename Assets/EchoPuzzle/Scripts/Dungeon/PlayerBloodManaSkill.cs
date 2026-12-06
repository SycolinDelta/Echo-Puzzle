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
    /// ── 主动：X 键（无 CD）──────────────────────────────────────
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
        [Tooltip("主动：扣 1 血回 30 蓝（任务书原本是左 Alt，已改 X，左 Alt 留给闪避）")]
        public KeyCode convertKey = KeyCode.X;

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

        [Header("调试")]
        public bool debugLog = true;

        // ------------------------------------------------------------------ 运行时

        private PlayerHealth m_Health;
        private DungeonMana   m_Mana;

        private float m_Accum;

        /// <summary>什么时候才允许重新开始被动回血（条件刚恢复时会推后 resumeDelay）。</summary>
        private float m_ReadyAt;

        /// <summary>上一帧被动条件是否成立，用来检测"刚恢复"。</summary>
        private bool m_WasActive;

        private void Update()
        {
            if (!GameUI.IsDungeonMode) return;
            if (!GameUI.PlayerControllable) return;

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
                if (debugLog) Debug.Log("[血蓝转换] 血量过低，不能使用");
                return;
            }

            // ★ 蓝已经满了就别用：白白掉 1 血换不到任何蓝
            if (m_Mana.Current >= m_Mana.Max - 0.001f)
            {
                if (debugLog) Debug.Log("[血蓝转换] 蓝已满，无需转换");
                return;
            }

            m_Health.PayHealthDirect(Mathf.Max(1, convertHealthCost));
            m_Mana.Restore(Mathf.Max(0f, convertManaGain));

            if (debugLog)
            {
                Debug.Log($"[血蓝转换] -{convertHealthCost} 血 → +{convertManaGain:0} 蓝，" +
                          $"当前 生命 {m_Health.Current}/{m_Health.maxHealth}，蓝 {m_Mana.Current:0}");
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
                    Debug.Log($"[血蓝转换] -{healManaCost:0} 蓝 → +1 血，" +
                              $"当前 生命 {m_Health.Current}/{m_Health.maxHealth}，蓝 {m_Mana.Current:0}");
                }
            }
        }
    }
}