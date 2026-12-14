// mission_list.h - the mission lists of the mods: the links of the new missions.
//
// Each mod with new missions has one list: DATA\MODS\<mod folder>\ol_missions.ini. The plugin
// reads the lists of all mod folders in the order of the folder names. Each [OLMission]
// section of a list is one link: a mission script and the rules of its start. The plugin
// reads the lists with its own line reader, because a key can repeat in a section.
// docs/MOD_FORMAT.md, section "Mission lists", gives the format for mod makers.
// All code in this file is our own.
#pragma once

#include <cstddef>

#include "heap.h"

namespace ol {

enum class StartKind { Launch, JobBoard };

// The story windows, in the order of the story. In a window, no story mission runs and the
// story waits for the worth of the player. A link holds a window as its index in this order.
const char* WindowName(int window);
// The story stage of the window.
int WindowStage(int window);

// The values of one [OLMission] section before the checks. mission_list.cpp defines it.
struct ListSection;

// One link. The texts belong to the MissionList.
struct Link {
    const char* nick;
    const char* script;         // the path below DATA
    const char* base;           // the nickname of the base
    const char* mod;            // the mod folder of the list
    StartKind   start;
    int         firstWindow;
    int         lastWindow;
    float       delay;          // seconds after the launch, 0 to 60
    bool        hasWorthMin;
    unsigned    worthMin;       // credits
    size_t      afterBegin;     // the "after" names are MissionList::After(link, 0 .. afterCount - 1)
    size_t      afterCount;
    unsigned    offerTitle;     // the text ids of the job-board offer
    unsigned    offerText;
    unsigned    offerBriefing;
    unsigned    offerIcon;      // 1 to 6
    unsigned    offerReward;    // the credits that the offer shows
    bool        test;
    bool        afterMissing;   // an "after" line names no link, so the link never starts (a test link can)
    unsigned    baseId;         // the id of the base. The plugin finds it at the login.
};

class MissionList {
public:
    // Reads the list of each mod folder. Logs each link, each skipped link and each ignored
    // line. Returns false when the heap has no memory.
    bool Read();

    size_t Count() const { return links_.Count(); }
    Link& operator[](size_t index) { return links_[index]; }
    const Link& operator[](size_t index) const { return links_[index]; }
    const char* After(const Link& link, size_t index) const { return afters_[link.afterBegin + index]; }
    // The index of the link with this nickname, or -1. The case of the letters does not count.
    int Find(const char* nick) const;

private:
    bool ReadList(const char* mod, const char* path);
    bool ParseList(const char* mod, char* text, size_t size);
    bool Finish(const char* mod, const ListSection& section);
    void FindMissingAfters();

    Array<Link>        links_;
    Array<const char*> afters_;
    Array<const char*> sectionAfters_;   // the "after" values of the current section
    TextPool           texts_;
};

// Returns nullptr when the game can open the script safely and keep it through a save. Else
// returns the reason.
const char* ScriptProblem(const char* script);

}  // namespace ol
