// test_story.cpp - the tests of the story gates around a plugin mission.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

void TestStoryHandOff()
{
    printf("\n== story gate 5: the story continues after the plugin mission\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_rankMoney = 15850;   // what Story sets from delta_worth before the plugin runs
    LoadSave(WriteSave("f5.fl", StoryGate5, nullptr), "F5");
    std::string log = NewLog();
    Check(Has(log, "story(mission=No_Mission line=0 num=5 delta=15850.0) rankmoney=15850 story_first=yes worth=13850.0"),
          "load reads gate 5, worth below delta_worth");
    unsigned flid = StartByLaunch("F5");
    log = NewLog();
    Check(Has(log, "decide launch olt01 start gate=open"), "worth below the gate: the plugin may start");
    ScriptSucceed(flid, 5000);
    log = NewLog();
    size_t success = log.find("event kind=3"), story = log.find("story starts a mission at gate 5 (mission");
    Check(story != std::string::npos, "after the pay, the plugin sees that Story starts Mission_02 (gate 5)");
    Check(story != std::string::npos && success != std::string::npos && story < success,
          "Story's start comes at the leave message, before event 3 (retail order)");
    g_calls.clear();
    EndSession();
    NewLog();

    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_rankMoney = 10000;   // what Story sets from delta_worth before the plugin runs
    LoadSave(WriteSave("f5open.fl", StoryGate5Open, nullptr), "F5 open");
    NewLog();
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 wait gate=story_next"), "worth above the gate: gate story_next, the plugin does not start");
    EndSession();
    NewLog();
}

}  // namespace harness
