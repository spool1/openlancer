// story.cpp - the story mirror. story.h tells the facts that it uses.
// All code in this file is our own.

#include <cstring>

#include "story.h"

namespace ol {
namespace {

// The fixed order of the story. Each row is one story mission.
// start: the stage that the story sets when the mission starts.
// gate:  the stage at which the story waits before it starts the mission, or 0 when no
//        stage comes before the mission.
// gap:   the worth gap that the story adds to the worth of the player when it enters the
//        gate. The story starts the mission when the worth gets to the sum. A gap of 0 means
//        that the story starts the mission at once after the success of the row above.
// After the success of the last row, the story goes to stage 42 and starts nothing more.
struct StoryRow {
    const char* mission;
    int         start;
    int         gate;
    double      gap;
};

const StoryRow kStoryOrder[] = {
    {"Mission_01a",  0,  0,     0.0},   // a new game starts it, with the stage of the new-game file
    {"Mission_01b",  4,  0,     0.0},   // the success of Mission_01a starts it at once
    {"Mission_02",   7,  5,  3500.0},
    {"Mission_03",  10,  9,  5200.0},
    {"Mission_04",  13, 12,  7000.0},
    {"Mission_05",  16, 15, 10000.0},
    {"Mission_06",  19, 18, 16000.0},
    {"Mission_07",  22, 21,     0.0},
    {"Mission_08",  25, 24, 36000.0},
    {"Mission_09",  28, 27, 30000.0},
    {"Mission_10",  31, 30,     0.0},
    {"Mission_11",  34, 33,     0.0},
    {"Mission_12",  37, 36,     0.0},
    {"Mission_13",  40, 39,     0.0},
};
const int kRowCount = static_cast<int>(sizeof(kStoryOrder) / sizeof(kStoryOrder[0]));
const int kStageAfterStory = 42;

int FindRow(const char* mission)
{
    for (int i = 0; i < kRowCount; ++i) {
        if (_stricmp(kStoryOrder[i].mission, mission) == 0)
            return i;
    }
    return -1;
}

// The row that the story starts at this stage, or -1 when the stage is not a gate.
int GateRow(int stage)
{
    for (int i = 0; i < kRowCount; ++i) {
        if (kStoryOrder[i].gate != 0 && kStoryOrder[i].gate == stage)
            return i;
    }
    return -1;
}

}  // namespace

void StoryMirror::Clear()
{
    *this = StoryMirror();
}

void StoryMirror::ReadMission(const char* name)
{
    strncpy_s(mission_, name, _TRUNCATE);
    line_ = _stricmp(name, "No_Mission") != 0;
    row_ = line_ ? FindRow(name) : -1;
}

void StoryMirror::ReadStage(int stage)
{
    stage_ = stage;
}

void StoryMirror::ReadTarget(float target)
{
    target_ = target;
}

// The same test as the story: a target, not stage 42, a gate stage, no live mission, and
// the worth (cash plus asset value, in double) at the target or above.
bool StoryMirror::NextCanStart(double worth, unsigned liveMission) const
{
    if (target_ == -1.0f || stage_ == kStageAfterStory || GateRow(stage_) < 0)
        return false;
    if (liveMission != 0)
        return false;
    return worth >= static_cast<double>(target_);
}

// In a window with a target, the money for the next rank is the target without its
// fraction, so it is 1 or more. The story sets 0 when it starts its next mission.
bool StoryMirror::RankShowsStart(int rankMoney) const
{
    if (line_ || target_ == -1.0f || GateRow(stage_) < 0)
        return false;
    return rankMoney <= 0;
}

void StoryMirror::MarkStart()
{
    int row = GateRow(stage_);
    line_ = true;
    target_ = -1.0f;
    if (row < 0) {
        lost_ = true;
        row_ = -1;
        return;
    }
    row_ = row;
    strncpy_s(mission_, kStoryOrder[row].mission, _TRUNCATE);
    stage_ = kStoryOrder[row].start;
}

// Below stage 42 only the story sets the money for the next rank. From stage 42 the rank
// update also sets it, so the check cannot tell a story success from another change.
bool StoryMirror::CanFollowEnd() const
{
    return line_ && !lost_ && stage_ < kStageAfterStory;
}

void StoryMirror::NoteEnd(double worth, bool rewardFirst)
{
    if (!CanFollowEnd())
        return;
    endPending_ = true;
    endWorth_ = worth;
    endReward_ = rewardFirst;
    endAbort_ = false;
}

void StoryMirror::NoteAbort()
{
    if (endPending_)
        endAbort_ = true;
}

StoryEnd StoryMirror::CheckEnd(int rankMoney)
{
    if (!endPending_)
        return StoryEnd::None;
    endPending_ = false;
    expected_ = 0;
    if (endAbort_)
        return StoryEnd::Abort;
    if (row_ < 0) {
        lost_ = true;
        return StoryEnd::Unknown;
    }

    // The window after the current mission and the missions that follow it at once. Each
    // mission of that chain opens the same window, so a missed follow does no harm.
    int next = row_ + 1;
    while (next < kRowCount && kStoryOrder[next].gap == 0.0)
        ++next;

    if (next == kRowCount) {
        // Only the rank update at stage 42 makes the money for the next rank 1 or more.
        if (rankMoney > 0) {
            strncpy_s(mission_, "No_Mission", _TRUNCATE);
            line_ = false;
            row_ = -1;
            stage_ = kStageAfterStory;
            target_ = -1.0f;
            return StoryEnd::AfterStory;
        }
    } else {
        // The same sum as the story: the worth at the end plus the gap, in double. The story
        // keeps the sum as a float and sets the money for the next rank without the fraction.
        double sum = endWorth_ + kStoryOrder[next].gap;
        expected_ = static_cast<int>(sum);
        if (rankMoney == expected_) {
            strncpy_s(mission_, "No_Mission", _TRUNCATE);
            line_ = false;
            row_ = -1;
            stage_ = kStoryOrder[next].gate;
            target_ = static_cast<float>(sum);
            return StoryEnd::Window;
        }
        if (rankMoney > 0) {
            lost_ = true;
            return StoryEnd::NotSure;
        }
    }

    // No window opened. A success with a direct follow pays its reward before the leave.
    // After a failure the story does nothing more until a load, so a wrong follow here
    // can never open a window.
    if (endReward_ && row_ + 1 < kRowCount && kStoryOrder[row_ + 1].gap == 0.0) {
        ++row_;
        strncpy_s(mission_, kStoryOrder[row_].mission, _TRUNCATE);
        stage_ = kStoryOrder[row_].start;
        return StoryEnd::Follow;
    }
    return StoryEnd::NoSuccess;
}

const char* StoryEndName(StoryEnd end)
{
    switch (end) {
    case StoryEnd::None:       return "none";
    case StoryEnd::Window:     return "success, a window opens";
    case StoryEnd::AfterStory: return "success of the last story mission";
    case StoryEnd::Follow:     return "success, the next story mission starts at once";
    case StoryEnd::NoSuccess:  return "no success";
    case StoryEnd::Abort:      return "abort";
    case StoryEnd::NotSure:    return "not sure";
    case StoryEnd::Unknown:    return "the story mission is not in the fixed order";
    }
    return "?";
}

}  // namespace ol
