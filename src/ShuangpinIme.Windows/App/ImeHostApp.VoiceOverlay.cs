using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    private nint _voiceWindow;
    private long _flashUntil, _finishingSince;
    private string _flashText = "";

    private string _sentPreview = "";
    private void HideVoiceOverlay()
    {
        _flashUntil = 0;
        _flashText = "";
        _sentPreview = "";
        KillTimer(_hudHwnd, 107);
        if (_voiceWindow != 0) ShowWindow(_voiceWindow, SW_HIDE);
    }

    private void FlashVoice(string title, int duration = 1500, string preview = "")
    {
        if (!_config.VoiceOverlay)
        {
            if (_voiceWindow != 0) ShowWindow(_voiceWindow, SW_HIDE);
            return;
        }
        _flashText = title;
        _sentPreview = preview.Length <= 32 ? preview : preview[..(char.IsHighSurrogate(preview[30]) ? 30 : 31)] + "…";
        _flashUntil = Environment.TickCount64 + duration;
        ShowVoiceProgress();
    }

    private void FinishVoiceProgress()
    {
        if (_voiceFinishing) return;
        _voiceFinishing = true;
        _finishingSince = Environment.TickCount64;
        ShowVoiceProgress();
    }

    private void ShowVoiceProgress()
    {
        if (!_config.VoiceOverlay && _pendingText == null) return;
        if (_voiceWindow == 0)
            _voiceWindow = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED |
                WS_EX_NOACTIVATE | WS_EX_TRANSPARENT, "STATIC", "", WS_POPUP, 0,0,1,1,0,0,_hInstance,0);
        if (_voiceWindow == 0) return;
        SetTimer(_hudHwnd, 107, 60, 0);
        TickVoiceOverlay();
        SetWindowPos(_voiceWindow, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private void TickVoiceOverlay()
    {
        long now = Environment.TickCount64;
        bool waiting = _pendingText != null;
        if (_voiceWindow == 0 || !waiting && (!_config.VoiceOverlay || !Dictating && now >= _flashUntil))
        {
            HideVoiceOverlay();
            return;
        }
        int phase = waiting ? 2 : Dictating ? (_voiceFinishing ? 1 : 0) : 3;
        string title = phase switch
        {
            0 => _voiceSourceLabel == "正在连接" ? "麦克风准备中" : "正在录音",
            1 => "正在识别", 2 => "回车上屏   ·   Esc 取消", _ => _flashText
        };
        int elapsed = (int)(((_voiceFinishing ? _finishingSince : now) - _voiceStarted) / 1000);
        string detail = phase switch
        {
            0 => (_voiceSourceLabel == "正在连接" ? "显示「正在录音」后请说话" : $"{_voiceSourceLabel}    {elapsed/60:00}:{elapsed%60:00}") +
                (_processed > 0 ? $"    已识别 {_processed} 段" : ""),
            1 => _processed > 0 ? $"本地处理   ·   已识别 {_processed} 段" : "正在将语音转换为文字",
            2 => _pendingText!.Length > 34 ? _pendingText[..33] + "…" : _pendingText,
            _ => _sentPreview
        };
        var work = GetWorkAreaForWindow(GetForegroundWindow());
        float scale = Math.Max(1, _dpi / 96f);
        float baseW = phase == 2 || detail.Length > 18 ? 440f : 316f;
        int width = (int)(baseW * scale), height = (int)(70 * scale);
        RenderVoiceBubble((work.Left + work.Right - width) / 2, work.Bottom - height - (int)(34 * scale),
            width, height, scale, baseW, title, detail, phase, _voiceLevel, now);
    }

    private unsafe void RenderVoiceBubble(int x, int y, int width, int height, float s, float baseW, string title, string detail, int phase, int level, long tick)
    {
        nint screenDc = GetDC(0);
        nint memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB
            }
        };

        nint hBitmap = CreateDIBSection(screenDc, bmi, DIB_RGB_COLORS, out _, 0, 0);
        nint oldBitmap = SelectObject(memDc, hBitmap);

        try
        {
            GdipCreateFromHDC(memDc, out nint g);
            try
            {
                GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                GdipSetTextRenderingHint(g, TextRenderingHintAntiAliasGridFit);
                GdipGraphicsClear(g, 0x00000000);
                DrawVoiceBubble(g, s, title, detail, phase, level, tick, baseW);
            }
            finally
            {
                GdipDeleteGraphics(g);
            }

            var ptDst = new POINT { X = x, Y = y };
            var size = new SIZE { CX = width, CY = height };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = AC_SRC_ALPHA
            };
            UpdateLayeredWindow(_voiceWindow, screenDc, &ptDst, &size, memDc, &ptSrc, 0, &blend, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, oldBitmap);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    internal static void DrawVoiceBubble(nint g, float s, string title, string detail, int phase, int level, long tick, float baseW = 316f)
    {
        FillRoundedRect(g, 0xf5162034, 0, 0, baseW * s, 70 * s, 20 * s);
        DrawRoundedRect(g, 0x484e6891, s, s, s, (baseW - 2) * s, 68 * s, 19 * s);
        uint accent = phase switch { 0 => 0xffff7088, 1 => 0xff78b4ff, _ => 0xff61dec1 };
        FillRoundedRect(g, 0x19ffffff, 13 * s, 13 * s, 44 * s, 44 * s, 14 * s);
        for (int i = 0; i < 5; i++)
        {
            float wave = (float)(0.5 + 0.5 * Math.Sin(tick / 115.0 - i * 1.1));
            float h = phase switch
            {
                0 => 5 + Math.Min(22, level * 0.32f) * (0.35f + wave * 0.65f),
                1 => 6 + wave * 18,
                _ => 7 + (2 - Math.Abs(2 - i)) * 6
            };
            FillRoundedRect(g, accent, (23 + i * 5.3f) * s, (35 - h / 2) * s, 3 * s, h * s, 1.5f * s);
        }
        GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out var family);
        GdipCreateFont(family, (phase == 3 ? 13 : 15) * s, FontStyleBold, UnitPixel, out var main);
        GdipCreateFont(family, 11.6f * s, FontStyleRegular, UnitPixel, out var sub);
        bool centered = phase == 3 && detail.Length == 0;
        float textW = (baseW - 80) * s;
        DrawText(g, title, main, 0xfff7fbff, new RectF(70 * s, (centered ? 12 : 11) * s, textW, (centered ? 46 : 25) * s), StringAlignmentNear, StringAlignmentCenter);
        if (detail.Length != 0)
            DrawText(g, detail, sub, 0xffc3d2e7, new RectF(70 * s, 36 * s, textW, 22 * s), StringAlignmentNear, StringAlignmentCenter);
        GdipDeleteFont(main); GdipDeleteFont(sub); GdipDeleteFontFamily(family);
    }
}
