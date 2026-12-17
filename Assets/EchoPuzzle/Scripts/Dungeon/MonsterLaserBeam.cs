using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式 · 怪物技能】直线激光束（第十四周，给巨像祖兰用）。
    ///
    /// 项目里原来没有激光：子弹是球、地面是圈、技能墙是方块。
    /// 祖兰有两种激光（平行激光 / 五重旋转激光），所以单独做一个轻量组件：
    ///
    /// ── 两个阶段 ──────────────────────────────────────────────
    ///   · 蓄力（charge）：一条细红线，**不造成伤害**，给玩家反应时间
    ///   · 开火（fire）  ：光束变粗变亮，沿光束做**胶囊判定**，命中玩家就扣血
    ///
    /// ── 两个可选行为 ──────────────────────────────────────────
    ///   · 跟随（follow）：光束起点跟着某个物体走（比如 boss 自己）
    ///   · 旋转（rotateDegPerSecond）：光束随时间转动 —— 五重旋转激光就是靠它
    ///
    /// ★ 不做物理碰撞体：只用"点到线段距离"做数学判定，
    ///   这样既穿墙（原版激光就是横贯全场），也不会被地形挡住。
    /// </summary>
    [AddComponentMenu("Echo Puzzle/Dungeon/Monster Laser Beam")]
    public sealed class MonsterLaserBeam : MonoBehaviour
    {
        // ------------------------------------------------------------------ 参数

        private Vector3 m_Origin;
        private float   m_AngleDeg;
        private float   m_Length   = 40f;
        private float   m_Width    = 0.35f;
        private int     m_Damage   = 5;

        private float   m_ChargeSeconds;
        private float   m_FireSeconds;

        private Transform m_Follow;
        private float     m_RotateDegPerSecond;

        /// <summary>
        /// 旋转中心（可选）。给了它 + follow，方向就**每帧**按"中心 -> follow"重算，
        /// 而不是靠"角速度 × 时间"累加。
        /// ★ 为什么需要：激光的角度是 (sin, cos) 约定（角度变大 = 顺时针），
        ///   浮游炮绕 boss 是 (cos, sin) 约定（角度变大 = 逆时针），两套符号相反；
        ///   而且 boss 一旦移动，累加出来的角度和浮游炮的实际方位就可能对不上，
        ///   激光看起来就"位置错位"。按几何每帧重算就永远贴着浮游炮朝外。
        /// </summary>
        private Transform m_SpinCenter;

        private float m_TickInterval = 0.25f;

        /// <summary>
        /// 这道激光最多能命中同一个目标几次（0 = 不限）。
        /// ★ 旋转激光扫过玩家时如果每 0.25 秒都结算一次，伤害会高到不讲理，
        ///   所以默认每道激光只打 1 次。
        /// </summary>
        private int m_MaxDamageTicks;
        private int m_DamageTicks;

        private float m_Time;
        private float m_NextTick;

        private bool m_Firing;

        private LineRenderer m_Line;
        private Material     m_Mat;

        private static PlayerHealth s_Player;

        /// <summary>命中判定用的玩家半径（玩家的胶囊差不多这么粗）。</summary>
        private const float PlayerRadius = 0.45f;

        // ------------------------------------------------------------------ 生成

        /// <summary>
        /// 生成一道激光。
        /// </summary>
        /// <param name="origin">起点（世界坐标；follow 不为空时会被跟随物体的位置覆盖）</param>
        /// <param name="angleDeg">方向角（绕 Y 轴，0 = +Z，90 = +X）</param>
        /// <param name="length">长度（米）</param>
        /// <param name="width">光束宽度（米）</param>
        /// <param name="damage">每次结算的伤害</param>
        /// <param name="chargeSeconds">蓄力时间；0 = 直接开火</param>
        /// <param name="fireSeconds">开火持续时间</param>
        /// <param name="follow">起点跟随的物体（通常传 boss 的 transform）</param>
        /// <param name="rotateDegPerSecond">旋转速度（度/秒），0 = 不动</param>
        public static MonsterLaserBeam Spawn(Vector3 origin, float angleDeg,
                                             float length, float width, int damage,
                                             float chargeSeconds, float fireSeconds,
                                             Transform follow = null,
                                             float rotateDegPerSecond = 0f,
                                             Color color = default(Color),
                                             int maxDamageTicks = 1,
                                             Transform spinCenter = null)
        {
            var go = new GameObject("[怪物技能] 激光");

            MonsterLaserBeam beam = go.AddComponent<MonsterLaserBeam>();

            beam.m_Origin  = origin;
            beam.m_AngleDeg = angleDeg;
            beam.m_Length  = Mathf.Max(1f, length);
            beam.m_Width   = Mathf.Max(0.05f, width);
            beam.m_Damage  = Mathf.Max(1, damage);
            beam.m_ChargeSeconds = Mathf.Max(0f, chargeSeconds);
            beam.m_FireSeconds   = Mathf.Max(0.05f, fireSeconds);
            beam.m_Follow  = follow;
            beam.m_RotateDegPerSecond = rotateDegPerSecond;
            beam.m_MaxDamageTicks = Mathf.Max(0, maxDamageTicks);
            beam.m_SpinCenter = spinCenter;

            beam.BuildLine(color);
            beam.ApplyOrigin();

            return beam;
        }

        private void BuildLine(Color color)
        {
            if (color.a <= 0.001f)
                color = new Color(1f, 0.35f, 0.35f, 1f);

            m_Line = gameObject.AddComponent<LineRenderer>();
            m_Line.useWorldSpace   = true;
            m_Line.positionCount   = 2;
            m_Line.widthMultiplier = m_Width;
            m_Line.numCapVertices  = 4;

            m_Mat = EchoRuntimeMaterials.AimOverlay(color);
            m_Line.material = m_Mat;

            m_Line.startColor = color;
            m_Line.endColor   = color;

            m_Line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Line.receiveShadows    = false;
        }

        // ------------------------------------------------------------------ 主循环

        private void Update()
        {
            float dt = Time.deltaTime;
            m_Time += dt;

            ApplyOrigin();

            // 方向：
            //   · 给了"旋转中心 + 跟随物" -> 每帧按几何重算（永远对准，绝不漂）
            //   · 否则按角速度累加（原地旋转的那种激光）
            if (m_Follow != null && m_SpinCenter != null)
            {
                AimFromSpinCenter();
            }
            else if (m_Follow != null || m_RotateDegPerSecond != 0f)
            {
                m_AngleDeg += m_RotateDegPerSecond * dt;
            }

            bool firing = m_Time >= m_ChargeSeconds;

            if (firing && !m_Firing)
            {
                m_Firing = true;
                m_NextTick = 0f;      // 第一帧立刻结算一次
            }

            UpdateLine(firing);

            if (firing && m_Time < m_ChargeSeconds + m_FireSeconds)
                TickDamage(dt);

            if (m_Time >= m_ChargeSeconds + m_FireSeconds)
                Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (m_Mat != null) Destroy(m_Mat);
        }

        /// <summary>跟随物体时，起点每帧跟着它走。</summary>
        private void ApplyOrigin()
        {
            if (m_Follow != null)
                m_Origin = m_Follow.position;
        }

        private void UpdateLine(bool firing)
        {
            Vector3 dir = Dir();

            Vector3 start = m_Origin + dir * 0.3f;
            Vector3 end   = m_Origin + dir * m_Length;

            m_Line.SetPosition(0, start);
            m_Line.SetPosition(1, end);

            // 蓄力：细、纯红不透明（预警轨迹）；开火：粗、亮，并且在 m_FireSeconds 内渐渐淡出
            float w = firing ? m_Width : Mathf.Max(0.02f, m_Width * 0.18f);
            m_Line.widthMultiplier = w;

            Color c;

            if (firing)
            {
                // ★ 开火阶段淡出：刚打出去不透明（纯红、alpha 1），到 FireSeconds 末尾 alpha 归 0
                float t = Mathf.Clamp01((m_Time - m_ChargeSeconds) / Mathf.Max(0.01f, m_FireSeconds));
                float a = Mathf.Lerp(1f, 0f, t);

                c = new Color(1f, 0f, 0f, a);
            }
            else
            {
                c = new Color(1f, 0f, 0f, 1f);
            }

            m_Line.startColor = c;
            m_Line.endColor   = c;

            if (m_Mat != null)
            {
                if (m_Mat.HasProperty("_Color"))     m_Mat.SetColor("_Color", c);
                if (m_Mat.HasProperty("_BaseColor")) m_Mat.SetColor("_BaseColor", c);
            }
        }

        /// <summary>
        /// 按"旋转中心 -> 跟随物"的几何方向重算角度（不是累加）。
        /// 这样 boss 移动、浮游炮换阵型、转速变化，激光都始终从浮游炮往外指。
        /// </summary>
        private void AimFromSpinCenter()
        {
            Vector3 d = m_Origin - m_SpinCenter.position;
            d.y = 0f;

            if (d.sqrMagnitude < 1e-6f) return;      // 正好重合，保持原角度

            m_AngleDeg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        private Vector3 Dir()
        {
            float rad = m_AngleDeg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        // ------------------------------------------------------------------ 伤害

        private void TickDamage(float dt)
        {
            // 已经打够次数了 -> 这道激光对玩家不再有威胁（纯视觉）
            if (m_MaxDamageTicks > 0 && m_DamageTicks >= m_MaxDamageTicks) return;

            if (m_Time < m_NextTick) return;

            m_NextTick = m_Time + Mathf.Max(0.05f, m_TickInterval);

            if (s_Player == null) s_Player = FindObjectOfType<PlayerHealth>();
            if (s_Player == null || s_Player.IsDead) return;

            Vector3 p = s_Player.transform.position;
            p.y = m_Origin.y;                     // 只看水平面，避免高度差判不中

            Vector3 a = m_Origin;
            Vector3 b = m_Origin + Dir() * m_Length;

            float d = DistancePointToSegment(p, a, b);

            if (d > m_Width * 0.5f + PlayerRadius) return;

            s_Player.TakeDamage(m_Damage);
            m_DamageTicks++;
        }

        private static float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = ab.sqrMagnitude;

            if (len2 < 1e-6f) return Vector3.Distance(p, a);

            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / len2);

            return Vector3.Distance(p, a + ab * t);
        }
    }
}