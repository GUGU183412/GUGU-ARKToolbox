using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace GuguToolbox
{
    internal static class ClipboardAccess
    {
        private const int ClipboardCannotOpen = unchecked((int)0x800401D0);

        // Only retry the clipboard operation. A repeated paste or Enter would change the command.
        internal static async Task<T> RetryAsync<T>(Func<T> access)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return access(); }
                catch (ExternalException ex) when (ex.ErrorCode == ClipboardCannotOpen)
                {
                    if (attempt == 7)
                        throw new TimeoutException("剪贴板仍被占用，请关闭占用它的程序后重试。", ex);
                }
                // Resume on the UI thread (STA), without blocking the window during contention.
                await Task.Delay(Math.Min(160, 25 << attempt));
            }
        }
    }
}
