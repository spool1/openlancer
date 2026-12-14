// test_instances.cpp - the tests of two DLL lines: one active plugin in each process.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

// A broadcast of the server: each instance gets the message.
void BothMessage(void* second, int msg, const void* data)
{
    InstanceMessage(g_host, msg, data);
    InstanceMessage(second, msg, data);
}

size_t CallCount(const std::string& part)
{
    size_t count = 0;
    for (const std::string& call : g_calls)
        count += Has(call, part) ? 1 : 0;
    return count;
}

}  // namespace

void TestInstances()
{
    printf("\n== two DLL lines: one active plugin in each process\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    void* second = CreatePluginInstance(PluginFlid + 1);
    std::string log = NewLog();
    Check(second != nullptr && second != g_host, "a second CreateInstance gives a second instance");
    Check(Has(log, "CreateInstance flid=101: the plugin flid=100 is active, so this instance stays passive") &&
              CountOf(log, "create flid=") == 1 && CountOf(log, "list olt01 ") == 1,
          "the second instance stays passive, writes a log line and does not read the lists");

    // The server sends each broadcast to both instances. Only the active plugin acts.
    unsigned player = Player;
    BothMessage(second, ol::MsgPlayerLogin, &player);
    std::string path = g_saveDir + "twolines.fl";
    void* file = g_crt.fopen(path.c_str(), "w+t");
    g_crt.fputs("[Player]\nmoney = 500\n\n", file);
    g_crt.fputs(StoryFree, file);
    ol::SaveData save = {Player, file};
    BothMessage(second, ol::MsgPlayerSave, &save);
    g_crt.fputs("[Time]\nseconds = 100\n", file);
    g_crt.fclose(file);
    Check(CountOf(ReadFileText(path), "[OLMissions]") == 1, "a save has one [OLMissions] section");
    void* reader = OpenReader(path);
    ol::LoadData load = {Player, reader};
    BothMessage(second, ol::MsgPlayerLoad, &load);
    CloseReader(reader);
    ol::LaunchData launch = {Player, BaseManhattan};
    BothMessage(second, ol::MsgPlayerLaunch, &launch);
    log = NewLog();
    Check(CountOf(log, "login player=1 phase=idle") == 1 && CountOf(log, "load player=1 ") == 1 &&
              CountOf(log, "decide launch olt01 start gate=open") == 1,
          "login, load and launch: only the active plugin logs and decides");
    Check(CallCount("timer flid=100 code=1") == 1 && CallCount("timer flid=101") == 0,
          "launch: only the active plugin sets the start timer");
    FireTimers();
    Check(CallCount("create dll=Content.dll") == 1, "the start timer makes one script");

    // The destroy of a passive instance does not end the hold.
    DestroyPluginInstance(second);
    void* third = CreatePluginInstance(PluginFlid + 2);
    log = NewLog();
    Check(!Has(log, "(the active plugin") &&
              Has(log, "CreateInstance flid=102: the plugin flid=100 is active, so this instance stays passive"),
          "after the destroy of a passive instance, a new instance stays passive");

    // The destroy of the active instance ends the hold. The next instance is active.
    DestroyPluginInstance(g_host);
    g_host = nullptr;
    log = NewLog();
    Check(Has(log, "(the active plugin, its hold ends)"), "DestroyInstance of the active plugin ends the hold");
    g_host = CreatePluginInstance(PluginFlid + 3);
    log = NewLog();
    Check(Has(log, "create flid=103 name=olmissions links=1 (olt01) api=ok") && !Has(log, "stays passive"),
          "the next CreateInstance gives the active plugin, also while a passive instance exists");
    Login();
    LoadSave(path, "new active plugin");
    g_msn = 0;
    Launch(BaseManhattan);
    Check(HasCall("timer flid=103 code=1"), "the new active plugin sets the start timer");
    DestroyPluginInstance(third);
    EndSession();
    NewLog();
}

}  // namespace harness
