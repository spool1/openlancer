// test_jobboard.cpp - the tests of the job-board offer.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {

void TestJobBoard()
{
    printf("\n== job-board offer\n");
    if (!StartSession("olmissions-jobboard.ini"))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "create flid=100 name=olmissions-jobboard.ini missions=1 (olt01) api=ok"), "the 2nd DLL value selects the list file");
    Login();
    LoadSave(WriteSave("jb.fl", StoryFree, nullptr), "job board");
    NewLog();
    Launch(BaseManhattan);
    Check(!HasCall("timer "), "a job-board entry does not start at launch");
    ol::BaseData enter = {BaseManhattan, Player};
    HostMessage(ol::MsgBaseEnter, &enter);
    log = NewLog();
    Check(HasCall(Format("offer create base=%u id=0x80000001 kind=3 icon=1 title=22200 summary=22220 briefing=22220 reward=5000 filter=1", BaseManhattan)),
          "BaseEnter: offer description built with the FmtStr of Common.dll (ids 22200, 22220), kind 3, filter = player");
    Check(Has(log, "offer create olt01"), "offer logged");

    // Refusal while another mission is live.
    g_msn = 999;
    ol::OfferResponse response = {0x80000001u, 3, 1, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &response);
    Check(HasCall("offer answer handle=77 accepted=0 reason=1840 player=1"), "accept with a live mission: refused with text 0x730");
    g_msn = 0;

    // Accept.
    g_calls.clear();
    HostMessage(ol::MsgOfferResponse, &response);
    int answer = CallIndex("offer answer handle=77 accepted=1 reason=0 player=1");
    int destroy = CallIndex("offer destroy 77");
    int timer = CallIndex("timer flid=100 code=1 arg=0 seconds=0.0");
    Check(answer >= 0 && answer < destroy && destroy < timer, "accept: answer yes, destroy the offer, timer 0");
    FireTimers();
    unsigned flid = g_nextFlid - 1;
    log = NewLog();
    Check(Has(log, Format("start olt01 flid=%u", flid)), "the timer starts the script");
    ol::BaseData exitBase = {BaseManhattan, Player};
    g_calls.clear();
    HostMessage(ol::MsgBaseExit, &exitBase);
    Check(!HasCall("offer destroy"), "no second destroy of the closed offer");
    ScriptSucceed(flid, 5000);
    EndSession();
    NewLog();

    // BaseExit closes an open offer.
    if (!StartSession("olmissions-jobboard.ini"))
        return Check(false, "session start");
    Login();
    LoadSave(WriteSave("jb2.fl", StoryFree, nullptr), "job board 2");
    HostMessage(ol::MsgBaseEnter, &enter);
    g_calls.clear();
    HostMessage(ol::MsgBaseExit, &exitBase);
    Check(HasCall("offer destroy 77"), "BaseExit destroys the open offer");
    EndSession();
    NewLog();
}

}  // namespace harness
