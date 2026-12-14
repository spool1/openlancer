// scenarios.cpp - the runner of the shared scenario file, tests/parity/olmissions-scenarios.json.
//
// The file is engine-neutral, and its "about" field tells the format. The harness runs each
// scenario against the plugin. The tests of the mission lists in OpenLancer Play can run the
// same file, so that both give the same decisions. For each message of a scenario, the runner
// drives the fake world and the plugin. Then it compares the decision lines of the plugin log
// and the [OLMissions] section of a save with the file. A scenario stops at its first failed
// step, and the runner continues with the next scenario.
// Our own code, test use only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cctype>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <iterator>
#include <map>
#include <set>
#include <string>
#include <vector>

#include "harness.h"
#include "json.h"

namespace harness {
namespace {

using Kind = JsonValue::Kind;

// The gates of the plugin in the order of its check (olmissions.cpp, enum Gate). The file
// must name the same gates in the same order.
const char* const kGateOrder[] = {"single_player", "story_mission", "live_mission", "story_next", "other_mission",
                                  "done",          "window",        "after",        "worth",      "system"};
const char* const kEvents[] = {"launch", "timer", "base_enter", "accept"};
const char* const NoMission = "No_Mission";
const unsigned OfferKind = 3;

// The systems of the fake world. Each session starts in StartSystem.
const char* const StartSystem = "Oltest_System";
const char* const OtherSystem = "Oltest_Other_System";

// The fake story of the scenarios. A scenario gives its values at a load and at the end of a
// story mission. The fake story starts its next mission as the story of the game does: at a
// worth or mission message, when no mission is live and the worth is at the target or above.
struct FakeStory {
    std::string mission = NoMission;
    int         stage = 0;
    float       target = -1.0f;   // delta_worth. -1 when the story waits for no worth.
    unsigned    flid = 0;         // the controller of the story mission. 0 when it has none.
    std::string nextMission;      // the mission that the story starts at the target
    int         nextStage = 0;
};

FakeStory g_story;

double WorldWorth()
{
    return static_cast<double>(g_cash) + static_cast<double>(g_assets);
}

void StoryHook(int msg, const void* data)
{
    unsigned live = 0;
    if (msg == ol::MsgWorthChanged && *static_cast<const unsigned*>(data) == Player) {
        live = g_msn;
    } else if (msg == ol::MsgMissionChanged) {
        const ol::MissionChanged& changed = *static_cast<const ol::MissionChanged*>(data);
        if (changed.player != Player || changed.mission != 0)
            return;
    } else {
        return;
    }
    if (g_story.mission != NoMission || g_story.target == -1.0f || g_story.nextMission.empty() || live != 0 ||
        WorldWorth() < static_cast<double>(g_story.target))
        return;
    // A story start sets the money for the next rank to 0.
    g_story.mission = g_story.nextMission;
    g_story.stage = g_story.nextStage;
    g_story.target = -1.0f;
    g_story.nextMission.clear();
    g_story.flid = g_nextFlid++;
    g_rankMoney = 0;
}

std::string StoryBlock(const FakeStory& story)
{
    return Format("[StoryInfo]\nship_bought = true\nMission = %s\nMissionNum = %d\ndelta_worth = %f\ndebug = 0\n\n",
                  story.mission.c_str(), story.stage, static_cast<double>(story.target));
}

void Leave()
{
    ol::MissionChanged leave = {0, Player};
    Broadcast(ol::MsgMissionChanged, &leave);
    g_msn = 0;
}

void DestroyStoryMission()
{
    unsigned flid = g_story.flid;
    g_story.flid = 0;
    Broadcast(ol::MsgDestroyed, &flid);
}

std::string Join(const std::vector<std::string>& items, const char* separator)
{
    std::string text;
    for (size_t i = 0; i < items.size(); ++i)
        text += (i > 0 ? separator : "") + items[i];
    return text;
}

std::vector<std::string> SplitLines(const std::string& text)
{
    std::vector<std::string> lines;
    size_t start = 0;
    while (start < text.size()) {
        size_t end = text.find('\n', start);
        if (end == std::string::npos)
            end = text.size();
        lines.push_back(text.substr(start, end - start));
        start = end + 1;
    }
    return lines;
}

std::vector<std::string> Words(const std::string& text)
{
    std::vector<std::string> words;
    size_t start = 0;
    while (start < text.size()) {
        size_t end = text.find(' ', start);
        if (end == std::string::npos)
            end = text.size();
        if (end > start)
            words.push_back(text.substr(start, end - start));
        start = end + 1;
    }
    return words;
}

// The text of a plugin log line after its time and process id.
std::string LogText(const std::string& line)
{
    size_t pid = line.find(" pid=");
    size_t space = pid == std::string::npos ? std::string::npos : line.find(' ', pid + 1);
    return space == std::string::npos ? std::string() : line.substr(space + 1);
}

// The decision lines of the log in the form of the file: "<event> <link> <action> gate=<gate>".
std::vector<std::string> Decisions(const std::string& logText)
{
    std::vector<std::string> decisions;
    for (const std::string& line : SplitLines(logText)) {
        std::vector<std::string> words = Words(LogText(line));
        if (words.size() >= 5 && words[0] == "decide")
            decisions.push_back(Join({words[1], words[2], words[3], words[4]}, " "));
    }
    return decisions;
}

// The lines of the [OLMissions] section of a save, with no empty line and no header.
std::vector<std::string> SectionLines(const std::string& save)
{
    std::vector<std::string> lines;
    bool inSection = false;
    for (const std::string& line : SplitLines(save)) {
        if (!line.empty() && line[0] == '[')
            inSection = line == "[OLMissions]";
        else if (inSection && !line.empty())
            lines.push_back(line);
    }
    return lines;
}

bool ValidFolderName(const std::string& name)
{
    if (name.empty())
        return false;
    for (char c : name) {
        if (!isalnum(static_cast<unsigned char>(c)) && c != '-' && c != '_')
            return false;
    }
    return true;
}

// One scenario of the file.
class Scenario {
public:
    Scenario(const JsonValue& data, const std::string& name, const std::set<std::string>& gates)
        : data_(data), name_(name), gates_(gates) {}

