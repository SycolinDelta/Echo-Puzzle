using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【第十五周】四只 boss 的出场计划。
    ///
    /// 需求：
    ///   · 前四层的 x-5 boss 房（1-5 / 2-5 / 3-5 / 4-5）**每层 boss 都不一样**
    ///   · 4-5 之后进入无尽模式，boss 随机（可以重复）
    ///
    /// 做法：新开一局时把 0..count-1 洗一遍存起来，前四层按顺序取；
    /// 第五层起纯随机。
    /// </summary>
    public static class DungeonBossPlan
    {
        private static int[] s_Order;

        /// <summary>新开一局：重洗顺序。</summary>
        public static void ResetRun(int bossCount)
        {
            int n = Mathf.Max(1, bossCount);

            s_Order = new int[n];

            for (int i = 0; i < n; i++) s_Order[i] = i;

            // Fisher–Yates 洗牌
            for (int i = n - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);

                (s_Order[i], s_Order[j]) = (s_Order[j], s_Order[i]);
            }
        }

        /// <summary>
        /// 这一层该用第几只 boss（返回池子下标）。
        /// ★ stage 是 1 起的层号；x-5 就是 stage % 5 == 0 的那些层。
        /// </summary>
        public static int IndexForStage(int stage, int bossCount)
        {
            int n = Mathf.Max(1, bossCount);

            if (s_Order == null || s_Order.Length != n)
                ResetRun(n);

            int wave = stage / 5;      // 第几个 x-5（1 起）

            if (wave >= 1 && wave <= s_Order.Length)
                return s_Order[wave - 1] % n;

            return Random.Range(0, n);
        }
    }
}