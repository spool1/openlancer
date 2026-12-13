// fake_server.cpp - a stand-in Server.dll for the offline test of olmissions.dll.
//
// It exports functions with the decorated names that olmissions.dll finds with
// GetProcAddress. The declarations below make the compiler produce exactly those
// names. Each export forwards to a function table that harness.exe installs.
// The harness owns all fake game state. Our own code, test use only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include "fake_table.h"

#define FAKE_EXPORT __declspec(dllexport)

namespace {
FakeTable g_table = {};
}

extern "C" FAKE_EXPORT void __cdecl Fake_Install(const FakeTable* table)
{
    g_table = *table;
}

struct MissionVendorOfferDescription;
struct FmtStr;

namespace pub {

namespace Controller {
struct CreateParms;
struct TimerExpired;
enum PRIORITY { PriorityUnused };

FAKE_EXPORT unsigned int __cdecl Create(const char* dll, const char* name, const CreateParms* parms, PRIORITY prio)
{
    return g_table.ctlCreate(dll, name, parms, static_cast<int>(prio));
}

FAKE_EXPORT void __cdecl Destroy(unsigned int flid)
{
    g_table.ctlDestroy(flid);
}

FAKE_EXPORT int __cdecl _SendMessage(const unsigned int& flid, int msg, const void* data)
{
    return g_table.ctlSend(flid, msg, data);
}
}  // namespace Controller

FAKE_EXPORT int __cdecl SetTimer(const unsigned int& flid, const Controller::TimerExpired& data, float seconds)
{
    return g_table.setTimer(flid, &data, seconds);
}

FAKE_EXPORT bool __cdecl SinglePlayer()
{
    return g_table.singlePlayer();
}

FAKE_EXPORT int __cdecl GetBaseID(unsigned int& id, const char* nickname)
{
    return g_table.getBaseId(id, nickname);
}

FAKE_EXPORT int __cdecl GetSystemID(unsigned int& id, const char* nickname)
{
    return g_table.getSystemId(id, nickname);
}

namespace Player {
FAKE_EXPORT int __cdecl GetSystem(const unsigned int& player, unsigned int& system)
{
    return g_table.getSystem(player, system);
}

FAKE_EXPORT int __cdecl GetMsnID(unsigned int player, unsigned int& mission)
{
    return g_table.getMsnId(player, mission);
}

FAKE_EXPORT int __cdecl InspectCash(const unsigned int& player, int& cash)
{
    return g_table.inspectCash(player, cash);
}

FAKE_EXPORT int __cdecl GetAssetValue(const unsigned int& player, float& value)
{
    return g_table.getAssetValue(player, value);
}

FAKE_EXPORT int __cdecl GetMoneyNeededToNextRank(const unsigned int& player, int& money)
{
    return g_table.getRankMoney(player, money);
}
}  // namespace Player

namespace GF {
FAKE_EXPORT unsigned long __cdecl MissionVendorOfferCreate(const MissionVendorOfferDescription& desc)
{
    return g_table.offerCreate(&desc);
}

FAKE_EXPORT void __cdecl MissionVendorOfferDestroy(unsigned long* handle)
{
    g_table.offerDestroy(handle);
}

FAKE_EXPORT void __cdecl MissionVendorAcceptance(unsigned long handle, bool accepted, const FmtStr& reason, unsigned int player)
{
    g_table.offerAnswer(handle, accepted, &reason, player);
}
}  // namespace GF

}  // namespace pub

BOOL WINAPI DllMain(HINSTANCE, DWORD, LPVOID)
{
    return TRUE;
}