    // Returns true when each step passes.
    bool Run();

private:
    struct Saved {
        bool        made = false;
        std::string path;
        FakeStory   story;
        int         cash = 0;
    };

    bool Error(const JsonValue& at, const std::string& what);
    bool Keys(const JsonValue& object, std::initializer_list<const char*> allowed);
    bool Text(const JsonValue& object, const char* key, std::string& out);
    bool Int(const JsonValue& object, const char* key, int& out);
    bool TextList(const JsonValue& object, const char* key, std::vector<std::string>& out);

    bool Prepare();
    void Clean();
    bool Step(const JsonValue& step, int number);
    bool ExpectedDecisions(const JsonValue& step, std::vector<std::string>& out);
    bool ReadStory(const JsonValue& story, bool atLoad, FakeStory& out, double& gap);
    bool BaseOf(const JsonValue& step, unsigned& base);

    bool DoLogin(const JsonValue& step);
    bool DoLoad(const JsonValue& step, const std::string& label);
    bool DoLaunch(const JsonValue& step);
    bool DoBaseEnter(const JsonValue& step);
    bool DoOfferAccept(const JsonValue& step);
    bool DoWorth(const JsonValue& step);
    bool DoSet(const JsonValue& step);
    bool DoStoryAccept(const JsonValue& step);
    bool DoStoryEnd(const JsonValue& step);
    bool DoSuccess(const JsonValue& step);
    bool DoFailure(const JsonValue& step);
    bool DoSave(const JsonValue& step, const std::string& label);

