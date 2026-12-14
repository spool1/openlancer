// test_link_gates.cpp - the tests of the start gates of a link: each gate open and closed, the
// first closed gate in the decision line, the test key, a chain of "after" lines, and a new
// mission that starts again after a failure or an abort.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

const char* const Script = "missions\\olplugin\\olt01.ini";
const char* const ListMod = "oltest_gates";
const char* const TestNote = "test=true (the gates done, window, after and worth do not apply)";

// A launch link at Manhattan. keys holds the other lines, also first_window.
std::string LaunchLink(const char* nick, const std::string& keys)
{
    return Format("[OLMission]\nnickname = %s\nscript = %s\nstart = launch\nbase = Li01_01_Base\n", nick, Script) +
           keys + "\n";
}

// A job-board link at Manhattan. A launch does not pick it.
std::string JobBoardLink(const char* nick)
{
    return Format("[OLMission]\nnickname = %s\nscript = %s\nstart = jobboard\nbase = Li01_01_Base\n"
                  "first_window = after_m01\noffer_title = 1\noffer_text = 2\noffer_briefing = 3\noffer_icon = 1\n\n",
                  nick, Script);
}

// Starts a session with only this list in DATA\MODS, and logs in.
bool StartWithList(const std::string& list)
{
    UseTestMods({});
    WriteModList(ListMod, list);
    if (!StartSessionWithMods()) {
        Check(false, "session start with the gate list");
        return false;
    }
    Login();
    NewLog();
    return true;
}

// Loads a save with no story mission at this stage, and with these done lines. Below stage 42,
// the worth target of the story is far above the worth of the player. So the story does not
// start its next mission.
void LoadWindow(const char* name, int stage, const std::string& done = std::string())
{
    bool afterStory = stage == 42;
    g_rankMoney = afterStory ? 0 : 50000;   // the game sets the money for the next rank at a load
    std::string story = Format("[StoryInfo]\nship_bought = true\nMission = No_Mission\nMissionNum = %d\n"
                               "delta_worth = %f\ndebug = 0\n\n",
                               stage, afterStory ? -1.0 : 50000.0);
    LoadSave(WriteOlSave(name, done, story.c_str()), name);
    NewLog();
}

std::string LaunchLog()
{
    Launch(BaseManhattan);
    return NewLog();
}

std::string Start(const char* nick)
{
    return Format("decide launch %s start gate=open base=Li01_01_Base", nick);
}

std::string Wait(const char* nick, const char* gate)
{
    return Format("decide launch %s wait gate=%s", nick, gate);
}

// Stops a start that waits for its timer: the player is in another system when the timer comes.
void CancelStart()
{
    g_system = SystemOther;
    FireTimers();
    g_system = SystemLi01;
    NewLog();
}

// Runs the start timer. Returns the id of the new script, or 0.
unsigned FireStart()
{
    g_calls.clear();
    FireTimers();
    NewLog();
    return HasCall("create dll=Content.dll name=GenericMission") ? g_nextFlid - 1 : 0;
}

void TestSharedGates()
{
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("shared.fl", StoryFree, nullptr), "shared gates");
    NewLog();
    g_single = false;
    Check(Has(LaunchLog(), Wait("olt01", "single_player")), "single_player: closed when the game is not single player");
    g_single = true;
    Check(Has(LaunchLog(), Start("olt01")), "single_player: open in a single-player game, the launch starts the timer");
    Check(Has(LaunchLog(), Wait("olt01", "other_mission")),
          "other_mission: a second launch while the start timer waits does not start");
    Check(FireStart() != 0, "other_mission: the first start timer then starts the mission");
    EndSession();
    NewLog();
}

void TestWindowGate()
{
    if (!StartWithList(LaunchLink("olg_win", "first_window = after_m03\nlast_window = after_m05\n")))
        return;
    LoadWindow("win09.fl", 9);
    Check(Has(LaunchLog(), Wait("olg_win", "window") + " stage=9 base=Li01_01_Base"),
          "window: closed at stage 9, before the first window after_m03");
    LoadWindow("win12.fl", 12);
    Check(Has(LaunchLog(), Start("olg_win")), "window: open at stage 12, the first window");
    CancelStart();
    LoadWindow("win18.fl", 18);
    Check(Has(LaunchLog(), Start("olg_win")), "window: open at stage 18, the last window");
    CancelStart();
    LoadWindow("win24.fl", 24);
    Check(Has(LaunchLog(), Wait("olg_win", "window") + " stage=24"), "window: closed at stage 24, after the last window");
    LoadWindow("win42.fl", 42);
    Check(Has(LaunchLog(), Wait("olg_win", "window") + " stage=42"), "window: closed after the story, outside the windows");
    EndSession();
    NewLog();
}

void TestWorthGate()
{
    if (!StartWithList(LaunchLink("olg_worth", "first_window = after_m01\nworth_min = 20000\n")))
        return;
    LoadWindow("worth.fl", 42);
    Check(Has(LaunchLog(), Wait("olg_worth", "worth") + " worth=13850.0 worth_min=20000"),
          "worth: closed when the worth is below worth_min");
    g_cash = 20000 - 13350;
    Check(Has(LaunchLog(), Start("olg_worth")), "worth: open when the worth is equal to worth_min");
    g_cash = 500;
    FireTimers();
    Check(Has(NewLog(), "decide timer olg_worth wait gate=worth worth=13850.0 worth_min=20000"),
          "worth: the start timer checks the gate again and does not start");
    g_cash = 30000;
    Check(Has(LaunchLog(), Start("olg_worth")), "worth: open when the worth is above worth_min");
    CancelStart();
    EndSession();
    NewLog();
}

