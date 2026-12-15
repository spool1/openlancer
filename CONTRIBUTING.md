# Contributing to OpenLancer

OpenLancer is a mod editor for Freelancer (2003). This file tells you how to build OpenLancer, how to run the tests and what a pull request must do. Read the legal rules first. The owner does not merge a pull request that breaks one of them.

## Before you start

1. Read [ROADMAP.md](ROADMAP.md). Each pull request belongs to one milestone of the roadmap. Each open milestone has an issue with the label `roadmap`, and the boxes of the issue are its tasks.
2. For work that is not in a milestone, open an issue first. Wait for an answer from the owner before you start.
3. For a new milestone or a large change, write a short design in the issue. The owner reviews the design before you build it.

Each milestone goes through four steps: design, adversarial review, build and verify.

## Legal rules

1. Do not add game files to the repository.
2. Do not add game data to the repository. Each user links their own game folder.
3. Do not copy text or bytes from a retail file into a test fixture. Write the fixture by hand, or read the retail data when the test runs.
4. Do not add decompiled code or disassembled code. This rule includes code from Freelancer-Decomp and from all other decompilation projects. Do not port such code, and do not copy its names, its structure or its comments.
5. You can use facts about how the retail game works. Write each fact only in your own plain words. Example: "Retail draws the cloud at the zone radii."
6. Do not write names or addresses from a decompiler or a disassembler. Examples are a `FUN_` or `DAT_` name with an address, a `param_` or `uVar` name with a number, and a code address of the game.
7. Keep all third-party license notices. When you add a third-party file or package, add its notice to `NOTICE`. When you copy a file from Librelancer, add it to `docs/VENDORED.md`.
8. Do not add GPL code to the OpenLancer projects or to the engine fork.
9. Do not use "Freelancer" as a name of OpenLancer or of a part of OpenLancer. Use "Freelancer" only to identify the 2003 game.
10. Do not send changes, issues or comments to Librelancer.

When you send a pull request, you agree that your contribution is available under the MIT License of this repository.

CI runs `tools/content_scan.py` in each run. The scan finds retail files, binary files and decompiler output. It cannot find all problems, so the owner also reads each change.

## Build

You need these tools:

- Windows.
- The .NET SDK that `global.json` names.
- Visual Studio 2022 or 2026 with the Desktop C++ workload.
- CMake 4.2 or later.
- Git and Python 3.

Fork the repository on GitHub. Then follow "Set up > Developers" in [README.md](README.md), and clone your fork in step 1. These steps build the engine submodule, run the tests and start the editor.

Do not use `dotnet build --no-incremental`. The engine projects then fail with CS1566. This is a known problem.

The mission plugin for the retail games, `olmissions.dll`, is C++ code in `native/olmissions`. One script builds it, runs its tests and checks the DLL:

```
powershell -NoProfile -ExecutionPolicy Bypass -File native\olmissions\build.ps1 -BuildDir <build folder>
```

Use a build folder outside the repository. The script writes only into the build folder. It stops at the first step that fails, and then its exit code is 1. The steps:

1. CMake configures an x86 build. The retail games are 32-bit programs.
2. CMake builds the Release configuration. The same source gives the same DLL bytes in each build folder.
3. CTest runs the tests of the plugin (see "Run the tests").
4. `python tools/release_check.py plugin` checks the DLL. The DLL must be x86 code, export only `CreateInstance` and `DestroyInstance`, import only from `KERNEL32.dll` and have a version resource. The check prints the versions and the SHA-256 of the DLL.

The product version of the DLL is the version in `src/Directory.Build.props`, for example 1.0.0-dev. A release gives its version with `-Version`, for example `-Version 1.0.0-beta.1+abc1234`. The file version is the number part with a fourth part 0, for example 1.0.0.0. The plugin writes its version into its log.

CI runs the same command in Windows PowerShell in each run. `tools/release.ps1` runs the script with the version of the release and the commit, and puts the DLL into `tools\olmissions` of the release zip. The stage check of the release then checks the DLL again and compares its versions with the release.

The export, Play in the game (Ctrl+F5) and `oltool install` take the plugin from `tools\olmissions\olmissions.dll` next to the program, as the release has it. A build of OpenLancer from its source code has no such file. Without it, the export of a mod with a mission list refuses the packages of each retail target. Play in the game and `oltool install` of such a mod stop with the reason. To export or play such a mod with your own build of OpenLancer:

1. Build the plugin with the script above.
2. Copy `Release\olmissions.dll` of the build folder into the folder `tools\olmissions` next to the program. For the editor, that is the folder of `OpenLancer.Editor.exe`. For `oltool`, it is the folder of `oltool.exe`.

