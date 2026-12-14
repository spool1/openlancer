// log.cpp - the log file of the plugin and the folders that the plugin uses.
// All code in this file is our own.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdarg>
#include <cstdio>
#include <cstring>

#include "log.h"

extern "C" IMAGE_DOS_HEADER __ImageBase;

namespace ol {
namespace {

char g_dllDir[MAX_PATH];    // folder of this DLL, with a trailing backslash
char g_dataDir[MAX_PATH];   // the DATA folder of the game, with a trailing backslash
char g_logPath[MAX_PATH];

}  // namespace

void InitPaths()
{
    char path[MAX_PATH] = {};
    DWORD length = GetModuleFileNameA(reinterpret_cast<HMODULE>(&__ImageBase), path, MAX_PATH);
    if (length == 0 || length >= MAX_PATH)
        path[0] = '\0';
    char* slash = strrchr(path, '\\');
    if (slash != nullptr)
        slash[1] = '\0';
    else
        path[0] = '\0';
    strcpy_s(g_dllDir, path);
    _snprintf_s(g_logPath, _TRUNCATE, "%solmissions.log", g_dllDir);

    char joined[2 * MAX_PATH];
    _snprintf_s(joined, _TRUNCATE, "%s..\\..\\DATA\\", g_dllDir);
    length = GetFullPathNameA(joined, sizeof(g_dataDir), g_dataDir, nullptr);
    if (length == 0 || length >= sizeof(g_dataDir))
        g_dataDir[0] = '\0';
}

const char* DllFolder()
{
    return g_dllDir;
}

const char* DataFolder()
{
    return g_dataDir;
}

void Log(const char* format, ...)
{
    char line[1200];
    int head = _snprintf_s(line, _TRUNCATE, "%lu pid=%lu ", GetTickCount(), GetCurrentProcessId());
    if (head < 0)
        head = 0;
    va_list args;
    va_start(args, format);
    int text = _vsnprintf_s(line + head, sizeof(line) - head - 2, _TRUNCATE, format, args);
    va_end(args);
    size_t length = strlen(line);
    // A cut line ends with "...", so a reader sees the cut.
    if (text < 0 && length >= static_cast<size_t>(head) + 3)
        memcpy(line + length - 3, "...", 3);
    line[length++] = '\r';
    line[length++] = '\n';
    HANDLE file = CreateFileA(g_logPath, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr,
                              OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return;
    DWORD written = 0;
    WriteFile(file, line, static_cast<DWORD>(length), &written, nullptr);
    CloseHandle(file);
}

bool AppendLogItem(char* out, size_t size, const char* item)
{
    const char* const endMark = ",...";
    size_t used = strlen(out);
    size_t separator = used > 0 ? 1 : 0;
    if (used + separator + strlen(item) + strlen(endMark) + 1 > size) {
        strncat_s(out, size, used > 0 ? endMark : endMark + 1, _TRUNCATE);
        return false;
    }
    if (separator != 0)
        strncat_s(out, size, ",", _TRUNCATE);
    strncat_s(out, size, item, _TRUNCATE);
    return true;
}

}  // namespace ol
