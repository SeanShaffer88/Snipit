#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <msiquery.h>
#include <shlobj.h>
#include <tlhelp32.h>
#include <bcrypt.h>
#include <string>
#include <vector>
#include <algorithm>
#include <iterator>
#include <cwchar>
#include <cstdio>

namespace {
constexpr wchar_t kWindow[] = L"SnipitCloseWindow";
constexpr wchar_t kProtocol[] = L"Snipit.MsiUpgrade.Close.1";
constexpr DWORD kWait = 20000;
constexpr DWORD kMessageTimeout = 2000;
constexpr DWORD kLogLimit = 2 * 1024 * 1024;
void Note(MSIHANDLE msi, const wchar_t* text) {
    auto record = MsiCreateRecord(0);
    if (record) {
        MsiRecordSetStringW(record, 0, text);
        MsiProcessMessage(msi, INSTALLMESSAGE_INFO, record);
        MsiCloseHandle(record);
    }
}


struct Handle {
    HANDLE value = nullptr;
    explicit Handle(HANDLE h = nullptr) : value(h) {}
    ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;
    bool valid() const { return value && value != INVALID_HANDLE_VALUE; }
};

UINT Fail(MSIHANDLE msi, const wchar_t* reason) {
    auto r = MsiCreateRecord(0);
    if (r) {
        MsiRecordSetStringW(r, 0, reason);
        MsiProcessMessage(msi, INSTALLMESSAGE_ERROR, r);
        MsiCloseHandle(r);
    }
    return ERROR_INSTALL_FAILURE;
}

std::wstring Known(REFKNOWNFOLDERID folder) {
    PWSTR value = nullptr;
    if (FAILED(SHGetKnownFolderPath(folder, KF_FLAG_DONT_VERIFY, nullptr, &value))) return {};
    std::wstring path(value);
    CoTaskMemFree(value);
    return path;
}

bool Same(const std::wstring& a, const std::wstring& b) {
    return CompareStringOrdinal(a.c_str(), -1, b.c_str(), -1, TRUE) == CSTR_EQUAL;
}

bool Unlinked(const std::wstring& path, bool directory) {
    DWORD attributes = GetFileAttributesW(path.c_str());
    return attributes != INVALID_FILE_ATTRIBUTES &&
        !(attributes & FILE_ATTRIBUTE_REPARSE_POINT) &&
        (!!(attributes & FILE_ATTRIBUTE_DIRECTORY) == directory);
}

std::wstring Property(MSIHANDLE msi, const wchar_t* name) {
    wchar_t empty = 0;
    DWORD length = 0;
    auto status = MsiGetPropertyW(msi, name, &empty, &length);
    if (status != ERROR_MORE_DATA || !length || length > 32767) return {};
    std::wstring result(length + 1, L'\0');
    ++length;
    if (MsiGetPropertyW(msi, name, result.data(), &length) != ERROR_SUCCESS) return {};
    result.resize(length);
    return result;
}

bool Marker() {
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Snipit\\WindowsInstaller", 0,
        KEY_QUERY_VALUE | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS) return false;
    DWORD value = 0, type = 0, bytes = sizeof(value);
    auto result = RegQueryValueExW(key, L"AppFiles", nullptr, &type,
        reinterpret_cast<BYTE*>(&value), &bytes);
    RegCloseKey(key);
    return result == ERROR_SUCCESS && type == REG_DWORD && bytes == sizeof(value) && value == 1;
}

std::wstring Image(HANDLE process) {
    std::wstring path(32768, L'\0');
    DWORD length = static_cast<DWORD>(path.size());
    if (!QueryFullProcessImageNameW(process, 0, path.data(), &length)) return {};
    path.resize(length);
    return path;
}

