// [Gemini] Core Windows TSF text service implementation (Phase 1 minimal loop).
#include "TsfService.h"
#include <olectl.h>
#include <strsafe.h>
#include <algorithm>
#include <cstring>
#include <new>

namespace tsf
{
namespace
{
constexpr wchar_t TimerWindowClass[] = L"XiaoShuangImeTsfPulseWindow";
constexpr UINT WmPulse = WM_APP + 1;
constexpr UINT_PTR KeepAliveTimerId = 1;
constexpr UINT KeepAliveIntervalMs = 150;
constexpr ULONGLONG RequestBudgetMs = 60;
constexpr DWORD LangBarSinkCookie = 0x58534C42; // XSLB

SRWLOCK gTimerClassLock = SRWLOCK_INIT;
LONG gTimerClassUsers = 0;

bool AcquireTimerWindowClass(WNDPROC proc)
{
    AcquireSRWLockExclusive(&gTimerClassLock);
    bool ok = true;
    if (gTimerClassUsers == 0)
    {
        WNDCLASSW wc{};
        wc.lpfnWndProc = proc;
        wc.hInstance = module;
        wc.lpszClassName = TimerWindowClass;
        if (!RegisterClassW(&wc) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS)
            ok = false;
    }
    if (ok) ++gTimerClassUsers;
    ReleaseSRWLockExclusive(&gTimerClassLock);
    return ok;
}

void ReleaseTimerWindowClass()
{
    AcquireSRWLockExclusive(&gTimerClassLock);
    if (gTimerClassUsers > 0 && --gTimerClassUsers == 0)
        UnregisterClassW(TimerWindowClass, module);
    ReleaseSRWLockExclusive(&gTimerClassLock);
}

bool IsLeftShiftKey(WPARAM key, LPARAM lParam)
{
    if (key == VK_LSHIFT) return true;
    if (key != VK_SHIFT) return false;
    const UINT scanCode = static_cast<UINT>((lParam >> 16) & 0xFF);
    return scanCode != 0 && MapVirtualKeyW(scanCode, MAPVK_VSC_TO_VK_EX) == VK_LSHIFT;
}

bool IsChinesePunctuationKey(WPARAM key, bool shift)
{
    switch (key)
    {
    case VK_OEM_COMMA:
    case VK_OEM_PERIOD:
    case VK_OEM_1:
    case VK_OEM_2:
    case VK_OEM_3:
    case VK_OEM_4:
    case VK_OEM_5:
    case VK_OEM_6:
    case VK_OEM_7:
    case VK_OEM_MINUS:
    case VK_OEM_PLUS:
        return true;
    default:
        return shift && (key == '1' || key == '4' || key == '6' || key == '8' || key == '9' || key == '0');
    }
}

bool IsSentenceBoundaryKey(WPARAM key, bool shift)
{
    if (key == VK_RETURN) return true;
    if (shift && key == '1') return true; // '!'
    switch (key)
    {
    case VK_OEM_PERIOD:
    case VK_OEM_COMMA:
    case VK_OEM_1: // ; :
    case VK_OEM_2: // / ?
    case VK_OEM_4: // [ {
    case VK_OEM_6: // ] }
    case VK_OEM_7: // ' "
        return true;
    default:
        return false;
    }
}

bool IsModifierKey(WPARAM key)
{
    switch (key)
    {
    case VK_SHIFT:
    case VK_LSHIFT:
    case VK_RSHIFT:
    case VK_CONTROL:
    case VK_LCONTROL:
    case VK_RCONTROL:
    case VK_MENU:
    case VK_LMENU:
    case VK_RMENU:
    case VK_LWIN:
    case VK_RWIN:
    case VK_CAPITAL:
    case VK_NUMLOCK:
    case VK_SCROLL:
        return true;
    default:
        return false;
    }
}

DWORD ReadModifierFlags()
{
    DWORD flags = 0;
    if ((GetKeyState(VK_SHIFT) & 0x8000) != 0) flags |= Shift;
    if ((GetKeyState(VK_CAPITAL) & 0x0001) != 0) flags |= Caps;
    if ((GetKeyState(VK_CONTROL) & 0x8000) != 0 ||
        (GetKeyState(VK_MENU) & 0x8000) != 0 ||
        (GetKeyState(VK_LWIN) & 0x8000) != 0 ||
        (GetKeyState(VK_RWIN) & 0x8000) != 0)
        flags |= Shortcut;
    return flags;
}

HWND ResolveContextWindow(ITfContext* context)
{
    if (context)
    {
        ComPtr<ITfContextView> view;
        HWND hwnd = nullptr;
        if (SUCCEEDED(context->GetActiveView(&view)) && view &&
            SUCCEEDED(view->GetWnd(&hwnd)) && hwnd)
            return hwnd;
    }

    if (HWND focused = GetFocus())
        return focused;
    if (HWND active = GetActiveWindow())
        return active;

    HWND foreground = GetForegroundWindow();
    if (foreground && GetWindowThreadProcessId(foreground, nullptr) == GetCurrentThreadId())
        return foreground;
    return nullptr;
}

bool IsValidCaretRect(const RECT& rect)
{
    return (rect.right > rect.left || rect.bottom > rect.top) &&
           rect.right >= rect.left && rect.bottom >= rect.top &&
           (rect.right - rect.left) < 4000 && (rect.bottom - rect.top) < 2000;
}

bool IsPasswordWindow(HWND hwnd)
{
    if (!hwnd) return false;
    const LONG style = GetWindowLongW(hwnd, GWL_STYLE);
    if ((style & ES_PASSWORD) == 0) return false;

    wchar_t className[64]{};
    const int len = GetClassNameW(hwnd, className, ARRAYSIZE(className));
    if (len <= 0) return false;
    return _wcsicmp(className, L"Edit") == 0 ||
           _wcsnicmp(className, L"RichEdit", 8) == 0 ||
           _wcsnicmp(className, L"RICHEDIT", 8) == 0;
}

bool IsSensitiveInputScope(InputScope scope)
{
    switch (scope)
    {
    case IS_PASSWORD:
    case IS_NUMERIC_PASSWORD:
    case IS_NUMERIC_PIN:
    case IS_ALPHANUMERIC_PIN:
    case IS_ALPHANUMERIC_PIN_SET:
        return true;
    default:
        return false;
    }
}

bool IsCompartmentFlagSet(ITfContext* context, REFGUID guid)
{
    ComPtr<ITfCompartmentMgr> mgr;
    if (!context || FAILED(context->QueryInterface(IID_PPV_ARGS(&mgr))) || !mgr)
        return false;
    ComPtr<ITfCompartment> comp;
    if (FAILED(mgr->GetCompartment(guid, &comp)) || !comp)
        return false;
    VARIANT value{};
    VariantInit(&value);
    const bool set = SUCCEEDED(comp->GetValue(&value)) && value.vt == VT_I4 && value.lVal != 0;
    VariantClear(&value);
    return set;
}

bool IsPasswordContext(ITfContext* context, TfEditCookie cookie, HWND hwnd)
{
    if (!context) return true;
    if (IsPasswordWindow(hwnd)) return true;

    TF_STATUS status{};
    if (SUCCEEDED(context->GetStatus(&status)) && (status.dwDynamicFlags & TF_SD_READONLY) != 0)
        return true;

    if (IsCompartmentFlagSet(context, GUID_COMPARTMENT_KEYBOARD_DISABLED) ||
        IsCompartmentFlagSet(context, GUID_COMPARTMENT_EMPTYCONTEXT))
        return true;

    TF_SELECTION selection{};
    ULONG fetched = 0;
    if (FAILED(context->GetSelection(cookie, TF_DEFAULT_SELECTION, 1, &selection, &fetched)) ||
        fetched == 0 || !selection.range)
        return false;

    ComPtr<ITfRange> range;
    range.Attach(selection.range);

    ComPtr<ITfReadOnlyProperty> prop;
    static constexpr GUID PropInputScopeGuid{
        0x1713dd5a, 0x68e7, 0x4a5b, {0x9a, 0xf6, 0x59, 0x2a, 0x59, 0x5c, 0x77, 0x8d}
    };
    if (FAILED(context->GetAppProperty(PropInputScopeGuid, &prop)) || !prop)
        return false;

    VARIANT value{};
    VariantInit(&value);
    bool isPassword = false;
    if (SUCCEEDED(prop->GetValue(cookie, range.Get(), &value)) &&
        value.vt == VT_UNKNOWN && value.punkVal)
    {
        ComPtr<ITfInputScope> inputScope;
        if (SUCCEEDED(value.punkVal->QueryInterface(IID_PPV_ARGS(&inputScope))) && inputScope)
        {
            InputScope* scopes = nullptr;
            UINT count = 0;
            if (SUCCEEDED(inputScope->GetInputScopes(&scopes, &count)) && scopes)
            {
                for (UINT i = 0; i < count; ++i)
                {
                    if (IsSensitiveInputScope(scopes[i]))
                    {
                        isPassword = true;
                        break;
                    }
                }
                CoTaskMemFree(scopes);
            }
        }
    }
    VariantClear(&value);
    return isPassword;
}

HICON CreateModeIcon(const wchar_t* text, COLORREF bgColor)
{
    constexpr int size = 16;
    HDC screenDc = GetDC(nullptr);
    if (!screenDc) return nullptr;

    HDC memDc = CreateCompatibleDC(screenDc);
    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = size;
    bmi.bmiHeader.biHeight = -size;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HBITMAP colorBmp = CreateDIBSection(screenDc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    HBITMAP maskBmp = CreateBitmap(size, size, 1, 1, nullptr);
    HICON icon = nullptr;

    if (memDc && colorBmp && maskBmp)
    {
        HGDIOBJ oldBmp = SelectObject(memDc, colorBmp);

        HBRUSH bgBrush = CreateSolidBrush(bgColor);
        RECT rc{0, 0, size, size};
        FillRect(memDc, &rc, bgBrush);
        DeleteObject(bgBrush);

        LOGFONTW lf{};
        lf.lfHeight = -12;
        lf.lfWeight = FW_SEMIBOLD;
        lf.lfQuality = CLEARTYPE_QUALITY;
        StringCchCopyW(lf.lfFaceName, ARRAYSIZE(lf.lfFaceName), L"Microsoft YaHei UI");
        HFONT font = CreateFontIndirectW(&lf);
        HGDIOBJ oldFont = font ? SelectObject(memDc, font) : nullptr;

        SetBkMode(memDc, TRANSPARENT);
        SetTextColor(memDc, RGB(255, 255, 255));
        DrawTextW(memDc, text, -1, &rc, DT_CENTER | DT_VCENTER | DT_SINGLELINE);

        if (bits)
        {
            auto* pixels = static_cast<DWORD*>(bits);
            for (int i = 0; i < size * size; ++i)
                pixels[i] |= 0xFF000000u;
        }

        if (oldFont) SelectObject(memDc, oldFont);
        if (font) DeleteObject(font);
        SelectObject(memDc, oldBmp);

        ICONINFO info{};
        info.fIcon = TRUE;
        info.hbmMask = maskBmp;
        info.hbmColor = colorBmp;
        icon = CreateIconIndirect(&info);
    }

    if (maskBmp) DeleteObject(maskBmp);
    if (colorBmp) DeleteObject(colorBmp);
    if (memDc) DeleteDC(memDc);
    ReleaseDC(nullptr, screenDc);
    return icon;
}
} // namespace

class Service::EditSession final : public ITfEditSession, private Counted
{
public:
    EditSession(Service* owner, ITfContext* context, Edit action, WPARAM key, unsigned generation,
        ITfComposition* cancelComposition = nullptr)
        : owner_(owner), context_(context), cancelComposition_(cancelComposition),
          action_(action), key_(key), generation_(generation)
    {
        owner_->AddRef();
    }

