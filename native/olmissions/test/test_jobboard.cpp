// test_jobboard.cpp - the tests of the job-board offers: one offer, and several offers at one
// base.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

const char* const OffersMod = "oltest_offers";

// A job-board link. Its offer texts are the ids <n>01, <n>02 and <n>03, its icon is n and its
// shown reward is n * 1000.
std::string OfferLink(const char* nick, const char* base, unsigned n, const char* keys = "")
{
    return Format("[OLMission]\nnickname = %s\nscript = missions\\olplugin\\olt01.ini\nstart = jobboard\n"
                  "base = %s\nfirst_window = after_m01\noffer_title = %u01\noffer_text = %u02\n"
                  "offer_briefing = %u03\noffer_icon = %u\noffer_reward = %u\n%s\n",
                  nick, base, n, n, n, n, n * 1000, keys);
}

// The offer create call of the fake Server.dll for the link with this list index and n.
std::string OfferCall(unsigned index, unsigned n)
{
    return Format("offer create base=%u id=0x%08X kind=3 icon=%u title=%u01 summary=%u02 briefing=%u03 "
                  "reward=%u filter=1",
                  BaseManhattan, 0x80000001u + index, n, n, n, n, n * 1000);
}

int CountCalls(const std::string& part)
{
    int count = 0;
    for (const std::string& call : g_calls)
        count += call.find(part) != std::string::npos ? 1 : 0;
    return count;
}

void Answer(unsigned index, unsigned char accepted)
{
    ol::OfferResponse response = {0x80000001u + index, 3, accepted, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &response);
}

void EnterManhattan()
{
    ol::BaseData enter = {BaseManhattan, Player};
    HostMessage(ol::MsgBaseEnter, &enter);
}

void ExitManhattan()
{
    ol::BaseData exitBase = {BaseManhattan, Player};
    HostMessage(ol::MsgBaseExit, &exitBase);
}

}  // namespace

void TestJobBoard()
{
    printf("\n== job-board offer\n");
    if (!StartSession(ModJobBoard))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list olt01 mod=oltest_jobboard start=jobboard base=Li01_01_Base first_window=after_m01(5) "
                   "last_window=after_story(42) offer_title=22200 offer_text=22220 offer_briefing=22220 offer_icon=1 "
                   "offer_reward=5000 worth_min=- after=- test=false"),
          "the job-board link of the test mod has all offer keys");
    Check(Has(log, "create flid=100 name=olmissions links=1 (olt01) api=ok"), "one link from DATA\\MODS");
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
    Check(Has(log, "decide base_enter olt01 offer gate=open base=Li01_01_Base"), "base enter: one decision line, offer");

    // Refusal while another mission is live.
    g_msn = 999;
    ol::OfferResponse response = {0x80000001u, 3, 1, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &response);
    Check(HasCall("offer answer handle=77 accepted=0 reason=1840 player=1"), "accept with a live mission: refused with text 0x730");
    Check(Has(NewLog(), "decide accept olt01 wait gate=live_mission answer=no"), "refused accept: one decision line, wait");
    g_msn = 0;

    // An accept of another offer kind with the same offer id: the plugin ignores it.
    g_calls.clear();
    ol::OfferResponse otherKind = {0x80000001u, 1, 1, {0, 0, 0}, Player};
    HostMessage(ol::MsgOfferResponse, &otherKind);
    Check(!HasCall("offer answer") && !HasCall("timer ") && !Has(NewLog(), "decide accept"),
          "an accept of another offer kind: no answer, no decision and no start");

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
    Check(Has(log, "decide accept olt01 start gate=open answer=yes timer=0.0") && Has(log, "decide timer olt01 start gate=open"),
          "accept and start timer: one decision line each, start");
    ol::BaseData exitBase = {BaseManhattan, Player};
    g_calls.clear();
    HostMessage(ol::MsgBaseExit, &exitBase);
    Check(!HasCall("offer destroy"), "no second destroy of the closed offer");
    ScriptSucceed(flid, 5000);
    NewLog();
    g_calls.clear();
    HostMessage(ol::MsgBaseEnter, &enter);
    Check(Has(NewLog(), "decide base_enter olt01 wait gate=done base=Li01_01_Base") && !HasCall("offer create"),
          "base enter after the success: gate done, no offer");
    EndSession();
    NewLog();

    // BaseExit closes an open offer.
    if (!StartSession(ModJobBoard))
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

