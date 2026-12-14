// test_lists.cpp - the tests of the mission lists in DATA\MODS: each key, each skip reason,
// the ignored lines, the order of the mod folders, the path limits and a list that the heap
// cannot hold.
// Our own code, test use only.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <winioctl.h>

#include <cstdio>
#include <string>

#include "harness.h"
#include "mod_order.h"

namespace harness {
namespace {

const char* const Script = "missions\\olplugin\\olt01.ini";

// A launch link at Manhattan with the necessary keys, and the extra lines.
std::string LaunchLink(const std::string& nick, const std::string& extra = "")
{
    return "[OLMission]\nnickname = " + nick + "\nscript = " + Script +
           "\nfirst_window = after_m01\nstart = launch\nbase = Li01_01_Base\n" + extra + "\n";
}

// True when the log has the skip line of nick with exactly this reason.
bool HasSkip(const std::string& log, const std::string& nick, const std::string& reason)
{
    const std::string head = "list skip " + nick + " (";
    const std::string tail = "): " + reason;
    for (size_t at = log.find(head); at != std::string::npos; at = log.find(head, at + 1)) {
        size_t end = log.find('\n', at);
        std::string line = log.substr(at, end == std::string::npos ? std::string::npos : end - at);
        if (!line.empty() && line.back() == '\r')
            line.pop_back();
        if (line.size() >= tail.size() && line.compare(line.size() - tail.size(), tail.size(), tail) == 0)
            return true;
    }
    return false;
}

// Makes a sparse file of this size, so the file takes no disk space. Returns false when the
// disk has no sparse files.
bool WriteSparseFile(const std::string& path, LONGLONG size)
{
    HANDLE file = CreateFileA(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE)
        return false;
    DWORD bytes = 0;
    LARGE_INTEGER end;
    end.QuadPart = size;
    bool ok = DeviceIoControl(file, FSCTL_SET_SPARSE, nullptr, 0, nullptr, 0, &bytes, nullptr) &&
              SetFilePointerEx(file, end, nullptr, FILE_BEGIN) && SetEndOfFile(file);
    CloseHandle(file);
    if (!ok)
        DeleteFileA(path.c_str());
    return ok;
}

void TestEachKey()
{
    std::string list = "; each key of a link\n"
                       "[OLMission]\n"
                       "nickname = olk_launch\n"
                       "script = missions\\olplugin\\olt01.ini\n"
                       "first_window = after_m03\n"
                       "last_window = after_m08\n"
                       "start = launch\n"
                       "base = Li01_01_Base\n"
                       "delay = 2.5\n"
                       "worth_min = 20000\n"
                       "after = olk_board\n"
                       "after = olk_w0\n"
                       "test = true\n"
                       "\n"
                       "[OLMission]\n"
                       "nickname = olk_board\n"
                       "script = missions\\olplugin\\olt01.ini\n"
                       "first_window = after_story\n"
                       "start = jobboard\n"
                       "base = Li01_01_Base\n"
                       "offer_title = 1001\n"
                       "offer_text = 1002\n"
                       "offer_briefing = 1003\n"
                       "offer_icon = 6\n"
                       "offer_reward = 4294967295\n"
                       "worth_min =\n"
                       "test = false\n";
    const char* windows[] = {"after_m01", "after_m02", "after_m03", "after_m04",
                             "after_m05", "after_m07", "after_m08", "after_story"};
    const int stages[] = {5, 9, 12, 15, 18, 24, 27, 42};
    for (int i = 0; i < 8; ++i)
        list += "[OLMission]\nnickname = olk_w" + std::to_string(i) + "\nscript = " + Script +
                "\nfirst_window = " + windows[i] + "\nlast_window = " + windows[i] +
                "\nstart = launch\nbase = Li01_01_Base\n\n";
    UseTestMods({});
    WriteModList("oltest_keys", list);
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list olk_launch mod=oltest_keys start=launch base=Li01_01_Base first_window=after_m03(12) "
                   "last_window=after_m08(27) delay=2.5 worth_min=20000 after=olk_board,olk_w0 test=true "
                   "script=missions\\olplugin\\olt01.ini"),
          "keys: nickname, script, first_window, last_window, start launch, base, delay, worth_min, two after lines, test");
    Check(Has(log, "list olk_board mod=oltest_keys start=jobboard base=Li01_01_Base first_window=after_story(42) "
                   "last_window=after_story(42) offer_title=1001 offer_text=1002 offer_briefing=1003 offer_icon=6 "
                   "offer_reward=4294967295 worth_min=- after=- test=false"),
          "keys: start jobboard, the offer keys, the default last_window, an empty worth_min is no rule, test false");
    bool allWindows = true;
    for (int i = 0; i < 8; ++i)
        allWindows = Has(log, Format("list olk_w%d mod=oltest_keys start=launch base=Li01_01_Base first_window=%s(%d) "
                                     "last_window=%s(%d) delay=3.0",
                                     i, windows[i], stages[i], windows[i], stages[i])) && allWindows;
    Check(allWindows, "keys: each of the 8 windows with its story stage, and the default delay of 3 s");
    Check(Has(log, "links=10 (olk_launch,olk_board,olk_w0,"), "keys: all 10 links of the list are read");
    Check(!Has(log, "list skip") && !Has(log, "ignores") && !Has(log, "names no link"), "keys: no line is skipped or ignored");
    EndSession();
    NewLog();
}

