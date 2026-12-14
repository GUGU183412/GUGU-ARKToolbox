using System;
using System.IO;
using System.Text.RegularExpressions;

namespace GuguToolbox
{
    // Compiled only into the test runner. Refuse all paths outside its disposable fixtures.
    public static partial class PatchLibrary
    {
        internal static void RequireGameClosed(string game)
        {
            var root = Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\";
            var path = Path.GetFullPath(game).TrimEnd('\\');
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(path.Substring(root.Length),
                    @"\A(?:GuguToolbox(?:RealZip)?Tests\\[a-f0-9]{32}(?:\\game)?|GuguFontTest-[a-f0-9]{32})\z"))
                throw new InvalidOperationException("Test target outside fixture: " + path);
        }
    }
}
