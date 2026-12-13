// harness.cpp - offline test of olmissions.dll without a game boot.
//
// The harness loads the real olmissions.dll, the Common.dll of a game (INI_Reader and
// FmtStr) and msvcrt.dll (the save FILE*). A fake Server.dll forwards the game functions
// to this file, which keeps a small fake world: one player, cash, the live mission id,
// timers and fake mission scripts. The fake scripts send the messages in the order of the
// retail game (accept, success, save, load).
// Our own code, test use only.
//
// The harness never writes into the DLL folder that it gets. It copies all DLLs of that
// folder into its own test root below the folder of harness.exe and loads them from there.
//
// Usage:
//   harness.exe run <game name> <DLL folder> <olmissions.dll> <data folder>
//   harness.exe retail <game name> <DLL folder> <olmissions.dll> <data folder>
//   harness.exe script <game name> <DLL folder> <ini file>
// run:    the offline tests with the Common.dll of the DLL folder and the fake Server.dll.
// retail: the retail Server.dll of the DLL folder loads the plugin (the loader test).
// script: prints an INI file as the INI_Reader of the DLL folder reads it.
// The game name is part of the name of the test root: root-<game name>, retail-<game name>
// or script-<game name>, for example root-base or retail-hde.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cctype>
#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <string>
#include <vector>

#include "fake_table.h"
#include "game_api.h"

