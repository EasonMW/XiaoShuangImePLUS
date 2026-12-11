#pragma once

#include <windows.h>
#include <sddl.h>
#include <array>

namespace tsf
{
inline constexpr DWORD ProtocolMagic = 0x31545358; // XST1
inline constexpr size_t TextLimit = 1024;

enum class Command : DWORD { Sync = 1, Key, Toggle };
enum RequestFlags : DWORD { CaretValid = 1, Shift = 2, Caps = 4, Shortcut = 8 };
enum ReplyFlags : DWORD { Chinese = 1, Eaten = 2, Commit = 4, WantLayout = 8 };

#pragma pack(push, 1)
struct Request
{
    DWORD magic = ProtocolMagic;
    Command command{};
    DWORD threadId{};
    DWORD flags{};
    ULONGLONG window{};
    ULONGLONG deadline{};
    DWORD value{};
    RECT caret{};
};
struct ReplyHeader
{
    DWORD magic{};
    DWORD flags{};
    DWORD preeditLength{};
    DWORD commitLength{};
};
#pragma pack(pop)
static_assert(sizeof(Request) == 52 && sizeof(ReplyHeader) == 16 && sizeof(wchar_t) == 2);

struct Reply
{
    ReplyHeader header;
    std::array<wchar_t, 2 * TextLimit> text{};
};

class Pipe
{
public:
    Pipe() = default;
    ~Pipe();
    Pipe(const Pipe&) = delete;
    Pipe& operator=(const Pipe&) = delete;

    bool Exchange(const Request& request, Reply& reply);
    void Close();
    bool CanConnectNow() const { return pipe_ != INVALID_HANDLE_VALUE || GetTickCount64() >= retryAt_; }

private:
    bool Open();
    bool Transfer(bool write, void* data, DWORD size, ULONGLONG deadline);

    HANDLE pipe_ = INVALID_HANDLE_VALUE;
    HANDLE event_ = nullptr;
    ULONGLONG retryAt_ = 0;
};
}
