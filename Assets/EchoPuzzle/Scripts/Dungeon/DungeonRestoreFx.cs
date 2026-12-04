using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】恢复特效：回血冒「红色加号」、回蓝冒「蓝色四角星」。
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 需求拆解
    ///   · 图形：小型红色加号 / 小型蓝色四角星
    ///   · 四角星 = 边长 2a 的正方形，以四个顶点为圆心挖掉半径 a 的 1/4 圆
    ///     （留下的就是四个尖角 + 四条内凹弧）
    ///   · 生命周期：0.1s 淡入 + 0.2s 维持 + 0.2s 淡出 = 0.5s
    ///   · 这 0.5s 里图形沿**玩家视角的水平上升方向**移动，速度 2 m/s
    ///     （不是世界 +y；是相机 up 压到水平面上的方向，
    ///     地牢俯视相机带 45° 水平偏转，这里会一起转）
    ///   · 初始位置：以玩家为中心、2×2 的水平正方形的**下半部分**
    ///     （屏幕上靠下的那一半 = 相机这一侧）；加号悬在 y = 4，四角星悬在 y = 5
    ///   · 不透明度 1；层级由绘制顺序决定：加号先画、四角星后画，
    ///     所以星星会盖住加号（见 EchoRestoreFx.shader 与两个 submesh）
    ///
    /// 触发
    ///   · 回血：每 1 点生命 -> 5 个加号
    ///   · 回蓝：每 8 点蓝 -> 1 个四角星，**每次至少 3 个**（不管回了多少）
    ///   · 每次触发最多 15 个图形，向下取整
    ///   · 同一次触发的第 1 个图形立刻出现，之后每隔 1/n 秒出一个（n = 本次总数）
    ///   · 不同触发的图形互不干扰（各自独立调度，可同时存在）
    ///   · 暂停（商店等 timeScale = 0）期间恢复的数值先攒着，回到游戏再一起播
    ///
    /// ★ 只在地牢模式创建 / 生效。
    /// ══════════════════════════════════════════════════════════════
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Echo Puzzle/Dungeon/Dungeon Restore Fx")]
    public sealed class DungeonRestoreFx : MonoBehaviour
    {
        public static DungeonRestoreFx Instance { get; private set; }

        // ---------------------------------------------------------------- 外观

        [Header("加号（回血）")]
        [Tooltip("加号的外半径 a（米）：整个加号宽 2a")]
        [Min(0.01f)] public float plusRadius = 0.24f;

        [Tooltip("加号笔画半宽（米）")]
        [Min(0.005f)] public float plusHalfThickness = 0.08f;

        [Tooltip("加号颜色（纯红）")]
        public Color plusColor = new Color(1f, 0f, 0f, 1f);

        [Header("四角星（回蓝）")]
        [Tooltip("四角星的 a（米）：正方形边长 2a，四个角点距中心 a")]
        [Min(0.01f)] public float starRadius = 0.36f;

        [Tooltip("四角星颜色来源：勾上则用玩家子弹光带的颜色（DungeonWeapon.bulletColor）")]
        public bool starUsesBulletColor = true;

        [Tooltip("不用子弹颜色时的兜底颜色")]
        public Color starColor = new Color(0.25f, 0.55f, 1f, 1f);

        [Tooltip("四角星颜色压暗量：R 减这个值")]
        [Range(0f, 1f)] public float starDarkenR = 0.15f;

        [Tooltip("四角星颜色压暗量：G 减这个值（比 R 多减一档，颜色更沉）")]
        [Range(0f, 1f)] public float starDarkenG = 0.25f;

        [Header("共同外观")]
        [Tooltip("不透明度（需求：1）")]
        [Range(0f, 1f)] public float figureAlpha = 1f;

        [Tooltip("每条弧线的采样数（只影响四角星的圆滑度）")]
        [Range(3, 24)] public int starArcSteps = 8;

        // ---------------------------------------------------------------- 运动 / 节奏

        [Header("生命周期")]
        [Min(0f)] public float fadeInSeconds  = 0.1f;
        [Min(0f)] public float holdSeconds    = 0.2f;
        [Min(0f)] public float fadeOutSeconds = 0.2f;

        [Header("上升")]
        [Tooltip("上升速度（米/秒），沿「相机朝向投到水平面」的方向")]
        [Min(0f)] public float riseSpeed = 2f;

        [Tooltip("出生区域边长（米）。图形只在这个正方形**靠相机的那一半**里随机")]
        [Min(0.1f)] public float spawnAreaSize = 2f;

        [Tooltip("加号的世界高度 y（米）：形状是平躺在水平面上的")]
        public float spawnHeight = 4f;

        [Tooltip("四角星的世界高度 y（米）：比加号高一层")]
        public float starHeight = 5f;

        [Header("数量")]
        [Tooltip("每恢复 1 点生命产生几个加号")]
        [Min(1)] public int plusPerHealth = 5;

        [Tooltip("每恢复多少蓝量产生一个四角星")]
        [Min(0.01f)] public float manaPerStar = 8f;

        [Tooltip("每次回蓝至少产生几颗四角星（不管回了多少蓝）")]
        [Min(1)] public int minStarsPerRestore = 3;

        [Tooltip("单次触发最多产生几个图形")]
        [Min(1)] public int maxPerBurst = 15;

        [Tooltip("场上最多同时存在几个图形（性能上限）")]
        [Min(16)] public int maxFigures = 256;

        // ---------------------------------------------------------------- 运行时

        private sealed class Figure
        {
            public bool    star;
            public Vector3 pos;
            public Vector3 dir;
            public Color   color;
            public float   age;
        }

        private sealed class Burst
        {
            public bool  star;
            public int   total;
            public int   spawned;
            public float time;
            public float interval;
        }

        private readonly List<Figure> m_Figures = new List<Figure>(64);
        private readonly List<Burst>  m_Bursts  = new List<Burst>(8);

        /// <summary>暂停期间攒下的恢复量（回到游戏时一起播）。</summary>
        private float m_PendingHealth;
        private float m_PendingMana;

        private bool m_WasPaused;

        private Transform m_Player;
        private Camera    m_Camera;

        private Mesh         m_Mesh;
        private MeshFilter   m_Filter;
        private MeshRenderer m_Renderer;
        private Material     m_Material;

        private Vector3[] m_Vertices;
        private Color[]   m_Colors;

        // ★ 索引分成两份、走两个 submesh：
        //   加号一定先画（submesh 0），四角星后画（submesh 1）。
        //   这样星星永远压在加号上面 —— 高度更高的那一层在后，符合直觉。
        private int[] m_TriPlus;
        private int[] m_TriStar;
        private Material[] m_Mats;

        /// <summary>四角星边界点（本地 2D，x = 横向、y = 上升方向），不含中心。</summary>
        private Vector2[] m_StarRing;

        private int StarPointCount => m_StarRing != null ? m_StarRing.Length : 4;

        // ---------------------------------------------------------------- 生命周期

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;

            BuildStarRing();
            BuildMeshObject();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;

            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Material != null) Destroy(m_Material);
            if (m_Filter != null) Destroy(m_Filter.gameObject);
        }

        // ---------------------------------------------------------------- 对外入口

        /// <summary>恢复生命值（实际恢复量）。</summary>
        public static void ReportHealth(float amount)
        {
            if (amount <= 0f) return;
            if (!GameUI.IsDungeonMode) return;

            DungeonRestoreFx fx = Ensure();
            if (fx == null) return;

            if (Time.timeScale <= 0.0001f)
            {
                fx.m_PendingHealth += amount;
                return;
            }

            int count = Mathf.Clamp(Mathf.FloorToInt(amount * fx.plusPerHealth), 0, fx.maxPerBurst);
            if (count > 0) fx.StartBurst(false, count);
        }

        /// <summary>恢复蓝量（实际恢复量）。</summary>
        public static void ReportMana(float amount)
        {
            if (amount <= 0f) return;
            if (!GameUI.IsDungeonMode) return;

            DungeonRestoreFx fx = Ensure();
            if (fx == null) return;

            if (Time.timeScale <= 0.0001f)
            {
                fx.m_PendingMana += amount;
                return;
            }

            int count = fx.StarCountFor(amount);
            if (count > 0) fx.StartBurst(true, count);
        }

        /// <summary>
        /// 这次回蓝要播几颗星。
        ///
        /// ★ 需求："每次回蓝时不管回了多少都至少播放 3 个四角星。"
        ///   → 先按每 8 点一颗算，再抬到至少 minStarsPerRestore 颗，
        ///     最后仍受单次上限 maxPerBurst 限制。
        /// </summary>
        private int StarCountFor(float amount)
        {
            int byAmount = Mathf.FloorToInt(amount / Mathf.Max(0.01f, manaPerStar));
            int count    = Mathf.Max(byAmount, minStarsPerRestore);
            return Mathf.Clamp(count, 1, maxPerBurst);
        }

        private static DungeonRestoreFx Ensure()
        {
            if (Instance != null) return Instance;

            var go = new GameObject("EchoPuzzle_DungeonRestoreFx");
            return go.AddComponent<DungeonRestoreFx>();
        }

        // ---------------------------------------------------------------- 每帧

        private void Update()
        {
            bool paused = Time.timeScale <= 0.0001f;

            // 暂停 -> 恢复：把攒下的恢复量一次性播出来
            if (m_WasPaused && !paused) FlushPending();
            m_WasPaused = paused;

            if (paused) return;

            float dt = Time.deltaTime;

            TickBursts(dt);

            for (int i = m_Figures.Count - 1; i >= 0; i--)
            {
                Figure f = m_Figures[i];

                f.age += dt;
                f.pos += f.dir * (riseSpeed * dt);

                if (f.age >= TotalLife) m_Figures.RemoveAt(i);
            }

            RebuildMesh();
        }

        private float TotalLife
            => Mathf.Max(0.01f, fadeInSeconds + holdSeconds + fadeOutSeconds);

        private void TickBursts(float dt)
        {
            for (int i = m_Bursts.Count - 1; i >= 0; i--)
            {
                Burst b = m_Bursts[i];

                b.time += dt;

                // 第 0 个在触发当帧立刻出现，之后每 1/n 秒一个
                while (b.spawned < b.total && b.time >= b.spawned * b.interval)
                {
                    SpawnFigure(b.star);
                    b.spawned++;
                }

                if (b.spawned >= b.total) m_Bursts.RemoveAt(i);
            }
        }

        private void FlushPending()
        {
            if (m_PendingHealth > 0f)
            {
                int count = Mathf.Clamp(Mathf.FloorToInt(m_PendingHealth * plusPerHealth),
                                        0, maxPerBurst);
                if (count > 0) StartBurst(false, count);
            }

            if (m_PendingMana > 0f)
            {
                // 暂停期间攒下的蓝量同样按"至少 3 颗星"处理
                int count = StarCountFor(m_PendingMana);
                if (count > 0) StartBurst(true, count);
            }

            m_PendingHealth = 0f;
            m_PendingMana   = 0f;
        }

        private void StartBurst(bool star, int count)
        {
            count = Mathf.Clamp(count, 1, maxPerBurst);

            m_Bursts.Add(new Burst
            {
                star     = star,
                total    = count,
                spawned  = 0,
                time     = 0f,
                interval = 1f / count,
            });
        }

        // ---------------------------------------------------------------- 生成 / 位置

        private void SpawnFigure(bool star)
        {
            if (m_Figures.Count >= Mathf.Max(16, maxFigures)) return;

            Vector3 forward = RiseDirection();
            Vector3 side    = Vector3.Cross(Vector3.up, forward);

            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            side.Normalize();

            Vector3 center = PlayerCenter(star);

            float half = Mathf.Max(0.05f, spawnAreaSize) * 0.5f;

            // ★ 只在下半部分（相机这一侧）：沿 forward 的偏移取 [-half, 0]
            float along  = Random.Range(-half, 0f);
            float across = Random.Range(-half, half);

            Vector3 pos = center + forward * along + side * across;
            pos.y = center.y;

            Color c = star ? StarColor() : plusColor;
            c.a = Mathf.Clamp01(figureAlpha);

            m_Figures.Add(new Figure
            {
                star  = star,
                pos   = pos,
                dir   = forward,
                color = c,
                age   = 0f,
            });
        }

        /// <summary>
        /// 屏幕上"向上"对应的水平方向。
        ///
        /// ★★ 地牢相机是正交俯视、俯仰 90° + 固定水平角 dungeonCameraYaw（默认 45°）★★
        ///   俯视时相机的 forward 是**正下方**，投影到水平面长度是 0 —— 拿它算方向会
        ///   退化成世界 +z，特效就会歪 45°，跟"画面上方"对不上。
        ///   这里改用相机的 **up**：无滚转时它一定垂直于屏幕右方向，
        ///   把它压到水平面就是"屏幕上往上"在地面里的方向，两种相机都成立
        ///   （俯视时正好等于 (sin yaw, 0, cos yaw)，与 PlayerController 里
        ///   算地牢移动前向的公式一致）。
        /// </summary>
        private Vector3 RiseDirection()
        {
            Camera cam = m_Camera != null ? m_Camera : (m_Camera = Camera.main);

            if (cam == null) return Vector3.forward;

            Vector3 f = cam.transform.up;
            f.y = 0f;

            // 极端情况兜底：相机被滚到 up 也竖直了，就退回 forward
            if (f.sqrMagnitude < 1e-6f)
            {
                f = cam.transform.forward;
                f.y = 0f;
            }

            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            return f.normalized;
        }

        /// <param name="star">true = 四角星（更高一层），false = 加号</param>
        private Vector3 PlayerCenter(bool star)
        {
            float height = star ? starHeight : spawnHeight;

            if (m_Player == null)
            {
                PlayerController pc = FindObjectOfType<PlayerController>();
                if (pc != null) m_Player = pc.transform;
            }

            if (m_Player == null)
                return new Vector3(transform.position.x, height, transform.position.z);

            Vector3 p = m_Player.position;
            p.y = height;
            return p;
        }

        /// <summary>
        /// 四角星颜色。
        ///
        /// ★ 需求："把四角星的颜色弄深一点：取子弹颜色后 R 和 G 各减 0.1。"
        ///   子弹色默认 (0.25, 0.55, 1) -> 四角星 (0.15, 0.45, 1)，更偏深蓝。
        ///   B 不动，所以它还是"同一色系，只是压暗了一档"。
        /// </summary>
        private Color StarColor()
        {
            Color c = (starUsesBulletColor && DungeonWeapon.Instance != null)
                    ? DungeonWeapon.Instance.bulletColor
                    : starColor;

            c.r = Mathf.Clamp01(c.r - starDarkenR);
            c.g = Mathf.Clamp01(c.g - starDarkenG);
            return c;
        }

        // ---------------------------------------------------------------- 网格

        /// <summary>
        /// 四角星边界：四条 1/4 圆弧，半径 a，圆心在正方形四个顶点。
        ///
        ///   以第一象限为例（正方形边长 2a、中心原点、右上角 (a,a)）：
        ///     点 = (a - a·sinθ, a - a·cosθ)，θ 从 0 到 90°
        ///     θ=0   -> (a, 0)   右侧尖角
        ///     θ=90° -> (0, a)   上侧尖角
        ///   其余三个象限旋转 90° / 180° / 270° 得到。
        /// </summary>
        private void BuildStarRing()
        {
            int steps = Mathf.Clamp(starArcSteps, 3, 24);
            float a = Mathf.Max(0.01f, starRadius);

            var list = new List<Vector2>(steps * 4);

            for (int q = 0; q < 4; q++)
            {
                float rot = q * Mathf.PI * 0.5f;
                float cos = Mathf.Cos(rot);
                float sin = Mathf.Sin(rot);

                for (int i = 0; i < steps; i++)
                {
                    float t = (float)i / steps * Mathf.PI * 0.5f;

                    float x = a - a * Mathf.Sin(t);
                    float y = a - a * Mathf.Cos(t);

                    list.Add(new Vector2(x * cos - y * sin, x * sin + y * cos));
                }
            }

            m_StarRing = list.ToArray();
        }

        private void BuildMeshObject()
        {
            int cap = Mathf.Max(16, maxFigures);
            int vPerFigure = StarPointCount + 1;

            m_Vertices  = new Vector3[cap * vPerFigure];
            m_Colors    = new Color[cap * vPerFigure];
            m_TriPlus   = new int[cap * 2 * 6];                 // 每个加号 = 2 个矩形 = 12 个索引
            m_TriStar   = new int[cap * StarPointCount * 3];    // 每个星 = 扇面 n 个三角形

            m_Mesh = new Mesh { name = "DungeonRestoreFxMesh" };
            m_Mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m_Mesh.MarkDynamic();

            var go = new GameObject("DungeonRestoreFxMesh");
            go.hideFlags = HideFlags.DontSave;

            m_Filter = go.AddComponent<MeshFilter>();
            m_Filter.sharedMesh = m_Mesh;

            m_Renderer = go.AddComponent<MeshRenderer>();
            m_Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Renderer.receiveShadows    = false;

            m_Material = LoadMaterial();

            // ★ 两个 submesh 用同一个材质：顶点色本身带颜色，
            //   拆两个只是为了让「加号先画、星星后画」这件事由绘制顺序保证。
            m_Mats = new[] { m_Material, m_Material };
            m_Renderer.sharedMaterials = m_Mats;
        }

        private Material LoadMaterial()
        {
            Material asset = Resources.Load<Material>("EchoRuntime/EchoRestoreFx");

            if (asset != null)
            {
                var m = new Material(asset) { hideFlags = HideFlags.DontSave };
                return m;
            }

            Shader sh = Shader.Find("EchoPuzzle/RestoreFx");
            if (sh == null)
            {
                Debug.LogWarning("[EchoPuzzle] 找不到 shader「EchoPuzzle/RestoreFx」，恢复特效不会显示。");
                return null;
            }

            var mat = new Material(sh) { hideFlags = HideFlags.DontSave };
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
            return mat;
        }

        private void RebuildMesh()
        {
            if (m_Mesh == null || m_Renderer == null || m_StarRing == null) return;

            int vCount = 0;
            int tPlus  = 0;
            int tStar  = 0;

            // ★ 第一遍：所有加号（submesh 0）
            for (int i = 0; i < m_Figures.Count; i++)
            {
                Figure f = m_Figures[i];
                if (f.star) continue;

                float alpha = AlphaOf(f.age);
                if (alpha <= 0.001f) continue;

                Color c = f.color;
                c.a *= alpha;

                BuildPlus(f, c, ref vCount, m_TriPlus, ref tPlus);
            }

            // ★ 第二遍：所有四角星（submesh 1，绘制顺序在后 -> 压住加号）
            for (int i = 0; i < m_Figures.Count; i++)
            {
                Figure f = m_Figures[i];
                if (!f.star) continue;

                float alpha = AlphaOf(f.age);
                if (alpha <= 0.001f) continue;

                Color c = f.color;
                c.a *= alpha;

                BuildStar(f, c, ref vCount, m_TriStar, ref tStar);
            }

            m_Mesh.Clear();

            if (vCount <= 0)
            {
                m_Renderer.enabled = false;
                return;
            }

            m_Renderer.enabled = true;

            m_Mesh.SetVertices(m_Vertices, 0, vCount);
            m_Mesh.SetColors(m_Colors, 0, vCount);

            m_Mesh.subMeshCount = 2;
            m_Mesh.SetTriangles(m_TriPlus, 0, tPlus, 0);
            m_Mesh.SetTriangles(m_TriStar, 0, tStar, 1);

            m_Mesh.RecalculateBounds();
        }

        private float AlphaOf(float age)
        {
            if (age < 0f) return 0f;

            if (age < fadeInSeconds)
                return fadeInSeconds <= 0.0001f ? 1f : Mathf.Clamp01(age / fadeInSeconds);

            if (age < fadeInSeconds + holdSeconds) return 1f;

            float outTime = fadeOutSeconds <= 0.0001f
                          ? 1f
                          : Mathf.Clamp01(1f - (age - fadeInSeconds - holdSeconds) / fadeOutSeconds);

            return outTime;
        }

        /// <summary>横向 / 上升方向两个基向量（形状平躺在水平面上）。</summary>
        private void BasisOf(Figure f, out Vector3 side, out Vector3 up)
        {
            up = f.dir;
            side = Vector3.Cross(Vector3.up, up);

            if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
            side.Normalize();
        }

        private void BuildStar(Figure f, Color c, ref int vCount, int[] tris, ref int tCount)
        {
            BasisOf(f, out Vector3 side, out Vector3 up);

            int n = m_StarRing.Length;
            int baseV = vCount;

            m_Vertices[vCount] = f.pos;
            m_Colors[vCount]   = c;
            vCount++;

            for (int i = 0; i < n; i++)
            {
                Vector2 p = m_StarRing[i];
                m_Vertices[vCount] = f.pos + side * p.x + up * p.y;
                m_Colors[vCount]   = c;
                vCount++;
            }

            for (int i = 0; i < n; i++)
            {
                int a = baseV + 1 + i;
                int b = baseV + 1 + ((i + 1) % n);

                tris[tCount++] = baseV;
                tris[tCount++] = a;
                tris[tCount++] = b;
            }
        }

        private void BuildPlus(Figure f, Color c, ref int vCount, int[] tris, ref int tCount)
        {
            BasisOf(f, out Vector3 side, out Vector3 up);

            float a = Mathf.Max(0.01f, plusRadius);
            float t = Mathf.Clamp(plusHalfThickness, 0.005f, a);

            // 两条矩形（横 + 竖）拼成加号；AddQuad 直接写绝对顶点索引
            AddQuad(f.pos, side, up, -a, -t, a, t, c, ref vCount, tris, ref tCount);
            AddQuad(f.pos, side, up, -t, -a, t, a, c, ref vCount, tris, ref tCount);
        }

        /// <summary>在 (side, up) 平面上铺一个矩形，顶点 / 索引都使用当前绝对编号。</summary>
        private void AddQuad(Vector3 center, Vector3 side, Vector3 up,
                             float x0, float y0, float x1, float y1,
                             Color c, ref int vCount, int[] tris, ref int tCount)
        {
            int baseV = vCount;

            m_Vertices[vCount] = center + side * x0 + up * y0;
            m_Colors[vCount++] = c;
            m_Vertices[vCount] = center + side * x1 + up * y0;
            m_Colors[vCount++] = c;
            m_Vertices[vCount] = center + side * x1 + up * y1;
            m_Colors[vCount++] = c;
            m_Vertices[vCount] = center + side * x0 + up * y1;
            m_Colors[vCount++] = c;

            tris[tCount++] = baseV;
            tris[tCount++] = baseV + 1;
            tris[tCount++] = baseV + 2;

            tris[tCount++] = baseV;
            tris[tCount++] = baseV + 2;
            tris[tCount++] = baseV + 3;
        }
    }
}
