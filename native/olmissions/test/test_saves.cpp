// test_saves.cpp - the tests of the save section [OLMissions]: the save and the load of a
// running mission and the versions of the section.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

void TestSaveLoad()
{
    printf("\n== save and load of a running mission\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("f42b.fl", StoryFree, nullptr), "F42");
    unsigned first = StartByLaunch("first run");
    std::string path = MakeFreeTimeSaveWithRunning("keysave.fl");
    EndSession();   // Load Game ends the server session
    NewLog();

    if (!StartSession(ModLaunch))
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

namespace {

const char* const Script = "missions\\olplugin\\olt01.ini";

std::string DoneNick(int i)
{
    return i == 0 ? std::string("olt01") : Format("oldone_%03d", i);
}

// A save and a load with `count` done missions. The plugin writes version 2. A load in a new
// session reads each done line, and the next save has the same section.
void TestDoneRoundTrip(int count)
{
    std::string label = Format("%d done", count);
    if (!StartSession(ModLaunch))
        return Check(false, label + ": session start");
    Login();
    std::string done;
    for (int i = 0; i < count; ++i)
        done += "done = " + DoneNick(i) + "\n";
    LoadSave(WriteOlSave(Format("done%d.fl", count).c_str(), done), label.c_str());
    std::string path = WriteSave(Format("done%dsave.fl", count).c_str(), StoryFree, nullptr);
    std::string first = ReadFileText(path);
    EndSession();
    NewLog();
    Check(OlSection(first) == "[OLMissions]\nversion = 2\n" + done + "\n",
          Format("%s: the plugin writes version = 2 and %d done lines, no running line", label.c_str(), count));

    if (!StartSession(ModLaunch))
        return Check(false, label + ": second session start");
    Login();
    LoadSave(path, (label + ", second load").c_str());
    std::string log = NewLog();
    Check(Has(log, count == 0 ? "done=- " : "done=olt01") && Has(log, "running=- save_version=2 "),
          label + ": the load reads version 2 and the done list");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, count == 0 ? "decide launch olt01 start gate=open" : "decide launch olt01 wait gate=done"),
          label + (count == 0 ? ": olt01 is not done, so a launch starts it" : ": olt01 is done, so a launch waits"));
    std::string again = ReadFileText(WriteSave(Format("done%dagain.fl", count).c_str(), StoryFree, nullptr));
    Check(OlSection(again) == OlSection(first), label + ": the next save has the same section");
    EndSession();
    NewLog();
}

}  // namespace

void TestSaveVersions()
{
    printf("\n== save version 2, and the load of version 1 and of a higher version\n");
    TestDoneRoundTrip(0);
    TestDoneRoundTrip(1);
    TestDoneRoundTrip(200);

    // Version 1 has the same keys: a running mission and a done line.
    if (!StartSession(ModLaunch))
        return Check(false, "version 1: session start");
    Login();
    std::string v1 = std::string(StoryFree) + "[OLMissions]\nversion = 1\ndone = olt00\nrunning = olt01\nscript = " +
                     Script + "\n\n" + ScriptBlockKeySave;
    LoadSave(WriteSaveText("v1.fl", v1), "version 1");
    std::string log = NewLog();
    unsigned flid = g_nextFlid - 1;
    Check(Has(log, "done=olt00 running=olt01 save_version=1 ") && !Has(log, "is not 1 or 2"),
          "version 1: the load reads the done line and the running mission, with no version note");
    Check(Has(log, Format("start (reload) olt01 flid=%u script=%s msn=%u rejoin=yes", flid, Script, flid)),
          "version 1: the running mission is the live mission again");
    std::string saved = ReadFileText(WriteSave("v1again.fl", StoryFree, ScriptBlockKeySave));
    Check(Has(saved, std::string("[OLMissions]\nversion = 2\ndone = olt00\nrunning = olt01\nscript = ") + Script +
                         "\n\n[MissionState]\n"),
          "version 1: the next save has version 2 with the same done, running and script lines");
    EndSession();
    NewLog();

    // A higher version: the plugin reads the keys that it knows and ignores the other keys.
    if (!StartSession(ModLaunch))
        return Check(false, "version 3: session start");
    Login();
    LoadSave(WriteSaveText("v3.fl", std::string(StoryFree) + "[OLMissions]\nversion = 3\ndone = olt01\nlater_key = 5\n\n"),
             "version 3");
    log = NewLog();
    Check(Has(log, "done=olt01 running=- save_version=3 ") &&
              Has(log, "load: save version 3 is not 1 or 2, the plugin reads only the keys that it knows"),
          "version 3: the load reads the done line and writes a log line about the version");
    Launch(BaseManhattan);
    Check(Has(NewLog(), "decide launch olt01 wait gate=done"), "version 3: the done line of the save counts");
    saved = ReadFileText(WriteSave("v3again.fl", StoryFree, nullptr));
    Check(OlSection(saved) == "[OLMissions]\nversion = 2\ndone = olt01\n\n",
          "version 3: the next save has version 2 and only the keys that the plugin knows");
    EndSession();
    NewLog();
}

}  // namespace harness
