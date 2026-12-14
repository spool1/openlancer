// test_launch.cpp - the tests of a new game and of a launch start in free time.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

void TestNewGame()
{
    printf("\n== new game: the plugin stays idle, so the story stays safe\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    std::string log = NewLog();
    CheckAttachVersion(log, g_pluginPath);
    Check(Has(log, "CreateInstance flid=100 name=olmissions parms=00000000"), "CreateInstance gets flid, name, NULL parms");
    Check(Has(log, "list olt01 mod=oltest_launch start=launch base=Li01_01_Base first_window=after_m01(5) "
                   "last_window=after_story(42) delay=3.0 worth_min=- after=- test=false script=missions\\olplugin\\olt01.ini"),
          "mission list of the test mod read, script file found under DATA");
    Check(Has(log, "create flid=100 name=olmissions links=1 (olt01) api=ok"), "all game functions found (api=ok)");
    Login();
    log = NewLog();
    Check(Has(log, Format("ids olt01 base=Li01_01_Base:%u", BaseManhattan)), "base id resolved at login");
    Check(Has(log, "login player=1 phase=idle"), "login logged");

    std::string save = WriteSave("restart.fl", StoryNewGame, nullptr);
    LoadSave(save, "new game");
    log = NewLog();
    Check(Has(log, "load player=1 story(mission=Mission_01a line=1 num=1 delta=-1.0)"), "load reads [StoryInfo] Mission_01a");
    Check(Has(log, "save='NewPlayer'"), "load logs the plain-text save name of Restart.fl");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 wait gate=story_mission base=Li01_01_Base"),
          "launch in a story mission: gate story_mission, no start");
    Check(!HasCall("timer "), "no timer set");
    Check(!HasCall("create "), "no script created");
    std::string saved = ReadFileText(WriteSave("newgame2.fl", StoryNewGame, nullptr));
    Check(Has(saved, "[OLMissions]\nversion = 2\n\n[Time]") || Has(saved, "[OLMissions]\r\nversion = 2\r\n\r\n[Time]"),
          "save writes an empty [OLMissions] section through the msvcrt FILE*");
    EndSession();
    log = NewLog();
    Check(Has(log, "DestroyInstance") && Has(log, "detach"), "DestroyInstance and detach logged");
}

void TestStartAndSuccess()
{
    printf("\n== free time: launch start, accept, success and pay\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("f42.fl", StoryFree, nullptr), "F42");
    Check(Has(NewLog(), "save='OL'"), "load logs the save name decoded from the hex [Player] description");
    Launch(BaseOther);
    std::string log = NewLog();
    Check(Has(log, Format("launch base=%u phase=idle: no link", BaseOther)), "launch from another base: no start");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 start gate=open base=Li01_01_Base timer=3.0"), "launch from Manhattan: gates ok, timer 3 s");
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
    Check(Has(saved, "[OLMissions]\nversion = 2\nrunning = olt01\nscript = missions\\olplugin\\olt01.ini\n"),
          "save during the mission: running and script lines");
    size_t story = saved.find("[StoryInfo]"), plugin = saved.find("[OLMissions]"), state = saved.find("[MissionState]");
    Check(story < plugin && plugin < state, "file order: [StoryInfo], [OLMissions], [MissionState]");

    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 wait gate=live_mission"), "second launch during the mission: no second start");

    // A success event with the id of another mission is not a success of olt01.
    ScriptEventFor(flid, ol::EventSucceeded, flid + 1000);
    log = NewLog();
    saved = OlSection(ReadFileText(WriteSave("otherevent.fl", StoryFree, ScriptBlockKeySave)));
    Check(Has(log, Format("flid=%u ours=%u (succeeded)", flid + 1000, flid)) && !Has(log, "success olt01") &&
              !Has(saved, "done ="),
          "a success event of another mission: no success of olt01 and no done line");

    ScriptSucceed(flid, 5000);
    log = NewLog();
    Check(Has(log, Format("event kind=3 chapter=0 flid=%u ours=%u (succeeded)", flid, flid)), "event 3 (succeeded) reaches the plugin");
    Check(Has(log, "success olt01 cash 500 -> 5500"), "pay seen: cash 500 -> 5500");
    Check(Has(log, Format("destroyed flid=%u nick=olt01 ended=success", flid)), "script end logged as success");
    Check(!Has(log, "story starts"), "free time (MissionNum 42): no story start");
    saved = ReadFileText(WriteSave("after.fl", StoryFree, nullptr));
    Check(Has(saved, "[OLMissions]\nversion = 2\ndone = olt01\n\n"), "save after success: done = olt01, no running line");
    g_calls.clear();
    Launch(BaseManhattan);
    Check(!HasCall("timer "), "a done mission does not start again");
    EndSession();
    NewLog();
}

}  // namespace harness
