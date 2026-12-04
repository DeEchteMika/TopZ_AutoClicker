using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using TopZ_AutoClicker.Core;
using static TopZ_AutoClicker.Native.NativeMethods;

namespace TopZ_AutoClicker.Input;

/// <summary>
/// Sends mouse and keyboard input through SendInput.
/// Every event is tagged with <see cref="ExtraInfoTag"/> so the app can recognise its own input later.
/// </summary>
public static class InputSender
{
    /// <summary>Marker put in dwExtraInfo of every event this app sends ("TOPZ").</summary>
    public static readonly IntPtr ExtraInfoTag = new(0x544F505A);

    private static readonly int InputSize = Marshal.SizeOf<INPUT>();

    /// <summary>Moves the cursor to a point in physical screen pixels.</summary>
    public static void MoveTo(int x, int y)
    {
        if (!SetCursorPos(x, y))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not move the cursor.");
    }

    public static void Click(MouseButtonKind button, ClickKind clickType)
    {
        var (down, up) = button switch
        {
            MouseButtonKind.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            MouseButtonKind.Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        };

        var inputs = clickType == ClickKind.Double
            ? new[] { Mouse(down), Mouse(up), Mouse(down), Mouse(up) }
            : new[] { Mouse(down), Mouse(up) };

        Send(inputs);
    }

    /// <summary>Turns the mouse wheel by a number of notches at the cursor.</summary>
    public static void Scroll(int notches, bool down)
    {
        var delta = WHEEL_DELTA * Math.Max(0, notches) * (down ? -1 : 1);
        var input = Mouse(MOUSEEVENTF_WHEEL);
        input.U.mi.mouseData = unchecked((uint)delta);
        Send(new[] { input });
    }

    /// <summary>
    /// Types one character as Unicode input, so any character works whatever the keyboard layout.
    /// A line break presses Enter and a tab presses Tab, which programs handle more reliably.
    /// </summary>
    public static void TypeChar(string character)
    {
        switch (character)
        {
            case "\r\n" or "\r" or "\n":
                PressKey(new KeyCombo(0x0D));
                return;
            case "\t":
                PressKey(new KeyCombo(0x09));
                return;
        }

        // Characters outside the basic range (like emoji) are two UTF-16 units: send them in one go.
        var inputs = new List<INPUT>();
        foreach (var unit in character) inputs.Add(Unicode(unit, keyUp: false));
        foreach (var unit in character) inputs.Add(Unicode(unit, keyUp: true));
        Send(inputs.ToArray());
    }

    /// <summary>Splits text into what <see cref="TypeChar"/> types at once: whole characters, and "\r\n" as one line break.</summary>
    public static IEnumerable<string> SplitForTyping(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                yield return "\r\n";
                i++;
            }
            else if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                yield return text.Substring(i, 2);
                i++;
            }
            else
            {
                yield return text[i].ToString();
            }
        }
    }

    private static INPUT Unicode(char c, bool keyUp) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion
        {
            ki = new KEYBDINPUT
            {
                wVk = 0,
                wScan = c,
                dwFlags = KEYEVENTF_UNICODE | (keyUp ? KEYEVENTF_KEYUP : 0),
                dwExtraInfo = ExtraInfoTag,
            },
        },
    };

    /// <summary>Presses and releases a key, with its modifiers held around it.</summary>
    public static void PressKey(KeyCombo combo)
    {
        var inputs = new List<INPUT>();
        foreach (var vk in ModifierKeysOf(combo)) inputs.Add(Key(vk, keyUp: false));
        inputs.Add(Key((ushort)combo.VirtualKey, keyUp: false));
        inputs.Add(Key((ushort)combo.VirtualKey, keyUp: true));
        foreach (var vk in ModifierKeysOf(combo).Reverse()) inputs.Add(Key(vk, keyUp: true));
        Send(inputs.ToArray());
    }

    /// <summary>Puts the modifiers and the key down (and leaves them down).</summary>
    public static void HoldKeyDown(KeyCombo combo, bool includeModifiers)
    {
        var inputs = new List<INPUT>();
        if (includeModifiers)
            foreach (var vk in ModifierKeysOf(combo)) inputs.Add(Key(vk, keyUp: false));
        inputs.Add(Key((ushort)combo.VirtualKey, keyUp: false));
        Send(inputs.ToArray());
    }

    /// <summary>Releases the key and its modifiers. Safe to call when they are not down.</summary>
    public static void ReleaseKey(KeyCombo combo)
    {
        var inputs = new List<INPUT> { Key((ushort)combo.VirtualKey, keyUp: true) };
        foreach (var vk in ModifierKeysOf(combo).Reverse()) inputs.Add(Key(vk, keyUp: true));
        Send(inputs.ToArray());
    }

    /// <summary>True when Windows reports the key or one of its modifiers as down.</summary>
    public static bool IsAnyDown(KeyCombo combo) =>
        ModifierKeysOf(combo).Append((ushort)combo.VirtualKey).Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);

    private static IEnumerable<ushort> ModifierKeysOf(KeyCombo combo)
    {
        if (combo.Modifiers.HasFlag(ModifierKeys.Control)) yield return 0x11; // VK_CONTROL
        if (combo.Modifiers.HasFlag(ModifierKeys.Shift)) yield return 0x10;   // VK_SHIFT
        if (combo.Modifiers.HasFlag(ModifierKeys.Alt)) yield return 0x12;     // VK_MENU
        if (combo.Modifiers.HasFlag(ModifierKeys.Windows)) yield return 0x5B; // VK_LWIN
    }

    private static void Send(INPUT[] inputs)
    {
        var sent = SendInput((uint)inputs.Length, inputs, InputSize);
        if (sent != inputs.Length)
        {
            // Usually UIPI: Windows blocks input to a window that runs as administrator
            // when this app does not.
            throw new InputBlockedException(Marshal.GetLastWin32Error());
        }
    }

    private static INPUT Mouse(uint flags) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion
        {
            mi = new MOUSEINPUT { dwFlags = flags, dwExtraInfo = ExtraInfoTag },
        },
    };

    private static INPUT Key(ushort vk, bool keyUp)
    {
        uint flags = keyUp ? KEYEVENTF_KEYUP : 0;
        if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;

        return new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    // Fill in the scan code too: some programs read that instead of the virtual key.
                    wScan = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                    dwExtraInfo = ExtraInfoTag,
                },
            },
        };
    }

    private static bool IsExtendedKey(ushort vk) => vk is
        0x21 or 0x22 or 0x23 or 0x24 or // Page Up, Page Down, End, Home
        0x25 or 0x26 or 0x27 or 0x28 or // arrows
        0x2C or 0x2D or 0x2E or         // Print Screen, Insert, Delete
        0x5B or 0x5C or 0x5D or         // Left Win, Right Win, Apps
        0x6F or 0x90 or                 // Num /, Num Lock
        0xA3 or 0xA5;                   // Right Ctrl, Right Alt
}

/// <summary>Thrown when Windows refuses the input, usually because the target window runs as administrator.</summary>
public sealed class InputBlockedException(int win32Error)
    : Exception("Windows blocked the input. If the target program runs as administrator, start TopZ AutoClicker as administrator too.")
{
    public int Win32Error { get; } = win32Error;
}
