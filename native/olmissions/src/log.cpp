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
char g_oldLogPath[MAX_PATH];

// The size limit of the log. The game process loads the DLL once, so the plugin checks the size once
// at each game start: at the first line of the process.
const ULONGLONG LogLimit = 1024 * 1024;

// False until the first line of the process. DllMain writes that line under the loader lock, so no
// other thread of the plugin writes at the same time.
bool g_logStarted = false;

// Writes one line: tick count in ms, process id, text. A cut line ends with "...", so a reader
// sees the cut. The file is open only for the append of the line.
void WriteLine(const char* format, va_list args)
{
    char line[1200];
    int head = _snprintf_s(line, _TRUNCATE, "%lu pid=%lu ", GetTickCount(), GetCurrentProcessId());
    if (head < 0)
        head = 0;
    int text = _vsnprintf_s(line + head, sizeof(line) - head - 2, _TRUNCATE, format, args);
    size_t length = strlen(line);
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

void Write(const char* format, ...)
{
    va_list args;
    va_start(args, format);
    WriteLine(format, args);
    va_end(args);
}

// When the log has LogLimit bytes or more, it replaces olmissions.log.old, and the new log starts
// with a line that names that file. When the move fails, the plugin writes on to the same log and
// gives the reason there.
void LimitLogSize()
{
    WIN32_FILE_ATTRIBUTE_DATA data = {};
    if (!GetFileAttributesExA(g_logPath, GetFileExInfoStandard, &data))
        return;
    ULONGLONG size = (static_cast<ULONGLONG>(data.nFileSizeHigh) << 32) | data.nFileSizeLow;
    if (size < LogLimit)
        return;
    if (MoveFileExA(g_logPath, g_oldLogPath, MOVEFILE_REPLACE_EXISTING)) {
        Write("log older=%s size=%llu (the log had 1 MiB or more at the start, so it moved to that file)",
              g_oldLogPath, size);
        return;
    }
    DWORD error = GetLastError();
    Write("log size=%llu move to %s failed error=%lu (the plugin writes on to this log)", size, g_oldLogPath, error);
}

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
    _snprintf_s(g_oldLogPath, _TRUNCATE, "%solmissions.log.old", g_dllDir);

    // The game finds DATA from the folder of its program, with the data path ..\DATA. This DLL is
    // in DLLS\BIN of an installed game, but next to the program in bin of a source build. The
    // game loads common.dll from the folder of its program in both layouts. So the plugin uses
    // the folder of common.dll, not the folder of this DLL or of the program file. A test
    // program in another folder can thus also load the plugin.
    g_dataDir[0] = '\0';
    HMODULE common = GetModuleHandleA("common.dll");
    length = common != nullptr ? GetModuleFileNameA(common, path, MAX_PATH) : 0;
    if (length == 0 || length >= MAX_PATH)
        return;
    slash = strrchr(path, '\\');
    if (slash == nullptr)
        return;
    slash[1] = '\0';
    char joined[2 * MAX_PATH];
    _snprintf_s(joined, _TRUNCATE, "%s..\\DATA\\", path);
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
    if (!g_logStarted) {
        g_logStarted = true;
        LimitLogSize();
    }
    va_list args;
    va_start(args, format);
    WriteLine(format, args);
    va_end(args);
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
