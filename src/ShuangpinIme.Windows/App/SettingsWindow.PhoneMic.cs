using System.Runtime.InteropServices;
using ShuangpinIme.Windows.Rendering;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed unsafe partial class SettingsWindow
{
    private static readonly string[] MicCommands = ["app", "web", "wifi", "bt", "usb", "next", "refresh", "pair", "copy", "stop", "https", "adb", "serial"];

    private bool _recordKey;
    private uint _capturedKey;
    private string? _keyFeedback;

    // 0 = 听写设置, 1 = 纠错词表, 2 = 手机配对
    private int _voiceSubTab;
    private int _corrPage;
    private string? _corrFeedback;
    private uint _pendingModifier, _capturedMods;
    private string[] _devices = [];

    private void EndVoiceEdit()
    {
        _recordKey = false;
        _pendingModifier = 0;
        if (_host.VoiceTesting) _host.ToggleVoiceTest();
    }

    internal bool CaptureVoiceKey(uint key, bool down)
    {
        if (_capturedKey == key && key != 0)
        {
            if (!down)
            {
                _capturedKey = 0;
                if (_recordKey) PostMessageW(_hwnd,WM_APP+91,key,(nint)_capturedMods);
            }
            return true;
        }
        if (!_recordKey || !IsVisible || _activeTab != 7 || GetForegroundWindow() != _hwnd) return false;
        if (ImeHostApp.Modifier(key) != 0)
        {
            if (down && _capturedKey == 0) _pendingModifier = key;
            if (!down && key == _pendingModifier && _capturedKey == 0)
            {
                _pendingModifier = 0;
                PostMessageW(_hwnd,WM_APP+91,key,0);
            }
            return false;
        }
        if (!down || _capturedKey != 0) return false;
        _pendingModifier = 0;
        _capturedMods = ImeHostApp.CurrentMods();
        _capturedKey = key;
        Redraw();
        return true;
    }

    private void BindVoiceKey(uint mods,uint key)
    {
        void Apply() { _keyFeedback = _host.SetVoiceShortcut(mods,key); Redraw(); }
        if (key is < 5 or > 254) { _keyFeedback = "没有读取到独立按键"; return; }
        bool conflict = _host.VoiceConflict(mods,key);
        if (conflict || mods == 0 && key is not (>=112 and <=135))
            ShowModalDialog("确认使用 " + ImeHostApp.KeyTitle(mods,key),
                (conflict ? "该组合已被使用或由系统保留。" : "") +
                "启用输入法时，小双将拦截此键的原有功能。系统保留键可能无法拦截。", "确认绑定", Apply,"取消");
        else Apply();
    }

    private void ChangeVoiceOption(int id)
    {
        var c = _host.Config;
        if (id >= 1000)
        {
            _corrFeedback = _host.DeleteVoiceCorrectionAt(id - 1000);
            int maxPage = Math.Max(0, (_host.VoiceCorrections.EntryCount - 1) / 6);
            if (_corrPage > maxPage) _corrPage = maxPage;
            return;
        }
        switch (id)
        {
            case 0: case 1: case 20:
                EndVoiceEdit();
                _voiceSubTab = id == 0 ? 0 : id == 20 ? 1 : 2;
                if (_voiceSubTab == 1) _host.GetVoiceCorrections(forceReload: true);
                if (_voiceSubTab == 2 && _host.MicInstalled) _host.EnsureMic(); else _host.PauseMicDiscovery();
                return;
            case 2: case 3: case 4: c.VoiceSource = id - 2; break;
            case 5: case 6: case 7: c.VoiceTrigger = id - 5; break;
            case 8:
                if (c.VoiceTrigger != 2) return;
                c.VoiceHoldMs = c.VoiceHoldMs >= 800 ? 150 : c.VoiceHoldMs + 50;
                break;
            case 9:
                int[] options = [0, 30, 60, 180, 300];
                c.VoiceSeconds = options[(Array.IndexOf(options, c.VoiceSeconds) + 1) % options.Length];
                break;
            case 10: c.VoiceSplit = !c.VoiceSplit; break;
            case 11: c.VoicePunctuation = !c.VoicePunctuation; break;
            case 12: c.VoiceInsert = !c.VoiceInsert; break;
            case 13: c.VoiceOverlay = !c.VoiceOverlay; break;
            case 14:
                if (_host.VoiceTesting) return;
                _devices = ImeHostApp.VoiceDevices();
                int next = Array.IndexOf(_devices, c.VoiceDevice) + 1;
                c.VoiceDevice = next >= _devices.Length ? "" : _devices[next];
                break;
            case 15: _host.ToggleVoiceTest(); return;
            case 16: _devices = ImeHostApp.VoiceDevices(); return;
            case 17: c.LenovoWebKeyMode = (c.LenovoWebKeyMode + 1) % 3; break;
            case 21: c.VoiceCorrection = !c.VoiceCorrection; break;
            case 22: _corrFeedback = _host.OpenVoiceCorrectionsFile(); return;
            case 23: _corrFeedback = _host.AddVoiceCorrectionsFromClipboard(_hwnd); return;
            case 24: _corrFeedback = _host.AddSampleVoiceCorrections(); return;
            case 25:
                _host.GetVoiceCorrections(forceReload: true);
                _corrFeedback = $"已重新加载，共 {_host.VoiceCorrections.EntryCount} 条规则";
                return;
            case 26: if (_corrPage > 0) _corrPage--; return;
            case 27:
                int totalPages = Math.Max(1, (_host.VoiceCorrections.EntryCount + 5) / 6);
                if (_corrPage + 1 < totalPages) _corrPage++;
                return;
        }
        _host.SaveConfigFromSettings();
    }

    public void ShowPhoneMic()
    {
        EndVoiceEdit(); _voiceSubTab = 2;
        _activeTab = 7;
        Show();
    }

    private void DrawMicTab(nint g, float x, float y, float w, float s, SettingsTheme th,
        nint section, nint bold, nint normal, nint small)
    {
        void Label(string text, float top, nint font, uint color, float left = 0, float maxW = -1) =>
            DrawText(g, text, font, color, new RectF(x + left * s, y + top * s, maxW > 0 ? maxW * s : w - left * s, 24 * s), StringAlignmentNear, StringAlignmentCenter);
        void Button(int id, string text, float left, float top, float width, bool primary = false) =>
            DrawActionButton(g, x + left * s, y + top * s, width * s, 34 * s, s, th, text, primary, SettingsAction.MicCommand, normal, id);

        void Card(float top, float height)
        {
            FillRoundedRect(g, th.CardBg, x, y + top * s, w, height * s, 13 * s);
            DrawRoundedRect(g, th.CardBorder, s, x, y + top * s, w, height * s, 13 * s);
        }
        void Pill(string title, float left, float top, float width, bool selected, SettingsAction action, int id = 0, bool disabled = false, bool subtle = false)
        {
            var r = new RectF(x + left * s, y + top * s, width * s, 33 * s);
            uint bg = disabled ? th.CanvasBg : selected ? th.Accent : th.CanvasBg;
            uint fg = disabled ? th.TextMuted : selected ? th.AccentText : subtle ? th.TextSecondary : th.TextPrimary;
            FillRoundedRect(g, bg, r.X, r.Y, r.Width, r.Height, 8 * s);
            if (!selected)
                DrawRoundedRect(g, th.CardBorder, s, r.X, r.Y, r.Width, r.Height, 8 * s);
            DrawText(g, title, selected ? bold : normal, fg, r, StringAlignmentCenter, StringAlignmentCenter);
            if (!disabled) _hits.Add(new SettingsHit(r, action, id));
        }

        void Option(int id, string text, float left, float top, float width, bool on = false, bool disabled = false, bool subtle = false) =>
            Pill(text, left, top, width, on, SettingsAction.VoiceOption, id, disabled, subtle);

        var c = _host.Config;
        Label("语音输入", 0, section, th.TextPrimary);
        Option(0, "听写设置", 192, 0, 100, _voiceSubTab == 0);
        Option(20, "纠错词表", 300, 0, 100, _voiceSubTab == 1);
        Option(1, "手机配对", 408, 0, 100, _voiceSubTab == 2);

        if (_voiceSubTab == 0)
        {
            Card(48, 88);
            Label("听写快捷键", 63, bold, th.TextPrimary, 16);
            Pill(_recordKey ? (_capturedKey == 0 ? "请按下新快捷键…" : "请松开 " + ImeHostApp.KeyTitle(0, _capturedKey)) :
                _host.VoiceShortcut, 122, 59, 214, _recordKey, SettingsAction.EditVoiceKey);
            Pill(_recordKey ? "取消" : "修改", 344, 59, 72, false, SettingsAction.EditVoiceKey);
            Pill("恢复默认", 424, 59, 104, false, SettingsAction.ResetVoiceKey);
            string lenovoLabel = c.LenovoWebKeyMode switch { 1 => "联想键: 屏蔽", 2 => "联想键: 听写", _ => "联想键: 原功能" };
            Option(17, lenovoLabel, 408, 98, 120, false, false, c.LenovoWebKeyMode == 0);
            Label(_recordKey ? "按下并松开新按键，Esc 取消。" :
                _keyFeedback ?? (c.LenovoWebKeyMode == 2 ? "已接管联想网址键触发听写，主快捷键仍独立生效。" : "支持组合键、单键与鼠标侧键，默认无痕上屏防微信吞字。"),
                102, small, th.TextSecondary, 16, 386);

            Card(147, 157);
            Label("音频来源", 162, bold, th.TextPrimary, 16);
            string[] sources = ["自动选择", "电脑麦克风", "仅用手机"];
            for (int i = 0; i < 3; i++) Option(2 + i, sources[i], 122 + 138 * i, 158, 130, c.VoiceSource == i);
            Label("电脑设备", 209, bold, th.TextPrimary, 16);
            string devLabel = !string.IsNullOrEmpty(c.VoiceDevice) ? c.VoiceDevice : _devices.Length == 0 ? "未发现麦克风" : "系统默认麦克风";
            Option(14, devLabel + " ▾", 122, 205, 234);
            Option(16, "刷新", 364, 205, 66);
            Option(15, _host.VoiceTesting ? "停止测试" : "测试音量", 438, 205, 90, _host.VoiceTesting);
            for (int i = 0; i < 22; i++)
                FillRoundedRect(g, i * 100 < _host.VoiceLevel * 22 ? th.Accent : th.CardBorder,
                    x + (17 + i * 8) * s, y + 263 * s, 5 * s, 12 * s, 2 * s);
            Label(_host.TestStatus.Length > 0 ? _host.TestStatus : c.VoiceSource switch
            {
                1 => "只使用上方电脑设备", 2 => "请先在「手机配对」连接手机",
                _ => "手机在线时优先使用，离线时使用电脑"
            }, 257, small, th.TextSecondary, 210);

            Card(315, 186);
            Label("触发方式", 331, bold, th.TextPrimary, 16);
            string[] triggers = ["点击切换", "按住说话", "智能混合"];
            for (int i = 0; i < 3; i++) Option(5 + i, triggers[i], 122 + 138 * i, 327, 130, c.VoiceTrigger == i);
            bool holdActive = c.VoiceTrigger == 2;
            Label("长按判定", 378, normal, holdActive ? th.TextSecondary : th.TextMuted, 16);
            Option(8, holdActive ? $"{c.VoiceHoldMs} 毫秒 ▾" : "仅智能混合", 122, 373, 130, false, !holdActive);
            Label("录音时长", 378, normal, th.TextSecondary, 278);
            string secLabel = c.VoiceSeconds switch { 0 => "不限时", 30 => "30 秒", _ => $"{c.VoiceSeconds / 60} 分钟" };
            Option(9, secLabel + " ▾", 398, 373, 130);
            Option(10, (c.VoiceSplit ? "✓ " : "○ ") + "停顿分段", 16, 420, 122, c.VoiceSplit);
            Option(11, (c.VoicePunctuation ? "✓ " : "○ ") + "自动标点", 146, 420, 122, c.VoicePunctuation);
            Option(12, (c.VoiceInsert ? "✓ " : "○ ") + "自动上屏", 276, 420, 122, c.VoiceInsert);
            Option(13, (c.VoiceOverlay ? "✓ " : "○ ") + "悬浮提示", 406, 420, 122, c.VoiceOverlay);
            Label(c.VoiceInsert ? "自动去直流/补静音防漏首字，已开启本地纠错词表可在上方管理。" :
                "识别完成后按回车上屏，Esc 取消。确认悬浮窗自动加宽显示。", 464, small, th.TextSecondary, 16);
            return;
        }

        if (_voiceSubTab == 1)
        {
            var table = _host.VoiceCorrections;
            Card(48, 108);
            Label("语音模糊纠错词表", 62, bold, th.TextPrimary, 16);
            Option(21, c.VoiceCorrection ? "✓ 已启用" : "○ 已关闭", 418, 58, 110, c.VoiceCorrection);
            Label("把语音易错词自动替换为正确词，支持一行多词：小霜/小爽=小双", 90, small, th.TextSecondary, 16);
            Option(22, "编辑词表文件", 16, 114, 126, true);
            Option(23, "从剪贴板添加", 150, 114, 126);
            Option(24, "填入常用示例", 284, 114, 122);
            Option(25, "重新加载", 414, 114, 114);

            Card(168, 333);
            int total = table.EntryCount;
            int totalPages = Math.Max(1, (total + 5) / 6);
            if (_corrPage >= totalPages) _corrPage = totalPages - 1;
            Label($"当前纠错规则（{total} 组 / {table.RuleCount} 个易错词）", 182, bold, th.TextPrimary, 16);
            if (totalPages > 1)
            {
                Option(26, "上一页", 342, 178, 72, false, _corrPage == 0);
                Label($"{_corrPage + 1}/{totalPages}", 182, small, th.TextSecondary, 420, 32);
                Option(27, "下一页", 456, 178, 72, false, _corrPage + 1 >= totalPages);
            }

            if (total == 0)
            {
                Label("尚未添加自定义语音纠错规则。", 246, normal, th.TextSecondary, 16);
                Label("用法示例（点击「编辑词表文件」用记事本保存即可生效）：", 278, small, th.TextMuted, 16);
                Label("  小霜/小爽 = 小双        gbt = GPT        微新/威信 = 微信", 306, normal, th.TextPrimary, 16);
                Label("提示：也可以先复制一条「错词=正确词」，再点上方「从剪贴板添加」。", 346, small, th.TextMuted, 16);
            }
            else
            {
                int startIdx = _corrPage * 6;
                int endIdx = Math.Min(total, startIdx + 6);
                for (int i = startIdx; i < endIdx; i++)
                {
                    int row = i - startIdx;
                    float rowY = 222 + row * 40;
                    var rowRect = new RectF(x + 16 * s, y + rowY * s, 512 * s, 34 * s);
                    FillRoundedRect(g, th.CanvasBg, rowRect.X, rowRect.Y, rowRect.Width, rowRect.Height, 8 * s);
                    string lineText = table.Entries[i].DisplayLine;
                    if (lineText.Length > 34) lineText = lineText[..33] + "…";
                    DrawText(g, lineText, normal, th.TextPrimary,
                        new RectF(x + 28 * s, y + rowY * s, 420 * s, 34 * s), StringAlignmentNear, StringAlignmentCenter);
                    var delRect = new RectF(x + 460 * s, y + (rowY + 4) * s, 58 * s, 26 * s);
                    FillRoundedRect(g, th.CardBg, delRect.X, delRect.Y, delRect.Width, delRect.Height, 6 * s);
                    DrawRoundedRect(g, th.CardBorder, s, delRect.X, delRect.Y, delRect.Width, delRect.Height, 6 * s);
                    DrawText(g, "删除", small, th.TextSecondary, delRect, StringAlignmentCenter, StringAlignmentCenter);
                    _hits.Add(new SettingsHit(delRect, SettingsAction.VoiceOption, 1000 + i));
                }
            }

            Label(_corrFeedback ?? $"词表位置：{_host.VoiceCorrectionsPath}", 468, small, th.TextMuted, 16);
            return;
        }

        Card(49, 78);
        Label("连接手机麦克风", 61, bold, th.TextPrimary, 16);
        Label(c.VoiceSource == 1 ? "当前仅用电脑麦克风，请在听写设置中切换音频来源。" :
            "配对后支持锁屏保活与断线自动重连，在输入框按 " + _host.VoiceShortcut + " 听写。", 90, normal, th.TextSecondary, 16);
        Label("手机麦克风", 146, section, th.TextPrimary);
        if (!_host.MicInstalled) { Label("未安装手机麦克风组件",200,normal,th.TextSecondary); return; }
        if (_host.MicFrame is not { } f)
        {
            Label("等待连接服务启动…", 200, normal, th.TextSecondary);
            Button(6, "重新连接", 0, 242, 108);
            return;
        }

        bool web = f[1] == "1", paired = f[8] == "1";
        string[] modes = ["Wi-Fi / 局域网", "蓝牙 PAN", "USB 共享", "USB 直连", "蓝牙串口"];
        int mode = int.TryParse(f[2], out int index) && index >= 0 && index < modes.Length ? index : 0;
        if (paired)
        {
            bool waiting = f[10].Length > 0;
            Card(184, waiting ? 310 : 190);
            if (waiting) DrawMicQr(g, x + 18*s, y + 210*s, 252*s, f[10]);
            float left = waiting ? 284 : 20;
            Label(waiting ? "扫码配对" : modes[mode], 207, section, th.TextPrimary, left);
            Label(f[3], 242, normal, th.TextSecondary, left);
            Label(waiting ? (web ? "使用手机浏览器扫码并授权。" : "打开小双手机麦克风 App 扫码。") : f[6],
                274, normal, th.TextPrimary, left);
            if (waiting)
            {
                Label("配对码 3 分钟内有效，仅可使用一次。", 302, small, th.TextMuted, left);
                if (f[9] == "1") Button(8, "复制配对码", left, 351, 176, true);
            }
            Button(9, "结束配对", left, waiting ? 397 : 314, 176);
            return;
        }

        Pill("安卓 App", 338, 141, 94, !web, SettingsAction.MicCommand, 0);
        Pill("手机网页", 440, 141, 104, web, SettingsAction.MicCommand, 1);
        Card(186, 224);
        int[] order = web ? [0, 1, 2] : [3, 0, 2, 1, 4];
        float width = (512f - 6*(order.Length-1))/order.Length;
        for(int i = 0; i < order.Length; i++)
        {
            int number = order[i];
            Pill(modes[number],16+i*(width+6),201,width,number == mode,SettingsAction.MicCommand,
                number < 3 ? 2+number : 8+number);
        }
        bool ready = f[7] == "1";
        FillRoundedRect(g, ready ? th.Accent : th.TextMuted, x+19*s, y+266*s, 8*s, 8*s, 4*s);
        Label(ready ? f[3] : modes[mode] + "   ·   等待连接", 258, bold, th.TextPrimary, 36);
        if (int.TryParse(f[4], out int count) && count > 1)
            Pill(mode == 4 ? "切换串口" : mode == 3 ? "切换手机" : "切换网卡", 418, 254, 108, false, SettingsAction.MicCommand, 5);
        float line = 298;
        foreach (string hint in f[5].Split('|'))
        {
            Label(hint, line, normal, th.TextSecondary, 18);
            line += 25;
        }
        Label(f[6].StartsWith("选择") ? (ready ? "准备就绪，生成配对码后用手机扫码。" : "连接变化后会自动刷新。") : f[6],
            371, small, th.TextMuted, 18);
        if (ready) Button(7, "生成配对码", 0, 430, 138, true);
        Button(6, "刷新连接", ready ? 150 : 0, 430, 110);
        if (web) Button(10, "高级设置 · HTTPS", 380, 430, 164);
    }

    [DllImport("gdiplus.dll")]
    private static extern int GdipFillRectangleI(nint graphics, nint brush, int x, int y, int width, int height);

    private static void DrawMicQr(nint g, float x, float y, float width, string bits)
    {
        int n = (int)Math.Sqrt(bits.Length);
        if (n < 21 || n > 185 || n*n != bits.Length) return;
        int step = Math.Max(1, (int)width / n);
        GdipSetSmoothingMode(g, 3);
        GdipCreateSolidFill(0xffffffff, out var white);
        GdipCreateSolidFill(0xff000000, out var black);
        GdipFillRectangleI(g, white, (int)x, (int)y, step*n, step*n);
        for (int i = 0; i < bits.Length; i++)
            if (bits[i] == '1') GdipFillRectangleI(g, black, (int)x + i%n*step, (int)y + i/n*step, step, step);
        GdipDeleteBrush(white);
        GdipDeleteBrush(black);
        GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
    }
}