bool TokenInfo(HANDLE process, std::vector<BYTE>& user, bool& elevated) {
    HANDLE raw = nullptr;
    if (!OpenProcessToken(process, TOKEN_QUERY, &raw)) return false;
    Handle token(raw);
    DWORD size = 0;
    GetTokenInformation(token.value, TokenUser, nullptr, 0, &size);
    if (!size || size > 64 * 1024) return false;
    user.resize(size);
    TOKEN_ELEVATION elevation{};
    DWORD actual = 0;
    if (!GetTokenInformation(token.value, TokenUser, user.data(), size, &actual) ||
        !GetTokenInformation(token.value, TokenElevation, &elevation, sizeof(elevation), &actual))
        return false;
    elevated = elevation.TokenIsElevated != 0;
    return true;
}

bool OrdinaryOwner(HANDLE process, DWORD pid) {
    DWORD ownSession = 0, session = 0;
    if (!ProcessIdToSessionId(GetCurrentProcessId(), &ownSession) || !ownSession ||
        !ProcessIdToSessionId(pid, &session) || session != ownSession) return false;
    std::vector<BYTE> ownUser, otherUser;
    bool ownElevated = true, otherElevated = true;
    if (!TokenInfo(GetCurrentProcess(), ownUser, ownElevated) ||
        !TokenInfo(process, otherUser, otherElevated) || ownElevated || otherElevated)
        return false;
    auto a = reinterpret_cast<TOKEN_USER*>(ownUser.data())->User.Sid;
    auto b = reinterpret_cast<TOKEN_USER*>(otherUser.data())->User.Sid;
    return IsValidSid(a) && IsValidSid(b) && EqualSid(a, b) &&
        !IsWellKnownSid(a, WinLocalSystemSid) && !IsWellKnownSid(a, WinAnonymousSid);
}

std::string FileHash(const std::wstring& path) {
    if (!Unlinked(path, false)) return {};
    Handle file(CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE,
        nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr));
    if (!file.valid()) return {};
    BCRYPT_ALG_HANDLE alg = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    BYTE digest[32]{};
    bool ok = BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, 0) >= 0 &&
        BCryptCreateHash(alg, &hash, nullptr, 0, nullptr, 0, 0) >= 0;
    BYTE buffer[65536];
    DWORD read = 0;
    while (ok) {
        if (!ReadFile(file.value, buffer, sizeof(buffer), &read, nullptr)) { ok = false; break; }
        if (!read) break;
        ok = BCryptHashData(hash, buffer, read, 0) >= 0;
    }
    if (ok) ok = BCryptFinishHash(hash, digest, sizeof(digest), 0) >= 0;
    if (hash) BCryptDestroyHash(hash);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    if (!ok) return {};
    static constexpr char hex[] = "0123456789abcdef";
    std::string result;
    for (BYTE byte : digest) { result += hex[byte >> 4]; result += hex[byte & 15]; }
    return result;
}

bool ReleasedLegacy(const std::wstring& root) {
    const auto exe = FileHash(root + L"\\Snipit.exe");
    const auto dll = FileHash(root + L"\\Snipit.dll");
    // Exact public MSI payloads only; an unknown executable must not receive unconditional WM_CLOSE.
    return (exe == "b004db39dbb4981b9d29cb34b0f4f256ccf46a07b9f21c2e46d68d90747b2942" &&
            dll == "e499516d5c5406dcc7a8506ceba8a7e6fba9c5196add84908c8ae7225890126d") ||
           (exe == "0a9413028441614fbe0f5fdfa126ec7e3cb441fa45702e348bc887b42b3dc523" &&
            dll == "e971ba40af6e3fdf4b3b3851ef247bd2a0b8ea0015715f6f86ebd4ab269752f8");
}

struct WindowProbe {
    DWORD pid;
    HWND close = nullptr;
    bool visible = false;
    bool ambiguous = false;
};
BOOL CALLBACK InspectWindow(HWND hwnd, LPARAM param) {
    auto& probe = *reinterpret_cast<WindowProbe*>(param);
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (pid != probe.pid) return TRUE;
    if (IsWindowVisible(hwnd)) probe.visible = true;
    wchar_t title[128]{};
    GetWindowTextW(hwnd, title, static_cast<int>(std::size(title)));
    if (wcscmp(title, kWindow) == 0) {
        if (probe.close) probe.ambiguous = true;
        else probe.close = hwnd;
    }
    return TRUE;
}

