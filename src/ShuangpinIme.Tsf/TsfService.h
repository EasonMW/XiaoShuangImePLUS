#pragma once

#include "TsfPipe.h"
#include <msctf.h>
#include <ctffunc.h>
#include <inputscope.h>
#include <wrl/client.h>
#include <string_view>

namespace tsf
{
using Microsoft::WRL::ComPtr;

inline constexpr CLSID ServiceId{0x966819aa, 0xb83f, 0x4fc4, {0x92, 0xaf, 0xf1, 0x70, 0x98, 0x2a, 0x39, 0x49}};
inline constexpr GUID ProfileId{0x6bdf4394, 0xa930, 0x417c, {0xb8, 0x45, 0x9d, 0xf0, 0x72, 0xbd, 0x80, 0x9d}};
inline constexpr GUID PreeditId{0x0c6d9939, 0x8328, 0x40bb, {0x8f, 0xd5, 0x5e, 0xe7, 0x2d, 0xbc, 0xc7, 0x2c}};
inline constexpr wchar_t ProfileName[] = L"小双输入法 PLUS (TSF)";
inline constexpr LANGID ProfileLanguage = MAKELANGID(LANG_CHINESE, SUBLANG_CHINESE_SIMPLIFIED);

extern HINSTANCE module;
extern volatile LONG moduleReferences;

class Counted
{
protected:
    Counted() { InterlockedIncrement(&moduleReferences); }
    ~Counted() { InterlockedDecrement(&moduleReferences); }
    ULONG AddReference() { return InterlockedIncrement(&references_); }
    LONG RemoveReference() { return InterlockedDecrement(&references_); }

private:
    volatile LONG references_ = 1;
};

HRESULT CreateService(REFIID iid, void** object);
HRESULT GetPreeditDisplayAttribute(ITfDisplayAttributeInfo** info);
HRESULT EnumeratePreeditDisplayAttributes(IEnumTfDisplayAttributeInfo** enumerator);

class Service final : public ITfTextInputProcessorEx, public ITfThreadMgrEventSink,
    public ITfKeyEventSink, public ITfCompositionSink, public ITfTextLayoutSink,
    public ITfDisplayAttributeProvider, public ITfLangBarItemButton, public ITfSource,
    private Counted
{
public:
    STDMETHODIMP QueryInterface(REFIID iid, void** object) override;
    STDMETHODIMP_(ULONG) AddRef() override { return AddReference(); }
    STDMETHODIMP_(ULONG) Release() override;

    STDMETHODIMP Activate(ITfThreadMgr* manager, TfClientId clientId) override;
    STDMETHODIMP ActivateEx(ITfThreadMgr* manager, TfClientId clientId, DWORD flags) override;
    STDMETHODIMP Deactivate() override;
    STDMETHODIMP OnInitDocumentMgr(ITfDocumentMgr*) override { return S_OK; }
    STDMETHODIMP OnUninitDocumentMgr(ITfDocumentMgr*) override { return S_OK; }
    STDMETHODIMP OnSetFocus(ITfDocumentMgr* focus, ITfDocumentMgr*) override;
    STDMETHODIMP OnPushContext(ITfContext*) override;
    STDMETHODIMP OnPopContext(ITfContext*) override;
    STDMETHODIMP OnSetFocus(BOOL foreground) override;
    STDMETHODIMP OnTestKeyDown(ITfContext*, WPARAM key, LPARAM, BOOL* eaten) override;
    STDMETHODIMP OnTestKeyUp(ITfContext*, WPARAM, LPARAM, BOOL* eaten) override;
    STDMETHODIMP OnKeyDown(ITfContext*, WPARAM key, LPARAM, BOOL* eaten) override;
    STDMETHODIMP OnKeyUp(ITfContext*, WPARAM, LPARAM, BOOL* eaten) override;
    STDMETHODIMP OnPreservedKey(ITfContext*, REFGUID, BOOL* eaten) override;
    STDMETHODIMP OnCompositionTerminated(TfEditCookie cookie, ITfComposition* composition) override;
    STDMETHODIMP OnLayoutChange(ITfContext*, TfLayoutCode, ITfContextView*) override;
    STDMETHODIMP EnumDisplayAttributeInfo(IEnumTfDisplayAttributeInfo** enumerator) override;
    STDMETHODIMP GetDisplayAttributeInfo(REFGUID guid, ITfDisplayAttributeInfo** info) override;

    STDMETHODIMP GetInfo(TF_LANGBARITEMINFO* info) override;
    STDMETHODIMP GetStatus(DWORD* status) override;
    STDMETHODIMP Show(BOOL show) override;
    STDMETHODIMP GetTooltipString(BSTR* tooltip) override;
    STDMETHODIMP OnClick(TfLBIClick click, POINT, const RECT*) override;
    STDMETHODIMP InitMenu(ITfMenu*) override { return E_NOTIMPL; }
    STDMETHODIMP OnMenuSelect(UINT) override { return E_NOTIMPL; }
    STDMETHODIMP GetIcon(HICON* icon) override;
    STDMETHODIMP GetText(BSTR* text) override;
    STDMETHODIMP AdviseSink(REFIID iid, IUnknown* sink, DWORD* cookie) override;
    STDMETHODIMP UnadviseSink(DWORD cookie) override;

private:
    class EditSession;
    enum class Edit { Key, Pulse, Cancel };

    static LRESULT CALLBACK TimerWindowProc(HWND hwnd, UINT message, WPARAM wp, LPARAM lp);
    void Track(ITfContext* context);
    void TrackTop();
    void Disconnect();
    void FlushPendingCommitAck(ITfContext* context);
    void Pulse();
    HRESULT RequestEdit(ITfContext* context, Edit action, WPARAM key, BOOL* eaten,
        ITfComposition* cancelComposition = nullptr);
    HRESULT RunEdit(EditSession& session, TfEditCookie cookie);
    bool Sync(ITfContext* context, TfEditCookie cookie, HWND window, Command command,
        DWORD value, DWORD flags, ULONGLONG deadline, bool& eaten);
    bool WritePreedit(ITfContext* context, TfEditCookie cookie, std::wstring_view text);
    bool InsertCommit(ITfContext* context, TfEditCookie cookie, std::wstring_view text);
    bool FinishComposition(TfEditCookie cookie, std::wstring_view text);
    void CancelInline(ITfContext* context, TfEditCookie cookie, ITfComposition* target = nullptr);
    void MeasureCaret(ITfContext* context, TfEditCookie cookie);
    void UpdateMode(bool online, bool chinese);
    bool IsCurrent(ITfContext* context) const;
    bool CanTest(ITfContext* context, WPARAM key) const;
    const wchar_t* ModeText() const { return !online_ ? L"双" : chinese_ ? L"中" : L"英"; }

    ComPtr<ITfThreadMgr> manager_;
    ComPtr<ITfKeystrokeMgr> keys_;
    ComPtr<ITfSource> managerSource_;
    ComPtr<ITfSource> layoutSource_;
    ComPtr<ITfContext> context_;
    ComPtr<ITfComposition> composition_;
    ComPtr<ITfLangBarItemMgr> bar_;
    ComPtr<ITfLangBarItemSink> barSink_;
    TfClientId clientId_ = TF_CLIENTID_NULL;
    TfGuidAtom attribute_ = TF_INVALID_GUIDATOM;
    DWORD managerCookie_ = TF_INVALID_COOKIE;
    DWORD layoutCookie_ = TF_INVALID_COOKIE;
    HWND timer_ = nullptr;
    ATOM timerClass_ = 0;
    Pipe pipe_;
    unsigned generation_ = 0;
    std::array<wchar_t, TextLimit> inlineText_{};
    size_t inlineLength_ = 0;
    RECT caret_{};
    bool hasCaret_ = false;
    bool wantLayout_ = false;
    bool pulseQueued_ = false;
    bool online_ = false;
    bool chinese_ = true;
    bool toggle_ = false;
    bool barHidden_ = false;
    bool keySinkAdvised_ = false;
    bool secureMode_ = false;
    bool foreground_ = true;
    bool timerClassAcquired_ = false;
    bool canRollbackCommit_ = false;
    bool hasActiveSentence_ = false;
    bool lshiftDownAlone_ = false;
    bool inEditSession_ = false;
    DWORD commitResult_ = 0;
};
}