void TestFirstClosedGate()
{
    std::string list =
        LaunchLink("olg_all", "first_window = after_m03\nlast_window = after_m03\nafter = olg_other\nworth_min = 30000\n") +
        JobBoardLink("olg_other");
    if (!StartWithList(list))
        return;
    LoadWindow("all1.fl", 42, "done = olg_all\n");
    Check(Has(LaunchLog(), Wait("olg_all", "done") + " base=Li01_01_Base"),
          "first closed gate: done, window, after and worth are closed, the line names done");
    LoadWindow("all2.fl", 42);
    Check(Has(LaunchLog(), Wait("olg_all", "window") + " stage=42"),
          "first closed gate: window, after and worth are closed, the line names window");
    LoadWindow("all3.fl", 12);
    Check(Has(LaunchLog(), Wait("olg_all", "after") + " after=olg_other"),
          "after: closed while a mission of the after lines has no success");
    LoadWindow("all4.fl", 12, "done = olg_other\n");
    Check(Has(LaunchLog(), Wait("olg_all", "worth") + " worth=13850.0 worth_min=30000"),
          "after: open when each mission of the after lines has a success, then worth closes");
    g_msn = 999;
    Check(Has(LaunchLog(), Wait("olg_all", "live_mission")), "first closed gate: a shared gate comes before the gates of the link");
    g_msn = 0;
    g_cash = 40000;
    Check(Has(LaunchLog(), Wait("olg_all", "story_next")),
          "first closed gate: story_next closes when the story can start its next mission");
    g_cash = 30000;
    Check(Has(LaunchLog(), Start("olg_all")), "all gates open: the launch starts the timer");
    CancelStart();
    EndSession();
    NewLog();
}

void TestChain()
{
    // The list order is C, B, A. The first link with all gates open starts, so the order does
    // not change the chain.
    std::string list = LaunchLink("olg_c", "first_window = after_m01\nafter = olg_b\n") +
                       LaunchLink("olg_b", "first_window = after_m01\nafter = olg_a\n") +
                       LaunchLink("olg_a", "first_window = after_m01\n");
    if (!StartWithList(list))
        return;
    LoadWindow("chain.fl", 42);
    Check(Has(LaunchLog(), Start("olg_a")), "chain: olg_a starts first, because olg_b and olg_c wait for after");
    unsigned flid = FireStart();
    Check(flid != 0, "chain: the timer starts olg_a");
    Check(Has(LaunchLog(), Wait("olg_c", "live_mission")),
          "chain: while olg_a runs, a shared gate closes, and the line names the first link of the base");
    ScriptSucceed(flid, 1000);
    Check(Has(LaunchLog(), Start("olg_b")), "chain: after the success of olg_a, olg_b starts");
    flid = FireStart();
    ScriptSucceed(flid, 1000);
    Check(Has(LaunchLog(), Start("olg_c")), "chain: after the success of olg_b, olg_c starts");
    flid = FireStart();

    // Only a success ends a new mission.
    ScriptFail(flid);
    Check(Has(LaunchLog(), Start("olg_c")), "a failed mission starts again");
    flid = FireStart();
    ScriptFail(flid);
    ol::AbortData abort = {Player, flid};
    HostMessage(ol::MsgAbortMission, &abort);
    Check(Has(LaunchLog(), Start("olg_c")), "an aborted mission starts again");
    flid = FireStart();
    ScriptSucceed(flid, 1000);
    Check(Has(LaunchLog(), Wait("olg_c", "done")), "chain: all three have a success, the line names the first link, gate done");
    EndSession();
    NewLog();

    // When no link is open, the line names the first link that has no success.
    list = LaunchLink("olg_first", "first_window = after_m01\n") +
           LaunchLink("olg_second", "first_window = after_m03\nlast_window = after_m03\nafter = olg_first\n");
    if (!StartWithList(list))
        return;
    LoadWindow("named.fl", 42, "done = olg_first\n");
    Check(Has(LaunchLog(), Wait("olg_second", "window") + " stage=42"),
          "no link open: the line names the first link that has no success, not a done link");
    EndSession();
    NewLog();
}

void TestTestKey()
{
    std::string list = LaunchLink("olg_test", "first_window = after_m03\nlast_window = after_m03\nafter = olg_other\n"
                                              "worth_min = 1000000\ntest = true\n") +
                       JobBoardLink("olg_other");
    if (!StartWithList(list))
        return;
    LoadWindow("testkey.fl", 42, "done = olg_test\n");
    std::string log = LaunchLog();
    Check(Has(log, Start("olg_test")) && Has(log, TestNote),
          "test key: done, window, after and worth are closed, the test link starts, and the line tells it");
    g_calls.clear();
    FireTimers();
    log = NewLog();
    Check(Has(log, "decide timer olg_test start gate=open") && Has(log, TestNote) &&
              HasCall("create dll=Content.dll name=GenericMission"),
          "test key: the start timer also skips the four gates");
    unsigned flid = g_nextFlid - 1;
    log = LaunchLog();
    Check(Has(log, Wait("olg_test", "live_mission")) && Has(log, TestNote), "test key: the shared gates still apply");
    ScriptSucceed(flid, 0);
    std::string saved = OlSection(ReadFileText(WriteSave("testkeydone.fl", StoryFree, nullptr)));
    Check(CountOf(saved, "done = olg_test\n") == 1, "test key: a second success of the test link gives one done line");
    Check(Has(LaunchLog(), Start("olg_test")), "test key: a test link starts again after a success");
    CancelStart();
    EndSession();
    NewLog();
}

}  // namespace

void TestLinkGates()
{
    printf("\n== link gates and the decision line\n");
    TestSharedGates();
    TestWindowGate();
    TestWorthGate();
    TestFirstClosedGate();
    TestChain();
    TestTestKey();
}

}  // namespace harness
