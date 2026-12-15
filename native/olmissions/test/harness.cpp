// harness.cpp - offline test of olmissions.dll without a game boot.
//
// The harness loads the real olmissions.dll, a Common.dll (INI_Reader and FmtStr) and
// msvcrt.dll (the save FILE*). The Common.dll is the DLL of a game or the fake Common.dll of
// the build (fake_common.cpp), which needs no game files. A fake Server.dll forwards the game functions
// to harness_core.cpp, which keeps a small fake world: one player, cash, the live mission
// id, timers and fake mission scripts. The fake scripts send the messages in the order of
// the retail game (accept, success, save, load).
// Our own code, test use only.
//
// Files: harness.cpp has the modes and the setup. harness.h and harness_core.cpp have the
// shared parts. Each test_*.cpp file has one group of tests.
//
// The harness never writes into the DLL folder that it gets. It copies all DLLs of that
// folder into its own test root below the folder of harness.exe and loads them from there.
//
// Usage:
//   harness.exe run <game name> <DLL folder> <olmissions.dll> <data folder>
//   harness.exe retail <game name> <DLL folder> <olmissions.dll> <data folder>
//   harness.exe scenarios <game name> <DLL folder> <olmissions.dll> <scenario file>
//   harness.exe script <game name> <DLL folder> <ini file>
// The data folder holds the test mods (MODS\<mod>\ol_missions.ini) and the test script
// (MISSIONS\olplugin\olt01.ini). The harness copies them into DATA of its test root.
// run:       the offline tests with the Common.dll of the DLL folder and the fake Server.dll.
//            The DLL folder is the EXE folder of a game or the fake folder of the build.
// retail:    the retail Server.dll of the DLL folder loads the plugin (the loader test).
// scenarios: the scenarios of the shared scenario file (scenarios.cpp), with the Common.dll of
//            the DLL folder and the fake Server.dll. Each scenario writes its own lists and
//            scripts into DATA of the test root.
// script:    prints an INI file as the INI_Reader of the DLL folder reads it.
// The game name is part of the name of the test root: root-<game name>, retail-<game name>,
// scenarios-<game name> or script-<game name>, for example root-base, root-fake or retail-hde.

#define WIN32_LEAN_AND_MEAN
#include <windows.h>

#include <cctype>
#include <cstdio>
#include <cstring>
#include <string>

#include "harness.h"

