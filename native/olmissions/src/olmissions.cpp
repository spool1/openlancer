// olmissions.cpp - a single-player controller plugin that starts scripted missions
// outside the 14 story slots.
//
// The game loads this DLL from the freelancer.ini list [Initial SP DLLs]:
//     DLL = olmissions.dll, olmissions, NORMAL
// The plugin reads the mission lists of the mods (mission_list.h), starts Content.dll's
// GenericMission with its own create parameters, gets the accept and success events, and
// keeps a running mission in its own save section [OLMissions]. It never patches memory.
// All code in this file is our own.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <new>

#include "game_api.h"
#include "heap.h"
#include "log.h"
#include "mission_list.h"
#include "olmissions_version.h"
#include "story.h"

namespace {

using ol::Log;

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
// The links
// ---------------------------------------------------------------------------

using ol::Link;
using ol::StartKind;

const unsigned OfferIdBase = 0x80000001u;   // bit 31 set: no script id can be equal to it
const unsigned OfferKind = 3;               // BaseSupport acts on 1 and 2 only
const unsigned TimerStartEntry = 1;
const unsigned TimerStoryCheck = 2;
const unsigned TimerRepairAccept = 3;     // arg = the id of the script
// The text buffers of a decision line. The log cuts a longer line.
const size_t DetailSize = 1100;
const size_t EventDetailSize = 300;
// The text of the game job board when it refuses an accept: the player has a mission already.
const unsigned TextAlreadyHaveMission = 0x730;

// True when the link has this start at this base. A link whose base the game does not know has
// base id 0, and it never starts.
bool StartsAt(const Link& link, StartKind start, unsigned base)
{
    return link.start == start && link.baseId != 0 && link.baseId == base;
}

// An open offer of the plugin on the job board.
struct Offer {
    unsigned long handle;   // from MissionVendorOfferCreate
    int           index;    // the link. The offer id is OfferIdBase + index.
};

// ---------------------------------------------------------------------------
// The host: one instance for each server session
// ---------------------------------------------------------------------------

enum class Phase { Passive, Idle, Starting, Running };

// The version of the save section [OLMissions] that the plugin writes. The plugin also reads
// version 1, the form of an early test build. Version 1 has the same keys.
const int SaveVersion = 2;

// What a load reads from the save, besides the story mirror and the done list.
struct SaveInfo {
    ol::TextPool texts;
    bool         section = false;   // the save has [OLMissions]
    int          version = 0;       // 0 when the section has no version line
    const char*  running = "";
    const char*  script = "";
    char         name[48] = {};     // the save name in the load list, for the log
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

// The gates of a start, in the order of the check. Before each start and each offer, the
// plugin checks them in this order, and the decision line names the first closed gate.
//  1. single_player  The game is a single-player game, and the plugin works.
//  2. story_mission  No story mission exists or can exist.
//  3. live_mission   The player has no live mission.
//  4. story_next     The story cannot start its next mission now.
//  5. other_mission  No other new mission runs or waits for its start.
//  6. done           The mission has no success yet.
//  7. window         The story stage is in the windows of the link.
//  8. after          Each mission of the "after" lines has a success.
//  9. worth          The worth of the player is at least worth_min.
// 10. system         Only at the start timer of a launch link: the player is still in the system
//                    of the launch.
// story_mission comes before live_mission: a live story mission closes both gates, and the log
// must then name the story. Gates 1 to 5 keep the story safe, and they are the same for each
// link. Gates 6 to 9 are the rules of the link. A link with test = true skips them.
// The scenario file and OpenLancer Play must use the same order, so a mission starts in the same
// way in both.
enum class Gate { Open, SinglePlayer, StoryMission, LiveMission, StoryNext, OtherMission, Done, Window, After, Worth,
                  System };

const char* GateName(Gate gate)
{
    switch (gate) {
    case Gate::Open:         return "open";
    case Gate::SinglePlayer: return "single_player";
    case Gate::StoryMission: return "story_mission";
    case Gate::LiveMission:  return "live_mission";
    case Gate::StoryNext:    return "story_next";
    case Gate::OtherMission: return "other_mission";
    case Gate::Done:         return "done";
    case Gate::Window:       return "window";
    case Gate::After:        return "after";
    case Gate::Worth:        return "worth";
    case Gate::System:       return "system";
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
    bool ReadSave(void* reader, SaveInfo& info);
    void StartScript(int index);
    void ReloadScript(const char* nick, const char* script, void* reader);
    void PlanRepair(unsigned flid, unsigned live);
    void RepairAccept(unsigned flid);
    void SendAccept(unsigned flid);
    void DropScript(unsigned flid);
    void ClearRun();
    bool CreateOffer(unsigned base, int index);
    void CloseOffers(const char* reason);
    void MakeText(ol::FmtText& text, unsigned id);
    void FreeText(ol::FmtText& text);

    // Gates and state queries
    Gate SharedGate(Phase requiredPhase);
    Gate LinkGate(const Link& link, char* detail, size_t size);
    Gate FirstClosedGate(const Link& link, Phase requiredPhase, char* detail, size_t size);
    int PickLaunchLink(unsigned base, Gate& gate, char* detail, size_t size);
    int SharedGateLink(StartKind kind, unsigned base, size_t first);
    void Decide(const char* event, const Link& link, const char* action, Gate gate, const char* gateDetail,
                const char* eventDetail);
    unsigned LiveMission();
    int RankMoney();
    double Worth();
    int Cash();
    bool IsDone(const char* nick) const;
    bool AddDone(const char* nick);
    void DoneList(char* out, size_t size) const;
    void NoMemory(const char* what);
    void PutLine(void* file, const char* key, const char* value);

    unsigned    flid_;
    bool        apiOk_ = false;
    bool        memoryOk_ = true;
    ol::GameApi api_ = {};
    ol::MissionList links_;

    Phase       phase_ = Phase::Passive;
    unsigned    player_ = 0;
    unsigned    scriptFlid_ = 0;
    const char* runningNick_ = "";     // a text of links_ or of runTexts_
    const char* runningScript_ = "";
    ol::TextPool runTexts_;
    bool        rejoining_ = false;
    bool        succeeded_ = false;
    int         cashAtStart_ = 0;
    int         pendingIndex_ = -1;
    unsigned    launchSystem_ = 0;      // the system of the player at the last launch
    ol::Array<Offer> offers_;           // the open offers, in list order

    // The nicknames of the new missions with a success.
    ol::Array<const char*> done_;
    ol::TextPool           doneTexts_;

    ol::StoryMirror story_;

    // The kinds of the last messages, to see the end of a mission: the current message and
    // the two before it.
    enum class Recent { Other, Worth, Leave };
    Recent      recent_[3] = {Recent::Other, Recent::Other, Recent::Other};
};

// The second value of the DLL line is the name. The plugin only logs it.
OlHost::OlHost(unsigned flid, const char* name) : flid_(flid)
{
    int missing = ResolveGameApi(api_);
    apiOk_ = missing == 0;
    memoryOk_ = links_.Read();
    char nicks[512] = {};
    for (size_t i = 0; i < links_.Count() && ol::AppendLogItem(nicks, sizeof(nicks), links_[i].nick); ++i) {
    }
    phase_ = apiOk_ && memoryOk_ ? Phase::Idle : Phase::Passive;
    Log("create flid=%u name=%s links=%u (%s) api=%s", flid_, name != nullptr ? name : "(null)",
        static_cast<unsigned>(links_.Count()), nicks[0] ? nicks : "-", apiOk_ ? "ok" : "MISSING");
    if (!memoryOk_)
        Log("out of memory (mission lists): the plugin stays passive");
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
        Log("success %s cash %d -> %d", runningNick_, cashAtStart_, Cash());
        if (!AddDone(runningNick_))
            NoMemory("done list");
    }
}

void OlHost::OnLogin(unsigned player)
{
    if (!apiOk_) {
        Log("login player=%u: game functions missing, plugin stays passive", player);
        return;
    }
    if (!memoryOk_) {
        Log("login player=%u: out of memory, plugin stays passive", player);
        return;
    }
    if (!api_.singlePlayer()) {
        phase_ = Phase::Passive;
        Log("login player=%u: multiplayer, plugin stays passive", player);
        return;
    }
    player_ = player;
    for (size_t i = 0; i < links_.Count(); ++i) {
        Link& link = links_[i];
        link.baseId = 0;
        api_.getBaseId(link.baseId, link.base);
        Log("ids %s base=%s:%u", link.nick, link.base, link.baseId);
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
    CloseOffers("load");
    phase_ = Phase::Idle;
    pendingIndex_ = -1;
    done_.Clear();
    doneTexts_.Clear();
    story_.Clear();

    SaveInfo info;
    if (!ReadSave(load.reader, info)) {
        NoMemory("save");
        return;
    }

    // Story runs before this plugin. Story sets the rank money from delta_worth.
    int rankMoney = RankMoney();
    bool storyFirst = rankMoney == static_cast<int>(story_.Target());
    char done[512];
    DoneList(done, sizeof(done));
    char version[16] = "-";
    if (info.section)
        _snprintf_s(version, _TRUNCATE, "%d", info.version);
    Log("load player=%u story(mission=%s line=%d num=%d delta=%.1f) rankmoney=%d story_first=%s worth=%.1f "
        "msn=%u done=%s running=%s save_version=%s save='%s'",
        player_, story_.Mission()[0] ? story_.Mission() : "-", story_.MissionMayExist() ? 1 : 0, story_.Stage(),
        static_cast<double>(story_.Target()), rankMoney, storyFirst ? "yes" : "unknown", Worth(), LiveMission(),
        done, info.running[0] ? info.running : "-", version, info.name);
    // A later plugin can write a higher version. The keys that this plugin knows keep their meaning.
    if (info.section && info.version != 1 && info.version != SaveVersion)
        Log("load: save version %d is not 1 or %d, the plugin reads only the keys that it knows", info.version,
            SaveVersion);

    if (info.running[0] == '\0')
        return;
    if (story_.MissionMayExist()) {
        Log("load conflict: running=%s but story mission %s exists, plugin mission dropped", info.running,
            story_.Mission());
        return;
    }
    // The save is data that a player can edit. Check its script path as the list read does.
    const char* problem = ol::ScriptProblem(info.script);
    if (problem != nullptr) {
        Log("load: running=%s dropped: %s (script=%s)", info.running, problem, info.script);
        return;
    }
    ReloadScript(info.running, info.script, load.reader);
}

// Returns false when the heap has no memory.
bool OlHost::ReadSave(void* reader, SaveInfo& info)
{
    bool memory = true;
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
            info.section = true;
            while (api_.iniReadValue(reader)) {
                const char** text = nullptr;
                if (api_.iniIsValue(reader, "version"))
                    info.version = api_.iniInt(reader, 0);
                else if (api_.iniIsValue(reader, "done"))
                    memory = AddDone(api_.iniString(reader, 0)) && memory;
                else if (api_.iniIsValue(reader, "running"))
                    text = &info.running;
                else if (api_.iniIsValue(reader, "script"))
                    text = &info.script;
                if (text != nullptr) {
                    const char* copy = info.texts.Copy(api_.iniString(reader, 0));
                    memory = copy != nullptr && memory;
                    if (copy != nullptr)
                        *text = copy;
                }
            }
        }
    }
    api_.iniSetState(reader, state);
    return memory;
}

void OlHost::OnSave(const ol::SaveData& save)
{
    if (save.player != player_)
        return;
    api_.crtFputs("[OLMissions]\n", save.file);
    char version[16];
    _snprintf_s(version, _TRUNCATE, "%d", SaveVersion);
    PutLine(save.file, "version", version);
    for (size_t i = 0; i < done_.Count(); ++i)
        PutLine(save.file, "done", done_[i]);
    if (phase_ == Phase::Running && scriptFlid_ != 0) {
        PutLine(save.file, "running", runningNick_);
        PutLine(save.file, "script", runningScript_);
    }
    api_.crtFputs("\n", save.file);
    char done[512];
    DoneList(done, sizeof(done));
    Log("save player=%u running=%s done=%s worth=%.1f msn=%u", player_,
        phase_ == Phase::Running ? runningNick_ : "-", done, Worth(), LiveMission());
}

// Writes "key = value" with no limit on the length of the value.
void OlHost::PutLine(void* file, const char* key, const char* value)
{
    api_.crtFputs(key, file);
    api_.crtFputs(" = ", file);
    api_.crtFputs(value, file);
    api_.crtFputs("\n", file);
}

void OlHost::OnLaunch(const ol::LaunchData& launch)
{
    if (launch.player != player_)
        return;
    Gate gate = Gate::Open;
    char detail[DetailSize];
    int index = PickLaunchLink(launch.base, gate, detail, sizeof(detail));
    if (index < 0) {
        Log("launch base=%u phase=%s: no link", launch.base, PhaseName(phase_));
        return;
    }
    const Link& link = links_[index];
    char where[EventDetailSize];
    if (gate != Gate::Open) {
        _snprintf_s(where, _TRUNCATE, "base=%s", link.base);
        Decide("launch", link, "wait", gate, detail, where);
        return;
    }
    // The start needs the player in this system when the timer comes.
    launchSystem_ = 0;
    api_.getSystem(player_, launchSystem_);
    _snprintf_s(where, _TRUNCATE, "base=%s timer=%.1f system=%u", link.base, static_cast<double>(link.delay),
                launchSystem_);
    Decide("launch", link, "start", gate, detail, where);
    ol::TimerData timer = {TimerStartEntry, static_cast<unsigned>(index)};
    int result = api_.setTimer(flid_, timer, link.delay);
    if (result != 0) {
        Log("launch %s: timer FAILED result=%d, no start", link.nick, result);
        return;
    }
    phase_ = Phase::Starting;
    pendingIndex_ = index;
}

void OlHost::OnTimer(const ol::TimerData& timer)
{
    if (timer.code == TimerStoryCheck) {
        RunStoryCheck();
        return;
    }
    if (timer.code == TimerRepairAccept) {
        RepairAccept(timer.arg);
        return;
    }
    if (timer.code != TimerStartEntry)
        return;
    int index = static_cast<int>(timer.arg);
    if (phase_ != Phase::Starting || index != pendingIndex_ || index < 0 ||
        static_cast<size_t>(index) >= links_.Count()) {
        Log("timer index=%u phase=%s: ignored", timer.arg, PhaseName(phase_));
        return;
    }
    const Link& link = links_[index];
    char detail[DetailSize];
    Gate gate = FirstClosedGate(link, Phase::Starting, detail, sizeof(detail));
    char where[EventDetailSize] = "";
    if (link.start == StartKind::Launch) {
        unsigned system = 0;
        api_.getSystem(player_, system);
        if (gate == Gate::Open && system != launchSystem_)
            gate = Gate::System;
        _snprintf_s(where, _TRUNCATE, "system=%u launch_system=%u", system, launchSystem_);
    }
    Decide("timer", link, gate == Gate::Open ? "start" : "wait", gate, detail, where);
    if (gate != Gate::Open) {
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
    const Link& link = links_[index];
    ol::ScriptParms parms;
    parms.player = player_;
    parms.events = this;
    strncpy_s(parms.script, link.script, _TRUNCATE);
    unsigned flid = api_.ctlCreate("Content.dll", "GenericMission", &parms, ol::PrioLowest);
    pendingIndex_ = -1;
    if ((flid & ol::IdMask) == 0) {
        Log("start %s: create FAILED", link.nick);
        phase_ = Phase::Idle;
        return;
    }
    // Set the running state before the accept, so the accept save writes the running line.
    scriptFlid_ = flid;
    runningNick_ = link.nick;
    runningScript_ = link.script;
    phase_ = Phase::Running;
    succeeded_ = false;
    cashAtStart_ = Cash();

    api_.ctlSend(flid, ol::MsgMissionStart, nullptr);
    SendAccept(flid);

    unsigned live = LiveMission();
    if (live != (flid & ol::IdMask)) {
        Log("start %s flid=%u: accept FAILED msn=%u, script destroyed", link.nick, flid, live);
        DropScript(flid);
        return;
    }
    Log("start %s flid=%u script=%s msn=%u cash=%d", link.nick, flid, link.script, live, cashAtStart_);
}

// Runs inside the PlayerLoad broadcast, in the order that Story uses for its own missions:
// create, then PlayerLoad, then MissionStart.
void OlHost::ReloadScript(const char* nick, const char* script, void* reader)
{
    // The save texts live only in this load. No script runs now, so runTexts_ holds no text that is in use.
    runTexts_.Clear();
    nick = runTexts_.Copy(nick);
    script = runTexts_.Copy(script);
    if (nick == nullptr || script == nullptr) {
        NoMemory("running mission");
        return;
    }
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
    runningNick_ = nick;
    runningScript_ = script;
    phase_ = Phase::Running;
    succeeded_ = false;
    cashAtStart_ = Cash();

    ol::LoadData forward = {player_, reader};
    rejoining_ = true;
    api_.ctlSend(flid, ol::MsgPlayerLoad, &forward);
    rejoining_ = false;
    api_.ctlSend(flid, ol::MsgMissionStart, nullptr);

    unsigned live = LiveMission();
    bool rejoined = live == (flid & ol::IdMask);
    Log("start (reload) %s flid=%u script=%s msn=%u rejoin=%s", nick, flid, script, live, rejoined ? "yes" : "NO");
    if (!rejoined)
        PlanRepair(flid, live);
}

// The repair rule. After a load, the script of the save is not the live mission when the save
// has the script before its accept: a save during the accept, or a save with
// mission_accepted = 0. The plugin then sends the accept again, as at a start. The accept goes
// from a timer, outside the load broadcast, as at a start: the game can save at the accept,
// and that save must not come in the middle of a load.
void OlHost::PlanRepair(unsigned flid, unsigned live)
{
    ol::TimerData timer = {TimerRepairAccept, flid};
    int result = api_.setTimer(flid_, timer, 0.0f);
    if (result != 0) {
        Log("repair %s flid=%u: timer FAILED result=%d, script destroyed", runningNick_, flid, result);
        DropScript(flid);
        return;
    }
    Log("repair %s flid=%u: the script is not the live mission (msn=%u), accept again from a timer", runningNick_,
        flid, live);
}

void OlHost::RepairAccept(unsigned flid)
{
    if (phase_ != Phase::Running || scriptFlid_ != flid) {
        Log("repair timer flid=%u: not the running script, ignored", flid);
        return;
    }
    unsigned live = LiveMission();
    if (live == (flid & ol::IdMask)) {
        Log("repair %s flid=%u: the script is the live mission now, no accept", runningNick_, flid);
        return;
    }
    // The live_mission gate of a start: the accept must not take the place of another mission.
    if (live != 0) {
        Log("repair %s flid=%u: mission %u is live, no accept, script destroyed", runningNick_, flid, live);
        DropScript(flid);
        return;
    }
    SendAccept(flid);
    live = LiveMission();
    if (live != (flid & ol::IdMask)) {
        Log("repair %s flid=%u: accept FAILED msn=%u, script destroyed", runningNick_, flid, live);
        DropScript(flid);
        return;
    }
    Log("repair %s flid=%u: accept sent, msn=%u", runningNick_, flid, live);
}

// The accept of the player for the offer of the script. The script then makes the player join it.
void OlHost::SendAccept(unsigned flid)
{
    ol::OfferResponse accept = {};
    accept.offerId = flid;
    accept.kind = 0;
    accept.accepted = 1;
    accept.player = player_;
    api_.ctlSend(flid, ol::MsgOfferResponse, &accept);
}

// Ends a script that did not join. The running state ends first, so the plugin does not log
// the destroyed message of the script as the end of its mission.
void OlHost::DropScript(unsigned flid)
{
    ClearRun();
    api_.ctlDestroy(flid);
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
    runningNick_ = "";
    runningScript_ = "";
    runTexts_.Clear();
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

// At a base enter, the job board of the base shows one offer for each job-board link of the
// base whose gates are open, in list order. Each offer has its own offer id. When one of gates
// 1 to 5 is closed, one decision line names the job-board link of SharedGateLink. Else each
// job-board link of the base gets one decision line: offer, or wait with its first closed gate.
void OlHost::OnBaseEnter(const ol::BaseData& base)
{
    if (base.player != player_ || offers_.Count() != 0)
        return;
    bool first = true;
    char detail[DetailSize];
    char where[EventDetailSize];
    for (size_t i = 0; i < links_.Count(); ++i) {
        const Link& link = links_[i];
        if (!StartsAt(link, StartKind::JobBoard, base.base))
            continue;
        _snprintf_s(where, _TRUNCATE, "base=%s", link.base);
        if (first) {
            first = false;
            Gate shared = SharedGate(Phase::Idle);
            if (shared != Gate::Open) {
                const Link& named = links_[SharedGateLink(StartKind::JobBoard, base.base, i)];
                _snprintf_s(where, _TRUNCATE, "base=%s", named.base);
                detail[0] = '\0';
                Decide("base_enter", named, "wait", shared, detail, where);
                return;
            }
        }
        Gate gate = LinkGate(link, detail, sizeof(detail));
        Decide("base_enter", link, gate == Gate::Open ? "offer" : "wait", gate, detail, where);
        if (gate == Gate::Open && !CreateOffer(base.base, static_cast<int>(i)))
            return;
    }
}

// Shows the offer of one link on the job board of the base. Returns false when the plugin has
// no memory for the offer. Then no offer stays open, and the plugin goes passive.
bool OlHost::CreateOffer(unsigned base, int index)
{
    const Link& link = links_[index];
    ol::OfferDesc desc;
    memset(&desc, 0, sizeof(desc));
    desc.base = base;
    desc.offerId = OfferIdBase + static_cast<unsigned>(index);
    desc.kind = OfferKind;
    desc.iconClass = link.offerIcon;
    MakeText(desc.title, link.offerTitle);
    MakeText(desc.summary, link.offerText);
    MakeText(desc.briefing, link.offerBriefing);
    desc.reward = link.offerReward;
    desc.filter = player_;
    Offer offer = {api_.offerCreate(desc), index};
    FreeText(desc.title);
    FreeText(desc.summary);
    FreeText(desc.briefing);
    if (!offers_.Push(offer)) {
        // The plugin cannot answer an offer that it does not keep.
        api_.offerDestroy(&offer.handle);
        CloseOffers("out of memory");
        NoMemory("offers");
        return false;
    }
    Log("offer create %s base=%s id=0x%08X handle=%lu", link.nick, link.base, desc.offerId, offer.handle);
    return true;
}

void OlHost::OnBaseExit(const ol::BaseData& base)
{
    if (base.player == player_)
        CloseOffers("base exit");
}

// Removes each open offer of the plugin from the job board.
void OlHost::CloseOffers(const char* reason)
{
    for (size_t i = 0; i < offers_.Count(); ++i) {
        unsigned long handle = offers_[i].handle;
        api_.offerDestroy(&handle);
        Log("offer destroy %s handle=%lu (%s)", links_[offers_[i].index].nick, offers_[i].handle, reason);
    }
    offers_.Clear();
}

// The answer of the player to an offer of the plugin. The client keeps the job board open
// until the answer, so the plugin answers each accept of an open offer.
void OlHost::OnOfferResponse(const ol::OfferResponse& response)
{
    if (response.player != player_ || response.kind != OfferKind)
        return;
    size_t slot = 0;
    while (slot < offers_.Count() && OfferIdBase + static_cast<unsigned>(offers_[slot].index) != response.offerId)
        ++slot;
    if (slot == offers_.Count())
        return;
    int index = offers_[slot].index;
    unsigned long handle = offers_[slot].handle;
    const Link& link = links_[index];
    if (!response.accepted) {
        Log("offer response %s accepted=0 (offer stays)", link.nick);
        return;
    }
    char detail[DetailSize];
    Gate gate = FirstClosedGate(link, Phase::Idle, detail, sizeof(detail));
    if (gate != Gate::Open) {
        // The refusal of the game job board. Each offer stays, and the player can accept it
        // again later.
        Decide("accept", link, "wait", gate, detail, "answer=no");
        ol::FmtText reason;
        MakeText(reason, TextAlreadyHaveMission);
        api_.offerAnswer(handle, false, reason, player_);
        FreeText(reason);
        return;
    }
    // The start timer then checks the gates again.
    Decide("accept", link, "start", gate, detail, "answer=yes timer=0.0");
    ol::FmtText empty;
    MakeText(empty, 0);
    api_.offerAnswer(handle, true, empty, player_);
    FreeText(empty);
    // One new mission runs at a time, so the other offers go too.
    char reason[DetailSize];
    _snprintf_s(reason, _TRUNCATE, "accept of %s", link.nick);
    CloseOffers(reason);
    // Start from a timer, outside this broadcast. Time 0 fires on the next server frame.
    ol::TimerData timer = {TimerStartEntry, static_cast<unsigned>(index)};
    int result = api_.setTimer(flid_, timer, 0.0f);
    if (result != 0) {
        Log("accept %s: timer FAILED result=%d, no start", link.nick, result);
        return;
    }
    phase_ = Phase::Starting;
    pendingIndex_ = index;
}

// ---------------------------------------------------------------------------
// Gates: the rules of each start and each offer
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

// Gates 1 to 5, in the order of the Gate list. They are the same for each link.
// requiredPhase: Idle for a launch, a base enter and an accept, Starting for the start timer.
Gate OlHost::SharedGate(Phase requiredPhase)
{
    if (phase_ == Phase::Passive || player_ == 0 || !apiOk_ || !api_.singlePlayer())
        return Gate::SinglePlayer;
    // A gate check never comes inside the end of a story mission. So the story has set the
    // money for the next rank, and a waiting check can run now.
    RunStoryCheck();
    unsigned live = LiveMission();
    OnStoryCheck(live, "gate", false);
    if (story_.MissionMayExist())
        return Gate::StoryMission;
    if (live != 0)
        return Gate::LiveMission;
    if (story_.NextCanStart(Worth(), live))
        return Gate::StoryNext;
    if (phase_ != requiredPhase)
        return Gate::OtherMission;
    return Gate::Open;
}

// Gates 6 to 9: the rules of the link. A link with test = true skips them. A failure or an
// abort does not close the done gate: only a success ends a new mission. detail gets the
// values that close the gate, for the decision line.
Gate OlHost::LinkGate(const Link& link, char* detail, size_t size)
{
    detail[0] = '\0';
    if (link.test)
        return Gate::Open;
    if (IsDone(link.nick))
        return Gate::Done;
    int stage = story_.Stage();
    bool inWindow = false;
    for (int window = link.firstWindow; window <= link.lastWindow && !inWindow; ++window)
        inWindow = ol::WindowStage(window) == stage;
    if (!inWindow) {
        _snprintf_s(detail, size, _TRUNCATE, "stage=%d", stage);
        return Gate::Window;
    }
    // An "after" line that names no link stops the link: no mission of that name can start.
    for (size_t i = 0; i < link.afterCount; ++i) {
        const char* after = links_.After(link, i);
        if (links_.Find(after) < 0 || !IsDone(after)) {
            _snprintf_s(detail, size, _TRUNCATE, "after=%s", after);
            return Gate::After;
        }
    }
    if (link.hasWorthMin) {
        double worth = Worth();
        if (worth < static_cast<double>(link.worthMin)) {
            _snprintf_s(detail, size, _TRUNCATE, "worth=%.1f worth_min=%u", worth, link.worthMin);
            return Gate::Worth;
        }
    }
    return Gate::Open;
}

// Gates 1 to 9 for one link: the first closed gate, or Open.
Gate OlHost::FirstClosedGate(const Link& link, Phase requiredPhase, char* detail, size_t size)
{
    detail[0] = '\0';
    Gate gate = SharedGate(requiredPhase);
    return gate != Gate::Open ? gate : LinkGate(link, detail, size);
}

// Picks the link for a launch from the launch links of this base, in list order. The first
// link with all gates open wins, so the list order does not change a chain of "after" lines.
// When no link is open, the decision names the first link whose first closed gate is not done,
// or else the first link. When a gate from single_player to other_mission is closed, it names
// the link of SharedGateLink. So the log names the rule that stops the next mission, not the
// success of a mission before it.
// Returns -1 when the base has no launch link. Then the plugin decides nothing.
int OlHost::PickLaunchLink(unsigned base, Gate& gate, char* detail, size_t size)
{
    detail[0] = '\0';
    int first = -1;
    int named = -1;
    Gate namedGate = Gate::Open;
    for (size_t i = 0; i < links_.Count(); ++i) {
        const Link& link = links_[i];
        if (!StartsAt(link, StartKind::Launch, base))
            continue;
        if (first < 0) {
            first = static_cast<int>(i);
            gate = SharedGate(Phase::Idle);
            if (gate != Gate::Open)
                return SharedGateLink(StartKind::Launch, base, i);
        }
        Gate linkGate = LinkGate(link, detail, size);
        if (linkGate == Gate::Open) {
            gate = Gate::Open;
            return static_cast<int>(i);
        }
        if (named < 0 || (namedGate == Gate::Done && linkGate != Gate::Done)) {
            named = static_cast<int>(i);
            namedGate = linkGate;
        }
    }
    if (named < 0)
        return -1;
    // Get the detail of the named link again: a later link wrote its own detail.
    gate = LinkGate(links_[named], detail, size);
    return named;
}

// The link that a decision names when a gate from single_player to other_mission is closed. It
// is the first link of this start kind at the base that the done gate does not close, or else
// the first link. So the decision does not name a mission that never starts again. first is
// the index of the first link of this start kind at the base.
int OlHost::SharedGateLink(StartKind kind, unsigned base, size_t first)
{
    char detail[DetailSize];
    for (size_t i = first; i < links_.Count(); ++i) {
        if (StartsAt(links_[i], kind, base) && LinkGate(links_[i], detail, sizeof(detail)) != Gate::Done)
            return static_cast<int>(i);
    }
    return static_cast<int>(first);
}

// The decision line. Each launch, start timer and offer accept that checks the gates of a link
// writes exactly one. A base enter writes one for each job-board link of the base (see
// OnBaseEnter). The form:
//     decide <event> <nickname> <action> gate=<gate>[ <gate detail>][ <event detail>][ test=true ...]
// event:   launch, timer, base_enter or accept
// action:  start (the start, or the timer of the start), offer (the job board shows the offer)
//          or wait (no start now)
// gate:    open for start and offer. Else the name of the first closed gate (GateName).
// The gate detail gives the values that close the gate. A test link ends the line with a note
// that gates 6 to 9 do not apply. The harness reads this form, so change them together.
void OlHost::Decide(const char* event, const Link& link, const char* action, Gate gate, const char* gateDetail,
                    const char* eventDetail)
{
    Log("decide %s %s %s gate=%s%s%s%s%s%s", event, link.nick, action, GateName(gate), gateDetail[0] ? " " : "",
        gateDetail, eventDetail[0] ? " " : "", eventDetail,
        link.test ? " test=true (the gates done, window, after and worth do not apply)" : "");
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
    for (size_t i = 0; i < done_.Count(); ++i) {
        if (_stricmp(done_[i], nick) == 0)
            return true;
    }
    return false;
}

// Returns false when the heap has no memory.
bool OlHost::AddDone(const char* nick)
{
    if (nick == nullptr || nick[0] == '\0' || IsDone(nick))
        return true;
    const char* copy = doneTexts_.Copy(nick);
    return copy != nullptr && done_.Push(copy);
}

// The done list for a log line. A long list ends with "...".
void OlHost::DoneList(char* out, size_t size) const
{
    out[0] = '\0';
    for (size_t i = 0; i < done_.Count() && ol::AppendLogItem(out, size, done_[i]); ++i) {
    }
    if (done_.Count() == 0)
        strncpy_s(out, size, "-", _TRUNCATE);
}

// The heap has no memory for a list or a text of the plugin. The plugin then starts nothing
// more in this process: OnMessage drops each message other than the login while the plugin is
// passive, and OnLogin keeps the plugin passive when memoryOk_ is false.
void OlHost::NoMemory(const char* what)
{
    memoryOk_ = false;
    phase_ = Phase::Passive;
    Log("out of memory (%s): the plugin goes passive", what);
}

// ---------------------------------------------------------------------------
// One active plugin in each process
// ---------------------------------------------------------------------------

// Two mods can each add the DLL line, so the server can create the plugin two times. The
// first instance is the active plugin. A later instance ignores each message, so it starts
// nothing and writes no save section. DestroyInstance of the active instance ends the hold.
// Then the first instance of the next server session is active again.
class PassiveInstance final : public ol::Controller {
public:
    void OnMessage(int, const void*) override {}
};

ol::Controller* g_active = nullptr;
unsigned g_activeFlid = 0;

}  // namespace

// ---------------------------------------------------------------------------
// DLL entry points
// ---------------------------------------------------------------------------

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(instance);
        ol::InitPaths();
        Log("attach dll=%solmissions.dll version=%s", ol::DllFolder(), OLMISSIONS_VERSION_TEXT);
    } else if (reason == DLL_PROCESS_DETACH) {
        Log("detach");
    }
    return TRUE;
}