The editor reads the file again at each export and at each Play in the game, so a copy while the editor runs counts.

## Run the tests

Run these commands before each pull request:

```
dotnet test OpenLancer.slnx
python -B -m unittest discover -s tools
python tools/content_scan.py
```

`dotnet test OpenLancer.slnx` runs the unit tests (`tests/OpenLancer.Tests`) and the data tests (`tests/OpenLancer.DataTests`).

When you change `native/olmissions`, also run its build script (see "Build"). CTest runs these tests of the plugin:

- `olmissions_harness` runs the plugin with a fake `Common.dll` and a fake `Server.dll`. It needs no game files.
- `olmissions_harness_source_build` runs the same tests in the layout of a source build: the plugin is next to the program and the game DLLs in `bin`. The plugin finds `DATA` from the folder of `Common.dll`, so both layouts must pass.
- `olmissions_harness_long_paths` runs the tests of the path limits in a test root whose `DATA` folder has 205 characters.
- `olmissions_scenarios` runs each scenario of `tests/parity/olmissions-scenarios.json` with the same fake DLLs. A scenario sends game messages to the plugin and compares its decisions and its save section with the file. The file uses only game messages and decisions, so that OpenLancer Play can run the same scenarios with its mission lists. The fork test `ListMissionScenarioTests` runs each scenario of the same file with the list runner of the engine. So when you change the file or the rules of the plugin, also run the fork tests (see below).
- `olmissions_ini_rules` reads `test/data/ini_rules.ini` with the fake `Common.dll` and compares the result with `test/data/ini_rules.txt`. The file has a case of each rule of the INI reader of the games that the fake copies.
- `olmissions_harness_root` makes sure that each DLL of a harness run comes from the DLL folder of that run.
- `olmissions_retail_base` and `olmissions_retail_hde` run the plugin with the DLLs of your own game, in both layouts. They also compare the INI reader of the game with `test/data/ini_rules.txt`. Set `OPENLANCER_BASE` to the folder of the retail game data and `OPENLANCER_HDE` to the folder of the HD Edition. Each folder holds `EXE`. The tests copy the game DLLs into the build folder and never write into the game folder. Without a variable, its test skips. CI has no game files, so these two tests skip in CI.

The test of the issue forms, `tools/test_issue_forms.py`, needs PyYAML (`python -m pip install PyYAML==6.0.3`). Without PyYAML, the tests that read the forms skip.

The process tests of the unit tests start a small stub program, `tests/OpenLancer.TestStub`, in place of a game. The build of the unit tests puts the stub next to the tests.

The unit tests run in parallel on threads of the .NET thread pool. A test that blocks holds its thread, and on a busy computer the work that the test waits for then cannot get a thread. So a test awaits a task, for example with `WaitAsync` and the cancel token of the test. It does not block on a task, and it does not sleep in a wait loop.

The test kit has one known exception: `AgentCalls.Call` of the agent tests blocks on the tail of a tool call. The time limit of the tool stops that wait. Do not copy this helper into new tests.

Start blocking work that a test waits for through `OwnThread`, for example a check, a process read or an export. `OwnThread` gives the work a thread of its own. `ProcessThreadTests` lists the members that start such work. Add each new member to that list.

The retail tests in the data tests need your own game data. CI has no game data, so the retail tests skip in CI. To run them:

1. Extract the game data from your own retail disc of the game.
2. Set `OPENLANCER_BASE` to the folder that holds `DATA` and `EXE`. Or put the folder at `..\GameData\base`, next to the repository.
3. Check the folder with `python tools\verify_base.py <folder>`. The retail tests expect the data of the English retail 1.0 disc, which gives the digest in README.md. With the data of another version, some retail tests can fail.

Without game data, the retail tests skip. A skipped test is not a passed test. Write the passed, failed and skipped counts of your retail run in the pull request.

Some retail tests have a timing gate, for example "the run of the 14 story scripts takes less than 2 s". These tests have the trait `Category=Performance`. Each measure runs with a high priority. The gates are of two kinds:

- A gate on a first run measures one run. Examples are the first run of the story scripts and the first build of an index. A second run is faster, because the runtime compiled the code and filled the caches. So the gate does not try again. A gate on a step that the test cannot run again, for example a delete, also measures one run.
- A gate on a step that runs often takes the best of its tries. While the best try is over the limit, the gate tries again. All gates of one test try again for up to 60 s in total. So a short burst of other work, for example the unit tests or another build, does not fail these gates.