void TestSkipReasons()
{
    const std::string script = std::string("script = ") + Script + "\n";
    const std::string launch = "first_window = after_m01\nstart = launch\nbase = Li01_01_Base\n";
    const std::string board = "first_window = after_m01\nstart = jobboard\nbase = Li01_01_Base\n";
    const std::string offers = "offer_title = 1\noffer_text = 2\noffer_briefing = 3\noffer_icon = 2\n";
    struct Bad {
        std::string nick;     // "-": the section has no nickname line
        std::string body;
        std::string reason;
    } bad[] = {
        {"-", script + launch, "no nickname"},
        {std::string(1001, 'n'), script + launch, "the nickname has more than 1000 characters"},
        {"olb_comma,x", script + launch, "the nickname has a ',' or a ';'"},
        {"olb_semicolon;x", script + launch, "the nickname has a ',' or a ';'"},
        {"olb_noscript", launch, "no script"},
        {"olb_longscript", "script = missions\\olplugin\\" + std::string(38, 'x') + ".ini\n" + launch,
         "script path has more than 59 characters (script=missions\\olplugin\\" + std::string(38, 'x') + ".ini)"},
        {"olb_missing", "script = missions\\olplugin\\missing.ini\n" + launch,
         "script file not found (script=missions\\olplugin\\missing.ini)"},
        {"olb_folder", "script = missions\\olplugin\n" + launch, "script file not found (script=missions\\olplugin)"},
        {"olb_scriptcomma", "script = missions\\olplugin\\a,b.ini\n" + launch,
         "script path has a ',' or a ';' (script=missions\\olplugin\\a,b.ini)"},
        {"olb_nostart", script + "first_window = after_m01\nbase = Li01_01_Base\n", "no start"},
        {"olb_badstart", script + "first_window = after_m01\nstart = dock\nbase = Li01_01_Base\n",
         "unknown start dock"},
        {"olb_nobase", script + "first_window = after_m01\nstart = launch\n", "no base"},
        {"olb_nofirst", script + "start = launch\nbase = Li01_01_Base\n", "no first_window"},
        {"olb_badfirst", script + "first_window = after_m06\nstart = launch\nbase = Li01_01_Base\n",
         "unknown first_window after_m06"},
        {"olb_badlast", script + launch + "last_window = after_m09\n", "unknown last_window after_m09"},
        {"olb_order", script + "first_window = after_m04\nlast_window = after_m03\nstart = launch\nbase = Li01_01_Base\n",
         "last_window after_m03 comes before first_window after_m04"},
        {"olb_delay", script + launch + "delay = soon\n", "delay soon is not a number"},
        {"olb_worth", script + launch + "worth_min = 1.5\n", "worth_min 1.5 is not a whole number of credits"},
        {"olb_worthsign", script + launch + "worth_min = -1\n", "worth_min -1 is not a whole number of credits"},
        {"olb_reward", script + launch + "offer_reward = 99999999999\n", "offer_reward 99999999999 is not a whole number"},
        {"olb_text", script + board + offers + "offer_title = $str:title\n", "offer_title $str:title is not a whole number"},
        {"olb_test", script + launch + "test = yes\n", "test yes is not true or false"},
        {"olb_notitle", script + board + "offer_text = 2\noffer_briefing = 3\noffer_icon = 2\n",
         "a jobboard link needs offer_title"},
        {"olb_notext", script + board + "offer_title = 1\noffer_briefing = 3\noffer_icon = 2\n",
         "a jobboard link needs offer_text"},
        {"olb_nobriefing", script + board + "offer_title = 1\noffer_text = 2\noffer_icon = 2\n",
         "a jobboard link needs offer_briefing"},
        {"olb_noicon", script + board + "offer_title = 1\noffer_text = 2\noffer_briefing = 3\n",
         "a jobboard link needs an offer_icon from 1 to 6"},
        {"olb_icon0", script + board + offers + "offer_icon = 0\n", "a jobboard link needs an offer_icon from 1 to 6"},
        {"olb_icon7", script + board + offers + "offer_icon = 7\n", "a jobboard link needs an offer_icon from 1 to 6"},
        {"olb_good", script + launch, ""},
        {"OLB_GOOD", script + launch, "the list of oltest_skip has a link with this nickname first"},
        // A skipped link is not in the list. So the link of oltest_skip2 with this nickname stays.
        {"olb_later", script + "first_window = after_m01\nbase = Li01_01_Base\n", "no start"},
    };
    std::string list;
    int skips = 0;
    for (const Bad& entry : bad) {
        list += "[OLMission]\n";
        if (entry.nick != "-")
            list += "nickname = " + entry.nick + "\n";
        list += entry.body + "\n";
        if (!entry.reason.empty())
            ++skips;
    }
    UseTestMods({});
    WriteModList("oltest_skip", list);
    // The second list has a link with the nickname of a good link and of a skipped link of the first list.
    WriteModList("oltest_skip2", LaunchLink("olb_good", "delay = 9") + LaunchLink("olb_later"));
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list skip - (oltest_skip line 1): no nickname"), "skip: the log names the mod and the line of the section");
    for (const Bad& entry : bad) {
        if (entry.reason.empty())
            continue;
        std::string name = entry.nick.size() > 40 ? entry.nick.substr(0, 4) + "... (" + std::to_string(entry.nick.size()) +
                                                        " characters)"
                                                  : entry.nick;
        Check(HasSkip(log, entry.nick, entry.reason), Format("skip %s: %s", name.c_str(), entry.reason.c_str()));
    }
    Check(HasSkip(log, "olb_good", "the list of oltest_skip has a link with this nickname first"),
          "skip: a link of a later list with the nickname of an earlier link (the first list wins)");
    Check(CountOf(log, "list skip ") == static_cast<size_t>(skips + 1), Format("skip: one log line for each skipped link (%d)", skips + 1));
    Check(Has(log, "list olb_good mod=oltest_skip start=launch") && Has(log, "links=2 (olb_good,olb_later) api=ok"),
          "skip: the good link of the list stays, so a bad link does not stop the list");
    Check(HasSkip(log, "olb_later", "no start") && Has(log, "list olb_later mod=oltest_skip2 start=launch"),
          "skip: a skipped link does not keep its nickname, so a later good link with the nickname stays");
    EndSession();
    NewLog();
}

