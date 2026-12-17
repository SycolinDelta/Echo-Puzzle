using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】怪物头顶的血条。
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 需求
    ///   · 显示在怪物"上方"—— 不是世界坐标的 +Y，而是**相机视角的上方**
    ///     （所以用屏幕空间画：把怪物位置投影到屏幕，再往上挪一段像素）
    ///   · 离镜头越远，血条**越短**
    ///   · 是一道槽：受伤后**从右侧开始**变空心
    ///   · 没有分隔符 / 格子 / 数字
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 实现
    ///   用 IMGUI 在 OnGUI 里画（和 HUD 一致，不占渲染管线的开销）。
    ///   每帧：
    ///     1) WorldToScreenPoint 拿到怪物在屏幕上的位置
    ///     2) 按"相机距离"算出血条长度（越远越短）
    ///     3) 在怪物屏幕位置的**上方**画一条槽 + 红色的血量部分
    ///
    ///   ★ 只在地牢模式、并且怪物还活着时显示。
    /// ══════════════════════════════════════════════════════════════
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Echo Puzzle/Dungeon/Monster Health Bar")]
    public sealed class MonsterHealthBar : MonoBehaviour
    {
        // ---------------------------------------------------------------- 外观

        [Header("尺寸")]
        [Tooltip("离相机最近时的血条长度（屏幕像素，按 1080 高换算）")]
        [Min(4f)] public float fullLengthPixels = 255f;

        [Tooltip("离相机最远时的血条长度（屏幕像素）。不会小于这个值")]
        [Min(2f)] public float minLengthPixels = 45f;

        [Tooltip("血条厚度（屏幕像素）")]
        [Min(1f)] public float thicknessPixels = 20f;

        [Tooltip("血条底边在怪物屏幕位置上方多少像素")]
        public float offsetPixels = 90f;

        [Header("距离缩放")]
        [Tooltip("相机距离 <= 这个值时血条最长")]
        [Min(0.1f)] public float nearDistance = 6f;

        [Tooltip("相机距离 >= 这个值时血条最短")]
        [Min(0.2f)] public float farDistance = 40f;

        [Header("颜色")]
        [Tooltip("血量部分的颜色（红色）")]
        public Color fillColor = new Color(0.95f, 0.15f, 0.18f, 1f);

        [Tooltip("空槽的背景色")]
        public Color emptyColor = new Color(0f, 0f, 0f, 0.55f);

        [Tooltip("外描边颜色")]
        public Color borderColor = new Color(1f, 1f, 1f, 0.35f);

        [Tooltip("描边宽度（像素）")]
        [Min(0f)] public float borderPixels = 1.5f;

        [Header("状态图标（右上角）")]
        [Tooltip("★ 图标颜色。需求：纯红色")] 
        public Color iconColor = new Color(1f, 0f, 0f, 1f);

        [Tooltip("状态图标离怪物屏幕位置右上角多远（像素，x 向右 / y 向上）")] 
        public Vector2 iconOffset = new Vector2(34f, 46f);

        [Header("模板标记（左上角）")]
        [Tooltip("模板标记的边长（屏幕像素）：蓝色手枪/红色短剑/黄色圆圈/绿色加号")]
        [Min(8f)] public float typeIconSize = 20f;

        [Tooltip("模板标记离怪物屏幕位置的偏移（像素，x 向右 / y 向上）")]
        public Vector2 typeIconOffset = new Vector2(34f, 46f);

        [Tooltip("★ 感叹号的高度（屏幕像素）。宽度按比例自动算")] 
        [Min(4f)] public float iconHeight = 18f;

        [Tooltip("★ 省略号的点直径（屏幕像素）")] 
        [Min(2f)] public float iconDotSize = 4f;

        [Header("大怪缩放")]
        [Tooltip("血条 / 图标整体缩放。0 = 按怪物身体半径自动算\n" +
                 "（bodyRadius 0.5 -> 1 倍，1.5 的 boss -> 约 1.73 倍）")]
        [Min(0f)] public float hudScaleOverride = 0f;

        [Header("Boss 固定血条")]
        [Tooltip("boss 的血条和类型图标固定在屏幕正上方，不跟着怪物位置走")]
        public bool bossFixedBar = true;

        [Tooltip("boss 血条长度 = 屏幕宽度 × 这个比例")]
        [Range(0.1f, 0.9f)] public float bossBarWidthRatio = 0.21f;

        [Tooltip("boss 血条中心的 y 像素（越小越靠上）")]
        [Min(0f)] public float bossBarTopPixels = 56f;

        [Tooltip("boss 血条整体不透明度（半透明用）")]
        [Range(0.05f, 1f)] public float bossBarAlpha = 0.5f;

        [Tooltip("boss 血条整场常亮，不再掉血才淡入、3 秒后淡出")]
        public bool bossBarAlwaysVisible = true;

        [Tooltip("★ boss 出场时，血条和左上角的类型图标一起淡入的时长（秒）")]
        [Min(0f)] public float bossBarFadeInSeconds = 0.6f;

        [Tooltip("boss 血条厚度（像素）")]
        [Min(2f)] public float bossBarThickness = 26f;

        [Tooltip("类型图标离血条左端的间隙（像素）")]
        [Min(0f)] public float bossIconGap = 16f;

        [Header("Boss 屏幕外指示")]
        [Tooltip("boss 跑到屏幕外时，在屏幕边缘画一个红色菱形指过去")]
        public bool bossOffscreenMarker = true;

        [Tooltip("菱形边长（像素，会再乘一次大怪缩放）")]
        [Min(6f)] public float bossOffscreenMarkerSize = 24f;

        [Tooltip("菱形中心离屏幕边缘的最小距离（像素）")]
        [Min(0f)] public float bossOffscreenMarkerMargin = 48f;

        [Header("显隐")]
        [Tooltip("血量变化后到开始淡出之前，保持完全可见的时长（秒）")]
        [Min(0f)] public float holdSeconds = 3f;

        [Tooltip("淡入时长（秒）")]
        [Min(0.01f)] public float fadeInSeconds = 0.5f;

        [Tooltip("淡出时长（秒）")]
        [Min(0.01f)] public float fadeOutSeconds = 0.5f;

        // ---------------------------------------------------------------- 运行时

        private PuzzleMonster m_Monster;

        /// <summary>地牢模式的怪物外壳（刷出停顿 / 开火蓄力状态都从它读）。</summary>
        private DungeonEnemy   m_Enemy;

        private Camera         m_Cam;

        /// <summary>模板标记读的技能组件（刷怪时和 DungeonEnemy 一起加上，所以这里懒加载）。</summary>
        private DungeonMonsterSkills m_Skills;

        /// <summary>
        /// 是不是 boss（它才把血条钉在屏幕正上方）。
        /// ★ 用 Component 而不是具体类型：曼陀罗是 DungeonBoss、祭师是 DungeonBossShaman，
        ///   两者都只被用来做"是不是 boss"的判定。
        /// </summary>
        private Component m_Boss;

        private Texture2D m_White;

        /// <summary>boss 出了屏幕时，画在屏幕边缘的红色菱形。</summary>
        private Texture2D m_Diamond;

        /// <summary>缓存玩家（屏幕外指示要拿它的屏幕点当方向起点）。</summary>
        private PlayerController m_PlayerRef;

        /// <summary>控场型的黄色圆圈标记用的环形贴图。</summary>
        private Texture2D m_Ring;

        // ---- 被动小图标（白色蒙版，画的时候用 GUI.color 染色）----
        private Texture2D m_Flame;      // 额外伤害：黄色火焰
        private Texture2D m_ArrowUp;    // 快速开火：蓝色朝上箭头
        private Texture2D m_TimesTwo;   // 双倍生命：绿色 ×2
        private Texture2D m_Disc;       // 伤害光环：红色实心圆
        private Texture2D m_Leaf;       // Mandala：绿色叶片

        // ★ 第十三周：两只 boss 的专属图标（普通怪不用）
        private Texture2D m_EightArrows;   // BossMandala：绿色八向箭头
        private Texture2D m_MeteorTrail;   // BossShaman：黄色尾焰 / 光晕
        private Texture2D m_MeteorCore;    // BossShaman：深褐色球体

        // ★ 第十四周：BossZulan —— 盾牌图标拆三层，依次叠画（银边 / 浅黑盾面 / 亮蓝记号）
        private Texture2D m_ShieldRim;     // BossZulan：银色外圈
        private Texture2D m_ShieldFace;    // BossZulan：浅黑盾面
        private Texture2D m_ShieldMark;    // BossZulan：亮蓝圆环 + 上下两根竖线

        // ---- 显隐状态 ----
        //
        //   平时 alpha = 0（不可见）；血量变化后从 0 淡入到 1，
        //   保持 holdSeconds 秒，再用 fadeOutSeconds 淡出到 0。
        private float m_Alpha;

        /// <summary>画血条时额外乘的透明度系数（boss 半透明用，普通怪恒为 1）。</summary>
        private float m_AlphaMul = 1f;

        /// <summary>boss 血条 / 类型图标的出场淡入系数（0..1）。</summary>
        private float m_BossFade = 1f;
        private bool  m_BossFadeStarted;

        /// <summary>画模板图标时乘的透明度（boss 淡入用，普通怪恒为 1）。</summary>
        private float m_MarkerAlpha = 1f;

        /// <summary>本次"可见窗口"开始淡出的时刻。0 = 还没开始。</summary>
        private float m_HoldUntil;
        private bool  m_VisibleWindow;

        /// <summary>上次已知的血量，用来检测"发生变化"。</summary>
        private float m_LastHealth = -1f;

        // ---------------------------------------------------------------- 生命周期

        private void Awake()
        {
            m_Monster = GetComponent<PuzzleMonster>();
            if (m_Monster == null) m_Monster = GetComponentInParent<PuzzleMonster>();

            // ★ 地牢模式的怪物外壳（刷出停顿 / 开火蓄力都从它读）
            //   探秘模式没有这个组件，m_Enemy 保持 null，图标不画。
            m_Enemy = GetComponent<DungeonEnemy>();
            if (m_Enemy == null) m_Enemy = GetComponentInParent<DungeonEnemy>();

            m_White = MakeWhite();
        }

        private void OnDestroy()
        {
            if (m_White != null) Destroy(m_White);
            if (m_Ring  != null) Destroy(m_Ring);

            if (m_Flame    != null) Destroy(m_Flame);
            if (m_ArrowUp  != null) Destroy(m_ArrowUp);
            if (m_TimesTwo != null) Destroy(m_TimesTwo);
            if (m_Disc     != null) Destroy(m_Disc);
            if (m_Leaf     != null) Destroy(m_Leaf);

            if (m_Diamond  != null) Destroy(m_Diamond);
        }

        // ---------------------------------------------------------------- 绘制


        private void Update()
        {
            if (!GameUI.IsDungeonMode) return;

            if (m_Monster == null) return;

            // ★ 懒加载：DungeonEnemy 是 MonsterWaveManager 在 SpawnMonster 里
            //   AddComponent 的，可能晚于 Awake，所以这里补一次。
            if (m_Enemy == null)
            {
                m_Enemy = GetComponent<DungeonEnemy>();
                if (m_Enemy == null) m_Enemy = GetComponentInParent<DungeonEnemy>();
            }

            // 技能组件同样是刷怪时才 AddComponent 的
            if (m_Skills == null) m_Skills = GetComponent<DungeonMonsterSkills>();

            // ★ boss 判定放到每帧这里做：boss 血条要走"常亮"，Update 里就得知道它是不是 boss
            if (m_Boss == null) m_Boss = GetComponent<DungeonBoss>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBoss>();
            // ★ 第十三周：哥布林祭师用的是另一个脚本，同样要算 boss
            if (m_Boss == null) m_Boss = GetComponent<DungeonBossShaman>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBossShaman>();
            // ★ 第十四周：巨像祖兰是第三个 boss 脚本，漏了它血条就不会钉在屏幕顶部
            if (m_Boss == null) m_Boss = GetComponent<DungeonBossZulan>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBossZulan>();

            float now = Time.unscaledTime;

            // ---- 1) 检测血量变化 -> 开启可见窗口 ----
            float cur = m_Monster.DungeonHealth;

            if (m_LastHealth < 0f)
            {
                // 第一次运行：记下初始值，不触发显示
                m_LastHealth = cur;
            }
            else if (cur != m_LastHealth)
            {
                m_LastHealth = cur;

                // 血变了（增加或减少都算）-> 重新开始"淡入 + 保持 + 淡出"
                m_VisibleWindow = true;
                m_HoldUntil     = now + Mathf.Max(0f, holdSeconds) + Mathf.Max(0.01f, fadeInSeconds);
            }

            // ---- 2) 推进 alpha ----
            //
            //   窗口内（淡入 + 保持）目标 = 1，之后目标 = 0。
            //   用 MoveTowards 按各自的时长线性趋近，
            //   自然就得到"0.5s 淡入 -> 3s 保持 -> 0.5s 淡出"。
            bool inWindow = m_VisibleWindow && now < m_HoldUntil;

            float target = inWindow ? 1f : 0f;

            float speed = target > m_Alpha
                ? 1f / Mathf.Max(0.01f, fadeInSeconds)
                : 1f / Mathf.Max(0.01f, fadeOutSeconds);

            m_Alpha = Mathf.MoveTowards(m_Alpha, target, speed * Time.unscaledDeltaTime);

            if (m_VisibleWindow && !inWindow)
                m_VisibleWindow = false;

            // ★ boss 血条常亮：但出场那一刻从 0 淡入，
            //   血条和左上角的类型图标一起淡，淡完再锁死在 1。
            if (m_Boss != null && bossFixedBar && bossBarAlwaysVisible)
            {
                if (!m_BossFadeStarted)
                {
                    m_BossFadeStarted = true;
                    m_BossFade        = 0f;
                }

                float fadeDur = Mathf.Max(0.01f, bossBarFadeInSeconds);
                m_BossFade = Mathf.MoveTowards(m_BossFade, 1f, Time.unscaledDeltaTime / fadeDur);

                m_Alpha = m_BossFade;
            }
        }

        private void OnGUI()
        {
            if (!GameUI.IsDungeonMode) return;
            if (m_Monster == null) return;

            // ★ 暂停 / 结算 / 首页时**不显示**
            if (GameUI.Current != GameState.Playing) return;

            // 死了 / 被隐藏 -> 血条和图标都不画
            if (m_Monster.DungeonIsDead) return;

            Hide h = m_Monster.GetComponent<Hide>();
            if (h != null && h.hiding != 0) return;

            if (m_Cam == null) m_Cam = Camera.main;
            if (m_Cam == null) return;

            // ★ boss 判定：只有 boss 才走"钉在屏幕正上方"那套
            if (m_Boss == null) m_Boss = GetComponent<DungeonBoss>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBoss>();
            if (m_Boss == null) m_Boss = GetComponent<DungeonBossShaman>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBossShaman>();
            if (m_Boss == null) m_Boss = GetComponent<DungeonBossZulan>();
            if (m_Boss == null) m_Boss = GetComponentInParent<DungeonBossZulan>();

            // ★ 大怪（boss）整体放大：血条长度 / 厚度 / 离头顶的距离 / 图标
            float hs = HudScale();

            float cx, cy, len, thick;
            Vector3 sp;

            if (m_Boss != null && bossFixedBar)
            {
                // ---- boss：血条固定在屏幕正上方，类型图标贴在血条左端外侧 ----
                len   = Mathf.Clamp(Screen.width * bossBarWidthRatio, 260f, 900f);
                thick = Mathf.Max(4f, bossBarThickness);
                cx    = Screen.width * 0.5f;
                cy    = Mathf.Max(0f, bossBarTopPixels) + thick * 0.5f;

                // 给状态图标 / 模板标记换算用的假屏幕坐标（换算后正好回到 cx / cy）
                sp = new Vector3(cx, Screen.height - cy, 1f);
            }
            else
            {
                // ---- 1) 怪物在屏幕上的位置 ----
                Vector3 monsterPos = m_Monster.transform.position;

                sp = m_Cam.WorldToScreenPoint(monsterPos);

                // 在相机后面 -> 不画
                if (sp.z <= 0f) return;

                // 屏幕外（留一点余量）-> 不画
                if (sp.x < -80f || sp.x > Screen.width  + 80f) return;
                if (sp.y < -80f || sp.y > Screen.height + 80f) return;

                // ---- 2) 按相机距离算缩放 ----
                float dist = Vector3.Distance(m_Cam.transform.position, monsterPos);

                float t = Mathf.InverseLerp(
                    Mathf.Max(0.1f, nearDistance),
                    Mathf.Max(nearDistance + 0.1f, farDistance),
                    dist);

                t = Mathf.Clamp01(t);

                // ★ 离镜头越远 -> 血条越短
                len   = Mathf.Lerp(fullLengthPixels, minLengthPixels, t) * hs;
                thick = Mathf.Lerp(thicknessPixels, Mathf.Max(1f, thicknessPixels * 0.45f), t) * hs;
                float offY = Mathf.Lerp(offsetPixels, Mathf.Max(6f, offsetPixels * 0.4f), t) * hs;

                // ---- 3) 屏幕上"相机视角的上方" ----
                //
                //   ★ 直接用屏幕像素往上挪，而不是用世界空间 +Y ——
                //     俯视时 +Y 投影到屏幕几乎不动，看不出"在怪物上方"。
                //     IMGUI 的 y 轴向下，所以往上 = y 减小。
                cx = sp.x;
                cy = (Screen.height - sp.y) - offY;
            }

            // ---- 4) 血条（只在 m_Alpha > 0 时画）----
            m_AlphaMul = (m_Boss != null && bossFixedBar)
                       ? Mathf.Clamp01(bossBarAlpha)
                       : 1f;

            if (m_Alpha > 0.001f)
                DrawBar(cx, cy, len, thick);

            bool fixedBoss = m_Boss != null && bossFixedBar;

            // ---- 5) ★ 状态图标（右上角）★ ----
            //
            //   需求：
            //     · 开火前 1 秒的蓄力 -> 纯红色小感叹号
            //     · 刚刷出的 1.5 秒   -> 纯红色小省略号（三个点）
            //
            //   ★ 图标**不受血条 alpha 影响**，也不吃距离缩放，
            //     永远清晰可见。
            if (!fixedBoss)
                DrawStateIcon(sp, hs);

            // ---- 6) ★ 模板标记 ★ ----
            //
            //   普通怪画在怪物左上角；boss 钉在血条左端外侧，跟着血条一起固定在屏幕上方。
            if (fixedBoss)
            {
                float size = Mathf.Max(8f, typeIconSize) * hs;

                // ★ 和血条一起淡入
                m_MarkerAlpha = bossBarAlwaysVisible ? m_BossFade : 1f;

                DrawTemplateMarkerAt(cx - len * 0.5f - Mathf.Max(0f, bossIconGap) - size * 0.5f,
                                     cy, size);
            }
            else
            {
                m_MarkerAlpha = 1f;
                DrawTemplateMarker(sp, hs);
            }

            // ---- 7) ★ boss 在屏幕外的边缘指示菱形 ★ ----
            if (fixedBoss && bossOffscreenMarker)
                DrawOffscreenMarker();
        }

        /// <summary>
        /// boss 完全在屏幕外时，在屏幕边缘画一个红色菱形：
        /// 菱形永远落在"玩家屏幕点 -> boss 屏幕点"这条直线上，
        /// 一个锐角尖端指 boss，另一头指玩家。
        /// </summary>
        private void DrawOffscreenMarker()
        {
            if (m_Cam == null || m_Monster == null) return;

            Vector3 sp = m_Cam.WorldToScreenPoint(m_Monster.transform.position);

            // IMGUI 的 y 轴向下
            float bx = sp.x;
            float by = Screen.height - sp.y;

            // 在相机背后：把点翻到对侧，方向才真的是"往身后"
            if (sp.z <= 0f)
            {
                bx = Screen.width  - bx;
                by = Screen.height - by;
            }

            bool onScreen = sp.z > 0f &&
                            bx >= 0f && bx <= Screen.width &&
                            by >= 0f && by <= Screen.height;

            if (onScreen) return;

            // ---- 方向：玩家屏幕点 -> boss 屏幕点 ----
            Vector2 from = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

            PlayerController player = m_PlayerRef;
            if (player == null) player = m_PlayerRef = FindObjectOfType<PlayerController>();

            if (player != null)
            {
                Vector3 pp = m_Cam.WorldToScreenPoint(player.transform.position + Vector3.up * 1f);
                if (pp.z > 0f)
                    from = new Vector2(pp.x, Screen.height - pp.y);
            }

            Vector2 dir = new Vector2(bx - from.x, by - from.y);
            if (dir.sqrMagnitude < 1e-4f) dir = Vector2.up;
            dir.Normalize();

            // ---- 位置：沿「玩家 -> boss」这条直线，打到内缩矩形的边界 ----
            float hs = HudScale();
            float s  = Mathf.Max(6f, bossOffscreenMarkerSize) * hs;

            // 菱形长对角线的一半 = 0.683 × 尺寸（30° 锐角），内缩按它算尖端才不会出画面
            float halfLong = s * 0.683f;

            float margin = Mathf.Max(0f, bossOffscreenMarkerMargin) + halfLong;

            // ★ 顶边多让一点：boss 血条固定在屏幕上方，
            //   菱形走到正上方时不能压在血条上。
            float topInset = Mathf.Max(margin,
                                       bossBarTopPixels + bossBarThickness * 0.5f + halfLong * 2f + 10f);

            Rect rect = new Rect(margin, topInset,
                                 Mathf.Max(1f, Screen.width  - margin * 2f),
                                 Mathf.Max(1f, Screen.height - margin - topInset));

            // ★ 以**玩家**为起点求交：菱形因此始终在玩家和 boss 的连线上。
            //   以前是从屏幕中心引一条同方向的平行线 —— 玩家不在正中时，
            //   菱形贴边的位置会和真正的连线错开，看起来像在忽快忽慢。
            float tx = Mathf.Abs(dir.x) > 1e-4f
                     ? ((dir.x > 0f ? rect.xMax : rect.xMin) - from.x) / dir.x
                     : float.MaxValue;

            float ty = Mathf.Abs(dir.y) > 1e-4f
                     ? ((dir.y > 0f ? rect.yMax : rect.yMin) - from.y) / dir.y
                     : float.MaxValue;

            Vector2 at = from + dir * Mathf.Max(0f, Mathf.Min(tx, ty));

            // ---- 画：贴图本身就是菱形，按屏幕角度转过去 ----
            if (m_Diamond == null) m_Diamond = MakeDiamond();

            float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

            // 长对角线 1.366 × 尺寸（边长和原来的 90° 菱形一样），
            // 短对角线按贴图比例跟着走，锐角 30°。
            float w = s * 1.366f;
            float h = w * (121f / 449f);

            Matrix4x4 oldMatrix = GUI.matrix;
            Color     oldColor  = GUI.color;

            GUIUtility.RotateAroundPivot(ang, at);

            GUI.color = new Color(1f, 0.12f, 0.12f, 0.5f * m_BossFade);
            GUI.DrawTexture(new Rect(at.x - w * 0.5f, at.y - h * 0.5f, w, h), m_Diamond);

            GUI.matrix = oldMatrix;
            GUI.color  = oldColor;
        }

        /// <summary>
        /// 整体缩放系数。
        /// ★ 默认按怪物身体半径自动算：0.5 的普通怪 = 1 倍，1.5 的 boss ≈ 1.73 倍
        ///   （开根号，避免 3 米 boss 的血条长到 700 多像素）。
        /// </summary>
        private float HudScale()
        {
            if (hudScaleOverride > 0f) return hudScaleOverride;

            float r = m_Monster != null ? m_Monster.bodyRadius : 0.5f;
            float s = Mathf.Sqrt(Mathf.Max(1f, r / 0.5f));

            return Mathf.Clamp(s, 1f, 2.6f);
        }

        /// <summary>
        /// 在怪物屏幕位置的**左上角**画模板标记：
        /// 蓝色手枪=输出型、红色短剑=近战型、黄色圆圈=控场型、绿色加号=支援型。
        /// </summary>
        private void DrawTemplateMarker(Vector3 screenPoint, float hs)
        {
            if (m_Skills == null) m_Skills = GetComponent<DungeonMonsterSkills>();
            if (m_Skills == null) return;

            float size = Mathf.Max(8f, typeIconSize) * hs;
            float cx = screenPoint.x - typeIconOffset.x * hs;
            float cy = (Screen.height - screenPoint.y) - typeIconOffset.y * hs;

            DrawTemplateMarkerAt(cx, cy, size);
        }

        /// <summary>
        /// 在指定的 IMGUI 坐标（y 轴向下）画模板标记。
        /// ★ boss 固定血条时直接把图标放在血条左端，不用再经过怪物屏幕坐标换算。
        /// </summary>
        private void DrawTemplateMarkerAt(float cx, float cy, float size)
        {
            if (m_Skills == null) m_Skills = GetComponent<DungeonMonsterSkills>();
            if (m_Skills == null) return;
            if (m_White == null) m_White = MakeWhite();

            Color prev = GUI.color;

            // ★★ boss 有专属图标，和普通怪那套模板图标分开 ★★
            //   曼陀罗 = 绿色八向箭头（从中心指向八个方向）
            //   祭师   = 黄色尾焰裹着深褐色球体的陨石（从右上往左下坠）
            //   祖兰   = 银边浅黑盾牌 + 亮蓝圆环 / 竖线
            if (m_Boss != null)
            {
                if (m_Boss is DungeonBossShaman)      DrawMeteorIcon(cx, cy, size);
                else if (m_Boss is DungeonBossZulan)  DrawShieldIcon(cx, cy, size);
                else                                  DrawEightArrowsIcon(cx, cy, size);

                GUI.color = prev;
                DrawPassiveIcons(cx, cy, size);
                return;
            }

            switch (m_Skills.Template)
            {
                case DungeonMonsterSkills.MonsterTemplate.Damage:
                    // 蓝色手枪：枪身 + 枪管 + 握把
                    GUI.color = new Color(0.25f, 0.55f, 1f, m_MarkerAlpha);
                    GUI.DrawTexture(new Rect(cx - size * 0.40f, cy - size * 0.10f,
                                             size * 0.55f, size * 0.24f), m_White);
                    GUI.DrawTexture(new Rect(cx + size * 0.10f, cy - size * 0.14f,
                                             size * 0.30f, size * 0.12f), m_White);
                    GUI.DrawTexture(new Rect(cx - size * 0.30f, cy + size * 0.12f,
                                             size * 0.18f, size * 0.30f), m_White);
                    break;

                case DungeonMonsterSkills.MonsterTemplate.Melee:
                    // 红色短剑：斜 45° 的剑身 + 横向护手
                    {
                        Matrix4x4 old = GUI.matrix;
                        GUI.matrix = Matrix4x4.TRS(new Vector3(cx, cy, 0f),
                                                   Quaternion.Euler(0f, 0f, -45f),
                                                   Vector3.one);
                        GUI.color = new Color(1f, 0.2f, 0.2f, m_MarkerAlpha);
                        GUI.DrawTexture(new Rect(-size * 0.06f, -size * 0.45f,
                                                 size * 0.12f, size * 0.70f), m_White);
                        GUI.DrawTexture(new Rect(-size * 0.25f, size * 0.20f,
                                                 size * 0.50f, size * 0.10f), m_White);
                        GUI.matrix = old;
                    }
                    break;

                case DungeonMonsterSkills.MonsterTemplate.Control:
                    // 黄色圆圈：环形贴图
                    if (m_Ring == null) m_Ring = MakeRing();
                    GUI.color = new Color(1f, 0.85f, 0.15f, m_MarkerAlpha);
                    GUI.DrawTexture(new Rect(cx - size * 0.5f, cy - size * 0.5f,
                                             size, size), m_Ring);
                    break;

                case DungeonMonsterSkills.MonsterTemplate.Support:
                    // 绿色加号：两条色块交叉
                    GUI.color = new Color(0.2f, 0.95f, 0.35f, m_MarkerAlpha);
                    GUI.DrawTexture(new Rect(cx - size * 0.09f, cy - size * 0.42f,
                                             size * 0.18f, size * 0.84f), m_White);
                    GUI.DrawTexture(new Rect(cx - size * 0.42f, cy - size * 0.09f,
                                             size * 0.84f, size * 0.18f), m_White);
                    break;

                case DungeonMonsterSkills.MonsterTemplate.Mandala:
                    // 绿色叶片（比其他类型图标再小一号）
                    if (m_Leaf == null) m_Leaf = MakeLeaf();
                    GUI.color = new Color(0.3f, 0.85f, 0.32f, m_MarkerAlpha);
                    float leaf = size * 0.6f;
                    GUI.DrawTexture(new Rect(cx - leaf * 0.5f, cy - leaf * 0.5f,
                                             leaf, leaf), m_Leaf);
                    break;
            }

            GUI.color = prev;

            // ★ 被动小图标：挂在模板图标正下方，按固定顺序竖排
            DrawPassiveIcons(cx, cy, size);
        }

        /// <summary>
        /// 曼陀罗的图标：绿色八向箭头 —— 八个箭头从中心指向八个方向。
        /// </summary>
        private void DrawEightArrowsIcon(float cx, float cy, float size)
        {
            if (m_EightArrows == null) m_EightArrows = MakeEightArrows();

            GUI.color = new Color(0.28f, 0.92f, 0.36f, m_MarkerAlpha);
            GUI.DrawTexture(new Rect(cx - size * 0.5f, cy - size * 0.5f, size, size),
                            m_EightArrows);
        }

        /// <summary>
        /// 祭师的图标：一颗陨石 —— 深褐色球体 + 裹着它的黄色流星轨迹，
        /// 尾巴朝右上，看起来就是"从右上往左下坠"。
        /// ★ 拆成两张蒙版分别染色：先画尾焰（黄），再画球体（深褐）压在上面。
        /// </summary>
        private void DrawMeteorIcon(float cx, float cy, float size)
        {
            if (m_MeteorTrail == null) m_MeteorTrail = MakeMeteorTrail();
            if (m_MeteorCore == null) m_MeteorCore = MakeMeteorCore();

            var r = new Rect(cx - size * 0.5f, cy - size * 0.5f, size, size);

            GUI.color = new Color(1f, 0.82f, 0.22f, m_MarkerAlpha);
            GUI.DrawTexture(r, m_MeteorTrail);

            GUI.color = new Color(0.34f, 0.19f, 0.09f, m_MarkerAlpha);
            GUI.DrawTexture(r, m_MeteorCore);
        }

        /// <summary>
        /// 祖兰的图标：一面盾牌 —— 银色外圈 + 浅黑盾面 + 亮蓝空心圆环，
        /// 圆环正上 / 正下各伸一根同宽竖线顶到银边内侧（不压银边）。
        /// ★ 只有浅黑 / 银 / 亮蓝三种纯色，不做任何渐变，所以拆成三层蒙版依次叠画。
        /// </summary>
        private void DrawShieldIcon(float cx, float cy, float size)
        {
            if (m_ShieldRim == null)  m_ShieldRim  = MakeShieldRim();
            if (m_ShieldFace == null) m_ShieldFace = MakeShieldFace();
            if (m_ShieldMark == null) m_ShieldMark = MakeShieldMark();

            var r = new Rect(cx - size * 0.5f, cy - size * 0.5f, size, size);

            GUI.color = new Color(0.788f, 0.804f, 0.831f, m_MarkerAlpha);
            GUI.DrawTexture(r, m_ShieldRim);

            GUI.color = new Color(0.106f, 0.110f, 0.118f, m_MarkerAlpha);
            GUI.DrawTexture(r, m_ShieldFace);

            GUI.color = new Color(0.122f, 0.620f, 1f, m_MarkerAlpha);
            GUI.DrawTexture(r, m_ShieldMark);
        }

        /// <summary>
        /// 被动小图标：额外伤害（黄火焰）→ 快速开火（蓝上箭头）→
        /// 双倍生命（绿 ×2）→ 伤害光环（红实心圆），从上到下，整体比模板图标小一号。
        /// </summary>
        private void DrawPassiveIcons(float cx, float cy, float typeSize)
        {
            if (m_Skills == null) return;

            var list = m_Skills.Passives;
            if (list == null || list.Count == 0) return;

            float p   = typeSize * 0.72f;
            float gap = p * 0.26f;

            // 从模板图标下沿再往下一个间距开始
            float y = cy + typeSize * 0.5f + gap + p * 0.5f;

            Color prev = GUI.color;

            if (list.Contains(DungeonMonsterSkills.PassiveId.ExtraDamage))
            {
                if (m_Flame == null) m_Flame = MakeFlame();
                GUI.color = new Color(1f, 0.78f, 0.18f, m_MarkerAlpha);
                GUI.DrawTexture(new Rect(cx - p * 0.5f, y - p * 0.5f, p, p), m_Flame);
                y += p + gap;
            }

            if (list.Contains(DungeonMonsterSkills.PassiveId.FastFire))
            {
                if (m_ArrowUp == null) m_ArrowUp = MakeArrowUp();
                GUI.color = new Color(0.28f, 0.6f, 1f, m_MarkerAlpha);
                GUI.DrawTexture(new Rect(cx - p * 0.5f, y - p * 0.5f, p, p), m_ArrowUp);
                y += p + gap;
            }

            if (list.Contains(DungeonMonsterSkills.PassiveId.DoubleHealth))
            {
                if (m_TimesTwo == null) m_TimesTwo = MakeTimesTwo();
                GUI.color = new Color(0.25f, 0.95f, 0.4f, m_MarkerAlpha);
                GUI.DrawTexture(new Rect(cx - p * 0.5f, y - p * 0.5f, p, p), m_TimesTwo);
                y += p + gap;
            }

            if (list.Contains(DungeonMonsterSkills.PassiveId.DamageAura))
            {
                if (m_Disc == null) m_Disc = MakeDisc();
                GUI.color = new Color(1f, 0.18f, 0.18f, m_MarkerAlpha);
                GUI.DrawTexture(new Rect(cx - p * 0.5f, y - p * 0.5f, p, p), m_Disc);
            }

            GUI.color = prev;
        }

        /// <summary>
        /// 在怪物屏幕位置的**右上角**画状态图标。
        ///
        /// 优先级：刷出停顿（省略号）> 开火蓄力（感叹号）。
        /// 两者理论上不会同时出现（刷出期间不开火），但留个保底。
        /// </summary>
        private void DrawStateIcon(Vector3 screenPoint, float hs)
        {
            if (m_Enemy == null) return;

            bool spawnPause = m_Enemy.IsSpawnInvulnerable;
            bool windup     = m_Enemy.IsFireWindup;

            if (!spawnPause && !windup) return;

            if (m_White == null) m_White = MakeWhite();

            // 怪物在屏幕上的位置 -> IMGUI 坐标（y 轴向下）
            float sx = screenPoint.x;
            float sy = Screen.height - screenPoint.y;

            // 右上角：x 往右、y 往上（IMGUI 里往上 = 减小）
            float cx = sx + iconOffset.x * hs;
            float cy = sy - iconOffset.y * hs;

            Color prev = GUI.color;
            GUI.color = iconColor;

            if (spawnPause)
                DrawEllipsis(cx, cy, hs);
            else
                DrawExclamation(cx, cy, hs);

            GUI.color = prev;
        }

        /// <summary>画一个纯红的感叹号（竖条 + 底下一个点）。</summary>
        private void DrawExclamation(float cx, float cy, float k)
        {
            float h    = Mathf.Max(4f, iconHeight) * k;
            float barW = Mathf.Max(2f, h * 0.20f);     // 竖条宽
            float gap  = Mathf.Max(2f, h * 0.16f);     // 竖条和点之间的间隙
            float dotS = Mathf.Max(2f, h * 0.22f);     // 点的边长

            // 整体竖直居中：总高 = 竖条 + 间隙 + 点
            float bodyH = h * 0.62f;
            float totalH = bodyH + gap + dotS;

            float topY = cy - totalH * 0.5f;

            // 竖条
            GUI.DrawTexture(new Rect(cx - barW * 0.5f, topY, barW, bodyH), m_White);

            // 下面的点
            GUI.DrawTexture(new Rect(cx - dotS * 0.5f, topY + bodyH + gap, dotS, dotS), m_White);
        }

        /// <summary>画一个纯红的省略号（三个并排的方块点）。</summary>
        private void DrawEllipsis(float cx, float cy, float k)
        {
            float d    = Mathf.Max(2f, iconDotSize) * k;
            float gap  = d * 0.9f;

            float totalW = d * 3f + gap * 2f;
            float startX = cx - totalW * 0.5f;

            float y = cy - d * 0.5f;

            for (int i = 0; i < 3; i++)
            {
                GUI.DrawTexture(new Rect(startX + i * (d + gap), y, d, d), m_White);
            }
        }

        /// <summary>画一条血条：外描边 + 空槽 + 左侧的红色血量。</summary>
        private void DrawBar(float cx, float cy, float len, float thick)
        {
            if (m_White == null) m_White = MakeWhite();

            float halfLen = len * 0.5f;

            float left = cx - halfLen;
            float top  = cy - thick * 0.5f;

            // ★ 整体透明度（平时 0 = 完全看不见；boss 再乘一层固定的半透明系数）
            float a = Mathf.Clamp01(m_Alpha) * m_AlphaMul;

            // ---- 外描边 ----
            if (borderPixels > 0f)
            {
                Color prev = GUI.color;

                Color bc = borderColor;
                bc.a *= a;
                GUI.color = bc;

                GUI.DrawTexture(new Rect(left - borderPixels,
                                         top  - borderPixels,
                                         len  + borderPixels * 2f,
                                         thick + borderPixels * 2f), m_White);

                GUI.color = prev;
            }

            // ---- 空槽 ----
            {
                Color prev = GUI.color;

                Color ec = emptyColor;
                ec.a *= a;
                GUI.color = ec;

                GUI.DrawTexture(new Rect(left, top, len, thick), m_White);

                GUI.color = prev;
            }

            // ---- 血量：从左侧开始，受伤后**从右侧**收 ----
            float ratio = m_Monster.DungeonHealth01;

            if (ratio > 0f)
            {
                Color prev = GUI.color;

                Color fc = fillColor;
                fc.a *= a;
                GUI.color = fc;

                GUI.DrawTexture(new Rect(left, top, len * ratio, thick), m_White);

                GUI.color = prev;
            }
        }

        // ---------------------------------------------------------------- 工具

        private static Texture2D MakeWhite()
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };

            tex.SetPixel(0, 0, Color.white);
            tex.Apply();

            return tex;
        }

        /// <summary>白色的空心圆环贴图，画的时候用 GUI.color 染成黄色。</summary>
        private static Texture2D MakeRing()
        {
            const int size = 32;
            const float outer = 15f;
            const float inner = 9f;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };

            Color[] px = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - (size - 1) * 0.5f;
                    float dy = y - (size - 1) * 0.5f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    float edge = Mathf.Clamp01(outer - d) * Mathf.Clamp01(d - inner);
                    px[y * size + x] = new Color(1f, 1f, 1f, edge);
                }
            }

            tex.SetPixels(px);
            tex.Apply();

            return tex;
        }

        /// <summary>白色实心菱形（尖端在上下左右），画的时候用 GUI.color 染红。</summary>
        private static Texture2D MakeDiamond()
        {
            // ★ 锐角 30°、钝角 150°：两条对角线之比 = 1 : tan(15°) ≈ 1 : 0.2679
            //   长对角线 448 px、短对角线 120 px，正好约 30°。
            //   边长和原来那颗 90° 菱形一样（0.707 × 尺寸），只是拉长压扁。
            const int W = 449;
            const int H = 121;

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };

            Color[] px = new Color[W * H];

            float halfW = (W - 1) * 0.5f;
            float halfH = (H - 1) * 0.5f;

            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    float nx = Mathf.Abs(x - halfW) / halfW;
                    float ny = Mathf.Abs(y - halfH) / halfH;

                    // |x|/a + |y|/b <= 1 就是菱形；边缘用一格做抗锯齿
                    float a = Mathf.Clamp01((1f - (nx + ny)) * halfH);

                    px[y * W + x] = new Color(1f, 1f, 1f, a);
                }
            }

            tex.SetPixels(px);
            tex.Apply();

            return tex;
        }

        // ---------------------------------------------------------------- 图形蒙版（被动小图标）
        /// <summary>画一张白色蒙版贴图；paint 负责把 alpha 涂成 1。</summary>
        private static Texture2D MakeMask(int size, System.Action<Color[], int> paint)
        {
            var px = new Color[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = new Color(1f, 1f, 1f, 0f);

            paint(px, size);

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };

            tex.SetPixels(px);
            tex.Apply();

            return tex;
        }

        /// <summary>把多边形内部填成实心。</summary>
        private static void FillPolygon(Color[] px, int size, Vector2[] poly)
        {
            for (int y = 0; y < size; y++)
            {
                float fy = (y + 0.5f) / size;

                for (int x = 0; x < size; x++)
                {
                    float fx = (x + 0.5f) / size;
                    if (!InsidePolygon(fx, fy, poly)) continue;

                    px[y * size + x] = new Color(1f, 1f, 1f, 1f);
                }
            }
        }

        private static bool InsidePolygon(float x, float y, Vector2[] poly)
        {
            bool inside = false;
            int n = poly.Length;

            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                Vector2 a = poly[j];
                Vector2 b = poly[i];

                if (((a.y > y) != (b.y > y)) &&
                    (x < (b.x - a.x) * (y - a.y) / (b.y - a.y) + a.x))
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>把一条折线按半宽 halfWidth 描粗。</summary>
        private static void StrokePolyline(Color[] px, int size, Vector2[] pts, float halfWidth)
        {
            for (int y = 0; y < size; y++)
            {
                float fy = (y + 0.5f) / size;

                for (int x = 0; x < size; x++)
                {
                    float fx = (x + 0.5f) / size;

                    for (int i = 0; i < pts.Length - 1; i++)
                    {
                        if (DistanceToSegment(fx, fy, pts[i], pts[i + 1]) > halfWidth) continue;

                        px[y * size + x] = new Color(1f, 1f, 1f, 1f);
                        break;
                    }
                }
            }
        }

        private static float DistanceToSegment(float x, float y, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float len2 = ab.sqrMagnitude;

            float t = len2 < 1e-8f
                    ? 0f
                    : Mathf.Clamp01(((x - a.x) * ab.x + (y - a.y) * ab.y) / len2);

            float dx = x - (a.x + ab.x * t);
            float dy = y - (a.y + ab.y * t);

            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>黄色火焰（额外伤害）。</summary>
        private static Texture2D MakeFlame()
        {
            Vector2[] poly =
            {
                new Vector2(0.50f, 0.98f),
                new Vector2(0.60f, 0.82f),
                new Vector2(0.72f, 0.72f),
                new Vector2(0.80f, 0.54f),
                new Vector2(0.78f, 0.32f),
                new Vector2(0.63f, 0.12f),
                new Vector2(0.46f, 0.08f),
                new Vector2(0.30f, 0.18f),
                new Vector2(0.22f, 0.38f),
                new Vector2(0.26f, 0.56f),
                new Vector2(0.38f, 0.66f),
                new Vector2(0.40f, 0.82f),
            };

            return MakeMask(64, (px, s) => FillPolygon(px, s, poly));
        }

        /// <summary>蓝色朝上箭头（快速开火）。</summary>
        private static Texture2D MakeArrowUp()
        {
            Vector2[] poly =
            {
                new Vector2(0.44f, 0.55f),
                new Vector2(0.44f, 0.10f),
                new Vector2(0.56f, 0.10f),
                new Vector2(0.56f, 0.55f),
                new Vector2(0.84f, 0.55f),
                new Vector2(0.50f, 0.98f),
                new Vector2(0.16f, 0.55f),
            };

            return MakeMask(64, (px, s) => FillPolygon(px, s, poly));
        }

        /// <summary>红色实心圆（伤害光环）。</summary>
        private static Texture2D MakeDisc()
        {
            return MakeMask(64, (px, s) =>
            {
                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float fx = (x + 0.5f) / s - 0.5f;
                        float fy = (y + 0.5f) / s - 0.5f;
                        if (fx * fx + fy * fy > 0.42f * 0.42f) continue;

                        px[y * s + x] = new Color(1f, 1f, 1f, 1f);
                    }
                }
            });
        }

        /// <summary>绿色「×2」（双倍生命）：乘号 + 数字 2，都是描出来的线条，不是字体。</summary>
        private static Texture2D MakeTimesTwo()
        {
            Vector2[] cross1 = { new Vector2(0.06f, 0.30f), new Vector2(0.34f, 0.76f) };
            Vector2[] cross2 = { new Vector2(0.34f, 0.30f), new Vector2(0.06f, 0.76f) };

            Vector2[] two =
            {
                new Vector2(0.42f, 0.66f),
                new Vector2(0.47f, 0.73f),
                new Vector2(0.57f, 0.75f),
                new Vector2(0.66f, 0.70f),
                new Vector2(0.70f, 0.58f),
                new Vector2(0.66f, 0.46f),
                new Vector2(0.46f, 0.29f),
                new Vector2(0.43f, 0.25f),
                new Vector2(0.74f, 0.25f),
            };

            return MakeMask(64, (px, s) =>
            {
                StrokePolyline(px, s, cross1, 0.032f);
                StrokePolyline(px, s, cross2, 0.032f);
                StrokePolyline(px, s, two,   0.030f);
            });
        }

        /// <summary>
        /// 绿色八向箭头（BossMandala）：八个箭头从中心指向八个方向。
        /// ★ 每根箭头 = 细长杆 + 三角头，绕中心每 45° 复制一次。
        /// </summary>
        private static Texture2D MakeEightArrows()
        {
            return MakeMask(64, (px, s) =>
            {
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI * 0.25f;

                    Vector2 dir  = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    Vector2 perp = new Vector2(-dir.y, dir.x);

                    Vector2 c = new Vector2(0.5f, 0.5f);

                    Vector2[] arrow =
                    {
                        c + dir * 0.09f + perp * 0.032f,   // 杆：靠中心
                        c + dir * 0.30f + perp * 0.032f,   // 杆：到箭头顶部
                        c + dir * 0.30f + perp * 0.085f,   // 箭头底（左）
                        c + dir * 0.48f,                   // 箭头尖
                        c + dir * 0.30f - perp * 0.085f,   // 箭头底（右）
                        c + dir * 0.30f - perp * 0.032f,
                        c + dir * 0.09f - perp * 0.032f,
                    };

                    FillPolygon(px, s, arrow);
                }
            });
        }

        /// <summary>
        /// 陨石的"轨迹"蒙版（BossShaman）：中心一团圆形光晕 + 朝右上拖出去的锥形尾焰。
        /// 画的时候染成黄色。
        ///
        /// ★ 只有两种颜色（黄 + 深褐），所以这里**不做任何透明度渐变**：
        ///   先按原来的几何算出覆盖度，再一刀切成 0 / 1 的硬边剪影。
        ///   64px 的蒙版缩小到 20px 显示时，硬边会被采样自动抹平，看着不毛躁。
        /// </summary>
        private static Texture2D MakeMeteorTrail()
        {
            return MakeMask(64, (px, s) =>
            {
                // 尾巴朝向：右上（屏幕上就是 45°）
                Vector2 tail = new Vector2(0.70710678f, 0.70710678f);

                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float fx = (x + 0.5f) / s - 0.5f;
                        float fy = (y + 0.5f) / s - 0.5f;

                        float r = Mathf.Sqrt(fx * fx + fy * fy);

                        // 1) 裹住球体的圆
                        bool inGlow = r <= 0.24f;

                        // 2) 锥形尾焰：从球心朝右上拖出一条逐渐收尖的尾巴
                        float along = fx * tail.x + fy * tail.y;
                        float lat   = Mathf.Abs(-fx * tail.y + fy * tail.x);

                        bool inCone = false;

                        if (along > 0f && along <= 0.62f)
                        {
                            float t = along / 0.62f;
                            float w = Mathf.Lerp(0.20f, 0.012f, t);

                            inCone = lat <= w;
                        }

                        if (!inGlow && !inCone) continue;

                        px[y * s + x] = new Color(1f, 1f, 1f, 1f);
                    }
                }
            });
        }

        /// <summary>
        /// 陨石的"球体"蒙版（BossShaman）：中心一颗实心圆，画的时候染成深褐色。
        /// ★ 半径 0.17 比尾巴的圆（0.22）小，所以外面会露出一圈黄色。
        /// ★ 同样不做渐变：边界一刀切，只留 alpha 0 / 1 两种值。
        /// </summary>
        private static Texture2D MakeMeteorCore()
        {
            return MakeMask(64, (px, s) =>
            {
                const float radius = 0.17f;

                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float fx = (x + 0.5f) / s - 0.5f;
                        float fy = (y + 0.5f) / s - 0.5f;
                        float r  = Mathf.Sqrt(fx * fx + fy * fy);

                        if (r > radius) continue;

                        px[y * s + x] = new Color(1f, 1f, 1f, 1f);
                    }
                }
            });
        }

        // ---------------------------------------------------------------- 祖兰的盾牌蒙版
        //
        //   设计尺寸按 512×512 量（和 Art\make_zulan_icon.ps1 同一套坐标），
        //   这里除以 512 换成 0~1 的蒙版坐标。
        //   注意蒙版坐标原点在左下、y 向上；设计稿 y 是向下的，所以取 1 - y/512。

        /// <summary>
        /// 盾牌轮廓（蒙版坐标，原点左下）。
        ///
        /// 上边缘是两段二次曲线，控制点压在弦的下方，因此两段弧都朝盾牌内侧凹，
        /// 在正上方收成一个尖角；左右两侧向下收拢，底部收到一个尖。
        /// kx / ky = 1 得到外轮廓；缩到 (0.865, 0.90) 就是银色边的内沿。
        /// </summary>
        private static Vector2[] BuildShieldPolygon(float kx, float ky)
        {
            var pts = new System.Collections.Generic.List<Vector2>();

            // 上边缘：左肩 (96,100) -> 尖角 (256,56) -> 右肩 (416,100)
            // 控制点 (176,140) / (336,140) 的 y 比弦还大（设计稿里更靠下）= 向盾内凹
            AddQuadCurve(pts, new Vector2(0.1875f, 0.8047f),
                              new Vector2(0.3438f, 0.7266f),
                              new Vector2(0.5000f, 0.8906f), 24);

            AddQuadCurve(pts, new Vector2(0.5000f, 0.8906f),
                              new Vector2(0.6563f, 0.7266f),
                              new Vector2(0.8125f, 0.8047f), 24);

            // 右侧：(416,100) -C(424,210)- C(356,378) -> 底部尖 (256,456)
            AddCubicCurve(pts, new Vector2(0.8125f, 0.8047f),
                               new Vector2(0.8281f, 0.5898f),
                               new Vector2(0.6953f, 0.2617f),
                               new Vector2(0.5000f, 0.1094f), 28);

            // 左侧镜像回到左肩
            AddCubicCurve(pts, new Vector2(0.5000f, 0.1094f),
                               new Vector2(0.3047f, 0.2617f),
                               new Vector2(0.1719f, 0.5898f),
                               new Vector2(0.1875f, 0.8047f), 28);

            if (Mathf.Approximately(kx, 1f) && Mathf.Approximately(ky, 1f))
                return pts.ToArray();

            var scaled = new Vector2[pts.Count];

            for (int i = 0; i < pts.Count; i++)
            {
                scaled[i] = new Vector2(0.5f + (pts[i].x - 0.5f) * kx,
                                        0.5f + (pts[i].y - 0.5f) * ky);
            }

            return scaled;
        }

        /// <summary>二次贝塞尔采样（跳过起点，避免和上一段末点重复）。</summary>
        private static void AddQuadCurve(System.Collections.Generic.List<Vector2> pts,
                                         Vector2 a, Vector2 c, Vector2 b, int steps)
        {
            int start = pts.Count > 0 ? 1 : 0;

            for (int i = start; i <= steps; i++)
            {
                float t = i / (float)steps;
                float u = 1f - t;

                pts.Add(a * (u * u) + c * (2f * u * t) + b * (t * t));
            }
        }

        /// <summary>三次贝塞尔采样（跳过起点）。</summary>
        private static void AddCubicCurve(System.Collections.Generic.List<Vector2> pts,
                                          Vector2 a, Vector2 c1, Vector2 c2, Vector2 b, int steps)
        {
            int start = pts.Count > 0 ? 1 : 0;

            for (int i = start; i <= steps; i++)
            {
                float t = i / (float)steps;
                float u = 1f - t;

                pts.Add(a * (u * u * u)
                      + c1 * (3f * u * u * t)
                      + c2 * (3f * u * t * t)
                      + b * (t * t * t));
            }
        }

        /// <summary>
        /// 给多边形填透明度：alpha = 0 就是"擦掉"。
        /// ★ 现有的 FillPolygon 只会把 alpha 写成 1，做银边需要能把内轮廓挖空，所以另开一个。
        /// </summary>
        private static void FillPolygonAlpha(Color[] px, int size, Vector2[] poly, float alpha)
        {
            for (int y = 0; y < size; y++)
            {
                float fy = (y + 0.5f) / size;

                for (int x = 0; x < size; x++)
                {
                    float fx = (x + 0.5f) / size;

                    if (!InsidePolygon(fx, fy, poly)) continue;

                    px[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
        }

        /// <summary>银色外圈：外轮廓填实，内轮廓挖空。</summary>
        private static Texture2D MakeShieldRim()
        {
            Vector2[] outer = BuildShieldPolygon(1f, 1f);
            Vector2[] inner = BuildShieldPolygon(0.865f, 0.90f);

            return MakeMask(128, (px, s) =>
            {
                FillPolygonAlpha(px, s, outer, 1f);
                FillPolygonAlpha(px, s, inner, 0f);
            });
        }

        /// <summary>浅黑盾面：内轮廓填实。</summary>
        private static Texture2D MakeShieldFace()
        {
            Vector2[] inner = BuildShieldPolygon(0.865f, 0.90f);

            return MakeMask(128, (px, s) => FillPolygonAlpha(px, s, inner, 1f));
        }

        /// <summary>
        /// 亮蓝记号：一个空心圆环 + 上下两根同宽竖线。
        /// 全部裁在盾面（内轮廓）之内，所以竖线顶到的地方就是银边内侧，不会压银边。
        /// </summary>
        private static Texture2D MakeShieldMark()
        {
            Vector2[] face = BuildShieldPolygon(0.865f, 0.90f);

            const float ringCx     = 0.5000f;   // 圆心 x = 256/512
            const float ringCy     = 0.5156f;   // 圆心 y = 1 - 248/512
            const float ringOuter  = 0.1445f;   // 外径 74/512
            const float ringInner  = 0.1016f;   // 内径 (74-2*22)/512

            const float barHalf    = 0.0215f;   // 竖线半宽 22/512 的一半
            const float barUpperLo = 0.6582f;   // 上竖线下端 y = 1 - (248-74+8)/512
            const float barUpperHi = 0.8516f;   // 上竖线上端 y = 1 - (100+8)/512
            const float barLowerLo = 0.1484f;   // 下竖线下端 y = 1 - (456-8)/512
            const float barLowerHi = 0.3711f;   // 下竖线上端 y = 1 - (248+74+8)/512

            return MakeMask(128, (px, s) =>
            {
                for (int y = 0; y < s; y++)
                {
                    float fy = (y + 0.5f) / s;

                    for (int x = 0; x < s; x++)
                    {
                        float fx = (x + 0.5f) / s;

                        // 记号一律不许出盾面
                        if (!InsidePolygon(fx, fy, face)) continue;

                        float dx = fx - ringCx;
                        float dy = fy - ringCy;
                        float d  = Mathf.Sqrt(dx * dx + dy * dy);

                        bool ring = d <= ringOuter && d >= ringInner;

                        bool bar  = Mathf.Abs(dx) <= barHalf
                                 && ((fy >= barUpperLo && fy <= barUpperHi)
                                  || (fy >= barLowerLo && fy <= barLowerHi));

                        if (!ring && !bar) continue;

                        px[y * s + x] = new Color(1f, 1f, 1f, 1f);
                    }
                }
            });
        }

        /// <summary>绿色叶片（Mandala）。</summary>
        private static Texture2D MakeLeaf()
        {
            var poly = new System.Collections.Generic.List<Vector2>();

            Vector2 a    = new Vector2(0.30f, 0.28f);
            Vector2 b    = new Vector2(0.86f, 0.84f);
            Vector2 axis = (b - a).normalized;
            Vector2 perp = new Vector2(-axis.y, axis.x);
            float   len  = (b - a).magnitude;

            const int steps = 18;
            const float halfW = 0.19f;

            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                Vector2 c = a + axis * (len * t);
                float w = halfW * Mathf.Pow(Mathf.Sin(t * Mathf.PI), 0.7f);
                poly.Add(c + perp * w);
            }

            for (int i = steps; i >= 0; i--)
            {
                float t = (float)i / steps;
                Vector2 c = a + axis * (len * t);
                float w = halfW * Mathf.Pow(Mathf.Sin(t * Mathf.PI), 0.7f);
                poly.Add(c - perp * w);
            }

            Vector2[] leaf = poly.ToArray();

            Vector2[] stem = { new Vector2(0.17f, 0.15f), new Vector2(0.30f, 0.28f) };

            return MakeMask(64, (px, s) =>
            {
                FillPolygon(px, s, leaf);
                StrokePolyline(px, s, stem, 0.022f);
            });
        }
    }
}