A first run with cold code is slower than a first run with warm code, so the two runs have different limits. For example, the catch-up test of the retail systems (P06 in `SceneApplierRetailTests`) has two limits for the first catch-up of a system:

- The cold first catch-up is the first catch-up of the test. No warm-up runs before it. The gate measures one run with no retry, and the limit is 250 ms.
- The first catch-up of each other system runs with warm code. The limit is 100 ms, and the gate can try again.

A burst of other work can fail a gate that measures one run. A long build can also slow the computer for longer than 60 s. When a gate fails on a busy computer, run the gates alone:

```
dotnet test tests/OpenLancer.DataTests --filter Category=Performance
```

When you change the engine fork, also run the fork tests:

```
dotnet test external\Librelancer\src\LibreLancer.Tests\LibreLancer.Tests.csproj
```

## Pull requests

- Put one topic in each pull request.
- Name the milestone, for example `Milestone: M23`.
- Write the title as a commit subject: imperative and in STE. Example: "Add prop groups to the asset browser (M23)". The owner squashes the pull request into one commit with this title.
- Add a test for each change. A bug fix starts with a test that fails without the fix.
- A raw string literal takes the line ends of its source file. When a test compares a literal with text that the code writes, call `.ReplaceLineEndings("\n")` on the literal. Then the test passes with LF and with CRLF line ends.
- Update the docs that describe the changed behavior.
- Write prose in Simplified Technical English (STE): short sentences, active voice, no semicolons and no contractions. This rule applies to docs, comments, UI text, error messages, commit messages and pull request text. The full checklist is in the section "Writing style" of AGENTS.md.
- When Unity has an equivalent behavior, follow Unity.
- Make sure that CI passes.
- Do not write paths of your machine, user names or private URLs in code, docs or tests.
- Do not add Markdown files. The repository keeps only `README.md`, `CONTRIBUTING.md`, `AGENTS.md`, `CLAUDE.md`, `ROADMAP.md`, `.github/pull_request_template.md`, `data-manifest/README.md`, the files in `docs/` and the release notes in `release/notes/`. A new file in `docs/` or `release/notes/` needs the approval of the owner. Put your own notes in `notes/`. Git ignores that folder.

Comments and docs cite decisions such as `D81` and designs such as "the M21 design". These records are not public. If a rule is not clear, ask in the pull request. In new code, write the rule itself in plain words.

## Engine changes

The engine is our fork of Librelancer at `external/Librelancer`: the repository `spool1/openlancer-engine`, branch `openlancer`.

1. Make each engine change a separate commit in the fork.
2. Start the commit subject with the next free change number from [docs/UPSTREAM.md](docs/UPSTREAM.md). Example of an earlier commit: `OL-0028: Nebulas fill their whole zone`.
3. Open a pull request on `spool1/openlancer-engine` against `openlancer`.
4. Open a pull request on `spool1/openlancer` that moves the submodule pointer to your fork commit. Add the row of the change to `docs/UPSTREAM.md` in the same pull request.
5. Link the two pull requests.

Do not change `.gitmodules`. The submodule URL stays `https://github.com/spool1/openlancer-engine.git`. CI gets your fork commit from the pull request of step 3.

CI builds and tests the pair. The owner merges the fork pull request so that your commit keeps its ID. Then the owner merges the OpenLancer pull request. If another change takes your number first, the owner tells you the new number.

## Review checklist

The owner uses this list for each pull request.

1. The pull request has one topic. It names its milestone or its issue.
2. The diff adds no game file and no game data. Test fixtures are small and written by hand.
3. The diff has no decompiled code. Look for decompiler style also when the scan passes. Signs are names that look made by a machine, unexplained offsets and casts between unrelated types. Other signs are chains of goto and code that does not match the files around it.
4. Facts about the retail game are in plain words, without decompiler names or addresses.
5. `NOTICE` has each new third-party file or package, and `docs/VENDORED.md` has each file copied from Librelancer. The diff has no GPL code. No new name uses "Freelancer".
6. Each change has a test, and the test fails without the change.
7. CI passed. For a change to data handling, saves, Play or the engine, the pull request gives the counts of a local retail run.
8. For a change to data handling, saves, Play or the engine, run the retail tests yourself. Check out the pull request and use your own game data.
9. Each engine change is a separate OL commit in the fork, with a row in `docs/UPSTREAM.md`. The fork tests pass. The diff does not change `.gitmodules`.
10. The behavior follows Unity where Unity has an equivalent. The editor never leaves data that can crash the game.
11. The docs are up to date, and the prose is in STE.
12. The diff adds no Markdown file outside the list.