void TestIgnoredLines()
{
    std::string list = "\xEF\xBB\xBF; a list with a byte order mark and CR LF line ends\r\n"
                       "nickname = olx_before\r\n"
                       "[OLMission]\r\n"
                       "nickname = oli_main\r\n"
                       "script = missions\\olplugin\\olt01.ini\r\n"
                       "  first_window   =   after_m01  \r\n"
                       "start = launch\r\n"
                       "base = Li01_02_Base\r\n"
                       "base = Li01_01_Base\r\n"
                       "color = red\r\n"
                       "no equals sign here\r\n"
                       "after =\r\n"
                       "delay = -5\r\n"
                       "\r\n"
                       "[Notes]\r\n"
                       "nickname = olx_notes\r\n"
                       "\r\n"
                       "[OLMission]\r\n"
                       "nickname = oli_orphan\r\n"
                       "script = missions\\olplugin\\olt01.ini\r\n"
                       "first_window = after_m01\r\n"
                       "start = jobboard\r\n"
                       "base = Li01_01_Base\r\n"
                       "offer_title = 1\r\noffer_text = 2\r\noffer_briefing = 3\r\noffer_icon = 1\r\n"
                       "after = oli_main\r\n"
                       "after = oli_nobody\r\n"
                       "[OLMission]\r\n"
                       "nickname = oli_late\r\n"
                       "script = missions\\olplugin\\olt01.ini\r\n"
                       "first_window = after_m01\r\n"
                       "start = launch\r\n"
                       "base = Li01_01_Base\r\n"
                       "delay = 100\r\n";
    UseTestMods({});
    WriteModList("oltest_ignore", list);
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list oltest_ignore line 2: the line is before the first section, the plugin ignores it"),
          "ignored: a line before the first section (after a byte order mark)");
    Check(Has(log, "list oltest_ignore line 9: base repeats in the section, the last line counts") &&
              Has(log, "list oli_main mod=oltest_ignore start=launch base=Li01_01_Base first_window=after_m01(5)"),
          "ignored: a repeated key logs a line, the last line counts, and the blanks around a key and a value go");
    Check(Has(log, "list oltest_ignore line 10: unknown key color, the plugin ignores it"), "ignored: an unknown key");
    Check(Has(log, "list oltest_ignore line 11: 'no equals sign here' has no '=', the plugin ignores the line"),
          "ignored: a line with no '='");
    Check(Has(log, "list oltest_ignore line 12: after has no value, the plugin ignores the line"), "ignored: an empty after line");
    Check(Has(log, "list oltest_ignore line 15: unknown section [Notes], the plugin ignores its lines") &&
              !Has(log, "olx_notes") && !Has(log, "olx_before"),
          "ignored: an unknown section and its lines");
    Check(Has(log, "list oli_main: delay -5 is outside 0 to 60, the plugin uses 0") && Has(log, "list oli_main mod=") &&
              Has(log, "delay=0.0"),
          "delay: a delay below 0 becomes 0, with a log line");
    Check(Has(log, "list oli_late: delay 100 is outside 0 to 60, the plugin uses 60") && Has(log, "delay=60.0"),
          "delay: a delay above 60 becomes 60, with a log line");
    Check(Has(log, "list oli_orphan: after oli_nobody names no link, so oli_orphan never starts") &&
              !Has(log, "after oli_main names no link"),
          "after: a line that names no link logs a line, a line that names a link does not");
    Check(Has(log, "links=3 (oli_main,oli_orphan,oli_late) api=ok"), "ignored lines do not stop the list: 3 links");

    // oli_orphan never starts: the job board of Manhattan shows no offer.
    Login();
    LoadSave(WriteSave("orphan.fl", StoryFree, nullptr), "orphan");
    g_calls.clear();
    ol::BaseData enter = {BaseManhattan, Player};
    HostMessage(ol::MsgBaseEnter, &enter);
    Check(!HasCall("offer create"), "after: a link with an after line that names no link never shows an offer");
    EndSession();
    NewLog();

    // The after rule does not apply to a test link. So an after line that names no link does not stop it.
    UseTestMods({});
    WriteModList("oltest_ignore", "[OLMission]\n"
                                  "nickname = oli_testorphan\n"
                                  "script = missions\\olplugin\\olt01.ini\n"
                                  "first_window = after_m01\n"
                                  "start = jobboard\n"
                                  "base = Li01_01_Base\n"
                                  "offer_title = 1\noffer_text = 2\noffer_briefing = 3\noffer_icon = 1\n"
                                  "after = oli_nobody\n"
                                  "test = true\n");
    if (!StartSessionWithMods())
        return Check(false, "session start with a test link");
    log = NewLog();
    Check(Has(log, "list oli_testorphan: after oli_nobody names no link, but oli_testorphan has test = true, so it can start"),
          "after: a test link with a line that names no link logs that it can start");
    Login();
    LoadSave(WriteSave("testorphan.fl", StoryFree, nullptr), "test orphan");
    g_calls.clear();
    HostMessage(ol::MsgBaseEnter, &enter);
    Check(HasCall("offer create"), "after: a test link with an after line that names no link shows its offer");
    EndSession();
    NewLog();
}