    ~EditSession()
    {
        owner_->Release();
    }

    STDMETHODIMP QueryInterface(REFIID iid, void** object) override
    {
        if (!object) return E_INVALIDARG;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_ITfEditSession))
        {
            *object = static_cast<ITfEditSession*>(this);
            AddRef();
            return S_OK;
        }
        *object = nullptr;
        return E_NOINTERFACE;
    }

    STDMETHODIMP_(ULONG) AddRef() override { return AddReference(); }

    STDMETHODIMP_(ULONG) Release() override
    {
        const LONG remaining = RemoveReference();
        if (remaining == 0) delete this;
        return static_cast<ULONG>(remaining);
    }

    STDMETHODIMP DoEditSession(TfEditCookie cookie) override
    {
        return owner_->RunEdit(*this, cookie);
    }

    ITfContext* Context() const { return context_.Get(); }
    ITfComposition* CancelComposition() const { return cancelComposition_.Get(); }
    Edit Action() const { return action_; }
    WPARAM Key() const { return key_; }
    unsigned Generation() const { return generation_; }
    bool Eaten() const { return eaten_; }
    void SetEaten(bool value) { eaten_ = value; }

private:
    Service* owner_;
    ComPtr<ITfContext> context_;
    ComPtr<ITfComposition> cancelComposition_;
    Edit action_;
    WPARAM key_;
    unsigned generation_;
    bool eaten_ = false;
};

