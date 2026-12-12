using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】所有怪物子弹——**逻辑 + 渲染**——都住在这个全局单例里。
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 为什么
    ///   以前每发怪物子弹 = `GameObject.CreatePrimitive(Sphere)`
    ///   + MeshRenderer + SphereCollider + DungeonMonsterBullet 组件。
    ///   齐射 3 颗 × 多只怪同时开火，物体数瞬间堆起来。
    ///
    ///   现在：
    ///     · 每发子弹只是一个 <see cref="Body"/>（纯数据，无 GameObject）
    ///     · 全部塞进**1 个 Mesh**，每帧统一推进 + 重画
    ///     · 全局 0 个子弹物体
    ///
    /// ══════════════════════════════════════════════════════════════
    /// 外观
    ///   · 平时完全透明
    ///   · 声波光带波前靠近 -> 淡入 fadeInSeconds
    ///   · 完全显示 holdSeconds
    ///   · 淡出 fadeOutSeconds
    ///   · 撞墙 / 命中 / 超时 -> 放大 + 淡出（爆炸）
    ///
    /// ★ 只在地牢模式使用。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Echo Puzzle/Dungeon/Monster Bullet Renderer")]
    public sealed class MonsterBulletRenderer : MonoBehaviour
    {
        public static MonsterBulletRenderer Instance { get; private set; }

        // ---------------------------------------------------------------- 渲染配置

        [Header("外观")]
        [Tooltip("每发子弹的球半径（米）")]
        [Min(0.01f)] public float radius = 0.25f;

        [Tooltip("球的经线数。越大越圆\n\n" +
                 "★ 需求：球看起来要圆 —— 原来是 14，多边形感很明显，提到 32")]
        [Range(6, 64)] public int segments = 32;

        [Tooltip("球的纬线数")]
        [Range(4, 24)] public int rings = 10;

        [Header("性能")]
        [Tooltip("最多同时存在多少发子弹")]
        [Range(16, 2048)] public int maxBullets = 2048;

        // ---------------------------------------------------------------- 子弹数据

        /// <summary>淡入淡出的状态机。</summary>
        public enum Fade { Hidden, FadingIn, Holding, FadingOut }

        /// <summary>一发怪物子弹的**全部数据**（没有 GameObject）。</summary>
        public sealed class Body
        {
            public Vector3 pos;
            public Vector3 dir;

            public float speed = 9f;

        // ★ 可选的速度渐变：从 speedStart 线性减到 speedEnd，耗时 speedRampSeconds。
        //   speedRampSeconds <= 0 时不做渐变，速度恒为 speed。
        public float speedStart;
        public float speedEnd;
        public float speedRampSeconds;
            public int   damage = 1;
            public float lifetime;
            public float maxLifetime = 6f;

            public float alpha;
            public float scale = 1f;

            /// <summary>
            /// 这一发子弹自己的**球半径**（米）。0 = 用渲染器上的全局 radius。
            ///
            /// ★ 同时用于两件事：
            ///   · 视觉：画球时的半径
            ///   · 碰撞：SphereCast 的球半径
            ///   这样"看起来多大就撞多大"。
            /// </summary>
            public float selfRadius;

            public Color color = new Color(1f, 0f, 0f, 1f);

            // 淡入淡出参数（由发射者传入）
            public float sonarDetectRadius = 1.5f;
            public float fadeInSeconds     = 0.1f;
            public float holdSeconds       = 1f;
            public float fadeOutSeconds    = 0.5f;

            // 爆炸
            public float explodeSeconds          = 0.5f;
            public float explodeScaleMultiplier  = 2.5f;

            public Fade  fade = Fade.Hidden;
            public float fadeTimer;

            public bool  exploding;
            public float explodeTimer;

            // ★★ 爆炸弹（怪物主动技能）：爆炸时对范围内玩家造成溅射伤害 ★★
            public bool  explosive;

            // ★ 全程常亮：不参与"声波扫到才显形"的那套淡入淡出。
            //   锥弹 / 泡泡弹这种需要玩家一直看得见的弹体用它。
            public bool  alwaysVisible;

            public float blastRadius = 2.5f;
            public int   blastDamage = 2;

            /// <summary>
            /// 撞墙剩余反弹次数（子弹圈技能用）。0 = 撞到就爆炸，和原来一样。
            /// 反弹只发生在撞到非玩家的世界几何体上；玩家仍然正常命中结算。
            /// </summary>
            public int bouncesLeft;

            /// <summary>
            /// true = 命中玩家后**不消失**，结算一次伤害后继续往前飞（子母光球的主弹用）。
            /// false = 原来那样，命中玩家就炸。
            /// </summary>
            public bool piercePlayer;

            /// <summary>运行时：这一发穿透弹**已经**结算过玩家伤害，不要重复扣血。</summary>
            public bool piercedPlayer;

            /// <summary>生命期是否已经结束（回收用）。</summary>
            public bool dead;
        }

        // ---------------------------------------------------------------- 运行时

        private readonly List<Body> m_Bodies = new List<Body>(64);

        /// <summary>SphereCastNonAlloc 的复用缓冲（避免每帧给每颗子弹分配数组）。</summary>
        private readonly RaycastHit[] m_HitBuffer = new RaycastHit[16];

        /// <summary>OverlapSphereNonAlloc 的复用缓冲（"已经和子弹重叠"的玩家判定）。</summary>
        private readonly Collider[] m_OverlapBuffer = new Collider[8];

        private Mesh         m_Mesh;
        private MeshFilter   m_Filter;
        private MeshRenderer m_Renderer;

        private Vector3[] m_UnitSphere;
        private int[]     m_SphereTris;

        private Vector3[] m_Vertices;
        private Color[]   m_Colors;
        private int[]     m_Triangles;

        /// <summary>SphereCast 会检测这些层；命中后的处理见 FlyTick / ShouldPassThrough
        /// （怪物、无敌玩家、己方技能墙会穿过；子弹圈子弹撞墙会反弹）。</summary>
        public LayerMask hitMask = ~((1 << 2) | (1 << 4) | (1 << 5));

        private SonarTrailRenderer m_Trails;
        private readonly List<Vector2> m_Wavefronts = new List<Vector2>(16);

        private PlayerHealth m_PlayerHealth;

        // ---------------------------------------------------------------- 生命周期

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }

            Instance = this;

            BuildSphereTemplate();
            BuildMesh();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;

            if (m_Mesh != null) Destroy(m_Mesh);
            if (m_Filter != null) Destroy(m_Filter.gameObject);
        }

        // ---------------------------------------------------------------- 发射

        /// <summary>
        /// 发射一发怪物子弹。★ 不创建任何 GameObject。
        /// </summary>
        public Body Fire(Vector3 pos, Vector3 dir, DungeonEnemy owner)
        {
            if (m_Bodies.Count >= Mathf.Clamp(maxBullets, 16, 2048))
            {
                // 上限满了：复用最老的那个
                // ★ 标记 dead：外部（子母飞刺的分裂协程）持有 Body 引用，
                //   看到 dead 才会停止从这颗已经不在场上的锥弹继续吐泡泡。
                Body oldest = m_Bodies[0];
                if (oldest != null) oldest.dead = true;

                m_Bodies.RemoveAt(0);
            }

            var b = new Body
            {
                pos = pos,
                dir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward,
            };

            if (owner != null)
            {
                b.speed               = owner.bulletSpeed;
                b.damage              = Mathf.Max(1, owner.bulletDamage);
                b.sonarDetectRadius   = owner.bulletSonarDetectRadius;
                b.color               = owner.bulletColor;
            }

            // ★ 出生时保持 Fade.Hidden（Body 的默认值），**不**做任何提前淡入。
            //
            //   怪物子弹的既定规则：
            //     · 只有声波波前（SonarWavefrontNearby）靠近时才亮
            //     · 亮了之后 1 秒保持、0.5 秒淡出，重新回到 Hidden
            //   之前在这里写过一行"出膛就 FadingIn"，结果子弹在怪物身边
            //   一直亮着、不再重新隐藏 —— 已经删掉，恢复原规则。

            m_Bodies.Add(b);
            return b;
        }

        /// <summary>
        /// 一次性清空场上所有怪物子弹 —— 换图 / 重开一层时用。
        ///
        /// ★ 只清列表是不够的：子母飞刺的分裂协程、还有别的持有 Body 引用的逻辑，
        ///   下一拍仍然会对着"那颗已经不在场上"的锥弹继续吐泡泡。
        ///   所以先把每一发都标成 dead，让它们自己知道该收手，再清列表。
        ///
        /// ★ 清完之后 LateUpdate 的 vCount 归零，会顺手把 MeshRenderer 关掉，
        ///   不会留一帧残影。
        /// </summary>
        public void ClearAll()
        {
            for (int i = 0; i < m_Bodies.Count; i++)
            {
                Body b = m_Bodies[i];
                if (b != null) b.dead = true;
            }

            m_Bodies.Clear();
        }

        // ---------------------------------------------------------------- 每帧

        private void Update()
        {
            float dt = Time.deltaTime;

            for (int i = m_Bodies.Count - 1; i >= 0; i--)
            {
                Body b = m_Bodies[i];

                if (b.exploding)
                {
                    ExplodeTick(b, dt);
                }
                else
                {
                    FlyTick(b, dt);

                    if (!b.exploding) FadeTick(b, dt);
                }

                if (b.dead) m_Bodies.RemoveAt(i);
            }
        }

        // ---------------------------------------------------------------- 飞行与碰撞

        private void FlyTick(Body b, float dt)
        {
            // ★ 速度渐变（泡泡弹那种"先快后慢"）：按已存活时间在两头之间插值
            if (b.speedRampSeconds > 0f)
            {
                float k = Mathf.Clamp01(b.lifetime / b.speedRampSeconds);
                b.speed = Mathf.Lerp(b.speedStart, b.speedEnd, k);
            }

            float dist = b.speed * dt;

            // ★★ 用 SphereCast 而不是 Raycast ★★
            //
            //   需求："把怪物爆炸弹改用 SphereCast，碰撞半径 1m"
            //
            //   ★ Raycast 是一根无限细的射线，贴着墙边飞过都不会命中；
            //     而子弹在画面上是一个有体积的球，二者不一致。
            //   ★ SphereCast 用球去扫，命中判定和视觉体积对得上。
            //
            //   ★ 半径取自 Body.selfRadius（0 时回落到渲染器的全局 radius）。
            float castR = b.selfRadius > 0.001f
                        ? b.selfRadius
                        : Mathf.Max(0.01f, radius);

            // ★★ 防护罩：子弹撞到护罩圆盘就停，伤害由护罩吃 ★★
            //
            //   需求："护罩的碰撞范围是一个圆形而非环形，如果怪物在很近的距离朝玩家攻击，
            //         子弹也照样会优先撞到护罩而非玩家。"
            //   所以这里用**实心圆**（半径取护罩外半径）判，而不是判环。
            //   ★ 放在玩家重叠判定之前：贴脸开火时子弹也不该穿过护罩打到人。
            float shellR = PlayerGuardSkill.WorldShellOuter;

            if (shellR > 0f)
            {
                if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();

                float shellDist = m_PlayerHealth != null
                                ? HorizontalDist(m_PlayerHealth.transform.position, b.pos)
                                : float.MaxValue;

                if (shellDist <= shellR + castR)
                {
                    PlayerGuardSkill guard = PlayerGuardSkill.Active;

                    // ★ 护罩付不起代价（蓝不够 / 已经碎掉）的时候返回 false，
                    //   这时子弹照常按原来的逻辑继续飞，该扣血就扣血。
                    if (guard != null && guard.AbsorbShellHit(b.damage))
                    {
                        Explode(b, false, true);
                        return;
                    }
                }
            }

            // ★★ 先处理"子弹已经和玩家重叠"的情况 ★★
            //
            //   Physics.SphereCast 的既定行为：**起始球体已经重叠的碰撞体不参与检测**
            //   （Unity 文档明确写了这一条）。泡泡弹减速到 1 m/s 之后一帧只走 1.7 cm，
            //   玩家一迈步就能把整个 0.34 米的球包进去 —— 这时 SphereCast 一帧都报不出来，
            //   表现就是"人明明撞在泡泡上了，既不掉血也不冒血"（boss 死后残留的泡泡尤其明显）。
            //
            //   所以这里先用 OverlapSphere 兜一次：只要此刻子弹球体和玩家胶囊体重叠，直接算命中。
            //
            // ★★ 这一段**不能**放在 if (dist > 0f) 里面 ★★
            //   否则 speed = 0 的静止弹体（子母光球留在原地的分身）一帧位移都没有，
            //   整段位移检测被跳过，分身就永远撞不到玩家 —— 看起来就是"没有实体"。
            // ★ 先做一次便宜的粗筛：玩家离得远就完全不查物理（每帧最多 256 颗子弹）
            if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();

            bool playerNear = m_PlayerHealth != null &&
                              HorizontalDist(m_PlayerHealth.transform.position, b.pos) <= castR + 1.2f;

            if (playerNear)
            {
                int touched = Physics.OverlapSphereNonAlloc(b.pos, castR, m_OverlapBuffer,
                                                           hitMask, QueryTriggerInteraction.Ignore);

                for (int i = 0; i < touched; i++)
                {
                    Collider c = m_OverlapBuffer[i];
                    if (c == null) continue;

                    if (!IsPlayerCollider(c)) continue;     // 只兜玩家，墙 / 怪不动
                    if (ShouldPassThrough(c)) continue;     // 无敌帧的玩家照旧穿过去

                    // ★ 穿透弹：和玩家重叠时也只扣一次血，不炸、继续飞
                    if (TryPiercePlayer(b)) continue;

                    Explode(b, true);
                    return;
                }
            }

            if (dist > 0f)
            {
                // ★★ 一次性扫出这一整段路程上的**所有**碰撞体，再把该忽略的整个丢掉 ★★
                //
                //   需求："怪物子弹不会被怪物碰撞" —— 不是"撞到之后强行穿过去"，
                //   而是**根本没有这次碰撞**。
                //
                //   ★ 为什么不用 Physics.SphereCast：
                //     它只给最近的**一个**命中。如果那一个是怪物，就只能原地丢弃这次
                //     结果（或者像以前那样把子弹瞬移过去），于是出现两个副作用：
                //       · 子弹在怪物身上"卡帧"，一帧只推进一点点；
                //       · 瞬移量按碰撞体 bounds 算（boss 放大后接近 3 米），
                //         画面上就是一下子跳过一大段。
                //   ★ SphereCastNonAlloc 一次拿到多个候选，挑出**第一个真正有效的**
                //     （墙 / 玩家），怪物、无敌帧的玩家、己方技能墙直接不参与比较。
                //     子弹该走多远走多远，速度是匀速的。
                int count = Physics.SphereCastNonAlloc(b.pos, castR, b.dir, m_HitBuffer, dist,
                                                      hitMask, QueryTriggerInteraction.Ignore);

                RaycastHit hit     = default;
                bool       found   = false;
                float      nearest = float.MaxValue;

                for (int i = 0; i < count; i++)
                {
                    RaycastHit h = m_HitBuffer[i];
                    if (h.collider == null) continue;

                    // 怪物 / 无敌玩家 / 己方技能墙：对子弹来说等于不存在
                    if (ShouldPassThrough(h.collider)) continue;

                    float d = h.distance > 0f ? h.distance : 0f;
                    if (d >= nearest) continue;

                    nearest = d;
                    hit     = h;
                    found   = true;
                }

                if (found)
                {
                    bool hitPlayer = IsPlayerCollider(hit.collider);

                    // ★★ 穿透弹命中玩家：扣一次血，子弹**不炸也不改位置**，
                    //   这一段函数后面的位移照常执行，于是它直接从人身上穿过去 ★★
                    if (hitPlayer && TryPiercePlayer(b))
                    {
                        b.lifetime += dt;
                        if (b.lifetime >= b.maxLifetime) Explode(b, false);

                        b.pos += b.dir * dist;
                        return;
                    }

                    // ★★ 子弹圈：撞墙反弹（最多 bouncesLeft 次）★★
                    //   玩家不受反弹影响：打到玩家永远按普通命中结算。
                    if (!hitPlayer && b.bouncesLeft > 0)
                    {
                        Vector3 n = hit.normal;
                        n.y = 0f;                       // 只按墙面法线的水平分量反射
                        if (n.sqrMagnitude > 1e-6f)
                        {
                            n.Normalize();
                            b.dir = Vector3.Reflect(b.dir, n);
                            b.dir.y = 0f;
                            if (b.dir.sqrMagnitude > 1e-6f) b.dir.Normalize();

                            // 从墙面往外挪出球体半径，避免下一帧又立刻命中同一面墙
                            b.pos = hit.point + n * (castR + 0.02f);
                            b.bouncesLeft--;

                            b.lifetime += dt;
                            if (b.lifetime >= b.maxLifetime) Explode(b, false);
                            return;
                        }
                    }

                    // ★★ 起始球体已经和地形重叠时，SphereCast 会回报 distance = 0 且 point = (0,0,0) ★★
                    //
                    //   这种"命中"不是真的撞到东西，只是"一开始就嵌在里面"。
                    //   照它把 pos 设成 hit.point，子弹就会**瞬移到世界原点**去引爆 ——
                    //   星陨的落点爆炸球半径 1 米、球心只有 0.7 米高，出生就压在地板里，
                    //   于是那一团爆炸一直画在 (0,0,0)，落点那边什么都看不到。
                    //   所以只有真正走出一段距离的命中才采纳 hit.point。
                    if (hit.distance > 0f) b.pos = hit.point;
                    Explode(b, hitPlayer);
                    return;
                }
            }

            b.pos += b.dir * dist;

            b.lifetime += dt;
            if (b.lifetime >= b.maxLifetime) Explode(b, false);
        }

        /// <summary>这个碰撞体是不是玩家身上的（CharacterController / 任何子物体都算）。</summary>
        private static bool IsPlayerCollider(Collider col)
        {
            return col != null && col.GetComponentInParent<PlayerController>() != null;
        }

        /// <summary>
        /// 在玩家身上取一个随机位置（给溅血光带用）。
        /// </summary>
        private static Vector3 RandomPointOnPlayer()
        {
            if (m_PlayerHealthRef == null) return Vector3.zero;

            Transform t = m_PlayerHealthRef.transform;

            CharacterController cc = t.GetComponent<CharacterController>();
            if (cc != null)
            {
                Vector3 c = t.position + cc.center;

                return new Vector3(
                    c.x + Random.Range(-0.5f, 0.5f) * cc.radius,
                    c.y + Random.Range(-0.35f, 0.35f) * cc.height * 0.5f,
                    c.z + Random.Range(-0.5f, 0.5f) * cc.radius);
            }

            return t.position + Vector3.up * Random.Range(0.4f, 1.4f);
        }

        /// <summary>最近一次找到的 PlayerHealth（给 RandomPointOnPlayer 用）。</summary>
        private static PlayerHealth m_PlayerHealthRef;

        /// <summary>
        /// 这颗子弹撞到 <paramref name="col"/> 时，是否应该**直接忽略**。
        ///
        /// ★ 会被忽略的三种情况：
        ///     1. 撞到的是玩家，但玩家此刻处于**无敌帧**（闪避中 / 受击后无敌）
        ///     2. 撞到的是怪物（怪物永远不吃怪物子弹，子弹也永远撞不到它）
        ///     3. 怪物技能墙（己方子弹不能把自己施法者的墙打爆）
        /// </summary>
        private bool ShouldPassThrough(Collider col)
        {
            if (col == null) return false;

            // ---- 情况 1：无敌中的玩家 ----
            if (col.GetComponentInParent<PlayerController>() != null)
            {
                if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();

                if (m_PlayerHealth != null && m_PlayerHealth.IsInvincible)
                    return true;

                return false;
            }

            // ---- 情况 2：怪物 ----
            //
            //   怪物身上挂的是 PuzzleMonster（探秘 / 地牢共用同一套组件）
            //   和 DungeonEnemy（地牢的 AI 外壳）。
            //   两者任一存在就当作"怪物"，子弹穿过去。
            if (col.GetComponentInParent<PuzzleMonster>() != null) return true;
            if (col.GetComponentInParent<DungeonEnemy>() != null)  return true;

            // ---- 情况 3：怪物技能墙 ----
            //   造墙技能是怪物放的：己方子弹直接穿过，不然施法者会被自己的墙挡住
            if (col.GetComponent<MonsterSkillWall>() != null) return true;

            return false;
        }

        // ---------------------------------------------------------------- 淡入淡出

        private void FadeTick(Body b, float dt)
        {
            // ★ 常亮弹体：直接锁死 alpha，不参与任何淡入淡出
            if (b.alwaysVisible)
            {
                b.alpha = 1f;
                b.fade  = Fade.Holding;
                return;
            }

            switch (b.fade)
            {
                case Fade.Hidden:
                    if (SonarWavefrontNearby(b.pos, b.sonarDetectRadius))
                    {
                        b.fade      = Fade.FadingIn;
                        b.fadeTimer = 0f;
                    }
                    break;

                case Fade.FadingIn:
                    b.fadeTimer += dt;
                    b.alpha = Mathf.Clamp01(b.fadeTimer / Mathf.Max(0.01f, b.fadeInSeconds));

                    if (b.fadeTimer >= b.fadeInSeconds)
                    {
                        b.alpha     = 1f;
                        b.fade      = Fade.Holding;      // ★ 淡入后先"完全显示"
                        b.fadeTimer = 0f;
                    }
                    break;

                case Fade.Holding:
                    b.alpha = 1f;
                    b.fadeTimer += dt;

                    if (b.fadeTimer >= Mathf.Max(0f, b.holdSeconds))
                    {
                        // ★ 还泡在光带范围里 -> 不淡出，继续保持全亮
                        if (SonarWavefrontNearby(b.pos, b.sonarDetectRadius))
                        {
                            b.fadeTimer = 0f;
                            break;
                        }

                        b.fade      = Fade.FadingOut;
                        b.fadeTimer = 0f;
                    }
                    break;

                case Fade.FadingOut:
                    // ★ 淡出途中又被光带扫到 -> 直接回到全亮，重新计时
                    if (SonarWavefrontNearby(b.pos, b.sonarDetectRadius))
                    {
                        b.alpha     = 1f;
                        b.fade      = Fade.Holding;
                        b.fadeTimer = 0f;
                        break;
                    }

                    b.fadeTimer += dt;
                    b.alpha = 1f - Mathf.Clamp01(b.fadeTimer / Mathf.Max(0.01f, b.fadeOutSeconds));

                    if (b.fadeTimer >= b.fadeOutSeconds)
                    {
                        b.alpha = 0f;
                        b.fade  = Fade.Hidden;
                    }
                    break;
            }
        }

        /// <summary>有没有声波光带波前来到子弹下方（只看水平距离）。</summary>
        private bool SonarWavefrontNearby(Vector3 pos, float detectRadius)
        {
            // ★ 常亮光源（应急防护蹲守那类）：它不是声波，但同样算"被照亮"。
            //   放在最前面，蹲守时这一句就直接返回，连光带遍历都省了。
            if (SonarIllumination.IsLit(pos)) return true;

            if (m_Trails == null)
            {
                SonarSystem sonar = FindObjectOfType<SonarSystem>();
                if (sonar == null) return false;

                m_Trails = sonar.GetComponentInChildren<SonarTrailRenderer>(true);
                if (m_Trails == null) return false;
            }

            m_Wavefronts.Clear();
            m_Trails.CollectWavefrontsXZ(pos, detectRadius, m_Wavefronts, false, false);

            return m_Wavefronts.Count > 0;
        }

        /// <summary>
        /// 给**非子弹**的自建物体（护体光球那种自己建球体的东西）问一句：
        /// "我这个位置现在有声波光带波前扫过吗？"
        ///
        /// ★ 直接复用子弹那套 <see cref="SonarWavefrontNearby"/>，
        ///   所以"什么时候亮"和怪物子弹完全一致，不会出现两套判定错拍。
        /// ★ 场上还没有渲染器（一发子弹都没打过）时自己问一次声波系统，
        ///   否则开局那一两秒会一直判"没亮"。
        /// </summary>
        public static bool IsSonarNear(Vector3 pos, float detectRadius)
        {
            // ★ 常亮光源同样算"被照亮"（护体光球、子弹之外的查询都走这里）
            if (SonarIllumination.IsLit(pos)) return true;

            MonsterBulletRenderer r = Instance;

            if (r != null) return r.SonarWavefrontNearby(pos, detectRadius);

            SonarSystem sonar = FindObjectOfType<SonarSystem>();
            if (sonar == null) return false;

            SonarTrailRenderer trails = sonar.GetComponentInChildren<SonarTrailRenderer>(true);
            if (trails == null) return false;

            s_SonarProbe.Clear();
            trails.CollectWavefrontsXZ(pos, detectRadius, s_SonarProbe, false, false);

            return s_SonarProbe.Count > 0;
        }

        private static readonly List<Vector2> s_SonarProbe = new List<Vector2>(16);

        // ---------------------------------------------------------------- 爆炸

        /// <summary>
        /// 穿透弹（<see cref="Body.piercePlayer"/>）命中了玩家：
        /// **一发只扣一次血**，之后这颗弹继续往前飞，不消失。
        ///
        /// 返回 true = 这次玩家命中按"穿过去"处理，调用方不要让它爆炸。
        /// </summary>
        private bool TryPiercePlayer(Body b)
        {
            if (!b.piercePlayer) return false;

            if (!b.piercedPlayer)
            {
                b.piercedPlayer = true;

                if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();
                if (m_PlayerHealth != null) m_PlayerHealth.TakeDamage(b.damage);

                // 和普通命中一样冒一次溅血
                BloodSplashSonar.Emit(b.pos, b.dir);
            }

            return true;
        }

        private void Explode(Body b, bool hitPlayer, bool byShell = false)
        {
            if (b.exploding) return;

            b.exploding    = true;
            b.explodeTimer = 0f;
            b.alpha        = 1f;

            if (byShell)
            {
                // ★ 被护罩吃掉：只播爆炸 / 消散的视觉，不结算任何伤害。
                //   （否则爆炸弹在护罩上炸开还会顺着冲击波再打玩家一次，
                //     而护罩明明已经挡在外面了。）
            }
            else if (hitPlayer)
            {
                if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();
                if (m_PlayerHealth != null) m_PlayerHealth.TakeDamage(b.damage);

                // ★★ 溅血光带：玩家被击中时在命中点炸一次（不会被怪物捕捉）★★
                BloodSplashSonar.Emit(b.pos, b.dir);
            }
            else if (b.explosive)
            {
                // ★★ 爆炸弹：撞墙/超时爆炸时对范围内玩家造成溅射伤害 ★★
                //   （直击玩家的那发已经在上面算过更高伤，不重复算溅射）
                if (m_PlayerHealth == null) m_PlayerHealth = FindObjectOfType<PlayerHealth>();
                m_PlayerHealthRef = m_PlayerHealth;

                // ★ 冲击波碰到护罩就算命中：判定半径要加上护罩外半径，
                //   否则爆炸在护罩边缘炸开时会毫无反应。
                float blastShell = PlayerGuardSkill.WorldShellOuter;

                if (m_PlayerHealth != null &&
                    HorizontalDist(m_PlayerHealth.transform.position, b.pos) <= b.blastRadius + blastShell)
                {
                    m_PlayerHealth.TakeDamage(b.blastDamage);

                    // ★★ 被爆炸波及的玩家身上也冒一次溅血 ★★
                    //
                    //   需求："怪物的爆炸弹没有直接命中却让玩家处于爆炸范围时，
                    //         也会在玩家身上随机位置触发一次溅血光带。"
                    //
                    //   ★ 以前这里是在**爆炸中心** b.pos 处冒血，
                    //     可那时玩家并不在爆炸中心（只是被波及），
                    //     血花出现在空地上一看就不对。
                    //   ★ 现在改成玩家身上的随机点。
                    BloodSplashSonar.Emit(RandomPointOnPlayer(), b.dir);
                }
            }
        }

        /// <summary>水平距离（只看 x/z）。</summary>
        private static float HorizontalDist(Vector3 a, Vector3 b)
        {
            return new Vector2(a.x - b.x, a.z - b.z).magnitude;
        }

        // ---------------------------------------------------------------- 手刀清弹

        /// <summary>
        /// 清除一个水平扇形（或圆形）区域内的怪物子弹 —— 玩家手刀用。
        ///
        /// 被清除的子弹保留爆炸视觉（放大 + 淡出），但**不**对玩家造成伤害
        /// （需求："清除区域内的子弹，但是仍然会产生爆炸、地面伤害等效果"）。
        /// </summary>
        /// <param name="center">扇形圆心（玩家位置）</param>
        /// <param name="radius">半径（米，只看水平距离）</param>
        /// <param name="halfAngleDeg">扇形半角（度）；>= 180 视为整圆</param>
        /// <param name="forward">扇形朝向（水平方向）</param>
        /// <returns>清掉多少发</returns>
        public int ClearArea(Vector3 center, float radius, float halfAngleDeg, Vector3 forward)
        {
            int cleared = 0;

            for (int i = 0; i < m_Bodies.Count; i++)
            {
                Body b = m_Bodies[i];
                if (b.dead || b.exploding) continue;

                Vector2 d = new Vector2(b.pos.x - center.x, b.pos.z - center.z);
                if (d.magnitude > radius) continue;

                if (halfAngleDeg < 179.9f)
                {
                    Vector2 f  = new Vector2(forward.x, forward.z).normalized;
                    Vector2 dn = d.normalized;

                    float ang = Mathf.Acos(Mathf.Clamp(Vector2.Dot(f, dn), -1f, 1f)) * Mathf.Rad2Deg;
                    if (ang > halfAngleDeg) continue;
                }

                Explode(b, false);      // 视觉爆炸，不掉血
                cleared++;
            }

            return cleared;
        }

        private void ExplodeTick(Body b, float dt)
        {
            b.explodeTimer += dt;

            float t = Mathf.Clamp01(b.explodeTimer / Mathf.Max(0.05f, b.explodeSeconds));

            b.scale = 1f + (Mathf.Max(1f, b.explodeScaleMultiplier) - 1f) * t;
            b.alpha = 1f - t;

            if (t >= 1f) b.dead = true;
        }

        // ---------------------------------------------------------------- 球网格

        private void BuildSphereTemplate()
        {
            // ★ 上限一并放宽（原来是 32/24），否则 Inspector 里调大也没用
            int lon = Mathf.Clamp(segments, 6, 64);
            int lat = Mathf.Clamp(rings, 4, 48);

            m_UnitSphere = new Vector3[(lat + 1) * (lon + 1)];

            int index = 0;

            for (int y = 0; y <= lat; y++)
            {
                float phi = (float)y / lat * Mathf.PI;
                float sy  = Mathf.Cos(phi);
                float sr  = Mathf.Sin(phi);

                for (int x = 0; x <= lon; x++)
                {
                    float theta = (float)x / lon * Mathf.PI * 2f;

                    m_UnitSphere[index++] = new Vector3(
                        sr * Mathf.Cos(theta),
                        sy,
                        sr * Mathf.Sin(theta));
                }
            }

            var tris = new int[lat * lon * 6];
            int t = 0;

            for (int y = 0; y < lat; y++)
            {
                for (int x = 0; x < lon; x++)
                {
                    int a = y * (lon + 1) + x;
                    int bb = a + 1;
                    int c = a + (lon + 1);
                    int d = c + 1;

                    tris[t++] = a;  tris[t++] = c;  tris[t++] = bb;
                    tris[t++] = bb; tris[t++] = c;  tris[t++] = d;
                }
            }

            m_SphereTris = tris;
        }

        private void BuildMesh()
        {
            int cap = Mathf.Clamp(maxBullets, 16, 2048);

            int vPer = m_UnitSphere.Length;
            int tPer = m_SphereTris.Length;

            m_Vertices  = new Vector3[cap * vPer];
            m_Colors    = new Color[cap * vPer];
            m_Triangles = new int[cap * tPer];

            m_Mesh = new Mesh { name = "MonsterBullets" };

            // ★★ 必须是 32 位索引 ★★
            //
            //   一个球 363 个顶点，16 位索引最多只能寻址 65535 个顶点 ——
            //   也就是 **180 颗** 子弹。超出去的索引会在写入时被取模截断
            //   （实测：69999 -> 4463），那些球的三条边会指到别的子弹的顶点上。
            //
            //   表现就是：子弹还在飞、还在扣血，但画面上"没有它"，
            //   只看到一堆错位的碎片粘在早期子弹身上 —— 三阶段泡泡弹一多必现。
            m_Mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m_Mesh.MarkDynamic();

            var go = new GameObject("MonsterBulletRendererMesh");

            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(null, false);
            go.transform.position   = Vector3.zero;
            go.transform.rotation   = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            m_Filter = go.AddComponent<MeshFilter>();
            m_Filter.sharedMesh = m_Mesh;

            m_Renderer = go.AddComponent<MeshRenderer>();
            m_Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Renderer.receiveShadows    = false;

            Material mat = EchoRuntimeMaterials.AimOverlay(Color.white);
            if (mat != null)
            {
                // ★ 显式压到 Overlay 队列，并且关深度测试开关里最要命的那一项。
                //   AimOverlay 的 shader 本身就把 ZTest 硬编码成 Always；
                //   但万一 shader 没找到、回落到 URP/Unlit，那些属性就得靠这里兜住 ——
                //   需求："子弹在视觉上不能被怪物的实体黑球挡住"。
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Overlay;
                mat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
                mat.SetInt("_ZWrite", 0);
                m_Renderer.sharedMaterial = mat;
            }
        }

        private void LateUpdate()
        {
            if (m_Mesh == null || m_Renderer == null) return;

            int vPer = m_UnitSphere.Length;

            int cap = Mathf.Min(m_Bodies.Count, m_Vertices.Length / vPer);

            int vCount = 0;
            int tCount = 0;

            float r = Mathf.Max(0.01f, radius);

            for (int i = 0; i < cap; i++)
            {
                Body b = m_Bodies[i];

                // ★ 常亮弹体（锥弹 / 泡泡弹）最后一道保险：
                //   不管淡入淡出状态机被谁动过，画的时候一定是全亮。
                //   只有正在播死亡爆炸（exploding）的那 0.2 秒允许它自己渐变。
                if (b.alwaysVisible && !b.exploding) b.alpha = 1f;

                if (b.alpha <= 0.001f) continue;

                int vBase = vCount;

                // ★ 子弹自己的半径优先（selfRadius > 0），否则用全局 radius
                float br = b.selfRadius > 0.001f ? b.selfRadius : r;

                float s = br * Mathf.Max(0.01f, b.scale);

                Color c = b.color;
                c.a = b.alpha;

                for (int v = 0; v < vPer; v++)
                {
                    m_Vertices[vBase + v] = m_UnitSphere[v] * s + b.pos;
                    m_Colors[vBase + v]   = c;
                }

                vCount += vPer;

                for (int t = 0; t < m_SphereTris.Length; t++)
                    m_Triangles[tCount + t] = m_SphereTris[t] + vBase;

                tCount += m_SphereTris.Length;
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
            m_Mesh.SetTriangles(m_Triangles, 0, tCount, 0);
            m_Mesh.RecalculateBounds();
        }
    }
}
