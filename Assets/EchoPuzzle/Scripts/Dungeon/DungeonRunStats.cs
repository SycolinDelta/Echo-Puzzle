using UnityEngine;

namespace EchoPuzzle.Dungeon
{
    /// <summary>
    /// 【地牢模式】一局的统计数据（第十五周任务 2 / 3）。
    ///
    /// 结算界面要显示：**消耗时间 / 击杀怪物数 / 金币数**。
    /// 这三样以前只有"金币"能查到，所以单独放一个静态类存档。
    ///
    /// ★ 只在**新开一局**时 Reset，换层不清零。
    /// </summary>
    public static class DungeonRunStats
    {
        private static float s_StartUnscaled;

        /// <summary>
        /// 冻结时的已用时间（&lt; 0 表示没冻结）。
        /// ★ 结算界面一打开就冻结，否则玩家看着"耗时"还在跳。
        /// </summary>
        private static float s_FrozenElapsed = -1f;

        /// <summary>本局击杀的怪物数量。</summary>
        public static int Kills { get; private set; }

        /// <summary>3-5 的「你赢了」是否已经弹过一次（弹过就不再弹）。</summary>
        public static bool WinShown { get; private set; }

        /// <summary>当前金币（实时读 DungeonCurrency）。</summary>
        public static int Gold
            => DungeonCurrency.Instance != null ? DungeonCurrency.Instance.Gold : 0;

        /// <summary>本局已消耗的时间（秒，非缩放时间）。结算界面打开后会冻结。</summary>
        public static float Elapsed
        {
            get
            {
                if (s_FrozenElapsed >= 0f) return s_FrozenElapsed;

                return Mathf.Max(0f, Time.unscaledTime - s_StartUnscaled);
            }
        }

        /// <summary>结算界面打开时调用：把耗时定格在"赢/输的那一刻"。</summary>
        public static void FreezeElapsed()
        {
            if (s_FrozenElapsed >= 0f) return;

            s_FrozenElapsed = Mathf.Max(0f, Time.unscaledTime - s_StartUnscaled);
        }

        /// <summary>点「继续前进」后调用：解冻，并让计时接着往下走。</summary>
        public static void ResumeElapsed()
        {
            if (s_FrozenElapsed < 0f) return;

            s_StartUnscaled = Time.unscaledTime - s_FrozenElapsed;
            s_FrozenElapsed = -1f;
        }

        /// <summary>新开一局：清零。</summary>
        public static void ResetRun()
        {
            Kills = 0;
            WinShown = false;
            s_StartUnscaled = Time.unscaledTime;
            s_FrozenElapsed = -1f;
        }

        public static void AddKill() => Kills++;

        public static void MarkWinShown() => WinShown = true;

        /// <summary>格式化成 "MMminSS.Ss"，和探秘模式的写法一致。</summary>
        public static string FormatElapsed(float seconds)
        {
            int min = Mathf.FloorToInt(seconds / 60f);
            float rem = seconds - min * 60f;

            return $"{min:D2}min{rem:00.0}s";
        }
    }
}