HRESULT CreateService(REFIID iid, void** object)
{
    if (!object) return E_INVALIDARG;
    *object = nullptr;
    auto* service = new (std::nothrow) Service();
    if (!service) return E_OUTOFMEMORY;
    const HRESULT hr = service->QueryInterface(iid, object);
    service->Release();
    return hr;
}

STDMETHODIMP Service::QueryInterface(REFIID iid, void** object)
{
    if (!object) return E_INVALIDARG;
    if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_ITfTextInputProcessor) ||
        IsEqualIID(iid, IID_ITfTextInputProcessorEx))
        *object = static_cast<ITfTextInputProcessorEx*>(this);
    else if (IsEqualIID(iid, IID_ITfThreadMgrEventSink))
        *object = static_cast<ITfThreadMgrEventSink*>(this);
    else if (IsEqualIID(iid, IID_ITfKeyEventSink))
        *object = static_cast<ITfKeyEventSink*>(this);
    else if (IsEqualIID(iid, IID_ITfCompositionSink))
        *object = static_cast<ITfCompositionSink*>(this);
    else if (IsEqualIID(iid, IID_ITfTextLayoutSink))
        *object = static_cast<ITfTextLayoutSink*>(this);
    else if (IsEqualIID(iid, IID_ITfDisplayAttributeProvider))
        *object = static_cast<ITfDisplayAttributeProvider*>(this);
    else if (IsEqualIID(iid, IID_ITfLangBarItem) || IsEqualIID(iid, IID_ITfLangBarItemButton))
        *object = static_cast<ITfLangBarItemButton*>(this);
    else if (IsEqualIID(iid, IID_ITfSource))
        *object = static_cast<ITfSource*>(this);
    else
    {
        *object = nullptr;
        return E_NOINTERFACE;
    }

    AddRef();
    return S_OK;
}

STDMETHODIMP_(ULONG) Service::Release()
{
    const LONG remaining = RemoveReference();
    if (remaining == 0) delete this;
    return static_cast<ULONG>(remaining);
}

STDMETHODIMP Service::Activate(ITfThreadMgr* manager, TfClientId clientId)
{
    return ActivateEx(manager, clientId, 0);
}

STDMETHODIMP Service::ActivateEx(ITfThreadMgr* manager, TfClientId clientId, DWORD flags)
{
    if (!manager) return E_INVALIDARG;
    manager_ = manager;
    clientId_ = clientId;
    secureMode_ = (flags & TF_TMAE_SECUREMODE) != 0;

    ComPtr<ITfCategoryMgr> categoryMgr;
    if (SUCCEEDED(CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&categoryMgr))))
        categoryMgr->RegisterGUID(PreeditId, &attribute_);

    if (SUCCEEDED(manager_->QueryInterface(IID_PPV_ARGS(&managerSource_))) && managerSource_)
    {
        managerSource_->AdviseSink(IID_ITfThreadMgrEventSink,
            static_cast<ITfThreadMgrEventSink*>(this), &managerCookie_);
    }

    if (SUCCEEDED(manager_->QueryInterface(IID_PPV_ARGS(&keys_))) && keys_)
    {
        if (SUCCEEDED(keys_->AdviseKeyEventSink(clientId_, static_cast<ITfKeyEventSink*>(this), TRUE)))
            keySinkAdvised_ = true;
    }

    if (SUCCEEDED(manager_->QueryInterface(IID_PPV_ARGS(&bar_))) && bar_)
        bar_->AddItem(static_cast<ITfLangBarItemButton*>(this));

    timerClassAcquired_ = AcquireTimerWindowClass(TimerWindowProc);
    if (timerClassAcquired_)
    {
        timer_ = CreateWindowExW(0, TimerWindowClass, L"", 0, 0, 0, 0, 0,
            HWND_MESSAGE, nullptr, module, this);
        if (timer_)
            SetTimer(timer_, KeepAliveTimerId, KeepAliveIntervalMs, nullptr);
    }

    TrackTop();
    return S_OK;
}

STDMETHODIMP Service::Deactivate()
{
    ++generation_;
    if (timer_)
    {
        KillTimer(timer_, KeepAliveTimerId);
        DestroyWindow(timer_);
        timer_ = nullptr;
    }
    if (timerClassAcquired_)
    {
        ReleaseTimerWindowClass();
        timerClassAcquired_ = false;
    }

    Disconnect();

    if (bar_)
    {
        bar_->RemoveItem(static_cast<ITfLangBarItemButton*>(this));
        bar_.Reset();
    }
    barSink_.Reset();

    if (keys_ && keySinkAdvised_)
    {
        keys_->UnadviseKeyEventSink(clientId_);
        keySinkAdvised_ = false;
    }
    keys_.Reset();

    if (managerSource_ && managerCookie_ != TF_INVALID_COOKIE)
    {
        managerSource_->UnadviseSink(managerCookie_);
        managerCookie_ = TF_INVALID_COOKIE;
    }
    managerSource_.Reset();
    manager_.Reset();
    clientId_ = TF_CLIENTID_NULL;
    attribute_ = TF_INVALID_GUIDATOM;
    secureMode_ = false;
    return S_OK;
}

