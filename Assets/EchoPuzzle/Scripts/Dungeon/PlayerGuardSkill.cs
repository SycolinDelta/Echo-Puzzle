using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · 玩家技能】应急防护（第十三周）。
    ///
    /// ── 被动：按"有没有护盾"走两套逻辑 ────────────────────────────
    ///   · **有护盾**：每次受伤 → 以玩家为中心 2 米冲击波
    ///        清掉范围内所有怪物子弹，并对怪物造成 4 点伤害（每层 ×1.2）
    ///        如果这一下的伤害大于护盾量：溢出部分**免除**，按每点扣 20 蓝
    ///   · **没有护盾**：自动展开「次级防护罩」
    ///        白色环，内径 1.0 / 外径 1.25 米，不与墙体碰撞
    ///        怪物子弹 / 爆炸波 / 地面伤害打进来由护罩吃掉，玩家不掉血
    ///        每 1 点伤害扣 20 蓝；蓝 ≤ 80 强制关闭
    ///        护盾一恢复，护罩立刻消失
    ///
    /// ── 主动：Z 键切换「蹲守姿态」（无 CD）────────────────────────
    ///   · 不可移动
    ///   · 展开「高级防护罩」：内径 2.0 / 外径 2.5 米，白色环，不与墙体碰撞
    ///        每次**受击**（一次伤害事件，不是每点）扣 1 点护盾
    ///        护盾扣完后，按伤害点数扣蓝（每点 5 蓝）
    ///        蓝 ≤ 80 强制退出蹲守
    ///   · 蹲守期间：武器蓝耗 ×0.8、射速 ×1.5
    ///
    /// ── 几个实现上的取舍 ──────────────────────────────────────
    ///   ★ 护罩**不做物理碰撞体**：只做"伤害重定向"。
    ///     所以它既不会挡玩家自己的子弹，也不会挡怪物走路（任务书要求）。
    ///   ★ 伤害重定向走 PlayerHealth.DamageIntercept（见 PlayerHealth 里的注释）。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Player Guard Skill")]
    public sealed class PlayerGuardSkill : MonoBehaviour
    {
        [Header("按键")]
        [Tooltip("蹲守姿态开关（任务书原本是左 Alt，但左 Alt 已被闪避占用，改用 Z）")]
        public KeyCode crouchKey = KeyCode.Z;

        [Header("次级防护罩（无护盾时自动开启）")]
        [Min(0.1f)] public float secondaryInner = 1f;
        [Min(0.2f)] public float secondaryOuter = 1.25f;

        [Tooltip("次级护罩：每 1 点伤害扣多少蓝")]
        [Min(0f)] public float secondaryManaPerDamage = 20f;

        [Header("高级防护罩（蹲守姿态）")]
        [Min(0.2f)] public float advancedInner = 2f;
        [Min(0.4f)] public float advancedOuter = 2.5f;

        [Tooltip("高级护罩：每次受击扣多少点护盾")]
        [Min(0)] public int advancedShieldPerHit = 1;

        [Tooltip("护盾扣完后，每 1 点伤害扣多少蓝")]
        [Min(0f)] public float advancedManaPerDamage = 5f;

        [Header("蹲守加成")]
        [Tooltip("蹲守时武器蓝耗倍率")]
        [Min(0.1f)] public float crouchManaCostMul = 0.8f;

        [Tooltip("蹲守时射速倍率（仍受 ×8 封顶）")]
        [Min(0.1f)] public float crouchFireRateMul = 1.5f;

        [Header("有护盾时受击的冲击波")]
        [Min(0.1f)] public float shockwaveRadius = 2f;
        [Min(0)] public int shockwaveDamage = 4;

        [Header("通用")]
        [Tooltip("蓝量低于等于这个值时强制关闭护罩 / 退出蹲守")]
        [Min(0f)] public float manaStopThreshold = 80f;

        [Header("外观")]
        public Color shellColor = new Color(1f, 1f, 1f, 0.9f);
        [Min(8)] public int shellSegments = 64;
        [Min(0.005f)] public float shellLineWidth = 0.03f;

        [Header("调试")]
        public bool debugLog = true;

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

        private LineRenderer m_SecondaryRing;
        private LineRenderer m_AdvancedRing;

        public bool IsCrouching   => m_Crouching;
        public bool IsSecondaryOn => m_SecondaryOn;

        // ------------------------------------------------------------------ 生命周期

        private void Awake()
        {
            m_Health = GetComponent<PlayerHealth>();
            if (m_Health == null) m_Health = GetComponentInParent<PlayerHealth>();

            m_Player = GetComponent<PlayerController>();
            if (m_Player == null) m_Player = GetComponentInParent<PlayerController>();

            EnsureHooked();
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
            if (!GameUI.IsDungeonMode) return;
            if (!GameUI.PlayerControllable) return;

            ResolveRefs();

            if (m_Health == null || m_Mana == null) return;
            if (m_Health.IsDead) return;

            HandleCrouchToggle();
            RefreshShellState();
            RefreshRings();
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
                if (debugLog) Debug.Log("[应急防护] 蓝不足，无法进入蹲守");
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

            if (debugLog)
            {
                Debug.Log($"[应急防护] 进入蹲守：蓝耗 ×{crouchManaCostMul}，射速 ×{crouchFireRateMul}");
            }
        }

        private void ExitCrouch(string reason)
        {
            if (!m_Crouching) return;

            m_Crouching = false;

            ClearCrouchStats();

            if (debugLog) Debug.Log($"[应急防护] 退出蹲守（{reason}）");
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
            float cost = amount * Mathf.Max(0f, secondaryManaPerDamage);

            if (m_Mana.Current < cost)
            {
                // 付不起 -> 护罩当场碎掉，这一下照常打到玩家身上
                m_SecondaryOn = false;

                if (debugLog) Debug.Log("[应急防护] 蓝不足，次级护罩破碎");

                return false;
            }

            m_Mana.TrySpend(cost);

            if (debugLog)
            {
                Debug.Log($"[应急防护] 次级护罩挡下 {amount} 点，扣蓝 {cost:0}，剩余蓝 {m_Mana.Current:0}");
            }

            if (m_Mana.Current <= manaStopThreshold) m_SecondaryOn = false;

            return true;
        }

        private bool AbsorbAdvanced(int amount)
        {
            // 每次受击先扣护盾（不是每点）
            if (m_Health.Shield > 0)
            {
                m_InternalCall = true;
                m_Health.TakeDamage(Mathf.Max(1, advancedShieldPerHit));
                m_InternalCall = false;

                if (debugLog)
                {
                    Debug.Log($"[应急防护] 高级护罩挡下 {amount} 点，扣护盾 {advancedShieldPerHit}，" +
                              $"剩余护盾 {m_Health.Shield}");
                }

                return true;
            }

            // 护盾空了 -> 按伤害点数扣蓝
            float cost = amount * Mathf.Max(0f, advancedManaPerDamage);

            if (m_Mana.Current < cost)
            {
                ExitCrouch("蓝不足");

                if (debugLog) Debug.Log("[应急防护] 蓝不足，高级护罩失效");

                return false;
            }

            m_Mana.TrySpend(cost);

            if (debugLog)
            {
                Debug.Log($"[应急防护] 高级护罩挡下 {amount} 点，扣蓝 {cost:0}，剩余蓝 {m_Mana.Current:0}");
            }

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

                if (debugLog)
                {
                    Debug.Log($"[应急防护] 溢出伤害 {overflow} 点已免除，扣蓝 {cost:0}");
                }

                return true;
            }

            // 蓝不够付溢出部分 -> 付得起的先付，剩下的照常打进来
            float paid = m_Mana.Current;
            m_Mana.TrySpend(paid);

            if (debugLog) Debug.Log($"[应急防护] 溢出伤害免除失败（蓝不足），仅扣蓝 {paid:0}");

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
            int cleared = 0;

            MonsterBulletRenderer bullets = MonsterBulletRenderer.Instance;
            if (bullets != null)
                cleared = bullets.ClearArea(center, shockwaveRadius, 180f, Vector3.forward);

            // 2) 对范围内怪物造成伤害（每层 ×1.2，和回蓝同一条缩放）
            float scale = Mathf.Max(1f, DungeonBuffState.ManaStageScale);
            int damage = Mathf.Max(0, Mathf.RoundToInt(shockwaveDamage * scale));

            int hit = 0;

            PuzzleMonster[] monsters = FindObjectsOfType<PuzzleMonster>();

            for (int i = 0; i < monsters.Length; i++)
            {
                PuzzleMonster m = monsters[i];
                if (m == null || m.DungeonIsDead) continue;

                Vector3 d = m.transform.position - center;
                d.y = 0f;

                if (d.sqrMagnitude > shockwaveRadius * shockwaveRadius) continue;

                m.DungeonTakeDamage(damage);
                hit++;
            }

            // 3) 表现：一圈白色环
            MonsterRingAnnulusFx.Spawn(
                center,
                new Color(1f, 1f, 1f, 1f),
                shockwaveRadius * 0.3f, shockwaveRadius * 1.6f,
                0.9f,
                shockwaveRadius * 1.6f / 0.18f,
                0.02f, 0.10f, 0.18f);

            if (debugLog)
            {
                Debug.Log($"[应急防护] 冲击波：清弹 {cleared} 发，命中 {hit} 只怪，每只 {damage} 伤害");
            }
        }

        // ------------------------------------------------------------------ 护罩外观

        private void RefreshRings()
        {
            bool showSecondary = m_SecondaryOn && !m_Crouching;
            bool showAdvanced  = m_Crouching;

            if (showSecondary)
            {
                if (m_SecondaryRing == null) m_SecondaryRing = CreateRing("护罩·次级");
                UpdateRing(m_SecondaryRing, secondaryOuter);
            }
            else if (m_SecondaryRing != null) m_SecondaryRing.enabled = false;

            if (showAdvanced)
            {
                if (m_AdvancedRing == null) m_AdvancedRing = CreateRing("护罩·高级");
                UpdateRing(m_AdvancedRing, advancedOuter);
            }
            else if (m_AdvancedRing != null) m_AdvancedRing.enabled = false;
        }

        private LineRenderer CreateRing(string ringName)
        {
            var go = new GameObject(ringName);
            go.transform.SetParent(transform, false);

            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace  = true;
            lr.loop           = true;
            lr.positionCount  = Mathf.Max(8, shellSegments);
            lr.widthMultiplier = Mathf.Max(0.005f, shellLineWidth);
            lr.material       = EchoRuntimeMaterials.AimOverlay(shellColor);
            lr.startColor     = shellColor;
            lr.endColor       = shellColor;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;

            return lr;
        }

        /// <summary>把圆环画在玩家脚下一点点的地面上。</summary>
        private void UpdateRing(LineRenderer lr, float outer)
        {
            lr.enabled = true;

            int n = Mathf.Max(8, lr.positionCount);
            float r = Mathf.Max(0.05f, outer);
            Vector3 c = SelfPos;

            // 画在腰部高度，既不会被地板吃掉，也能看出"罩住整个角色"
            float y = c.y + 0.5f;

            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                lr.SetPosition(i, new Vector3(c.x + Mathf.Cos(a) * r, y, c.z + Mathf.Sin(a) * r));
            }
        }

        private void OnDestroyMaterials()
        {
            if (m_SecondaryRing != null && m_SecondaryRing.material != null)
                Destroy(m_SecondaryRing.material);

            if (m_AdvancedRing != null && m_AdvancedRing.material != null)
                Destroy(m_AdvancedRing.material);
        }
    }
}