namespace {

// ---------------------------------------------------------------------------
// Results
// ---------------------------------------------------------------------------

int g_pass = 0;
int g_fail = 0;

void Check(bool ok, const std::string& what)
{
    printf("%s %s\n", ok ? "PASS" : "FAIL", what.c_str());
    if (ok)
        ++g_pass;
    else
        ++g_fail;
}

std::string Format(const char* format, ...)
{
    char buffer[1024];
    va_list args;
    va_start(args, format);
    _vsnprintf_s(buffer, _TRUNCATE, format, args);
    va_end(args);
    return buffer;
}

// ---------------------------------------------------------------------------
// Retail Common.dll and msvcrt.dll
// ---------------------------------------------------------------------------

// The INI_Reader members of Common.dll. The first parameter is the reader.
struct RetailIni {
    ol::MemberCall<void, void*>                          ctor;
    ol::MemberCall<void, void*>                          dtor;
    ol::MemberCall<bool, void*, const char*, bool>       open;
    ol::MemberCall<void, void*>                          close;
    ol::MemberCall<void, void*>                          reset;
    ol::MemberCall<bool, void*>                          readHeader;
    ol::MemberCall<bool, void*, const char*>             isHeader;
    ol::MemberCall<bool, void*>                          readValue;
    ol::MemberCall<bool, void*, const char*>             isValue;
    ol::MemberCall<const char*, void*, unsigned>         str;
    ol::MemberCall<int, void*, unsigned>                 num;
    ol::MemberCall<unsigned, const void*>                count;
    ol::MemberCall<const char*, void*>                   headerName;
    ol::MemberCall<const char*, void*>                   valueName;
    ol::MemberCall<int, const void*>                     lineNum;
    ol::MemberCall<void, const void*, ol::ReaderState&>  getState;
    ol::MemberCall<void, void*, const ol::ReaderState&>  setState;
};

struct Crt {
    void* (__cdecl* fopen)(const char*, const char*);
    int   (__cdecl* fputs)(const char*, void*);
    int   (__cdecl* fclose)(void*);
};

RetailIni g_ini = {};
Crt g_crt = {};

// gameDir: the copies of the game DLLs in the test root, with a trailing backslash.
bool LoadRetail(const std::string& gameDir)
{
    std::string commonPath = gameDir + "Common.dll";
    HMODULE common = LoadLibraryExA(commonPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    if (common == nullptr) {
        printf("FAIL cannot load %s (error %lu)\n", commonPath.c_str(), GetLastError());
        return false;
    }
    struct Name { const char* name; void** slot; } names[] = {
        {"??0INI_Reader@@QAE@XZ", reinterpret_cast<void**>(&g_ini.ctor)},
        {"??1INI_Reader@@QAE@XZ", reinterpret_cast<void**>(&g_ini.dtor)},
        {"?open@INI_Reader@@QAE_NPBD_N@Z", reinterpret_cast<void**>(&g_ini.open)},
        {"?close@INI_Reader@@QAEXXZ", reinterpret_cast<void**>(&g_ini.close)},
        {"?reset@INI_Reader@@QAEXXZ", reinterpret_cast<void**>(&g_ini.reset)},
        {"?read_header@INI_Reader@@QAE_NXZ", reinterpret_cast<void**>(&g_ini.readHeader)},
        {"?is_header@INI_Reader@@QAE_NPBD@Z", reinterpret_cast<void**>(&g_ini.isHeader)},
        {"?read_value@INI_Reader@@QAE_NXZ", reinterpret_cast<void**>(&g_ini.readValue)},
        {"?is_value@INI_Reader@@QAE_NPBD@Z", reinterpret_cast<void**>(&g_ini.isValue)},
        {"?get_value_string@INI_Reader@@QAEPBDI@Z", reinterpret_cast<void**>(&g_ini.str)},
        {"?get_value_int@INI_Reader@@QAEHI@Z", reinterpret_cast<void**>(&g_ini.num)},
        {"?get_num_parameters@INI_Reader@@QBEIXZ", reinterpret_cast<void**>(&g_ini.count)},
        {"?get_header_ptr@INI_Reader@@QAEPBDXZ", reinterpret_cast<void**>(&g_ini.headerName)},
        {"?get_name_ptr@INI_Reader@@QAEPBDXZ", reinterpret_cast<void**>(&g_ini.valueName)},
        {"?get_line_num@INI_Reader@@QBEHXZ", reinterpret_cast<void**>(&g_ini.lineNum)},
        {"?get_state@INI_Reader@@QBEXAAUState@1@@Z", reinterpret_cast<void**>(&g_ini.getState)},
        {"?set_state@INI_Reader@@QAEXABUState@1@@Z", reinterpret_cast<void**>(&g_ini.setState)},
    };
    for (const Name& name : names) {
        *name.slot = reinterpret_cast<void*>(GetProcAddress(common, name.name));
        if (*name.slot == nullptr) {
            printf("FAIL Common.dll has no %s\n", name.name);
            return false;
        }
    }
    HMODULE msvcrt = LoadLibraryA("msvcrt.dll");
    g_crt.fopen = reinterpret_cast<void* (__cdecl*)(const char*, const char*)>(GetProcAddress(msvcrt, "fopen"));
    g_crt.fputs = reinterpret_cast<int (__cdecl*)(const char*, void*)>(GetProcAddress(msvcrt, "fputs"));
    g_crt.fclose = reinterpret_cast<int (__cdecl*)(void*)>(GetProcAddress(msvcrt, "fclose"));
    return g_crt.fopen != nullptr && g_crt.fputs != nullptr && g_crt.fclose != nullptr;
}

// The retail INI_Reader object is at least 0x1565 bytes. Give it 0x2000.
void* OpenReader(const std::string& path)
{
    void* reader = calloc(1, 0x2000);
    g_ini.ctor(reader);
    if (!g_ini.open(reader, path.c_str(), false)) {
        printf("FAIL INI_Reader::open %s\n", path.c_str());
    }
    return reader;
}

void CloseReader(void* reader)
{
    g_ini.close(reader);
    g_ini.dtor(reader);
    free(reader);
}

// ---------------------------------------------------------------------------
// The fake world
// ---------------------------------------------------------------------------

const unsigned PluginFlid = 100;
const unsigned Player = 1;
const unsigned BaseManhattan = 0x1001;
const unsigned BaseOther = 0x1002;
const unsigned SystemLi01 = 0x2001;
const unsigned SystemOther = 0x2002;
const unsigned long OfferHandle = 77;

struct FakeScript {
    unsigned    player;
    void*       events;
    std::string script;
    int         prio;
    bool        started;
    bool        destroyed;
    bool        joins;
    int         loadedAccepted;
    unsigned    loadedTrigger;
};

std::map<unsigned, FakeScript> g_scripts;
unsigned g_nextFlid = 200;
void* g_host = nullptr;
bool g_single = true;
int g_cash = 500;
float g_assets = 13350.0f;
unsigned g_msn = 0;
unsigned g_system = SystemLi01;
int g_rankMoney = 0;
bool g_scriptsJoin = true;

struct PendingTimer { unsigned flid; ol::TimerData data; float seconds; };
std::vector<PendingTimer> g_timers;
std::vector<std::string> g_calls;
unsigned char g_lastOffer[0x60] = {};

void Record(const std::string& call)
{
    g_calls.push_back(call);
}

int CallIndex(const std::string& text)
{
    for (size_t i = 0; i < g_calls.size(); ++i) {
        if (g_calls[i].find(text) != std::string::npos)
            return static_cast<int>(i);
    }
    return -1;
}

bool HasCall(const std::string& text)
{
    return CallIndex(text) >= 0;
}

// Server.dll calls vtable slot 0 of a controller: a member call (this, msg, data).
void HostMessage(int msg, const void* data)
{
    if (g_host == nullptr)
        return;
    using Slot0 = ol::MemberCall<void, void*, int, const void*>;
    Slot0 handler = (*reinterpret_cast<Slot0* const*>(g_host))[0];
    handler(g_host, msg, data);
}

// A mission script calls vtable slot 0 of its events object: a member call (this, kind, chapter, flid).
void ScriptEvent(void* events, unsigned kind, unsigned chapter, unsigned flid)
{
    using Slot0 = ol::MemberCall<void, void*, unsigned, unsigned, unsigned>;
    Slot0 handler = (*reinterpret_cast<Slot0* const*>(events))[0];
    handler(events, kind, chapter, flid);
}

// In this fake world the plugin is the only other controller of a broadcast.
void Broadcast(int msg, const void* data)
{
    HostMessage(msg, data);
}

// Content sends PlayerMissionChanged first and updates the server copy after it.
void JoinMission(unsigned flid, const FakeScript& script)
{
    unsigned message[2] = {flid, script.player};
    Broadcast(ol::MsgMissionChanged, message);
    g_msn = flid;
}

void LeaveMission(const FakeScript& script)
{
    unsigned message[2] = {0, script.player};
    Broadcast(ol::MsgMissionChanged, message);
    g_msn = 0;
}

// The fake script reads its own block as a retail script does: from the start of the
// reader to the first [BStoryMissionDone]. It saves and restores the reader state.
void ScriptLoad(unsigned flid, FakeScript& script, void* reader)
{
    ol::ReaderState state;
    g_ini.getState(reader, state);
    g_ini.reset(reader);
    script.loadedAccepted = -1;
    script.loadedTrigger = 0;
    while (g_ini.readHeader(reader)) {
        if (g_ini.isHeader(reader, "BStoryMissionDone"))
            break;
        if (g_ini.isHeader(reader, "MissionState")) {
            while (g_ini.readValue(reader)) {
                if (g_ini.isValue(reader, "mission_accepted"))
                    script.loadedAccepted = g_ini.num(reader, 0);
            }
        } else if (g_ini.isHeader(reader, "TriggerSave")) {
            while (g_ini.readValue(reader)) {
                if (g_ini.isValue(reader, "trigger"))
                    script.loadedTrigger = static_cast<unsigned>(g_ini.num(reader, 0));
            }
        }
    }
    g_ini.setState(reader, state);
    Record(Format("script %u load accepted=%d trigger=%u", flid, script.loadedAccepted, script.loadedTrigger));
    if (script.loadedAccepted == 1) {
        ScriptEvent(script.events, ol::EventAccepted, 0, flid);
        JoinMission(flid, script);
    }
}

unsigned __cdecl FakeCreate(const char* dll, const char* name, const void* parms, int prio)
{
    const unsigned char* bytes = static_cast<const unsigned char*>(parms);
    FakeScript script = {};
    script.player = *reinterpret_cast<const unsigned*>(bytes + 4);
    script.events = *reinterpret_cast<void* const*>(bytes + 8);
    script.script = reinterpret_cast<const char*>(bytes + 0xC);
    script.prio = prio;
    script.joins = g_scriptsJoin;
    unsigned flid = g_nextFlid++;
    g_scripts[flid] = script;
    const char* eventsAt = script.events == static_cast<char*>(g_host) + 4 ? "host+4" : "OTHER";
    Record(Format("create dll=%s name=%s prio=%d player=%u events=%s script=%s -> %u", dll, name, prio,
                  script.player, eventsAt, script.script.c_str(), flid));
    return flid;
}

void __cdecl FakeDestroy(unsigned flid)
{
    Record(Format("destroy %u", flid));
    auto found = g_scripts.find(flid);
    if (found == g_scripts.end() || found->second.destroyed)
        return;
    found->second.destroyed = true;
    unsigned copy = flid;
    Broadcast(ol::MsgDestroyed, &copy);
}

int __cdecl FakeSend(const unsigned& flid, int msg, const void* data)
{
    Record(Format("send %u 0x%x", flid, msg));
    if ((flid & ol::IdMask) == 0) {
        Broadcast(msg, data);
        return 0;
    }
    if (flid == PluginFlid) {
        HostMessage(msg, data);
        return 0;
    }
    auto found = g_scripts.find(flid);
    if (found == g_scripts.end())
        return -2;
    FakeScript& script = found->second;
    if (script.destroyed)
        return 0;
    if (msg == ol::MsgMissionStart) {
        script.started = true;
    } else if (msg == ol::MsgOfferResponse) {
        const ol::OfferResponse& response = *static_cast<const ol::OfferResponse*>(data);
        Record(Format("script %u response offer=%u kind=%u accepted=%u player=%u started=%d", flid,
                      response.offerId, response.kind, response.accepted, response.player, script.started ? 1 : 0));
        if (response.accepted && response.player == script.player && response.offerId == flid) {
            ScriptEvent(script.events, ol::EventAccepted, 0, flid);
            if (script.joins)
                JoinMission(flid, script);
        }
    } else if (msg == ol::MsgPlayerLoad) {
        const ol::LoadData& load = *static_cast<const ol::LoadData*>(data);
        ScriptLoad(flid, script, load.reader);
    }
    return 0;
}

int __cdecl FakeSetTimer(const unsigned& flid, const void* data, float seconds)
{
    const ol::TimerData& timer = *static_cast<const ol::TimerData*>(data);
    Record(Format("timer flid=%u code=%u arg=%u seconds=%.1f", flid, timer.code, timer.arg, seconds));
    g_timers.push_back({flid, timer, seconds});
    return 0;
}

bool __cdecl FakeSinglePlayer() { return g_single; }

int __cdecl FakeGetBaseId(unsigned& id, const char* nickname)
{
    id = _stricmp(nickname, "Li01_01_Base") == 0 ? BaseManhattan : 0;
    return 0;
}

int __cdecl FakeGetSystemId(unsigned& id, const char* nickname)
{
    id = _stricmp(nickname, "Li01") == 0 ? SystemLi01 : 0;
    return 0;
}

int __cdecl FakeGetSystem(const unsigned&, unsigned& system) { system = g_system; return 0; }
int __cdecl FakeGetMsnId(unsigned, unsigned& mission) { mission = g_msn; return 0; }
int __cdecl FakeInspectCash(const unsigned&, int& cash) { cash = g_cash; return 0; }
int __cdecl FakeGetAssetValue(const unsigned&, float& value) { value = g_assets; return 0; }
int __cdecl FakeGetRankMoney(const unsigned&, int& money) { money = g_rankMoney; return 0; }

unsigned TextId(const unsigned char* fmtText)
{
    return *reinterpret_cast<const unsigned*>(fmtText + 4);
}

unsigned long __cdecl FakeOfferCreate(const void* desc)
{
    memcpy(g_lastOffer, desc, sizeof(g_lastOffer));
    const unsigned* words = static_cast<const unsigned*>(desc);
    const unsigned char* bytes = static_cast<const unsigned char*>(desc);
    Record(Format("offer create base=%u id=0x%08X kind=%u icon=%u title=%u summary=%u briefing=%u reward=%u filter=%u",
                  words[0], words[1], words[2], words[3], TextId(bytes + 0x10), TextId(bytes + 0x28),
                  TextId(bytes + 0x40), words[0x58 / 4], words[0x5C / 4]));
    return OfferHandle;
}

void __cdecl FakeOfferDestroy(unsigned long* handle)
{
    Record(Format("offer destroy %lu", *handle));
    *handle = 0xFFFFFFFFul;
}

void __cdecl FakeOfferAnswer(unsigned long handle, bool accepted, const void* reason, unsigned player)
{
    Record(Format("offer answer handle=%lu accepted=%d reason=%u player=%u", handle, accepted ? 1 : 0,
                  TextId(static_cast<const unsigned char*>(reason)), player));
}

// Timer expiry: a targeted message to the controller that set the timer, outside any broadcast.
void FireTimers()
{
    std::vector<PendingTimer> due;
    due.swap(g_timers);
    for (const PendingTimer& timer : due) {
        if (timer.flid == PluginFlid)
            HostMessage(ol::MsgTimer, &timer.data);
    }
}

// Retail order at SUCCEED: reward (worth message), leave the mission (message, then the
// server copy), event 3, then the controller destroys itself (destroyed message).
bool KnownScript(unsigned flid)
{
    auto found = g_scripts.find(flid);
    bool ok = found != g_scripts.end() && found->second.events != nullptr && !found->second.destroyed;
    if (!ok)
        Check(false, Format("script %u exists (test cannot go on)", flid));
    return ok;
}

void ScriptSucceed(unsigned flid, int reward)
{
    if (!KnownScript(flid))
        return;
    FakeScript& script = g_scripts[flid];
    g_cash += reward;
    unsigned player = script.player;
    Broadcast(ol::MsgWorthChanged, &player);
    LeaveMission(script);
    ScriptEvent(script.events, ol::EventSucceeded, 0, flid);
    FakeDestroy(flid);
}

void ScriptFail(unsigned flid)
{
    if (!KnownScript(flid))
        return;
    FakeScript& script = g_scripts[flid];
    LeaveMission(script);
    FakeDestroy(flid);
}

// ---------------------------------------------------------------------------
// The plugin and its log
// ---------------------------------------------------------------------------

std::string g_pluginPath;   // root\DLLS\BIN\olmissions.dll
std::string g_binDir;       // root\DLLS\BIN\ (with backslash)
std::string g_saveDir;      // root\saves\ (with backslash)
HMODULE g_plugin = nullptr;
size_t g_logMark = 0;

std::string ReadFileText(const std::string& path)
{
    std::string text;
    FILE* file = nullptr;
    if (fopen_s(&file, path.c_str(), "rb") != 0 || file == nullptr)
        return text;
    char buffer[4096];
    size_t n;
    while ((n = fread(buffer, 1, sizeof(buffer), file)) > 0) {
        for (size_t i = 0; i < n; ++i) {
            if (buffer[i] != '\r')   // text mode writes CR LF; compare with LF only
                text.push_back(buffer[i]);
        }
    }
    fclose(file);
    return text;
}

std::string NewLog()
{
    std::string text = ReadFileText(g_binDir + "olmissions.log");
    std::string fresh = g_logMark <= text.size() ? text.substr(g_logMark) : text;
    g_logMark = text.size();
    return fresh;
}

bool Has(const std::string& text, const std::string& part)
{
    return text.find(part) != std::string::npos;
}

void ResetWorld()
{
    g_scripts.clear();
    g_timers.clear();
    g_calls.clear();
    g_single = true;
    g_cash = 500;
    g_assets = 13350.0f;
    g_msn = 0;
    g_system = SystemLi01;
    g_rankMoney = 0;
    g_scriptsJoin = true;
}

bool StartSession(const char* listName)
{
    ResetWorld();
    g_plugin = LoadLibraryA(g_pluginPath.c_str());
    if (g_plugin == nullptr) {
        Check(false, Format("LoadLibrary %s (error %lu)", g_pluginPath.c_str(), GetLastError()));
        return false;
    }
    typedef void* (__cdecl* CreateFn)(unsigned, const char*, const void*);
    CreateFn create = reinterpret_cast<CreateFn>(GetProcAddress(g_plugin, "CreateInstance"));
    if (create == nullptr) {
        Check(false, "GetProcAddress CreateInstance");
        return false;
    }
    g_host = create(PluginFlid, listName, nullptr);
    return g_host != nullptr;
}

void EndSession()
{
    typedef void (__cdecl* DestroyFn)(void*);
    DestroyFn destroy = reinterpret_cast<DestroyFn>(GetProcAddress(g_plugin, "DestroyInstance"));
    destroy(g_host);
    g_host = nullptr;
    FreeLibrary(g_plugin);
    g_plugin = nullptr;
}

void Login()
{
    unsigned player = Player;
    HostMessage(ol::MsgPlayerLogin, &player);
}

// Writes a save the way the server does: the server's own [Player] data, then the
// PlayerSave broadcast (Story first, then the plugin, then the plugin's LOWEST script).
std::string WriteSave(const char* name, const char* storyBlock, const char* scriptBlock)
{
    std::string path = g_saveDir + name;
    void* file = g_crt.fopen(path.c_str(), "w+t");
    // Restart.fl has a plain-text description, every other save has hex text.
    g_crt.fputs(strcmp(name, "restart.fl") == 0 ? "[Player]\nDescription = NewPlayer\nmoney = 500\n\n"
                                                : "[Player]\ndescription = 004F004C\nmoney = 500\nbase = Li01_01_Base\n\n",
                file);
    g_crt.fputs(storyBlock, file);
    ol::SaveData save = {Player, file};
    HostMessage(ol::MsgPlayerSave, &save);
    if (scriptBlock != nullptr)
        g_crt.fputs(scriptBlock, file);
    g_crt.fputs("[Time]\nseconds = 100\n", file);
    g_crt.fclose(file);
    return path;
}

// Opens the save with the retail INI_Reader and broadcasts PlayerLoad, as the server does.
void LoadSave(const std::string& path, const char* label)
{
    void* reader = OpenReader(path);
    g_ini.readHeader(reader);   // the reader is not at the start when the broadcast comes
    int lineBefore = g_ini.lineNum(reader);
    std::string headerBefore = g_ini.headerName(reader);
    ol::LoadData load = {Player, reader};
    HostMessage(ol::MsgPlayerLoad, &load);
    int lineAfter = g_ini.lineNum(reader);
    std::string headerAfter = g_ini.headerName(reader);
    Check(lineBefore == lineAfter && headerBefore == headerAfter,
          Format("%s: reader position restored after the load (line %d -> %d, [%s] -> [%s])", label, lineBefore,
                 lineAfter, headerBefore.c_str(), headerAfter.c_str()));
    CloseReader(reader);
}

void Launch(unsigned base)
{
    ol::LaunchData launch = {Player, base};
    HostMessage(ol::MsgPlayerLaunch, &launch);
}

const char* StoryNewGame = "[StoryInfo]\nship_bought = false\nMission = Mission_01a\nMissionNum = 1\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* StoryFree = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 42\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* StoryGate5 = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 5\ndelta_worth = 15850.000000\ndebug = 0\n\n";
const char* StoryGate5Open = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 5\ndelta_worth = 10000.000000\ndebug = 0\n\n";
const char* StoryMission02 = "[StoryInfo]\nship_bought = true\nMission = Mission_02\nMissionNum = 7\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* ScriptBlockKeySave =
    "[MissionState]\nmission_accepted = 1\natt_clamp = true\ntradelane_attacks = false\nscan_clamp = true\n"
    "gcs_clamp = false\nhostile_clamp = true\nrandom_pop = true\nmsn_offer = 22220\nmsn_title = 22200\n"
    "\n[TriggerSave]\ntrigger = 3412339617\n[BStoryMissionDone]\n\n";

// A save made in a running plugin mission, written by the plugin itself.
std::string MakeFreeTimeSaveWithRunning(const char* name)
{
    // The plugin must be in the running phase when this is called.
    return WriteSave(name, StoryFree, ScriptBlockKeySave);
}

// Starts olt01 by a launch from Manhattan in free time. Returns the script id or 0.
unsigned StartByLaunch(const char* label)
{
    Launch(BaseManhattan);
    FireTimers();
    int create = CallIndex("create dll=Content.dll name=GenericMission");
    if (create < 0) {
        Check(false, Format("%s: script created", label));
        return 0;
    }
    return g_nextFlid - 1;
}

// ---------------------------------------------------------------------------
// Scenarios
// ---------------------------------------------------------------------------

void TestNewGame()
{
    printf("\n== new game: the plugin stays idle, so the story stays safe\n");
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "attach dll="), "DllMain logs attach");
    Check(Has(log, "CreateInstance flid=100 name=olmissions.ini parms=00000000"), "CreateInstance gets flid, name, NULL parms");
    Check(Has(log, "list olt01 start=launch base=Li01_01_Base system=Li01 delay=3.0 script=missions\\olplugin\\olt01.ini file=found"),
          "mission list read, script file found under DATA");
    Check(Has(log, "create flid=100 name=olmissions.ini missions=1 (olt01) api=ok"), "all game functions found (api=ok)");
    Login();
    log = NewLog();
    Check(Has(log, Format("ids olt01 base=Li01_01_Base:%u system=Li01:%u", BaseManhattan, SystemLi01)), "base and system ids resolved at login");
    Check(Has(log, "login player=1 phase=idle"), "login logged");

