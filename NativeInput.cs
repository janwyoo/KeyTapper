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
