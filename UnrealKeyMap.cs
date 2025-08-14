using System.Globalization;
using System.Runtime.InteropServices;

namespace UEInputRebind;

partial class UnrealKeyMap
{
    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static partial uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

    [LibraryImport("user32.dll", EntryPoint = "LoadKeyboardLayoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr LoadKeyboardLayout(string pwszKLID, uint Flags);

    [LibraryImport("user32.dll", EntryPoint = "UnloadKeyboardLayout")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnloadKeyboardLayout(IntPtr dwhkl);

    [LibraryImport("user32.dll", EntryPoint = "VkKeyScanExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial short VkKeyScanEx(char ch, IntPtr dwhkl);

    const uint MAPVK_VK_TO_CHAR = 2;
    const uint MAPVK_VK_TO_VSC_EX = 4;

    public static Dictionary<uint, string> GetUnrealMap(CultureInfo culture)
    {
        var hkl = LoadKeyboardLayout(culture.LCID.ToString("X8"), 0);
        if (hkl == IntPtr.Zero)
        {
            return [];
        }

        var result = new Dictionary<uint, string>();

        void HandleVk(Keys key, string name)
        {
            var vsc = MapVirtualKeyEx((uint)key, MAPVK_VK_TO_VSC_EX, hkl);
            if (vsc != 0 && !result.ContainsKey(vsc))
            {
                result[vsc] = name;
            }
        }

        void HandleChar(char ch, string name)
        {
            var vk = VkKeyScanEx(ch, hkl);
            if (vk != -1)
            {
                HandleVk((Keys)vk, name);
            }
        }

        void HandleOemVk(Keys key)
        {
            var ch = MapVirtualKeyEx((uint)key, MAPVK_VK_TO_CHAR, hkl);
            if (ch != 0)
            {
                HandleChar((char)ch, $"{(char)ch}");
            }
        }

        try
        {
            HandleChar('0', "Zero");
            HandleChar('1', "One");
            HandleChar('2', "Two");
            HandleChar('3', "Three");
            HandleChar('4', "Four");
            HandleChar('5', "Five");
            HandleChar('6', "Six");
            HandleChar('7', "Seven");
            HandleChar('8', "Eight");
            HandleChar('9', "Nine");
            HandleChar('A', "A");
            HandleChar('B', "B");
            HandleChar('C', "C");
            HandleChar('D', "D");
            HandleChar('E', "E");
            HandleChar('F', "F");
            HandleChar('G', "G");
            HandleChar('H', "H");
            HandleChar('I', "I");
            HandleChar('J', "J");
            HandleChar('K', "K");
            HandleChar('L', "L");
            HandleChar('M', "M");
            HandleChar('N', "N");
            HandleChar('O', "O");
            HandleChar('P', "P");
            HandleChar('Q', "Q");
            HandleChar('R', "R");
            HandleChar('S', "S");
            HandleChar('T', "T");
            HandleChar('U', "U");
            HandleChar('V', "V");
            HandleChar('W', "W");
            HandleChar('X', "X");
            HandleChar('Y', "Y");
            HandleChar('Z', "Z");
            HandleChar('a', "A");
            HandleChar('b', "B");
            HandleChar('c', "C");
            HandleChar('d', "D");
            HandleChar('e', "E");
            HandleChar('f', "F");
            HandleChar('g', "G");
            HandleChar('h', "H");
            HandleChar('i', "I");
            HandleChar('j', "J");
            HandleChar('k', "K");
            HandleChar('l', "L");
            HandleChar('m', "M");
            HandleChar('n', "N");
            HandleChar('o', "O");
            HandleChar('p', "P");
            HandleChar('q', "Q");
            HandleChar('r', "R");
            HandleChar('s', "S");
            HandleChar('t', "T");
            HandleChar('u', "U");
            HandleChar('v', "V");
            HandleChar('w', "W");
            HandleChar('x', "X");
            HandleChar('y', "Y");
            HandleChar('z', "Z");
            HandleChar(';', "Semicolon");
            HandleChar('=', "Equals");
            HandleChar(',', "Comma");
            HandleChar('-', "Hyphen");
            HandleChar('.', "Period");
            HandleChar('/', "Slash");
            HandleChar('`', "Tilde");
            HandleChar('[', "LeftBracket");
            HandleChar('\\', "Backslash");
            HandleChar(']', "RightBracket");
            HandleChar('\'', "Apostrophe");
            HandleChar(' ', "SpaceBar");
            HandleChar('&', "Ampersand");
            HandleChar('*', "Asterix");
            HandleChar('^', "Caret");
            HandleChar(':', "Colon");
            HandleChar('$', "Dollar");
            HandleChar('!', "Exclamation");
            HandleChar('(', "LeftParantheses");
            HandleChar(')', "RightParantheses");
            HandleChar('"', "Quote");
            HandleChar('_', "Underscore");
            HandleChar((char)224, "A_AccentGrave");
            HandleChar((char)231, "C_Cedille");
            HandleChar((char)233, "E_AccentAigu");
            HandleChar((char)232, "E_AccentGrave");
            HandleChar((char)167, "Section");

            HandleVk(Keys.Back, "BackSpace");
            HandleVk(Keys.Tab, "Tab");
            HandleVk(Keys.Return, "Enter");
            HandleVk(Keys.Pause, "Pause");
            HandleVk(Keys.Capital, "CapsLock");
            HandleVk(Keys.Escape, "Escape");
            HandleVk(Keys.Space, "SpaceBar");
            HandleVk(Keys.Prior, "PageUp");
            HandleVk(Keys.Next, "PageDown");
            HandleVk(Keys.End, "End");
            HandleVk(Keys.Home, "Home");
            HandleVk(Keys.Left, "Left");
            HandleVk(Keys.Up, "Up");
            HandleVk(Keys.Right, "Right");
            HandleVk(Keys.Down, "Down");
            HandleVk(Keys.Insert, "Insert");
            HandleVk(Keys.Delete, "Delete");
            HandleVk(Keys.NumPad0, "NumPadZero");
            HandleVk(Keys.NumPad1, "NumPadOne");
            HandleVk(Keys.NumPad2, "NumPadTwo");
            HandleVk(Keys.NumPad3, "NumPadThree");
            HandleVk(Keys.NumPad4, "NumPadFour");
            HandleVk(Keys.NumPad5, "NumPadFive");
            HandleVk(Keys.NumPad6, "NumPadSix");
            HandleVk(Keys.NumPad7, "NumPadSeven");
            HandleVk(Keys.NumPad8, "NumPadEight");
            HandleVk(Keys.NumPad9, "NumPadNine");
            HandleVk(Keys.Multiply, "Multiply");
            HandleVk(Keys.Add, "Add");
            HandleVk(Keys.Subtract, "Subtract");
            HandleVk(Keys.Decimal, "Decimal");
            HandleVk(Keys.Divide, "Divide");
            HandleVk(Keys.F1, "F1");
            HandleVk(Keys.F2, "F2");
            HandleVk(Keys.F3, "F3");
            HandleVk(Keys.F4, "F4");
            HandleVk(Keys.F5, "F5");
            HandleVk(Keys.F6, "F6");
            HandleVk(Keys.F7, "F7");
            HandleVk(Keys.F8, "F8");
            HandleVk(Keys.F9, "F9");
            HandleVk(Keys.F10, "F10");
            HandleVk(Keys.F11, "F11");
            HandleVk(Keys.F12, "F12");
            HandleVk(Keys.NumLock, "NumLock");
            HandleVk(Keys.Scroll, "ScrollLock");
            HandleVk(Keys.LShiftKey, "LeftShift");
            HandleVk(Keys.RShiftKey, "RightShift");
            HandleVk(Keys.LControlKey, "LeftControl");
            HandleVk(Keys.RControlKey, "RightControl");
            HandleVk(Keys.LMenu, "LeftAlt");
            HandleVk(Keys.RMenu, "RightAlt");
            HandleVk(Keys.LWin, "LeftCommand");
            HandleVk(Keys.RWin, "RightCommand");
            HandleVk(Keys.Apps, "Menu");

            HandleOemVk(Keys.Oem1);
            HandleOemVk(Keys.Oem2);
            HandleOemVk(Keys.Oem3);
            HandleOemVk(Keys.Oem4);
            HandleOemVk(Keys.Oem5);
            HandleOemVk(Keys.Oem6);
            HandleOemVk(Keys.Oem7);
            HandleOemVk(Keys.Oem8);
            HandleOemVk(Keys.Oemplus);
            HandleOemVk(Keys.Oemcomma);
            HandleOemVk(Keys.OemMinus);
            HandleOemVk(Keys.OemPeriod);
            HandleOemVk(Keys.Oem102);
        }
        finally
        {
            UnloadKeyboardLayout(hkl);
        }

        return result;
    }
}
