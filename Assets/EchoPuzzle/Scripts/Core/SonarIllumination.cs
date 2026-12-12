using System.Collections.Generic;
using UnityEngine;

namespace EchoPuzzle
{
    /// <summary>
    /// 【声波照亮 · 持续光源】把一块圆形区域**常亮**，让那些"要被声波光带照到才显形"的东西
    /// （怪物子弹、护体光球……）一直保持显形。
    ///
    /// ── 和真正的声波光带的区别 ────────────────────────────────
    ///   ★ 它不是声波：不产生波前、不铺光带、不触发怪物捕捉、不点亮触发区，
    ///     只是对"我这儿有没有光"这个问题的回答恒为 true。
    ///   ★ 所以 <see cref="MonsterBulletRenderer"/> 的淡入淡出状态机会照常走
    ///     （淡入 -> 维持 -> 淡出），只是"被扫到"这个条件一直成立，
    ///     结果就是维持状态不会掉、alpha 停在 1。
    ///
    /// ── 谁在用 ────────────────────────────────────────────
    ///   · 应急防护（<see cref="EchoPuzzle.Dungeon.PlayerGuardSkill"/>）的蹲守姿态：
    ///     玩家蹲守时挂一个半径 12 米的光源，范围内怪物子弹全部显形。
    ///
    /// ── 为什么用 id + 静态表 ───────────────────────────────
    ///   ★ 子弹每帧几百次查询，不能 FindObjectOfType，也不能每帧分配。
    ///   ★ id 用组件的 GetInstanceID()，同一个技能反复开关只占一个槽位。
    /// </summary>
    public static class SonarIllumination
    {
        private struct Source
        {
            public Vector3 pos;
            public float   radius;
        }

        /// <summary>当前所有常亮光源（正常情况只有 1 个：蹲守中的玩家）。</summary>
        private static readonly Dictionary<int, Source> s_Sources = new Dictionary<int, Source>(2);

        /// <summary>场上有没有任何光源（没有的话查询直接短路，连遍历都省了）。</summary>
        public static bool Any => s_Sources.Count > 0;

        /// <summary>
        /// 设置 / 更新 / 关闭一个光源。
        /// </summary>
        /// <param name="id">光源标识（用 GetInstanceID()，同一个对象始终同一个 id）。</param>
        /// <param name="on">false = 关掉并移除这个光源。</param>
        /// <param name="pos">光源中心（世界坐标，只算水平距离）。</param>
        /// <param name="radius">照亮半径（米，只算水平距离）。</param>
        public static void Set(int id, bool on, Vector3 pos, float radius)
        {
            if (!on)
            {
                s_Sources.Remove(id);
                return;
            }

            s_Sources[id] = new Source { pos = pos, radius = Mathf.Max(0.01f, radius) };
        }

        /// <summary>关掉一个光源（重复调用无害）。</summary>
        public static void Clear(int id)
        {
            if (s_Sources.Count > 0) s_Sources.Remove(id);
        }

        /// <summary>清空所有光源（换场景 / 重开一局时兜底用）。</summary>
        public static void ClearAll()
        {
            s_Sources.Clear();
        }

        /// <summary>
        /// 这个位置现在是否被某个常亮光源罩着（只看 xz，和声波光带的判定一致）。
        /// </summary>
        public static bool IsLit(Vector3 pos)
        {
            if (s_Sources.Count == 0) return false;

            foreach (KeyValuePair<int, Source> kv in s_Sources)
            {
                Source s = kv.Value;

                float dx = pos.x - s.pos.x;
                float dz = pos.z - s.pos.z;

                if (dx * dx + dz * dz <= s.radius * s.radius) return true;
            }

            return false;
        }
    }
}