    const JsonValue&               data_;
    std::string                    name_;
    const std::set<std::string>&   gates_;
    std::vector<std::string>       stubs_;
    bool                           session_ = false;
    std::map<std::string, unsigned> offers_;   // the offer id of each link, from the plugin log
    Saved                          last_;
};

bool Scenario::Error(const JsonValue& at, const std::string& what)
{
    Check(false, Format("scenario %s, line %d of the file: %s", name_.c_str(), at.line, what.c_str()));
    return false;
}

bool Scenario::Keys(const JsonValue& object, std::initializer_list<const char*> allowed)
{
    if (object.kind != Kind::Object)
        return Error(object, "an object is necessary here");
    for (const std::string& key : object.keys) {
        bool known = false;
        for (const char* name : allowed)
            known = known || key == name;
        if (!known)
            return Error(object, "unknown key \"" + key + "\"");
    }
    return true;
}

bool Scenario::Text(const JsonValue& object, const char* key, std::string& out)
{
    const JsonValue* value = object.Find(key);
    if (value == nullptr || value->kind != Kind::String || value->text.empty())
        return Error(object, Format("\"%s\" must be a text that is not empty", key));
    out = value->text;
    return true;
}

bool Scenario::Int(const JsonValue& object, const char* key, int& out)
{
    const JsonValue* value = object.Find(key);
    if (value == nullptr || value->kind != Kind::Number || std::floor(value->number) != value->number ||
        std::fabs(value->number) > 2147483647.0)
        return Error(object, Format("\"%s\" must be a whole number", key));
    out = static_cast<int>(value->number);
    return true;
}

bool Scenario::TextList(const JsonValue& object, const char* key, std::vector<std::string>& out)
{
    const JsonValue* value = object.Find(key);
    if (value == nullptr || value->kind != Kind::Array)
        return Error(object, Format("\"%s\" must be a list of texts", key));
    out.clear();
    for (const JsonValue& item : value->items) {
        if (item.kind != Kind::String)
            return Error(item, Format("each item of \"%s\" must be a text", key));
        out.push_back(item.text);
    }
    return true;
}

// Writes the mission list of each mod folder and a stub script for each script path. The fake
// Server.dll does not read a script. The plugin only checks that the file exists.
bool Scenario::Prepare()
{
    if (!UseTestMods({}))
        return Error(data_, "clear DATA\\MODS");
    const JsonValue* lists = data_.Find("lists");
    if (lists == nullptr || lists->kind != Kind::Object || lists->keys.empty())
        return Error(data_, "\"lists\" must be an object with one list of lines for each mod folder");
    for (size_t i = 0; i < lists->keys.size(); ++i) {
        if (!ValidFolderName(lists->keys[i]))
            return Error(lists->items[i], "a mod folder name has characters other than letters, digits, '-' and '_'");
        std::vector<std::string> lines;
        if (!TextList(*lists, lists->keys[i].c_str(), lines))
            return false;
        WriteModList(lists->keys[i], Join(lines, "\n") + "\n");
    }
    std::vector<std::string> scripts;
    if (!TextList(data_, "scripts", scripts))
        return false;
    for (const std::string& script : scripts) {
        if (script.empty() || script.find("..") != std::string::npos || script.find(':') != std::string::npos ||
            script[0] == '\\' || script[0] == '/')
            return Error(data_, "a script path must be a path below DATA: " + script);
        std::string path = g_dataDir + script;
        for (size_t at = path.find_first_of("\\/", g_dataDir.size()); at != std::string::npos;
             at = path.find_first_of("\\/", at + 1))
            CreateDirectoryA(path.substr(0, at).c_str(), nullptr);
        WriteTextFile(path, "; A stub mission script of a scenario. The fake Server.dll does not read it.\n");
        stubs_.push_back(path);
    }
    return true;
}

void Scenario::Clean()
{
    if (session_)
        EndSession();
    session_ = false;
    NewLog();
    for (const std::string& stub : stubs_)
        DeleteFileA(stub.c_str());
    UseTestMods({});
}

bool Scenario::Run()
{
    printf("\n== scenario %s\n", name_.c_str());
    int failsBefore = g_fail;
    NewLog();
    const JsonValue* steps = data_.Find("steps");
    if (!Keys(data_, {"name", "about", "lists", "scripts", "steps"})) {
        // Keys wrote the error.
    } else if (data_.Find("about") == nullptr) {
        Error(data_, "\"about\" is missing");
    } else if (steps == nullptr || steps->kind != Kind::Array || steps->items.empty()) {
        Error(data_, "\"steps\" must be a list of messages that is not empty");
    } else if (Prepare()) {
        for (size_t i = 0; i < steps->items.size(); ++i) {
            if (!Step(steps->items[i], static_cast<int>(i) + 1))
                break;
        }
    }
    Clean();
    return g_fail == failsBefore;
}

bool Scenario::ExpectedDecisions(const JsonValue& step, std::vector<std::string>& out)
{
    out.clear();
    if (step.Find("decide") == nullptr)
        return true;
    if (!TextList(step, "decide", out))
        return false;
    for (const std::string& decision : out) {
        std::vector<std::string> words = Words(decision);
        bool ok = words.size() == 4 && Join(words, " ") == decision;
        bool event = false;
        for (const char* name : kEvents)
            event = event || (ok && words[0] == name);
        std::string gate = ok && words[3].compare(0, 5, "gate=") == 0 ? words[3].substr(5) : std::string();
        bool open = gate == "open";
        ok = ok && event && (open || gates_.count(gate) == 1) &&
             (words[2] == "wait" ? !open : open && (words[2] == "start" || words[2] == "offer"));
        if (!ok)
            return Error(step, "a decision must be \"<event> <link> start|offer|wait gate=<gate>\" with a known event "
                               "and gate, and gate=open only for start and offer: " + decision);
    }
    return true;
}

bool Scenario::Step(const JsonValue& step, int number)
{
    std::string msg;
    if (step.kind != Kind::Object)
        return Error(step, "each step must be an object");
    if (!Text(step, "msg", msg))
        return false;
    std::string label = Format("%s step %d %s", name_.c_str(), number, msg.c_str());
    std::vector<std::string> expected;
    if (!ExpectedDecisions(step, expected))
        return false;
    if (msg != "login" && msg != "load" && !session_)
        return Error(step, "a login must come first");

    bool ok = false;
    bool saveChecked = true;
    if (msg == "login")
        ok = DoLogin(step);
    else if (msg == "load")
        ok = DoLoad(step, label);
    else if (msg == "launch")
        ok = DoLaunch(step);
    else if (msg == "base_enter")
        ok = DoBaseEnter(step);
    else if (msg == "offer_accept")
        ok = DoOfferAccept(step);
    else if (msg == "timer")
        ok = Keys(step, {"msg", "decide", "about"}) && (FireTimers(), true);
    else if (msg == "worth")
        ok = DoWorth(step);
    else if (msg == "set")
        ok = DoSet(step);
    else if (msg == "story_accept")
        ok = DoStoryAccept(step);
    else if (msg == "story_end")
        ok = DoStoryEnd(step);
    else if (msg == "success")
        ok = DoSuccess(step);
    else if (msg == "failure")
        ok = DoFailure(step);
    else if (msg == "save")
        saveChecked = ok = DoSave(step, label);
    else
        return Error(step, "unknown message \"" + msg + "\"");
    if (!ok)
        return false;

    std::string logText = NewLog();
    for (const std::string& line : SplitLines(logText)) {
        std::vector<std::string> words = Words(LogText(line));
        unsigned id = 0;
        if (words.size() >= 5 && words[0] == "offer" && words[1] == "create" &&
            sscanf_s(words[4].c_str(), "id=0x%X", &id) == 1)
            offers_[words[2]] = id;
    }
    std::vector<std::string> decisions = Decisions(logText);
    bool same = decisions == expected;
    Check(same, Format("%s: decisions [%s]", label.c_str(), Join(decisions, ", ").c_str()));
    if (!same)
        printf("     expected [%s]\n", Join(expected, ", ").c_str());
    return same && saveChecked;
}

// mission, stage, and at a load delta_worth, else gap. next_mission and next_stage name the
// mission that the story starts when the worth gets to the target.
bool Scenario::ReadStory(const JsonValue& story, bool atLoad, FakeStory& out, double& gap)
{
    out = FakeStory();
    gap = 0.0;
    if (!Keys(story, {"mission", "stage", atLoad ? "delta_worth" : "gap", "next_mission", "next_stage"}) ||
        !Text(story, "mission", out.mission) || !Int(story, "stage", out.stage))
        return false;
    const char* number = atLoad ? "delta_worth" : "gap";
    const JsonValue* value = story.Find(number);
    bool window = out.mission == NoMission;
    if (atLoad || window) {
        if (value == nullptr || value->kind != Kind::Number)
            return Error(story, Format("\"%s\" must be a number", number));
        if (atLoad)
            out.target = static_cast<float>(value->number);
        else
            gap = value->number;
    } else if (value != nullptr) {
        return Error(story, "\"gap\" is only for a success that opens a window (mission No_Mission)");
    }
    bool hasNext = story.Find("next_mission") != nullptr;
    if (hasNext != (story.Find("next_stage") != nullptr))
        return Error(story, "give both \"next_mission\" and \"next_stage\", or neither");
    if (hasNext && !window)
        return Error(story, "\"next_mission\" is only for a story with no mission (No_Mission)");
    if (hasNext && (!Text(story, "next_mission", out.nextMission) || !Int(story, "next_stage", out.nextStage)))
        return false;
    return true;
}

bool Scenario::BaseOf(const JsonValue& step, unsigned& base)
{
    std::string nick;
    if (!Keys(step, {"msg", "decide", "about", "base"}) || !Text(step, "base", nick))
        return false;
    base = BaseIdOf(nick.c_str());
    if (base == 0)
        return Error(step, "unknown base " + nick + ": use Oltest_Base or Oltest_Other_Base");
    return true;
}

// A new server session: the plugin loads, and the player logs in.
bool Scenario::DoLogin(const JsonValue& step)
{
    if (!Keys(step, {"msg", "decide", "about"}))
        return false;
    if (session_)
        EndSession();
    session_ = false;
    if (!StartSessionWithMods())
        return Error(step, "the session does not start");
    session_ = true;
    offers_.clear();
    g_storyHook = StoryHook;
    g_story = FakeStory();
    // The scenarios give the worth as cash. The ship has no value.
    g_assets = 0.0f;
    g_cash = 0;
    Login();
    return true;
}

bool Scenario::DoLoad(const JsonValue& step, const std::string& label)
{
    if (!Keys(step, {"msg", "decide", "about", "save", "story", "worth", "ol_missions"}))
        return false;
    if (!session_)
        return Error(step, "a load needs a login first");
    FakeStory story;
    int cash = 0;
    std::string path;
    if (step.Find("save") != nullptr) {
        std::string which;
        if (!Text(step, "save", which))
            return false;
        if (which != "last" || step.Find("story") != nullptr || step.Find("worth") != nullptr ||
            step.Find("ol_missions") != nullptr)
            return Error(step, "\"save\": \"last\" loads the last save, with no \"story\", \"worth\" or \"ol_missions\"");
        if (!last_.made)
            return Error(step, "no save before this load");
        story = last_.story;
        cash = last_.cash;
        path = last_.path;
    } else {
        const JsonValue* storyValue = step.Find("story");
        double unused = 0.0;
        if (storyValue == nullptr)
            return Error(step, "\"story\" is missing");
        if (!ReadStory(*storyValue, true, story, unused) || !Int(step, "worth", cash))
            return false;
        std::string body = StoryBlock(story);
        if (step.Find("ol_missions") != nullptr) {
            std::vector<std::string> lines;
            if (!TextList(step, "ol_missions", lines))
                return false;
            body += "[OLMissions]\n" + Join(lines, "\n") + "\n\n";
        }
        path = WriteSaveText("scenario-load.fl", body);
    }
    // The game makes the world of the save. The story reads its values first and sets the
    // money for the next rank from delta_worth.
    g_story = story;
    g_story.flid = story.mission != NoMission ? g_nextFlid++ : 0;
    g_msn = 0;
    g_cash = cash;
    g_rankMoney = static_cast<int>(story.target);
    LoadSave(path, label.c_str());
    return true;
}

// The player leaves the base: the base exit, then the launch.
bool Scenario::DoLaunch(const JsonValue& step)
{
    unsigned base = 0;
    if (!BaseOf(step, base))
        return false;
    ol::BaseData exit = {base, Player};
    HostMessage(ol::MsgBaseExit, &exit);
    Launch(base);
    return true;
}

bool Scenario::DoBaseEnter(const JsonValue& step)
{
    unsigned base = 0;
    if (!BaseOf(step, base))
        return false;
    ol::BaseData enter = {base, Player};
    HostMessage(ol::MsgBaseEnter, &enter);
    return true;
}

bool Scenario::DoOfferAccept(const JsonValue& step)
{
    std::string link;
    if (!Keys(step, {"msg", "decide", "about", "link"}) || !Text(step, "link", link))
        return false;
    auto offer = offers_.find(link);
    if (offer == offers_.end())
        return Error(step, "the plugin showed no offer of " + link + " in this session");
    ol::OfferResponse response = {offer->second, OfferKind, 1, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &response);
    return true;
}

bool Scenario::DoWorth(const JsonValue& step)
{
    if (!Keys(step, {"msg", "decide", "about", "worth"}) || !Int(step, "worth", g_cash))
        return false;
    unsigned player = Player;
    Broadcast(ol::MsgWorthChanged, &player);
    return true;
}

// Changes the world with no message to the plugin.
bool Scenario::DoSet(const JsonValue& step)
{
    if (!Keys(step, {"msg", "decide", "about", "single_player", "system"}))
        return false;
    const JsonValue* single = step.Find("single_player");
    const JsonValue* system = step.Find("system");
    if (single == nullptr && system == nullptr)
        return Error(step, "\"set\" needs \"single_player\" or \"system\"");
    if (single != nullptr) {
        if (single->kind != Kind::Bool)
            return Error(step, "\"single_player\" must be true or false");
        g_single = single->boolean;
    }
    if (system != nullptr) {
        std::string name;
        if (!Text(step, "system", name))
            return false;
        if (name != StartSystem && name != OtherSystem)
            return Error(step, Format("unknown system %s: use %s or %s", name.c_str(), StartSystem, OtherSystem));
        g_system = name == StartSystem ? SystemLi01 : SystemOther;
    }
    return true;
}

// The player accepts the story mission: it becomes the live mission.
bool Scenario::DoStoryAccept(const JsonValue& step)
{
    if (!Keys(step, {"msg", "decide", "about"}))
        return false;
    if (g_story.flid == 0 || g_msn != 0)
        return Error(step, "a story accept needs a story mission and no live mission");
    ol::MissionChanged join = {g_story.flid, Player};
    Broadcast(ol::MsgMissionChanged, &join);
    g_msn = g_story.flid;
    return true;
}

// The order of the game at the end of a story mission. A success pays the reward, the player
// leaves the mission, and the controller of the mission ends. Then the story sets its new
// values. A failure has no reward, and the story does not change.
bool Scenario::DoStoryEnd(const JsonValue& step)
{
    std::string result;
    if (!Keys(step, {"msg", "decide", "about", "result", "reward", "story"}) || !Text(step, "result", result))
        return false;
    if (g_story.flid == 0)
        return Error(step, "a story end needs a story mission");
    if (result == "failure") {
        if (step.Find("reward") != nullptr || step.Find("story") != nullptr)
            return Error(step, "a failure has no \"reward\" and no \"story\"");
        if (g_msn == g_story.flid)
            Leave();
        DestroyStoryMission();
        return true;
    }
    if (result != "success")
        return Error(step, "\"result\" must be success or failure");
    const JsonValue* storyValue = step.Find("story");
    FakeStory next;
    double gap = 0.0;
    int reward = 0;
    if (storyValue == nullptr)
        return Error(step, "\"story\" is missing");
    if (!Int(step, "reward", reward) || !ReadStory(*storyValue, false, next, gap))
        return false;
    if (g_msn != g_story.flid)
        return Error(step, "a story success needs the story mission as the live mission (story_accept)");
    g_cash += reward;
    unsigned player = Player;
    Broadcast(ol::MsgWorthChanged, &player);
    Leave();
    DestroyStoryMission();
    if (next.mission != NoMission) {
        // The story starts its next mission at once.
        g_story = next;
        g_story.flid = g_nextFlid++;
        g_rankMoney = 0;
        return true;
    }
    // A window opens. The story keeps the sum as a float and sets the money for the next rank
    // without the fraction.
    double sum = WorldWorth() + gap;
    g_story = next;
    g_story.target = static_cast<float>(sum);
    g_rankMoney = static_cast<int>(sum);
    return true;
}

bool Scenario::DoSuccess(const JsonValue& step)
{
    int reward = 0;
    if (!Keys(step, {"msg", "decide", "about", "reward"}) || !Int(step, "reward", reward))
        return false;
    unsigned flid = NewestScript();
    if (flid == 0)
        return Error(step, "no mission of the plugin runs");
    ScriptSucceed(flid, reward);
    return true;
}

bool Scenario::DoFailure(const JsonValue& step)
{
    if (!Keys(step, {"msg", "decide", "about"}))
        return false;
    unsigned flid = NewestScript();
    if (flid == 0)
        return Error(step, "no mission of the plugin runs");
    ScriptFail(flid);
    return true;
}

// The save of the game: the story, the plugin and then the block of the mission script. The
// script writes mission_accepted = 1 when it is the live mission.
bool Scenario::DoSave(const JsonValue& step, const std::string& label)
{
    if (!Keys(step, {"msg", "decide", "about", "ol_missions"}))
        return false;
    std::vector<std::string> expected;
    bool compare = step.Find("ol_missions") != nullptr;
    if (compare && !TextList(step, "ol_missions", expected))
        return false;
    unsigned flid = NewestScript();
    std::string block =
        Format("[MissionState]\nmission_accepted = %d\n\n[BStoryMissionDone]\n\n", g_msn == flid && flid != 0 ? 1 : 0);
    last_.path = WriteSave("scenario.fl", StoryBlock(g_story).c_str(), flid != 0 ? block.c_str() : nullptr);
    last_.made = true;
    last_.story = g_story;
    last_.cash = g_cash;
    if (!compare)
        return true;
    std::vector<std::string> lines = SectionLines(ReadFileText(last_.path));
    bool same = lines == expected;
    Check(same, Format("%s: [OLMissions] [%s]", label.c_str(), Join(lines, ", ").c_str()));
    if (!same)
        printf("     expected [%s]\n", Join(expected, ", ").c_str());
    return same;
}

}  // namespace

void RunScenarioFile(const std::string& path)
{
    printf("\n== scenario file %s\n", path.c_str());
    std::string text = ReadFileText(path);
    JsonValue file;
    std::string error;
    if (text.empty() || !ParseJson(text, file, error))
        return Check(false, "the scenario file is JSON: " + (text.empty() ? std::string("no text") : error));
    const JsonValue* about = file.Find("about");
    const JsonValue* gates = file.Find("gates");
    const JsonValue* scenarios = file.Find("scenarios");
    bool shape = file.kind == Kind::Object && file.keys.size() == 3 && about != nullptr && gates != nullptr &&
                 gates->kind == Kind::Array && scenarios != nullptr && scenarios->kind == Kind::Array &&
                 !scenarios->items.empty();
    Check(shape, "the scenario file has only \"about\", \"gates\" and a list of \"scenarios\"");
    if (!shape)
        return;

    std::vector<std::string> names;
    std::set<std::string> gateSet;
    for (const JsonValue& gate : gates->items) {
        names.push_back(gate.kind == Kind::String ? gate.text : "?");
        gateSet.insert(names.back());
    }
    std::vector<std::string> order(std::begin(kGateOrder), std::end(kGateOrder));
    Check(names == order, Format("the file names the gates in the order of the plugin: %s", Join(names, " ").c_str()));

    std::set<std::string> seen;
    int passed = 0;
    for (const JsonValue& data : scenarios->items) {
        const JsonValue* name = data.Find("name");
        std::string label = name != nullptr && name->kind == Kind::String ? name->text : std::string();
        if (label.empty() || !seen.insert(label).second) {
            Check(false, Format("line %d of the file: each scenario has its own \"name\"", data.line));
            continue;
        }
        Scenario scenario(data, label, gateSet);
        if (scenario.Run())
            ++passed;
    }
    printf("\nscenarios: %d of %zu passed\n", passed, scenarios->items.size());
}

}  // namespace harness
