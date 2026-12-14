// [Gemini] Zero-injection 4-tier caret locator for Windows hook mode:
// 1) Win32 GetGUIThreadInfo (sync <0.1ms: Classic Notepad, Explorer rename, legacy Win32)
// 2) MSAA AccessibleObjectFromWindow(OBJID_CARET) (async MTA: Chrome, Electron, VS Code, Qt6/WeChat)
// 3) UI Automation TextPattern2::GetCaretRange / TextPattern::GetSelection (async MTA: Win11 Notepad, Office, Chromium)
// 4) UI Automation focused input-box bounding rect (never covers text inside input box)
using System.Runtime.InteropServices;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.Native;

internal readonly record struct CaretAnchor(RECT Rect, bool IsExactCaret, nint ForegroundWindow, long TimestampMs);

internal sealed unsafe partial class CaretLocator : IDisposable
{
    private const uint ObjIdCaret = 0xFFFFFFF8; // OBJID_CARET (-8)
    private const int UiaTextPatternId = 10014;
    private const int UiaTextPattern2Id = 10024;
    private const uint ClsCtxInprocServer = 0x1;
    private const uint CoInitMultithreaded = 0x0;
    private const short VtI4 = 3;

    private static readonly Guid ClsidCUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    private static readonly Guid IidIUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    private static readonly Guid IidIUIAutomationTextPattern = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");
    private static readonly Guid IidIUIAutomationTextPattern2 = new("506a921a-fcc9-409f-b23b-37eb74106872");
    private static readonly Guid IidIAccessible = new("618736e0-3c3d-11cf-810c-00aa00389b71");

    private readonly Action<CaretAnchor> _onCaretResolved;
    private readonly AutoResetEvent _signal = new(false);
    private readonly object _sync = new();
    private readonly Thread _worker;

    private volatile bool _disposed;
    private nint _pendingFg;
    private nint _pendingFocus;
    private long _pendingGeneration;
    private CaretAnchor? _cached;

