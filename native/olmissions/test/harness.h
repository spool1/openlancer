// harness.h - the shared parts of the harness for harness.cpp and the test group files:
// the results, the Common.dll and msvcrt.dll functions, the fake world, the plugin session
// and the save helpers. harness_core.cpp holds them.
// Our own code, test use only.
#pragma once

#include <cstddef>
#include <initializer_list>
#include <string>
#include <vector>

#include "game_api.h"

namespace harness {

// ---------------------------------------------------------------------------
// Results
// ---------------------------------------------------------------------------

extern int g_pass;
extern int g_fail;

// Prints one PASS or FAIL line and counts it.
void Check(bool ok, const std::string& what);
std::string Format(const char* format, ...);
bool Has(const std::string& text, const std::string& part);
size_t CountOf(const std::string& text, const std::string& part);

// ---------------------------------------------------------------------------
// Common.dll and msvcrt.dll
// ---------------------------------------------------------------------------

// Common.dll is the DLL of a game or the fake Common.dll of the build.

// The INI_Reader members of Common.dll. The first parameter is the reader.
struct CommonIni {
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
    ol::MemberCall<float, void*, unsigned>               flt;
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

extern CommonIni g_ini;
extern Crt g_crt;

bool LoadCommon(const std::string& gameDir);
void* OpenReader(const std::string& path);
void CloseReader(void* reader);

// ---------------------------------------------------------------------------
// The fake world
// ---------------------------------------------------------------------------

const unsigned PluginFlid = 100;
const unsigned Player = 1;
const unsigned BaseManhattan = 0x1001;
const unsigned BaseOther = 0x1002;
const unsigned BaseTest = 0x1003;
const unsigned SystemLi01 = 0x2001;
const unsigned SystemOther = 0x2002;
// The fake Server.dll knows the base OtherBaseNick as BaseOther and TestBaseNick as BaseTest.
// The length of the DATA folder of the test of the path limits, with its backslash.
const size_t LongDataLength = 205;

const char* const OtherBaseNick = "Oltest_Other_Base";
const char* const TestBaseNick = "Oltest_Base";
// The handle of the first offer of a session. Each next offer gets the next number.
const unsigned long FirstOfferHandle = 77;

// The calls of the plugin to the fake Server.dll, in order.
extern std::vector<std::string> g_calls;
// The id of the next script. The last created script has g_nextFlid - 1.
extern unsigned g_nextFlid;
extern bool g_single;
extern int g_cash;
extern unsigned g_msn;
extern unsigned g_system;
extern int g_rankMoney;
extern bool g_scriptsJoin;
extern float g_assets;
// The fake Story of a test. It gets each broadcast before the plugin. ResetWorld clears it.
extern void (*g_storyHook)(int msg, const void* data);
// The result of the fake SetTimer. 0 is a success, and only then the timer waits for FireTimers.
// ResetWorld sets 0.
extern int g_timerResult;

// The id of a base nickname in the fake world, or 0 when the fake world does not know it.
unsigned BaseIdOf(const char* nickname);
// The newest fake script that is not destroyed, or 0. Only the plugin makes fake scripts.
unsigned NewestScript();
int CallIndex(const std::string& text);
bool HasCall(const std::string& text);
// Server.dll sends a message to one controller: slot 0 of that instance.
void InstanceMessage(void* instance, int msg, const void* data);
// A message to the plugin instance of the session (g_host).
void HostMessage(int msg, const void* data);
void Broadcast(int msg, const void* data);
void FireTimers();
void ScriptSucceed(unsigned flid, int reward);
void ScriptFail(unsigned flid);
// The events object of the script `flid` gets an event of the mission `missionFlid`.
void ScriptEventFor(unsigned flid, unsigned kind, unsigned missionFlid);
bool InstallFakeServer(const std::string& path);

// ---------------------------------------------------------------------------
// The plugin and its log
// ---------------------------------------------------------------------------

extern std::string g_pluginPath;
extern std::string g_binDir;
extern std::string g_saveDir;
// The DATA folder of the test root, and the test data folder of the source tree.
extern std::string g_dataDir;
extern std::string g_fixtureDir;

// The test mods in <test data folder>\MODS. Each one has the link olt01 at Manhattan.
extern const char* const ModLaunch;     // a launch start
extern const char* const ModJobBoard;   // a job-board offer

// Removes each mod folder of DATA\MODS in the test root, then copies the named test mods
// into it.
bool UseTestMods(std::initializer_list<const char*> mods);
// Writes DATA\MODS\<folder>\ol_missions.ini in the test root.
void WriteModList(const std::string& folder, const std::string& text);

std::string ReadFileText(const std::string& path);
std::string NewLog();
// Checks the attach line of the plugin log against the version resource of the plugin DLL.
void CheckAttachVersion(const std::string& log, const std::string& pluginPath);
// Starts a session with only the test mod `mod` in DATA\MODS.
bool StartSession(const char* mod);
// Starts a session with the mod folders that DATA\MODS holds now.
bool StartSessionWithMods();
// The plugin instance of the session, which HostMessage and the fake Server.dll use. The
// session makes it with the first CreateInstance. EndSession destroys it when it is not nullptr.
extern void* g_host;
// One more CreateInstance in the loaded plugin, as for one more DLL line in freelancer.ini.
void* CreatePluginInstance(unsigned flid);
void DestroyPluginInstance(void* instance);
void EndSession();
void Login();
std::string WriteSave(const char* name, const char* storyBlock, const char* scriptBlock);
void LoadSave(const std::string& path, const char* label);
void Launch(unsigned base);
std::string MakeFreeTimeSaveWithRunning(const char* name);
unsigned StartByLaunch(const char* label);
void WriteTextFile(const std::string& path, const std::string& text);
// A save with [Player], then `body`, then [Time]. Each test writes its saves at run time.
std::string WriteSaveText(const char* name, const std::string& body);
// A save with "version = 2" and the given [OLMissions] body after the story block. storyBlock
// nullptr means StoryFree.
std::string WriteOlSave(const char* name, const std::string& olMissions, const char* storyBlock = nullptr);
// The [OLMissions] section of a save text, to the next [Time] line.
std::string OlSection(const std::string& save);

extern const char* const StoryNewGame;
extern const char* const StoryFree;
extern const char* const StoryGate5;
extern const char* const StoryGate5Open;
extern const char* const StoryMission02;
extern const char* const ScriptBlockKeySave;

// ---------------------------------------------------------------------------
// Test groups, in the order of the run
// ---------------------------------------------------------------------------

void TestLogLimit();          // test_log.cpp
void TestNewGame();           // test_launch.cpp
void TestStartAndSuccess();   // test_launch.cpp
void TestSaveLoad();          // test_saves.cpp
void TestSaveVersions();      // test_saves.cpp
void TestRepair();            // test_saves.cpp
void TestStoryHandOff();      // test_story.cpp
void TestStoryOrder();        // test_story_order.cpp
void TestGatesAndEdges();     // test_gates.cpp
void TestLinkGates();         // test_link_gates.cpp
void TestJobBoard();          // test_jobboard.cpp
void TestSeveralOffers();     // test_jobboard.cpp
void TestLists();             // test_lists.cpp
void TestLongPaths();         // test_lists.cpp, in a test root whose DATA folder has LongDataLength characters
void TestLimits();            // test_limits.cpp
void TestInstances();         // test_instances.cpp

// ---------------------------------------------------------------------------
// The scenario file (scenarios.cpp)
// ---------------------------------------------------------------------------

// Runs each scenario of the file against the plugin of g_pluginPath. The test root must have
// DLLS\BIN, DATA and DATA\MODS, and the fake Server.dll must be installed.
void RunScenarioFile(const std::string& path);

}  // namespace harness
