// [Gemini] TSF COM module entrypoints, class factory, display attributes, and registration.
#include "TsfService.h"
#include <olectl.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <new>

namespace tsf
{
HINSTANCE module = nullptr;
volatile LONG moduleReferences = 0;

namespace
{
const GUID SupportedCategories[] = {
    GUID_TFCAT_TIP_KEYBOARD,
    GUID_TFCAT_TIPCAP_SYSTRAYSUPPORT,
    GUID_TFCAT_TIPCAP_SECUREMODE,
    GUID_TFCAT_DISPLAYATTRIBUTEPROVIDER,
};

// Categories that may have been registered by earlier dev builds; cleaned on upgrade/uninstall.
const GUID LegacyCategories[] = {
    GUID_TFCAT_TIPCAP_IMMERSIVESUPPORT,
    GUID_TFCAT_TIPCAP_UIELEMENTENABLED,
};

bool FormatGuid(REFGUID guid, wchar_t* buffer, size_t count)
{
    return StringFromGUID2(guid, buffer, static_cast<int>(count)) > 0;
}

class PreeditAttributeInfo final : public ITfDisplayAttributeInfo, private Counted
{
public:
    STDMETHODIMP QueryInterface(REFIID iid, void** object) override
    {
        if (!object) return E_INVALIDARG;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_ITfDisplayAttributeInfo))
        {
            *object = static_cast<ITfDisplayAttributeInfo*>(this);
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

    STDMETHODIMP GetGUID(GUID* guid) override
    {
        if (!guid) return E_INVALIDARG;
        *guid = PreeditId;
        return S_OK;
    }

    STDMETHODIMP GetDescription(BSTR* description) override
    {
        if (!description) return E_INVALIDARG;
        *description = SysAllocString(L"XiaoShuang Preedit");
        return *description ? S_OK : E_OUTOFMEMORY;
    }

    STDMETHODIMP GetAttributeInfo(TF_DISPLAYATTRIBUTE* attribute) override
    {
        if (!attribute) return E_INVALIDARG;
        attribute->crText.type = TF_CT_NONE;
        attribute->crBk.type = TF_CT_NONE;
        attribute->lsStyle = TF_LS_DOT;
        attribute->fBoldLine = FALSE;
        attribute->crLine.type = TF_CT_NONE;
        attribute->bAttr = TF_ATTR_INPUT;
        return S_OK;
    }

    STDMETHODIMP SetAttributeInfo(const TF_DISPLAYATTRIBUTE*) override { return E_NOTIMPL; }
    STDMETHODIMP Reset() override { return S_OK; }
};

class PreeditAttributeEnum final : public IEnumTfDisplayAttributeInfo, private Counted
{
public:
    explicit PreeditAttributeEnum(ULONG index = 0) : index_(index) {}