bool ProbeWindows(DWORD pid, WindowProbe& probe) {
    probe.pid = pid;
    return EnumWindows(InspectWindow, reinterpret_cast<LPARAM>(&probe)) &&
        probe.close && !probe.ambiguous && !IsWindowVisible(probe.close);
}

// Timestamp-only parser for the released logger's fixed local-time prefix.
bool LocalTicks(const std::string& line, ULONGLONG& ticks) {
    if (line.size() < 23) return false;
    for (size_t i = 0; i < 23; ++i) {
        const char separator = i == 4 || i == 7 ? '-' : i == 10 ? ' ' :
            i == 13 || i == 16 ? ':' : i == 19 ? '.' : '\0';
        if (separator ? line[i] != separator : line[i] < '0' || line[i] > '9') return false;
    }
    unsigned y=0, mo=0, d=0, h=0, mi=0, s=0, ms=0;
    if (sscanf_s(line.c_str(), "%u-%u-%u %u:%u:%u.%u", &y, &mo, &d, &h, &mi, &s, &ms) != 7) return false;
    SYSTEMTIME at{};
    at.wYear=static_cast<WORD>(y); at.wMonth=static_cast<WORD>(mo); at.wDay=static_cast<WORD>(d);
    at.wHour=static_cast<WORD>(h); at.wMinute=static_cast<WORD>(mi);
    at.wSecond=static_cast<WORD>(s); at.wMilliseconds=static_cast<WORD>(ms);
    FILETIME converted{};
    if (!SystemTimeToFileTime(&at, &converted)) return false;
    ULARGE_INTEGER value{};
    value.LowPart=converted.dwLowDateTime; value.HighPart=converted.dwHighDateTime;
    ticks=value.QuadPart;
    return true;
}

