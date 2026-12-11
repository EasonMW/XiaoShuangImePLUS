#include "TsfPipe.h"
#include <aclapi.h>
#include <cwchar>

namespace tsf
{
namespace
{
bool QueryTokenIntegrityLevel(HANDLE token, DWORD& integrity)
{
    DWORD size = 0;
    GetTokenInformation(token, TokenIntegrityLevel, nullptr, 0, &size);
    if (size == 0 || size > 1024) return false;

    alignas(TOKEN_MANDATORY_LABEL) BYTE buffer[1024]{};
    if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, size, &size))
        return false;

    PSID sid = reinterpret_cast<TOKEN_MANDATORY_LABEL*>(buffer)->Label.Sid;
    if (!sid) return false;
    const UCHAR count = *GetSidSubAuthorityCount(sid);
    if (count == 0) return false;
    integrity = *GetSidSubAuthority(sid, count - 1);
    return true;
}

bool VerifyServerIntegrity(HANDLE pipe, DWORD clientIntegrity)
{
    ULONG serverPid = 0;
    if (!GetNamedPipeServerProcessId(pipe, &serverPid) || serverPid == 0)
        return false;

    HANDLE serverProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, serverPid);
    if (!serverProcess)
        return false;

    HANDLE serverToken = nullptr;
    DWORD serverIntegrity = 0;
    const bool ok = OpenProcessToken(serverProcess, TOKEN_QUERY, &serverToken) &&
        QueryTokenIntegrityLevel(serverToken, serverIntegrity) &&
        serverIntegrity >= clientIntegrity;
    if (serverToken) CloseHandle(serverToken);
    CloseHandle(serverProcess);
    return ok;
}
} // namespace

Pipe::~Pipe()
{
    Close();
    if (event_) CloseHandle(event_);
}

void Pipe::Close()
{
    if (pipe_ != INVALID_HANDLE_VALUE) CloseHandle(pipe_);
    pipe_ = INVALID_HANDLE_VALUE;
}

bool Pipe::Open()
{
    if (pipe_ != INVALID_HANDLE_VALUE) return true;
    if (GetTickCount64() < retryAt_) return false;

    // Use the process user even if the editor temporarily impersonates a caller.
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token)) return false;
    alignas(TOKEN_USER) BYTE userBuffer[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE]{};
    DWORD size = 0;
    DWORD clientIntegrity = SECURITY_MANDATORY_MEDIUM_RID;
    const BOOL gotUser = GetTokenInformation(token, TokenUser, userBuffer, sizeof(userBuffer), &size);
    const bool gotIntegrity = QueryTokenIntegrityLevel(token, clientIntegrity);
    CloseHandle(token);
    if (!gotUser || !gotIntegrity) return false;

    DWORD session = 0;
    const auto userSid = reinterpret_cast<TOKEN_USER*>(userBuffer)->User.Sid;
    wchar_t* sid = nullptr;
    if (!ProcessIdToSessionId(GetCurrentProcessId(), &session) ||
        !ConvertSidToStringSidW(userSid, &sid)) return false;
    wchar_t name[256]{};
    const int length = swprintf_s(name, LR"(\\.\pipe\LOCAL\XiaoShuangIme.Tsf.v1.%ls.%lu)", sid, session);
    LocalFree(sid);
    if (length <= 0) return false;

    // Identification-level QoS prevents the server from acting as an elevated editor.
    pipe_ = CreateFileW(name, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
        FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
    if (pipe_ == INVALID_HANDLE_VALUE) return false;

    PSECURITY_DESCRIPTOR security = nullptr;
    PSID owner = nullptr;
    ULONG serverSession = 0;
    const bool trusted = GetNamedPipeServerSessionId(pipe_, &serverSession) && serverSession == session &&
        GetSecurityInfo(pipe_, SE_KERNEL_OBJECT, OWNER_SECURITY_INFORMATION,
            &owner, nullptr, nullptr, nullptr, &security) == ERROR_SUCCESS &&
        owner && EqualSid(owner, userSid) &&
        VerifyServerIntegrity(pipe_, clientIntegrity);
    if (security) LocalFree(security);
    if (!trusted) Close();
    return trusted;
}

bool Pipe::Transfer(bool write, void* buffer, DWORD size, ULONGLONG deadline)
{
    auto data = static_cast<BYTE*>(buffer);
    while (size > 0)
    {
        const auto now = GetTickCount64();
        if (now >= deadline) return false;
        OVERLAPPED operation{};
        operation.hEvent = event_;
        ResetEvent(event_);
        DWORD transferred = 0;
        const BOOL complete = write
            ? WriteFile(pipe_, data, size, &transferred, &operation)
            : ReadFile(pipe_, data, size, &transferred, &operation);
        if (!complete)
        {
            if (GetLastError() != ERROR_IO_PENDING) return false;
            const auto waitStart = GetTickCount64();
            if (waitStart >= deadline ||
                WaitForSingleObject(event_, static_cast<DWORD>(deadline - waitStart)) != WAIT_OBJECT_0)
            {
                CancelIoEx(pipe_, &operation);
                // The pipe driver completes cancellation before releasing the stack buffer.
                GetOverlappedResult(pipe_, &operation, &transferred, TRUE);
                return false;
            }
            if (!GetOverlappedResult(pipe_, &operation, &transferred, FALSE)) return false;
        }
        if (transferred == 0 || transferred > size) return false;
        data += transferred;
        size -= transferred;
    }
    return GetTickCount64() < deadline;
}

bool Pipe::Exchange(const Request& request, Reply& reply)
{
    if (GetTickCount64() < retryAt_) return false;
    if (!event_) event_ = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    Request wire = request;
    if (event_ && Open() &&
        Transfer(true, &wire, sizeof(wire), request.deadline) &&
        Transfer(false, &reply.header, sizeof(reply.header), request.deadline) &&
        reply.header.magic == ProtocolMagic &&
        reply.header.preeditLength <= TextLimit && reply.header.commitLength <= TextLimit &&
        ((reply.header.flags & Commit) != 0) == (reply.header.commitLength > 0) &&
        Transfer(false, reply.text.data(),
            2 * (reply.header.preeditLength + reply.header.commitLength), request.deadline))
        return true;

    Close();
    retryAt_ = GetTickCount64() + 200;
    return false;
}
}
