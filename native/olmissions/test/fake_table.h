// fake_table.h - the function table that harness.exe gives to the fake Server.dll.
#pragma once

struct FakeTable {
    unsigned      (__cdecl* ctlCreate)(const char* dll, const char* name, const void* parms, int prio);
    void          (__cdecl* ctlDestroy)(unsigned flid);
    int           (__cdecl* ctlSend)(const unsigned& flid, int msg, const void* data);
    int           (__cdecl* setTimer)(const unsigned& flid, const void* data, float seconds);
    bool          (__cdecl* singlePlayer)();
    int           (__cdecl* getBaseId)(unsigned& id, const char* nickname);
    int           (__cdecl* getSystemId)(unsigned& id, const char* nickname);
    int           (__cdecl* getSystem)(const unsigned& player, unsigned& system);
    int           (__cdecl* getMsnId)(unsigned player, unsigned& mission);
    int           (__cdecl* inspectCash)(const unsigned& player, int& cash);
    int           (__cdecl* getAssetValue)(const unsigned& player, float& value);
    int           (__cdecl* getRankMoney)(const unsigned& player, int& money);
    unsigned long (__cdecl* offerCreate)(const void* desc);
    void          (__cdecl* offerDestroy)(unsigned long* handle);
    void          (__cdecl* offerAnswer)(unsigned long handle, bool accepted, const void* reason, unsigned player);
};
