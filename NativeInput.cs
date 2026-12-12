using System;
using System.Runtime.InteropServices;

namespace KeyTapper;

/// <summary>
/// 用 SendInput 注入一次“按下 + 抬起”。使用扫描码而不是字符，
/// 这样在中文输入法、游戏等场景下也按的是物理按键。
/// </summary>
internal static class NativeInput
{
    private const uint InputKeyboard = 1;
    private const uint KeyEventFExtended = 0x0001;
    private const uint KeyEventFKeyUp = 0x0002;
    private const uint KeyEventFScanCode = 0x0008;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public HardwareInput Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HardwareInput
    {
        public uint Msg;
        public ushort ParamL;
        public ushort ParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("winmm.dll")]
    public static extern uint timeBeginPeriod(uint ms);

    [DllImport("winmm.dll")]
    public static extern uint timeEndPeriod(uint ms);

    public static void Down(int virtualKey) => Send(virtualKey, false);

    public static void Up(int virtualKey) => Send(virtualKey, true);

    /// <summary>按下并立刻抬起（仅在不需要按住时长时使用）。</summary>
    public static void Press(int virtualKey)
    {
        Send(virtualKey, false);
        Send(virtualKey, true);
    }

    private static void Send(int virtualKey, bool keyUp)
    {
        if (virtualKey <= 0 || virtualKey >= 0xFF)
        {
            return;
        }

        ushort scan = (ushort)MapVirtualKey((uint)virtualKey, 0); // MAPVK_VK_TO_VSC
        uint flags = scan == 0 ? 0 : KeyEventFScanCode;
        if (IsExtendedKey(virtualKey))
        {
            flags |= KeyEventFExtended;
        }

        var ev = new Input
        {
            Type = InputKeyboard,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = scan == 0 ? (ushort)virtualKey : (ushort)0,
                    ScanCode = scan,
                    Flags = flags,
                },
            },
        };

        if (keyUp)
        {
            ev.Data.Keyboard.Flags = flags | KeyEventFKeyUp;
        }

        SendInput(1, new[] { ev }, Marshal.SizeOf<Input>());
    }

    // ───────────── 后台模式：PostMessage 直接投递到目标窗口，不抢焦点 ─────────────

    private const uint WmKeyDown = 0x0100;
    private const uint WmKeyUp = 0x0101;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    public static IntPtr ForegroundWindow() => GetForegroundWindow();

    public static bool WindowExists(IntPtr hWnd) => hWnd != IntPtr.Zero && IsWindow(hWnd);

    public static uint OwnerProcessId(IntPtr hWnd)
    {
        GetWindowThreadProcessId(hWnd, out var pid);
        return pid;
    }

    public static string WindowTitle(IntPtr hWnd)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    public static string WindowClass(IntPtr hWnd)
    {
        var sb = new System.Text.StringBuilder(128);
        GetClassName(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>桌面、任务栏等系统外壳窗口，不适合当作目标。</summary>
    public static bool IsShellWindow(IntPtr hWnd)
    {
        var cls = WindowClass(hWnd);
        return cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>目标窗口当前拥有键盘焦点的子窗口（需要目标在前台时调用才有值）。</summary>
    public static IntPtr FocusChildOf(IntPtr top)
    {
        var tid = GetWindowThreadProcessId(top, out _);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        return tid != 0 && GetGUIThreadInfo(tid, ref info) ? info.Focus : IntPtr.Zero;
    }

    /// <summary>
    /// 选出真正接收按键的窗口：先看目标线程当前的焦点窗口，其次是锁定时记下的焦点子窗口，
    /// 都不可用就退回顶层窗口。
    /// </summary>
    public static IntPtr ResolveReceiver(IntPtr top, IntPtr lockedChild)
    {
        var live = FocusChildOf(top);
        if (live != IntPtr.Zero && IsWindow(live))
        {
            return live;
        }

        return lockedChild != IntPtr.Zero && IsWindow(lockedChild) ? lockedChild : top;
    }

    public static void PostDown(IntPtr top, IntPtr lockedChild, int virtualKey)
        => PostKey(ResolveReceiver(top, lockedChild), virtualKey, false);

    public static void PostUp(IntPtr top, IntPtr lockedChild, int virtualKey)
        => PostKey(ResolveReceiver(top, lockedChild), virtualKey, true);

    /// <summary>直接投递到指定窗口（测试用）。</summary>
    public static void PostKey(IntPtr hwnd, int virtualKey, bool keyUp)
    {
        if (hwnd == IntPtr.Zero || virtualKey <= 0 || virtualKey >= 0xFF)
        {
            return;
        }

        var scan = MapVirtualKey((uint)virtualKey, 0);
        long lParam = 1 | ((long)scan << 16);
        if (IsExtendedKey(virtualKey))
        {
            lParam |= 1L << 24;
        }

        if (keyUp)
        {
            lParam |= (1L << 30) | (1L << 31); // 前一状态=按下，转换状态=松开
            PostMessage(hwnd, WmKeyUp, (IntPtr)virtualKey, (IntPtr)(int)(uint)lParam);
            return;
        }

        PostMessage(hwnd, WmKeyDown, (IntPtr)virtualKey, (IntPtr)(int)(uint)lParam);

        // 不再额外补 WM_CHAR：目标的消息循环里 TranslateMessage 会把 WM_KEYDOWN 翻译成 WM_CHAR，
        // 再补一条会让文本框里出现重复字符。
    }

    private static bool IsExtendedKey(int vk) => vk switch
    {
        0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x27 or 0x28 => true, // PageUp/Down, Home/End, 方向键
        0x2C or 0x2D or 0x2E => true,                                        // PrintScreen, Insert, Delete
        0x5B or 0x5C or 0x5D => true,                                        // 左/右 Win, 菜单键
        0x6F or 0x90 => true,                                                // 小键盘除号, NumLock
        0xA3 or 0xA5 => true,                                                // 右 Ctrl, 右 Alt
        _ => false,
    };
}
