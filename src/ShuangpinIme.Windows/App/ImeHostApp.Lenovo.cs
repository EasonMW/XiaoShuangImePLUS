using ShuangpinIme.Core.Engine;
using static ShuangpinIme.Windows.Native.Win32;
using Decision = ShuangpinIme.Core.Engine.LenovoWebKey.Action;

namespace ShuangpinIme.Windows.App;

internal sealed unsafe partial class ImeHostApp
{
    private readonly LenovoWebKey _webKey = new();
    private const nuint WebKeyTimer = 108;
    private nint _webKeyTarget;

    private bool FilterWebKey(uint key, bool down)
    {
        if (_config.LenovoWebKeyMode == 0 && !_webKey.Pending && !_webKey.NeedsRelease) return false;
        long now = Environment.TickCount64;
        if (_webKey.Pending) CheckWebKeyTimeout(now);
        bool plain = key is not (91 or 92 or 82) || (CurrentMods() & 7) == 0;
        var result = _webKey.Feed(key,down,now,plain);
        if (result == Decision.MaskWin)
        {
            _webKeyTarget = GetForegroundWindow();
            // Mask the solo Win menu while deciding whether to forward the Run chord.
            EmitChord(0xe8, false, false);
            SetTimer(_hudHwnd,WebKeyTimer,40,0);
        }
        if (!_webKey.Pending && result != Decision.Pass) KillTimer(_hudHwnd,WebKeyTimer);
        if (result == Decision.Complete)
        {
            if (_config.LenovoWebKeyMode == 2 && _config.ImeEnabled && _pendingText == null &&
                VoiceInstalled && _webKeyTarget == GetForegroundWindow())
                PostMessageW(_hudHwnd,WM_APP+92,1,0);
            return true;
        }
        if (result == Decision.ReplayRun) ReplayRun(false);
        return result is Decision.MaskWin or Decision.Eat;
    }

    private void CheckWebKeyTimeout(long now)
    {
        var result = _webKey.Timeout(now);
        if (!_webKey.Pending) KillTimer(_hudHwnd,WebKeyTimer);
        if (result is Decision.ReplayHeldR or Decision.ReplayRun) ReplayRun(result == Decision.ReplayHeldR);
    }

    private void ReplayRun(bool held)
    {
        if (_webKeyTarget != GetForegroundWindow()) return;
        EmitChord('R', !IsKeyDown(VK_LWIN) && !IsKeyDown(VK_RWIN), held);
    }

    private static void EmitChord(ushort key, bool win, bool held)
    {
        static INPUT Press(ushort vk,uint flags) => new()
        {
            type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } }
        };
        INPUT* keys = stackalloc INPUT[4];
        int count = 0;
        if (win) keys[count++] = Press(VK_LWIN,1);
        keys[count++] = Press(key,0);
        if (!held || win) keys[count++] = Press(key,KEYEVENTF_KEYUP);
        if (win) keys[count++] = Press(VK_LWIN,1|KEYEVENTF_KEYUP);
        SendInput((uint)count,keys,sizeof(INPUT));
    }
}