extern "C" void* __cdecl CreateInstance(unsigned flid, const char* name, const void* parms)
{
    Log("CreateInstance flid=%u name=%s parms=%p", flid, name != nullptr ? name : "(null)", parms);
    if (g_active != nullptr) {
        PassiveInstance* passive = new (std::nothrow) PassiveInstance();
        if (passive == nullptr) {
            Log("CreateInstance: out of memory");
            return nullptr;
        }
        Log("CreateInstance flid=%u: the plugin flid=%u is active, so this instance stays passive", flid,
            g_activeFlid);
        return static_cast<ol::Controller*>(passive);
    }
    OlHost* host = new (std::nothrow) OlHost(flid, name);
    if (host == nullptr) {
        Log("CreateInstance: out of memory");
        return nullptr;
    }
    g_active = host;
    g_activeFlid = flid;
    return static_cast<ol::Controller*>(host);
}

extern "C" void __cdecl DestroyInstance(void* instance)
{
    ol::Controller* controller = static_cast<ol::Controller*>(instance);
    bool active = controller != nullptr && controller == g_active;
    Log("DestroyInstance %p%s", instance, active ? " (the active plugin, its hold ends)" : "");
    if (active) {
        g_active = nullptr;
        g_activeFlid = 0;
    }
    delete controller;
}
