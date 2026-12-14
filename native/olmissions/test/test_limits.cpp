// test_limits.cpp - the tests of long lists, long nicknames and bad script paths in a save.
// The plugin has no fixed sizes. The only limits come from the game.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

const char* const Script = "missions\\olplugin\\olt01.ini";

std::string LaunchLink(const std::string& nick)
{
    return "[OLMission]\nnickname = " + nick + "\nscript = " + Script +
           "\nfirst_window = after_m01\nstart = launch\nbase = Li01_01_Base\n\n";
}

std::string Nick(const char* prefix, int i)
{
    return Format("%s_%03d_abcdefghijklmnopqrstuvwxyz", prefix, i);
}

// The [OLMissions] section of a save text, without the line ends of the file.
std::string OlSection(const std::string& save)
{
    size_t start = save.find("[OLMissions]");
    size_t end = save.find("[Time]", start);
    return start == std::string::npos || end == std::string::npos ? std::string() : save.substr(start, end - start);
}

void TestHundredLinks()
{
    // 100 links in two lists. A save has a success for the first 99, so a launch starts the 100th.
    std::string first;
    std::string second;
    for (int i = 0; i < 100; ++i)
        (i < 50 ? first : second) += LaunchLink(Nick("oll", i));
    UseTestMods({});
    WriteModList("oltest_many1", first);
    WriteModList("oltest_many2", second);
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "links=100 (" + Nick("oll", 0) + ",") && Has(log, "list " + Nick("oll", 99) + " mod=oltest_many2 "),
          "100 links in two lists: all are read, the create line ends its list with '...' (no CRT stop)");
    Login();
    std::string done;
    for (int i = 0; i < 99; ++i)
        done += "done = " + Nick("oll", i) + "\n";
    LoadSave(WriteOlSave("many.fl", done), "99 done");
    NewLog();
    unsigned flid = StartByLaunch("100 links");
    log = NewLog();
    Check(flid != 0 && Has(log, "launch base=Li01_01_Base -> " + Nick("oll", 99) + " gates=ok") &&
              Has(log, Format("start %s flid=%u", Nick("oll", 99).c_str(), flid)),
          "the 100th link starts when the first 99 have a success");
    EndSession();
    NewLog();
}

void TestTwoHundredDone()
{
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    std::string done;
    for (int i = 0; i < 200; ++i)
        done += "done = " + Nick("old", i) + "\n";
    LoadSave(WriteOlSave("done200.fl", done), "200 done lines");
    std::string log = NewLog();
    Check(Has(log, "done=" + Nick("old", 0) + ",") && Has(log, ",... running=-"),
          "load: a done list of 200 is logged with '...' (no CRT stop)");
    std::string saved = ReadFileText(WriteSave("done200b.fl", StoryFree, nullptr));
    log = NewLog();
    Check(CountOf(saved, "\ndone = ") == 200 && Has(saved, "done = " + Nick("old", 0) + "\n") &&
              Has(saved, "done = " + Nick("old", 199) + "\n"),
          "save: all 200 done lines are written");
    Check(Has(log, "save player=1 running=- done=" + Nick("old", 0) + ",") && Has(log, ",... worth="),
          "save: the log line ends the done list with '...' (no CRT stop)");
    EndSession();
    NewLog();

    // A second load and save keep all 200, in the same order.
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    LoadSave(g_saveDir + "done200b.fl", "200 done lines, second load");
    std::string again = ReadFileText(WriteSave("done200c.fl", StoryFree, nullptr));
    Check(!OlSection(saved).empty() && OlSection(again) == OlSection(saved),
          "load and save again: the same 200 done lines in the same order");
    EndSession();
    NewLog();
}

void TestLongNickname()
{
    // 1000 characters: the longest nickname. The game reads at most 1023 characters of a save
    // line, and "running = " has 10.
    const std::string nick = "oln_" + std::string(996, 'q');
    UseTestMods({});
    WriteModList("oltest_long", LaunchLink(nick));
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list " + nick + " mod=oltest_long start=launch"), "a nickname of 1000 characters is read in full");
    Login();
    LoadSave(WriteSave("long0.fl", StoryFree, nullptr), "long nickname");
    unsigned first = StartByLaunch("long nickname");
    std::string path = MakeFreeTimeSaveWithRunning("long1.fl");
    Check(first != 0 && Has(ReadFileText(path), "running = " + nick + "\n"), "save: the running line has the whole nickname");
    EndSession();
    NewLog();

    if (!StartSessionWithMods())
        return Check(false, "second session start");
    Login();
    LoadSave(path, "long nickname, reload");
    log = NewLog();
    unsigned flid = g_nextFlid - 1;
    Check(Has(log, Format("start (reload) %s flid=%u", nick.c_str(), flid)) && Has(log, "rejoin=yes"),
          "load: the reader of Common.dll gives the whole nickname, and the mission runs again");
    ScriptSucceed(flid, 5000);
    std::string saved = ReadFileText(WriteSave("long2.fl", StoryFree, nullptr));
    Check(Has(saved, "\ndone = " + nick + "\n"), "save: the done line has the whole nickname");
    EndSession();
    NewLog();

    if (!StartSessionWithMods())
        return Check(false, "third session start");
    Login();
    LoadSave(g_saveDir + "long2.fl", "long nickname, done");
    NewLog();
    Launch(BaseManhattan);
    Check(Has(NewLog(), Format("launch base=%u phase=idle: no link", BaseManhattan)),
          "load: the long nickname is done, so the link does not start again");
    EndSession();
    NewLog();
}

void TestBadSaveScripts()
{
    // A running mission in the save with a bad script path is dropped, and no script starts.
    const std::string longScript = "missions\\olplugin\\" + std::string(38, 'x') + ".ini";   // 60 characters
    struct BadSave { const char* file; std::string script; const char* reason; } bad[] = {
        {"badlong.fl", longScript, "script path has more than 59 characters"},
        {"badmissing.fl", "missions\\olplugin\\missing.ini", "script file not found"},
        {"badempty.fl", "", "no script path"},
    };
    for (const BadSave& save : bad) {
        if (!StartSession(ModLaunch))
            return Check(false, "session start");
        Login();
        std::string body = "running = olt01\n";
        if (!save.script.empty())
            body += "script = " + save.script + "\n";
        g_calls.clear();
        LoadSave(WriteOlSave(save.file, body), save.file);
        std::string log = NewLog();
        Check(Has(log, Format("load: running=olt01 dropped: %s", save.reason)) && !HasCall("create "),
              Format("load %s: the running mission is dropped (%s), no script created", save.file, save.reason));
        EndSession();
        NewLog();
    }
}

}  // namespace

void TestLimits()
{
    printf("\n== limits: 100 links, 200 done missions, a long nickname, bad script paths in a save\n");
    TestHundredLinks();
    TestTwoHundredDone();
    TestLongNickname();
    TestBadSaveScripts();
}

}  // namespace harness
