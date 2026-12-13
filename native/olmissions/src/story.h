// story.h - the story mirror: what the plugin knows about the story of the game.
//
// The story controller of the game keeps its own state, and the plugin cannot read it. The
// mirror starts from the [StoryInfo] section of the save at each load. In the session, it
// follows the fixed order of the story with three facts that the plugin can see:
//
// 1. The money for the next rank. Before stage 42, only the story sets it. A story start
//    sets 0. A load sets the delta_worth of the save. A success that opens a window sets the
//    worth of the player plus the worth gap of the window. A failure or an abort does not
//    change it. At stage 42, the rank update sets it to 1 or more after each change of worth.
//    So the mirror follows no end when the stage is 42 or more, for example in a changed save.
// 2. The order of the messages at the end of a mission. A success pays the reward (a worth
//    message), then the player leaves the mission (a mission message), then the controller
//    ends. A failure has no worth message before the leave.
// 3. The abort message comes after the end of the aborted mission.
//
// When the facts do not agree with the fixed order, the mirror keeps "a story mission can
// exist" until the next load. Then the plugin starts nothing.
// All code in this file is our own.
#pragma once

namespace ol {

// The result of the check after the end of a mission.
enum class StoryEnd {
    None,        // no end to check
    Window,      // a success opened a window. No story mission exists.
    AfterStory,  // the last story mission had a success. The story is at stage 42.
    Follow,      // a success, and the story started its next mission at once
    NoSuccess,   // no success: a failure, or the end of a mission that is not a story mission
    Abort,       // the player aborted the mission
    NotSure,     // the money for the next rank does not agree with the fixed order
    Unknown,     // the story mission is not in the fixed order
};

class StoryMirror {
public:
    // A load: Clear, then the values of the [StoryInfo] section.
    void Clear();
    void ReadMission(const char* name);
    void ReadStage(int stage);
    void ReadTarget(float target);

    // True while a story mission exists or can exist. Then the plugin starts nothing.
    bool MissionMayExist() const { return line_; }
    // The start test of the story: true when the story starts its next mission now.
    bool NextCanStart(double worth, unsigned liveMission) const;
    // True when the money for the next rank shows that the story started its next mission.
    bool RankShowsStart(int rankMoney) const;
    // The story started the mission of the current stage.
    void MarkStart();

    // The end of a mission while a story mission can exist. rewardFirst: a worth message came
    // just before the leave. The check runs after the story has handled the end.
    bool CanFollowEnd() const;
    void NoteEnd(double worth, bool rewardFirst);
    void NoteAbort();
    bool EndPending() const { return endPending_; }
    StoryEnd CheckEnd(int rankMoney);

    const char* Mission() const { return mission_; }
    int Stage() const { return stage_; }
    float Target() const { return target_; }
    int ExpectedRankMoney() const { return expected_; }

private:
    char   mission_[64] = {};    // the Mission value, or empty when the save has none
    bool   line_ = false;        // a story mission exists or can exist
    bool   lost_ = false;        // the session cannot follow the story until the next load
    int    row_ = -1;            // the row of the story mission in the fixed order, or -1
    int    stage_ = 0;           // the stage of the story (MissionNum)
    float  target_ = -1.0f;      // the worth at which the story starts its next mission (delta_worth)
    bool   endPending_ = false;
    bool   endReward_ = false;
    bool   endAbort_ = false;
    double endWorth_ = 0.0;
    int    expected_ = 0;
};

const char* StoryEndName(StoryEnd end);

}  // namespace ol