void TestFolderOrder()
{
    // The sort of the plugin, with no file system. A plain byte order gives B before a and
    // mod_b before moda. An order with the letters as lower case gives mod_b before modA.
    const char* names[] = {"mod_b", "gamma", "B", "modA", "a", "moda_x"};
    ol::SortModFolders(names, sizeof(names) / sizeof(names[0]));
    std::string sorted;
    for (const char* name : names)
        sorted += std::string(sorted.empty() ? "" : ",") + name;
    Check(sorted == "a,B,gamma,modA,moda_x,mod_b", "order: the sort gives a,B,gamma,modA,moda_x,mod_b, got " + sorted);
    Check(ol::CompareModFolders("moda", "mod_b") < 0 && ol::CompareModFolders("modA", "mod_b") < 0 &&
              ol::CompareModFolders("a", "B") < 0 && ol::CompareModFolders("modA", "MODa") == 0,
          "order: moda and modA come before mod_b, a comes before B, and modA equals MODa");

    // The order of the names with the letters as upper case: alpha, Beta, gamma, modA, mod_b.
    // NTFS gives the folders of a search in this order already. So on NTFS this check finds a
    // wrong case fold, but not a missing sort. The checks above find a sort that does not sort.
    // On NTFS, no check finds a missing call of the sort in MissionList::Read.
    const char* folders[] = {"mod_b", "gamma", "Beta", "modA", "alpha"};
    UseTestMods({});
    for (const char* folder : folders)
        WriteModList(folder, LaunchLink(std::string("olo_") + folder));
    CreateDirectoryA((g_dataDir + "MODS\\nolist").c_str(), nullptr);
    if (!StartSessionWithMods())
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "links=5 (olo_alpha,olo_Beta,olo_gamma,olo_modA,olo_mod_b) api=ok"),
          "order: the lists come in the order of the folder names, and the case of a letter does not count");
    Check(!Has(log, "nolist"), "order: a mod folder with no list gives no log line");
    EndSession();
    NewLog();

    // The two test mods both have olt01. oltest_jobboard comes first, so its link wins.
    if (!UseTestMods({ModLaunch, ModJobBoard}) || !StartSessionWithMods())
        return Check(false, "session start with two test mods");
    log = NewLog();
    Check(HasSkip(log, "olt01", "the list of oltest_jobboard has a link with this nickname first") &&
              Has(log, "list olt01 mod=oltest_jobboard start=jobboard") && Has(log, "links=1 (olt01) api=ok"),
          "duplicate: the test mods give olt01 twice, and the link of the first folder (oltest_jobboard) wins");
    EndSession();
    NewLog();

    // No MODS folder: no link, and the plugin works.
    UseTestMods({});
    RemoveDirectoryA((g_dataDir + "MODS").c_str());
    if (!StartSessionWithMods())
        return Check(false, "session start with no MODS folder");
    log = NewLog();
    Check(Has(log, "lists: no mod folder in") && Has(log, "links=0 (-) api=ok"), "no MODS folder: no link, with a log line");
    Login();
    Check(Has(NewLog(), "login player=1 phase=idle"), "no MODS folder: the plugin is idle, not passive");
    EndSession();
    NewLog();
}