STDMETHODIMP Service::OnSetFocus(ITfDocumentMgr* focus, ITfDocumentMgr*)
{
    ComPtr<ITfContext> top;
    if (focus) focus->GetTop(&top);
    Track(top.Get());
    return S_OK;
}

STDMETHODIMP Service::OnPushContext(ITfContext*)
{
    TrackTop();
    return S_OK;
}

STDMETHODIMP Service::OnPopContext(ITfContext*)
{
    TrackTop();
    return S_OK;
}

STDMETHODIMP Service::OnSetFocus(BOOL foreground)
{
    foreground_ = (foreground != FALSE);
    if (!foreground_)
    {
        ++generation_;
        FlushPendingCommitAck(context_.Get());
        if (context_ && composition_)
        {
            ComPtr<ITfComposition> oldComp = std::move(composition_);
            inlineLength_ = 0;
            RequestEdit(context_.Get(), Edit::Cancel, 0, nullptr, oldComp.Get());
        }
        canRollbackCommit_ = false;
        hasActiveSentence_ = false;
        lshiftDownAlone_ = false;
        pipe_.Close();
        UpdateMode(false, chinese_);
    }
    else
    {
        TrackTop();
    }
    return S_OK;
}

STDMETHODIMP Service::OnTestKeyDown(ITfContext* context, WPARAM key, LPARAM lParam, BOOL* eaten)
{
    if (!eaten) return E_INVALIDARG;
    *eaten = FALSE;
    if (secureMode_ || !context)
        return S_OK;

    if (context != context_.Get())
        Track(context);

    if (IsLeftShiftKey(key, lParam))
    {
        if ((lParam & 0x40000000) == 0 && (ReadModifierFlags() & Shortcut) == 0)
            lshiftDownAlone_ = true;
        return S_OK;
    }

    lshiftDownAlone_ = false;
    if (IsModifierKey(key))
        return S_OK;

    // Any non-Backspace key (including cursor movement like Left/Right/Up/Down/Home/End)
    // ends the immediate post-commit rollback window so a later Backspace won't roll back learning.
    if (canRollbackCommit_ && key != VK_BACK)
        canRollbackCommit_ = false;

    if (!online_)
    {
        if (!pipe_.CanConnectNow())
            return S_OK;
        // Allow an immediate connect attempt on the first letter keystroke (e.g. right after
        // switching into WeChat/Qt6 before the keepalive pulse fires). If the host is offline,
        // OnKeyDown fails fast (<1ms) and passes the key through with *eaten = FALSE.
        const DWORD flags = ReadModifierFlags();
        const bool isPlainLetter = (flags & (Shift | Caps | Shortcut)) == 0 && key >= 'A' && key <= 'Z';
        if (isPlainLetter)
        {
            *eaten = TRUE;
            return S_OK;
        }
        Pulse();
        return S_OK;
    }

    *eaten = CanTest(context, key) ? TRUE : FALSE;
    return S_OK;
}

STDMETHODIMP Service::OnTestKeyUp(ITfContext* context, WPARAM key, LPARAM lParam, BOOL* eaten)
{
    if (!eaten) return E_INVALIDARG;
    *eaten = FALSE;
    if (!secureMode_ && IsCurrent(context) && lshiftDownAlone_ && IsLeftShiftKey(key, lParam))
    {
        lshiftDownAlone_ = false;
        if (online_)
        {
            toggle_ = true;
            Pulse();
        }
    }
    return S_OK;
}

STDMETHODIMP Service::OnKeyDown(ITfContext* context, WPARAM key, LPARAM, BOOL* eaten)
{
    if (!eaten) return E_INVALIDARG;
    *eaten = FALSE;
    if (secureMode_ || !context || IsModifierKey(key))
        return S_OK;

    if (context != context_.Get())
        Track(context);

    if (!online_)
    {
        if (!pipe_.CanConnectNow())
            return S_OK;
        const DWORD flags = ReadModifierFlags();
        const bool isPlainLetter = (flags & (Shift | Caps | Shortcut)) == 0 && key >= 'A' && key <= 'Z';
        if (!isPlainLetter)
        {
            Pulse();
            return S_OK;
        }
    }
    else if (!CanTest(context, key))
    {
        return S_OK;
    }

    const HRESULT hr = RequestEdit(context, Edit::Key, key, eaten);
    if (FAILED(hr))
        *eaten = FALSE;
    return S_OK;
}

STDMETHODIMP Service::OnKeyUp(ITfContext*, WPARAM, LPARAM, BOOL* eaten)
{
    if (!eaten) return E_INVALIDARG;
    *eaten = FALSE;
    return S_OK;
}

STDMETHODIMP Service::OnPreservedKey(ITfContext*, REFGUID, BOOL* eaten)
{
    if (!eaten) return E_INVALIDARG;
    *eaten = FALSE;
    return S_OK;
}

STDMETHODIMP Service::OnCompositionTerminated(TfEditCookie cookie, ITfComposition* composition)
{
    if (!composition || composition_.Get() == composition)
    {
        ITfComposition* target = composition ? composition : composition_.Get();
        if (target && cookie != TF_INVALID_EDIT_COOKIE)
        {
            ComPtr<ITfRange> range;
            if (SUCCEEDED(target->GetRange(&range)) && range)
            {
                if (context_)
                {
                    ComPtr<ITfProperty> prop;
                    if (SUCCEEDED(context_->GetProperty(GUID_PROP_ATTRIBUTE, &prop)) && prop)
                        prop->Clear(cookie, range.Get());
                }
                range->SetText(cookie, 0, L"", 0);
            }
        }
        composition_.Reset();
        inlineLength_ = 0;
        canRollbackCommit_ = false;
        hasActiveSentence_ = false;
        commitResult_ = 0;
        ++generation_;
        // Close pipe so the host immediately resets its session and discards stale RawInput
        // instead of re-sending the old preedit on the next Sync.
        pipe_.Close();
        Pulse();
    }
    return S_OK;
}

