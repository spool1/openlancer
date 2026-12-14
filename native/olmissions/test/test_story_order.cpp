// test_story_order.cpp - the plugin follows the story in one session.
//
// A fake Story sends the message order of the game for each change of the story mission:
// a success that opens a window, a success that starts the next mission at once, the success
// of the last story mission, a failure and an abort. After each change, the tests check the
// story mirror of the plugin and its decision at the next launch. The last group shows the ends
// that the plugin does not follow, and a check that runs without its timer.
// Our own code, test use only.

#include <cstdio>
#include <cstring>
#include <string>

#include "harness.h"

namespace harness {
namespace {

// The fixed order of the story, as the fake Story follows it. The plugin has its own copy.
// stage: the stage after the success. gap: the worth gap of the window at that stage, or 0
// when the story starts the next mission at once. next and start: that next mission and the
// stage that the story sets when it starts it.
struct Success {
    const char* mission;
    int         stage;
    double      gap;
    const char* next;
    int         start;
};

const Success kSuccesses[] = {
    {"Mission_01a",  4,     0.0, "Mission_01b",  4},
    {"Mission_01b",  5,  3500.0, nullptr,        0},
    {"Mission_02",   9,  5200.0, nullptr,        0},
    {"Mission_03",  12,  7000.0, nullptr,        0},
    {"Mission_04",  15, 10000.0, nullptr,        0},
    {"Mission_05",  18, 16000.0, nullptr,        0},
    {"Mission_06",  21,     0.0, "Mission_07",  22},
    {"Mission_07",  24, 36000.0, nullptr,        0},
    {"Mission_08",  27, 30000.0, nullptr,        0},
    {"Mission_09",  30,     0.0, "Mission_10",  31},
    {"Mission_10",  33,     0.0, "Mission_11",  34},
    {"Mission_11",  36,     0.0, "Mission_12",  37},
    {"Mission_12",  39,     0.0, "Mission_13",  40},
    {"Mission_13",  42,     0.0, nullptr,        0},
};

// The missions that the story starts when the worth gets to the target in a window.
struct GateStart {
    int         stage;
    const char* mission;
    int         start;
};

const GateStart kGateStarts[] = {
    {5, "Mission_02", 7},   {9, "Mission_03", 10},  {12, "Mission_04", 13}, {15, "Mission_05", 16},
    {18, "Mission_06", 19}, {24, "Mission_08", 25}, {27, "Mission_09", 28},
};

// What the rank update sets at stage 42. Any value of 1 or more.
const int RankMoneyAfterStory = 25000;
const int Reward = 1000;

struct FakeStory {
    std::string mission;   // No_Mission or the story mission
    int         num;       // the stage
    float       delta;     // the worth target, -1 when none
    unsigned    flid;      // the controller of the story mission, 0 when none
    double      gapChange; // a changed story adds this to each gap
};

FakeStory g_story;

double Worth()
{
    return static_cast<double>(g_cash) + static_cast<double>(g_assets);
}

void StoryStart(int stage, const char* mission)
{
    g_story.mission = mission;
    g_story.delta = -1.0f;
    g_rankMoney = 0;
    g_story.num = stage;
    g_story.flid = g_nextFlid++;
}

// The start test of the story on a worth or mission message.
void StoryAdvance(unsigned liveMission)
{
    if (Worth() < static_cast<double>(g_story.delta) || liveMission != 0)
        return;
    for (const GateStart& gate : kGateStarts) {
        if (gate.stage == g_story.num) {
            StoryStart(gate.start, gate.mission);
            return;
        }
    }
}

// The fake Story gets each broadcast before the plugin.
void StoryHook(int msg, const void* data)
{
    if (g_story.delta == -1.0f || g_story.num == 42)
        return;
    if (msg == ol::MsgWorthChanged && *static_cast<const unsigned*>(data) == Player) {
        StoryAdvance(g_msn);
    } else if (msg == ol::MsgMissionChanged) {
        const ol::MissionChanged& changed = *static_cast<const ol::MissionChanged*>(data);
        if (changed.player == Player && changed.mission == 0)
            StoryAdvance(0);
    }
}

void StoryDestroy()
{
    unsigned flid = g_story.flid;
    g_story.flid = 0;
    Broadcast(ol::MsgDestroyed, &flid);
}

void Leave()
{
    ol::MissionChanged leave = {0, Player};
    Broadcast(ol::MsgMissionChanged, &leave);
    g_msn = 0;
}

// The story mission becomes the live mission of the player (the accept).
void StoryJoin()
{
    ol::MissionChanged join = {g_story.flid, Player};
    Broadcast(ol::MsgMissionChanged, &join);
    g_msn = g_story.flid;
}

// The order of the game at a success: the reward, the leave, then the event to the story.
// The story ends the controller of the mission first and then sets its new state.
// otherBeforeLeave: another message comes between the reward and the leave.
void StorySucceed(bool otherBeforeLeave = false)
{
    g_cash += Reward;
    unsigned player = Player;
    Broadcast(ol::MsgWorthChanged, &player);
    if (otherBeforeLeave) {
        unsigned other = Player + 1;
        Broadcast(ol::MsgWorthChanged, &other);
    }
    Leave();
    const Success* success = nullptr;
    for (const Success& row : kSuccesses) {
        if (g_story.mission == row.mission)
            success = &row;
    }
    if (success == nullptr)
        return;
    if (success->stage == 4) {
        // Mission_01a: the story starts Mission_01b at once and keeps the money for the next rank.
        StoryDestroy();
        g_story.num = success->start;
        g_story.mission = success->next;
        g_story.flid = g_nextFlid++;
        return;
    }
    g_story.mission = "No_Mission";
    StoryDestroy();
    g_story.num = success->stage;
    if (success->stage == 42) {
        g_rankMoney = RankMoneyAfterStory;
        return;
    }
    double sum = Worth() + success->gap + g_story.gapChange;
    g_story.delta = static_cast<float>(sum);
    g_rankMoney = static_cast<int>(sum);
    if (success->next != nullptr)
        StoryStart(success->start, success->next);
}

// A failure: the leave only when the mission is live, then the controller ends. The story
// does not change.
void StoryFail()
{
    if (g_msn != 0 && g_msn == g_story.flid)
        Leave();
    StoryDestroy();
}

// The mission gets the abort first and fails. Then the plugin gets the abort message.
void StoryAbort()
{
    ol::AbortData abort = {Player, g_story.flid};
    StoryFail();
    HostMessage(ol::MsgAbortMission, &abort);
}

// Another mission with a reward ends while the story mission waits. The story does not change.
void OtherMissionSucceeds()
{
    unsigned flid = g_nextFlid++;
    ol::MissionChanged join = {flid, Player};
    Broadcast(ol::MsgMissionChanged, &join);
    g_msn = flid;
    g_cash += Reward;
    unsigned player = Player;
    Broadcast(ol::MsgWorthChanged, &player);
    Leave();
    Broadcast(ol::MsgDestroyed, &flid);
}

std::string Mirror()
{
    bool line = g_story.mission != "No_Mission";
    return Format("story(mission=%s line=%d num=%d delta=%.1f)", g_story.mission.c_str(), line ? 1 : 0, g_story.num,
                  static_cast<double>(g_story.delta));
}

// Writes the story state as a save and loads it. Story sets the money for the next rank from
// delta_worth before the plugin reads the save.
void LoadStory(const char* file, const char* mission, int num, float delta, const char* label)
{
    g_story.mission = mission;
    g_story.num = num;
    g_story.delta = delta;
    g_story.gapChange = 0.0;
    g_story.flid = g_story.mission != "No_Mission" ? g_nextFlid++ : 0;
    g_msn = 0;
    g_rankMoney = static_cast<int>(delta);
    std::string block = Format("[StoryInfo]\nship_bought = true\nMission = %s\nMissionNum = %d\ndelta_worth = %f\n"
                               "debug = 0\n\n",
                               mission, num, static_cast<double>(delta));
    LoadSave(WriteSave(file, block.c_str(), nullptr), label);
    std::string log = NewLog();
    Check(Has(log, Mirror()), Format("%s: the load reads %s", label, Mirror().c_str()));
}

void CheckLaunchCloses(const char* gate, const std::string& label)
{
    Launch(BaseManhattan);
    std::string log = NewLog();
    Check(Has(log, Format("decide launch olt01 wait gate=%s", gate)),
          Format("%s: a launch does not start (gate %s)", label.c_str(), gate));
}

// One success of the story order, with the checks of the mirror and of the next launch.
void CheckSuccess(const Success& row)
{
    std::string label = Format("%s success", row.mission);
    StoryJoin();
    StorySucceed();
    FireTimers();
    std::string log = NewLog();
    const char* outcome = row.stage == 42           ? "story check: success of the last story mission"
                          : row.next != nullptr ? "story check: success, the next story mission starts at once"
                                                  : "story check: success, a window opens";
    Check(Has(log, "reward_first=yes check=timer") && Has(log, outcome),
          Format("%s: the check finds '%s'", label.c_str(), outcome + strlen("story check: ")));
    Check(Has(log, Mirror()), Format("%s: the mirror is %s", label.c_str(), Mirror().c_str()));

    if (row.next != nullptr) {
        CheckLaunchCloses("story_mission", label);
        return;
    }
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 start gate=open base=Li01_01_Base timer=3.0"),
          Format("%s: in the window at stage %d a launch starts the mission timer", label.c_str(), row.stage));
    if (row.stage == 42) {
        FireTimers();
        Check(HasCall("create dll=Content.dll name=GenericMission"),
              Format("%s: after the story the plugin starts its mission", label.c_str()));
        return;
    }
    // The player gets to the worth target. The story starts its next mission first.
    g_cash += static_cast<int>(static_cast<double>(g_story.delta) - Worth()) + 1;
    unsigned player = Player;
    Broadcast(ol::MsgWorthChanged, &player);
    log = NewLog();
    Check(Has(log, Format("story starts a mission at gate %d (worth", row.stage)) &&
              Has(log, Format("mission=%s num=%d", g_story.mission.c_str(), g_story.num)),
          Format("%s: the plugin sees that the story starts %s at stage %d", label.c_str(), g_story.mission.c_str(),
                 g_story.num));
    FireTimers();
    log = NewLog();
    Check(Has(log, "decide timer olt01 wait gate=story_mission"),
          Format("%s: the mission timer then does not start (gate story_mission)", label.c_str()));
}

void TestOrderInOneSession()
{
    printf("\n== story order: from a new game to after the story in one session\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;
    g_assets = 13350.75f;   // a worth with a fraction: the money for the next rank has no fraction
    LoadStory("order.fl", "Mission_01a", 1, -1.0f, "new game");
    CheckLaunchCloses("story_mission", "Mission_01a");
    for (const Success& row : kSuccesses)
        CheckSuccess(row);
    EndSession();
    NewLog();
}

void TestNoSuccess()
{
    printf("\n== story order: a failure, an abort and other ends change nothing until the next load\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;

    LoadStory("fail02.fl", "Mission_02", 8, -1.0f, "Mission_02");
    OtherMissionSucceeds();
    FireTimers();
    std::string log = NewLog();
    Check(Has(log, "story check: no success") && Has(log, Mirror()),
          "another mission with a reward ends while Mission_02 waits: no change");
    StoryJoin();
    StoryFail();
    FireTimers();
    log = NewLog();
    Check(Has(log, "reward_first=no") && Has(log, "story check: no success") && Has(log, Mirror()),
          "Mission_02 fails: no success, the mirror keeps Mission_02");
    CheckLaunchCloses("story_mission", "Mission_02 failure");

    LoadStory("fail10.fl", "Mission_10", 31, -1.0f, "Mission_10");
    StoryJoin();
    StoryFail();
    FireTimers();
    log = NewLog();
    Check(Has(log, "story check: no success") && Has(log, "story(mission=Mission_10 line=1 num=31"),
          "Mission_10 fails: the mirror keeps Mission_10, not the next mission");
    CheckLaunchCloses("story_mission", "Mission_10 failure");

    LoadStory("fail06.fl", "Mission_06", 19, -1.0f, "Mission_06 not live");
    StoryFail();
    FireTimers();
    log = NewLog();
    Check(!Has(log, "story end seen") && !Has(log, "story check"),
          "a story mission that is not live fails: no leave, so no check");
    CheckLaunchCloses("story_mission", "Mission_06 failure");

    LoadStory("abort04.fl", "Mission_04", 14, -1.0f, "Mission_04");
    StoryJoin();
    StoryAbort();
    FireTimers();
    log = NewLog();
    Check(Has(log, "abort mission=") && Has(log, "story check: abort") && Has(log, Mirror()),
          "Mission_04 is aborted: the check sees the abort, the mirror keeps Mission_04");
    CheckLaunchCloses("story_mission", "Mission_04 abort");

    LoadStory("changed03.fl", "Mission_03", 11, -1.0f, "Mission_03 in a changed story");
    g_story.gapChange = 1.0;
    StoryJoin();
    StorySucceed();
    FireTimers();
    log = NewLog();
    Check(Has(log, "story check: not sure") && Has(log, "line=1"),
          "a window with another worth gap: the plugin is not sure and keeps the story mission");
    CheckLaunchCloses("story_mission", "Mission_03 in a changed story");
    // After "not sure", the plugin follows no end until the next load. The next end looks like
    // a success of Mission_03, and the money for the next rank is the value of window 12 that
    // the check expects. If the plugin followed this end, the check would open window 12.
    OtherMissionSucceeds();
    g_rankMoney = static_cast<int>(Worth() + 7000.0);
    FireTimers();
    log = NewLog();
    Check(!Has(log, "story end seen") && !Has(log, "story check"),
          "after 'not sure', a later end with the expected money for the next rank: no check and no window");
    CheckLaunchCloses("story_mission", "a later end after 'not sure'");
    EndSession();
    NewLog();
}

void TestFollowAtOnce()
{
    printf("\n== story order: the gates use the new stage at once\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;
    LoadStory("once05.fl", "Mission_05", 17, -1.0f, "Mission_05");
    StoryJoin();
    StorySucceed();
    Launch(BaseManhattan);
    std::string log = NewLog();
    size_t check = log.find("story check: success, a window opens");
    size_t launch = log.find("decide launch olt01 start gate=open base=Li01_01_Base timer=3.0");
    Check(check != std::string::npos && launch != std::string::npos && check < launch,
          "a launch before the check timer runs the check first and starts the mission timer in window 18");
    FireTimers();
    log = NewLog();
    Check(!Has(log, "story check"), "the check timer later finds no check to run");
    EndSession();
    NewLog();

    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;
    LoadStory("rank12.fl", "No_Mission", 12, 30000.0f, "window 12");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 start gate=open base=Li01_01_Base timer=3.0"),
          "window 12, worth below the target: a launch starts the mission timer");
    g_rankMoney = 0;   // the story started a mission, and the plugin did not see its test
    FireTimers();
    log = NewLog();
    Check(Has(log, "story starts a mission at gate 12 (rank money") && Has(log, "decide timer olt01 wait gate=story_mission"),
          "the money for the next rank shows a story start: the mission timer does not start");
    EndSession();
    NewLog();
}

// The ends that the plugin does not follow, and the paths around the check.
void TestFollowLimits()
{
    printf("\n== story order: ends that the plugin does not follow, and a check without its timer\n");
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;

    // A save with a story mission at stage 42. At that stage the rank update sets the money for
    // the next rank after each change of worth, so that money tells nothing about the story.
    LoadStory("late13.fl", "Mission_13", 42, -1.0f, "Mission_13 at stage 42");
    g_rankMoney = RankMoneyAfterStory;
    OtherMissionSucceeds();
    FireTimers();
    std::string log = NewLog();
    Check(!Has(log, "story end seen") && !Has(log, "story check"),
          "Mission_13 at stage 42 and another mission ends: the plugin does not follow the end");
    CheckLaunchCloses("story_mission", "Mission_13 at stage 42");

    // A story mission that is not in the fixed order.
    LoadStory("generic.fl", "GenericMission", 20, -1.0f, "a story mission not in the fixed order");
    OtherMissionSucceeds();
    FireTimers();
    log = NewLog();
    Check(Has(log, "story check: the story mission is not in the fixed order") &&
              Has(log, "no start until the next load") && Has(log, Mirror()),
          "a story mission that is not in the fixed order: the check keeps the story mission");
    CheckLaunchCloses("story_mission", "a story mission not in the fixed order");
    OtherMissionSucceeds();
    FireTimers();
    log = NewLog();
    Check(!Has(log, "story end seen"), "then the plugin follows no end until the next load");

    // The check timer does not start. The next gate check runs the check.
    LoadStory("timer05.fl", "Mission_05", 17, -1.0f, "Mission_05 with no check timer");
    StoryJoin();
    g_timerResult = 1;
    StorySucceed();
    g_timerResult = 0;
    FireTimers();
    log = NewLog();
    Check(Has(log, "reward_first=yes check=next gate check") && !Has(log, "story check"),
          "Mission_05 succeeds and the check timer does not start: no check yet");
    Launch(BaseManhattan);
    log = NewLog();
    size_t check = log.find("story check: success, a window opens");
    size_t launch = log.find("decide launch olt01 start gate=open base=Li01_01_Base timer=3.0");
    Check(check != std::string::npos && launch != std::string::npos && check < launch && Has(log, Mirror()),
          "the next launch runs the check first and starts the mission timer in window 18");
    EndSession();
    NewLog();

    // A direct follow that the plugin misses: another message comes between the reward and the
    // leave. Each mission of the chain opens the same window, so the next success opens it.
    if (!StartSession(ModLaunch))
        return Check(false, "session start");
    Login();
    g_storyHook = StoryHook;
    LoadStory("miss06.fl", "Mission_06", 19, -1.0f, "Mission_06 with a missed follow");
    StoryJoin();
    StorySucceed(true);
    FireTimers();
    log = NewLog();
    Check(Has(log, "reward_first=no") && Has(log, "story check: no success") &&
              Has(log, "story(mission=Mission_06 line=1 num=19"),
          "Mission_06 succeeds with another message before the leave: the mirror keeps Mission_06");
    CheckLaunchCloses("story_mission", "Mission_06 with a missed follow");
    StoryJoin();
    StorySucceed();
    FireTimers();
    log = NewLog();
    Check(Has(log, "story check: success, a window opens") && Has(log, Mirror()) && Has(log, "num=24"),
          "Mission_07 then succeeds: the plugin opens window 24");
    Launch(BaseManhattan);
    log = NewLog();
    Check(Has(log, "decide launch olt01 start gate=open base=Li01_01_Base timer=3.0"), "in window 24 a launch starts the mission timer");
    EndSession();
    NewLog();
}

}  // namespace

void TestStoryOrder()
{
    TestOrderInOneSession();
    TestNoSuccess();
    TestFollowAtOnce();
    TestFollowLimits();
}

}  // namespace harness