// The path limits of the game folder: a deep test root whose DATA folder has 205 characters.
// The plugin skips a link when the DATA folder and the script path have 260 characters or more,
// and a mod when the path of its list has 260 characters or more.
void TestLongPaths()
{
    const size_t DataLength = 205;   // the DATA folder of the deep root, with its backslash
    const std::string root = g_dataDir.substr(0, g_dataDir.size() - 5);
    if (root.size() + 2 + 5 > DataLength) {
        printf("NOTE the test root path is too long for the test of the path limits, so it does not run\n");
        return;
    }
    const std::string deep = root + std::string(DataLength - 5 - root.size() - 1, 'd') + "\\";
    const std::string mainData = g_dataDir;
    const std::string mainBin = g_binDir;
    const std::string mainPlugin = g_pluginPath;
    g_dataDir = deep + "DATA\\";
    g_binDir = deep + "DLLS\\BIN\\";
    g_pluginPath = g_binDir + "olmissions.dll";
    const std::string scripts = g_dataDir + "MISSIONS\\OLPLUGIN\\";
    for (const std::string& dir : {deep, deep + "DLLS\\", g_binDir, g_dataDir, g_dataDir + "MISSIONS\\", scripts})
        CreateDirectoryA(dir.c_str(), nullptr);
    DeleteFileA((g_binDir + "olmissions.log").c_str());
    NewLog();   // the log mark of the log of the deep root
    bool ready = g_dataDir.size() == DataLength && CopyFileA(mainPlugin.c_str(), g_pluginPath.c_str(), FALSE) &&
                 CopyFileA((mainData + "MISSIONS\\OLPLUGIN\\olt01.ini").c_str(), (scripts + "olt01.ini").c_str(), FALSE) &&
                 UseTestMods({});
    if (ready) {
        // 205 + 55 = 260 characters: skip. 205 + 54 = 259 characters: the length is good, but the file does not exist.
        const std::string join = "missions\\olplugin\\" + std::string(33, 'j') + ".ini";
        const std::string edge = "missions\\olplugin\\" + std::string(32, 'j') + ".ini";
        WriteModList("oltest_long", LaunchLink("olp_good") + "[OLMission]\nnickname = olp_join\nscript = " + join +
                                        "\nfirst_window = after_m01\nstart = launch\nbase = Li01_01_Base\n" +
                                        "[OLMission]\nnickname = olp_edge\nscript = " + edge +
                                        "\nfirst_window = after_m01\nstart = launch\nbase = Li01_01_Base\n");
        // The list path is DATA + "MODS\\" + folder + "\\ol_missions.ini": 259 characters with a folder name
        // of 33 characters, and 260 characters with 34.
        WriteModList(std::string(33, 'm'), LaunchLink("olp_folder"));
        CreateDirectoryA((g_dataDir + "MODS\\" + std::string(34, 'n')).c_str(), nullptr);
        if (StartSessionWithMods()) {
            std::string log = NewLog();
            Check(HasSkip(log, "olp_join", "DATA folder and script path have 260 characters or more (script=" + join + ")"),
                  "path: a link whose DATA folder and script path have 260 characters is skipped");
            Check(HasSkip(log, "olp_edge", "script file not found (script=" + edge + ")"),
                  "path: 259 characters of DATA folder and script path are not too long");
            Check(Has(log, "list skip mod " + std::string(34, 'n') + ": the path of its list has 260 characters or more"),
                  "path: a mod whose list path has 260 characters is skipped");
            Check(Has(log, "links=2 (olp_folder,olp_good) api=ok"),
                  "path: a list path of 259 characters is read, and the good link of the deep root stays");
            EndSession();
        } else {
            Check(false, "session start in the deep test root");
        }
        UseTestMods({});
    } else {
        Check(false, "make the deep test root");
    }
    g_dataDir = mainData;
    g_binDir = mainBin;
    g_pluginPath = mainPlugin;
    NewLog();   // the log mark of the main log again
}