    std::string save = WriteSave("restart.fl", StoryNewGame, nullptr);
    LoadSave(save, "new game");
    log = NewLog();
    Check(Has(log, "load player=1 story(mission=Mission_01a line=1 num=1 delta=-1.0)"), "load reads [StoryInfo] Mission_01a");
    Check(Has(log, "save='NewPlayer'"), "load logs the plain-text save name of Restart.fl");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "launch base=Li01_01_Base -> olt01 gates=story_mission (no start)"),
          "launch in a story mission: gate story_mission, no start");
    Check(!HasCall("timer "), "no timer set");
    Check(!HasCall("create "), "no script created");
    std::string saved = ReadFileText(WriteSave("newgame2.fl", StoryNewGame, nullptr));
    Check(Has(saved, "[OLMissions]\nversion = 1\n\n[Time]") || Has(saved, "[OLMissions]\r\nversion = 1\r\n\r\n[Time]"),
          "save writes an empty [OLMissions] section through the msvcrt FILE*");
    EndSession();
    log = NewLog();
    Check(Has(log, "DestroyInstance") && Has(log, "detach"), "DestroyInstance and detach logged");
}

void TestStartAndSuccess()
{
    printf("\n== free time: launch start, accept, success and pay\n");
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("f42.fl", StoryFree, nullptr), "F42");
    Check(Has(NewLog(), "save='OL'"), "load logs the save name decoded from the hex [Player] description");
    Launch(BaseOther);
    std::string log = NewLog();
    Check(Has(log, Format("launch base=%u phase=idle: no list entry", BaseOther)), "launch from another base: no start");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "launch base=Li01_01_Base -> olt01 gates=ok timer=3.0"), "launch from Manhattan: gates ok, timer 3 s");
    Check(HasCall("timer flid=100 code=1 arg=0 seconds=3.0"), "SetTimer(own flid, {1, 0}, 3.0)");
    Check(!HasCall("create "), "no script before the timer");
    FireTimers();
    unsigned flid = g_nextFlid - 1;
    int create = CallIndex(Format("create dll=Content.dll name=GenericMission prio=4 player=1 events=host+4 script=missions\\olplugin\\olt01.ini -> %u", flid));
    int start = CallIndex(Format("send %u 0x1000", flid));
    int accept = CallIndex(Format("send %u 0x2c", flid));
    Check(create >= 0, "timer: Create(Content.dll, GenericMission, parms, LOWEST), events object = host+4");
    Check(create < start && start < accept, "order: Create, then MissionStart, then MissionResponse");
    Check(HasCall(Format("script %u response offer=%u kind=0 accepted=1 player=1 started=1", flid, flid)),
          "MissionResponse carries offer id = script id, accepted = 1, player");
    log = NewLog();
    Check(Has(log, Format("event kind=1 chapter=0 flid=%u ours=%u (accepted)", flid, flid)), "event 1 (accepted) reaches the plugin");
    Check(Has(log, Format("start olt01 flid=%u script=missions\\olplugin\\olt01.ini msn=%u cash=500", flid, flid)),
          "start logged, live mission = script");
    Check(g_msn == flid, "player's live mission is the script");

    std::string saved = ReadFileText(WriteSave("running.fl", StoryFree, ScriptBlockKeySave));
    Check(Has(saved, "[OLMissions]\nversion = 1\nrunning = olt01\nscript = missions\\olplugin\\olt01.ini\n"),
          "save during the mission: running and script lines");
    size_t story = saved.find("[StoryInfo]"), plugin = saved.find("[OLMissions]"), state = saved.find("[MissionState]");
    Check(story < plugin && plugin < state, "file order: [StoryInfo], [OLMissions], [MissionState]");

    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "plugin mission olt01 is running (no start)"), "second launch during the mission: no second start");

    ScriptSucceed(flid, 5000);
    log = NewLog();
    Check(Has(log, Format("event kind=3 chapter=0 flid=%u ours=%u (succeeded)", flid, flid)), "event 3 (succeeded) reaches the plugin");
    Check(Has(log, "success olt01 cash 500 -> 5500"), "pay seen: cash 500 -> 5500");
    Check(Has(log, Format("destroyed flid=%u nick=olt01 ended=success", flid)), "script end logged as success");
    Check(!Has(log, "story starts"), "free time (MissionNum 42): no story start");
    saved = ReadFileText(WriteSave("after.fl", StoryFree, nullptr));
    Check(Has(saved, "[OLMissions]\nversion = 1\ndone = olt01\n\n"), "save after success: done = olt01, no running line");
    g_calls.clear();
    Launch(BaseManhattan);
    Check(!HasCall("timer "), "a done mission does not start again");
    EndSession();
    NewLog();
}

