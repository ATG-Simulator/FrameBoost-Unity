// Log, paths, config files and the signature check.
#include "fb.h"

#include <softpub.h>
#include <wincrypt.h>
#include <wintrust.h>

#include <cstdarg>
#include <cstdio>
#include <deque>
#include <fstream>
#include <sstream>

// The linker puts this at the start of our DLL, so its address is our HMODULE.
extern "C" IMAGE_DOS_HEADER __ImageBase;

namespace fb
{
State& G()
{
    static State s;
    return s;
}

// The folder of this DLL, not of the exe. The vendor DLLs are next to it.
std::wstring PluginDirectory()
{
    wchar_t path[MAX_PATH * 2] = {};
    GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase), path, static_cast<DWORD>(std::size(path)));
    std::wstring p(path);
    size_t slash = p.find_last_of(L"\\/");
    return slash == std::wstring::npos ? p : p.substr(0, slash);
}

// %LOCALAPPDATA%\FrameBoost
std::wstring UserDataDirectory()
{
    wchar_t buf[MAX_PATH * 2] = {};
    DWORD n = GetEnvironmentVariableW(L"LOCALAPPDATA", buf, static_cast<DWORD>(std::size(buf)));
    std::wstring dir = (n > 0 && n < std::size(buf)) ? std::wstring(buf) : PluginDirectory();
    dir += L"\\FrameBoost";
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

// "Unity" in the Editor. Also names the log and config file, so games don't share them.
std::wstring ExeBaseNameW()
{
    wchar_t path[MAX_PATH * 2] = {};
    GetModuleFileNameW(nullptr, path, static_cast<DWORD>(std::size(path)));
    std::wstring p(path);
    size_t slash = p.find_last_of(L"\\/");
    std::wstring name = slash == std::wstring::npos ? p : p.substr(slash + 1);
    size_t dot = name.find_last_of(L'.');
    return dot == std::wstring::npos ? name : name.substr(0, dot);
}

std::string ExeBaseName()
{
    std::wstring w = ExeBaseNameW();
    int n = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
    std::string s(n > 0 ? n : 0, '\0');
    if (n > 0)
        WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), &s[0], n, nullptr, nullptr);
    return s;
}

