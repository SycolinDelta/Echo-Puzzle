using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】已获得强化的显示：蓝条下面一小块文字。
    ///
    /// ── 显示什么 ────────────────────────────────────────────
    ///   · 每一条已获得的 buff 和它的层数，例如「高爆弹头 ×2」
    ///   · 最后一行是**当前实际数值**（含所有 buff 叠加后的结果）：
    ///       伤害 / 射速 / 蓝耗 / 击杀回蓝
    ///     数值全部来自 <see cref="DungeonWeapon"/> 的 Effective* 属性，
    ///     和真正开火时用的是同一套计算，所以**看到的就是打出来的**。
    ///   · 携带「闪避」时，数值行下面再补一行蓝色小字：突刺 伤害 / 蓝耗
    ///     （突刺是闪避的被动，不携带就整行不显示）。
    ///
    /// ── 为什么单独做一个组件 ────────────────────────────────
    ///   文档要求地牢模式的东西不要塞进探秘模式的脚本里。
    ///   DungeonManaHUD 只管蓝条，这里只管强化，互不干扰。
    ///
    /// ── 刷新策略 ────────────────────────────────────────────
    ///   强化列表：只在列表变化（<see cref="DungeonBuffState.Changed"/>）时重算一次文本。
    ///   最后一行的数值：每帧比一次「数值指纹」，伤害 / 射速 / 蓝耗 / 回蓝
    ///   任何一项变了就立刻重拼（蹲守、血条蹦迪、溢出射速转换都算变化）。
    ///   OnGUI 里只画缓存的字符串，不每帧拼字符串。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Buff HUD")]
    public sealed class DungeonBuffHUD : MonoBehaviour
    {
        [Header("位置（1080 高度基准的像素）")]
        [Tooltip("第一行文字的位置。在蓝条（y = 228，高 20）下面")]
        // ★ 需求：盾条移到血条下方后，这里也跟着下移一行（216 -> 278）
        public Vector2 origin = new Vector2(73f, 265f);

        [Tooltip("行间距")]
        [Min(10f)] public float lineHeight = 47f;

        [Header("字号")]
        [Min(8)] public int titleSize = 31;
        [Min(8)] public int lineSize  = 30;
        [Min(8)] public int statsSize = 29;

        [Header("颜色")]
        public Color titleColor = new Color(1f, 1f, 1f, 0.55f);
        public Color lineColor  = new Color(1f, 1f, 1f, 0.92f);
        public Color statsColor = new Color(0.72f, 0.86f, 1f, 0.85f);
        public Color emptyColor = new Color(1f, 1f, 1f, 0.35f);

        [Header("突刺行（只在携带「闪避」时显示）")]
        [Tooltip("突刺行相对数值行的下移量（1080 高度基准的像素）")]
        public float thrustLineOffset = 47f;

        [Tooltip("突刺行的字号")]
        [Min(8)] public int thrustSize = 29;

        [Tooltip("突刺行的颜色（蓝色小字）")]
        public Color thrustColor = new Color(0.72f, 0.86f, 1f, 0.85f);

        private const float RefHeight = 1080f;

        private DungeonBuffState m_State;
        private PlayerHealth m_Health;
        private bool m_Dirty = true;

        private readonly List<string> m_Lines = new List<string>(8);
        private string m_StatsLine = "";
        private string m_ThrustLine = "";

        // ★ 最后一行的"数值指纹"：只要任何一项变了就重拼一次文本。
        //   需求：这一行在数据每次变化时都要跟着更新（不能只吃 buff 事件）。
        private bool  m_SigValid;
        private float m_SigDamage;
        private float m_SigRawRate;
        private float m_SigRate;
        private float m_SigShotsPerSecond;
        private float m_SigManaCost;
        private float m_SigKillMana;

        // ★ 突刺行的指纹：突刺伤害 / 蓝耗 / 有没有携带闪避
        private bool  m_SigDodge;
        private float m_SigThrustDamage;
        private float m_SigThrustMana;

        private GUIStyle m_TitleStyle;
        private GUIStyle m_LineStyle;
        private GUIStyle m_StatsStyle;
        private GUIStyle m_ThrustStyle;

        private void MarkDirty() => m_Dirty = true;

        /// <summary>血量变化也要重算：血条蹦迪的伤害倍率是跟着当前血量走的。</summary>
        private void OnHealthChanged(int current, int max) => m_Dirty = true;

        private void OnDestroy()
        {
            if (m_State != null) m_State.Changed -= MarkDirty;
            if (m_Health != null) m_Health.HealthChanged -= OnHealthChanged;
        }

        private void Update()
        {
            // 状态对象可能比 HUD 晚建出来，懒绑定一次
            if (m_State == null)
            {
                m_State = DungeonBuffState.Instance;
                if (m_State != null) m_State.Changed += MarkDirty;
                m_Dirty = true;
            }

            // 玩家同理：拿到 PlayerHealth 后挂上血量变化事件
            if (m_Health == null)
            {
                m_Health = FindObjectOfType<PlayerHealth>();
                if (m_Health != null)
                {
                    m_Health.HealthChanged += OnHealthChanged;
                    m_Dirty = true;
                }
            }

            if (m_Dirty)
            {
                Rebuild();
                m_Dirty = false;
            }

            // ★ 每帧比一次数值指纹：伤害 / 射速 / 蓝耗 / 回蓝 任何一项变了就立刻重拼。
            //   这些值不只随 buff 变（蹲守的蓝耗×0.8、射速×1.5，血条蹦迪的血量倍率，
            //   甚至溢出射速转伤），光靠 Changed 事件会漏。
            RefreshStatsIfChanged();
        }

        /// <summary>
        /// 取插件的「效果显示名」（不含颜色前缀、不含数值）。
        ///
        /// ★ 用 def.effectName 拼出来，这样紫/橙同一个效果会显示成同一个名字，
        ///   汇总成「爆炸弹头 lv2」而不是「紫·爆炸弹头」+「橙·爆炸弹头」两行。
        /// </summary>
        private static string EffectDisplayName(DungeonBuffDef def)
        {
            if (def == null) return "?";

            if (!string.IsNullOrEmpty(def.effectName)) return def.effectName;

            // 兜底：没有 effectName 就用 effectId
            return string.IsNullOrEmpty(def.effectId) ? def.name : def.effectId;
        }

        /// <summary>把「id -> 层数」整理成一行行文本，并算出当前实际数值。</summary>
        private void Rebuild()
        {
            m_Lines.Clear();

            if (m_State != null)
            {
                // ★★ 只列「当前模板已装备的紫色 + 橙色插件」，按效果汇总、不看颜色 ★★
                //
                //   需求："左侧 buff 列表 hud 里不会再把所有 buff 都列出来，
                //         只会列出当前模板已经装备的紫色和橙色插件
                //         （注意模板是可以按 E 切换的），而且只看总数不看颜色，
                //         格式为「xxxx lvx」。
                //         比如：一个紫色爆炸弹头 + 一个橙色爆炸弹头 -> 「爆炸弹头 lv2」
                //         其他什么都不会写。"
                //
                //   ★ 按 effectId 汇总（跨颜色合并），层数 = 当前模板里该效果的个数。
                //   ★ 模板由 DungeonBuffState.ActiveTemplate 决定，按 E 切换后
                //     Recompute() 会触发 Changed，本 HUD 会自动重算。
                var seenEffects = new List<string>();

                int tmpl = m_State.ActiveTemplate;

                // 遍历当前模板的六个颜色槽，只关心紫 / 橙
                for (int c = 0; c < SlotRules.ColorCount; c++)
                {
                    var color = (PluginColor)c;

                    if (color != PluginColor.Purple && color != PluginColor.Orange) continue;

                    var list = m_State.SlotsOf(tmpl, color);
                    if (list == null) continue;

                    for (int i = 0; i < list.Count; i++)
                    {
                        BuffInstance inst = list[i];
                        if (inst == null || inst.def == null) continue;

                        // ★ EffectKeyOf 是静态方法，必须用类名调（不能走实例）
                        string key = DungeonBuffState.EffectKeyOf(inst.def);
                        if (string.IsNullOrEmpty(key)) continue;
                        if (seenEffects.Contains(key)) continue;

                        seenEffects.Add(key);

                        // ★ 等级 = 当前模板里这个效果的总个数（跨颜色相加）
                        int lv = m_State.EquippedEffectCount(tmpl, key);
                        if (lv <= 0) continue;

                        m_Lines.Add($"{EffectDisplayName(inst.def)} lv{lv}");
                    }
                }
            }

            // ---- 当前实际数值 ----
            RebuildStats(DungeonWeapon.Instance);
        }

        /// <summary>数值有变化才重拼最后一行（每帧调，比较开销可以忽略）。</summary>
        private void RefreshStatsIfChanged()
        {
            DungeonWeapon w = DungeonWeapon.Instance;

            if (w == null)
            {
                if (m_SigValid)
                {
                    m_SigValid    = false;
                    m_StatsLine   = "";
                    m_ThrustLine  = "";
                }
                return;
            }

            float damage = w.EffectiveDamage;
            float rawRate = w.RawFireRateMul;
            float rate = w.EffectiveFireRateMul;
            float sps = w.EffectiveShotsPerSecond;
            float mana = w.EffectiveManaCost;
            float kill = w.EffectiveKillMana;

            // ★ 突刺行：伤害 / 蓝耗，只在携带「闪避」时显示
            bool  dodge = DungeonPreparation.IsDodge;
            float thrustDamage = w.EffectiveThrustDamage;
            float thrustMana   = w.EffectiveThrustManaCost;

            if (m_SigValid
                && Mathf.Abs(damage - m_SigDamage) < 0.0005f
                && Mathf.Abs(rawRate - m_SigRawRate) < 0.0005f
                && Mathf.Abs(rate - m_SigRate) < 0.0005f
                && Mathf.Abs(sps - m_SigShotsPerSecond) < 0.005f
                && Mathf.Abs(mana - m_SigManaCost) < 0.0005f
                && Mathf.Abs(kill - m_SigKillMana) < 0.0005f
                && dodge == m_SigDodge
                && Mathf.Abs(thrustDamage - m_SigThrustDamage) < 0.0005f
                && Mathf.Abs(thrustMana - m_SigThrustMana) < 0.0005f)
            {
                return;
            }

            RebuildStats(w);
        }

        /// <summary>拼最后一行的文本，并把这次的数值记成指纹。</summary>
        private void RebuildStats(DungeonWeapon w)
        {
            if (w == null)
            {
                m_SigValid   = false;
                m_StatsLine  = "";
                m_ThrustLine = "";
                return;
            }

            // ★ 「蓝量」已从这行去掉：蓝条本身就在 HUD 上，重复显示没意义。
            //   所以这里也不再需要 DungeonMana 的引用。

            // ★ 射速同时显示「倍率」和「每秒几发」：
            //   只看发/秒会误以为没封顶（封顶是倍率 ×8 = 16 发/秒）。
            //   倍率达到 8 时标「封顶」。
            //   ★ 需求：只显示"到顶"，不再显示溢出多少、也不显示转化出的伤害/蓝耗。
            float rawRate = w.RawFireRateMul;
            bool  capped  = rawRate > DungeonWeapon.MaxFireRateMul + 0.001f;

            string rateText = capped
                ? $"×{w.EffectiveFireRateMul}(封顶) {w.EffectiveShotsPerSecond:F1}/秒"
                : $"×{rawRate:F2} {w.EffectiveShotsPerSecond:F1}/秒";

            m_StatsLine = $"伤害 {w.EffectiveDamage}　射速 {rateText}　" +
                          $"蓝耗 {w.EffectiveManaCost}　回蓝 {w.EffectiveKillMana}";

            // ★ 突刺行：携带「闪避」时才有，只写突刺的伤害和蓝耗
            bool dodge = DungeonPreparation.IsDodge;

            m_ThrustLine = dodge
                ? $"突刺 伤害 {w.EffectiveThrustDamage}　蓝耗 {w.EffectiveThrustManaCost}"
                : "";

            m_SigValid          = true;
            m_SigDamage         = w.EffectiveDamage;
            m_SigRawRate        = rawRate;
            m_SigRate           = w.EffectiveFireRateMul;
            m_SigShotsPerSecond = w.EffectiveShotsPerSecond;
            m_SigManaCost       = w.EffectiveManaCost;
            m_SigKillMana       = w.EffectiveKillMana;
            m_SigDodge          = dodge;
            m_SigThrustDamage   = w.EffectiveThrustDamage;
            m_SigThrustMana     = w.EffectiveThrustManaCost;
        }

        private void OnGUI()
        {
            // ★ 第十五周：'你赢了'界面只保留右上角（金币 + 层号）
            if (GameUI.Current == GameState.Won) return;
            if (DungeonModalUi.AnyOpen) return;      // 装配 / 商店 / 三选一打开时让路

            if (!GameUI.IsDungeonMode) return;
            if (!GameUI.GameplayInputActive && GameUI.Current != GameState.Playing) return;

            EnsureStyles();

            float scale = Screen.height / RefHeight;
            Matrix4x4 saved = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                                       new Vector3(scale, scale, 1f));

            float x = origin.x;
            float y = origin.y;

            GUI.Label(new Rect(x, y, 600f, lineHeight), "强化", m_TitleStyle);
            y += lineHeight;

            if (m_Lines.Count == 0)
            {
                GUI.Label(new Rect(x, y, 600f, lineHeight), "（还没有强化）", m_StatsStyle);
                y += lineHeight;
            }
            else
            {
                for (int i = 0; i < m_Lines.Count; i++)
                {
                    GUI.Label(new Rect(x, y, 600f, lineHeight), m_Lines[i], m_LineStyle);
                    y += lineHeight;
                }
            }

            if (!string.IsNullOrEmpty(m_StatsLine))
            {
                y += 4f;
                GUI.Label(new Rect(x, y, 900f, lineHeight), m_StatsLine, m_StatsStyle);

                // ★ 紧贴数值行下面那一行：蓝色小字，只写突刺的伤害 / 蓝耗
                if (!string.IsNullOrEmpty(m_ThrustLine))
                {
                    GUI.Label(new Rect(x, y + thrustLineOffset, 900f, lineHeight),
                              m_ThrustLine, m_ThrustStyle);
                }
            }

            GUI.matrix = saved;
        }

        private void EnsureStyles()
        {
            if (m_TitleStyle != null) return;

            Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");

            m_TitleStyle = new GUIStyle(GUI.skin.label)
            {
                font     = f,
                fontSize = Mathf.Max(8, titleSize),
            };
            m_TitleStyle.normal.textColor = titleColor;

            m_LineStyle = new GUIStyle(GUI.skin.label)
            {
                font     = f,
                fontSize = Mathf.Max(8, lineSize),
            };
            m_LineStyle.normal.textColor = lineColor;

            m_StatsStyle = new GUIStyle(GUI.skin.label)
            {
                font     = f,
                fontSize = Mathf.Max(8, statsSize),
            };
            m_StatsStyle.normal.textColor = statsColor;

            m_ThrustStyle = new GUIStyle(GUI.skin.label)
            {
                font     = f,
                fontSize = Mathf.Max(8, thrustSize),
            };
            m_ThrustStyle.normal.textColor = thrustColor;
        }
    }
}