    public CaretLocator(Action<CaretAnchor> onCaretResolved)
    {
        _onCaretResolved = onCaretResolved;
        _worker = new Thread(WorkerLoop)
        {
            Name = "XiaoShuang.CaretLocator",
            IsBackground = true
        };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    public static bool TryGetWin32Caret(nint fg, out RECT screenRect)
    {
        screenRect = default;
        if (fg == 0) return false;

        uint tid = GetWindowThreadProcessId(fg, out _);
        if (tid == 0) return false;

        var gti = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (!GetGUIThreadInfo(tid, ref gti) || gti.hwndCaret == 0)
            return false;

        var ptTop = new POINT { X = gti.rcCaret.Left, Y = gti.rcCaret.Top };
        var ptBottom = new POINT { X = gti.rcCaret.Right, Y = gti.rcCaret.Bottom };
        if (!ClientToScreen(gti.hwndCaret, ref ptTop) || !ClientToScreen(gti.hwndCaret, ref ptBottom))
            return false;

        var rect = new RECT { Left = ptTop.X, Top = ptTop.Y, Right = ptBottom.X, Bottom = ptBottom.Y };
        if (!IsValidCaretRect(rect))
            return false;

        screenRect = rect;
        return true;
    }

    public bool TryGetCachedCaret(nint fg, int maxAgeMs, out CaretAnchor anchor)
    {
        lock (_sync)
        {
            if (_cached is { } c && c.ForegroundWindow == fg &&
                Environment.TickCount64 - c.TimestampMs <= maxAgeMs)
            {
                anchor = c;
                return true;
            }
        }
        anchor = default;
        return false;
    }

    public void RequestAsync(nint fg, nint focus)
    {
        if (_disposed || fg == 0) return;
        lock (_sync)
        {
            _pendingFg = fg;
            _pendingFocus = focus != 0 ? focus : fg;
            _pendingGeneration++;
        }
        _signal.Set();
    }

    public void ClearCache()
    {
        lock (_sync) _cached = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _signal.Set();
        try { _worker.Join(250); } catch { }
        _signal.Dispose();
    }

    private void WorkerLoop()
    {
        int coHr = CoInitializeEx(0, CoInitMultithreaded);
        bool shouldUninit = coHr >= 0;
        nint uia = 0;

        try
        {
            Guid clsid = ClsidCUIAutomation8;
            Guid iid = IidIUIAutomation;
            if (CoCreateInstance(ref clsid, 0, ClsCtxInprocServer, ref iid, out nint created) >= 0)
                uia = created;

            long lastGen = 0;
            while (!_disposed)
            {
                _signal.WaitOne();
                if (_disposed) break;

                nint fg, focus;
                long gen;
                lock (_sync)
                {
                    gen = _pendingGeneration;
                    fg = _pendingFg;
                    focus = _pendingFocus;
                }
                if (gen == lastGen || fg == 0) continue;
                lastGen = gen;

                // Ensure the target window is still foreground before querying
                if (GetForegroundWindow() != fg) continue;

                CaretAnchor? resolved = null;
                if (TryGetMsaaCaret(focus, out RECT msaaRect) || (focus != fg && TryGetMsaaCaret(fg, out msaaRect)))
                {
                    resolved = new CaretAnchor(msaaRect, IsExactCaret: true, fg, Environment.TickCount64);
                }
                else if (uia != 0 && TryGetUiaCaret(uia, fg, out RECT uiaRect, out bool isExact))
                {
                    resolved = new CaretAnchor(uiaRect, isExact, fg, Environment.TickCount64);
                }

                if (resolved is { } found && !_disposed && GetForegroundWindow() == fg)
                {
                    lock (_sync) _cached = found;
                    _onCaretResolved(found);
                }
            }
        }
        catch { }
        finally
        {
            if (uia != 0) ReleaseCom(uia);
            if (shouldUninit) CoUninitialize();
        }
    }

    private static bool TryGetMsaaCaret(nint hwnd, out RECT rect)
    {
        rect = default;
        if (hwnd == 0) return false;

        Guid iid = IidIAccessible;
        if (AccessibleObjectFromWindow(hwnd, ObjIdCaret, ref iid, out nint acc) < 0 || acc == 0)
            return false;

        try
        {
            var vtbl = *(nint**)acc;
            var accLocation = (delegate* unmanaged[Stdcall]<nint, int*, int*, int*, int*, Variant, int>)vtbl[22];
            var childSelf = new Variant { Vt = VtI4, IntVal = 0 };
            int left = 0, top = 0, width = 0, height = 0;
            if (accLocation(acc, &left, &top, &width, &height, childSelf) != 0)
                return false;

            var candidate = new RECT
            {
                Left = left,
                Top = top,
                Right = left + Math.Max(1, width),
                Bottom = top + Math.Max(1, height)
            };
            if (!IsValidCaretRect(candidate) || (left == 0 && top == 0 && width <= 1 && height <= 1))
                return false;

            rect = candidate;
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            ReleaseCom(acc);
        }
    }

    private static bool TryGetUiaCaret(nint uia, nint fg, out RECT rect, out bool isExact)
    {
        rect = default;
        isExact = false;

        var uiaVtbl = *(nint**)uia;
        var getFocused = (delegate* unmanaged[Stdcall]<nint, nint*, int>)uiaVtbl[8];
        nint elem = 0;
        if (getFocused(uia, &elem) < 0 || elem == 0)
            return false;

        try
        {
            var elemVtbl = *(nint**)elem;
            var getPattern = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)elemVtbl[16];

            // Tier 3A: TextPattern2::GetCaretRange
            nint rawPattern2 = 0;
            if (getPattern(elem, UiaTextPattern2Id, &rawPattern2) >= 0 && rawPattern2 != 0)
            {
                try
                {
                    if (QueryInterface(rawPattern2, IidIUIAutomationTextPattern2, out nint tp2))
                    {
                        try
                        {
                            var tp2Vtbl = *(nint**)tp2;
                            var getCaretRange = (delegate* unmanaged[Stdcall]<nint, int*, nint*, int>)tp2Vtbl[10];
                            int isActive = 0;
                            nint range = 0;
                            if (getCaretRange(tp2, &isActive, &range) >= 0 && range != 0)
                            {
                                try
                                {
                                    if (TryExtractRangeRect(range, out rect))
                                    {
                                        isExact = true;
                                        return true;
                                    }
                                }
                                finally { ReleaseCom(range); }
                            }
                        }
                        finally { ReleaseCom(tp2); }
                    }
                }
                finally { ReleaseCom(rawPattern2); }
            }

            // Tier 3B: TextPattern::GetSelection
            nint rawPattern = 0;
            if (getPattern(elem, UiaTextPatternId, &rawPattern) >= 0 && rawPattern != 0)
            {
                try
                {
                    if (QueryInterface(rawPattern, IidIUIAutomationTextPattern, out nint tp))
                    {
                        try
                        {
                            var tpVtbl = *(nint**)tp;
                            var getSelection = (delegate* unmanaged[Stdcall]<nint, nint*, int>)tpVtbl[5];
                            nint arr = 0;
                            if (getSelection(tp, &arr) >= 0 && arr != 0)
                            {
                                try
                                {
                                    var arrVtbl = *(nint**)arr;
                                    var getLength = (delegate* unmanaged[Stdcall]<nint, int*, int>)arrVtbl[3];
                                    var getElem = (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)arrVtbl[4];
                                    int len = 0;
                                    nint range = 0;
                                    if (getLength(arr, &len) >= 0 && len > 0 && getElem(arr, 0, &range) >= 0 && range != 0)
                                    {
                                        try
                                        {
                                            if (TryExtractRangeRect(range, out rect))
                                            {
                                                isExact = true;
                                                return true;
                                            }
                                        }
                                        finally { ReleaseCom(range); }
                                    }
                                }
                                finally { ReleaseCom(arr); }
                            }
                        }
                        finally { ReleaseCom(tp); }
                    }
                }
                finally { ReleaseCom(rawPattern); }
            }

            // Tier 4: Focused input-box bounding rectangle (only if smaller than 85% of foreground window)
            var getBounding = (delegate* unmanaged[Stdcall]<nint, RECT*, int>)elemVtbl[43];
            RECT box = default;
            if (getBounding(elem, &box) >= 0 && IsValidControlBox(box, fg))
            {
                rect = box;
                isExact = false;
                return true;
            }
        }
        catch { }
        finally
        {
            ReleaseCom(elem);
        }

        return false;
    }

