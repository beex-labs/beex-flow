using System.Runtime.InteropServices;

namespace BeeXFlow.Services;

/// <summary>
/// Safe Windows clipboard helper with retry & Win32 fallback to prevent
/// WPF COMException 0x800401D0 (CLIPBRD_E_CANT_OPEN) when remote desktop tools,
/// clipboard managers, or Windows Clipboard History briefly lock the clipboard.
/// </summary>
public static class ClipboardHelper
{
    private const uint CF_UNICODETEXT = 13;
    private const uint GMEM_MOVEABLE = 0x0002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr hMem);

    public static bool TrySetText(string text, out string? error, int maxAttempts = 10, int delayMs = 35)
    {
        error = null;
        text ??= "";

        // 1. Direct Win32 clipboard API with retry (avoids WPF OleFlushClipboard race)
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (TrySetTextWin32(text))
                return true;

            if (attempt < maxAttempts - 1)
                Thread.Sleep(delayMs);
        }

        // 2. Fallback to WPF Clipboard with retry
        Exception? lastEx = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                System.Windows.Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (Exception ex)
            {
                lastEx = ex;
                Thread.Sleep(delayMs);
            }
        }

        error = lastEx?.Message ?? "剪贴板当前被其他程序占用，请稍后重试。";
        return false;
    }

    public static bool TryGetText(out string text, out string? error, int maxAttempts = 10, int delayMs = 35)
    {
        text = "";
        error = null;

        // 1. Direct Win32 read with retry
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (TryGetTextWin32(out text, out bool hasText))
            {
                return hasText;
            }

            if (attempt < maxAttempts - 1)
                Thread.Sleep(delayMs);
        }

        // 2. Fallback to WPF Clipboard with retry
        Exception? lastEx = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!System.Windows.Clipboard.ContainsText())
                    return false;
                text = System.Windows.Clipboard.GetText();
                return true;
            }
            catch (Exception ex)
            {
                lastEx = ex;
                Thread.Sleep(delayMs);
            }
        }

        error = lastEx?.Message ?? "无法读取剪贴板（被其他程序占用），请稍后重试。";
        return false;
    }

    private static bool TrySetTextWin32(string text)
    {
        if (!OpenClipboard(IntPtr.Zero))
            return false;

        IntPtr hGlobal = IntPtr.Zero;
        try
        {
            if (!EmptyClipboard())
                return false;

            int bytes = (text.Length + 1) * sizeof(char);
            hGlobal = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
            if (hGlobal == IntPtr.Zero)
                return false;

            IntPtr target = GlobalLock(hGlobal);
            if (target == IntPtr.Zero)
                return false;

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, target, text.Length);
                Marshal.WriteInt16(target, text.Length * sizeof(char), 0);
            }
            finally
            {
                GlobalUnlock(hGlobal);
            }

            if (SetClipboardData(CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                return false;

            // Ownership transferred to the OS on success — do not free hGlobal.
            hGlobal = IntPtr.Zero;
            return true;
        }
        finally
        {
            if (hGlobal != IntPtr.Zero)
                GlobalFree(hGlobal);
            CloseClipboard();
        }
    }

    private static bool TryGetTextWin32(out string text, out bool hasText)
    {
        text = "";
        hasText = false;

        if (!OpenClipboard(IntPtr.Zero))
            return false;

        try
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT))
            {
                hasText = false;
                return true;
            }

            IntPtr handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
            {
                hasText = false;
                return true;
            }

            IntPtr ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero)
                return false;

            try
            {
                text = Marshal.PtrToStringUni(ptr) ?? "";
                hasText = true;
                return true;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }
}