// Exact released MonitorInfo.Label grammar; UTF-8 middle dot and multiplication
// sign, no arbitrary log payloads or empty monitor enumeration.
bool StartupMonitorLine(const std::string& message) {
    constexpr char prefix[] = " [INFO] Monitors: ";
    if (message.size() > 2048 || message.rfind(prefix, 0) != 0) return false;
    size_t pos = sizeof(prefix) - 1;
    auto take = [&](const std::string& token) {
        if (message.compare(pos, token.size(), token) != 0) return false;
        pos += token.size(); return true;
    };
    auto number = [&]() {
        if (pos >= message.size() || message[pos] < '1' || message[pos] > '9') return false;
        do { ++pos; } while (pos < message.size() && message[pos] >= '0' && message[pos] <= '9');
        return true;
    };
    do {
        if (!number() || !take(" \xC2\xB7 ") || !number() || !take("\xC3\x97") ||
            !number() || !take(" \xC2\xB7 ") || !number() || !take("%")) return false;
        (void)take(" \xC2\xB7 PRIMARY");
        if (pos == message.size()) return true;
        if (!take(" | ")) return false;
    } while (pos < message.size());
    return false;
}
// The 0.45/0.46 shutdown handler has no busy-state handshake. Accept only
// the current idle tray run and its one bounded asynchronous WGC pre-warm.
// WGC itself refreshes monitors before reporting its result. A monitor line
// by itself, repeated, or after pre-warm cannot prove this was startup work.
bool PristineRun(const std::string& content, const SYSTEMTIME& local) {
    const auto launch = content.rfind(" [INFO] [launch]");
    if (launch == std::string::npos || launch < 23) return false;
    const auto lineEnd = content.find('\n', launch);
    if (lineEnd == std::string::npos) return false;
    const auto lineStart = content.rfind('\n', launch);
    const size_t pos = lineStart == std::string::npos ? 0 : lineStart + 1;
    if (launch - pos != 23) return false;
    ULONGLONG launchTicks = 0;
    if (!LocalTicks(content.substr(pos, 23), launchTicks)) return false;
    FILETIME startLocal{};
    if (!SystemTimeToFileTime(&local, &startLocal)) return false;
    ULARGE_INTEGER start{};
    start.LowPart=startLocal.dwLowDateTime; start.HighPart=startLocal.dwHighDateTime;
    if (launchTicks < start.QuadPart || launchTicks - start.QuadPart > 60ULL * 10000000ULL) return false;

    bool monitors = false, warm = false;
    ULONGLONG previous = launchTicks;
    for (size_t from = lineEnd + 1; from < content.size();) {
        const auto to = content.find('\n', from);
        if (to == std::string::npos) return false;
        const auto part = content.substr(from, to - from);
        ULONGLONG current = 0;
        // Startup warm-up waits for a frame for at most 2s; allow scheduling
        // margin but no unbounded later monitor/capture activity.
        if (part.size() <= 23 || !LocalTicks(part, current) || current < previous ||
            current - launchTicks > 10ULL * 10000000ULL || warm) return false;
        previous = current;
        auto message = part.substr(23);
        if (!message.empty() && message.back() == '\r') message.pop_back();
        if (!monitors && StartupMonitorLine(message)) {
            monitors = true;
        } else if (message == " [INFO] WGC pre-warm complete" ||
            (message.rfind(" [INFO] WGC pre-warm skipped: ", 0) == 0 && message.size() > 30)) {
            warm = true;
        } else return false;
        from = to + 1;
    }
    return !monitors || warm;
}
bool IdleLegacyLog(HANDLE process) {
    FILETIME start{}, ignored{}, kernel{}, user{};
    SYSTEMTIME utc{}, local{}, now{};
    if (!GetProcessTimes(process, &start, &ignored, &kernel, &user) ||
        !FileTimeToSystemTime(&start, &utc) || !SystemTimeToTzSpecificLocalTime(nullptr, &utc, &local))
        return false;
    GetLocalTime(&now);
    if (local.wYear != now.wYear || local.wMonth != now.wMonth || local.wDay != now.wDay) return false;
    wchar_t date[24]{};
    swprintf_s(date, L"run-%04u%02u%02u.log", local.wYear, local.wMonth, local.wDay);
    auto roaming = Known(FOLDERID_RoamingAppData);
    if (roaming.empty()) return false;
    auto logs = roaming + L"\\Snipit\\logs";
    auto path = logs + L"\\" + date;
    if (!Unlinked(logs, true) || !Unlinked(path, false)) return false;
    DWORD rolled = GetFileAttributesW((path + L".1").c_str());
    if (rolled != INVALID_FILE_ATTRIBUTES || GetLastError() != ERROR_FILE_NOT_FOUND) return false;
    Handle file(CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
        nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr));
    if (!file.valid()) return false;
    LARGE_INTEGER size{};
    if (!GetFileSizeEx(file.value, &size) || size.QuadPart <= 0 || size.QuadPart > kLogLimit)
        return false;
    std::string content(static_cast<size_t>(size.QuadPart), '\0');
    DWORD read = 0;
    if (!ReadFile(file.value, content.data(), static_cast<DWORD>(content.size()), &read, nullptr) ||
        read != content.size()) return false;
    LARGE_INTEGER after{};
    if (!GetFileSizeEx(file.value, &after) || after.QuadPart != size.QuadPart) return false;
    return PristineRun(content, local);
}