    STDMETHODIMP QueryInterface(REFIID iid, void** object) override
    {
        if (!object) return E_INVALIDARG;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IEnumTfDisplayAttributeInfo))
        {
            *object = static_cast<IEnumTfDisplayAttributeInfo*>(this);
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

    STDMETHODIMP Clone(IEnumTfDisplayAttributeInfo** enumerator) override
    {
        if (!enumerator) return E_INVALIDARG;
        auto* copy = new (std::nothrow) PreeditAttributeEnum(index_);
        if (!copy) return E_OUTOFMEMORY;
        *enumerator = copy;
        return S_OK;
    }

    STDMETHODIMP Next(ULONG count, ITfDisplayAttributeInfo** info, ULONG* fetched) override
    {
        if (!info) return E_INVALIDARG;
        ULONG produced = 0;
        while (produced < count && index_ < 1)
        {
            HRESULT hr = GetPreeditDisplayAttribute(&info[produced]);
            if (FAILED(hr))
            {
                for (ULONG i = 0; i < produced; ++i) info[i]->Release();
                if (fetched) *fetched = 0;
                return hr;
            }
            ++produced;
            ++index_;
        }
        if (fetched) *fetched = produced;
        return produced == count ? S_OK : S_FALSE;
    }

    STDMETHODIMP Reset() override
    {
        index_ = 0;
        return S_OK;
    }

    STDMETHODIMP Skip(ULONG count) override
    {
        if (count == 0) return S_OK;
        if (index_ >= 1) return S_FALSE;
        index_ = 1;
        return count == 1 ? S_OK : S_FALSE;
    }

private:
    ULONG index_ = 0;
};

class ClassFactory final : public IClassFactory, private Counted
{
public:
    STDMETHODIMP QueryInterface(REFIID iid, void** object) override
    {
        if (!object) return E_INVALIDARG;
        if (IsEqualIID(iid, IID_IUnknown) || IsEqualIID(iid, IID_IClassFactory))
        {
            *object = static_cast<IClassFactory*>(this);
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

    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID iid, void** object) override
    {
        if (!object) return E_INVALIDARG;
        *object = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        return CreateService(iid, object);
    }

    STDMETHODIMP LockServer(BOOL lock) override
    {
        if (lock)
            InterlockedIncrement(&moduleReferences);
        else
            InterlockedDecrement(&moduleReferences);
        return S_OK;
    }
};

HRESULT RegisterComServer(const wchar_t* dllPath)
{
    wchar_t clsidText[64]{};
    if (!FormatGuid(ServiceId, clsidText, ARRAYSIZE(clsidText)))
        return E_FAIL;

    wchar_t keyPath[128]{};
    if (FAILED(StringCchPrintfW(keyPath, ARRAYSIZE(keyPath), L"CLSID\\%ls", clsidText)))
        return E_FAIL;

    HKEY clsidKey = nullptr;
    LONG status = RegCreateKeyExW(HKEY_CLASSES_ROOT, keyPath, 0, nullptr, 0, KEY_WRITE, nullptr, &clsidKey, nullptr);
    if (status != ERROR_SUCCESS)
        return HRESULT_FROM_WIN32(status);

    status = RegSetValueExW(clsidKey, nullptr, 0, REG_SZ,
        reinterpret_cast<const BYTE*>(ProfileName), static_cast<DWORD>((wcslen(ProfileName) + 1) * sizeof(wchar_t)));

    HKEY inprocKey = nullptr;
    if (status == ERROR_SUCCESS)
    {
        status = RegCreateKeyExW(clsidKey, L"InProcServer32", 0, nullptr, 0, KEY_WRITE, nullptr, &inprocKey, nullptr);
        if (status == ERROR_SUCCESS)
        {
            status = RegSetValueExW(inprocKey, nullptr, 0, REG_SZ,
                reinterpret_cast<const BYTE*>(dllPath), static_cast<DWORD>((wcslen(dllPath) + 1) * sizeof(wchar_t)));
            if (status == ERROR_SUCCESS)
            {
                constexpr wchar_t model[] = L"Apartment";
                status = RegSetValueExW(inprocKey, L"ThreadingModel", 0, REG_SZ,
                    reinterpret_cast<const BYTE*>(model), sizeof(model));
            }
            RegCloseKey(inprocKey);
        }
    }

    RegCloseKey(clsidKey);
    return status == ERROR_SUCCESS ? S_OK : HRESULT_FROM_WIN32(status);
}

HRESULT UnregisterComServer()
{
    wchar_t clsidText[64]{};
    if (!FormatGuid(ServiceId, clsidText, ARRAYSIZE(clsidText)))
        return E_FAIL;

    wchar_t keyPath[128]{};
    if (FAILED(StringCchPrintfW(keyPath, ARRAYSIZE(keyPath), L"CLSID\\%ls", clsidText)))
        return E_FAIL;

    LONG status = SHDeleteKeyW(HKEY_CLASSES_ROOT, keyPath);
    if (status == ERROR_FILE_NOT_FOUND || status == ERROR_PATH_NOT_FOUND)
        return S_OK;
    return status == ERROR_SUCCESS ? S_OK : HRESULT_FROM_WIN32(status);
}

HRESULT RegisterProfileAndCategories(const wchar_t* dllPath)
{
    ComPtr<ITfInputProcessorProfileMgr> profileMgr;
    HRESULT hr = CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(&profileMgr));
    if (FAILED(hr)) return hr;

    hr = profileMgr->RegisterProfile(
        ServiceId,
        ProfileLanguage,
        ProfileId,
        ProfileName,
        static_cast<ULONG>(wcslen(ProfileName)),
        dllPath,
        static_cast<ULONG>(wcslen(dllPath)),
        0,
        nullptr,
        0,
        TRUE,
        0);
    if (FAILED(hr)) return hr;

    ComPtr<ITfCategoryMgr> categoryMgr;
    hr = CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&categoryMgr));
    if (FAILED(hr)) return hr;

    for (const GUID& category : SupportedCategories)
    {
        hr = categoryMgr->RegisterCategory(ServiceId, category, ServiceId);
        if (FAILED(hr)) return hr;
    }

    for (const GUID& legacy : LegacyCategories)
        categoryMgr->UnregisterCategory(ServiceId, legacy, ServiceId);