STDMETHODIMP Service::OnLayoutChange(ITfContext* context, TfLayoutCode code, ITfContextView*)
{
    // Never pulse re-entrantly from our own edit session or when we already have a valid caret,
    // otherwise Win32 Edit / CUAS fires OnLayoutChange on every TF_ES_READWRITE Pulse in an infinite loop!
    if (!inEditSession_ && !hasCaret_ && IsCurrent(context) &&
        (code == TF_LC_CHANGE || code == TF_LC_CREATE) &&
        (inlineLength_ > 0 || wantLayout_))
    {
        Pulse();
    }
    return S_OK;
}

STDMETHODIMP Service::EnumDisplayAttributeInfo(IEnumTfDisplayAttributeInfo** enumerator)
{
    return EnumeratePreeditDisplayAttributes(enumerator);
}

STDMETHODIMP Service::GetDisplayAttributeInfo(REFGUID guid, ITfDisplayAttributeInfo** info)
{
    if (!info) return E_INVALIDARG;
    *info = nullptr;
    if (!IsEqualGUID(guid, PreeditId)) return E_INVALIDARG;
    return GetPreeditDisplayAttribute(info);
}

STDMETHODIMP Service::GetInfo(TF_LANGBARITEMINFO* info)
{
    if (!info) return E_INVALIDARG;
    ZeroMemory(info, sizeof(*info));
    info->clsidService = ServiceId;
    info->guidItem = GUID_LBI_INPUTMODE;
    info->dwStyle = TF_LBI_STYLE_BTN_BUTTON | TF_LBI_STYLE_SHOWNINTRAY;
    info->ulSort = 0;
    StringCchCopyW(info->szDescription, ARRAYSIZE(info->szDescription), ProfileName);
    return S_OK;
}

STDMETHODIMP Service::GetStatus(DWORD* status)
{
    if (!status) return E_INVALIDARG;
    *status = barHidden_ ? TF_LBI_STATUS_HIDDEN : 0;
    return S_OK;
}

STDMETHODIMP Service::Show(BOOL show)
{
    barHidden_ = !show;
    if (barSink_)
        barSink_->OnUpdate(TF_LBI_STATUS);
    return S_OK;
}

STDMETHODIMP Service::GetTooltipString(BSTR* tooltip)
{
    if (!tooltip) return E_INVALIDARG;
    *tooltip = SysAllocString(ProfileName);
    return *tooltip ? S_OK : E_OUTOFMEMORY;
}

STDMETHODIMP Service::OnClick(TfLBIClick click, POINT, const RECT*)
{
    if (click == TF_LBI_CLK_LEFT)
    {
        toggle_ = true;
        Pulse();
    }
    return S_OK;
}

STDMETHODIMP Service::GetIcon(HICON* icon)
{
    if (!icon) return E_INVALIDARG;
    const COLORREF bg = !online_ ? RGB(108, 114, 128) : (chinese_ ? RGB(37, 99, 235) : RGB(71, 85, 105));
    *icon = CreateModeIcon(ModeText(), bg);
    return *icon ? S_OK : E_FAIL;
}

STDMETHODIMP Service::GetText(BSTR* text)
{
    if (!text) return E_INVALIDARG;
    *text = SysAllocString(ModeText());
    return *text ? S_OK : E_OUTOFMEMORY;
}

STDMETHODIMP Service::AdviseSink(REFIID iid, IUnknown* sink, DWORD* cookie)
{
    if (!sink || !cookie) return E_INVALIDARG;
    *cookie = TF_INVALID_COOKIE;
    if (!IsEqualIID(iid, IID_ITfLangBarItemSink)) return CONNECT_E_CANNOTCONNECT;
    if (barSink_) return CONNECT_E_ADVISELIMIT;

    const HRESULT hr = sink->QueryInterface(IID_PPV_ARGS(&barSink_));
    if (SUCCEEDED(hr)) *cookie = LangBarSinkCookie;
    return hr;
}

STDMETHODIMP Service::UnadviseSink(DWORD cookie)
{
    if (cookie != LangBarSinkCookie || !barSink_) return CONNECT_E_NOCONNECTION;
    barSink_.Reset();
    return S_OK;
}

LRESULT CALLBACK Service::TimerWindowProc(HWND hwnd, UINT message, WPARAM wp, LPARAM lp)
{
    if (message == WM_NCCREATE)
    {
        auto* create = reinterpret_cast<CREATESTRUCTW*>(lp);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(create->lpCreateParams));
        return TRUE;
    }

    auto* self = reinterpret_cast<Service*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    if (!self) return DefWindowProcW(hwnd, message, wp, lp);

    if (message == WmPulse)
    {
        self->pulseQueued_ = false;
        if (self->foreground_ && self->context_)
            self->RequestEdit(self->context_.Get(), Edit::Pulse, 0, nullptr);
        return 0;
    }

    if (message == WM_TIMER && wp == KeepAliveTimerId)
    {
        if (self->foreground_ && self->context_)
            self->RequestEdit(self->context_.Get(), Edit::Pulse, 0, nullptr);
        return 0;
    }

    return DefWindowProcW(hwnd, message, wp, lp);
}

void Service::Track(ITfContext* context)
{
    if (context == context_.Get())
        return;

    ++generation_;
    ComPtr<ITfContext> oldContext = std::move(context_);
    ComPtr<ITfComposition> oldComp = std::move(composition_);
    FlushPendingCommitAck(oldContext.Get());
    if (oldContext && oldComp)
        RequestEdit(oldContext.Get(), Edit::Cancel, 0, nullptr, oldComp.Get());

    if (layoutSource_ && layoutCookie_ != TF_INVALID_COOKIE)
    {
        layoutSource_->UnadviseSink(layoutCookie_);
        layoutCookie_ = TF_INVALID_COOKIE;
    }
    layoutSource_.Reset();
    context_ = context;
    inlineLength_ = 0;
    hasCaret_ = false;
    wantLayout_ = false;
    canRollbackCommit_ = false;
    hasActiveSentence_ = false;
    lshiftDownAlone_ = false;
    commitResult_ = 0;

    // Close the pipe on every context switch so the host resets session state
    // even when switching between two TSF controls inside the same HWND.
    pipe_.Close();

    if (context_ && !secureMode_)
    {
        foreground_ = true;
        if (SUCCEEDED(context_->QueryInterface(IID_PPV_ARGS(&layoutSource_))) && layoutSource_)
        {
            layoutSource_->AdviseSink(IID_ITfTextLayoutSink,
                static_cast<ITfTextLayoutSink*>(this), &layoutCookie_);
        }
        Pulse();
    }
    else
    {
        UpdateMode(false, chinese_);
    }
}