enum class Running { None, Closed, Refused };
Running CheckRunning(const std::wstring& root, bool mayClose) {
    const std::wstring expected = root + L"\\Snipit.exe";
    Handle snapshot(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
    if (!snapshot.valid()) return Running::Refused;
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (!Process32FirstW(snapshot.value, &entry)) return Running::Refused;
    Handle candidate;
    DWORD pid = 0;
    // Establish the complete set before closing anything. A concurrent CLI,
    // capture helper, or any second exact-path process means no automatic close.
    do {
        if (_wcsicmp(entry.szExeFile, L"Snipit.exe") != 0) continue;
        Handle process(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE, FALSE, entry.th32ProcessID));
        if (!process.valid()) return Running::Refused;
        auto image = Image(process.value);
        if (image.empty()) return Running::Refused;
        if (!Same(image, expected)) continue;
        if (WaitForSingleObject(process.value, 0) == WAIT_OBJECT_0) continue;
        if (candidate.valid()) return Running::Refused;
        candidate.value = process.value;
        process.value = nullptr;
        pid = entry.th32ProcessID;
    } while (Process32NextW(snapshot.value, &entry));
    if (GetLastError() != ERROR_NO_MORE_FILES) return Running::Refused;
    if (!candidate.valid() || WaitForSingleObject(candidate.value, 0) == WAIT_OBJECT_0) return Running::None;
    if (!mayClose || !Marker() || !Unlinked(root, true) ||
        !Unlinked(expected, false) || !OrdinaryOwner(candidate.value, pid))
        return Running::Refused;
    WindowProbe windows{};
    if (!ProbeWindows(pid, windows)) return Running::Refused;
    const UINT protocol = RegisterWindowMessageW(kProtocol);
    DWORD_PTR answer = 0;
    if (!protocol || !SendMessageTimeoutW(windows.close, protocol, 0, 0,
        SMTO_ABORTIFHUNG | SMTO_BLOCK, kMessageTimeout, &answer)) return Running::Refused;
    if (answer != 1) {
        if (answer != 0 || windows.visible || !ReleasedLegacy(root) || !IdleLegacyLog(candidate.value))
            return Running::Refused;
        WindowProbe last{};
        if (!ProbeWindows(pid, last) || last.visible || last.close != windows.close ||
            !IdleLegacyLog(candidate.value) || WaitForSingleObject(candidate.value, 0) != WAIT_TIMEOUT)
            return Running::Refused;
        // Address only the validated hidden tray shutdown window, not every window/PID.
        if (!SendMessageTimeoutW(last.close, WM_CLOSE, 0, 0,
            SMTO_ABORTIFHUNG | SMTO_BLOCK, kMessageTimeout, &answer)) return Running::Refused;
    }
    if (WaitForSingleObject(candidate.value, kWait) != WAIT_OBJECT_0) return Running::Refused;
    DWORD code = 1;
    if (!GetExitCodeProcess(candidate.value, &code) || code != 0) return Running::Refused;
    return Running::Closed;
}

UINT Run(MSIHANDLE msi, bool mayClose) {
    auto target = Property(msi, L"SnipitMsiRoot");
    auto local = Property(msi, L"LocalAppDataFolder");
    if (local.empty() || local.back() != L'\\' || !Same(target, local + L"Snipit-Installed\\"))
        return Fail(msi, L"Snipit could not verify its private upgrade target.");
    auto root = target.substr(0, target.size() - 1);
    if (mayClose) {
        // Closing happens only from the actual interactive client. The execute
        // guard is read-only and uses the already-costed MSI target.
        auto known = Known(FOLDERID_LocalAppData);
        if (known.empty() || !Same(root, known + L"\\Snipit-Installed"))
            return Fail(msi, L"Snipit could not verify the current user's install folder.");
    }
    const auto result = CheckRunning(root, mayClose);
    if (result == Running::Refused)
        return Fail(msi, L"Snipit is busy, running in another session, or could not confirm a safe close. Save your work, stop any recording or capture, close Snipit from its tray, and retry. No process was forcibly stopped.");
    Note(msi, result == Running::Closed ? L"Snipit upgrade gate: verified installed process closed gracefully." :
        L"Snipit upgrade gate: no running process at the private install target.");
    return ERROR_SUCCESS;
}
}

extern "C" __declspec(dllexport) UINT __stdcall PrepareRunningUpgrade(MSIHANDLE msi) {
    try { return Run(msi, true); } catch (...) { return ERROR_INSTALL_FAILURE; }
}
extern "C" __declspec(dllexport) UINT __stdcall RequireStoppedUpgrade(MSIHANDLE msi) {
    try { return Run(msi, false); } catch (...) { return ERROR_INSTALL_FAILURE; }
}