void TestListTooLarge()
{
    UseTestMods({});
    WriteModList("oltest_huge", "");
    std::string path = g_dataDir + "MODS\\oltest_huge\\ol_missions.ini";
    if (!WriteSparseFile(path, 0x7FFFFFFF)) {
        printf("NOTE the disk of the test root has no sparse files, so the test of a 2 GB list does not run\n");
        DeleteFileA(path.c_str());
        return;
    }
    bool started = StartSessionWithMods();
    std::string log = NewLog();
    Check(started && Has(log, "list mod oltest_huge: no memory for the 2147483647 bytes of") &&
              Has(log, "out of memory (mission lists): the plugin stays passive"),
          "a list of 2 GB: no memory, and the plugin stays passive with a log line");
    if (started) {
        Login();
        Check(Has(NewLog(), "login player=1: out of memory, plugin stays passive"), "out of memory: the login keeps the plugin passive");
        Launch(BaseManhattan);
        Check(!HasCall("timer "), "out of memory: no start");
        EndSession();
    }
    NewLog();
    DeleteFileA(path.c_str());
}

}  // namespace

void TestLists()
{
    printf("\n== mission lists: keys, skip reasons, ignored lines, folder order\n");
    TestEachKey();
    TestSkipReasons();
    TestIgnoredLines();
    TestFolderOrder();
    TestLongPaths();
    TestListTooLarge();
}

}  // namespace harness
