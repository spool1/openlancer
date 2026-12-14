// test_gates.cpp - the tests of the start gates and of the edge cases.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

void TestGatesAndEdges()
{
    printf("\n== gates and edge cases\n");
    // live_mission: another live mission.
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("live.fl", StoryFree, nullptr), "live_mission");
    g_msn = 999;
    NewLog();
    Launch(BaseManhattan);
    Check(Has(NewLog(), "decide launch olt01 wait gate=live_mission base=Li01_01_Base"), "a live random mission: gate live_mission");
    g_msn = 0;

    // The player leaves the system of the launch before the timer.
    Launch(BaseManhattan);
    Check(Has(NewLog(), Format("decide launch olt01 start gate=open base=Li01_01_Base timer=3.0 system=%u", SystemLi01)), "the launch notes the system of the player");
    g_system = SystemOther;
    FireTimers();
    std::string log = NewLog();
    Check(Has(log, Format("decide timer olt01 wait gate=system system=%u launch_system=%u", SystemOther, SystemLi01)) && !HasCall("create "),
          "player not in the system of the launch at the timer: no start");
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
    if (!StartSession(ModLaunch))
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
    if (!StartSession(ModLaunch))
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
    if (!StartSession(ModLaunch))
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

}  // namespace harness