// By full path, so the file we load is the file whose signature was checked.
HMODULE LoadRuntimeDll(const std::wstring& fileName)
{
    std::wstring full = PluginDirectory() + L"\\" + fileName;
        // Its own folder is searched first for the DLLs it needs.
    HMODULE m = LoadLibraryExW(full.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (!m)
    {
        DWORD err = GetLastError();
        Log(kLogWarn, "LoadLibrary(%ls) failed, error %lu%s", full.c_str(), err,
            err == ERROR_MOD_NOT_FOUND ? " (file or a dependency is missing - the Microsoft Visual C++ 2015-2022 x64 runtime is required)" : "");
    }
    return m;
}

namespace
{
std::mutex g_logLock;               // for everything below
std::deque<std::string> g_logQueue; // for FB_PopLog, at most 512 lines
FILE* g_logFile = nullptr;          // <exe>.log, starts empty every time
bool g_logOpenTried = false;
} // namespace

// Any thread. Flushed after every line, so the log is complete after a crash. The queue entry starts with the level as a digit.
void Log(LogLevel level, const char* fmt, ...)
{
    char msg[1024];
    va_list args;
    va_start(args, fmt);
    vsnprintf(msg, sizeof(msg), fmt, args);
    va_end(args);

    static const char* kPrefix[] = {"[FrameBoost] ", "[FrameBoost][warn] ", "[FrameBoost][error] "};
    std::string line = std::string(kPrefix[level]) + msg;

    std::lock_guard<std::mutex> guard(g_logLock);
    if (!g_logOpenTried)
    {
        g_logOpenTried = true;
        std::wstring path = UserDataDirectory() + L"\\" + ExeBaseNameW() + L".log";
        g_logFile = _wfopen(path.c_str(), L"w");
    }
    if (g_logFile)
    {
        SYSTEMTIME t;
        GetLocalTime(&t);
        fprintf(g_logFile, "%02u:%02u:%02u.%03u %s\n", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds, line.c_str());
        fflush(g_logFile);
    }
    OutputDebugStringA((line + "\n").c_str());
    if (g_logQueue.size() >= 512)
        g_logQueue.pop_front();
    g_logQueue.push_back(std::to_string(static_cast<int>(level)) + line);
}

// Also keeps the message in Caps::lastError for the menu. Only the last one.
void ReportError(const char* fmt, ...)
{
    char msg[256];
    va_list args;
    va_start(args, fmt);
    vsnprintf(msg, sizeof(msg), fmt, args);
    va_end(args);
    {
        std::lock_guard<std::mutex> guard(G().lock);
        snprintf(G().caps.lastError, sizeof(G().caps.lastError), "%s", msg);
    }
    Log(kLogError, "%s", msg);
}

// Takes the oldest line, 0 when there is none.
int PopLog(char* buffer, int capacity)
{
    std::lock_guard<std::mutex> guard(g_logLock);
    if (g_logQueue.empty() || capacity <= 1)
        return 0;
    const std::string& s = g_logQueue.front();
    size_t n = std::min(s.size(), static_cast<size_t>(capacity - 1));
    memcpy(buffer, s.data(), n);
    buffer[n] = 0;
    g_logQueue.pop_front();
    return 1;
}

StartupConfig& Startup()
{
    static StartupConfig c;
    return c;
}

namespace
{
// key=value lines, # is a comment. A file only overrides the keys it contains.
void ParseConfigFile(const std::wstring& path, StartupConfig& c)
{
    std::ifstream in(path.c_str());
    if (!in)
        return;
    std::string line;
    while (std::getline(in, line))
    {
        if (line.empty() || line[0] == '#')
            continue;
        size_t eq = line.find('=');
        if (eq == std::string::npos)
            continue;
        std::string k = line.substr(0, eq), v = line.substr(eq + 1);
        while (!v.empty() && (v.back() == '\r' || v.back() == ' '))
            v.pop_back();
        if (k == "fg_provider") c.fgProvider = std::atoi(v.c_str());
        else if (k == "streamline") c.streamline = v == "1";
        else if (k == "ffx") c.ffx = v == "1";
        else if (k == "allow_ota") c.allowOTA = v == "1";
        else if (k == "verbose_log") c.verboseLog = v == "1";
        else if (k == "project_id") c.projectId = v;
        else if (k == "engine_version") c.engineVersion = v;
    }
}

std::wstring UserConfigPath()
{
    return UserDataDirectory() + L"\\" + ExeBaseNameW() + L".cfg";
}
} // namespace

// Has to run before the runtimes are loaded, because it decides which ones.
void LoadStartupConfig()
{
    StartupConfig& c = Startup();
        // First what the build was made with, then this user's file.
    ParseConfigFile(PluginDirectory() + L"\\FrameBoost.boot.cfg", c);
    ParseConfigFile(UserConfigPath(), c);
    if (c.fgProvider < kFGProviderOff || c.fgProvider > kFGProviderFSR)
        c.fgProvider = kFGProviderAuto;
}

// Counts from the next start. project_id and engine_version always come from FrameBoost.boot.cfg.
bool SaveUserConfig(int32_t fgProvider, bool streamline, bool ffx, bool allowOTA, bool verboseLog)
{
    std::ofstream out(UserConfigPath().c_str(), std::ios::trunc);
    if (!out)
        return false;
    out << "# FrameBoost per-user settings that are applied at application start\n";
    out << "fg_provider=" << fgProvider << "\n";
    out << "streamline=" << (streamline ? 1 : 0) << "\n";
    out << "ffx=" << (ffx ? 1 : 0) << "\n";
    out << "allow_ota=" << (allowOTA ? 1 : 0) << "\n";
    out << "verbose_log=" << (verboseLog ? 1 : 0) << "\n";
    return static_cast<bool>(out);
}

// Checks the embedded Authenticode signature, and that the signer's name contains expectedSigner.
bool VerifySignature(const std::wstring& path, const wchar_t* expectedSigner)
{
    WINTRUST_FILE_INFO file = {};
    file.cbStruct = sizeof(file);
    file.pcwszFilePath = path.c_str();

    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    WINTRUST_DATA data = {};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE; // works offline
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &file;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    LONG status = WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &data);
        // Every VERIFY needs a CLOSE.
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(static_cast<HWND>(INVALID_HANDLE_VALUE), &action, &data);
    if (status != ERROR_SUCCESS)
    {
        Log(kLogWarn, "Signature check failed for %ls (WinVerifyTrust 0x%08lX)", path.c_str(), static_cast<unsigned long>(status));
        return false;
    }

        // The signature is fine, now find the signer's certificate to read the name.
    HCERTSTORE store = nullptr;
    HCRYPTMSG msg = nullptr;
    DWORD encoding = 0, contentType = 0, formatType = 0;
    if (!CryptQueryObject(CERT_QUERY_OBJECT_FILE, path.c_str(), CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED, CERT_QUERY_FORMAT_FLAG_BINARY, 0,
                          &encoding, &contentType, &formatType, &store, &msg, nullptr))
        return false;

    bool ok = false;
    DWORD size = 0;
    if (CryptMsgGetParam(msg, CMSG_SIGNER_INFO_PARAM, 0, nullptr, &size) && size) // only asks for the size
    {
        std::string blob(size, '\0');
        auto* signer = reinterpret_cast<CMSG_SIGNER_INFO*>(&blob[0]);
        if (CryptMsgGetParam(msg, CMSG_SIGNER_INFO_PARAM, 0, signer, &size))
        {
            CERT_INFO info = {};
            info.Issuer = signer->Issuer;
            info.SerialNumber = signer->SerialNumber;
            PCCERT_CONTEXT cert = CertFindCertificateInStore(store, X509_ASN_ENCODING | PKCS_7_ASN_ENCODING, 0, CERT_FIND_SUBJECT_CERT, &info, nullptr);
            if (cert)
            {
                wchar_t name[256] = {};
                CertGetNameStringW(cert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0, nullptr, name, static_cast<DWORD>(std::size(name)));
                ok = wcsstr(name, expectedSigner) != nullptr;
                if (!ok)
                    Log(kLogWarn, "%ls is signed by '%ls', expected '%ls'", path.c_str(), name, expectedSigner);
                CertFreeCertificateContext(cert);
            }
        }
    }
    CryptMsgClose(msg);
    CertCloseStore(store, 0);
    return ok;
}
} // namespace fb