void Service::TrackTop()
{
    ComPtr<ITfDocumentMgr> focus;
    if (manager_ && SUCCEEDED(manager_->GetFocus(&focus)) && focus)
    {
        ComPtr<ITfContext> top;
        focus->GetTop(&top);
        Track(top.Get());
        return;
    }
    Track(nullptr);
}

void Service::FlushPendingCommitAck(ITfContext* context)
{
    if (commitResult_ == 0 || !context || secureMode_)
        return;

    const DWORD pendingAck = commitResult_;
    commitResult_ = 0;

    HWND hwnd = ResolveContextWindow(context);
    if (!hwnd)
        return;

    Request request{};
    request.command = Command::Sync;
    request.threadId = GetCurrentThreadId();
    request.flags = ReadModifierFlags();
    request.window = reinterpret_cast<ULONGLONG>(hwnd);
    request.deadline = GetTickCount64() + 30;
    request.value = pendingAck;

    Reply reply{};
    pipe_.Exchange(request, reply);
}

void Service::Disconnect()
{
    ComPtr<ITfContext> oldContext = std::move(context_);
    ComPtr<ITfComposition> oldComp = std::move(composition_);
    FlushPendingCommitAck(oldContext.Get());
    if (oldContext && oldComp)
        RequestEdit(oldContext.Get(), Edit::Cancel, 0, nullptr, oldComp.Get());

    if (layoutSource_ && layoutCookie_ != TF_INVALID_COOKIE)
    {
        layoutSource_->UnadviseSink(layoutCookie_);
        layoutCookie_ = TF_INVALID_COOKIE;
    }
    layoutSource_.Reset();
    inlineLength_ = 0;
    hasCaret_ = false;
    wantLayout_ = false;
    canRollbackCommit_ = false;
    hasActiveSentence_ = false;
    lshiftDownAlone_ = false;
    foreground_ = false;
    commitResult_ = 0;
    pipe_.Close();
    UpdateMode(false, chinese_);
}

void Service::Pulse()
{
    if (secureMode_ || !timer_ || !context_ || pulseQueued_)
        return;
    pulseQueued_ = true;
    if (!PostMessageW(timer_, WmPulse, 0, 0))
        pulseQueued_ = false;
}

HRESULT Service::RequestEdit(ITfContext* context, Edit action, WPARAM key, BOOL* eaten,
    ITfComposition* cancelComposition)
{
    if (!context) return E_INVALIDARG;
    auto* session = new (std::nothrow) EditSession(this, context, action, key, generation_, cancelComposition);
    if (!session) return E_OUTOFMEMORY;

    const DWORD flags = action == Edit::Key
        ? (TF_ES_SYNC | TF_ES_READWRITE)
        : (TF_ES_ASYNCDONTCARE | TF_ES_READWRITE);
    HRESULT sessionHr = S_OK;
    HRESULT hr = context->RequestEditSession(clientId_, session, flags, &sessionHr);

    // WeChat 4.0 / WeCom (Qt6 / CUAS) frequently reject TF_ES_SYNC with TF_E_SYNCHRONOUS
    // once an active composition is open. Fall back to TF_ES_ASYNCDONTCARE so keystrokes
    // are queued and processed instead of silently dropped and freezing on the first letter.
    if (action == Edit::Key && (hr == TF_E_SYNCHRONOUS || hr == TS_E_NOLOCK))
    {
        const bool shouldEatAsync = inlineLength_ > 0 ||
            (key >= 'A' && key <= 'Z') ||
            (wantLayout_ && key >= '1' && key <= '9');
        sessionHr = S_OK;
        hr = context->RequestEditSession(clientId_, session, TF_ES_ASYNCDONTCARE | TF_ES_READWRITE, &sessionHr);
        if (eaten)
            *eaten = (shouldEatAsync && SUCCEEDED(hr) && SUCCEEDED(sessionHr)) ? TRUE : FALSE;
    }
    else if (eaten)
    {
        *eaten = (SUCCEEDED(hr) && SUCCEEDED(sessionHr) && session->Eaten()) ? TRUE : FALSE;
    }

    session->Release();
    return SUCCEEDED(hr) ? sessionHr : hr;
}

