using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】怪物潮管理器。
    ///
    /// 订阅 <see cref="MonsterZone.OnMonsterWave"/>（玩家进入怪物房时由
    /// MonsterZone 广播），然后在怪物房里按波刷新怪物：
    ///   · 总共随机 <see cref="minWaves"/>~<see cref="maxWaves"/> 波；
    ///   · 每波随机 <see cref="minPerWave"/>~<see cref="maxPerWave"/> 只，
    ///     刷在怪物房格子里（离玩家太近的格子跳过，但保证至少刷出一只）；
    ///   · 每波全灭后才刷下一波；
    ///   · 全部打完调 <see cref="MonsterZoneArgs.Finish"/> 解除封锁，
    ///     玩家再去终点触发下一层。
    ///
    /// ★ boss 房（字母 "B"）走另一条流程：只刷**一只** boss，
    ///   种类从 DungeonPrefabIndex.bosses 里等概率随机抽（目前是 BossMandala / BossShaman），
    ///   位置固定在模板第 18 行 18 列（房间正中），打死即解除封锁。
    ///
    /// ★ 由 EchoRuntimeBootstrap 在 DungeonMode 场景自动创建，无需手动摆进场景。
    /// ★ 切层（TriggerVolume.OnNextStage）时清掉残留怪物并中断进行中的怪物潮。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    public sealed class MonsterWaveManager : MonoBehaviour
    {
        // ---------------------------------------------------------------- 配置

        [Header("波数（随机区间，含端点）")]
        [Tooltip("最少波数")]
        [Min(1)] public int minWaves = 2;
        [Tooltip("最多波数（第 6 层起的上限）")]
        [Min(1)] public int maxWaves = 4;

        [Header("按层数收窄波数")]
        [Tooltip("前期（1~midStageFromStage-1 层）固定这么多波。\n\n" +
                 "★ 需求：第 1~2 层怪物潮总波数固定为 2 波。")]
        [Min(1)] public int earlyStageWaves = 2;

        [Tooltip("中期（midStageFromStage ~ fullWavesFromStage-1 层）的波数上限。\n\n" +
                 "★ 需求：第 3~5 层为 2~3 波。")]
        [Min(1)] public int midStageMaxWaves = 3;

        [Tooltip("中期从第几层开始（含）")]
        [Min(1)] public int midStageFromStage = 3;

        [Tooltip("从第几层开始用 minWaves~maxWaves 的完整区间。\n\n" +
                 "★ 需求：从第 6 层开始才为 2~4 波。")]
        [Min(1)] public int fullWavesFromStage = 6;

        [Header("每波数量（随机区间，含端点）")]
        [Min(1)] public int minPerWave = 2;
        [Min(1)] public int maxPerWave = 5;

        [Header("刷怪规则")]
        [Tooltip("刷怪点与玩家的最小水平距离（米）")]
        [Min(0f)] public float minPlayerDistance = 4f;

        [Tooltip("两波之间的间隔（秒）")]
        [Min(0f)] public float waveInterval = 1.5f;

        [Tooltip("怪物出生时的悬浮高度（米），与怪物 prefab 的 Float Height 一致")]
        [Min(0.5f)] public float monsterSpawnHeight = 2f;

        [Tooltip("boss 的固定悬浮高度（球心世界 y）。boss 站桩，不跑悬停逻辑，刷出即停在这个高度")]
        [Min(0.5f)] public float bossSpawnHeight = 4f;

        // ---------------------------------------------------------------- 运行时

        private GameObject m_Prefab;

        /// <summary>
        /// boss 池：从 DungeonPrefabIndex.bosses 读出来的可用条目（已过滤空 prefab）。
        /// boss 房每次从这里随机抽一只。
        /// </summary>
        private readonly List<DungeonPrefabIndex.BossEntry> m_BossPool
            = new List<DungeonPrefabIndex.BossEntry>(8);

        private Transform  m_Root;
        private readonly List<PuzzleMonster> m_Wave = new List<PuzzleMonster>(16);
        private Coroutine m_WaveRoutine;
        private float     m_CellSize = 1f;

        private static int s_Counter;

        /// <summary>当前场景里的怪物潮管理器（玩家强制移速要问它"在不在打架"）。</summary>
        public static MonsterWaveManager Instance { get; private set; }

        /// <summary>怪物潮正在跑（含 boss 战）—— 从刷怪开始到这一波清完为止。</summary>
        public bool IsWaveActive => m_WaveRoutine != null;

        // ---------------------------------------------------------------- 生命周期

        private void Awake()
        {
            Instance = this;

            LoadPrefab();
            LoadBossPrefabs();

            var rootGo = new GameObject("[生成] 怪物潮");
            rootGo.transform.SetParent(transform, false);
            m_Root = rootGo.transform;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            MonsterZone.OnMonsterWave += HandleWave;
            TriggerVolume.OnNextStage += HandleNextStage;
        }

        private void OnDisable()
        {
            MonsterZone.OnMonsterWave -= HandleWave;
            TriggerVolume.OnNextStage -= HandleNextStage;
        }

        // ---------------------------------------------------------------- prefab

        /// <summary>
        /// 怪物 prefab。
        ///
        /// ★ 顺序：
        ///   1. Resources 里的索引资产 DungeonPrefabIndex（打包 / 编辑器都有效），
        ///      它持有的是 Assets/EchoPuzzle/Prefabs/PuzzleMonster.prefab 的引用；
        ///   2. 历史路径 Resources/EchoRuntime/DungeonMonster（如果哪天有人放了一份）；
        ///   3. 编辑器直接按路径取 Prefabs/PuzzleMonster.prefab（索引坏了时的兜底）。
        /// </summary>
        private void LoadPrefab()
        {
            var index = DungeonPrefabIndex.Load();
            if (index != null) m_Prefab = index.puzzleMonster;

            if (m_Prefab == null)
                m_Prefab = Resources.Load<GameObject>("EchoRuntime/DungeonMonster");

#if UNITY_EDITOR
            if (m_Prefab == null)
                m_Prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/EchoPuzzle/Prefabs/PuzzleMonster.prefab");
#endif
            if (m_Prefab == null)
                Debug.LogWarning(
                    "[怪物潮] 找不到怪物 prefab" +
                    "（Resources/EchoRuntime/DungeonPrefabIndex 或 Assets/EchoPuzzle/Prefabs/PuzzleMonster.prefab），" +
                    "怪物潮不会刷怪。");
        }

        /// <summary>
        /// 读 boss 池。
        ///
        /// ★ 数据来源：Resources 里的 DungeonPrefabIndex.bosses（一个列表）。
        ///   boss 房每次调用 PickBoss() 随机抽一条，所以**加新 boss 不用改这里**，
        ///   只要往索引的列表里加一条。
        ///
        /// ★ 兜底（列表为空 / 索引丢了）：
        ///   · 打包后：Resources/EchoRuntime/BossMandala
        ///   · 编辑器：直接按路径找 Prefabs/BossMandala.prefab
        ///   这样就算索引资产出问题，boss 房也不会空着。
        /// </summary>
        private void LoadBossPrefabs()
        {
            m_BossPool.Clear();

            var index = DungeonPrefabIndex.Load();

            if (index != null && index.bosses != null)
            {
                for (int i = 0; i < index.bosses.Count; i++)
                {
                    DungeonPrefabIndex.BossEntry e = index.bosses[i];
                    if (e == null || e.prefab == null) continue;
                    m_BossPool.Add(e);
                }
            }

            if (m_BossPool.Count > 0) return;

            // ---- 兜底：只有曼陀罗 ----
            GameObject fallback = Resources.Load<GameObject>("EchoRuntime/BossMandala");

#if UNITY_EDITOR
            if (fallback == null)
                fallback = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/EchoPuzzle/Prefabs/BossMandala.prefab");
#endif
            if (fallback != null)
            {
                m_BossPool.Add(new DungeonPrefabIndex.BossEntry
                {
                    prefab   = fallback,
                    template = DungeonMonsterSkills.MonsterTemplate.Mandala,
                });

                Debug.LogWarning(
                    "[怪物潮] DungeonPrefabIndex.bosses 是空的，已退回只刷 BossMandala。" +
                    "请到 Resources/EchoRuntime/DungeonPrefabIndex 里把 boss 加进列表。");
                return;
            }

            Debug.LogWarning(
                "[怪物潮] 找不到任何 boss prefab" +
                "（Resources/EchoRuntime/DungeonPrefabIndex 或 Assets/EchoPuzzle/Prefabs/BossMandala.prefab），" +
                "boss 挑战不会刷 boss。");
        }

        /// <summary>
        /// 从 boss 池里随机抽一只（池空返回 null）。
        /// 池里有几只就等概率抽几只，不排除上一只。
        /// </summary>
        private DungeonPrefabIndex.BossEntry PickBoss()
        {
            int count = m_BossPool.Count;

            if (count == 0) return null;

            // ★ 第十五周：前四个 x-5 层（1-5 / 2-5 / 3-5 / 4-5）四只 boss 各不相同，
            //   第五层起纯随机。具体顺序由 DungeonBossPlan 在开局时洗牌决定。
            int pick = DungeonBossPlan.IndexForStage(DungeonBuffState.StageIndex, count);

            pick = Mathf.Clamp(pick, 0, count - 1);

            return m_BossPool[pick];
        }

        // ---------------------------------------------------------------- 事件

        private void HandleWave(MonsterZone.MonsterZoneArgs zone)
        {
            if (m_WaveRoutine != null)
            {
                // 上一波还在跑（理论上被封锁时不会再触发新的），保险起见先清掉。
                StopCoroutine(m_WaveRoutine);
                ClearMonsters();
            }

            m_CellSize = Mathf.Max(0.1f, zone.CellSize);

            // ★★ boss 房（字母 "B"）：只刷一只 boss，不再是多波多只 ★★
            if (zone.IsBossZone)
            {
                m_WaveRoutine = StartCoroutine(BossRoutine(zone));
                return;
            }

            m_WaveRoutine = StartCoroutine(WaveRoutine(zone));
        }

        /// <summary>切层：中断进行中的怪物潮并清掉残留怪物。</summary>
        private void HandleNextStage()
        {
            if (m_WaveRoutine != null)
            {
                StopCoroutine(m_WaveRoutine);
                m_WaveRoutine = null;
            }

            ClearMonsters();
        }

        // ---------------------------------------------------------------- 波次

        /// <summary>
        /// 按当前层数算这次怪物潮的总波数。
        ///
        /// ★ 需求："在第 1~2 层，怪物潮总波数固定为 2 波；
        ///         第 3~5 层时，总波数 2~3 波；从第 6 层开始才为 2~4 波。"
        ///
        ///   · 层 &lt; midStageFromStage  -> 固定 earlyStageWaves（默认 2）
        ///   · 层 &lt; fullWavesFromStage -> minWaves ~ min(midStageMaxWaves, maxWaves)
        ///   · 否则                      -> minWaves ~ maxWaves
        /// </summary>
        private int ResolveWaveCount()
        {
            int stage = DungeonBuffState.StageIndex;

            int lo = Mathf.Max(1, minWaves);

            // ---- 前期：固定波数 ----
            if (stage < Mathf.Max(1, midStageFromStage))
                return Mathf.Max(1, earlyStageWaves);

            // ---- 中期：上限收窄 ----
            int hi;

            if (stage < Mathf.Max(1, fullWavesFromStage))
                hi = Mathf.Min(Mathf.Max(1, midStageMaxWaves), Mathf.Max(1, maxWaves));
            else
                hi = Mathf.Max(1, maxWaves);

            if (hi < lo) hi = lo;

            // ★ Random.Range(int,int) 的区间是 [min, max)，所以要 +1
            return Random.Range(lo, hi + 1);
        }

        private IEnumerator WaveRoutine(MonsterZone.MonsterZoneArgs zone)
        {
            // ★★ 总波数按当前层数决定 ★★
            //
            //   需求："在第 1~2 层，怪物潮总波数固定为 2 波；
            //         第 3~5 层时，总波数 2~3 波；从第 6 层开始才为 2~4 波。"
            int waves = ResolveWaveCount();

            for (int w = 0; w < waves; w++)
            {
                SpawnWave(zone.Cells, w, waves);

                // ---- 等待本波全灭 ----
                while (m_Wave.Count > 0)
                {
                    yield return null;

                    for (int i = m_Wave.Count - 1; i >= 0; i--)
                    {
                        PuzzleMonster m = m_Wave[i];
                        if (m == null || m.DungeonIsDead || m.IsHidden())
                            m_Wave.RemoveAt(i);
                    }
                }


                if (w < waves - 1 && waveInterval > 0f)
                    yield return new WaitForSeconds(waveInterval);
            }


            zone.Finish();

            m_WaveRoutine = null;
        }

        /// <summary>
        /// 【boss 房】怪物潮：**只刷一只** boss，位置固定为模板第 18 行 18 列
        /// （也就是 B 块的正中央），打死它就解除封锁。
        ///
        /// ★ 没有波次概念 —— 不读 minWaves / maxWaves / minPerWave / maxPerWave。
        /// </summary>
        private IEnumerator BossRoutine(MonsterZone.MonsterZoneArgs zone)
        {
            Vector3 pos = new Vector3(zone.BossCell.x * m_CellSize,
                                      bossSpawnHeight,
                                      zone.BossCell.y * m_CellSize);

            // ★ 从 boss 池随机抽一只（池里有几只就等概率抽几只）
            DungeonPrefabIndex.BossEntry entry = PickBoss();
            PuzzleMonster boss = SpawnBoss(pos, entry);

            // ---- 等这只 boss 死亡 ----
            while (boss != null && !boss.DungeonIsDead && !boss.IsHidden())
                yield return null;

            m_Wave.Clear();

            zone.Finish();
            m_WaveRoutine = null;
        }

        /// <summary>
        /// 生成 boss（从 boss 池随机抽到的那一只）。
        ///
        /// ★ 外观 / 全部参数都来自 prefab 本身（它就是 PuzzleMonster 的完整副本，
        ///   地牢模式下的 dungeon* 光带参数一并照抄），这里只补齐地牢运行期组件。
        /// ★ 暂不投怪物技能骰子 —— 需求："暂时不用写它的移动和开火规则"。
        /// ★ 这里对 boss 做的都是**通用**处理（站桩、常亮、受击圆柱、NavMesh 层），
        ///   没有写死曼陀罗的名字或数值；新 boss 只要 prefab 里数值不同，就自动不一样。
        /// </summary>
        private PuzzleMonster SpawnBoss(Vector3 pos, DungeonPrefabIndex.BossEntry entry)
        {
            if (entry == null || entry.prefab == null) return null;

            // ★ 出生点先吸附到 boss 那张 NavMesh 上（半径 1.6 的网）。
            //   原来直接把格子中心当出生点，PuzzleMonster.EnsureAgent() 里会再
            //   "吸到最近的可走点"——如果那里不在网上，boss 会在**出场后**横跳一段距离，
            //   看起来就是瞬移。这里提前吸好，出场位置就是最终位置。
            var bossFilter = new UnityEngine.AI.NavMeshQueryFilter
            {
                agentTypeID = EchoPuzzle.NavMeshRuntimeBaker.BossAgentTypeID,
                areaMask    = UnityEngine.AI.NavMesh.AllAreas,
            };

            if (UnityEngine.AI.NavMesh.SamplePosition(pos, out UnityEngine.AI.NavMeshHit snap, 6f, bossFilter))
                pos = new Vector3(snap.position.x, pos.y, snap.position.z);

            s_Counter++;

            var go = Instantiate(entry.prefab, pos, Quaternion.identity, m_Root);
            go.name = "[怪物潮] " + entry.prefab.name;

            PuzzleMonster monster = go.GetComponent<PuzzleMonster>();
            if (monster == null) monster = go.AddComponent<PuzzleMonster>();

            // ★ 项目规矩：所有物体挂 Hide（0 = 正常存在于场景）
            Hide hide = go.GetComponent<Hide>();
            if (hide == null) hide = go.AddComponent<Hide>();
            hide.SetHiding(0);

            // 地牢行为 + 头顶血条
            DungeonEnemy enemy = go.GetComponent<DungeonEnemy>();
            if (enemy == null) enemy = go.AddComponent<DungeonEnemy>();
            if (go.GetComponent<MonsterHealthBar>() == null)
                go.AddComponent<MonsterHealthBar>();

            // ★★ boss 技能 + 模板 ★★
            //   模板从索引条目里取（新 boss 可以有自己的模板，不用改代码），
            //   并且**不投被动骰子** —— 需求："让 boss 不会获得被动"。
            //   没有这个组件的话左上角连模板图标都画不出来（血条靠它读 Template）。
            DungeonMonsterSkills skills = go.GetComponent<DungeonMonsterSkills>();
            if (skills == null)
                skills = go.AddComponent<DungeonMonsterSkills>();

            skills.RollOnSpawn(enemy, monster, DungeonBuffState.StageIndex,
                               entry.template, false);

            // ★★ boss 的技能全部由各自的 boss 脚本驱动，模板技能系统必须静默 ★★
            //   否则「蓄力 -> 随机放一个技能」这条通路一旦漏触发，
            //   就会冒出曼陀罗模板里的毒针 / 螺旋 / 泡泡，看起来像串了别的 boss。
            skills.autoTrigger = false;

            // ★ boss 出场站桩（三阶段会由各自的 boss 脚本解除）★
            //   两个开关一起置位：DungeonEnemy 那边跳过"找射击位 / 靠近"的移动状态机
            //   （但仍每帧算视线），PuzzleMonster 那边直接不执行 MoveTowardTarget，
            //   连声波诱饵（CaptureSonarSource 写进来的 m_StopPoint）都不理会。
            enemy.holdPosition       = true;
            monster.dungeonHoldPosition = true;

            // ★ boss 用半径 1.6 的那张独立 NavMesh（普通怪用 0.53 的默认网）
            //   agent 是 PuzzleMonster.Start 里才建的，这里只登记 agentTypeID。
            monster.dungeonNavAgentTypeID = EchoPuzzle.NavMeshRuntimeBaker.BossAgentTypeID;

            // ★ 受击圆柱加高到 8 米 ★
            //   boss 球心在 4 米，玩家子弹的弹道在 1.15 米，
            //   子弹自带的 4 米圆柱（0~4）够不到球体上沿，所以给 boss 单独 8 米的判定高度。
            monster.dungeonHurtHeight = 8f;

            // ★ 受击圆柱半径 2 米 ★
            //   普通怪的圆柱半径是 1 米，boss 球半径 1.5 米，所以单独覆盖成 2 米。
            monster.dungeonHurtRadius = 2f;

            // ★★ 第十二周：曼陀罗魔花本体 ★★
            //
            //   · 血量直接读 prefab 的 dungeonMaxHealth（每层 ×1.25 由 DungeonMaxHealth 自动算）
            //   · 技能全部交给 DungeonBoss 驱动（各技能独立冷却）
            //   · 关掉 DungeonEnemy 原来那套"蓄力 -> 随机放一个技能"的攻击循环，
            //     否则 boss 除了自己的技能还会额外打普通弹幕，节奏会乱。

            // ★ boss 站桩不移动，必须让它"常亮"：
            //   普通怪是「发现玩家 / 想移动」才发波，boss 永远不动，
            //   一旦和玩家互相看不见就停止发光，光带淡掉 —— 看起来像凭空消失。
            monster.dungeonEmitAlways = true;

            enemy.fireInterval = 99999f;      // 普通攻击循环实际上永远不会到点
            enemy.fireWindup   = 0f;
            enemy.DelayFire(99999f);          // ★ 连"刷出后第一发"也推掉，否则会白送一次扫射

            // ★ 刷出即已知玩家坐标（技能瞄准、视线检测都用得到）
            enemy.NoticePlayerNow();

            // ★★ 第十三周：按 entry.kind 挂不同的 boss 脚本 ★★
            //
            //   ★ 这里**只挂脚本 + 调 Setup**，不再覆盖任何数值
            //     （血量 / 伤害 / 冷却一律读 prefab，上次的覆写就是这么来的）。
            switch (entry.kind)
            {
                case DungeonPrefabIndex.BossEntry.BossKind.Shaman:
                {
                    DungeonBossShaman shaman = go.GetComponent<DungeonBossShaman>();
                    if (shaman == null) shaman = go.AddComponent<DungeonBossShaman>();
                    shaman.Setup(monster, enemy);
                    break;
                }

                case DungeonPrefabIndex.BossEntry.BossKind.Zulan:
                {
                    DungeonBossZulan zulan = go.GetComponent<DungeonBossZulan>();
                    if (zulan == null) zulan = go.AddComponent<DungeonBossZulan>();
                    zulan.Setup(monster, enemy);
                    break;
                }

                case DungeonPrefabIndex.BossEntry.BossKind.VC:
                {
                    DungeonBossVC vc = go.GetComponent<DungeonBossVC>();
                    if (vc == null) vc = go.AddComponent<DungeonBossVC>();
                    vc.Setup(monster, enemy);
                    break;
                }

                default:
                {
                    DungeonBoss boss = go.GetComponent<DungeonBoss>();
                    if (boss == null) boss = go.AddComponent<DungeonBoss>();
                    boss.Setup(monster, enemy);
                    break;
                }
            }

            // 血量复位（并推一次事件给血条）
            monster.DungeonResetHealth();

            m_Wave.Add(monster);

            return monster;
        }

        private void SpawnWave(List<Vector2Int> cells, int waveIndex, int totalWaves)
        {
            if (m_Prefab == null || cells == null || cells.Count == 0) return;

            // ★ 每波都是 minPerWave~maxPerWave，**不再随波次 +1**。
            //   需求："去掉随波次+1的机制，每波都是刷2~5只。"
            int count = Random.Range(minPerWave, maxPerWave + 1);

            var shuffled = new List<Vector2Int>(cells);
            Shuffle(shuffled);

            Vector3 playerPos = FindPlayerPos();
            int spawned = 0;

            foreach (Vector2Int cell in shuffled)
            {
                if (spawned >= count) break;

                Vector3 pos = new Vector3(cell.x * m_CellSize, monsterSpawnHeight, cell.y * m_CellSize);

                // 离玩家太近的格子跳过 —— 但保证至少刷出第一只（别空波）
                bool nearPlayer = playerPos != Vector3.zero &&
                    new Vector2(pos.x - playerPos.x, pos.z - playerPos.z).sqrMagnitude <
                    minPlayerDistance * minPlayerDistance;

                if (nearPlayer && spawned >= 1) continue;

                SpawnMonster(pos);
                spawned++;
            }
        }

        private void SpawnMonster(Vector3 pos)
        {
            s_Counter++;

            var go = Instantiate(m_Prefab, pos, Quaternion.identity, m_Root);
            go.name = $"[怪物潮] PuzzleMonster #{s_Counter}";

            PuzzleMonster monster = go.GetComponent<PuzzleMonster>();
            if (monster == null) monster = go.AddComponent<PuzzleMonster>();

            // ★ 血条蹦迪的充能门槛要用"当前普通怪生命上限"：
            //   必须在被动「生命值 ×2」改 dungeonMaxHealth **之前**记下基础值。
            DungeonHealthDanceSkill.NoteNormalMonsterBaseHealth(monster.dungeonMaxHealth);

            // ★ 项目规矩：所有物体挂 Hide（0 = 正常存在于场景）
            Hide hide = go.GetComponent<Hide>();
            if (hide == null) hide = go.AddComponent<Hide>();
            hide.SetHiding(0);

            // 地牢行为 + 头顶血条
            DungeonEnemy enemy = go.GetComponent<DungeonEnemy>();
            if (enemy == null) enemy = go.AddComponent<DungeonEnemy>();
            if (go.GetComponent<MonsterHealthBar>() == null)
                go.AddComponent<MonsterHealthBar>();

            // ★ 刷出即已知玩家坐标（视线检测 / 瞄准都用得到）
            enemy.NoticePlayerNow();

            // ★★ 怪物技能系统 ★★
            //   模板按**登场权重**随机（输出 3 / 近战 3 / 控场 2 / 支援 2），
            //   并且第 1 层屏蔽控场 / 支援 —— 这两条规则写在
            //   DungeonMonsterSkills.PickTemplate() 里，这里**不要**再自己掷一个
            //   Uniform 的模板传进去，否则权重和层数屏蔽全被绕开。
            //   主动技能池按模板 + 层数确定，被动按模板优先级 + 原有概率获取。
            //   ★ 必须在 DungeonResetHealth 之前投骰子 ——
            //     「生命值 ×2」被动要改 dungeonMaxHealth，复位时才生效。
            DungeonMonsterSkills skills = go.GetComponent<DungeonMonsterSkills>();
            if (skills == null)
                skills = go.AddComponent<DungeonMonsterSkills>();

            skills.RollOnSpawn(go.GetComponent<DungeonEnemy>(), monster,
                               DungeonBuffState.StageIndex);

            // 血量复位（并推一次事件给血条）
            monster.DungeonResetHealth();

            m_Wave.Add(monster);
        }

        /// <summary>
        /// 强制中断当前怪物潮并清掉所有残留怪物。
        ///
        /// ★ 给「重新开始」用：那一局的波次进度作废，新一局重新开始。
        /// </summary>
        public void ForceClear()
        {
            if (m_WaveRoutine != null)
            {
                StopCoroutine(m_WaveRoutine);
                m_WaveRoutine = null;
            }

            ClearMonsters();
        }

        private void ClearMonsters()
        {
            m_Wave.Clear();

            if (m_Root == null) return;
            for (int i = m_Root.childCount - 1; i >= 0; i--)
                Destroy(m_Root.GetChild(i).gameObject);
        }

        // ---------------------------------------------------------------- 工具

        private static void Shuffle(List<Vector2Int> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private Vector3 FindPlayerPos()
        {
            PlayerController p = FindObjectOfType<PlayerController>();
            return p != null ? p.transform.position : Vector3.zero;
        }
    }
}
