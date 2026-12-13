// test_saves.cpp - the tests of the save and the load of a running mission.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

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
          "the script gets the reader of Common.dll and finds its own [MissionState] and [TriggerSave]");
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

}  // namespace harness
