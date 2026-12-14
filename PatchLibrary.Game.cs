using System.Diagnostics;
using System.IO;

namespace GuguToolbox
{
    public static partial class PatchLibrary
    {
        public static void RequireGameClosed() => RequireGameClosed(null);

        internal static void RequireGameClosed(string game)
        {
            var games = Process.GetProcessesByName("ArkAscended");
            foreach (var process in games) process.Dispose();
            if (games.Length > 0) throw new IOException("请先退出方舟游戏，再修改游戏文件。");
        }
    }
}