void TestSaveLoad()
{
    printf("\n== save and load of a running mission\n");
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("f42b.fl", StoryFree, nullptr), "F42");
    unsigned first = StartByLaunch("first run");
    std::string path = MakeFreeTimeSaveWithRunning("keysave.fl");
    EndSession();   // Load Game ends the server session
    NewLog();

    if (!StartSession("olmissions.ini"))
        return Check(false, "second session start");
    Login();
    g_cash = 777;
    LoadSave(path, "reload");
    std::string log = NewLog();
    unsigned flid = g_nextFlid - 1;
    Check(Has(log, "load player=1 story(mission=No_Mission line=0 num=42 delta=-1.0)") && Has(log, "running=olt01"),
          "load reads [StoryInfo] and [OLMissions] running=olt01");
    int create = CallIndex(Format("create dll=Content.dll name=GenericMission prio=4 player=1 events=host+4 script=missions\\olplugin\\olt01.ini -> %u", flid));
    int load = CallIndex(Format("send %u 0x5", flid));
    int start = CallIndex(Format("send %u 0x1000", flid));
    Check(create >= 0 && first != flid, "load: a new script is created from the saved path (new id)");
    Check(create < load && load < start, "order: Create, then PlayerLoad, then MissionStart");
    Check(HasCall(Format("script %u load accepted=1 trigger=3412339617", flid)),
          "the script gets the retail reader and finds its own [MissionState] and [TriggerSave]");
    Check(Has(log, Format("event kind=1 chapter=0 flid=%u ours=%u (rejoined)", flid, flid)), "event 1 (rejoined) reaches the plugin");
    Check(Has(log, Format("start (reload) olt01 flid=%u script=missions\\olplugin\\olt01.ini msn=%u rejoin=yes", flid, flid)),
          "reload logged, the script is the live mission again");
    ScriptSucceed(flid, 5000);
    log = NewLog();
    Check(Has(log, "success olt01 cash 777 -> 5777"), "the mission pays after the load");
    Check(Has(log, Format("destroyed flid=%u nick=olt01 ended=success", flid)), "the mission ends with success after the load");
    EndSession();
    NewLog();
}