// Several job-board links at one base: one offer for each open link, in list order.
void TestSeveralOffers()
{
    printf("\n== several job-board offers at one base\n");
    // List index: 0 olo_a, 1 olo_far (another base), 2 olo_b, 3 olo_launch, 4 olo_c.
    std::string list = OfferLink("olo_a", "Li01_01_Base", 1) + OfferLink("olo_far", OtherBaseNick, 4) +
                       OfferLink("olo_b", "Li01_01_Base", 2) +
                       "[OLMission]\nnickname = olo_launch\nscript = missions\\olplugin\\olt01.ini\nstart = launch\n"
                       "base = Li01_01_Base\nfirst_window = after_m01\n\n" +
                       OfferLink("olo_c", "Li01_01_Base", 3, "worth_min = 20000\n");
    UseTestMods({});
    WriteModList(OffersMod, list);
    if (!StartSessionWithMods())
        return Check(false, "session start with the offer list");
    Login();
    g_cash = 20000;   // worth 33350: the worth gate of olo_c is open
    LoadSave(WriteOlSave("offers.fl", ""), "offers");
    NewLog();
    g_calls.clear();

    // Three offers.
    EnterManhattan();
    std::string log = NewLog();
    int a = CallIndex(OfferCall(0, 1));
    int b = CallIndex(OfferCall(2, 2));
    int c = CallIndex(OfferCall(4, 3));
    Check(a >= 0 && a < b && b < c && CountCalls("offer create") == 3,
          "base enter: three offers in list order, each with the texts, the icon and the reward of its link");
    Check(Has(log, "offer create olo_a base=Li01_01_Base id=0x80000001 handle=77") &&
              Has(log, "offer create olo_b base=Li01_01_Base id=0x80000003 handle=78") &&
              Has(log, "offer create olo_c base=Li01_01_Base id=0x80000005 handle=79"),
          "each offer has its own offer id (from the list index) and its own handle");
    Check(!HasCall("id=0x80000002") && !Has(log, "olo_far") && !HasCall("id=0x80000004") && !Has(log, "olo_launch"),
          "no offer and no decision line for the link of another base or for a launch link");
    size_t da = log.find("decide base_enter olo_a offer gate=open base=Li01_01_Base");
    size_t db = log.find("decide base_enter olo_b offer gate=open base=Li01_01_Base");
    size_t dc = log.find("decide base_enter olo_c offer gate=open base=Li01_01_Base");
    Check(da != std::string::npos && db != std::string::npos && dc != std::string::npos && da < db && db < dc,
          "one decision line for each offer, in list order");

    g_calls.clear();
    EnterManhattan();
    Check(!HasCall("offer create") && NewLog().find("decide") == std::string::npos,
          "a second base enter with open offers makes no new offers");

    Answer(2, 0);
    Check(Has(NewLog(), "offer response olo_b accepted=0 (offer stays)") && !HasCall("offer answer"),
          "an answer with accepted = 0 gets no answer, and the offer stays");

    // Refusals: the offers stay.
    g_msn = 999;
    g_calls.clear();
    Answer(2, 1);
    Check(HasCall("offer answer handle=78 accepted=0 reason=1840 player=1") && CountCalls("offer answer") == 1,
          "accept of the second offer with a live mission: the refusal of the game (text 1840), on its handle");
    Check(Has(NewLog(), "decide accept olo_b wait gate=live_mission answer=no"), "refused accept: one decision line, wait");
    Check(!HasCall("offer destroy") && !HasCall("timer "), "after the refusal, each offer stays and nothing starts");
    g_msn = 0;
    g_cash = 500;   // worth 13850: the worth gate of olo_c closes after its offer
    g_calls.clear();
    Answer(4, 1);
    Check(HasCall("offer answer handle=79 accepted=0 reason=1840 player=1") && !HasCall("offer destroy"),
          "accept after the gate of the link closed: the refusal of the game, and each offer stays");
    Check(Has(NewLog(), "decide accept olo_c wait gate=worth worth=13850.0 worth_min=20000 answer=no"),
          "refused accept: the decision line names the closed gate of the link");
    g_cash = 20000;

    // The accept of the second offer starts it and removes the other offers.
    g_calls.clear();
    Answer(2, 1);
    int answer = CallIndex("offer answer handle=78 accepted=1 reason=0 player=1");
    int destroyA = CallIndex("offer destroy 77");
    int destroyB = CallIndex("offer destroy 78");
    int destroyC = CallIndex("offer destroy 79");
    int timer = CallIndex("timer flid=100 code=1 arg=2 seconds=0.0");
    Check(answer >= 0 && answer < destroyA && answer < destroyB && answer < destroyC && destroyA < timer &&
              destroyB < timer && destroyC < timer && CountCalls("offer answer") == 1,
          "accept of the second offer: answer yes, remove all three offers, then the timer of that link");
    log = NewLog();
    Check(Has(log, "decide accept olo_b start gate=open answer=yes timer=0.0") &&
              Has(log, "offer destroy olo_a handle=77 (accept of olo_b)") &&
              Has(log, "offer destroy olo_c handle=79 (accept of olo_b)"),
          "the log names the accept and the offers that it removes");
    FireTimers();
    unsigned flid = g_nextFlid - 1;
    Check(Has(NewLog(), Format("start olo_b flid=%u", flid)), "the timer starts the mission of the second offer");
    g_calls.clear();
    Answer(0, 1);
    Check(!HasCall("offer answer"), "the accept of a removed offer gets no answer");
    ExitManhattan();
    Check(!HasCall("offer destroy"), "the base exit removes no offer a second time");
    ScriptSucceed(flid, 5000);
    NewLog();

    // A done mission makes no offer: two offers.
    g_calls.clear();
    EnterManhattan();
    log = NewLog();
    Check(CountCalls("offer create") == 2 && HasCall(OfferCall(0, 1)) && HasCall(OfferCall(4, 3)) &&
              !HasCall("id=0x80000003"),
          "base enter after the success of olo_b: two offers, none for the done mission");
    Check(Has(log, "decide base_enter olo_b wait gate=done base=Li01_01_Base") &&
              Has(log, "offer create olo_a base=Li01_01_Base id=0x80000001 handle=80") &&
              Has(log, "offer create olo_c base=Li01_01_Base id=0x80000005 handle=81"),
          "the done link gets a wait line, and the open links get new handles");

    // A base exit removes each open offer.
    g_calls.clear();
    ExitManhattan();
    Check(HasCall("offer destroy 80") && HasCall("offer destroy 81") && CountCalls("offer destroy") == 2,
          "the base exit removes both open offers");
    Check(Has(NewLog(), "offer destroy olo_c handle=81 (base exit)"), "the log names the base exit");
    g_calls.clear();
    Answer(0, 1);
    Check(!HasCall("offer answer"), "an accept after the base exit gets no answer");

    // A load removes each open offer.
    EnterManhattan();
    g_calls.clear();
    LoadSave(WriteOlSave("offers2.fl", "done = olo_b\n"), "offers after a load");
    Check(HasCall("offer destroy 82") && HasCall("offer destroy 83") && CountCalls("offer destroy") == 2,
          "a load removes both open offers");
    Check(Has(NewLog(), "offer destroy olo_a handle=82 (load)"), "the log names the load");
    g_calls.clear();
    EnterManhattan();
    Check(CountCalls("offer create") == 2, "after the load, the next base enter makes the offers again");
    ExitManhattan();

    // Gates 1 to 5 closed: one decision line names the first job-board link that is not done, and no
    // offer shows. Here olo_b is done.
    g_msn = 999;
    g_calls.clear();
    NewLog();
    EnterManhattan();
    log = NewLog();
    Check(Has(log, "decide base_enter olo_a wait gate=live_mission base=Li01_01_Base") &&
              !Has(log, "decide base_enter olo_c") && !HasCall("offer create"),
          "base enter with a live mission: one decision line for the first link, no offer");
    g_msn = 0;
    LoadSave(WriteOlSave("offers3.fl", "done = olo_a\ndone = olo_b\n"), "offers with olo_a and olo_b done");
    g_msn = 999;
    NewLog();
    EnterManhattan();
    log = NewLog();
    Check(Has(log, "decide base_enter olo_c wait gate=live_mission base=Li01_01_Base") && CountOf(log, "decide") == 1,
          "olo_a and olo_b done: the one decision line names olo_c, the first job-board link that is not done");
    g_msn = 0;
    LoadSave(WriteOlSave("offers4.fl", "done = olo_a\ndone = olo_b\ndone = olo_c\n"), "offers with each link done");
    g_msn = 999;
    NewLog();
    EnterManhattan();
    log = NewLog();
    Check(Has(log, "decide base_enter olo_a wait gate=live_mission base=Li01_01_Base") && CountOf(log, "decide") == 1,
          "each job-board link done: the one decision line names the first job-board link");
    g_msn = 0;
    EndSession();
    NewLog();
}

}  // namespace harness
