using System.Runtime.InteropServices;

namespace ShuangpinIme.Windows.Native;

internal static unsafe partial class Win32
{
    public const uint WS_POPUP = 0x80000000;
    public const uint WS_VISIBLE = 0x10000000;

    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;

    public const uint WM_DESTROY = 0x0002;
    public const uint WM_PAINT = 0x000F;
    public const uint WM_CLOSE = 0x0010;
    public const uint WM_ERASEBKGND = 0x0014;
    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_SETCURSOR = 0x0020;
    public const uint WM_MOUSEACTIVATE = 0x0021;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_TIMER = 0x0113;
    public const uint WM_HOTKEY = 0x0312;
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_RBUTTONUP = 0x0205;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_MOUSEWHEEL = 0x020A;
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_KEYUP = 0x0101;
    public const uint WM_SYSKEYDOWN = 0x0104;
    public const uint WM_SYSKEYUP = 0x0105;
    public const uint WM_APP = 0x8000;
    public const uint WM_TRAYICON = WM_APP + 1;

    public const int MA_NOACTIVATE = 3;

    public const int SW_HIDE = 0;
    public const int SW_SHOWNOACTIVATE = 4;

    public static readonly nint HWND_TOPMOST = -1;
    public static readonly nint HWND_NOTOPMOST = -2;

    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint WM_CHAR = 0x0102;

    public const int SM_CXSCREEN = 0;
    public const int SM_CYSCREEN = 1;
    public const int SM_CXICON = 11;
    public const int SM_CYICON = 12;
    public const int SM_CXSMICON = 49;
    public const int SM_CYSMICON = 50;

    public const uint IMAGE_ICON = 1;
    public const uint LR_DEFAULTCOLOR = 0x00000000;

    public const uint ULW_ALPHA = 0x00000002;
    public const byte AC_SRC_OVER = 0x00;
    public const byte AC_SRC_ALPHA = 0x01;

    public const uint BI_RGB = 0;
    public const uint DIB_RGB_COLORS = 0;

    public const uint MF_STRING = 0x00000000;
    public const uint MF_SEPARATOR = 0x00000800;
    public const uint MF_CHECKED = 0x00000008;
    public const uint MF_UNCHECKED = 0x00000000;
    public const uint MF_POPUP = 0x00000010;

    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_RETURNCMD = 0x0100;

    public const uint NIM_ADD = 0x00000000;
    public const uint NIM_MODIFY = 0x00000001;
    public const uint NIM_DELETE = 0x00000002;

    public const uint NIF_MESSAGE = 0x00000001;
    public const uint NIF_ICON = 0x00000002;
    public const uint NIF_TIP = 0x00000004;
    public const uint NIF_INFO = 0x00000010;
    public const uint NIIF_INFO = 0x00000001;
    public const uint NIIF_NOSOUND = 0x00000010;
    public const uint NIN_BALLOONUSERCLICK = 0x0405;

    public const int WH_KEYBOARD_LL = 13;
    public const uint LLKHF_INJECTED = 0x00000010;
    public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    public const uint EVENT_OBJECT_FOCUS = 0x8005;
    public const uint WINEVENT_OUTOFCONTEXT = 0;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    public const uint OFN_FILEMUSTEXIST = 0x00001000;
    public const uint OFN_PATHMUSTEXIST = 0x00000800;
    public const uint OFN_OVERWRITEPROMPT = 0x00000002;
    public const uint OFN_NOCHANGEDIR = 0x00000008;

    public const uint MB_OK = 0x00000000;
    public const uint MB_ICONINFORMATION = 0x00000040;
    public const uint MB_ICONERROR = 0x00000010;

    public const int IDC_ARROW = 32512;
    public const int IDC_SIZENWSE = 32642;
    public const int IDC_HAND = 32649;
    public const int IDI_APPLICATION = 32512;

    public const uint INPUT_KEYBOARD = 1;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_UNICODE = 0x0004;