HRESULT Service::RunEdit(EditSession& session, TfEditCookie cookie)
{
    struct EditGuard { bool& flag; EditGuard(bool& f) : flag(f) { flag = true; } ~EditGuard() { flag = false; } } guard(inEditSession_);

    if (session.Action() == Edit::Cancel)
    {
        CancelInline(session.Context(), cookie, session.CancelComposition());
        return S_OK;
    }

    if (secureMode_ || session.Generation() != generation_ || !IsCurrent(session.Context()))
        return S_OK;

    HWND hwnd = ResolveContextWindow(session.Context());
    if (!hwnd)
        return S_OK;

    if (IsPasswordContext(session.Context(), cookie, hwnd))
    {
        CancelInline(session.Context(), cookie);
        canRollbackCommit_ = false;
        hasActiveSentence_ = false;
        commitResult_ = 0;
        wantLayout_ = false;
        pipe_.Close();
        UpdateMode(false, chinese_);
        session.SetEaten(false);
        return S_OK;
    }

    MeasureCaret(session.Context(), cookie);

    DWORD flags = ReadModifierFlags();
    if (hasCaret_) flags |= CaretValid;
    const ULONGLONG deadline = GetTickCount64() + RequestBudgetMs;

    // Flush any pending commit acknowledgement before sending a new Key or Toggle
    // so the host never skips the new key while still waiting for the previous commit receipt.
    if (commitResult_ != 0 && (session.Action() == Edit::Key || toggle_))
    {
        const DWORD pendingAck = commitResult_;
        commitResult_ = 0;
        bool ackEaten = false;
        if (!Sync(session.Context(), cookie, hwnd, Command::Sync, pendingAck, flags, deadline, ackEaten))
        {
            CancelInline(session.Context(), cookie);
            UpdateMode(false, chinese_);
            session.SetEaten(false);
            return S_OK;
        }
        MeasureCaret(session.Context(), cookie);
        flags = ReadModifierFlags() | (hasCaret_ ? CaretValid : 0);
    }

    Command command = Command::Sync;
    DWORD value = 0;
    if (toggle_)
    {
        command = Command::Toggle;
        toggle_ = false;
    }
    else if (session.Action() == Edit::Key)
    {
        command = Command::Key;
        value = static_cast<DWORD>(session.Key());
        if (session.Key() == VK_BACK || inlineLength_ == 0)
            canRollbackCommit_ = false;
        if (inlineLength_ == 0 && IsSentenceBoundaryKey(session.Key(), (flags & Shift) != 0))
            hasActiveSentence_ = false;
    }
    else if (commitResult_ != 0)
    {
        command = Command::Sync;
        value = commitResult_;
        commitResult_ = 0;
    }

    bool eaten = false;
    if (!Sync(session.Context(), cookie, hwnd, command, value, flags, deadline, eaten))
    {
        CancelInline(session.Context(), cookie);
        UpdateMode(false, chinese_);
        session.SetEaten(false);
        return S_OK;
    }

    session.SetEaten(eaten);
    return S_OK;
}

bool Service::Sync(ITfContext* context, TfEditCookie cookie, HWND window, Command command,
    DWORD value, DWORD flags, ULONGLONG deadline, bool& eaten)
{
    Request request{};
    request.command = command;
    request.threadId = GetCurrentThreadId();
    request.flags = flags;
    request.window = reinterpret_cast<ULONGLONG>(window);
    request.deadline = deadline;
    request.value = value;
    request.caret = caret_;

    Reply reply{};
    if (!pipe_.Exchange(request, reply))
        return false;

    const bool chinese = (reply.header.flags & Chinese) != 0;
    UpdateMode(true, chinese);
    wantLayout_ = (reply.header.flags & WantLayout) != 0;
    eaten = (reply.header.flags & Eaten) != 0;

    const std::wstring_view preedit(reply.text.data(), reply.header.preeditLength);
    const std::wstring_view commit(reply.text.data() + reply.header.preeditLength, reply.header.commitLength);

    if ((reply.header.flags & Commit) != 0 && !commit.empty())
    {
        const bool ok = composition_
            ? FinishComposition(cookie, commit)
            : InsertCommit(context, cookie, commit);
        if (ok)
        {
            commitResult_ = 1u;
            canRollbackCommit_ = true;
            hasActiveSentence_ = true;
            Pulse();
        }
        else
        {
            commitResult_ = 0;
            canRollbackCommit_ = false;
            eaten = false;
            // Editor rejected commit text: close pipe so host resets its pending/RawInput state.
            pipe_.Close();
        }
    }
    else if (!preedit.empty())
    {
        const bool hadCaret = hasCaret_;
        if (WritePreedit(context, cookie, preedit))
        {
            MeasureCaret(context, cookie);
            if (!hadCaret && hasCaret_)
                Pulse();
        }
        else
        {
            CancelInline(context, cookie);
            canRollbackCommit_ = false;
            eaten = false;
            // Editor rejected preedit write: close pipe so host clears the rejected key from RawInput.
            pipe_.Close();
        }
    }
    else if (composition_)
    {
        CancelInline(context, cookie);
    }

    return true;
}

bool Service::WritePreedit(ITfContext* context, TfEditCookie cookie, std::wstring_view text)
{
    if (!context || text.size() > TextLimit)
        return false;

    // Never rewrite unchanged preedit text: calling SetText/SetSelection on every keepalive
    // or OnLayoutChange Pulse triggers an infinite OnLayoutChange -> Pulse -> WritePreedit loop.
    if (composition_ && inlineLength_ == text.size() &&
        std::wmemcmp(inlineText_.data(), text.data(), text.size()) == 0)
        return true;

    if (!composition_)
    {
        ComPtr<ITfInsertAtSelection> inserter;
        ComPtr<ITfContextComposition> composer;
        ComPtr<ITfRange> range;
        if (FAILED(context->QueryInterface(IID_PPV_ARGS(&inserter))) ||
            FAILED(context->QueryInterface(IID_PPV_ARGS(&composer))) ||
            FAILED(inserter->InsertTextAtSelection(cookie, TF_IAS_QUERYONLY, nullptr, 0, &range)) ||
            !range)
            return false;

        if (FAILED(composer->StartComposition(cookie, range.Get(),
                static_cast<ITfCompositionSink*>(this), &composition_)) || !composition_)
            return false;
    }

    ComPtr<ITfRange> range;
    if (FAILED(composition_->GetRange(&range)) || !range)
        return false;

    if (FAILED(range->SetText(cookie, 0, text.data(), static_cast<LONG>(text.size()))))
        return false;

    composition_->ShiftEnd(cookie, range.Get());

    if (attribute_ != TF_INVALID_GUIDATOM)
    {
        ComPtr<ITfProperty> prop;
        if (SUCCEEDED(context->GetProperty(GUID_PROP_ATTRIBUTE, &prop)) && prop)
        {
            VARIANT attr{};
            attr.vt = VT_I4;
            attr.lVal = static_cast<LONG>(attribute_);
            prop->SetValue(cookie, range.Get(), &attr);
        }
    }

    std::wmemcpy(inlineText_.data(), text.data(), text.size());
    inlineLength_ = text.size();
    return true;
}

