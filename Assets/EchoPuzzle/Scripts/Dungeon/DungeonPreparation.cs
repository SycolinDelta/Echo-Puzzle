namespace EchoPuzzle.Dungeon
{
    /// <summary>战前准备里四选一的主动技能（都用左 Alt 释放）。</summary>
    public enum DungeonActiveSkill
    {
        Dodge,       // 闪避（原有）
        HealthDance, // 血条蹦迪
        Guard,       // 应急防护（第十三周）
        BloodMana,   // 血蓝转换（第十三周）
    }

    /// <summary>
    /// 【地牢模式】战前准备的配置（跨场景保留）。
    ///
    /// 生命 / 护盾交换：每 -3 生命换 +1 护盾（或反过来），护盾最多 ±2。
    /// 所以 生命 = 8 - 3×护盾变化，护盾 = 5 + 护盾变化。
    /// </summary>
    public static class DungeonPreparation
    {
        public const int BaseHealth  = 8;
        public const int BaseShield  = 5;
        public const int MaxShieldChange = 2;

        public static int HealthCap { get; private set; } = BaseHealth;
        public static int ShieldCap { get; private set; } = BaseShield;

        public static DungeonActiveSkill ActiveSkill { get; private set; } = DungeonActiveSkill.Dodge;

        public static bool IsHealthDance => ActiveSkill == DungeonActiveSkill.HealthDance;

        /// <summary>选中「闪避」——闪避的配套被动（突刺）也只在选中它时生效。</summary>
        public static bool IsDodge => ActiveSkill == DungeonActiveSkill.Dodge;

        /// <summary>选中「应急防护」——只有这时才给玩家挂那个组件。</summary>
        public static bool IsGuard => ActiveSkill == DungeonActiveSkill.Guard;

        /// <summary>选中「血蓝转换」——只有这时才给玩家挂那个组件。</summary>
        public static bool IsBloodMana => ActiveSkill == DungeonActiveSkill.BloodMana;

        /// <summary>准备界面点「开始」时调用：写入上限和技能。</summary>
        public static void Configure(int shieldDelta, DungeonActiveSkill skill)
        {
            int d = UnityEngine.Mathf.Clamp(shieldDelta, -MaxShieldChange, MaxShieldChange);

            HealthCap   = BaseHealth - 3 * d;
            ShieldCap   = BaseShield + d;
            ActiveSkill = skill;

            DungeonHealthDanceSkill.EnsureInstance();
            DungeonHealthDanceSkill.Instance?.ResetRun();

            // ★ 四个主动技一律"按选择往玩家身上挂组件"，装配方式统一，
            //   不再有谁走 bootstrap root 那条特殊路径。
            PlayerGuardSkill.EnsureInstance();
            PlayerBloodManaSkill.EnsureInstance();
            PlayerGuardSkill.Active?.ResetRun();
            PlayerBloodManaSkill.Instance?.ResetRun();
        }

        public static void ResetDefaults()
        {
            HealthCap   = BaseHealth;
            ShieldCap   = BaseShield;
            ActiveSkill = DungeonActiveSkill.Dodge;
        }
    }
}
