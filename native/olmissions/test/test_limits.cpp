// test_limits.cpp - the tests of full lists, long nicknames and bad script paths.
// Our own code, test use only.

#include <cstdio>
#include <string>

#include "harness.h"

namespace harness {
namespace {

// A unique nickname of 31 characters, the longest that the plugin keeps.
std::string LongNick(int i)
{
    return Format("olx_long_nickname_%02d_abcdefghij", i);
}

std::string ListEntryText(const std::string& nick, const std::string& script)
{
    return "[" + nick + "]\nscript = " + script + "\nstart = launch\nbase = Li01_01_Base\n\n";
}

}  // namespace

// The plugin process must survive full lists of long nicknames: a CRT invalid-parameter
// error ends the process, so the checks after each step only run when the step was safe.
void TestLimits()
{
    printf("\n== limits: full lists, long nicknames, bad script paths\n");
    const std::string goodScript = "missions\\olplugin\\olt01.ini";
    const std::string longScript = "missions\\olplugin\\" + std::string(38, 'x') + ".ini";   // 60 characters
    std::string list;
    for (int i = 0; i < 30; ++i)
        list += ListEntryText(LongNick(i), goodScript);
    list += ListEntryText("olx_toolong", longScript);
    list += ListEntryText("olx_missing", "missions\\olplugin\\missing.ini");
    list += ListEntryText("olx_folder", "missions\\olplugin");
    list += ListEntryText(LongNick(30), goodScript);
    list += ListEntryText(LongNick(31), goodScript);
    list += ListEntryText("olx_over_max", goodScript);
    WriteTextFile(g_binDir + "olmissions-limits.ini", list);

    if (!StartSession("olmissions-limits.ini"))
        return Check(false, "session start");
    std::string log = NewLog();
    Check(Has(log, "list skip olx_toolong: script path has more than 59 characters"),
          "list: a script path of 60 characters is skipped");
    Check(Has(log, "list skip olx_missing: script file not found"), "list: a missing script file is skipped");
    Check(Has(log, "list skip olx_folder: script file not found"), "list: a folder instead of a file is skipped");
    Check(!Has(log, "list olx_over_max "), "list: entries after 32 good ones are not read");
    size_t create = log.find("create flid=100 name=olmissions-limits.ini missions=32 (olx_long_nickname_00_abcdefghij,");
    size_t end = log.find(",...) api=ok", create == std::string::npos ? 0 : create);
    Check(create != std::string::npos && end != std::string::npos,
          "create: 32 entries with 31-character nicknames, the logged list ends with '...' (no CRT stop)");
    EndSession();
    NewLog();

    // 70 done lines of 31 characters in a save: the plugin keeps 64 of them.
    if (!StartSession("olmissions.ini"))
        return Check(false, "session start");
    Login();
    std::string done;
    for (int i = 0; i < 70; ++i)
        done += "done = " + LongNick(i) + "\n";
    LoadSave(WriteOlSave("done70.fl", done), "70 done lines");
    log = NewLog();
    Check(Has(log, "done=olx_long_nickname_00_abcdefghij,") && Has(log, ",... running=-"),
          "load: a done list of 64 long nicknames is logged with '...' (no CRT stop)");
    std::string saved = ReadFileText(WriteSave("done64.fl", StoryFree, nullptr));
    log = NewLog();
    Check(CountOf(saved, "\ndone = ") == 64 && Has(saved, "done = " + LongNick(63) + "\n") &&
              !Has(saved, LongNick(64)),
          "save: all 64 kept done lines are written, the rest are dropped");
    Check(Has(log, "save player=1 running=- done=olx_long_nickname_00_abcdefghij,") && Has(log, ",... worth="),
          "save: the log line ends the done list with '...' (no CRT stop)");
    EndSession();
    NewLog();

    // A running mission in the save with a bad script path is dropped, and no script starts.
    struct BadSave { const char* file; std::string script; const char* reason; } bad[] = {
        {"badlong.fl", longScript, "script path has more than 59 characters"},
        {"badmissing.fl", "missions\\olplugin\\missing.ini", "script file not found"},
        {"badempty.fl", "", "no script path"},
    };
    for (const BadSave& save : bad) {
        if (!StartSession("olmissions.ini"))
            return Check(false, "session start");
        Login();
        std::string body = "running = olt01\n";
        if (!save.script.empty())
            body += "script = " + save.script + "\n";
        g_calls.clear();
        LoadSave(WriteOlSave(save.file, body), save.file);
        log = NewLog();
        Check(Has(log, Format("load: running=olt01 dropped: %s", save.reason)) && !HasCall("create "),
              Format("load %s: the running mission is dropped (%s), no script created", save.file, save.reason));
        EndSession();
        NewLog();
    }
}

}  // namespace harness