#ifdef SNIPIT_UPGRADE_GATE_TEST
int main() {
    SYSTEMTIME start{};
    start.wYear=2026; start.wMonth=12; start.wDay=23; start.wHour=11;
    start.wMinute=30; start.wSecond=0;
    std::string boot="2026-12-23 11:30:01.100 [INFO] [launch] synthetic\r\n";
    const std::string warm="2026-12-23 11:30:02.000 [INFO] WGC pre-warm complete\r\n";
    const std::string recording="2026-12-23 11:30:03.000 [INFO] Recording started: synthetic\r\n";
    const std::string interval="2026-12-23 11:30:02.000 [INFO] Interval capture started: synthetic\r\n";
    const std::string unrelated="2026-12-23 11:30:02.000 [INFO] Saved synthetic\r\n";
    int failures=0;
    auto check=[&](bool got,bool want,const char* name){ if(got!=want){std::printf("FAIL %s\n",name);++failures;}else std::printf("PASS %s\n",name); };
    check(PristineRun(boot,start),true,"current run");
    check(PristineRun(boot+warm,start),true,"benign startup warmup");
    const std::string monitor="2026-12-23 11:30:01.341 [INFO] Monitors: 1 \xC2\xB7 1024\xC3\x97" "768 \xC2\xB7 100% \xC2\xB7 PRIMARY\r\n";
    const std::string laterMonitor="2026-12-23 11:30:22.341 [INFO] Monitors: 1 \xC2\xB7 1024\xC3\x97" "768 \xC2\xB7 100% \xC2\xB7 PRIMARY\r\n";
    const std::string laterWarm="2026-12-23 11:30:22.999 [INFO] WGC pre-warm complete\r\n";
    check(PristineRun(boot+monitor+warm,start),true,"actual startup monitor+warm sequence");
    check(PristineRun(boot+monitor,start),false,"orphan monitor");
    check(PristineRun(boot+"2026-12-23 11:30:01.341 [INFO] Monitors: unrelated payload\r\n"+warm,start),false,"non-monitor payload");
    SYSTEMTIME exactStart{}; exactStart.wYear=2026; exactStart.wMonth=12; exactStart.wDay=23;
    exactStart.wHour=0; exactStart.wMinute=5; exactStart.wSecond=23;
    const std::string exactGuest="2026-12-23 00:05:25.847 [INFO] [launch] startup=1891ms working-set=91.4MB\r\n"
        "2026-12-23 00:05:26.088 [INFO] Monitors: 1 \xC2\xB7 1024\xC3\x97" "768 \xC2\xB7 100% \xC2\xB7 PRIMARY\r\n"
        "2026-12-23 00:05:26.231 [INFO] WGC pre-warm complete\r\n";
    check(PristineRun(exactGuest,exactStart),true,"exact observed guest startup log");
    check(PristineRun(boot+monitor+monitor+warm,start),false,"repeated monitor");
    check(PristineRun(boot+warm+monitor,start),false,"monitor after warmup");
    check(PristineRun(boot+monitor+warm+warm,start),false,"repeated warmup");
    check(PristineRun(boot+monitor+recording+warm,start),false,"recording between monitor and warmup");
    check(PristineRun(boot+monitor+warm+unrelated,start),false,"activity after warmup");
    check(PristineRun(boot+laterMonitor+laterWarm,start),false,"late monitor and warmup");
    check(PristineRun(boot+monitor+"partial",start),false,"partial warmup");
    check(PristineRun(boot+recording,start),false,"recording history");
    check(PristineRun(boot+interval,start),false,"interval history");
    check(PristineRun(boot+unrelated,start),false,"uncertain completed activity");
    check(PristineRun("2026-12-23 11:29:01.100 [INFO] [launch] old\r\n",start),false,"stale process");
    check(PristineRun(boot+"partial",start),false,"partial write");
    check(PristineRun("",start),false,"missing launch");
    return failures ? 1 : 0;
}
#endif