    private static bool TryExtractRangeRect(nint range, out RECT rect)
    {
        rect = default;
        if (TryReadBoundingRects(range, out rect, useRightEdge: false))
            return true;

        // Empty caret at end-of-line: expand by 1 character and take its right edge.
        var rangeVtbl = *(nint**)range;
        var expand = (delegate* unmanaged[Stdcall]<nint, int, int>)rangeVtbl[6];
        if (expand(range, 0 /* TextUnit_Character */) >= 0 &&
            TryReadBoundingRects(range, out rect, useRightEdge: true))
            return true;

        return false;
    }

    private static bool TryReadBoundingRects(nint range, out RECT rect, bool useRightEdge)
    {
        rect = default;
        var rangeVtbl = *(nint**)range;
        var getRects = (delegate* unmanaged[Stdcall]<nint, nint*, int>)rangeVtbl[10];
        nint psa = 0;
        if (getRects(range, &psa) < 0 || psa == 0)
            return false;

        try
        {
            if (SafeArrayGetLBound(psa, 1, out int lb) < 0 || SafeArrayGetUBound(psa, 1, out int ub) < 0)
                return false;
            int count = ub - lb + 1;
            if (count < 4) return false;

            if (SafeArrayAccessData(psa, out nint dataPtr) < 0 || dataPtr == 0)
                return false;
            try
            {
                double* d = (double*)dataPtr;
                // Take the last rect in the range (where the caret / active end is)
                int baseIdx = ((count / 4) - 1) * 4;
                double left = d[baseIdx];
                double top = d[baseIdx + 1];
                double width = d[baseIdx + 2];
                double height = d[baseIdx + 3];
                if (double.IsNaN(left) || double.IsNaN(top) || double.IsNaN(width) || double.IsNaN(height))
                    return false;

                int x = (int)Math.Round(useRightEdge ? left + width : left);
                int yTop = (int)Math.Round(top);
                int yBottom = (int)Math.Round(top + Math.Max(16, height));
                var candidate = new RECT { Left = x, Top = yTop, Right = x + 2, Bottom = yBottom };
                if (!IsValidCaretRect(candidate))
                    return false;

                rect = candidate;
                return true;
            }
            finally
            {
                SafeArrayUnaccessData(psa);
            }
        }
        finally
        {
            SafeArrayDestroy(psa);
        }
    }

    private static bool IsValidCaretRect(RECT r)
    {
        int w = r.Right - r.Left;
        int h = r.Bottom - r.Top;
        return w >= 0 && h > 0 && w < 3000 && h < 300 &&
               (r.Left != 0 || r.Top != 0 || r.Right != 0 || r.Bottom != 0);
    }

    private static bool IsValidControlBox(RECT box, nint fg)
    {
        int bw = box.Right - box.Left;
        int bh = box.Bottom - box.Top;
        if (bw < 30 || bh < 16 || bh > 450) return false;
        if (GetWindowRect(fg, out RECT fgRect))
        {
            int fw = fgRect.Right - fgRect.Left;
            int fh = fgRect.Bottom - fgRect.Top;
            if (fw > 0 && fh > 0 && bh > fh * 0.85) return false;
        }
        return true;
    }

    private static bool QueryInterface(nint unk, Guid iid, out nint result)
    {
        result = 0;
        var vtbl = *(nint**)unk;
        var qi = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtbl[0];
        nint obj = 0;
        if (qi(unk, &iid, &obj) >= 0 && obj != 0)
        {
            result = obj;
            return true;
        }
        return false;
    }

    private static void ReleaseCom(nint unk)
    {
        if (unk == 0) return;
        var vtbl = *(nint**)unk;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        release(unk);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public short Vt;
        [FieldOffset(8)] public int IntVal;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hWnd, out RECT lpRect);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(ref Guid rclsid, nint pUnkOuter, uint dwClsContext, ref Guid riid, out nint ppv);

    [LibraryImport("oleacc.dll")]
    private static partial int AccessibleObjectFromWindow(nint hwnd, uint dwId, ref Guid riid, out nint ppvObject);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetLBound(nint psa, uint nDim, out int plLbound);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetUBound(nint psa, uint nDim, out int puUbound);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayAccessData(nint psa, out nint ppvData);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayUnaccessData(nint psa);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayDestroy(nint psa);
}