    public const int VK_BACK = 0x08;
    public const int VK_TAB = 0x09;
    public const int VK_END = 0x23;
    public const int VK_HOME = 0x24;
    public const int VK_DELETE = 0x2E;
    public const int VK_RETURN = 0x0D;
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;
    public const int VK_CAPITAL = 0x14;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_SPACE = 0x20;
    public const int VK_PRIOR = 0x21; // PageUp
    public const int VK_NEXT = 0x22;  // PageDown
    public const int VK_LEFT = 0x25;
    public const int VK_UP = 0x26;
    public const int VK_RIGHT = 0x27;
    public const int VK_DOWN = 0x28;
    public const int VK_LWIN = 0x5B;
    public const int VK_RWIN = 0x5C;
    public const int VK_LSHIFT = 0xA0;
    public const int VK_RSHIFT = 0xA1;
    public const int VK_OEM_1 = 0xBA;      // ; :
    public const int VK_OEM_PLUS = 0xBB;   // = +
    public const int VK_OEM_COMMA = 0xBC;  // , <
    public const int VK_OEM_MINUS = 0xBD;  // - _
    public const int VK_OEM_PERIOD = 0xBE; // . >
    public const int VK_OEM_2 = 0xBF;      // / ?
    public const int VK_OEM_3 = 0xC0;      // ` ~
    public const int VK_OEM_4 = 0xDB;      // [ {
    public const int VK_OEM_5 = 0xDC;      // \ |
    public const int VK_OEM_6 = 0xDD;      // ] }
    public const int VK_OEM_7 = 0xDE;      // ' "