bool Service::InsertCommit(ITfContext* context, TfEditCookie cookie, std::wstring_view text)
{
    if (!context || text.empty() || text.size() > TextLimit)
        return false;

    ComPtr<ITfInsertAtSelection> inserter;
    ComPtr<ITfRange> range;
    if (FAILED(context->QueryInterface(IID_PPV_ARGS(&inserter))) ||
        FAILED(inserter->InsertTextAtSelection(cookie, 0, text.data(), static_cast<LONG>(text.size()), &range)) ||
        !range)
        return false;

    range->Collapse(cookie, TF_ANCHOR_END);
    TF_SELECTION selection{};
    selection.range = range.Get();
    selection.style.ase = TF_AE_NONE;
    selection.style.fInterimChar = FALSE;
    context->SetSelection(cookie, 1, &selection);
    return true;
}

bool Service::FinishComposition(TfEditCookie cookie, std::wstring_view text)
{
    if (!composition_ || !context_)
        return false;

    ComPtr<ITfRange> range;
    if (FAILED(composition_->GetRange(&range)) || !range)
    {
        composition_.Reset();
        inlineLength_ = 0;
        return false;
    }

    ComPtr<ITfProperty> prop;
    if (SUCCEEDED(context_->GetProperty(GUID_PROP_ATTRIBUTE, &prop)) && prop)
        prop->Clear(cookie, range.Get());

    const HRESULT setHr = range->SetText(cookie, 0, text.data(), static_cast<LONG>(text.size()));
    if (SUCCEEDED(setHr))
    {
        ComPtr<ITfRange> endRange;
        if (SUCCEEDED(range->Clone(&endRange)) && endRange)
        {
            endRange->Collapse(cookie, TF_ANCHOR_END);
            TF_SELECTION selection{};
            selection.range = endRange.Get();
            selection.style.ase = TF_AE_NONE;
            selection.style.fInterimChar = FALSE;
            context_->SetSelection(cookie, 1, &selection);
        }
    }
    else
    {
        // Best-effort clear of stale preedit pinyin before ending composition.
        range->SetText(cookie, 0, L"", 0);
    }

    composition_->EndComposition(cookie);
    composition_.Reset();
    inlineLength_ = 0;
    return SUCCEEDED(setHr);
}

void Service::CancelInline(ITfContext* context, TfEditCookie cookie, ITfComposition* target)
{
    ITfComposition* comp = target ? target : composition_.Get();
    if (comp)
    {
        ComPtr<ITfRange> range;
        if (SUCCEEDED(comp->GetRange(&range)) && range)
        {
            ITfContext* ownerContext = context ? context : context_.Get();
            if (ownerContext)
            {
                ComPtr<ITfProperty> prop;
                if (SUCCEEDED(ownerContext->GetProperty(GUID_PROP_ATTRIBUTE, &prop)) && prop)
                    prop->Clear(cookie, range.Get());
            }
            range->SetText(cookie, 0, L"", 0);
        }
        comp->EndComposition(cookie);
    }
    if (!target || target == composition_.Get())
    {
        composition_.Reset();
        inlineLength_ = 0;
    }
}

void Service::MeasureCaret(ITfContext* context, TfEditCookie cookie)
{
    hasCaret_ = false;
    if (!context) return;

    ComPtr<ITfContextView> view;
    if (SUCCEEDED(context->GetActiveView(&view)) && view)
    {
        ComPtr<ITfRange> range;
        if (composition_)
        {
            composition_->GetRange(&range);
        }
        else
        {
            TF_SELECTION selection{};
            ULONG fetched = 0;
            if (SUCCEEDED(context->GetSelection(cookie, TF_DEFAULT_SELECTION, 1, &selection, &fetched)) &&
                fetched > 0 && selection.range)
                range.Attach(selection.range);
        }

        if (range)
        {
            RECT rect{};
            BOOL clipped = FALSE;
            const HRESULT hr = view->GetTextExt(cookie, range.Get(), &rect, &clipped);
            if (SUCCEEDED(hr) && IsValidCaretRect(rect))
            {
                caret_ = rect;
                hasCaret_ = true;
                return;
            }
        }
    }

    // Fallback for CUAS / Qt6 / Win32 editors where GetTextExt returns TS_E_NOLAYOUT or empty rect.
    GUITHREADINFO gti{};
    gti.cbSize = sizeof(gti);
    if (GetGUIThreadInfo(GetCurrentThreadId(), &gti) && gti.hwndCaret)
    {
        RECT rect = gti.rcCaret;
        MapWindowPoints(gti.hwndCaret, nullptr, reinterpret_cast<POINT*>(&rect), 2);
        if (IsValidCaretRect(rect))
        {
            caret_ = rect;
            hasCaret_ = true;
        }
    }
}

void Service::UpdateMode(bool online, bool chinese)
{
    if (online_ == online && chinese_ == chinese)
        return;
    online_ = online;
    chinese_ = chinese;
    if (barSink_)
        barSink_->OnUpdate(TF_LBI_ICON | TF_LBI_TEXT | TF_LBI_STATUS);
}

bool Service::IsCurrent(ITfContext* context) const
{
    return context != nullptr && context == context_.Get();
}

bool Service::CanTest(ITfContext* context, WPARAM key) const
{
    if (secureMode_ || !IsCurrent(context) || !online_ || !chinese_)
        return false;

    const DWORD flags = ReadModifierFlags();
    const bool shift = (flags & Shift) != 0;
    const bool caps = (flags & Caps) != 0;
    const bool shortcut = (flags & Shortcut) != 0;

    if (inlineLength_ > 0)
        return !IsModifierKey(key);

    if (shortcut)
        return false;

    // Allow Chinese punctuation keys (mapped by host when ChinesePunctuation/FullWidth is enabled,
    // or passed through with eaten=false otherwise) and post-commit sentence boundary keys.
    if (IsChinesePunctuationKey(key, shift) || (hasActiveSentence_ && IsSentenceBoundaryKey(key, shift)))
        return true;

    if (shift)
        return false;

    if (!caps && key >= 'A' && key <= 'Z')
        return true;

    if (wantLayout_ && key >= '1' && key <= '9')
        return true;

    // Allow post-commit Backspace to notify the host for learning rollback while
    // still passing through (host returns eaten=false) so the editor deletes once.
    if (canRollbackCommit_ && key == VK_BACK)
        return true;

    return false;
}
} // namespace tsf
