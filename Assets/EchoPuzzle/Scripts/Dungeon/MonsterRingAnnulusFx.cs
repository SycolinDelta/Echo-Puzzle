using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】怪物技能的"环带"特效（中空圆环，有内径和外径）。
    ///
    /// 和 <see cref="MonsterSkillRingFx"/> 的区别：
    ///   · 那个是**实心圆盘**，靠缩放长大；
    ///   · 这个是**环形带**（内径 / 外径都能单独设），并且内外径会一起往圆心收缩。
    ///
    /// ★ 独立物体、自己跑 Update，怪物死了也照常播完并自毁。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Monster Ring Annulus Fx")]
    public sealed class MonsterRingAnnulusFx : MonoBehaviour
    {
        [Header("外观")]
        [Tooltip("圆环细分数。越大越圆")]
        [Range(24, 192)] public int segments = 96;

        // ---------------------------------------------------------------- 运行时

        private float m_T0;
        private float m_FadeIn;
        private float m_Hold;
        private float m_FadeOut;

        private float m_Inner;
        private float m_Outer;
        private float m_ShrinkSpeed;
        private float m_MaxAlpha;

        private Color m_Color = Color.red;
        private Material m_Mat;
        private Mesh m_Mesh;

        private Vector3[] m_Verts;
        private int[]     m_Tris;

        private float TotalLife => Mathf.Max(0.01f, m_FadeIn + m_Hold + m_FadeOut);

        // ---------------------------------------------------------------- 生成

        /// <summary>
        /// 在 <paramref name="center"/> 的**地面**上播一圈环带。
        /// </summary>
        /// <param name="inner">起始内径（米）</param>
        /// <param name="outer">起始外径（米）</param>
        /// <param name="maxAlpha">最亮时的不透明度</param>
        /// <param name="shrinkSpeed">内外径向圆心收缩的速度（米/秒）</param>
        public static MonsterRingAnnulusFx Spawn(Vector3 center, Color color,
                                                float inner, float outer, float maxAlpha, float shrinkSpeed,
                                                float fadeIn, float hold, float fadeOut)
        {
            float groundY = 0.06f;
            Vector3 probe = center + Vector3.up * 6f;

            if (Physics.Raycast(probe, Vector3.down, out RaycastHit hit, 12f,
                                ~((1 << 2) | (1 << 4) | (1 << 5)),
                                QueryTriggerInteraction.Ignore))
            {
                groundY = hit.point.y + 0.05f;
            }

            var go = new GameObject("[怪物技能] 技能环带");
            go.hideFlags = HideFlags.DontSave;

            go.transform.position = new Vector3(center.x, groundY, center.z);
            go.transform.SetParent(null, true);

            var fx = go.AddComponent<MonsterRingAnnulusFx>();
            fx.Init(color, inner, outer, maxAlpha, shrinkSpeed, fadeIn, hold, fadeOut);

            return fx;
        }

        private void Init(Color color, float inner, float outer, float maxAlpha, float shrinkSpeed,
                          float fadeIn, float hold, float fadeOut)
        {
            m_Color       = color;
            m_Inner       = Mathf.Max(0f, inner);
            m_Outer       = Mathf.Max(m_Inner + 0.01f, outer);
            m_MaxAlpha    = Mathf.Clamp01(maxAlpha);
            m_ShrinkSpeed = Mathf.Max(0f, shrinkSpeed);
            m_FadeIn      = Mathf.Max(0f, fadeIn);
            m_Hold        = Mathf.Max(0f, hold);
            m_FadeOut     = Mathf.Max(0f, fadeOut);
            m_T0          = Time.timeSinceLevelLoad;

            BuildMesh();

            Hide hide = GetComponent<Hide>();
            if (hide == null) hide = gameObject.AddComponent<Hide>();
            hide.SetHiding(0);

            Apply(0f);
        }

        // ---------------------------------------------------------------- 网格

        private void BuildMesh()
        {
            m_Mesh = new Mesh { name = "MonsterRingAnnulus" };
            m_Mesh.MarkDynamic();

            var mf = gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = m_Mesh;

            var mr = gameObject.AddComponent<MeshRenderer>();

            m_Mat = EchoRuntimeMaterials.AimOverlay(m_Color);
            if (m_Mat != null)
            {
                m_Mat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
                m_Mat.SetInt("_ZWrite", 0);
                m_Mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

                mr.sharedMaterial = m_Mat;
            }

            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows    = false;
        }

        /// <summary>按当前内外径重建环带顶点（每帧一次，段数很小，开销可以忽略）。</summary>
        private void RebuildVerts(float inner, float outer)
        {
            if (m_Mesh == null) return;

            int n = Mathf.Clamp(segments, 24, 192);

            if (m_Verts == null || m_Verts.Length != (n + 1) * 2)
            {
                m_Verts = new Vector3[(n + 1) * 2];
                m_Tris  = new int[n * 6];

                for (int i = 0; i < n; i++)
                {
                    int a = i * 2;
                    int b = a + 1;
                    int c = a + 2;
                    int d = a + 3;

                    m_Tris[i * 6 + 0] = a;
                    m_Tris[i * 6 + 1] = c;
                    m_Tris[i * 6 + 2] = b;

                    m_Tris[i * 6 + 3] = b;
                    m_Tris[i * 6 + 4] = c;
                    m_Tris[i * 6 + 5] = d;
                }
            }

            for (int i = 0; i <= n; i++)
            {
                float ang = i * Mathf.PI * 2f / n;
                float cx  = Mathf.Cos(ang);
                float cz  = Mathf.Sin(ang);

                m_Verts[i * 2 + 0] = new Vector3(cx * inner, 0f, cz * inner);
                m_Verts[i * 2 + 1] = new Vector3(cx * outer, 0f, cz * outer);
            }

            m_Mesh.vertices  = m_Verts;
            m_Mesh.triangles = m_Tris;
            m_Mesh.RecalculateBounds();
        }

        // ---------------------------------------------------------------- 动画

        private void Update()
        {
            float t = Time.timeSinceLevelLoad - m_T0;

            Apply(t);

            if (t >= TotalLife) Destroy(gameObject);
        }

        private void Apply(float t)
        {
            // ---- 内外径同步向圆心收缩 ----
            float off   = m_ShrinkSpeed * t;
            float outer = Mathf.Max(0.01f, m_Outer - off);
            float inner = Mathf.Max(0f, m_Inner - off);

            if (inner >= outer) inner = Mathf.Max(0f, outer - 0.01f);
            RebuildVerts(inner, outer);

            if (m_Mat == null) return;

            // ---- 透明度：淡入 → 保持 → 淡出 ----
            float a;

            if (t < m_FadeIn && m_FadeIn > 0f)
                a = m_MaxAlpha * (t / m_FadeIn);
            else if (t < m_FadeIn + m_Hold)
                a = m_MaxAlpha;
            else
                a = m_MaxAlpha * Mathf.Clamp01(1f - (t - m_FadeIn - m_Hold) / Mathf.Max(0.0001f, m_FadeOut));

            Color c = m_Color;
            c.a = Mathf.Clamp01(a);

            m_Mat.SetColor("_Color", c);
            if (m_Mat.HasProperty("_BaseColor"))
                m_Mat.SetColor("_BaseColor", c);
        }

        private void OnDestroy()
        {
            if (m_Mat  != null) Destroy(m_Mat);
            if (m_Mesh != null) Destroy(m_Mesh);
        }
    }
}