    public static readonly nint DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int CX; public int CY; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public nint hwndActive;
        public nint hwndFocus;
        public nint hwndCapture;
        public nint hwndMenuOwner;
        public nint hwndMoveSize;
        public nint hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] private fixed byte _pad[32]; // Ensure full union size matches MOUSEINPUT on x64
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        public fixed char szTip[128];
        public uint dwState;
        public uint dwStateMask;
        public fixed char szInfo[256];
        public uint uVersion;
        public fixed char szInfoTitle[64];
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OPENFILENAMEW
    {
        public uint lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public char* lpstrFilter;
        public char* lpstrCustomFilter;
        public uint nMaxCustFilter;
        public uint nFilterIndex;
        public char* lpstrFile;
        public uint nMaxFile;
        public char* lpstrFileTitle;
        public uint nMaxFileTitle;
        public char* lpstrInitialDir;
        public char* lpstrTitle;
        public uint Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public char* lpstrDefExt;
        public nint lCustData;
        public nint lpfnHook;
        public char* lpTemplateName;
        public nint pvReserved;
        public uint dwReserved;
        public uint FlagsEx;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint GetModuleHandleW(string? lpModuleName);

    public const uint LCMAP_TRADITIONAL_CHINESE = 0x04000000;

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int LCMapStringEx(
        string lpLocaleName, uint dwMapFlags,
        char* lpSrcStr, int cchSrc,
        char* lpDestStr, int cchDest,
        nint lpVersionInformation, nint lpReserved, nint sortHandle);

    public static string ToTraditionalChinese(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        char[] dst = new char[text.Length];
        fixed (char* pSrc = text)
        fixed (char* pDst = dst)
        {
            int len = LCMapStringEx("zh-CN", LCMAP_TRADITIONAL_CHINESE, pSrc, text.Length, pDst, dst.Length, 0, 0, 0);
            return len > 0 ? new string(dst, 0, len) : text;
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("user32.dll")]
    public static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial ushort RegisterClassExW(WNDCLASSEXW* lpWndClass);

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [LibraryImport("user32.dll")]
    public static partial nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [LibraryImport("user32.dll")]
    public static partial nint SetWindowLongPtrW(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("user32.dll")]
    public static partial nint DefWindowProcW(nint hWnd, uint Msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    public static partial int GetMessageW(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TranslateMessage(in MSG lpMsg);

    [LibraryImport("user32.dll")]
    public static partial nint DispatchMessageW(in MSG lpMsg);

    [LibraryImport("user32.dll")]
    public static partial void PostQuitMessage(int nExitCode);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessageW(nint hWnd, uint Msg, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateLayeredWindow(
        nint hWnd, nint hdcDst, POINT* pptDst, SIZE* psize,
        nint hdcSrc, POINT* pptSrc, uint crKey, BLENDFUNCTION* pblend, uint dwFlags);

    [StructLayout(LayoutKind.Sequential)]
    public struct PAINTSTRUCT
    {
        public nint hdc;
        public int fErase;
        public RECT rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public fixed byte rgbReserved[32];
    }

    [LibraryImport("user32.dll")]
    public static partial nint BeginPaint(nint hWnd, out PAINTSTRUCT lpPaint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPaint(nint hWnd, in PAINTSTRUCT lpPaint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InvalidateRect(nint hWnd, nint lpRect, [MarshalAs(UnmanagedType.Bool)] bool bErase);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BitBlt(nint hdc, int x, int y, int cx, int cy, nint hdcSrc, int x1, int y1, uint rop);

    public const uint SRCCOPY = 0x00CC0020;

    [LibraryImport("dwmapi.dll")]
    public static partial int DwmSetWindowAttribute(nint hwnd, uint dwAttribute, in int pvAttribute, uint cbAttribute);

    public const uint DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    public const uint DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_ROUND = 2;

    [LibraryImport("user32.dll")]
    public static partial nint GetDC(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(nint hWnd, nint hDC);

    [LibraryImport("user32.dll")]
    public static partial nint LoadCursorW(nint hInstance, nint lpCursorName);

    [LibraryImport("user32.dll")]
    public static partial nint SetCursor(nint hCursor);

    [LibraryImport("user32.dll")]
    public static partial nint LoadIconW(nint hInstance, nint lpIconName);

    [LibraryImport("user32.dll")]
    public static partial nint LoadImageW(nint hInst, nint name, uint type, int cx, int cy, uint fuLoad);

    [StructLayout(LayoutKind.Sequential)]
    public struct ICONINFO
    {
        public int fIcon;
        public uint xHotspot;
        public uint yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }

    [LibraryImport("user32.dll")]
    public static partial nint CreateIconIndirect(in ICONINFO piconinfo);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint hIcon);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateBitmap(int nWidth, int nHeight, uint nPlanes, uint nBitCount, nint lpBits);

    [LibraryImport("user32.dll")]
    public static partial nint SetCapture(nint hWnd);

    [LibraryImport("user32.dll")]
    public static partial nuint SetTimer(nint hWnd, nuint nIDEvent, uint uElapse, nint lpTimerFunc);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool KillTimer(nint hWnd, nuint nIDEvent);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReleaseCapture();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out POINT lpPoint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint hWnd, ref POINT lpPoint);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint hWnd, ref POINT lpPoint);

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll")]
    public static partial int GetClassNameW(nint hwnd, char* className, int maxCount);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    public static partial int GetWindowTextW(nint hwnd, char* text, int maxCount);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [LibraryImport("user32.dll")]
    public static partial nint SetWinEventHook(uint eventMin, uint eventMax, nint module,
        delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void> callback,
        uint processId, uint threadId, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWinEvent(nint hook);

    [LibraryImport("user32.dll")]
    public static partial short GetAsyncKeyState(int vKey);

    [LibraryImport("user32.dll")]
    public static partial short GetKeyState(int nVirtKey);

    [LibraryImport("user32.dll")]
    public static partial uint SendInput(uint nInputs, INPUT* pInputs, int cbSize);

    [LibraryImport("user32.dll")]
    public static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AppendMenuW(nint hMenu, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [LibraryImport("user32.dll")]
    public static partial uint TrackPopupMenuEx(nint hmenu, uint fuFlags, int x, int y, nint hwnd, nint lptpm);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyMenu(nint hMenu);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnregisterHotKey(nint hWnd, int id);

    [LibraryImport("user32.dll", SetLastError = true)]
    public static partial nint SetWindowsHookExW(
        int idHook, delegate* unmanaged[Stdcall]<int, nuint, nint, nint> lpfn, nint hMod, uint dwThreadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    public static partial nint CallNextHookEx(nint hhk, int nCode, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MessageBoxW(nint hWnd, string lpText, string lpCaption, uint uType);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    public static partial nint CreateDIBSection(
        nint hdc, in BITMAPINFO pbmi, uint usage, out nint ppvBits, nint hSection, uint offset);

    [LibraryImport("gdi32.dll")]
    public static partial nint SelectObject(nint hdc, nint h);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint ho);

    [LibraryImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool Shell_NotifyIconW(uint dwMessage, NOTIFYICONDATAW* lpData);

    [LibraryImport("comdlg32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetOpenFileNameW(OPENFILENAMEW* lpofn);

    [LibraryImport("comdlg32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSaveFileNameW(OPENFILENAMEW* lpofn);

    public const uint CC_RGBINIT = 0x00000001;
    public const uint CC_FULLOPEN = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct CHOOSECOLORW
    {
        public uint lStructSize;
        public nint hwndOwner;
        public nint hInstance;
        public uint rgbResult;
        public uint* lpCustColors;
        public uint Flags;
        public nint lCustData;
        public nint lpfnHook;
        public char* lpTemplateName;
    }

    [LibraryImport("comdlg32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ChooseColorW(CHOOSECOLORW* lpcc);

    private static readonly uint[] _customColorPalette =
    [
        0x00EB6325, 0x0081B910, 0x000B9EF5, 0x009948EC,
        0x00F65C8B, 0x00E9A50E, 0x00261A16, 0x00FAF8F5,
        0x00362922, 0x00F0E8E2, 0x00524034, 0x00E2D8CE,
        0x00786050, 0x00D4C8BE, 0x00FFFFFF, 0x0018181B
    ];

    public static bool PickColorDialog(nint hwndOwner, byte initR, byte initG, byte initB, out byte outR, out byte outG, out byte outB)
    {
        outR = initR; outG = initG; outB = initB;
        uint initColorRef = (uint)(initR | (initG << 8) | (initB << 16));
        fixed (uint* pCust = _customColorPalette)
        {
            var cc = new CHOOSECOLORW
            {
                lStructSize = (uint)sizeof(CHOOSECOLORW),
                hwndOwner = hwndOwner,
                rgbResult = initColorRef,
                lpCustColors = pCust,
                Flags = CC_RGBINIT | CC_FULLOPEN
            };
            if (!ChooseColorW(&cc))
                return false;
            outR = (byte)(cc.rgbResult & 0xFF);
            outG = (byte)((cc.rgbResult >> 8) & 0xFF);
            outB = (byte)((cc.rgbResult >> 16) & 0xFF);
            return true;
        }
    }

    public static readonly nint HKEY_CURRENT_USER = unchecked((nint)0x80000001);
    public const uint KEY_READ = 0x20019;
    public const uint KEY_SET_VALUE = 0x0002;
    public const uint REG_SZ = 1;
    public const uint REG_DWORD = 4;

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegOpenKeyExW(nint hKey, string lpSubKey, uint ulOptions, uint samDesired, out nint phkResult);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegQueryValueExW(nint hKey, string lpValueName, nint lpReserved, out uint lpType, nint lpData, ref uint lpcbData);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegSetValueExW(nint hKey, string lpValueName, uint reserved, uint dwType, byte* lpData, uint cbData);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int RegDeleteValueW(nint hKey, string lpValueName);

    [LibraryImport("advapi32.dll")]
    public static partial int RegCloseKey(nint hKey);

    private const string RunRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutoStartValueName = "XiaoShuangIme";
    private const string PersonalizeRegSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmRegSubKey = @"Software\Microsoft\Windows\DWM";

    public static bool IsSystemLightTheme()
    {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, PersonalizeRegSubKey, 0, KEY_READ, out nint hKey) != 0)
            return false;
        try
        {
            uint val = 0;
            uint size = sizeof(uint);
            if (RegQueryValueExW(hKey, "AppsUseLightTheme", 0, out uint type, (nint)(&val), ref size) == 0 && type == REG_DWORD)
                return val != 0;
            return false;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    public static (byte R, byte G, byte B)? GetSystemAccentColor()
    {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, DwmRegSubKey, 0, KEY_READ, out nint hKey) != 0)
            return null;
        try
        {
            uint abgr = 0;
            uint size = sizeof(uint);
            if (RegQueryValueExW(hKey, "AccentColor", 0, out uint type, (nint)(&abgr), ref size) == 0 && type == REG_DWORD)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return (r, g, b);
            }
            return null;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    public static bool IsAutoStartEnabled()
    {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, RunRegSubKey, 0, KEY_READ, out nint hKey) != 0)
            return false;
        try
        {
            uint size = 0;
            return RegQueryValueExW(hKey, AutoStartValueName, 0, out _, 0, ref size) == 0 && size > 0;
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    public static bool SetAutoStartEnabled(bool enable)
    {
        if (RegOpenKeyExW(HKEY_CURRENT_USER, RunRegSubKey, 0, KEY_SET_VALUE, out nint hKey) != 0)
            return false;
        try
        {
            if (!enable)
            {
                int res = RegDeleteValueW(hKey, AutoStartValueName);
                return res == 0 || res == 2; // 2 = ERROR_FILE_NOT_FOUND
            }
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath)) return false;
            string cmd = $"\"{exePath}\"";
            byte[] bytes = System.Text.Encoding.Unicode.GetBytes(cmd + "\0");
            fixed (byte* pBytes = bytes)
            {
                return RegSetValueExW(hKey, AutoStartValueName, 0, REG_SZ, pBytes, (uint)bytes.Length) == 0;
            }
        }
        finally
        {
            RegCloseKey(hKey);
        }
    }

    public const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll")]
    public static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    public static RECT GetWorkAreaForPoint(int x, int y)
    {
        nint hMon = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        if (hMon != 0)
        {
            var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (GetMonitorInfoW(hMon, ref mi))
                return mi.rcWork;
        }
        return new RECT { Left = 0, Top = 0, Right = GetSystemMetrics(SM_CXSCREEN), Bottom = GetSystemMetrics(SM_CYSCREEN) - 48 };
    }

    public static RECT GetWorkAreaForWindow(nint hwnd)
    {
        nint hMon = hwnd != 0 ? MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST) : 0;
        if (hMon != 0)
        {
            var mi = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (GetMonitorInfoW(hMon, ref mi))
                return mi.rcWork;
        }
        return GetWorkAreaForPoint(0, 0);
    }

    public static int GET_X_LPARAM(nint lp) => (short)(lp & 0xFFFF);
    public static int GET_Y_LPARAM(nint lp) => (short)((lp >> 16) & 0xFFFF);
    public static short GET_WHEEL_DELTA_WPARAM(nuint wp) => (short)((wp >> 16) & 0xFFFF);
    public static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
    public static bool IsCapsLockOn() => (GetKeyState(VK_CAPITAL) & 0x0001) != 0;

    public const uint CF_TEXT = 1;
    public const uint CF_DIB = 8;
    public const uint CF_UNICODETEXT = 13;
    public const uint CF_HDROP = 15;
    public const uint CF_DIBV5 = 17;
    public const uint GMEM_MOVEABLE = 0x0002;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    public static partial nint GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll")]
    public static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport("user32.dll")]
    public static partial uint EnumClipboardFormats(uint format);

    [LibraryImport("user32.dll")]
    public static partial uint GetClipboardSequenceNumber();

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterClipboardFormatW(string lpszFormat);

    [LibraryImport("kernel32.dll")]
    public static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll")]
    public static partial nint GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(nint hMem);

    [LibraryImport("kernel32.dll")]
    public static partial nuint GlobalSize(nint hMem);

    [LibraryImport("kernel32.dll")]
    public static partial nint GlobalFree(nint hMem);

    public sealed record ClipboardBackup(List<(uint Format, byte[] Data)> Items, uint SequenceAfterWrite);

    private static bool TryOpenClipboardWithRetry(nint owner)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            if (OpenClipboard(owner)) return true;
            Thread.Sleep(8);
        }
        return false;
    }

    private static bool IsSafeMemoryClipboardFormat(uint format) =>
        format is CF_TEXT or CF_UNICODETEXT or CF_DIB or CF_DIBV5 or CF_HDROP or >= 0xC000;

    private static bool SetGlobalBytes(uint format, ReadOnlySpan<byte> bytes)
    {
        nint hMem = GlobalAlloc(GMEM_MOVEABLE, (nuint)bytes.Length);
        if (hMem == 0) return false;
        nint ptr = GlobalLock(hMem);
        if (ptr == 0) { GlobalFree(hMem); return false; }
        try
        {
            bytes.CopyTo(new Span<byte>((void*)ptr, bytes.Length));
        }
        finally
        {
            GlobalUnlock(hMem);
        }
        if (SetClipboardData(format, hMem) == 0)
        {
            GlobalFree(hMem);
            return false;
        }
        return true;
    }

    public static string? TryReadClipboardText(nint owner)
    {
        if (!TryOpenClipboardWithRetry(owner)) return null;
        try
        {
            nint hMem = GetClipboardData(CF_UNICODETEXT);
            if (hMem == 0) return null;
            nuint size = GlobalSize(hMem);
            if (size < 2 || size > 1024 * 1024) return null;
            nint ptr = GlobalLock(hMem);
            if (ptr == 0) return null;
            try
            {
                return Marshal.PtrToStringUni(ptr);
            }
            finally
            {
                GlobalUnlock(hMem);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static bool TryWriteTransientClipboardText(nint owner, string text, out ClipboardBackup? backup)
    {
        backup = null;
        if (!TryOpenClipboardWithRetry(owner)) return false;

        var saved = new List<(uint Format, byte[] Data)>();
        uint excludeFmt = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        uint historyFmt = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        uint cloudFmt = RegisterClipboardFormatW("CanUploadToCloudClipboard");
        try
        {
            // Snapshot existing memory-backed clipboard formats (skip GDI handles / delayed render / huge payloads).
            const nuint maxBackupBytes = 8 * 1024 * 1024;
            nuint totalBytes = 0;
            uint fmt = 0;
            while ((fmt = EnumClipboardFormats(fmt)) != 0)
            {
                if (!IsSafeMemoryClipboardFormat(fmt) || fmt == excludeFmt || fmt == historyFmt || fmt == cloudFmt)
                    continue;
                nint hExisting = GetClipboardData(fmt);
                if (hExisting == 0) continue;
                nuint sz = GlobalSize(hExisting);
                if (sz == 0 || sz > maxBackupBytes || totalBytes + sz > maxBackupBytes) continue;
                nint ptr = GlobalLock(hExisting);
                if (ptr == 0) continue;
                try
                {
                    var copy = new byte[(int)sz];
                    new ReadOnlySpan<byte>((void*)ptr, (int)sz).CopyTo(copy);
                    saved.Add((fmt, copy));
                    totalBytes += sz;
                }
                finally
                {
                    GlobalUnlock(hExisting);
                }
            }

            if (!EmptyClipboard()) return false;

            byte[] utf16 = System.Text.Encoding.Unicode.GetBytes(text + "\0");
            if (!SetGlobalBytes(CF_UNICODETEXT, utf16)) return false;

            // Keep transient voice text out of Windows Clipboard History (Win+V) and cloud sync.
            Span<byte> zero = stackalloc byte[4];
            Span<byte> one = [1, 0, 0, 0];
            if (excludeFmt != 0) SetGlobalBytes(excludeFmt, one);
            if (historyFmt != 0) SetGlobalBytes(historyFmt, zero);
            if (cloudFmt != 0) SetGlobalBytes(cloudFmt, zero);
        }
        finally
        {
            CloseClipboard();
        }

        backup = new ClipboardBackup(saved, GetClipboardSequenceNumber());
        return true;
    }

    public static void RestoreClipboardBackup(nint owner, ClipboardBackup? backup)
    {
        if (backup == null) return;
        // Never overwrite if the user copied something new in the meantime.
        if (GetClipboardSequenceNumber() != backup.SequenceAfterWrite) return;
        if (!TryOpenClipboardWithRetry(owner)) return;
        try
        {
            if (GetClipboardSequenceNumber() != backup.SequenceAfterWrite) return;
            if (!EmptyClipboard()) return;
            foreach (var (fmt, data) in backup.Items)
                SetGlobalBytes(fmt, data);
        }
        finally
        {
            CloseClipboard();
        }
    }

    public static bool SendPasteChord()
    {
        var inputs = stackalloc INPUT[4];
        inputs[0] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)VK_CONTROL, dwFlags = 0 } } };
        inputs[1] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = 'V', dwFlags = 0 } } };
        inputs[2] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = 'V', dwFlags = KEYEVENTF_KEYUP } } };
        inputs[3] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = (ushort)VK_CONTROL, dwFlags = KEYEVENTF_KEYUP } } };
        return SendInput(4, inputs, sizeof(INPUT)) == 4;
    }

    public static void SendMaskKey()
    {
        var inputs = stackalloc INPUT[2];
        inputs[0] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = 0xE8, dwFlags = 0 } } };
        inputs[1] = new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = 0xE8, dwFlags = KEYEVENTF_KEYUP } } };
        SendInput(2, inputs, sizeof(INPUT));
    }

    public static bool IsQtWindow(nint hwnd)
    {
        if (hwnd == 0) return false;
        char* buf = stackalloc char[64];
        int len = GetClassNameW(hwnd, buf, 64);
        return len >= 2 && buf[0] == 'Q' && buf[1] == 't';
    }

    /// <summary>
    /// Deliver BMP characters via WM_CHAR directly to Qt5/Qt6 windows (e.g. WeChat 4.0).
    /// Qt's QWindowsKeyMapper handles WM_CHAR directly without touching key_recorder[VK_PACKET],
    /// avoiding the bug where fullwidth punctuation (， / ？) replaces the next typed character.
    /// </summary>
    public static bool SendWmCharText(nint hwnd, string text)
    {
        if (hwnd == 0 || string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < text.Length; i++)
            if (char.IsSurrogate(text[i])) return false;

        for (int i = 0; i < text.Length; i++)
        {
            if (!PostMessageW(hwnd, WM_CHAR, text[i], 1))
                return false;
        }
        return true;
    }

    public static bool SendUnicodeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        int count = text.Length * 2;
        var inputs = stackalloc INPUT[count];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            inputs[i * 2] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE }
                }
            };
            inputs[i * 2 + 1] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new INPUTUNION
                {
                    ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP }
                }
            };
        }
        return SendInput((uint)count, inputs, sizeof(INPUT)) == (uint)count;
    }

    /// <summary>
    /// Safe fallback when clipboard paste is unavailable: splits at punctuation and yields briefly
    /// so Qt/Electron message queues do not mis-pair WM_CHAR after fullwidth punctuation.
    /// </summary>
    public static bool SendUnicodeTextSafe(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            bool isPunct = c is '，' or '。' or '？' or '！' or '；' or '：' or '、' or ',' or '.' or '?' or '!' or ';' or ':';
            if (isPunct || i - start >= 8)
            {
                if (i > start)
                {
                    if (!SendUnicodeText(text.Substring(start, i - start))) return false;
                    Thread.Sleep(6);
                }
                if (!SendUnicodeText(text.Substring(i, 1))) return false;
                Thread.Sleep(isPunct ? 12 : 6);
                start = i + 1;
            }
        }
        if (start < text.Length)
            return SendUnicodeText(text.Substring(start));
        return true;
    }
}