void TestStoryHandOff()
{
    printf("\n== story gate 5: the story continues after the plugin mission\n");
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    g_rankMoney = 15850;   // what Story sets from delta_worth before the plugin runs
    LoadSave(WriteSave("f5.fl", StoryGate5, nullptr), "F5");
    std::string log = NewLog();
    Check(Has(log, "story(mission=No_Mission line=0 num=5 delta=15850.0) rankmoney=15850 story_first=yes worth=13850.0"),
          "load reads gate 5, worth below delta_worth");
    unsigned flid = StartByLaunch("F5");
    log = NewLog();
    Check(Has(log, "gates=ok"), "worth below the gate: the plugin may start");
    ScriptSucceed(flid, 5000);
    log = NewLog();
    size_t success = log.find("event kind=3"), story = log.find("story starts a mission at gate 5 (mission");
    Check(story != std::string::npos, "after the pay, the plugin sees that Story starts Mission_02 (gate 5)");
    Check(story != std::string::npos && success != std::string::npos && story < success,
          "Story's start comes at the leave message, before event 3 (retail order)");
    g_calls.clear();
    EndSession();
    NewLog();

    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("f5open.fl", StoryGate5Open, nullptr), "F5 open");
    NewLog();
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "gates=story_next (no start)"), "worth above the gate: gate story_next, the plugin does not start");
    EndSession();
    NewLog();
}

void TestGatesAndEdges()
{
    printf("\n== gates and edge cases\n");
    // live_mission: another live mission.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("live.fl", StoryFree, nullptr), "live_mission");
    g_msn = 999;
    NewLog();
    Launch(BaseManhattan);
    Check(Has(NewLog(), "gates=live_mission (no start)"), "a live random mission: gate live_mission");
    g_msn = 0;

    // The player leaves the system before the timer.
    Launch(BaseManhattan);
    g_system = SystemOther;
    FireTimers();
    std::string log = NewLog();
    Check(Has(log, "timer olt01 gates=system") && !HasCall("create "), "player not in Li01 at the timer: no start");
    g_system = SystemLi01;
    g_calls.clear();
    unsigned flid = StartByLaunch("after system check");
    Check(flid != 0, "the next launch starts the mission");

    // A failed mission can start again.
    ScriptFail(flid);
    log = NewLog();
    Check(Has(log, "ended=fail or abort"), "fail logged");
    g_calls.clear();
    Launch(BaseManhattan);
    Check(HasCall("timer flid=100"), "after a fail the mission can start again");
    FireTimers();
    flid = g_nextFlid - 1;

    // Same server, second load (New Game after quit to menu).
    LoadSave(WriteSave("restart2.fl", StoryNewGame, nullptr), "same-server reload");
    log = NewLog();
    Check(HasCall(Format("destroy %u", flid)), "same-server load destroys the old script");
    Check(Has(log, "load: same server, destroy old script") && Has(log, "story(mission=Mission_01a"),
          "then the plugin reads the new save");
    EndSession();
    NewLog();

    // The accept does not make the script the live mission.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("nojoin.fl", StoryFree, nullptr), "no join");
    g_scriptsJoin = false;
    flid = StartByLaunch("no join");
    log = NewLog();
    Check(Has(log, "accept FAILED") && HasCall(Format("destroy %u", flid)), "no join after the accept: the plugin destroys the script");
    EndSession();
    NewLog();

    // A save with a running plugin mission and a story mission line.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    std::string conflict = g_saveDir + "conflict.fl";
    {
        void* file = g_crt.fopen(conflict.c_str(), "w+t");
        g_crt.fputs("[Player]\nmoney = 500\n\n", file);
        g_crt.fputs(StoryMission02, file);
        g_crt.fputs("[OLMissions]\nversion = 1\nrunning = olt01\nscript = missions\\olplugin\\olt01.ini\n\n", file);
        g_crt.fclose(file);
    }
    LoadSave(conflict, "conflict");
    log = NewLog();
    Check(Has(log, "load conflict: running=olt01 but story mission Mission_02 exists") && !HasCall("create "),
          "running plugin mission and a story mission in one save: the plugin drops its own");
    EndSession();
    NewLog();

    // Multiplayer.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    g_single = false;
    Login();
    log = NewLog();
    Check(Has(log, "multiplayer, plugin stays passive"), "multiplayer: passive");
    Launch(BaseManhattan);
    Check(!HasCall("timer "), "multiplayer: no start");
    EndSession();
    NewLog();
}