namespace harness {
namespace {

// ---------------------------------------------------------------------------
// Setup
// ---------------------------------------------------------------------------

// Copies a file and clears its read-only flag. A game folder can hold read-only files, and
// the next run must be able to replace the copy.
bool CopyTo(const std::string& from, const std::string& to)
{
    SetFileAttributesA(to.c_str(), FILE_ATTRIBUTE_NORMAL);
    if (!CopyFileA(from.c_str(), to.c_str(), FALSE)) {
        printf("FAIL copy %s -> %s (error %lu)\n", from.c_str(), to.c_str(), GetLastError());
        return false;
    }
    SetFileAttributesA(to.c_str(), FILE_ATTRIBUTE_NORMAL);
    return true;
}

std::string ExeDir()
{
    char path[MAX_PATH];
    GetModuleFileNameA(nullptr, path, MAX_PATH);
    char* slash = strrchr(path, '\\');
    if (slash != nullptr)
        slash[1] = '\0';
    return path;
}

// The test root of a mode: <folder of harness.exe>\<prefix>-<game name>\, with the copies of
// the game DLLs in its EXE folder, or in its bin folder for a source build.
// The two layouts of a game. In an installed game, EXE holds the program and the game DLLs, and
// DLLS\BIN holds the plugin. In a source build, bin holds the program, the game DLLs and the
// plugin.
enum class Layout { Installed, SourceBuild };

struct TestRoot {
    std::string root;
    std::string gameDir;   // the folder of the game DLLs: EXE, or bin of a source build
    Layout layout = Layout::Installed;
};

// Deletes each DLL in folder, so no copy of an earlier run stays.
bool DeleteDlls(const std::string& folder)
{
    WIN32_FIND_DATAA found;
    HANDLE find = FindFirstFileA((folder + "*.dll").c_str(), &found);
    if (find == INVALID_HANDLE_VALUE)
        return true;
    bool ok = true;
    do {
        if ((found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
            continue;
        std::string path = folder + found.cFileName;
        SetFileAttributesA(path.c_str(), FILE_ATTRIBUTE_NORMAL);
        if (!DeleteFileA(path.c_str())) {
            printf("FAIL cannot delete the copy of an earlier run: %s (error %lu)\n", path.c_str(), GetLastError());
            ok = false;
        }
    } while (FindNextFileA(find, &found));
    FindClose(find);
    return ok;
}

// Makes the test root, deletes the DLL copies of an earlier run and copies each DLL of
// dllFolder into its EXE folder. The harness loads the game DLLs only from these copies, so
// it never writes into dllFolder. dllFolder must hold Common.dll, and also Server.dll when
// needServer is true. So each DLL of a run comes from dllFolder.
bool MakeTestRoot(const std::string& prefix, const std::string& game, const std::string& dllFolder, bool needServer,
                  TestRoot& out, Layout layout = Layout::Installed)
{
    out.root = ExeDir() + prefix + "-" + game + "\\";
    out.layout = layout;
    out.gameDir = out.root + (layout == Layout::SourceBuild ? "bin\\" : "EXE\\");
    auto has = [&dllFolder](const char* name) {
        return GetFileAttributesA((dllFolder + "\\" + name).c_str()) != INVALID_FILE_ATTRIBUTES;
    };
    const char* missing = !has("Common.dll") ? "Common.dll" : needServer && !has("Server.dll") ? "Server.dll" : nullptr;
    if (missing != nullptr) {
        printf("FAIL the DLL folder %s has no %s\n", dllFolder.c_str(), missing);
        return false;
    }
    CreateDirectoryA(out.root.c_str(), nullptr);
    CreateDirectoryA(out.gameDir.c_str(), nullptr);
    if (!DeleteDlls(out.gameDir))
        return false;
    WIN32_FIND_DATAA found;
    HANDLE find = FindFirstFileA((dllFolder + "\\*.dll").c_str(), &found);
    if (find == INVALID_HANDLE_VALUE) {
        printf("FAIL no DLL in %s (error %lu)\n", dllFolder.c_str(), GetLastError());
        return false;
    }
    int copied = 0;
    bool ok = true;
    do {
        if ((found.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0)
            continue;
        ok = CopyTo(dllFolder + "\\" + found.cFileName, out.gameDir + found.cFileName);
        ++copied;
    } while (ok && FindNextFileA(find, &found));
    FindClose(find);
    printf("game DLLs: %d copied from %s to %s\n", copied, dllFolder.c_str(), out.gameDir.c_str());
    return ok;
}

// Makes the plugin folder, DATA and DATA\MODS in the test root and deletes the plugin logs of an
// earlier run. The plugin folder is DLLS\BIN, or the folder of the game DLLs in a source build.
void MakeRootFolders(const TestRoot& test)
{
    const std::string& root = test.root;
    g_binDir = test.layout == Layout::SourceBuild ? test.gameDir : root + "DLLS\\BIN\\";
    g_dataDir = root + "DATA\\";
    if (test.layout == Layout::Installed)
        CreateDirectoryA((root + "DLLS\\").c_str(), nullptr);
    for (const std::string& dir : {g_binDir, g_dataDir, g_dataDir + "MODS\\"})
        CreateDirectoryA(dir.c_str(), nullptr);
    DeleteFileA((g_binDir + "olmissions.log").c_str());
    DeleteFileA((g_binDir + "olmissions.log.old").c_str());
}

// Makes the folders of the test root and copies the test script into DATA. Each session
// copies the test mods that it needs (UseTestMods).
bool MakeGameFolders(const TestRoot& test, const std::string& dataFolder)
{
    MakeRootFolders(test);
    g_fixtureDir = dataFolder + "\\";
    std::string scripts = g_dataDir + "MISSIONS\\OLPLUGIN\\";
    for (const std::string& dir : {g_dataDir + "MISSIONS\\", scripts})
        CreateDirectoryA(dir.c_str(), nullptr);
    return CopyTo(g_fixtureDir + "MISSIONS\\olplugin\\olt01.ini", scripts + "olt01.ini");
}

std::string FullPath(const std::string& path)
{
    char full[MAX_PATH] = {};
    DWORD length = GetFullPathNameA(path.c_str(), MAX_PATH, full, nullptr);
    return length > 0 && length < MAX_PATH ? full : path;
}

// Checks that the loaded module of this name is the copy in the test root. MakeTestRoot deletes
// the copies of an earlier run, so the copy comes from the DLL folder of this run. So a run can
// never pass with a DLL from another folder, for example a fake DLL of the build.
bool CheckLoadedCopy(const char* module, const std::string& gameDir)
{
    char loaded[MAX_PATH] = {};
    HMODULE handle = GetModuleHandleA(module);
    if (handle == nullptr || GetModuleFileNameA(handle, loaded, MAX_PATH) == 0)
        strcpy_s(loaded, "(not loaded)");
    std::string expected = FullPath(gameDir + module);
    bool ok = _stricmp(FullPath(loaded).c_str(), expected.c_str()) == 0;
    Check(ok, Format("the loaded %s is the copy in the test root: %s", module, loaded));
    return ok;
}

// The setup of the offline modes after the folders: the save folder, the copy of the plugin,
// the Common.dll of the test root and the fake Server.dll. Returns 0, or the exit code.
int PrepareOffline(const TestRoot& test, const std::string& pluginDll)
{
    g_saveDir = test.root + "saves\\";
    CreateDirectoryA(g_saveDir.c_str(), nullptr);
    g_pluginPath = g_binDir + "olmissions.dll";
    if (!CopyTo(pluginDll, g_pluginPath))
        return 2;
    if (!LoadCommon(test.gameDir))
        return 2;
    if (!CheckLoadedCopy("Common.dll", test.gameDir))
        return 1;
    return InstallFakeServer(ExeDir() + "server.dll") ? 0 : 2;
}

int Result()
{
    printf("\nRESULT %s: %d passed, %d failed (plugin log: %solmissions.log)\n", g_fail == 0 ? "PASS" : "FAIL", g_pass,
           g_fail, g_binDir.c_str());
    return g_fail == 0 ? 0 : 1;
}

// The offline tests. The prefix names the test root of the layout.
int RunTests(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
             const std::string& dataFolder, Layout layout)
{
    TestRoot test;
    if (!MakeTestRoot(layout == Layout::SourceBuild ? "source" : "root", game, dllFolder, false, test, layout))
        return 2;
    if (!MakeGameFolders(test, dataFolder))
        return 2;
    if (int code = PrepareOffline(test, pluginDll))
        return code;

    TestLogLimit();
    TestNewGame();
    TestStartAndSuccess();
    TestSaveLoad();
    TestSaveVersions();
    TestRepair();
    TestStoryHandOff();
    TestStoryOrder();
    TestGatesAndEdges();
    TestLinkGates();
    TestJobBoard();
    TestSeveralOffers();
    TestLists();
    TestLimits();
    TestInstances();
    return Result();
}

// The path limits of the game folder need a DATA folder of 205 characters. The plugin finds DATA
// from the folder of common.dll, so the deep folder is the test root of its own process.
int RunLongPaths(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
                 const std::string& dataFolder)
{
    const std::string prefix = "long";
    const size_t used = ExeDir().size() + prefix.size() + 1 + game.size() + 1 + 5;   // "-", "\\", "DATA\\"
    if (used > LongDataLength) {
        printf("NOTE the folder of harness.exe is too long for the test of the path limits, so it does not run\n");
        return Result();
    }
    TestRoot test;
    if (!MakeTestRoot(prefix + std::string(LongDataLength - used, 'd'), game, dllFolder, false, test))
        return 2;
    if (!MakeGameFolders(test, dataFolder))
        return 2;
    if (int code = PrepareOffline(test, pluginDll))
        return code;
    TestLongPaths();
    return Result();
}

int RunScenarios(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
                 const std::string& scenarioFile)
{
    TestRoot test;
    if (!MakeTestRoot("scenarios", game, dllFolder, false, test))
        return 2;
    MakeRootFolders(test);
    if (int code = PrepareOffline(test, pluginDll))
        return code;
    RunScenarioFile(scenarioFile);
    return Result();
}

// Prints every section and value of an INI file as the INI_Reader of the game sees it: the
// line number, each value as a text, a whole number and a number with a fraction, and the
// text of the first index after the last value. The CTest entries compare the dump of
// test/data/ini_rules.ini with test/data/ini_rules.txt.
int DumpScript(const std::string& game, const std::string& dllFolder, const std::string& path)
{
    TestRoot test;
    if (!MakeTestRoot("script", game, dllFolder, false, test) || !LoadCommon(test.gameDir))
        return 2;
    if (!CheckLoadedCopy("Common.dll", test.gameDir))
        return 1;
    void* reader = OpenReader(path);
    auto printValues = [reader]() {
        while (g_ini.readValue(reader)) {
            unsigned count = g_ini.count(reader);
            printf("  %s (%u) line=%d", g_ini.valueName(reader), count, g_ini.lineNum(reader));
            for (unsigned i = 0; i < count; ++i)
                printf(" | '%s' int=%d float=%g", g_ini.str(reader, i), g_ini.num(reader, i),
                       static_cast<double>(g_ini.flt(reader, i)));
            printf(" | after the last value: '%s'\n", g_ini.str(reader, count));
        }
    };
    printf("(before the first header)\n");
    printValues();
    int sections = 0;
    while (g_ini.readHeader(reader)) {
        ++sections;
        printf("[%s] line=%d\n", g_ini.headerName(reader), g_ini.lineNum(reader));
        printValues();
    }
    printf("sections=%d end line=%d\n", sections, g_ini.lineNum(reader));
    CloseReader(reader);
    return sections > 0 ? 0 : 1;
}

// The retail loader path without a game: the real Server.dll of a game loads the plugin
// with its own pub::Controller::Create and sends it messages with its own
// pub::Controller::_SendMessage. This proves the export names, the cdecl CreateInstance
// call and the member call of slot 0 against the retail code of that game.
int RetailLoader(const std::string& game, const std::string& dllFolder, const std::string& pluginDll,
                 const std::string& dataFolder)
{
    TestRoot test;
    if (!MakeTestRoot("retail", game, dllFolder, true, test))
        return 2;
    // The plugin reads the lists of DATA\MODS. It skips a link whose script file is not under DATA.
    if (!MakeGameFolders(test, dataFolder) || !UseTestMods({ModLaunch}))
        return 2;
    std::string bin = g_binDir;
    std::string plugin = bin + "olmissions.dll";
    if (!CopyTo(pluginDll, plugin))
        return 2;

    // Watchdog: retail code can show a modal error box when it expects a started game. The
    // box can take the focus. This thread ends this test process (and only it) after 30 s.
    HANDLE watchdog = CreateThread(nullptr, 0, [](void*) -> DWORD {
        Sleep(30000);
        printf("\nRESULT FAIL: watchdog stopped the test after 30 s\n");
        fflush(stdout);
        TerminateProcess(GetCurrentProcess(), 3);
        return 0;
    }, nullptr, 0, nullptr);
    if (watchdog == nullptr) {
        printf("FAIL cannot start the watchdog thread: no retail code runs without it\n");
        return 2;
    }
    CloseHandle(watchdog);

    std::string serverPath = test.gameDir + "Server.dll";
    HMODULE server = LoadLibraryExA(serverPath.c_str(), nullptr, LOAD_WITH_ALTERED_SEARCH_PATH);
    Check(server != nullptr, Format("retail Server.dll loads in a test process: %s", serverPath.c_str()));
    if (server == nullptr)
        return 1;
    bool copies = CheckLoadedCopy("Server.dll", test.gameDir);
    copies = CheckLoadedCopy("Common.dll", test.gameDir) && copies;
    if (!copies) {
        TerminateProcess(GetCurrentProcess(), 1);
        return 1;
    }
    typedef unsigned (__cdecl* CreateFn)(const char*, const char*, const void*, int);
    typedef int (__cdecl* SendFn)(const unsigned&, int, const void*);
    typedef void (__cdecl* DestroyFn)(unsigned);
    CreateFn create = reinterpret_cast<CreateFn>(
        GetProcAddress(server, "?Create@Controller@pub@@YAIPBD0PBUCreateParms@12@W4PRIORITY@12@@Z"));
    SendFn send = reinterpret_cast<SendFn>(GetProcAddress(server, "?_SendMessage@Controller@pub@@YAHABIHPBX@Z"));
    DestroyFn destroy = reinterpret_cast<DestroyFn>(GetProcAddress(server, "?Destroy@Controller@pub@@YAXI@Z"));
    Check(create != nullptr && send != nullptr && destroy != nullptr, "retail Create, _SendMessage and Destroy found");
    if (create == nullptr || send == nullptr || destroy == nullptr)
        return 1;

    // The id maker can give 0 for its first id. Create then returns 0 before it loads anything.
    unsigned flid = create(plugin.c_str(), "olmissions", nullptr, ol::PrioNormal);
    if (flid == 0)
        flid = create(plugin.c_str(), "olmissions", nullptr, ol::PrioNormal);
    Check(flid != 0, Format("retail pub::Controller::Create loads the plugin and keeps it: flid=%u", flid));
    std::string log = NewLog();
    CheckAttachVersion(log, plugin);
    Check(Has(log, Format("CreateInstance flid=%u name=olmissions parms=00000000", flid)),
          "retail Create calls CreateInstance(flid, name, NULL) with the name of the DLL line");
    Check(Has(log, Format("list olt01 mod=%s start=launch", ModLaunch)) && Has(log, "links=1 (olt01) api=ok"),
          "the plugin reads the list of DATA\\MODS and finds all 28 game functions in this game's Server.dll, "
          "Common.dll, msvcrt.dll");

    // RULE for each send in this test: send only a message whose plugin handler calls no
    // universe or player function of the game. The universe and the player exist only in a
    // started server. Outside it, retail code shows a modal DACOM::STANDARD_DUMP error box.
    // So never send PlayerLogin, PlayerLoad, PlayerLaunch, BaseEnter, the timer or a
    // worth or mission message here. Before you add a message, read its handler in
    // olmissions.cpp and list each game function that it reaches.
    // AbortMission: the plugin only compares the player id (0 here) and logs. No game call.
    ol::AbortData abort = {0, 0x1234};
    send(flid, ol::MsgAbortMission, &abort);
    log = NewLog();
    Check(Has(log, "abort mission=4660 (ours=0)"), "retail _SendMessage reaches slot 0 with the message data (member call)");

    // A second DLL line: the retail Create loads the same DLL again and calls CreateInstance
    // again. The passive instance ignores each message, so the abort message is safe.
    unsigned second = create(plugin.c_str(), "olmissions", nullptr, ol::PrioNormal);
    send(second, ol::MsgAbortMission, &abort);
    log = NewLog();
    Check(second != 0 && second != flid &&
              Has(log, Format("CreateInstance flid=%u: the plugin flid=%u is active, so this instance stays passive",
                              second, flid)) &&
              !Has(log, "abort mission="),
          "retail Create for a second DLL line: the second instance stays passive and ignores a message");
    // The retail Destroy only puts the controller in a queue. The next server tick calls
    // DestroyInstance, and this test runs no tick. The offline tests check the end of the hold.
    destroy(second);
    destroy(flid);
    printf("\nRESULT %s: %d passed, %d failed (plugin log: %solmissions.log)\n", g_fail == 0 ? "PASS" : "FAIL", g_pass,
           g_fail, bin.c_str());
    fflush(stdout);
    // End without the DLL detach code of the retail DLLs, which expects a started game.
    TerminateProcess(GetCurrentProcess(), g_fail == 0 ? 0 : 1);
    return g_fail == 0 ? 0 : 1;
}

// A crash in a test fails the test with no dialog: the filter prints the exception and
// ends this process with exit code 4.
LONG WINAPI CrashFilter(EXCEPTION_POINTERS* info)
{
    const EXCEPTION_RECORD* record = info != nullptr ? info->ExceptionRecord : nullptr;
    printf("\nRESULT FAIL: unhandled exception 0x%08lX\n", record != nullptr ? record->ExceptionCode : 0ul);
    fflush(stdout);
    TerminateProcess(GetCurrentProcess(), 4);
    return EXCEPTION_EXECUTE_HANDLER;
}

// A game name names a folder of the test root, so it holds only letters, digits, '-' and '_'.
bool ValidGameName(const char* name)
{
    if (name[0] == '\0')
        return false;
    for (const char* c = name; *c != '\0'; ++c) {
        if (!isalnum(static_cast<unsigned char>(*c)) && *c != '-' && *c != '_')
            return false;
    }
    return true;
}

}  // namespace
}  // namespace harness

int main(int argc, char** argv)
{
    setvbuf(stdout, nullptr, _IONBF, 0);
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    SetUnhandledExceptionFilter(harness::CrashFilter);
    if (argc >= 3 && !harness::ValidGameName(argv[2])) {
        printf("FAIL game name '%s': use only letters, digits, '-' and '_'\n", argv[2]);
        return 2;
    }
    if (argc == 6 && strcmp(argv[1], "run") == 0)
        return harness::RunTests(argv[2], argv[3], argv[4], argv[5], harness::Layout::Installed);
    if (argc == 6 && strcmp(argv[1], "source-build") == 0)
        return harness::RunTests(argv[2], argv[3], argv[4], argv[5], harness::Layout::SourceBuild);
    if (argc == 6 && strcmp(argv[1], "long-paths") == 0)
        return harness::RunLongPaths(argv[2], argv[3], argv[4], argv[5]);
    if (argc == 6 && strcmp(argv[1], "retail") == 0)
        return harness::RetailLoader(argv[2], argv[3], argv[4], argv[5]);
    if (argc == 6 && strcmp(argv[1], "scenarios") == 0)
        return harness::RunScenarios(argv[2], argv[3], argv[4], argv[5]);
    if (argc == 5 && strcmp(argv[1], "script") == 0)
        return harness::DumpScript(argv[2], argv[3], argv[4]);
    printf("usage: harness.exe run <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe source-build <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe long-paths <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe retail <game name> <DLL folder> <olmissions.dll> <data folder>\n"
           "       harness.exe scenarios <game name> <DLL folder> <olmissions.dll> <scenario file>\n"
           "       harness.exe script <game name> <DLL folder> <ini file>\n");
    return 2;
}
