// mission_list.cpp - the mission lists of the mods. mission_list.h tells what a list is.
// All code in this file is our own.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>

#include "log.h"
#include "mission_list.h"

namespace ol {
namespace {

const char* const ListFile = "ol_missions.ini";
const char* const LinkSection = "OLMission";

// The longest script path. Story keeps a script path in a 60-byte buffer, so the retail
// game never opens a longer one. The plugin uses the same limit.
const size_t MaxScriptPath = 59;
// GenericMission joins the DATA folder and the script path into a buffer of this size, and
// it does not check the length. A longer path overflows that buffer in Content.dll.
const size_t GameJoinBuffer = 0x104;
// The longest nickname. The game reads at most 1023 characters of a line of a save, and the
// save holds a nickname on one line ("running = <nickname>" or "done = <nickname>").
const size_t MaxNick = 1000;
const double DefaultDelay = 3.0;
const double MaxDelay = 60.0;
const unsigned MaxOfferIcon = 6;

struct Window {
    const char* name;
    int         stage;
};

// The windows of the retail story: the stage at which the story waits for the worth of the
// player. After the last story mission, the story stays at stage 42.
const Window kWindows[] = {
    {"after_m01", 5},  {"after_m02", 9},  {"after_m03", 12}, {"after_m04", 15},
    {"after_m05", 18}, {"after_m07", 24}, {"after_m08", 27}, {"after_story", 42},
};
const int kWindowCount = static_cast<int>(sizeof(kWindows) / sizeof(kWindows[0]));

enum Key {
    KeyNickname, KeyScript, KeyStart, KeyBase, KeyFirstWindow, KeyLastWindow, KeyDelay, KeyWorthMin,
    KeyOfferTitle, KeyOfferText, KeyOfferBriefing, KeyOfferIcon, KeyOfferReward, KeyTest,
    KeyAfter,   // repeats: one line for each mission
    KeyCount
};

const char* const kKeyNames[KeyCount] = {
    "nickname", "script", "start", "base", "first_window", "last_window", "delay", "worth_min",
    "offer_title", "offer_text", "offer_briefing", "offer_icon", "offer_reward", "test", "after",
};

int FindKey(const char* name)
{
    for (int i = 0; i < KeyCount; ++i) {
        if (_stricmp(kKeyNames[i], name) == 0)
            return i;
    }
    return -1;
}

int FindWindow(const char* name)
{
    for (int i = 0; i < kWindowCount; ++i) {
        if (_stricmp(kWindows[i].name, name) == 0)
            return i;
    }
    return -1;
}

// Space and tab, as in the reader of the game.
bool IsBlank(char c)
{
    return c == ' ' || c == '\t';
}

// Removes the blanks at the two ends of text, in place. Also removes the CR of a CR LF line end.
char* Trim(char* text)
{
    while (IsBlank(*text))
        ++text;
    size_t length = strlen(text);
    while (length > 0 && (IsBlank(text[length - 1]) || text[length - 1] == '\r'))
        text[--length] = '\0';
    return text;
}

// Decimal digits with no sign, at most 4294967295.
bool ParseWhole(const char* text, unsigned& out)
{
    if (text[0] == '\0')
        return false;
    unsigned long long value = 0;
    for (const char* c = text; *c != '\0'; ++c) {
        if (*c < '0' || *c > '9')
            return false;
        value = value * 10 + static_cast<unsigned>(*c - '0');
        if (value > 0xFFFFFFFFull)
            return false;
    }
    out = static_cast<unsigned>(value);
    return true;
}

// A number with an optional sign and an optional fraction, for example 3, 2.5 or -1.
bool ParseNumber(const char* text, double& out)
{
    const char* c = text;
    bool negative = false;
    if (*c == '-' || *c == '+') {
        negative = *c == '-';
        ++c;
    }
    double value = 0.0;
    int digits = 0;
    for (; *c >= '0' && *c <= '9'; ++c, ++digits)
        value = value * 10.0 + (*c - '0');
    if (*c == '.') {
        double scale = 0.1;
        for (++c; *c >= '0' && *c <= '9'; ++c, ++digits, scale /= 10.0)
            value += (*c - '0') * scale;
    }
    if (digits == 0 || *c != '\0')
        return false;
    out = negative ? -value : value;
    return true;
}

// The order of the mod folders: the names byte by byte, with the letters a to z as A to Z. So
// the case of a letter does not change the order.
int CompareNames(const char* a, const char* b)
{
    for (;; ++a, ++b) {
        unsigned char x = static_cast<unsigned char>(*a);
        unsigned char y = static_cast<unsigned char>(*b);
        if (x >= 'a' && x <= 'z')
            x = static_cast<unsigned char>(x - 'a' + 'A');
        if (y >= 'a' && y <= 'z')
            y = static_cast<unsigned char>(y - 'a' + 'A');
        if (x != y)
            return x < y ? -1 : 1;
        if (x == '\0')
            return 0;
    }
}

int __cdecl CompareFolders(const void* a, const void* b)
{
    return CompareNames(*static_cast<const char* const*>(a), *static_cast<const char* const*>(b));
}

const char* Reason(char* out, size_t size, const char* format, ...)
{
    va_list args;
    va_start(args, format);
    _vsnprintf_s(out, size, _TRUNCATE, format, args);
    va_end(args);
    return out;
}

}  // namespace

// The values of one [OLMission] section. The texts point into the buffer of the list.
struct ListSection {
    int         line;                // the line of the section header
    const char* values[KeyAfter];    // the value of each key, or nullptr when no line has the key
};

namespace {

// The value of a key, or nullptr when the section has no line for the key or an empty value.
const char* Value(const ListSection& section, int key)
{
    const char* value = section.values[key];
    return value != nullptr && value[0] != '\0' ? value : nullptr;
}

// Checks the values of a section and puts them into link. Returns nullptr when the link is
// good. Else returns the reason to skip the link. The texts of link still point into the list.
const char* CheckSection(const ListSection& section, Link& link, char* reason, size_t size)
{
    memset(&link, 0, sizeof(link));
    link.nick = Value(section, KeyNickname);
    if (link.nick == nullptr)
        return "no nickname";
    if (strlen(link.nick) > MaxNick)
        return "the nickname has more than 1000 characters";
    if (strpbrk(link.nick, ",;") != nullptr)
        return "the nickname has a ',' or a ';'";

    link.script = Value(section, KeyScript);
    if (link.script == nullptr)
        return "no script";
    const char* problem = ScriptProblem(link.script);
    if (problem != nullptr)
        return Reason(reason, size, "%s (script=%s)", problem, link.script);

    const char* start = Value(section, KeyStart);
    if (start == nullptr)
        return "no start";
    if (_stricmp(start, "launch") == 0)
        link.start = StartKind::Launch;
    else if (_stricmp(start, "jobboard") == 0)
        link.start = StartKind::JobBoard;
    else
        return Reason(reason, size, "unknown start %s", start);

    link.base = Value(section, KeyBase);
    if (link.base == nullptr)
        return "no base";

    const char* first = Value(section, KeyFirstWindow);
    if (first == nullptr)
        return "no first_window";
    link.firstWindow = FindWindow(first);
    if (link.firstWindow < 0)
        return Reason(reason, size, "unknown first_window %s", first);
    const char* last = Value(section, KeyLastWindow);
    link.lastWindow = last == nullptr ? kWindowCount - 1 : FindWindow(last);
    if (link.lastWindow < 0)
        return Reason(reason, size, "unknown last_window %s", last);
    if (link.lastWindow < link.firstWindow)
        return Reason(reason, size, "last_window %s comes before first_window %s", last, first);

    double delay = DefaultDelay;
    const char* text = Value(section, KeyDelay);
    if (text != nullptr && !ParseNumber(text, delay))
        return Reason(reason, size, "delay %s is not a number", text);
    link.delay = static_cast<float>(delay < 0.0 ? 0.0 : delay > MaxDelay ? MaxDelay : delay);

    text = Value(section, KeyWorthMin);
    link.hasWorthMin = text != nullptr;
    if (text != nullptr && !ParseWhole(text, link.worthMin))
        return Reason(reason, size, "worth_min %s is not a whole number of credits", text);

    struct { int key; unsigned* out; } numbers[] = {
        {KeyOfferTitle, &link.offerTitle},     {KeyOfferText, &link.offerText},
        {KeyOfferBriefing, &link.offerBriefing}, {KeyOfferIcon, &link.offerIcon},
        {KeyOfferReward, &link.offerReward},
    };
    for (const auto& number : numbers) {
        text = Value(section, number.key);
        if (text != nullptr && !ParseWhole(text, *number.out))
            return Reason(reason, size, "%s %s is not a whole number", kKeyNames[number.key], text);
    }

    text = Value(section, KeyTest);
    if (text != nullptr) {
        if (_stricmp(text, "true") == 0)
            link.test = true;
        else if (_stricmp(text, "false") != 0)
            return Reason(reason, size, "test %s is not true or false", text);
    }

    if (link.start == StartKind::JobBoard) {
        const int offerTexts[] = {KeyOfferTitle, KeyOfferText, KeyOfferBriefing};
        for (int key : offerTexts) {
            if (Value(section, key) == nullptr)
                return Reason(reason, size, "a jobboard link needs %s", kKeyNames[key]);
        }
        if (link.offerIcon < 1 || link.offerIcon > MaxOfferIcon)
            return "a jobboard link needs an offer_icon from 1 to 6";
    }
    return nullptr;
}

}  // namespace

const char* WindowName(int window)
{
    return window >= 0 && window < kWindowCount ? kWindows[window].name : "?";
}

int WindowStage(int window)
{
    return window >= 0 && window < kWindowCount ? kWindows[window].stage : -1;
}

const char* ScriptProblem(const char* script)
{
    if (script[0] == '\0')
        return "no script path";
    if (strlen(script) > MaxScriptPath)
        return "script path has more than 59 characters";
    // The reader of the game ends a value at a ',' and a comment at a ';'. So a save cannot
    // keep such a path.
    if (strpbrk(script, ",;") != nullptr)
        return "script path has a ',' or a ';'";
    if (DataFolder()[0] == '\0')
        return "no DATA folder";
    char joined[2 * MAX_PATH];
    _snprintf_s(joined, _TRUNCATE, "%s%s", DataFolder(), script);
    char full[GameJoinBuffer];
    DWORD length = GetFullPathNameA(joined, sizeof(full), full, nullptr);
    if (length == 0 || length >= sizeof(full))
        return "DATA folder and script path have 260 characters or more";
    DWORD attributes = GetFileAttributesA(full);
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
        return "script file not found";
    return nullptr;
}

bool MissionList::Read()
{
    const char* data = DataFolder();
    char pattern[MAX_PATH];
    if (data[0] == '\0' || _snprintf_s(pattern, _TRUNCATE, "%sMODS\\*", data) < 0) {
        Log("lists: no DATA folder next to the DLLS folder of %s", DllFolder());
        return true;
    }
    WIN32_FIND_DATAA found;
    HANDLE find = FindFirstFileA(pattern, &found);
    if (find == INVALID_HANDLE_VALUE) {
        Log("lists: no mod folder in %sMODS (error %lu)", data, GetLastError());
        return true;
    }
    Array<const char*> folders;
    TextPool names;
    bool memory = true;
    do {
        if ((found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0 || strcmp(found.cFileName, ".") == 0 ||
            strcmp(found.cFileName, "..") == 0)
            continue;
        const char* name = names.Copy(found.cFileName);
        memory = name != nullptr && folders.Push(name);
    } while (memory && FindNextFileA(find, &found));
    FindClose(find);
    if (!memory)
        return false;
    if (folders.Count() > 1)
        qsort(&folders[0], folders.Count(), sizeof(folders[0]), CompareFolders);

    for (size_t i = 0; i < folders.Count(); ++i) {
        char path[MAX_PATH];
        if (_snprintf_s(path, _TRUNCATE, "%sMODS\\%s\\%s", data, folders[i], ListFile) < 0) {
            Log("list skip mod %s: the path of its list has 260 characters or more", folders[i]);
            continue;
        }
        if (!ReadList(folders[i], path))
            return false;
    }
    FindMissingAfters();
    return true;
}

// Reads one list into memory and reads its sections. Returns false when the heap has no memory.
bool MissionList::ReadList(const char* mod, const char* path)
{
    HANDLE file = CreateFileA(path, GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL,
                              nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        DWORD error = GetLastError();
        if (error != ERROR_FILE_NOT_FOUND && error != ERROR_PATH_NOT_FOUND)
            Log("list skip mod %s: cannot open %s (error %lu)", mod, path, error);
        return true;
    }
    LARGE_INTEGER size = {};
    if (!GetFileSizeEx(file, &size)) {
        Log("list skip mod %s: cannot get the size of %s (error %lu)", mod, path, GetLastError());
        CloseHandle(file);
        return true;
    }
    // The plugin reads the list in one block. A 32-bit process cannot hold 2 GB or more.
    char* text = size.QuadPart < 0x7FFFFFFF ? static_cast<char*>(HeapGet(static_cast<size_t>(size.QuadPart) + 1))
                                            : nullptr;
    if (text == nullptr) {
        Log("list mod %s: no memory for the %lld bytes of %s", mod, size.QuadPart, path);
        CloseHandle(file);
        return false;
    }
    size_t bytes = static_cast<size_t>(size.QuadPart);
    size_t read = 0;
    while (read < bytes) {
        DWORD got = 0;
        if (!ReadFile(file, text + read, static_cast<DWORD>(bytes - read), &got, nullptr) || got == 0)
            break;
        read += got;
    }
    CloseHandle(file);
    bool ok = true;
    if (read < bytes) {
        Log("list skip mod %s: read %u of %u bytes of %s", mod, static_cast<unsigned>(read),
            static_cast<unsigned>(bytes), path);
    } else {
        text[read] = '\0';
        Log("list file %s", path);
        ok = ParseList(mod, text, read);
    }
    HeapPut(text);
    return ok;
}

// Reads the lines of a list. The function writes NUL characters into text.
bool MissionList::ParseList(const char* mod, char* text, size_t size)
{
    mod = texts_.Copy(mod);
    if (mod == nullptr)
        return false;
    char* cursor = text;
    char* end = text + size;
    // A UTF-8 byte order mark is not part of the first line.
    if (size >= 3 && memcmp(text, "\xEF\xBB\xBF", 3) == 0)
        cursor += 3;
    ListSection section = {};
    bool inLink = false;
    bool inOther = false;
    for (int number = 1; cursor < end; ++number) {
        char* newline = static_cast<char*>(memchr(cursor, '\n', static_cast<size_t>(end - cursor)));
        char* line = cursor;
        if (newline != nullptr) {
            *newline = '\0';
            cursor = newline + 1;
        } else {
            cursor = end;
        }
        line = Trim(line);
        if (line[0] == '\0' || line[0] == ';')
            continue;

        if (line[0] == '[') {
            if (inLink && !Finish(mod, section))
                return false;
            char* close = strchr(line, ']');
            if (close != nullptr)
                *close = '\0';
            const char* name = Trim(line + 1);
            inLink = _stricmp(name, LinkSection) == 0;
            inOther = !inLink;
            if (inLink) {
                memset(&section, 0, sizeof(section));
                section.line = number;
                sectionAfters_.Clear();
            } else {
                Log("list %s line %d: unknown section [%s], the plugin ignores its lines", mod, number, name);
            }
            continue;
        }
        if (!inLink) {
            if (!inOther)
                Log("list %s line %d: the line is before the first section, the plugin ignores it", mod, number);
            continue;
        }

        char* equals = strchr(line, '=');
        if (equals == nullptr) {
            Log("list %s line %d: '%s' has no '=', the plugin ignores the line", mod, number, line);
            continue;
        }
        *equals = '\0';
        const char* key = Trim(line);
        const char* value = Trim(equals + 1);
        int index = FindKey(key);
        if (index < 0) {
            Log("list %s line %d: unknown key %s, the plugin ignores it", mod, number, key);
        } else if (index == KeyAfter) {
            if (value[0] == '\0')
                Log("list %s line %d: after has no value, the plugin ignores the line", mod, number);
            else if (!sectionAfters_.Push(value))
                return false;
        } else {
            if (section.values[index] != nullptr)
                Log("list %s line %d: %s repeats in the section, the last line counts", mod, number, key);
            section.values[index] = value;
        }
    }
    return !inLink || Finish(mod, section);
}

// Checks one section. A good link goes into the list with copies of its texts. A skipped link
// is not in the list: a later good link with its nickname stays, and an "after" line that names
// the skipped link names no link. Returns false when the heap has no memory.
bool MissionList::Finish(const char* mod, const ListSection& section)
{
    Link link;
    char reason[300];
    const char* problem = CheckSection(section, link, reason, sizeof(reason));
    if (problem == nullptr) {
        int other = Find(link.nick);
        if (other >= 0)
            problem = Reason(reason, sizeof(reason), "the list of %s has a link with this nickname first",
                             links_[other].mod);
    }
    if (problem != nullptr) {
        Log("list skip %s (%s line %d): %s", link.nick != nullptr ? link.nick : "-", mod, section.line, problem);
        return true;
    }
    const char* delay = Value(section, KeyDelay);
    if (delay != nullptr) {
        double value = 0.0;
        ParseNumber(delay, value);
        if (value < 0.0 || value > MaxDelay)
            Log("list %s: delay %s is outside 0 to 60, the plugin uses %.0f", link.nick, delay,
                static_cast<double>(link.delay));
    }

    link.nick = texts_.Copy(link.nick);
    link.script = texts_.Copy(link.script);
    link.base = texts_.Copy(link.base);
    link.mod = mod;
    if (link.nick == nullptr || link.script == nullptr || link.base == nullptr)
        return false;
    link.afterBegin = afters_.Count();
    link.afterCount = sectionAfters_.Count();
    char afterText[300] = {};
    bool afterFits = true;
    for (size_t i = 0; i < sectionAfters_.Count(); ++i) {
        const char* name = texts_.Copy(sectionAfters_[i]);
        if (name == nullptr || !afters_.Push(name))
            return false;
        if (afterFits)
            afterFits = AppendLogItem(afterText, sizeof(afterText), name);
    }
    if (!links_.Push(link))
        return false;

    char worth[16] = "-";
    if (link.hasWorthMin)
        _snprintf_s(worth, _TRUNCATE, "%u", link.worthMin);
    char detail[200];
    if (link.start == StartKind::Launch)
        _snprintf_s(detail, _TRUNCATE, "delay=%.1f", static_cast<double>(link.delay));
    else
        _snprintf_s(detail, _TRUNCATE, "offer_title=%u offer_text=%u offer_briefing=%u offer_icon=%u offer_reward=%u",
                    link.offerTitle, link.offerText, link.offerBriefing, link.offerIcon, link.offerReward);
    Log("list %s mod=%s start=%s base=%s first_window=%s(%d) last_window=%s(%d) %s worth_min=%s after=%s test=%s "
        "script=%s",
        link.nick, link.mod, link.start == StartKind::Launch ? "launch" : "jobboard", link.base,
        WindowName(link.firstWindow), WindowStage(link.firstWindow), WindowName(link.lastWindow),
        WindowStage(link.lastWindow), detail, worth, afterText[0] != '\0' ? afterText : "-",
        link.test ? "true" : "false", link.script);
    return true;
}

// The after gate of the plugin stays closed for an "after" line that names no link. This log
// line tells it once, at the read.
void MissionList::FindMissingAfters() const
{
    for (size_t i = 0; i < links_.Count(); ++i) {
        const Link& link = links_[i];
        for (size_t a = 0; a < link.afterCount; ++a) {
            const char* name = After(link, a);
            if (Find(name) < 0) {
                if (link.test)
                    Log("list %s: after %s names no link, but %s has test = true, so it can start", link.nick, name,
                        link.nick);
                else
                    Log("list %s: after %s names no link, so %s never starts", link.nick, name, link.nick);
            }
        }
    }
}

int MissionList::Find(const char* nick) const
{
    for (size_t i = 0; i < links_.Count(); ++i) {
        if (_stricmp(links_[i].nick, nick) == 0)
            return static_cast<int>(i);
    }
    return -1;
}

}  // namespace ol