void TestJobBoard()
{
    printf("\n== job-board offer\n");
    if (!StartSession("olmissions-jobboard.ini"))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "create flid=100 name=olmissions-jobboard.ini missions=1 (olt01) api=ok"), "the 2nd DLL value selects the list file");
    Login();
    LoadSave(WriteSave("jb.fl", StoryFree, nullptr), "job board");
    NewLog();
    Launch(BaseManhattan);
    Check(!HasCall("timer "), "a job-board entry does not start at launch");
    ol::BaseData enter = {BaseManhattan, Player};
    HostMessage(ol::MsgBaseEnter, &enter);
    log = NewLog();
    Check(HasCall(Format("offer create base=%u id=0x80000001 kind=3 icon=1 title=22200 summary=22220 briefing=22220 reward=5000 filter=1", BaseManhattan)),
          "BaseEnter: offer description built with the retail FmtStr (ids 22200, 22220), kind 3, filter = player");
    Check(Has(log, "offer create olt01"), "offer logged");

    // Refusal while another mission is live.
    g_msn = 999;
    ol::OfferResponse response = {0x80000001u, 3, 1, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &response);
    Check(HasCall("offer answer handle=77 accepted=0 reason=1840 player=1"), "accept with a live mission: refused with text 0x730");
    g_msn = 0;

    // Accept.
    g_calls.clear();
    HostMessage(ol::MsgOfferResponse, &response);
    int answer = CallIndex("offer answer handle=77 accepted=1 reason=0 player=1");
    int destroy = CallIndex("offer destroy 77");
    int timer = CallIndex("timer flid=100 code=1 arg=0 seconds=0.0");
    Check(answer >= 0 && answer < destroy && destroy < timer, "accept: answer yes, destroy the offer, timer 0");
    FireTimers();
    unsigned flid = g_nextFlid - 1;
    log = NewLog();
    Check(Has(log, Format("start olt01 flid=%u", flid)), "the timer starts the script");
    ol::BaseData exitBase = {BaseManhattan, Player};
    g_calls.clear();
    HostMessage(ol::MsgBaseExit, &exitBase);
    Check(!HasCall("offer destroy"), "no second destroy of the closed offer");
    ScriptSucceed(flid, 5000);
    EndSession();
    NewLog();

    // BaseExit closes an open offer.
    if (!StartSession("olmissions-jobboard.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("jb2.fl", StoryFree, nullptr), "job board 2");
    HostMessage(ol::MsgBaseEnter, &enter);
    g_calls.clear();
    HostMessage(ol::MsgBaseExit, &exitBase);
    Check(HasCall("offer destroy 77"), "BaseExit destroys the open offer");
    EndSession();
    NewLog();
}

// A unique nickname of 31 characters, the longest that the plugin keeps.
std::string LongNick(int i)
{
    return Format("olx_long_nickname_%02d_abcdefghij", i);
}

void WriteTextFile(const std::string& path, const std::string& text)
{
    FILE* file = nullptr;
    if (fopen_s(&file, path.c_str(), "wb") != 0 || file == nullptr) {
        Check(false, Format("write %s", path.c_str()));
        return;
    }
    fwrite(text.data(), 1, text.size(), file);
    fclose(file);
}

std::string ListEntryText(const std::string& nick, const std::string& script)
{
    return "[" + nick + "]\nscript = " + script + "\nstart = launch\nbase = Li01_01_Base\n\n";
}

// A save with the given [OLMissions] body after the free-time story block.
std::string WriteOlSave(const char* name, const std::string& olMissions)
{
    std::string path = g_saveDir + name;
    void* file = g_crt.fopen(path.c_str(), "w+t");
    g_crt.fputs("[Player]\ndescription = 004F004C\nmoney = 500\nbase = Li01_01_Base\n\n", file);
    g_crt.fputs(StoryFree, file);
    g_crt.fputs(("[OLMissions]\nversion = 1\n" + olMissions + "\n").c_str(), file);
    g_crt.fputs("[Time]\nseconds = 100\n", file);
    g_crt.fclose(file);
    return path;
}

size_t CountOf(const std::string& text, const std::string& part)
{
    size_t count = 0;
    for (size_t at = text.find(part); at != std::string::npos; at = text.find(part, at + part.size()))
        ++count;
    return count;
}

// The plugin process must survive full lists of long nicknames: a CRT invalid-parameter
// error ends the process, so the checks after each step only run when the step was safe.
void TestLimits()
{
    printf("\n== limits: full lists, long nicknames, bad script paths\n");
    const std::string goodScript = "missions\\olplugin\\olt01.ini";
    const std::string longScript = "missions\\olplugin\\" + std::string(38, 'x') + ".ini";   // 60 characters
    std::string list;
    for (int i = 0; i < 30; ++i)
        list += ListEntryText(LongNick(i), goodScript);
    list += ListEntryText("olx_toolong", longScript);
    list += ListEntryText("olx_missing", "missions\\olplugin\\missing.ini");
    list += ListEntryText("olx_folder", "missions\\olplugin");
    list += ListEntryText(LongNick(30), goodScript);
    list += ListEntryText(LongNick(31), goodScript);
    list += ListEntryText("olx_over_max", goodScript);
    WriteTextFile(g_binDir + "olmissions-limits.ini", list);

    if (!StartSession("olmissions-limits.ini"))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list skip olx_toolong: script path has more than 59 characters"),
          "list: a script path of 60 characters is skipped");
    Check(Has(log, "list skip olx_missing: script file not found"), "list: a missing script file is skipped");
    Check(Has(log, "list skip olx_folder: script file not found"), "list: a folder instead of a file is skipped");
    Check(!Has(log, "list olx_over_max "), "list: entries after 32 good ones are not read");
    size_t create = log.find("create flid=100 name=olmissions-limits.ini missions=32 (olx_long_nickname_00_abcdefghij,");
    size_t end = log.find(",...) api=ok", create == std::string::npos ? 0 : create);
    Check(create != std::string::npos && end != std::string::npos,
          "create: 32 entries with 31-character nicknames, the logged list ends with '...' (no CRT stop)");
    EndSession();
    NewLog();

    // 70 done lines of 31 characters in a save: the plugin keeps 64 of them.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    std::string done;
    for (int i = 0; i < 70; ++i)
        done += "done = " + LongNick(i) + "\n";
    LoadSave(WriteOlSave("done70.fl", done), "70 done lines");
    log = NewLog();
    Check(Has(log, "done=olx_long_nickname_00_abcdefghij,") && Has(log, ",... running=-"),
          "load: a done list of 64 long nicknames is logged with '...' (no CRT stop)");
    std::string saved = ReadFileText(WriteSave("done64.fl", StoryFree, nullptr));
    log = NewLog();
    Check(CountOf(saved, "\ndone = ") == 64 && Has(saved, "done = " + LongNick(63) + "\n") &&
              !Has(saved, LongNick(64)),
          "save: all 64 kept done lines are written, the rest are dropped");
    Check(Has(log, "save player=1 running=- done=olx_long_nickname_00_abcdefghij,") && Has(log, ",... worth="),
          "save: the log line ends the done list with '...' (no CRT stop)");
    EndSession();
    NewLog();

    // A running mission in the save with a bad script path is dropped, and no script starts.
    struct BadSave { const char* file; std::string script; const char* reason; } bad[] = {
        {"badlong.fl", longScript, "script path has more than 59 characters"},
        {"badmissing.fl", "missions\\olplugin\\missing.ini", "script file not found"},
        {"badempty.fl", "", "no script path"},
    };
    for (const BadSave& save : bad) {
        if (!StartSession("olmissions.ini"))
            return Check(false, "session start");
        Login();
        std::string body = "running = olt01\n";
        if (!save.script.empty())
            body += "script = " + save.script + "\n";
        g_calls.clear();
        LoadSave(WriteOlSave(save.file, body), save.file);
        log = NewLog();
        Check(Has(log, Format("load: running=olt01 dropped: %s", save.reason)) && !HasCall("create "),
              Format("load %s: the running mission is dropped (%s), no script created", save.file, save.reason));
        EndSession();
        NewLog();
    }
}

