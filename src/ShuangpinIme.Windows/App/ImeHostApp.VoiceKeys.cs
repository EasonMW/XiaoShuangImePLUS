using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    internal bool VoiceInstalled { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory,"voice","XiaoShuangVoice.exe"));
    private nint _voiceMouse;
    private uint _heldVoiceKey, _reviewKey;
    private long _heldSince;
    internal bool VoiceKeyActive => _config.VoiceKey is 5 or 6 ? _voiceMouse != 0 : _hHook != 0;
    internal string VoiceShortcut => KeyTitle(_config.VoiceModifiers, _config.VoiceKey);

    internal static uint Modifier(uint key) => key switch
    {
        160 or 161 or 16 => MOD_SHIFT, 162 or 163 or 17 => MOD_CONTROL,
        164 or 165 or 18 => MOD_ALT, 91 or 92 => 8, _ => 0
    };
    internal static uint CurrentMods() =>
        (IsKeyDown(VK_CONTROL) ? MOD_CONTROL : 0) | (IsKeyDown(VK_MENU) ? MOD_ALT : 0) |
        (IsKeyDown(VK_SHIFT) ? MOD_SHIFT : 0) | (IsKeyDown(VK_LWIN) || IsKeyDown(VK_RWIN) ? 8u : 0);

    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint map);
    [DllImport("user32.dll")] private static extern unsafe int GetKeyNameTextW(int code, char* text, int size);
    internal static unsafe string KeyTitle(uint mods, uint key)
    {
        string prefix = ((mods & 8) != 0 ? "Win + " : "") + ((mods & MOD_CONTROL) != 0 ? "Ctrl + " : "") +
            ((mods & MOD_ALT) != 0 ? "Alt + " : "") + ((mods & MOD_SHIFT) != 0 ? "Shift + " : "");
        string name = key switch
        {
            5 => "鼠标侧键 1", 6 => "鼠标侧键 2", 160 => "左 Shift", 161 => "右 Shift",
            162 => "左 Ctrl", 163 => "右 Ctrl", 164 => "左 Alt", 165 => "右 Alt",
            19 => "Pause", 20 => "Caps Lock", 44 => "Print Screen", 145 => "Scroll Lock",
            33 => "Page Up", 34 => "Page Down", 35 => "End", 36 => "Home",
            37 => "←", 38 => "↑", 39 => "→", 40 => "↓", 45 => "Insert", 46 => "Delete",
            91 => "左 Win", 92 => "右 Win", 93 => "菜单",
            166 => "浏览器后退", 167 => "浏览器前进", 168 => "浏览器刷新", 169 => "浏览器停止",
            170 => "浏览器搜索", 171 => "浏览器收藏", 172 => "浏览器主页",
            173 => "静音", 174 => "音量减", 175 => "音量加", 176 => "下一首",
            177 => "上一首", 178 => "停止播放", 180 => "邮件", 181 => "媒体选择",
            179 => "播放 / 暂停", 182 => "启动应用 1", 183 => "启动应用 2",
            >= 112 and <= 135 => $"F{key - 111}", >= 48 and <= 57 or >= 65 and <= 90 => ((char)key).ToString(),
            _ => ""
        };
        if (name == "")
        {
            char* buffer = stackalloc char[80];
            int n = GetKeyNameTextW((int)MapVirtualKeyW(key,0) << 16,buffer,80);
            name = n > 0 ? new string(buffer,0,n) : $"VK {key:X2}";
        }
        return prefix + name;
    }

    internal bool VoiceConflict(uint mods,uint key)
    {
        if (key is 5 or 6 || Modifier(key) != 0) return false;
        if (!RegisterHotKey(_hudHwnd, 81, mods | MOD_NOREPEAT, key)) return true;
        UnregisterHotKey(_hudHwnd,81);
        return false;
    }

    internal string SetVoiceShortcut(uint mods, uint key)
    {
        if (key is < 5 or > 254 || mods > 15) return "未识别按键，请换一个";
        var old = (_config.VoiceModifiers, _config.VoiceKey);
        (_config.VoiceModifiers, _config.VoiceKey) = (mods,key);
        if (VoiceKeyActive && TrySaveConfig()) return $"已绑定 {VoiceShortcut}  ·  VK 0x{key:X2}";
        (_config.VoiceModifiers, _config.VoiceKey) = old;
        return "按键监听或配置写入失败，已保留原快捷键";
    }

    private unsafe void InstallVoiceHooks()
    {
        if (!VoiceInstalled) return;
        _voiceMouse = SetWindowsHookExW(14, &MouseVoiceProc, _hInstance, 0);
    }
    private void UninstallVoiceHooks()
    {
        if (_voiceMouse != 0) UnhookWindowsHookEx(_voiceMouse);
        _voiceMouse = 0;
        if (_voiceWindow != 0) DestroyWindow(_voiceWindow);
        _voiceWindow = 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe nint MouseVoiceProc(int code, nuint msg, nint data)
    {
        if (code >= 0 && msg is 0x020B or 0x020C && _instance is { } host)
        {
            var raw = (uint*)data;
            if ((raw[3] & 1) == 0 && host.HandleVoiceKey((raw[2] >> 16) == 1 ? 5u : 6u, msg == 0x020B)) return 1;
        }
        return CallNextHookEx(0,code,msg,data);
    }

    private bool HandleVoiceKey(uint key, bool down)
    {
        if (!VoiceInstalled) return false;
        if (_settingsWindow.CaptureVoiceKey(key,down)) return true;
        if (_reviewKey == key && key != 0)
        {
            if (!down) _reviewKey = 0;
            return true;
        }
        if (down && _pendingText != null && key is VK_RETURN or VK_ESCAPE)
        {
            _reviewKey = key;
            PostMessageW(_hudHwnd,WM_APP+92,key == VK_RETURN ? 3u : 4u,0);
            return true;
        }
        if (_heldVoiceKey != 0 && key == _heldVoiceKey)
        {
            if (!down)
            {
                _heldVoiceKey = 0;
                if (EndOnRelease(_config.VoiceTrigger, Environment.TickCount64 - _heldSince, _config.VoiceHoldMs))
                    PostMessageW(_hudHwnd,WM_APP+92,2,0);
            }
            return true;
        }
        if (!down || key != _config.VoiceKey || !_config.ImeEnabled || _pendingText != null ||
            (CurrentMods() & ~Modifier(key)) != _config.VoiceModifiers) return false;
        // Mask solo Alt/Win release so the target app (e.g. WeChat/Qt) does not activate menu focus.
        if ((_config.VoiceModifiers & (MOD_ALT | 8u)) != 0) SendMaskKey();
        _heldVoiceKey = key;
        _heldSince = Environment.TickCount64;
        PostMessageW(_hudHwnd,WM_APP+92,1,0);
        return true;
    }

    internal static bool EndOnRelease(int trigger, long elapsed, int threshold) =>
        trigger == 1 || trigger == 2 && elapsed >= threshold;

    private void HandleVoiceAction(int action)
    {
        if (action is 3 or 4)
        {
            var text = _pendingText;
            _pendingText = null;
            if (action == 3 && text != null) InsertDictation(text);
            else FlashVoice("已取消",900);
        }
        else if (action == 2 || _voiceStop != null) StopVoice();
        else StartVoice();
    }
}