    return S_OK;
}

bool IsAlreadyAbsent(HRESULT hr)
{
    return hr == REGDB_E_CLASSNOTREG ||
           hr == HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND) ||
           hr == HRESULT_FROM_WIN32(ERROR_PATH_NOT_FOUND);
}

HRESULT UnregisterProfileAndCategories()
{
    HRESULT firstError = S_OK;

    ComPtr<ITfCategoryMgr> categoryMgr;
    HRESULT hr = CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&categoryMgr));
    if (SUCCEEDED(hr) && categoryMgr)
    {
        for (const GUID& category : SupportedCategories)
        {
            const HRESULT catHr = categoryMgr->UnregisterCategory(ServiceId, category, ServiceId);
            if (FAILED(catHr) && !IsAlreadyAbsent(catHr) && SUCCEEDED(firstError))
                firstError = catHr;
        }
        for (const GUID& legacy : LegacyCategories)
            categoryMgr->UnregisterCategory(ServiceId, legacy, ServiceId);
    }
    else if (SUCCEEDED(firstError))
    {
        firstError = hr;
    }

    ComPtr<ITfInputProcessorProfileMgr> profileMgr;
    hr = CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER,
        IID_PPV_ARGS(&profileMgr));
    if (SUCCEEDED(hr) && profileMgr)
    {
        const HRESULT profHr = profileMgr->UnregisterProfile(ServiceId, ProfileLanguage, ProfileId, 0);
        if (FAILED(profHr) && !IsAlreadyAbsent(profHr) && SUCCEEDED(firstError))
            firstError = profHr;
    }
    else if (SUCCEEDED(firstError))
    {
        firstError = hr;
    }

    return firstError;
}
} // namespace

HRESULT GetPreeditDisplayAttribute(ITfDisplayAttributeInfo** info)
{
    if (!info) return E_INVALIDARG;
    auto* item = new (std::nothrow) PreeditAttributeInfo();
    if (!item) return E_OUTOFMEMORY;
    *info = item;
    return S_OK;
}

HRESULT EnumeratePreeditDisplayAttributes(IEnumTfDisplayAttributeInfo** enumerator)
{
    if (!enumerator) return E_INVALIDARG;
    auto* item = new (std::nothrow) PreeditAttributeEnum();
    if (!item) return E_OUTOFMEMORY;
    *enumerator = item;
    return S_OK;
}
} // namespace tsf

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH)
    {
        tsf::module = instance;
        DisableThreadLibraryCalls(instance);
    }
    return TRUE;
}

STDAPI DllCanUnloadNow()
{
    return tsf::moduleReferences == 0 ? S_OK : S_FALSE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** object)
{
    if (!object) return E_INVALIDARG;
    *object = nullptr;
    if (!IsEqualCLSID(clsid, tsf::ServiceId))
        return CLASS_E_CLASSNOTAVAILABLE;

    auto* factory = new (std::nothrow) tsf::ClassFactory();
    if (!factory) return E_OUTOFMEMORY;
    const HRESULT hr = factory->QueryInterface(iid, object);
    factory->Release();
    return hr;
}

STDAPI DllRegisterServer()
{
    wchar_t dllPath[MAX_PATH]{};
    const DWORD length = GetModuleFileNameW(tsf::module, dllPath, ARRAYSIZE(dllPath));
    if (length == 0 || length >= ARRAYSIZE(dllPath))
        return HRESULT_FROM_WIN32(GetLastError());

    const HRESULT initHr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool shouldUninit = SUCCEEDED(initHr);
    if (FAILED(initHr) && initHr != RPC_E_CHANGED_MODE)
        return initHr;

    HRESULT hr = tsf::RegisterComServer(dllPath);
    if (SUCCEEDED(hr))
        hr = tsf::RegisterProfileAndCategories(dllPath);
    if (FAILED(hr))
    {
        tsf::UnregisterProfileAndCategories();
        tsf::UnregisterComServer();
    }

    if (shouldUninit) CoUninitialize();
    return hr;
}

STDAPI DllUnregisterServer()
{
    const HRESULT initHr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool shouldUninit = SUCCEEDED(initHr);
    if (FAILED(initHr) && initHr != RPC_E_CHANGED_MODE)
        return initHr;

    const HRESULT profileHr = tsf::UnregisterProfileAndCategories();
    const HRESULT comHr = tsf::UnregisterComServer();
    const HRESULT hr = FAILED(profileHr) ? profileHr : comHr;

    if (shouldUninit) CoUninitialize();
    return hr;
}