// ---------------------------------------------------------------------------
// Setup
// ---------------------------------------------------------------------------

// Copies a file and clears its read-only flag. A game folder can hold read-only files, and
// the next run must be able to replace the copy.
bool CopyTo(const std::string& from, const std::string& to)
{
    SetFileAttributesA(to.c_str(), FILE_ATTRIBUTE_NORMAL);
    if (!CopyFileA(from.c_str(), to.c_str(), FALSE)) {
        printf("FAIL copy %s -> %s (error %lu)\n", from.c_str(), to.c_str(), GetLastError());
        return false;
    }
    SetFileAttributesA(to.c_str(), FILE_ATTRIBUTE_NORMAL);
    return true;
}

std::string ExeDir()
{
    char path[MAX_PATH];
    GetModuleFileNameA(nullptr, path, MAX_PATH);
    char* slash = strrchr(path, '\\');
    if (slash != nullptr)
        slash[1] = '\0';
    return path;
}

// The test root of a mode: <folder of harness.exe>\<prefix>-<game name>\, with the copies of
// the game DLLs in its EXE folder.
struct TestRoot {
    std::string root;
    std::string gameDir;
};

// Makes the test root and copies each DLL of dllFolder into its EXE folder. The harness
// loads the game DLLs only from these copies, so it never writes into dllFolder.
bool MakeTestRoot(const char* prefix, const std::string& game, const std::string& dllFolder, TestRoot& out)
{
    out.root = ExeDir() + prefix + "-" + game + "\\";
    out.gameDir = out.root + "EXE\\";
    CreateDirectoryA(out.root.c_str(), nullptr);
    CreateDirectoryA(out.gameDir.c_str(), nullptr);
    WIN32_FIND_DATAA found;
    HANDLE find = FindFirstFileA((dllFolder + "\\*.dll").c_str(), &found);
    if (find == INVALID_HANDLE_VALUE) {
        printf("FAIL no DLL in %s (error %lu)\n", dllFolder.c_str(), GetLastError());
        return false;
    }
    int copied = 0;
    bool ok = true;
    do {
        if ((found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
            continue;
        ok = CopyTo(dllFolder + "\\" + found.cFileName, out.gameDir + found.cFileName);
        ++copied;
    } while (ok && FindNextFileA(find, &found));
    FindClose(find);
    printf("game DLLs: %d copied from %s to %s\n", copied, dllFolder.c_str(), out.gameDir.c_str());
    return ok;
}

std::string FullPath(const std::string& path)
{
    char full[MAX_PATH] = {};
    DWORD length = GetFullPathNameA(path.c_str(), MAX_PATH, full, nullptr);
    return length > 0 && length < MAX_PATH ? full : path;
}

// Checks that the loaded module of this name is the copy in the test root. So a run can
// never pass with a DLL from another folder, for example a fake DLL of the build.
bool CheckLoadedCopy(const char* module, const std::string& gameDir)
{
    char loaded[MAX_PATH] = {};
    HMODULE handle = GetModuleHandleA(module);
    if (handle == nullptr || GetModuleFileNameA(handle, loaded, MAX_PATH) == 0)
        strcpy_s(loaded, "(not loaded)");
    std::string expected = FullPath(gameDir + module);
    bool ok = _stricmp(FullPath(loaded).c_str(), expected.c_str()) == 0;
    Check(ok, Format("the loaded %s is the copy in the test root: %s", module, loaded));
    return ok;
}

int RunTests(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
             const std::string& dataFolder)
{
    TestRoot test;
    if (!MakeTestRoot("root", game, dllFolder, test))
        return 2;
    const std::string& root = test.root;
    g_binDir = root + "DLLS\\BIN\\";
    g_saveDir = root + "saves\\";
    std::string dataDir = root + "DATA\\MISSIONS\\OLPLUGIN\\";
    for (const std::string& dir : {root + "DLLS\\", g_binDir, root + "DATA\\", root + "DATA\\MISSIONS\\", dataDir, g_saveDir})
        CreateDirectoryA(dir.c_str(), nullptr);
    DeleteFileA((g_binDir + "olmissions.log").c_str());
    g_pluginPath = g_binDir + "olmissions.dll";
    if (!CopyTo(pluginDll, g_pluginPath) || !CopyTo(dataFolder + "\\olmissions.ini", g_binDir + "olmissions.ini") ||
        !CopyTo(dataFolder + "\\olmissions-jobboard.ini", g_binDir + "olmissions-jobboard.ini") ||
        !CopyTo(dataFolder + "\\olt01.ini", dataDir + "olt01.ini"))
        return 2;

    if (!LoadRetail(test.gameDir))
        return 2;
    if (!CheckLoadedCopy("Common.dll", test.gameDir))
        return 1;

    // The fake Server.dll must be loaded before CreateInstance (the plugin finds it by name).
    std::string fakePath = ExeDir() + "server.dll";
    HMODULE fake = LoadLibraryA(fakePath.c_str());
    if (fake == nullptr) {
        printf("FAIL cannot load %s\n", fakePath.c_str());
        return 2;
    }
    typedef void (__cdecl* InstallFn)(const FakeTable*);
    InstallFn install = reinterpret_cast<InstallFn>(GetProcAddress(fake, "Fake_Install"));
    FakeTable table = {FakeCreate, FakeDestroy, FakeSend, FakeSetTimer, FakeSinglePlayer, FakeGetBaseId,
                       FakeGetSystemId, FakeGetSystem, FakeGetMsnId, FakeInspectCash, FakeGetAssetValue,
                       FakeGetRankMoney, FakeOfferCreate, FakeOfferDestroy, FakeOfferAnswer};
    install(&table);

    TestNewGame();
    TestStartAndSuccess();
    TestSaveLoad();
    TestStoryHandOff();
    TestGatesAndEdges();
    TestJobBoard();
    TestLimits();

    printf("\nRESULT %s: %d passed, %d failed (plugin log: %solmissions.log)\n", g_fail == 0 ? "PASS" : "FAIL", g_pass,
           g_fail, g_binDir.c_str());
    return g_fail == 0 ? 0 : 1;
}

// Prints every section and value of an INI file as the INI_Reader of the game sees it.
int DumpScript(const std::string& game, const std::string& dllFolder, const std::string& path)
{
    TestRoot test;
    if (!MakeTestRoot("script", game, dllFolder, test) || !LoadRetail(test.gameDir))
        return 2;
    if (!CheckLoadedCopy("Common.dll", test.gameDir))
        return 1;
    void* reader = OpenReader(path);
    int sections = 0;
    while (g_ini.readHeader(reader)) {
        ++sections;
        printf("[%s] line=%d\n", g_ini.headerName(reader), g_ini.lineNum(reader));
        while (g_ini.readValue(reader)) {
            unsigned count = g_ini.count(reader);
            printf("  %s (%u)", g_ini.valueName(reader), count);
            for (unsigned i = 0; i < count; ++i)
                printf(" | %s", g_ini.str(reader, i));
            printf("\n");
        }
    }
    CloseReader(reader);
    printf("sections=%d\n", sections);
    return sections > 0 ? 0 : 1;
}

// The retail loader path without a game: the real Server.dll of a game loads the plugin
// with its own pub::Controller::Create and sends it messages with its own
// pub::Controller::_SendMessage. This proves the export names, the cdecl CreateInstance
// call and the member call of slot 0 against the retail code of that game.
int RetailLoader(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
                 const std::string& dataFolder)
{
    TestRoot test;
    if (!MakeTestRoot("retail", game, dllFolder, test))
        return 2;
    const std::string& root = test.root;
    std::string bin = root + "DLLS\\BIN\\";
    std::string dataDir = root + "DATA\\MISSIONS\\OLPLUGIN\\";
    for (const std::string& dir : {root + "DLLS\\", bin, root + "DATA\\", root + "DATA\\MISSIONS\\", dataDir})
        CreateDirectoryA(dir.c_str(), nullptr);
    std::string plugin = bin + "olmissions.dll";
    DeleteFileA((bin + "olmissions.log").c_str());
    // The plugin skips a list entry whose script file is not under DATA.
    if (!CopyTo(pluginDll, plugin) || !CopyTo(dataFolder + "\\olmissions.ini", bin + "olmissions.ini") ||
        !CopyTo(dataFolder + "\\olt01.ini", dataDir + "olt01.ini"))
        return 2;

    // Watchdog: retail code can show a modal error box when it expects a started game. The
    // box can take the focus. This thread ends this test process (and only it) after 30 s.
    HANDLE watchdog = CreateThread(nullptr, 0, [](void*) -> DWORD {
        Sleep(30000);
        printf("\nRESULT FAIL: watchdog stopped the test after 30 s\n");
        fflush(stdout);
        TerminateProcess(GetCurrentProcess(), 3);
        return 0;
    }, nullptr, 0, nullptr);
    if (watchdog == nullptr) {
        printf("FAIL cannot start the watchdog thread: no retail code runs without it\n");
        return 2;
    }
    CloseHandle(watchdog);

    std::string serverPath = test.gameDir + "Server.dll";
    HMODULE server = LoadLibraryExA(serverPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    Check(server != nullptr, Format("retail Server.dll loads in a test process: %s", serverPath.c_str()));
    if (server == nullptr)
        return 1;
    bool copies = CheckLoadedCopy("Server.dll", test.gameDir);
    copies = CheckLoadedCopy("Common.dll", test.gameDir) && copies;
    if (!copies) {
        TerminateProcess(GetCurrentProcess(), 1);
        return 1;
    }
    typedef unsigned (__cdecl* CreateFn)(const char*, const char*, const void*, int);
    typedef int (__cdecl* SendFn)(const unsigned&, int, const void*);
    typedef void (__cdecl* DestroyFn)(unsigned);
    CreateFn create = reinterpret_cast<CreateFn>(
        GetProcAddress(server, "?Create@Controller@pub@@YAIPBD0PBUCreateParms@12@W4PRIORITY@12@@Z"));
    SendFn send = reinterpret_cast<SendFn>(GetProcAddress(server, "?_SendMessage@Controller@pub@@YAHABIHPBX@Z"));
    DestroyFn destroy = reinterpret_cast<DestroyFn>(GetProcAddress(server, "?Destroy@Controller@pub@@YAXI@Z"));
    Check(create != nullptr && send != nullptr && destroy != nullptr, "retail Create, _SendMessage and Destroy found");
    if (create == nullptr || send == nullptr || destroy == nullptr)
        return 1;

    // The id maker can give 0 for its first id. Create then returns 0 before it loads anything.
    unsigned flid = create(plugin.c_str(), "olmissions.ini", nullptr, ol::PrioNormal);
    if (flid == 0)
        flid = create(plugin.c_str(), "olmissions.ini", nullptr, ol::PrioNormal);
    Check(flid != 0, Format("retail pub::Controller::Create loads the plugin and keeps it: flid=%u", flid));
    g_binDir = bin;
    std::string log = NewLog();
    Check(Has(log, "attach dll="), "plugin attach logged");
    Check(Has(log, Format("CreateInstance flid=%u name=olmissions.ini parms=00000000", flid)),
          "retail Create calls CreateInstance(flid, name, NULL)");
    Check(Has(log, "missions=1 (olt01) api=ok"), "all 29 game functions found in this game's Server.dll, Common.dll, msvcrt.dll");

    // RULE for each send in this test: send only a message whose plugin handler calls no
    // universe or player function of the game. The universe and the player exist only in a
    // started server. Outside it, retail code shows a modal DACOM::STANDARD_DUMP error box.
    // So never send PlayerLogin, PlayerLoad, PlayerLaunch, BaseEnter, the timer or a
    // worth or mission message here. Before you add a message, read its handler in
    // olmissions.cpp and list each game function that it reaches.
    // AbortMission: the plugin only compares the player id (0 here) and logs. No game call.
    ol::AbortData abort = {0, 0x1234};
    send(flid, ol::MsgAbortMission, &abort);
    log = NewLog();
    Check(Has(log, "abort mission=4660 (ours=0)"), "retail _SendMessage reaches slot 0 with the message data (member call)");
    destroy(flid);
    printf("\nRESULT %s: %d passed, %d failed (plugin log: %solmissions.log)\n", g_fail == 0 ? "PASS" : "FAIL", g_pass,
           g_fail, bin.c_str());
    fflush(stdout);
    // End without the DLL detach code of the retail DLLs, which expects a started game.
    TerminateProcess(GetCurrentProcess(), g_fail == 0 ? 0 : 1);
    return g_fail == 0 ? 0 : 1;
}

// A crash in a test fails the test with no dialog: the filter prints the exception and
// ends this process with exit code 4.
LONG WINAPI CrashFilter(EXCEPTION_POINTERS* info)
{
    const EXCEPTION_RECORD* record = info != nullptr ? info->ExceptionRecord : nullptr;
    printf("\nRESULT FAIL: unhandled exception 0x%08lX\n", record != nullptr ? record->ExceptionCode : 0ul);
    fflush(stdout);
    TerminateProcess(GetCurrentProcess(), 4);
    return EXCEPTION_EXECUTE_HANDLER;
}

// A game name names a folder of the test root, so it holds only letters, digits, '-' and '_'.
bool ValidGameName(const char* name)
{
    if (name[0] == '\0')
        return false;
    for (const char* c = name; *c != '\0'; ++c) {
        if (!isalnum(static_cast<unsigned char>(*c)) && *c != '-' && *c != '_')
            return false;
    }
    return true;
}

}  // namespace

int main(int argc, char** argv)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    SetUnhandledExceptionFilter(CrashFilter);
    if (argc >= 3 && !ValidGameName(argv[2])) {
        printf("FAIL game name '%s': use only letters, digits, '-' and '_'\n", argv[2]);
        return 2;
    }
    if (argc == 6 && strcmp(argv[1], "run") == 0)
        return RunTests(argv[2], argv[3], argv[4], argv[5]);
    if (argc == 6 && strcmp(argv[1], "retail") == 0)
        return RetailLoader(argv[2], argv[3], argv[4], argv[5]);
    if (argc == 5 && strcmp(argv[1], "script") == 0)
        return DumpScript(argv[2], argv[3], argv[4]);
    printf("usage: harness.exe run <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe retail <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe script <game name> <DLL folder> <ini file>\n");
    return 2;
}
