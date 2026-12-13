// game_api.h - the retail interfaces that olmissions.dll uses.
//
// All names in this file are our own. The layouts, message ids and signatures are
// facts of the retail game DLLs (Server.dll, Common.dll, Content.dll) of Freelancer 1.1
// and HD Edition. The export names were checked with dumpbin.
//
// This file is the only file that names the member call convention of the game DLLs.
// The harness of the tests uses MemberCall too.
#pragma once

#include <cstddef>

namespace ol {

// A pointer to an exported C++ member function of a game DLL. The game DLLs export
// member functions of their classes (for example INI_Reader and FmtStr), and MSVC calls a
// member function with the thiscall convention: the object pointer goes in a register,
// the other arguments go on the stack. The plugin finds these functions by name with
// GetProcAddress, so it must call them through a pointer of the same convention.
// The first parameter is the object pointer.
template <typename Result, typename... Args>
using MemberCall = Result(__thiscall*)(Args...);

// Message ids that Server.dll and Content.dll send to a controller (slot 0).
enum : int {
    MsgWorthChanged   = 0x00,   // data: &player
    MsgBaseEnter      = 0x01,   // data: BaseData
    MsgBaseExit       = 0x02,   // data: BaseData
    MsgPlayerSave     = 0x04,   // data: SaveData
    MsgPlayerLoad     = 0x05,   // data: LoadData
    MsgPlayerLaunch   = 0x06,   // data: LaunchData
    MsgPlayerLogin    = 0x07,   // data: &player
    MsgDestroyed      = 0x0C,   // data: &flid
    MsgAbortMission   = 0x24,   // data: AbortData
    MsgOfferResponse  = 0x2C,   // data: OfferResponse
    MsgTimer          = 0x3E,   // data: TimerData, only to the controller that set the timer
    MsgMissionStart   = 0x1000, // no data
    MsgMissionChanged = 0x100B, // data: MissionChanged
};

// The list priority of a controller. A lower value gets messages earlier.
enum : int { PrioHighest = 0, PrioAboveNormal = 1, PrioNormal = 2, PrioBelowNormal = 3, PrioLowest = 4 };

// Event kinds that a mission script sends to its events object.
enum : unsigned { EventAccepted = 1, EventSucceeded = 3 };

// Controller ids use 30 bits.
const unsigned IdMask = 0x3FFFFFFFu;

// What Server.dll calls. Slot 0 must be the message handler (a member call, two arguments).
// Slot 1 is the destructor. Only our own DestroyInstance uses it.
struct Controller {
    virtual void OnMessage(int msg, const void* data) = 0;
    virtual ~Controller() {}
};

// What a Content.dll mission script calls. One slot (a member call, three arguments).
struct MissionEvents {
    virtual void OnMissionEvent(unsigned kind, unsigned chapter, unsigned missionFlid) = 0;
};

// Create parameters. The retail base type has a virtual destructor, so the vptr is at +0.
struct ParmsBase {
    virtual ~ParmsBase() {}
};

// The parameters that Content.dll's GenericMission reads.
struct ScriptParms : ParmsBase {
    unsigned       player;          // +0x04
    MissionEvents* events;          // +0x08
    char           script[0x104];   // +0x0C, path under DATA, NUL-terminated
};

struct BaseData       { unsigned base; unsigned player; };
struct LaunchData     { unsigned player; unsigned base; };          // base = the base that the player left
struct SaveData       { unsigned player; void* file; };             // file = FILE* of msvcrt.dll
struct LoadData       { unsigned player; void* reader; };           // reader = INI_Reader*
struct AbortData      { unsigned player; unsigned mission; };
struct MissionChanged { unsigned mission; unsigned player; };       // mission = 0 when the player leaves
struct TimerData      { unsigned code; unsigned arg; };
struct OfferResponse  {
    unsigned      offerId;          // +0x00
    unsigned      kind;             // +0x04
    unsigned char accepted;         // +0x08
    unsigned char pad[3];
    unsigned      player;           // +0x0C
};

// The position object of an INI_Reader. Retail needs 0xC08 bytes. We give more room.
struct ReaderState { unsigned char bytes[0x1000]; };
const size_t RetailReaderStateSize = 0xC08;

// A Common.dll FmtStr: a list head, a text id and 14 counters. Retail zeroes it to construct it.
struct FmtText { unsigned char bytes[0x18]; };

// The job-board offer description of pub::GF::MissionVendorOfferCreate.
struct OfferDesc {
    unsigned base;          // +0x00
    unsigned offerId;       // +0x04, the client sends it back as OfferResponse.offerId
    unsigned kind;          // +0x08, the client sends it back as OfferResponse.kind
    unsigned iconClass;     // +0x0C, 1 to 6
    FmtText  title;         // +0x10
    FmtText  summary;       // +0x28
    FmtText  briefing;      // +0x40
    unsigned reward;        // +0x58, shown as "$ n"
    unsigned filter;        // +0x5C, the player that sees the offer
};

static_assert(offsetof(ScriptParms, player) == 0x04, "ScriptParms.player");
static_assert(offsetof(ScriptParms, events) == 0x08, "ScriptParms.events");
static_assert(offsetof(ScriptParms, script) == 0x0C, "ScriptParms.script");
static_assert(sizeof(OfferResponse) == 0x10, "OfferResponse size");
static_assert(sizeof(ReaderState) >= RetailReaderStateSize, "ReaderState size");
static_assert(sizeof(FmtText) == 0x18, "FmtText size");
static_assert(offsetof(OfferDesc, title) == 0x10, "OfferDesc.title");
static_assert(offsetof(OfferDesc, summary) == 0x28, "OfferDesc.summary");
static_assert(offsetof(OfferDesc, briefing) == 0x40, "OfferDesc.briefing");
static_assert(offsetof(OfferDesc, reward) == 0x58, "OfferDesc.reward");
static_assert(sizeof(OfferDesc) == 0x60, "OfferDesc size");

// The game functions, found by name at run time. Decorated names are the retail export names.
struct GameApi {
    // Server.dll (cdecl)
    unsigned      (__cdecl* ctlCreate)(const char* dll, const char* name, const ParmsBase* parms, int prio);
    void          (__cdecl* ctlDestroy)(unsigned flid);
    int           (__cdecl* ctlSend)(const unsigned& flid, int msg, const void* data);
    int           (__cdecl* setTimer)(const unsigned& flid, const TimerData& data, float seconds);
    bool          (__cdecl* singlePlayer)();
    int           (__cdecl* getBaseId)(unsigned& id, const char* nickname);
    int           (__cdecl* getSystemId)(unsigned& id, const char* nickname);
    int           (__cdecl* getSystem)(const unsigned& player, unsigned& system);
    int           (__cdecl* getMsnId)(unsigned player, unsigned& mission);
    int           (__cdecl* inspectCash)(const unsigned& player, int& cash);
    int           (__cdecl* getAssetValue)(const unsigned& player, float& value);
    int           (__cdecl* getRankMoney)(const unsigned& player, int& money);
    unsigned long (__cdecl* offerCreate)(const OfferDesc& desc);
    void          (__cdecl* offerDestroy)(unsigned long* handle);
    void          (__cdecl* offerAnswer)(unsigned long handle, bool accepted, const FmtText& reason, unsigned player);

    // Common.dll, INI_Reader members (first argument = the reader)
    MemberCall<void, void*>                       iniReset;
    MemberCall<bool, void*>                       iniReadHeader;
    MemberCall<bool, void*, const char*>          iniIsHeader;
    MemberCall<bool, void*>                       iniReadValue;
    MemberCall<bool, void*, const char*>          iniIsValue;
    MemberCall<const char*, void*, unsigned>      iniString;
    MemberCall<int, void*, unsigned>              iniInt;
    MemberCall<float, void*, unsigned>            iniFloat;
    MemberCall<void, const void*, ReaderState&>   iniGetState;
    MemberCall<void, void*, const ReaderState&>   iniSetState;

    // Common.dll, FmtStr members (first argument = the FmtStr)
    MemberCall<void, FmtText*, unsigned>          fmtBegin;
    MemberCall<void, FmtText*>                    fmtEnd;
    MemberCall<void, FmtText*>                    fmtDestroy;

    // msvcrt.dll: the CRT that owns the save FILE*
    int           (__cdecl* crtFputs)(const char* text, void* file);
};

}  // namespace ol
