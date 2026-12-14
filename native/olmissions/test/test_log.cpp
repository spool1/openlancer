// test_log.cpp - the tests of the size limit of the plugin log. At the first line of a process,
// a log of 1 MiB or more replaces olmissions.log.old, and the new log names that file.
// Each session of the harness loads the DLL again, as a new game start does.
// Our own code, test use only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

const size_t LogLimit = 1024 * 1024;

std::string LogPath()
{
    return g_binDir + "olmissions.log";
}

std::string OldLogPath()
{
    return g_binDir + "olmissions.log.old";
}

// The log of an earlier game with exactly `bytes` bytes. Its lines end with LF only, so
// ReadFileText gives the same bytes back.
std::string EarlierLog(const char* name, size_t bytes)
{
    std::string line = Format("1 pid=1 a line of the %s log\n", name);
    std::string text;
    text.reserve(bytes + line.size());
    while (text.size() < bytes)
        text += line;
    text.resize(bytes);
    return text;
}

void AppendText(const std::string& path, const std::string& text)
{
    FILE* file = nullptr;
    if (fopen_s(&file, path.c_str(), "ab") != 0 || file == nullptr)
        return Check(false, Format("append to %s", path.c_str()));
    fwrite(text.data(), 1, text.size(), file);
    fclose(file);
}

// The size of the file on disk, or 0 for no file or a file of 4 GiB or more. ReadFileText drops
// each CR, so its text can be shorter.
size_t FileSize(const std::string& path)
{
    WIN32_FILE_ATTRIBUTE_DATA data = {};
    if (!GetFileAttributesExA(path.c_str(), GetFileExInfoStandard, &data) || data.nFileSizeHigh != 0)
        return 0;
    return data.nFileSizeLow;
}

std::string FirstLine(const std::string& text)
{
    return text.substr(0, text.find('\n'));
}

std::string SecondLine(const std::string& text)
{
    size_t start = text.find('\n');
    return start == std::string::npos ? std::string() : FirstLine(text.substr(start + 1));
}

// The line at the start of a new log, for a moved log of `size` bytes. The plugin names the full
// path of olmissions.log.old. The DLL folder of the harness is a full path too.
bool IsMoveLine(const std::string& line, size_t size)
{
    return Has(line, " pid=") && Has(line, Format(" log older=%s size=%zu (", OldLogPath().c_str(), size));
}

// One game: a session with the test mod and a login. The end of the session unloads the DLL.
bool PlayGame(const char* label)
{
    if (!StartSession(ModLaunch)) {
        Check(false, Format("%s: session start", label));
        return false;
    }
    Login();
    EndSession();
    return true;
}

void TestLargeLogMoves()
{
    std::string large = EarlierLog("large", LogLimit + 100);
    WriteTextFile(OldLogPath(), "an older log of an earlier move\n");
    WriteTextFile(LogPath(), large);
    if (!PlayGame("large log"))
        return;
    std::string log = ReadFileText(LogPath());
    Check(ReadFileText(OldLogPath()) == large,
          "a log over 1 MiB moves to olmissions.log.old at the game start and replaces the earlier .old file");
    Check(IsMoveLine(FirstLine(log), large.size()) && Has(SecondLine(log), " attach dll=") &&
              !Has(log, "a line of the large log") && Has(log, " detach"),
          "the new log starts with the line that names olmissions.log.old, then the attach line");

    // The next game start keeps the new log, because it is small.
    if (!PlayGame("next game"))
        return;
    std::string next = ReadFileText(LogPath());
    Check(next.size() > log.size() && next.compare(0, log.size(), log) == 0 && CountOf(next, " log older=") == 1 &&
              ReadFileText(OldLogPath()) == large,
          "the next game start writes on to the newest log, and olmissions.log.old does not change");
}

void TestLimitEdge()
{
    std::string atLimit = EarlierLog("full", LogLimit);
    WriteTextFile(LogPath(), atLimit);
    if (!PlayGame("log of 1 MiB"))
        return;
    Check(ReadFileText(OldLogPath()) == atLimit && IsMoveLine(FirstLine(ReadFileText(LogPath())), atLimit.size()),
          "a log of exactly 1 MiB moves to olmissions.log.old");

    std::string below = EarlierLog("small", LogLimit - 1);
    WriteTextFile(LogPath(), below);
    if (!PlayGame("log under 1 MiB"))
        return;
    std::string log = ReadFileText(LogPath());
    Check(log.size() > below.size() && log.compare(0, below.size(), below) == 0 &&
              Has(log.substr(below.size()), " attach dll=") && !Has(log, " log older=") &&
              ReadFileText(OldLogPath()) == atLimit,
          "a log of 1 MiB minus 1 byte stays, the plugin writes on to it, and olmissions.log.old does not change");
}

void TestNoMoveWhileTheGameRuns()
{
    WriteTextFile(LogPath(), "");
    std::string old = ReadFileText(OldLogPath());
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    std::string grown = EarlierLog("grown", LogLimit + 10);
    AppendText(LogPath(), grown);
    Login();
    std::string log = ReadFileText(LogPath());
    size_t end = log.find(grown);
    Check(end != std::string::npos && Has(log.substr(end + grown.size()), " login player=") &&
              ReadFileText(OldLogPath()) == old,
          "while the game runs, the log does not move: a log that grows over 1 MiB keeps its lines");
    EndSession();
    std::string ended = ReadFileText(LogPath());
    size_t endedSize = FileSize(LogPath());
    if (!PlayGame("game after the large log"))
        return;
    Check(ReadFileText(OldLogPath()) == ended && Has(ended, " detach") &&
              IsMoveLine(FirstLine(ReadFileText(LogPath())), endedSize),
          "the next game start moves that log, with all lines of the earlier game");
}

void TestMoveFails()
{
    std::string large = EarlierLog("held", LogLimit + 1);
    WriteTextFile(OldLogPath(), "an old log that a reader holds open\n");
    WriteTextFile(LogPath(), large);
    // A reader that does not share the delete right holds olmissions.log.old open, so the move fails.
    HANDLE reader = CreateFileA(OldLogPath().c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                                FILE_ATTRIBUTE_NORMAL, nullptr);
    Check(reader != INVALID_HANDLE_VALUE, "hold olmissions.log.old open");
    bool played = PlayGame("old log held open");
    if (reader != INVALID_HANDLE_VALUE)
        CloseHandle(reader);
    if (!played)
        return;
    std::string log = ReadFileText(LogPath());
    std::string after = log.size() > large.size() ? log.substr(large.size()) : std::string();
    Check(log.compare(0, large.size(), large) == 0 &&
              Has(FirstLine(after),
                  Format(" log size=%zu move to %s failed error=", large.size(), OldLogPath().c_str())) &&
              Has(SecondLine(after), " attach dll=") &&
              ReadFileText(OldLogPath()) == "an old log that a reader holds open\n",
          "when the move fails, the plugin writes on to the same log and names the reason");
}

}  // namespace

void TestLogLimit()
{
    printf("\n== the size limit of the plugin log\n");
    TestLargeLogMoves();
    TestLimitEdge();
    TestNoMoveWhileTheGameRuns();
    TestMoveFails();
    // The next tests start with no log, as a new run does.
    DeleteFileA(OldLogPath().c_str());
    DeleteFileA(LogPath().c_str());
    NewLog();
}

}  // namespace harness
