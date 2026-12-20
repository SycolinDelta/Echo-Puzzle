using System;
using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 地牢模式 prefab 索引。
    ///
    /// ★ 为什么需要它：
    ///   怪物 / boss 的 prefab 都放在 Assets/EchoPuzzle/Prefabs 下（方便找、方便改），
    ///   但那个目录不在 Resources 里，打包后 Resources.Load 是找不到的。
    ///   所以这里放一个 Resources 下的索引资产，**只持有引用**；
    ///   引用到的 prefab 会被一起打进包，而且指的就是 Prefabs 里那一份，
    ///   改 Prefabs/BossMandala.prefab 打包后生成的 boss 会跟着变。
    ///
    /// ★★ 新增 boss 的步骤（只有两步）★★
    ///   1. 在 Assets/EchoPuzzle/Prefabs/ 下做一份新 prefab（可以复制现有 boss 改）
    ///   2. 打开 Resources/EchoRuntime/DungeonPrefabIndex，
    ///      在 Bosses 里加一条、把 prefab 拖进去、选好模板
    ///   —— 不用改任何代码，boss 房里就会从所有条目里随机抽一只。
    /// </summary>
    [CreateAssetMenu(fileName = "DungeonPrefabIndex",
                     menuName = "EchoPuzzle/地牢 Prefab 索引")]
    public sealed class DungeonPrefabIndex : ScriptableObject
    {
        /// <summary>Resources 下的相对路径（不带扩展名）。</summary>
        public const string ResourcePath = "EchoRuntime/DungeonPrefabIndex";

        /// <summary>
        /// 一只 boss 的配置。
        ///
        /// ★ 用「prefab + 模板」成对登记，而不是只登记 prefab，
        ///   是因为左上角的模板图标 / 主动技能表要跟着 boss 走，
        ///   新 boss 有自己的模板时不用回来改代码里的 switch。
        /// </summary>
        [Serializable]
        public sealed class BossEntry
        {
            /// <summary>
            /// 这只 boss 用哪个脚本驱动。
            ///
            /// ★ 每只 boss 的技能完全不同，不能靠 template 区分
            ///   （template 只管左上角图标 / 分类），所以单独给一个枚举。
            /// </summary>
            public enum BossKind
            {
                Mandala = 0,   // 曼陀罗魔花 -> DungeonBoss
                Shaman  = 1,   // 哥布林祭师 -> DungeonBossShaman
                Zulan   = 2,   // 巨像祖兰   -> DungeonBossZulan
                VC      = 3,   // 维C机甲    -> DungeonBossVC
            }

            [Tooltip("boss prefab：Assets/EchoPuzzle/Prefabs/ 下的那一份")]
            public GameObject prefab;

            [Tooltip("boss 的模板（左上角图标 / 主动技能表）。boss 的技能实际由各自的 boss 脚本驱动，"
                   + "这里主要是图标与分类")]
            public DungeonMonsterSkills.MonsterTemplate template
                = DungeonMonsterSkills.MonsterTemplate.Mandala;

            [Tooltip("用哪个 boss 脚本驱动（决定技能表）")]
            public BossKind kind = BossKind.Mandala;
        }

        [Tooltip("普通怪物：Assets/EchoPuzzle/Prefabs/PuzzleMonster.prefab")]
        public GameObject puzzleMonster;

        [Tooltip("boss 池：boss 房每次从这里面随机抽一只")]
        public List<BossEntry> bosses = new List<BossEntry>();

        /// <summary>读索引资产；没放 / 没导入成功时返回 null。</summary>
        public static DungeonPrefabIndex Load()
        {
            return Resources.Load<DungeonPrefabIndex>(ResourcePath);
        }
    }
}