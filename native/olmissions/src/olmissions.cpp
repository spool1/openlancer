// olmissions.cpp - a single-player controller plugin that starts scripted missions
// outside the 14 story slots.
//
// The game loads this DLL from the freelancer.ini list [Initial SP DLLs]:
//     DLL = olmissions.dll, olmissions.ini, NORMAL
// The plugin reads its own mission list, starts Content.dll's GenericMission with its
// own create parameters, gets the accept and success events, and keeps a running
// mission in its own save section [OLMissions]. It never patches memory.
// All code in this file is our own.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <new>

#include "game_api.h"
#include "olmissions_version.h"
#include "story.h"

extern "C" IMAGE_DOS_HEADER __ImageBase;

namespace {

// ---------------------------------------------------------------------------
// Paths and the log file
// ---------------------------------------------------------------------------

char g_dllDir[MAX_PATH];    // folder of this DLL, with a trailing backslash
char g_logPath[MAX_PATH];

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
}

// One line: tick count in ms, process id, text. Each line opens, appends and closes the
// file, so the log survives a crash. The file calls are KERNEL32 only, so it also works in DllMain.
void Log(const char* format, ...)
{
    char line[1200];
    int head = _snprintf_s(line, _TRUNCATE, "%lu pid=%lu ", GetTickCount(), GetCurrentProcessId());
    if (head < 0)
        head = 0;
    va_list args;
    va_start(args, format);
    _vsnprintf_s(line + head, sizeof(line) - head - 2, _TRUNCATE, format, args);
    va_end(args);
    size_t length = strlen(line);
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

// ---------------------------------------------------------------------------
// Game functions
// ---------------------------------------------------------------------------

struct Import {
    const char* module;
    const char* name;
    void**      slot;
};

// Finds every game function. Returns the number of names that are missing. Logs each one.
int ResolveGameApi(ol::GameApi& api)
{
    const Import imports[] = {
        {"server.dll", "?Create@Controller@pub@@YAIPBD0PBUCreateParms@12@W4PRIORITY@12@@Z", reinterpret_cast<void**>(&api.ctlCreate)},
        {"server.dll", "?Destroy@Controller@pub@@YAXI@Z", reinterpret_cast<void**>(&api.ctlDestroy)},
        {"server.dll", "?_SendMessage@Controller@pub@@YAHABIHPBX@Z", reinterpret_cast<void**>(&api.ctlSend)},
        {"server.dll", "?SetTimer@pub@@YAHABIABUTimerExpired@Controller@1@M@Z", reinterpret_cast<void**>(&api.setTimer)},
        {"server.dll", "?SinglePlayer@pub@@YA_NXZ", reinterpret_cast<void**>(&api.singlePlayer)},
        {"server.dll", "?GetBaseID@pub@@YAHAAIPBD@Z", reinterpret_cast<void**>(&api.getBaseId)},
        {"server.dll", "?GetSystemID@pub@@YAHAAIPBD@Z", reinterpret_cast<void**>(&api.getSystemId)},
        {"server.dll", "?GetSystem@Player@pub@@YAHABIAAI@Z", reinterpret_cast<void**>(&api.getSystem)},
        {"server.dll", "?GetMsnID@Player@pub@@YAHIAAI@Z", reinterpret_cast<void**>(&api.getMsnId)},
        {"server.dll", "?InspectCash@Player@pub@@YAHABIAAH@Z", reinterpret_cast<void**>(&api.inspectCash)},
        {"server.dll", "?GetAssetValue@Player@pub@@YAHABIAAM@Z", reinterpret_cast<void**>(&api.getAssetValue)},
        {"server.dll", "?GetMoneyNeededToNextRank@Player@pub@@YAHABIAAH@Z", reinterpret_cast<void**>(&api.getRankMoney)},
        {"server.dll", "?MissionVendorOfferCreate@GF@pub@@YAKABUMissionVendorOfferDescription@@@Z", reinterpret_cast<void**>(&api.offerCreate)},
        {"server.dll", "?MissionVendorOfferDestroy@GF@pub@@YAXPAK@Z", reinterpret_cast<void**>(&api.offerDestroy)},
        {"server.dll", "?MissionVendorAcceptance@GF@pub@@YAXK_NABUFmtStr@@I@Z", reinterpret_cast<void**>(&api.offerAnswer)},
        {"common.dll", "?reset@INI_Reader@@QAEXXZ", reinterpret_cast<void**>(&api.iniReset)},
        {"common.dll", "?read_header@INI_Reader@@QAE_NXZ", reinterpret_cast<void**>(&api.iniReadHeader)},
        {"common.dll", "?is_header@INI_Reader@@QAE_NPBD@Z", reinterpret_cast<void**>(&api.iniIsHeader)},
        {"common.dll", "?read_value@INI_Reader@@QAE_NXZ", reinterpret_cast<void**>(&api.iniReadValue)},
        {"common.dll", "?is_value@INI_Reader@@QAE_NPBD@Z", reinterpret_cast<void**>(&api.iniIsValue)},
        {"common.dll", "?get_value_string@INI_Reader@@QAEPBDI@Z", reinterpret_cast<void**>(&api.iniString)},
        {"common.dll", "?get_value_int@INI_Reader@@QAEHI@Z", reinterpret_cast<void**>(&api.iniInt)},
        {"common.dll", "?get_value_float@INI_Reader@@QAEMI@Z", reinterpret_cast<void**>(&api.iniFloat)},
        {"common.dll", "?get_state@INI_Reader@@QBEXAAUState@1@@Z", reinterpret_cast<void**>(&api.iniGetState)},
        {"common.dll", "?set_state@INI_Reader@@QAEXABUState@1@@Z", reinterpret_cast<void**>(&api.iniSetState)},
        {"common.dll", "?begin_mad_lib@FmtStr@@QAEXI@Z", reinterpret_cast<void**>(&api.fmtBegin)},
        {"common.dll", "?end_mad_lib@FmtStr@@QAEXXZ", reinterpret_cast<void**>(&api.fmtEnd)},
        {"common.dll", "?destroy@FmtStr@@QAEXXZ", reinterpret_cast<void**>(&api.fmtDestroy)},
        {"msvcrt.dll", "fputs", reinterpret_cast<void**>(&api.crtFputs)},
    };
    int missing = 0;
    for (const Import& import : imports) {
        HMODULE module = GetModuleHandleA(import.module);
        FARPROC address = module != nullptr ? GetProcAddress(module, import.name) : nullptr;
        *import.slot = reinterpret_cast<void*>(address);
        if (address == nullptr) {
            ++missing;
            Log("api missing %s!%s", import.module, import.name);
        }
    }
    return missing;
}

// ---------------------------------------------------------------------------
// The mission list
// ---------------------------------------------------------------------------

enum class StartKind { Launch, JobBoard };

struct ListEntry {
    char      nick[32];
    char      script[MAX_PATH];
    StartKind start;
    char      base[64];
    char      system[64];
    float     delay;
    unsigned  baseId;
    unsigned  systemId;
    unsigned  offerTitle;
    unsigned  offerText;
    unsigned  offerBriefing;
    unsigned  offerIcon;
    unsigned  offerReward;
};

const int MaxEntries = 32;
const int MaxDone = 64;
const unsigned OfferIdBase = 0x80000001u;   // bit 31 set: no script id can be equal to it
const unsigned OfferKind = 3;               // BaseSupport acts on 1 and 2 only
const unsigned TimerStartEntry = 1;
const unsigned TimerStoryCheck = 2;
const unsigned long NoOffer = 0xFFFFFFFFul;
const unsigned TextAlreadyHaveMission = 0x730;

// The longest script path. Story keeps a script path in a 60-byte buffer, so the retail
// game never opens a longer one. The plugin uses the same limit.
const size_t MaxScriptPath = 59;
// GenericMission joins the DATA folder and the script path into a buffer of this size, and
// it does not check the length. A longer path overflows that buffer in Content.dll.
const size_t GameJoinBuffer = 0x104;

unsigned ReadListUInt(const char* section, const char* key, unsigned fallback, const char* path)
{
    return GetPrivateProfileIntA(section, key, static_cast<int>(fallback), path);
}

// Returns nullptr when GenericMission can open the script safely. Else returns the reason.
// A script that the game cannot open has no triggers, but its accept still makes it the
// live mission. Then the job board and Story stay blocked until the player aborts it.
const char* ScriptProblem(const char* script)
{
    if (script[0] == '\0')
        return "no script path";
    if (strlen(script) > MaxScriptPath)
        return "script path has more than 59 characters";
    // The usual layout: <game>\DLLS\BIN holds this DLL and <game>\DATA holds the scripts.
    char joined[2 * MAX_PATH];
    _snprintf_s(joined, _TRUNCATE, "%s..\\..\\DATA\\%s", g_dllDir, script);
    char full[GameJoinBuffer];
    DWORD length = GetFullPathNameA(joined, sizeof(full), full, nullptr);
    if (length == 0 || length >= sizeof(full))
        return "DATA folder and script path have 260 characters or more";
    DWORD attributes = GetFileAttributesA(full);
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
        return "script file not found";
    return nullptr;
}

// Appends item to the comma list in out. When the item does not fit, the list ends with
// "..." and the function returns false, so the caller stops. Each append keeps room for
// that end mark. strcat_s is not used: when the text does not fit, it calls the CRT
// invalid-parameter handler, and in a /MT build that handler ends the game process.
bool AppendListItem(char* out, size_t size, const char* item)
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

// Reads <dll folder>\<listName>. Returns the number of entries.
int ReadMissionList(const char* listName, ListEntry* entries)
{
    char path[MAX_PATH];
    _snprintf_s(path, _TRUNCATE, "%s%s", g_dllDir, listName);
    if (GetFileAttributesA(path) == INVALID_FILE_ATTRIBUTES) {
        Log("list missing path=%s", path);
        return 0;
    }
    char sections[4096] = {};
    GetPrivateProfileSectionNamesA(sections, sizeof(sections), path);
    int count = 0;
    for (const char* section = sections; *section != '\0' && count < MaxEntries; section += strlen(section) + 1) {
        ListEntry& entry = entries[count];
        memset(&entry, 0, sizeof(entry));
        strncpy_s(entry.nick, section, _TRUNCATE);
        GetPrivateProfileStringA(section, "script", "", entry.script, sizeof(entry.script), path);
        char start[32] = {};
        GetPrivateProfileStringA(section, "start", "launch", start, sizeof(start), path);
        GetPrivateProfileStringA(section, "base", "", entry.base, sizeof(entry.base), path);
        GetPrivateProfileStringA(section, "system", "", entry.system, sizeof(entry.system), path);
        char delay[32] = {};
        GetPrivateProfileStringA(section, "delay", "3", delay, sizeof(delay), path);
        entry.delay = static_cast<float>(atof(delay));
        entry.offerTitle = ReadListUInt(section, "offer_title", 0, path);
        entry.offerText = ReadListUInt(section, "offer_text", 0, path);
        entry.offerBriefing = ReadListUInt(section, "offer_briefing", 0, path);
        entry.offerIcon = ReadListUInt(section, "offer_icon", 1, path);
        entry.offerReward = ReadListUInt(section, "offer_reward", 0, path);

        if (_stricmp(start, "launch") == 0) {
            entry.start = StartKind::Launch;
        } else if (_stricmp(start, "jobboard") == 0) {
            entry.start = StartKind::JobBoard;
        } else {
            Log("list skip %s: unknown start=%s", entry.nick, start);
            continue;
        }
        if (entry.script[0] == '\0' || entry.base[0] == '\0') {
            Log("list skip %s: script and base are necessary", entry.nick);
            continue;
        }
        if (entry.delay < 0.0f)
            entry.delay = 0.0f;
        if (entry.offerIcon < 1 || entry.offerIcon > 6)
            entry.offerIcon = 1;
        const char* problem = ScriptProblem(entry.script);
        if (problem != nullptr) {
            Log("list skip %s: %s (script=%s)", entry.nick, problem, entry.script);
            continue;
        }
        Log("list %s start=%s base=%s system=%s delay=%.1f script=%s file=found", entry.nick, start, entry.base,
            entry.system, entry.delay, entry.script);
        ++count;
    }
    return count;
}

// ---------------------------------------------------------------------------
// The host: one instance for each server session
// ---------------------------------------------------------------------------

enum class Phase { Passive, Idle, Starting, Running };

// What a load reads from the save, besides the story mirror and the done list.
struct SaveInfo {
    char running[32];
    char script[MAX_PATH];
    char name[48];      // the save name in the load list, for the log
};

// The [Player] description of a save is UTF-16 text as hex, 4 digits for each character.
// Restart.fl (from newplayer.fl) has plain text there. Then the text is copied as it is.
void DecodeSaveName(const char* hex, char* out, size_t size)
{
    size_t hexLength = strspn(hex, "0123456789abcdefABCDEF");
    if (hexLength < 4 || hex[hexLength] != '\0') {
        strncpy_s(out, size, hex, _TRUNCATE);
        return;
    }
    size_t length = 0;
    for (size_t i = 0; strnlen(hex + i, 4) == 4 && length + 1 < size; i += 4) {
        char digits[5] = {hex[i], hex[i + 1], hex[i + 2], hex[i + 3], '\0'};
        unsigned long code = strtoul(digits, nullptr, 16);
        out[length++] = code >= 0x20 && code < 0x7F ? static_cast<char>(code) : '?';
    }
    out[length] = '\0';
}

const char* PhaseName(Phase phase)
{
    switch (phase) {
    case Phase::Passive:  return "passive";
    case Phase::Idle:     return "idle";
    case Phase::Starting: return "starting";
    case Phase::Running:  return "running";
    }
    return "?";
}

class OlHost final : public ol::Controller, public ol::MissionEvents {
public:
    OlHost(unsigned flid, const char* name);
    void OnMessage(int msg, const void* data) override;
    void OnMissionEvent(unsigned kind, unsigned chapter, unsigned missionFlid) override;

private:
    // Message handlers
    void OnLogin(unsigned player);
    void OnLoad(const ol::LoadData& load);
    void OnSave(const ol::SaveData& save);
    void OnLaunch(const ol::LaunchData& launch);
    void OnTimer(const ol::TimerData& timer);
    void OnDestroyed(unsigned flid);
    void OnBaseEnter(const ol::BaseData& base);
    void OnBaseExit(const ol::BaseData& base);
    void OnOfferResponse(const ol::OfferResponse& response);
    void OnStoryCheck(unsigned liveMission, const char* reason, bool storyTest);
    void RunStoryCheck();

    // Steps
    void ReadSave(void* reader, SaveInfo& info);
    void StartScript(int index);
    void ReloadScript(const char* nick, const char* script, void* reader);
    void ClearRun();
    void CloseOffer(const char* reason);
    void MakeText(ol::FmtText& text, unsigned id);
    void FreeText(ol::FmtText& text);

    // Gates and state queries
    const char* FirstClosedGate(const ListEntry& entry, Phase requiredPhase);
    unsigned LiveMission();
    int RankMoney();
    double Worth();
    int Cash();
    bool IsDone(const char* nick) const;
    void AddDone(const char* nick);
    void DoneList(char* out, size_t size) const;

    unsigned    flid_;
    char        name_[64];
    bool        apiOk_ = false;
    ol::GameApi api_ = {};
    ListEntry   entries_[MaxEntries];
    int         entryCount_ = 0;

    Phase       phase_ = Phase::Passive;
    unsigned    player_ = 0;
    unsigned    scriptFlid_ = 0;
    char        runningNick_[32] = {};
    char        runningScript_[MAX_PATH] = {};
    bool        rejoining_ = false;
    bool        succeeded_ = false;
    int         cashAtStart_ = 0;
    int         pendingIndex_ = -1;
    unsigned long offerHandle_ = NoOffer;
    int         offerIndex_ = -1;

    char        done_[MaxDone][32] = {};
    int         doneCount_ = 0;

    ol::StoryMirror story_;

    // The kinds of the last messages, to see the end of a mission: the current message and
    // the two before it.
    enum class Recent { Other, Worth, Leave };
    Recent      recent_[3] = {Recent::Other, Recent::Other, Recent::Other};
};

OlHost::OlHost(unsigned flid, const char* name) : flid_(flid)
{
    strncpy_s(name_, name != nullptr && name[0] != '\0' ? name : "olmissions.ini", _TRUNCATE);
    int missing = ResolveGameApi(api_);
    apiOk_ = missing == 0;
    entryCount_ = ReadMissionList(name_, entries_);
    char nicks[512] = {};
    for (int i = 0; i < entryCount_ && AppendListItem(nicks, sizeof(nicks), entries_[i].nick); ++i) {
    }
    phase_ = apiOk_ ? Phase::Idle : Phase::Passive;
    Log("create flid=%u name=%s missions=%d (%s) api=%s", flid_, name_, entryCount_, nicks[0] ? nicks : "-",
        apiOk_ ? "ok" : "MISSING");
}

void OlHost::OnMessage(int msg, const void* data)
{
    if (phase_ == Phase::Passive && msg != ol::MsgPlayerLogin)
        return;
    recent_[2] = recent_[1];
    recent_[1] = recent_[0];
    recent_[0] = Recent::Other;
    if (msg == ol::MsgWorthChanged && *static_cast<const unsigned*>(data) == player_) {
        recent_[0] = Recent::Worth;
    } else if (msg == ol::MsgMissionChanged) {
        const ol::MissionChanged& changed = *static_cast<const ol::MissionChanged*>(data);
        if (changed.player == player_ && (changed.mission & ol::IdMask) == 0)
            recent_[0] = Recent::Leave;
    }
    switch (msg) {
    case ol::MsgPlayerLogin:
        OnLogin(*static_cast<const unsigned*>(data));
        break;
    case ol::MsgPlayerLoad:
        OnLoad(*static_cast<const ol::LoadData*>(data));
        break;
    case ol::MsgPlayerSave:
        OnSave(*static_cast<const ol::SaveData*>(data));
        break;
    case ol::MsgPlayerLaunch:
        OnLaunch(*static_cast<const ol::LaunchData*>(data));
        break;
    case ol::MsgTimer:
        OnTimer(*static_cast<const ol::TimerData*>(data));
        break;
    case ol::MsgDestroyed:
        OnDestroyed(*static_cast<const unsigned*>(data));
        break;
    case ol::MsgBaseEnter:
        OnBaseEnter(*static_cast<const ol::BaseData*>(data));
        break;
    case ol::MsgBaseExit:
        OnBaseExit(*static_cast<const ol::BaseData*>(data));
        break;
    case ol::MsgOfferResponse:
        OnOfferResponse(*static_cast<const ol::OfferResponse*>(data));
        break;
    case ol::MsgWorthChanged:
        if (*static_cast<const unsigned*>(data) == player_)
            OnStoryCheck(LiveMission(), "worth", true);
        break;
    case ol::MsgMissionChanged: {
        // Content sends this message before it updates the server copy of the live
        // mission. So the message value is the current live mission, not GetMsnID.
        const ol::MissionChanged& changed = *static_cast<const ol::MissionChanged*>(data);
        if (changed.player == player_)
            OnStoryCheck(changed.mission & ol::IdMask, "mission", true);
        break;
    }
    case ol::MsgAbortMission: {
        const ol::AbortData& abort = *static_cast<const ol::AbortData*>(data);
        if (abort.player == player_) {
            Log("abort mission=%u (ours=%u)", abort.mission, scriptFlid_);
            story_.NoteAbort();
        }
        break;
    }
    default:
        break;
    }
}

void OlHost::OnMissionEvent(unsigned kind, unsigned chapter, unsigned missionFlid)
{
    const char* meaning = "other";
    if (kind == ol::EventAccepted)
        meaning = rejoining_ ? "rejoined" : "accepted";
    else if (kind == ol::EventSucceeded)
        meaning = "succeeded";
    Log("event kind=%u chapter=%u flid=%u ours=%u (%s)", kind, chapter, missionFlid, scriptFlid_, meaning);
    if (kind == ol::EventSucceeded && missionFlid == scriptFlid_ && scriptFlid_ != 0) {
        succeeded_ = true;
        AddDone(runningNick_);
        Log("success %s cash %d -> %d", runningNick_, cashAtStart_, Cash());
    }
}

void OlHost::OnLogin(unsigned player)
{
    if (!apiOk_) {
        Log("login player=%u: game functions missing, plugin stays passive", player);
        return;
    }
    if (!api_.singlePlayer()) {
        phase_ = Phase::Passive;
        Log("login player=%u: multiplayer, plugin stays passive", player);
        return;
    }
    player_ = player;
    for (int i = 0; i < entryCount_; ++i) {
        ListEntry& entry = entries_[i];
        entry.baseId = 0;
        entry.systemId = 0;
        api_.getBaseId(entry.baseId, entry.base);
        if (entry.system[0] != '\0')
            api_.getSystemId(entry.systemId, entry.system);
        Log("ids %s base=%s:%u system=%s:%u", entry.nick, entry.base, entry.baseId, entry.system, entry.systemId);
    }
    Log("login player=%u phase=%s", player_, PhaseName(phase_));
}

void OlHost::OnLoad(const ol::LoadData& load)
{
    if (player_ == 0 && apiOk_ && api_.singlePlayer()) {
        Log("load before login: player=%u", load.player);
        OnLogin(load.player);
    }
    if (load.player != player_)
        return;

    // A second load in the same server session (New Game after "quit to menu").
    if (scriptFlid_ != 0) {
        unsigned old = scriptFlid_;
        Log("load: same server, destroy old script flid=%u nick=%s", old, runningNick_);
        ClearRun();
        api_.ctlDestroy(old);
    }
    CloseOffer("load");
    phase_ = Phase::Idle;
    pendingIndex_ = -1;
    doneCount_ = 0;
    story_.Clear();

    SaveInfo info = {};
    ReadSave(load.reader, info);

    // Story runs before this plugin. Story sets the rank money from delta_worth.
    int rankMoney = RankMoney();
    bool storyFirst = rankMoney == static_cast<int>(story_.Target());
    char done[512];
    DoneList(done, sizeof(done));
    Log("load player=%u story(mission=%s line=%d num=%d delta=%.1f) rankmoney=%d story_first=%s worth=%.1f "
        "msn=%u done=%s running=%s save='%s'",
        player_, story_.Mission()[0] ? story_.Mission() : "-", story_.MissionMayExist() ? 1 : 0, story_.Stage(),
        static_cast<double>(story_.Target()), rankMoney, storyFirst ? "yes" : "unknown", Worth(), LiveMission(),
        done, info.running[0] ? info.running : "-", info.name);

    if (info.running[0] == '\0')
        return;
    if (story_.MissionMayExist()) {
        Log("load conflict: running=%s but story mission %s exists, plugin mission dropped", info.running,
            story_.Mission());
        return;
    }
    // The save is data that a player can edit. Check its script path as the list read does.
    const char* problem = ScriptProblem(info.script);
    if (problem != nullptr) {
        Log("load: running=%s dropped: %s (script=%s)", info.running, problem, info.script);
        return;
    }
    ReloadScript(info.running, info.script, load.reader);
}

void OlHost::ReadSave(void* reader, SaveInfo& info)
{
    ol::ReaderState state;
    api_.iniGetState(reader, state);
    api_.iniReset(reader);
    while (api_.iniReadHeader(reader)) {
        if (api_.iniIsHeader(reader, "Player")) {
            while (api_.iniReadValue(reader)) {
                if (api_.iniIsValue(reader, "description"))
                    DecodeSaveName(api_.iniString(reader, 0), info.name, sizeof(info.name));
                else if (api_.iniIsValue(reader, "descrip_strid") && info.name[0] == '\0')
                    _snprintf_s(info.name, _TRUNCATE, "strid %d", api_.iniInt(reader, 0));
            }
        } else if (api_.iniIsHeader(reader, "StoryInfo")) {
            while (api_.iniReadValue(reader)) {
                if (api_.iniIsValue(reader, "Mission"))
                    story_.ReadMission(api_.iniString(reader, 0));
                else if (api_.iniIsValue(reader, "MissionNum"))
                    story_.ReadStage(api_.iniInt(reader, 0));
                else if (api_.iniIsValue(reader, "delta_worth"))
                    story_.ReadTarget(api_.iniFloat(reader, 0));
            }
        } else if (api_.iniIsHeader(reader, "OLMissions")) {
            while (api_.iniReadValue(reader)) {
                if (api_.iniIsValue(reader, "done"))
                    AddDone(api_.iniString(reader, 0));
                else if (api_.iniIsValue(reader, "running"))
                    strncpy_s(info.running, api_.iniString(reader, 0), _TRUNCATE);
                else if (api_.iniIsValue(reader, "script"))
                    strncpy_s(info.script, api_.iniString(reader, 0), _TRUNCATE);
            }
        }
    }
    api_.iniSetState(reader, state);
}

void OlHost::OnSave(const ol::SaveData& save)
{
    if (save.player != player_)
        return;
    char line[MAX_PATH + 32];
    api_.crtFputs("[OLMissions]\n", save.file);
    api_.crtFputs("version = 1\n", save.file);
    for (int i = 0; i < doneCount_; ++i) {
        _snprintf_s(line, _TRUNCATE, "done = %s\n", done_[i]);
        api_.crtFputs(line, save.file);
    }
    if (phase_ == Phase::Running && scriptFlid_ != 0) {
        _snprintf_s(line, _TRUNCATE, "running = %s\n", runningNick_);
        api_.crtFputs(line, save.file);
        _snprintf_s(line, _TRUNCATE, "script = %s\n", runningScript_);
        api_.crtFputs(line, save.file);
    }
    api_.crtFputs("\n", save.file);
    char done[512];
    DoneList(done, sizeof(done));
    Log("save player=%u running=%s done=%s worth=%.1f msn=%u", player_,
        phase_ == Phase::Running ? runningNick_ : "-", done, Worth(), LiveMission());
}

void OlHost::OnLaunch(const ol::LaunchData& launch)
{
    if (launch.player != player_)
        return;
    if (phase_ == Phase::Running || phase_ == Phase::Starting) {
        Log("launch base=%u: plugin mission %s is %s (no start)", launch.base,
            phase_ == Phase::Running ? runningNick_ : "-", PhaseName(phase_));
        return;
    }
    int index = -1;
    for (int i = 0; i < entryCount_; ++i) {
        const ListEntry& entry = entries_[i];
        if (entry.start == StartKind::Launch && entry.baseId != 0 && entry.baseId == launch.base &&
            !IsDone(entry.nick)) {
            index = i;
            break;
        }
    }
    if (index < 0) {
        Log("launch base=%u phase=%s: no list entry", launch.base, PhaseName(phase_));
        return;
    }
    const ListEntry& entry = entries_[index];
    const char* closed = FirstClosedGate(entry, Phase::Idle);
    if (closed != nullptr) {
        Log("launch base=%s -> %s gates=%s (no start)", entry.base, entry.nick, closed);
        return;
    }
    ol::TimerData timer = {TimerStartEntry, static_cast<unsigned>(index)};
    int result = api_.setTimer(flid_, timer, entry.delay);
    if (result != 0) {
        Log("launch base=%s -> %s gates=ok timer FAILED result=%d", entry.base, entry.nick, result);
        return;
    }
    phase_ = Phase::Starting;
    pendingIndex_ = index;
    Log("launch base=%s -> %s gates=ok timer=%.1f", entry.base, entry.nick, entry.delay);
}

void OlHost::OnTimer(const ol::TimerData& timer)
{
    if (timer.code == TimerStoryCheck) {
        RunStoryCheck();
        return;
    }
    if (timer.code != TimerStartEntry)
        return;
    int index = static_cast<int>(timer.arg);
    if (phase_ != Phase::Starting || index != pendingIndex_ || index < 0 || index >= entryCount_) {
        Log("timer index=%u phase=%s: ignored", timer.arg, PhaseName(phase_));
        return;
    }
    const ListEntry& entry = entries_[index];
    const char* closed = FirstClosedGate(entry, Phase::Starting);
    unsigned system = 0;
    if (closed == nullptr && entry.systemId != 0) {
        api_.getSystem(player_, system);
        if (system != entry.systemId)
            closed = "system";
    }
    if (closed != nullptr) {
        Log("timer %s gates=%s system=%u (no start)", entry.nick, closed, system);
        phase_ = Phase::Idle;
        pendingIndex_ = -1;
        return;
    }
    StartScript(index);
}

// Runs from the timer message, outside every broadcast. So the new script goes straight
// into the main controller list, and the save that the accept starts holds its block.
void OlHost::StartScript(int index)
{
    const ListEntry& entry = entries_[index];
    ol::ScriptParms parms;
    parms.player = player_;
    parms.events = this;
    strncpy_s(parms.script, entry.script, _TRUNCATE);
    unsigned flid = api_.ctlCreate("Content.dll", "GenericMission", &parms, ol::PrioLowest);
    pendingIndex_ = -1;
    if ((flid & ol::IdMask) == 0) {
        Log("start %s: create FAILED", entry.nick);
        phase_ = Phase::Idle;
        return;
    }
    // Set the running state before the accept, so the accept save writes the running line.
    scriptFlid_ = flid;
    strncpy_s(runningNick_, entry.nick, _TRUNCATE);
    strncpy_s(runningScript_, entry.script, _TRUNCATE);
    phase_ = Phase::Running;
    succeeded_ = false;
    cashAtStart_ = Cash();

    api_.ctlSend(flid, ol::MsgMissionStart, nullptr);
    ol::OfferResponse accept = {};
    accept.offerId = flid;
    accept.kind = 0;
    accept.accepted = 1;
    accept.player = player_;
    api_.ctlSend(flid, ol::MsgOfferResponse, &accept);

    unsigned live = LiveMission();
    if (live != (flid & ol::IdMask)) {
        Log("start %s flid=%u: accept FAILED msn=%u, script destroyed", entry.nick, flid, live);
        ClearRun();
        api_.ctlDestroy(flid);
        return;
    }
    Log("start %s flid=%u script=%s msn=%u cash=%d", entry.nick, flid, entry.script, live, cashAtStart_);
}

// Runs inside the PlayerLoad broadcast, in the order that Story uses for its own missions:
// create, then PlayerLoad, then MissionStart.
void OlHost::ReloadScript(const char* nick, const char* script, void* reader)
{
    ol::ScriptParms parms;
    parms.player = player_;
    parms.events = this;
    strncpy_s(parms.script, script, _TRUNCATE);
    unsigned flid = api_.ctlCreate("Content.dll", "GenericMission", &parms, ol::PrioLowest);
    if ((flid & ol::IdMask) == 0) {
        Log("start (reload) %s: create FAILED", nick);
        return;
    }
    scriptFlid_ = flid;
    strncpy_s(runningNick_, nick, _TRUNCATE);
    strncpy_s(runningScript_, script, _TRUNCATE);
    phase_ = Phase::Running;
    succeeded_ = false;
    cashAtStart_ = Cash();

    ol::LoadData forward = {player_, reader};
    rejoining_ = true;
    api_.ctlSend(flid, ol::MsgPlayerLoad, &forward);
    rejoining_ = false;
    api_.ctlSend(flid, ol::MsgMissionStart, nullptr);

    unsigned live = LiveMission();
    Log("start (reload) %s flid=%u script=%s msn=%u rejoin=%s", nick, flid, script, live,
        live == (flid & ol::IdMask) ? "yes" : "NO");
}

void OlHost::OnDestroyed(unsigned flid)
{
    if (scriptFlid_ != 0 && flid == scriptFlid_) {
        Log("destroyed flid=%u nick=%s ended=%s", flid, runningNick_, succeeded_ ? "success" : "fail or abort");
        ClearRun();
        return;
    }
    // The end of a mission: the player left it, and then its controller ended. While a story
    // mission can exist, this can be the story mission. The story handles the end after this
    // message. So the check runs from a timer, outside every message.
    if (recent_[1] != Recent::Leave || !story_.CanFollowEnd())
        return;
    double worth = Worth();
    bool rewardFirst = recent_[2] == Recent::Worth;
    story_.NoteEnd(worth, rewardFirst);
    ol::TimerData timer = {TimerStoryCheck, 0};
    int result = api_.setTimer(flid_, timer, 0.0f);
    Log("story end seen: flid=%u mission=%s worth=%.1f reward_first=%s check=%s", flid, story_.Mission(), worth,
        rewardFirst ? "yes" : "no", result == 0 ? "timer" : "next gate check");
}

void OlHost::ClearRun()
{
    scriptFlid_ = 0;
    succeeded_ = false;
    runningNick_[0] = '\0';
    runningScript_[0] = '\0';
    if (phase_ != Phase::Passive)
        phase_ = Phase::Idle;
}

// ---------------------------------------------------------------------------
// The job-board offer
// ---------------------------------------------------------------------------

void OlHost::MakeText(ol::FmtText& text, unsigned id)
{
    memset(&text, 0, sizeof(text));
    if (id != 0) {
        api_.fmtBegin(&text, id);
        api_.fmtEnd(&text);
    }
}

void OlHost::FreeText(ol::FmtText& text)
{
    api_.fmtDestroy(&text);
}

void OlHost::OnBaseEnter(const ol::BaseData& base)
{
    if (base.player != player_ || offerHandle_ != NoOffer)
        return;
    int index = -1;
    for (int i = 0; i < entryCount_; ++i) {
        const ListEntry& entry = entries_[i];
        if (entry.start == StartKind::JobBoard && entry.baseId != 0 && entry.baseId == base.base &&
            !IsDone(entry.nick)) {
            index = i;
            break;
        }
    }
    if (index < 0)
        return;
    const ListEntry& entry = entries_[index];
    const char* closed = FirstClosedGate(entry, Phase::Idle);
    if (closed != nullptr) {
        Log("base enter %s -> %s gates=%s (no offer)", entry.base, entry.nick, closed);
        return;
    }
    ol::OfferDesc desc;
    memset(&desc, 0, sizeof(desc));
    desc.base = base.base;
    desc.offerId = OfferIdBase + static_cast<unsigned>(index);
    desc.kind = OfferKind;
    desc.iconClass = entry.offerIcon;
    MakeText(desc.title, entry.offerTitle);
    MakeText(desc.summary, entry.offerText);
    MakeText(desc.briefing, entry.offerBriefing);
    desc.reward = entry.offerReward;
    desc.filter = player_;
    offerHandle_ = api_.offerCreate(desc);
    offerIndex_ = index;
    FreeText(desc.title);
    FreeText(desc.summary);
    FreeText(desc.briefing);
    Log("offer create %s base=%s id=0x%08X handle=%lu", entry.nick, entry.base, desc.offerId, offerHandle_);
}

void OlHost::OnBaseExit(const ol::BaseData& base)
{
    if (base.player == player_)
        CloseOffer("base exit");
}

void OlHost::CloseOffer(const char* reason)
{
    if (offerHandle_ == NoOffer)
        return;
    unsigned long handle = offerHandle_;
    api_.offerDestroy(&offerHandle_);
    offerHandle_ = NoOffer;
    offerIndex_ = -1;
    Log("offer destroy handle=%lu (%s)", handle, reason);
}

void OlHost::OnOfferResponse(const ol::OfferResponse& response)
{
    if (response.player != player_ || offerHandle_ == NoOffer || offerIndex_ < 0)
        return;
    if (response.offerId != OfferIdBase + static_cast<unsigned>(offerIndex_) || response.kind != OfferKind)
        return;
    const ListEntry& entry = entries_[offerIndex_];
    if (!response.accepted) {
        Log("offer response %s accepted=0 (offer stays)", entry.nick);
        return;
    }
    const char* closed = FirstClosedGate(entry, Phase::Idle);
    if (closed != nullptr) {
        ol::FmtText reason;
        MakeText(reason, TextAlreadyHaveMission);
        api_.offerAnswer(offerHandle_, false, reason, player_);
        FreeText(reason);
        Log("offer response %s accepted=1 -> refused gates=%s", entry.nick, closed);
        return;
    }
    ol::FmtText empty;
    MakeText(empty, 0);
    api_.offerAnswer(offerHandle_, true, empty, player_);
    FreeText(empty);
    int index = offerIndex_;
    CloseOffer("accepted");
    // Start from a timer, outside this broadcast. Time 0 fires on the next server frame.
    ol::TimerData timer = {TimerStartEntry, static_cast<unsigned>(index)};
    int result = api_.setTimer(flid_, timer, 0.0f);
    if (result != 0) {
        Log("offer response %s accepted=1 -> timer FAILED result=%d", entry.nick, result);
        return;
    }
    phase_ = Phase::Starting;
    pendingIndex_ = index;
    Log("offer response %s accepted=1 -> start timer", entry.nick);
}

// ---------------------------------------------------------------------------
// Gates: the rules that keep the story safe
// ---------------------------------------------------------------------------

unsigned OlHost::LiveMission()
{
    unsigned mission = 0;
    api_.getMsnId(player_, mission);
    return mission & ol::IdMask;
}

int OlHost::Cash()
{
    int cash = 0;
    api_.inspectCash(player_, cash);
    return cash;
}

// The same sum as Story: cash plus asset value, in double.
double OlHost::Worth()
{
    int cash = 0;
    float assets = 0.0f;
    api_.inspectCash(player_, cash);
    api_.getAssetValue(player_, assets);
    return static_cast<double>(cash) + static_cast<double>(assets);
}

int OlHost::RankMoney()
{
    int money = 0;
    api_.getRankMoney(player_, money);
    return money;
}

const char* OlHost::FirstClosedGate(const ListEntry& entry, Phase requiredPhase)
{
    // The gates in order. The log names the first closed gate. story_mission comes before
    // live_mission, because a live story mission closes both gates, and the log must name
    // the story in that case.
    if (phase_ == Phase::Passive || player_ == 0 || !apiOk_ || !api_.singlePlayer())
        return "single_player";
    // A gate check never comes inside the end of a story mission. So the story has set the
    // money for the next rank, and a waiting check can run now.
    RunStoryCheck();
    unsigned live = LiveMission();
    OnStoryCheck(live, "gate", false);
    if (story_.MissionMayExist())
        return "story_mission";
    if (live != 0)
        return "live_mission";
    if (story_.NextCanStart(Worth(), live))
        return "story_next";
    if (phase_ != requiredPhase)
        return "other_mission";
    if (IsDone(entry.nick))
        return "done";
    return nullptr;
}

// Follows a start of the story. storyTest is true for the worth and mission messages: the
// story runs its own start test on them. The money for the next rank also shows a start.
void OlHost::OnStoryCheck(unsigned liveMission, const char* reason, bool storyTest)
{
    if (story_.MissionMayExist())
        return;
    int rankMoney = RankMoney();
    bool byTest = storyTest && story_.NextCanStart(Worth(), liveMission);
    if (!byTest && !story_.RankShowsStart(rankMoney))
        return;
    int gate = story_.Stage();
    double target = static_cast<double>(story_.Target());
    story_.MarkStart();
    Log("story starts a mission at gate %d (%s, worth=%.1f delta=%.1f rankmoney=%d): mission=%s num=%d", gate,
        byTest ? reason : "rank money", Worth(), target, rankMoney, story_.Mission(), story_.Stage());
}

// The check after the end of a mission. It runs from its timer or from the next gate check.
void OlHost::RunStoryCheck()
{
    if (!story_.EndPending())
        return;
    int rankMoney = RankMoney();
    ol::StoryEnd end = story_.CheckEnd(rankMoney);
    const char* effect = "no start until the next load";
    if (end == ol::StoryEnd::Window || end == ol::StoryEnd::AfterStory)
        effect = "the gates use the new stage";
    else if (end == ol::StoryEnd::Follow)
        effect = "a story mission exists";
    Log("story check: %s (rankmoney=%d expected=%d): %s. story(mission=%s line=%d num=%d delta=%.1f)",
        ol::StoryEndName(end), rankMoney, story_.ExpectedRankMoney(), effect, story_.Mission(),
        story_.MissionMayExist() ? 1 : 0, story_.Stage(), static_cast<double>(story_.Target()));
}

bool OlHost::IsDone(const char* nick) const
{
    for (int i = 0; i < doneCount_; ++i) {
        if (_stricmp(done_[i], nick) == 0)
            return true;
    }
    return false;
}

void OlHost::AddDone(const char* nick)
{
    if (nick == nullptr || nick[0] == '\0' || IsDone(nick) || doneCount_ >= MaxDone)
        return;
    strncpy_s(done_[doneCount_], nick, _TRUNCATE);
    ++doneCount_;
}

void OlHost::DoneList(char* out, size_t size) const
{
    out[0] = '\0';
    for (int i = 0; i < doneCount_ && AppendListItem(out, size, done_[i]); ++i) {
    }
    if (doneCount_ == 0)
        strncpy_s(out, size, "-", _TRUNCATE);
}

}  // namespace

// ---------------------------------------------------------------------------
// DLL entry points
// ---------------------------------------------------------------------------

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(instance);
        InitPaths();
        Log("attach dll=%solmissions.dll version=%s", g_dllDir, OLMISSIONS_VERSION_TEXT);
    } else if (reason == DLL_PROCESS_DETACH) {
        Log("detach");
    }
    return TRUE;
}

extern "C" void* __cdecl CreateInstance(unsigned flid, const char* name, const void* parms)
{
    Log("CreateInstance flid=%u name=%s parms=%p", flid, name != nullptr ? name : "(null)", parms);
    OlHost* host = new (std::nothrow) OlHost(flid, name);
    if (host == nullptr) {
        Log("CreateInstance: out of memory");
        return nullptr;
    }
    return static_cast<ol::Controller*>(host);
}

extern "C" void __cdecl DestroyInstance(void* instance)
{
    Log("DestroyInstance %p", instance);
    if (instance != nullptr)
        delete static_cast<ol::Controller*>(instance);
}
