// harness_core.cpp - the shared parts of the harness: the results, the Common.dll and
// msvcrt.dll functions, the fake world, the plugin session and the save helpers.
// Our own code, test use only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cstdarg>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <string>
#include <vector>

#include "fake_table.h"
#include "harness.h"

namespace harness {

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

bool Has(const std::string& text, const std::string& part)
{
    return text.find(part) != std::string::npos;
}

size_t CountOf(const std::string& text, const std::string& part)
{
    size_t count = 0;
    for (size_t at = text.find(part); at != std::string::npos; at = text.find(part, at + part.size()))
        ++count;
    return count;
}

// ---------------------------------------------------------------------------
// Common.dll and msvcrt.dll
// ---------------------------------------------------------------------------

CommonIni g_ini = {};
Crt g_crt = {};

// gameDir: the copies of the DLLs in the test root, with a trailing backslash.
bool LoadCommon(const std::string& gameDir)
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
        {"?get_value_float@INI_Reader@@QAEMI@Z", reinterpret_cast<void**>(&g_ini.flt)},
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

// The INI_Reader object of a game is at least 0x1565 bytes. Give it 0x2000. The fake
// INI_Reader keeps its data on the heap and needs less.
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

std::vector<std::string> g_calls;
unsigned g_nextFlid = 200;
bool g_single = true;
int g_cash = 500;
unsigned g_msn = 0;
unsigned g_system = SystemLi01;
int g_rankMoney = 0;
bool g_scriptsJoin = true;
float g_assets = 13350.0f;
void (*g_storyHook)(int msg, const void* data) = nullptr;
int g_timerResult = 0;
void* g_host = nullptr;

namespace {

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

struct PendingTimer { unsigned flid; ol::TimerData data; float seconds; };
std::vector<PendingTimer> g_timers;
unsigned char g_lastOffer[0x60] = {};
unsigned long g_nextOfferHandle = FirstOfferHandle;

void Record(const std::string& call)
{
    g_calls.push_back(call);
}

// A mission script calls vtable slot 0 of its events object: a member call (this, kind, chapter, flid).
void ScriptEvent(void* events, unsigned kind, unsigned chapter, unsigned flid)
{
    using Slot0 = ol::MemberCall<void, void*, unsigned, unsigned, unsigned>;
    Slot0 handler = (*reinterpret_cast<Slot0* const*>(events))[0];
    handler(events, kind, chapter, flid);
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
    if (g_timerResult != 0)
        return g_timerResult;
    g_timers.push_back({flid, timer, seconds});
    return 0;
}

bool __cdecl FakeSinglePlayer() { return g_single; }

int __cdecl FakeGetBaseId(unsigned& id, const char* nickname)
{
    id = BaseIdOf(nickname);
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
    return g_nextOfferHandle++;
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

bool KnownScript(unsigned flid)
{
    auto found = g_scripts.find(flid);
    bool ok = found != g_scripts.end() && found->second.events != nullptr && !found->second.destroyed;
    if (!ok)
        Check(false, Format("script %u exists (test cannot go on)", flid));
    return ok;
}

}  // namespace

unsigned BaseIdOf(const char* nickname)
{
    if (_stricmp(nickname, "Li01_01_Base") == 0)
        return BaseManhattan;
    if (_stricmp(nickname, OtherBaseNick) == 0)
        return BaseOther;
    return _stricmp(nickname, TestBaseNick) == 0 ? BaseTest : 0;
}

unsigned NewestScript()
{
    for (auto script = g_scripts.rbegin(); script != g_scripts.rend(); ++script) {
        if (!script->second.destroyed)
            return script->first;
    }
    return 0;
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
void InstanceMessage(void* instance, int msg, const void* data)
{
    if (instance == nullptr)
        return;
    using Slot0 = ol::MemberCall<void, void*, int, const void*>;
    Slot0 handler = (*reinterpret_cast<Slot0* const*>(instance))[0];
    handler(instance, msg, data);
}

void HostMessage(int msg, const void* data)
{
    InstanceMessage(g_host, msg, data);
}

// The fake Story of a test, when it has one, gets a broadcast before the plugin. Story is
// created after the plugin with the same priority, so it comes first in the controller list.
void Broadcast(int msg, const void* data)
{
    if (g_storyHook != nullptr)
        g_storyHook(msg, data);
    HostMessage(msg, data);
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

// The events object of the script `flid` gets an event with the id of another mission.
void ScriptEventFor(unsigned flid, unsigned kind, unsigned missionFlid)
{
    if (KnownScript(flid))
        ScriptEvent(g_scripts[flid].events, kind, 0, missionFlid);
}

void ScriptFail(unsigned flid)
{
    if (!KnownScript(flid))
        return;
    FakeScript& script = g_scripts[flid];
    LeaveMission(script);
    FakeDestroy(flid);
}

// Loads the fake Server.dll and gives it the functions of the fake world. The plugin finds
// the fake Server.dll by name, so it must be loaded before CreateInstance.
bool InstallFakeServer(const std::string& path)
{
    HMODULE fake = LoadLibraryA(path.c_str());
    if (fake == nullptr) {
        printf("FAIL cannot load %s\n", path.c_str());
        return false;
    }
    typedef void (__cdecl* InstallFn)(const FakeTable*);
    InstallFn install = reinterpret_cast<InstallFn>(GetProcAddress(fake, "Fake_Install"));
    FakeTable table = {FakeCreate, FakeDestroy, FakeSend, FakeSetTimer, FakeSinglePlayer, FakeGetBaseId,
                       FakeGetSystem, FakeGetMsnId, FakeInspectCash, FakeGetAssetValue,
                       FakeGetRankMoney, FakeOfferCreate, FakeOfferDestroy, FakeOfferAnswer};
    install(&table);
    return true;
}

// ---------------------------------------------------------------------------
// The plugin and its log
// ---------------------------------------------------------------------------

std::string g_pluginPath;   // root\DLLS\BIN\olmissions.dll
std::string g_binDir;       // root\DLLS\BIN\ (with backslash)
std::string g_saveDir;      // root\saves\ (with backslash)
std::string g_dataDir;      // root\DATA\ (with backslash)
std::string g_fixtureDir;   // the test data folder (with backslash)

const char* const ModLaunch = "oltest_launch";
const char* const ModJobBoard = "oltest_jobboard";

namespace {
HMODULE g_plugin = nullptr;
size_t g_logMark = 0;

const char* const ListFile = "ol_missions.ini";

// Removes each mod folder of DATA\MODS. The harness writes only the list file into a mod
// folder. So a folder with another file stays, and the session does not start.
bool ClearMods()
{
    std::string mods = g_dataDir + "MODS\\";
    CreateDirectoryA(mods.c_str(), nullptr);
    std::vector<std::string> folders;
    WIN32_FIND_DATAA found;
    HANDLE find = FindFirstFileA((mods + "*").c_str(), &found);
    if (find != INVALID_HANDLE_VALUE) {
        do {
            if ((found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0 && strcmp(found.cFileName, ".") != 0 &&
                strcmp(found.cFileName, "..") != 0)
                folders.push_back(found.cFileName);
        } while (FindNextFileA(find, &found));
        FindClose(find);
    }
    bool ok = true;
    for (const std::string& folder : folders) {
        std::string dir = mods + folder + "\\";
        DeleteFileA((dir + ListFile).c_str());
        if (!RemoveDirectoryA(dir.c_str())) {
            printf("FAIL cannot remove the mod folder %s (error %lu)\n", dir.c_str(), GetLastError());
            ok = false;
        }
    }
    return ok;
}
}  // namespace

bool UseTestMods(std::initializer_list<const char*> mods)
{
    if (!ClearMods())
        return false;
    for (const char* mod : mods) {
        std::string dir = g_dataDir + "MODS\\" + mod + "\\";
        CreateDirectoryA(dir.c_str(), nullptr);
        std::string from = g_fixtureDir + "MODS\\" + mod + "\\" + ListFile;
        if (!CopyFileA(from.c_str(), (dir + ListFile).c_str(), FALSE)) {
            printf("FAIL copy %s (error %lu)\n", from.c_str(), GetLastError());
            return false;
        }
    }
    return true;
}

void WriteModList(const std::string& folder, const std::string& text)
{
    std::string dir = g_dataDir + "MODS\\" + folder + "\\";
    CreateDirectoryA((g_dataDir + "MODS").c_str(), nullptr);
    CreateDirectoryA(dir.c_str(), nullptr);
    WriteTextFile(dir + ListFile, text);
}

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

namespace {

// The product version text and the file version a.b.c.d of the version resource of a DLL. Both
// stay empty when the DLL has no version resource. The resource of the plugin has one string
// block, US English with Unicode (040904b0).
void ReadDllVersion(const std::string& path, std::string& product, std::string& file)
{
    DWORD unused = 0;
    DWORD size = GetFileVersionInfoSizeA(path.c_str(), &unused);
    if (size == 0)
        return;
    std::vector<char> data(size);
    if (!GetFileVersionInfoA(path.c_str(), 0, size, data.data()))
        return;
    void* value = nullptr;
    UINT length = 0;
    if (VerQueryValueA(data.data(), "\\StringFileInfo\\040904b0\\ProductVersion", &value, &length) && length > 0)
        product = static_cast<const char*>(value);
    if (VerQueryValueA(data.data(), "\\", &value, &length) && length >= sizeof(VS_FIXEDFILEINFO)) {
        const VS_FIXEDFILEINFO* fixed = static_cast<const VS_FIXEDFILEINFO*>(value);
        if (fixed->dwSignature == VS_FFI_SIGNATURE)
            file = Format("%u.%u.%u.%u", HIWORD(fixed->dwFileVersionMS), LOWORD(fixed->dwFileVersionMS),
                          HIWORD(fixed->dwFileVersionLS), LOWORD(fixed->dwFileVersionLS));
    }
}

}  // namespace

void CheckAttachVersion(const std::string& log, const std::string& pluginPath)
{
    std::string product;
    std::string file;
    ReadDllVersion(pluginPath, product, file);
    Check(!product.empty(), "the plugin DLL has a version resource with a product version");
    Check(Has(log, "olmissions.dll version=" + product + "\n"),
          Format("the attach line names the product version (%s)", product.c_str()));
    // The build makes the file version from the number part of the version: 1.2.3-beta.1 gives 1.2.3.0.
    unsigned major = 0;
    unsigned minor = 0;
    unsigned patch = 0;
    bool numbers = sscanf_s(product.c_str(), "%u.%u.%u", &major, &minor, &patch) == 3;
    Check(numbers && file == Format("%u.%u.%u.0", major, minor, patch),
          Format("the file version (%s) is the number part of the product version", file.c_str()));
}

namespace {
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
    g_storyHook = nullptr;
    g_timerResult = 0;
    g_nextOfferHandle = FirstOfferHandle;
}
}  // namespace

bool StartSession(const char* mod)
{
    if (!UseTestMods({mod})) {
        Check(false, Format("put the test mod %s into DATA\\MODS", mod));
        return false;
    }
    return StartSessionWithMods();
}

bool StartSessionWithMods()
{
    ResetWorld();
    g_plugin = LoadLibraryA(g_pluginPath.c_str());
    if (g_plugin == nullptr) {
        Check(false, Format("LoadLibrary %s (error %lu)", g_pluginPath.c_str(), GetLastError()));
        return false;
    }
    if (GetProcAddress(g_plugin, "CreateInstance") == nullptr || GetProcAddress(g_plugin, "DestroyInstance") == nullptr) {
        Check(false, "GetProcAddress CreateInstance and DestroyInstance");
        return false;
    }
    g_host = CreatePluginInstance(PluginFlid);
    return g_host != nullptr;
}

void* CreatePluginInstance(unsigned flid)
{
    typedef void* (__cdecl* CreateFn)(unsigned, const char*, const void*);
    CreateFn create = reinterpret_cast<CreateFn>(GetProcAddress(g_plugin, "CreateInstance"));
    return create(flid, "olmissions", nullptr);
}

void DestroyPluginInstance(void* instance)
{
    typedef void (__cdecl* DestroyFn)(void*);
    DestroyFn destroy = reinterpret_cast<DestroyFn>(GetProcAddress(g_plugin, "DestroyInstance"));
    destroy(instance);
}

void EndSession()
{
    if (g_host != nullptr)
        DestroyPluginInstance(g_host);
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

// Opens the save with the INI_Reader of Common.dll and broadcasts PlayerLoad, as the server does.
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

const char* const StoryNewGame = "[StoryInfo]\nship_bought = false\nMission = Mission_01a\nMissionNum = 1\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* const StoryFree = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 42\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* const StoryGate5 = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 5\ndelta_worth = 15850.000000\ndebug = 0\n\n";
const char* const StoryGate5Open = "[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = 5\ndelta_worth = 10000.000000\ndebug = 0\n\n";
const char* const StoryMission02 = "[StoryInfo]\nship_bought = true\nMission = Mission_02\nMissionNum = 7\ndelta_worth = -1.000000\ndebug = 0\n\n";
const char* const ScriptBlockKeySave =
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

std::string WriteSaveText(const char* name, const std::string& body)
{
    std::string path = g_saveDir + name;
    void* file = g_crt.fopen(path.c_str(), "w+t");
    g_crt.fputs("[Player]\ndescription = 004F004C\nmoney = 500\nbase = Li01_01_Base\n\n", file);
    g_crt.fputs(body.c_str(), file);
    g_crt.fputs("[Time]\nseconds = 100\n", file);
    g_crt.fclose(file);
    return path;
}

std::string WriteOlSave(const char* name, const std::string& olMissions, const char* storyBlock)
{
    return WriteSaveText(name, std::string(storyBlock != nullptr ? storyBlock : StoryFree) +
                                   "[OLMissions]\nversion = 2\n" + olMissions + "\n");
}

std::string OlSection(const std::string& save)
{
    size_t start = save.find("[OLMissions]");
    size_t end = save.find("[Time]", start);
    return start == std::string::npos || end == std::string::npos ? std::string() : save.substr(start, end - start);
}

}  // namespace harness
