"""Tests of the help pages for the users of the release zip (#61).

Run them with: python -B -m unittest discover -s tools

docs/GETTING_STARTED.md and docs/TROUBLESHOOTING.md name the same supported games and the same Play support as the
README table "Supported games" (the owner decided this on 2026-11-14). They name the project of the source build only in
the words of the README row and of the README sentence. Each relative link of the pages names a file and a heading that
exist.
"""
import json
import os
import re
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import content_scan  # noqa: E402
import release_check  # noqa: E402
from test_release_check import internal_ids  # noqa: E402

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PAGES = ("docs/GETTING_STARTED.md", "docs/TROUBLESHOOTING.md")
README = "README.md"
GAME = "Game"
PLAY = "Play the mod in the game (Ctrl+F5)"
NO_CODE = "OpenLancer contains no code of the Freelancer-Decomp project."
PROJECT = "Freelancer-Decomp"
# The second part of the project name, in lower case. A page that has it outside the allowed words names the project.
WORD = PROJECT.split("-")[1].lower()
# The help pages other than the new pages and the README. They do not name the project of the source build at all.
OTHER_PAGES = ("docs/GAME_LINK.md", "docs/PLAY.md", "docs/MOD_FORMAT.md", "docs/MISSIONS.md", "docs/CUTSCENES.md",
               "docs/MCP.md")
LINK = re.compile(r"\[[^\]]*\]\(([^)\s]+)\)")
FENCE = re.compile(r"^```.*?^```[ \t]*$", re.M | re.S)
CODE_SPAN = re.compile(r"`[^`\n]*`")
CONTRACTION = re.compile(r"(?i)\b(?:\w+n't|\w+'(?:re|ve|ll|m|d)|(?:it|that|there|what|here|let)'s)\b")
# The verbs that start a command in the steps of the pages.
IMPERATIVES = {"ask", "attach", "click", "close", "copy", "correct", "do", "dock", "double-click", "download", "drag",
               "extract", "fly", "get", "go", "install", "launch", "link", "load", "make", "open", "paste", "press",
               "read", "remove", "repair", "run", "select", "start", "type", "wait", "write"}
MISSIONS = "docs/MISSIONS.md"
# The section of MISSIONS.md about the missions outside the 14 story slots (#86), and its parts in their order.
NEW_MISSIONS = "## Missions outside the story slots"
NEW_MISSION_PARTS = ("What a new mission is", "The story windows", "Link a new mission", "Play a new mission",
                     "Ship a new mission", "Rules for the script of a new mission", "Known limits of new missions")
# The words of the part "Play a new mission" about the start place of a play from a trigger: the base of the link when
# no line gives a place, and the Scene camera for the success at a waypoint (the journey of V1-M1d).
NEW_MISSION_PLAY = ("docked at the base of the link, not at the Scene camera", "success at a waypoint",
                    "Open the system of the point in the Scene", "Pick the Scene camera as the start place")
# The words of the part "Ship a new mission" about the plugin: the line, its place, the file, the packages, the remove
# order and the preview note.
NEW_MISSION_SHIP = ("DLL = olmissions.dll, olmissions, NORMAL", "`[Initial SP DLLs]`", "`EXE\\freelancer.ini`",
                    "`DLLS\\BIN\\olmissions.dll`", "`tools\\olmissions`", "drop-in zip", "FLMM package",
                    "remove the plugin line first", "are a preview")
# One phrase of each known limit of new missions. The last five are: a random mission of the job board holds the story
# in OpenLancer Play, the link to its issue, a save with an unknown story mission, the refusal text of the job board,
# and two active FLMM mods with new missions.
NEW_MISSION_LIMITS = ("only in a story window", "One new mission runs at a time", "does not move the story",
                      "bar character", "at a new game", "job board is optional", "no name in the load list",
                      "conversation nicknames", "59 characters", "multiplayer", "FLMM package carries no new mission",
                      "only when no new mission runs", "follows the fixed order of the story",
                      "HD Edition loads other plugins", "a preview until a play test",
                      "play from a trigger in the linked game", "cannot abort a random mission of the job board",
                      "(https://github.com/spool1/openlancer/issues/111)", "story mission that the story does not know",
                      "refusal text always tells that the player has a mission",
                      "two active FLMM mods with new missions")
# The links of the section to the parts that it does not copy.
NEW_MISSION_LINKS = ("MOD_FORMAT.md#mission-lists", "MOD_FORMAT.md#mission-lists-in-openlancer-play",
                     "#the-mission-link-page", "#the-missions-tab", "MCP.md#link-a-new-mission",
                     "PLAY.md#play-a-mission", "#play-from-a-trigger", "PLAY.md#new-missions", "MOD_FORMAT.md#export",
                     "MOD_FORMAT.md#the-plugin-line", "MOD_FORMAT.md#drop-in-zip",
                     "MOD_FORMAT.md#flmm-package-preview", "MOD_FORMAT.md#mission-lists-in-the-editor")
# The texts that the help pages had before Play, Ctrl+F5 and the export carried new missions. No page may say them.
OLD_MISSION_TEXTS = re.compile(r"(?i)only (?:for |the )*(?:scripts of )?(?:the )?14 story|"
                               r"(?:export|Ctrl\+F5|Play in the game) does not (?:install|add|carry) the plugin|"
                               r"A start in the linked game \(Ctrl\+F5\) comes with a later version")
# The old note of a new cutscene about the retail games. Both retail games play a new cutscene (#62), so no text has it.
OLD_CUTSCENE_NOTE = re.compile(r"(?i)not checked in the retail games|"
                               r"nobody checked (?:a new cutscene|yet that the retail)")
# The pages for players and modders that must have no semicolon, no contraction and no internal ID.
STE_PAGES = PAGES + (MISSIONS,)
# The labels of the private plans, for example G7, ML07, MQ13, L07 or OQ6. A help page gives plain reasons instead.
PLAN_LABEL = re.compile(r"\b(?:G\d|ML\d{2}|MQ\d+|L\d{2}|OQ\d+|W\d)\b")
# The sections of the other pages whose numbered steps must have one command each.
STEP_SECTIONS = (("docs/MCP.md", "## Make a new system with an agent"), (MISSIONS, NEW_MISSIONS))
AGENT_TOOLS = "src/OpenLancer.Studio/Agent/agent-tools.json"
# An argument of an agent tool in a help text, for example: Give `export_mod` the argument `"formats": ["drop_in"]`.
TOOL_ARGUMENT = re.compile(r'`(\w+)` the argument `"(\w+)":')
# The Play sections that must give the Play support of Freelancer 1.0, because their steps can start the 1.0 program.
PLAY_STEPS = (("docs/GETTING_STARTED.md", "## Play the change in your game (Ctrl+F5)"),
              ("docs/PLAY.md", "## Play in the game"))
# The pages whose steps start from the release zip. They name start.bat and the bench options of the editor only in a
# section for developers.
ZIP_PAGES = (README, "docs/MISSIONS.md", "docs/CUTSCENES.md")
DEVELOPER_ONLY = re.compile(r"start\.bat|--bench-")
HEADING = re.compile(r"(#{1,6}) +(.+)")
# A source build is never the base of a profile. The first-run card refuses it with the message of
# GameTexts.SourceBuildNoBase. So the requirements of the zip name only the retail games of the table, and the games
# lists tell that a source build is a play target only.
RETAIL_BASES = "Freelancer 1.0, Freelancer 1.1 or Freelancer: HD Edition 0.7.1."
PLAY_TARGET_ONLY = "A source build is a play target only. Make the profile with a retail game first."
# 1.0 supports the English games on Windows (#64). The games lists of the README, of the new pages and of README-FIRST.txt
# say so in these words, and their requirements ask for an English copy.
SUPPORT = ("OpenLancer supports the English versions of the games below on 64-bit Windows 10 and Windows 11. It does not "
           "support game installs in other languages or Linux yet.")
ENGLISH_COPY = "installed English copy"
GAME_TEXTS = "src/OpenLancer.Data/Games/GameTexts.cs"
README_FIRST = "release/README-FIRST.txt"
CONTRIBUTING = "CONTRIBUTING.md"
# The control characters that a help text must not hold: each one below U+0020 other than tab, LF and CR, and DEL. A
# script that writes "\a" as an escape puts the BEL character in the text, and a viewer shows a box or nothing.
CONTROL = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]")


def read(path):
    with open(os.path.join(REPO, path), encoding="utf-8") as f:
        return f.read()


def section(text, heading):
    """The text of a Markdown section, from its heading line to the next heading of the same or a higher level. None
    when the text has no such heading."""
    level = len(heading) - len(heading.lstrip("#"))
    match = re.search(rf"^{re.escape(heading)}[ \t]*\n(.*?)(?=^#{{1,{level}}} |\Z)", text, re.M | re.S)
    return match.group(1) if match else None


def tables(text):
    """Each Markdown table of a text, as a list of rows. A row is the list of its cells. The first row is the header,
    and the rule line under it is not a row."""
    found, rows = [], []
    for line in text.split("\n") + [""]:
        if line.startswith("|"):
            cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
            if not all(re.fullmatch(r":?-+:?", cell) for cell in cells):
                rows.append(cells)
        elif rows:
            found.append(rows)
            rows = []
    return found


def supported_games(repo=REPO):
    """The README table "Supported games": its header, and one {column: cell} dictionary for each game row, in the
    order of the rows."""
    with open(os.path.join(repo, README), encoding="utf-8") as f:
        text = section(f.read(), "## Supported games")
    if text is None or not tables(text):
        raise AssertionError("README.md has no table in the section 'Supported games'.")
    header, *rows = tables(text)[0]
    return header, [dict(zip(header, row)) for row in rows]


def games_problems(text, readme_header, readme_rows):
    """The differences between the games tables of a page and the README table "Supported games". A games table has
    the game in its first column and has the Play column. The page must have one or more games tables, and each one
    must have the games of the README in their order, with the README cell in each column."""
    problems = []
    found = [table for table in tables(text) if table[0][0] == GAME and PLAY in table[0]]
    if not found:
        problems.append(f"no table with the columns '{GAME}' and '{PLAY}'")
    readme_games = [row[GAME] for row in readme_rows]
    for number, (header, *cells) in enumerate(found, 1):
        rows = [dict(zip(header, row)) for row in cells]
        problems += [f"table {number}: the README has no column '{column}'" for column in header
                     if column not in readme_header]
        games = [row.get(GAME) for row in rows]
        if games != readme_games:
            problems.append(f"table {number}: the games {games} are not the games {readme_games} of the README")
            continue
        problems += [f"table {number}: {row[GAME]}, {column}: '{row.get(column)}' is not '{readme_row[column]}'"
                     for readme_row, row in zip(readme_rows, rows) for column in header
                     if column in readme_header and row.get(column) != readme_row[column]]
    return problems


def plain(cell):
    """A cell of the README table as plain text, without the bold marks."""
    return cell.replace("**", "")


def text_section(text, heading):
    """The text of a section of README-FIRST.txt, from the line under its rule line to the next two empty lines. None
    when the text has no such section."""
    match = re.search(rf"^{re.escape(heading)}\n-+\n(.*?)\n\n\n", text, re.M | re.S)
    return match.group(1) if match else None


def readme_first_games(text):
    """The game blocks of the section SUPPORTED GAMES of README-FIRST.txt, as (game, {label: value}) in the order of
    the text, or None when the text has no such section. A block is a line without indent, then one line
    "  <label>: <value>" for each entry. A value can go on in the next lines with a larger indent. A line without indent
    and without entries is not a game."""
    games = text_section(text, "SUPPORTED GAMES")
    if games is None:
        return None
    blocks, label = [], None
    for line in games.split("\n"):
        if line.startswith("    ") and label:
            blocks[-1][1][label] += " " + line.strip()
        elif line.startswith("  ") and blocks:
            label, _, value = line.strip().partition(": ")
            blocks[-1][1][label] = value
        else:
            blocks.append((line, {}))
            label = None
    return [(game, entries) for game, entries in blocks if entries]


def readme_first_problems(text, readme_header, readme_rows):
    """The differences between the section SUPPORTED GAMES of README-FIRST.txt and the README table "Supported games".
    The section must have the games of the README in their order. Each game has an entry for the Play column, and each
    entry has the label of a README column and the plain README cell."""
    blocks = readme_first_games(text)
    if blocks is None:
        return ["no section SUPPORTED GAMES"]
    games, readme_games = [game for game, _ in blocks], [plain(row[GAME]) for row in readme_rows]
    if games != readme_games:
        return [f"the games {games} are not the games {readme_games} of the README"]
    problems = []
    for (game, entries), row in zip(blocks, readme_rows):
        if PLAY not in entries:
            problems.append(f"{game}: no entry '{PLAY}'")
        for label, value in entries.items():
            if label == GAME or label not in readme_header:
                problems.append(f"{game}: the README has no column '{label}'")
            elif value != plain(row[label]):
                problems.append(f"{game}, {label}: '{value}' is not '{plain(row[label])}'")
    return problems


def project_problems(text, source_build):
    """The lines of a page that name the project of the source build outside the allowed words. A line with the second
    part of the name in another word names it too.
    The allowed words are the game cell of the README row (source_build) and the README sentence NO_CODE. The game cell
    is allowed as the first cell of a table row, or as a whole line (the game block of README-FIRST.txt). A page
    without the sentence NO_CODE is also a problem."""
    problems = [] if NO_CODE in text else [f"no sentence '{NO_CODE}'"]
    for number, line in enumerate(text.split("\n"), 1):
        rest = line.replace(NO_CODE, "")
        if line == source_build or line.startswith("|") and line.strip("| ").split(" |")[0] == source_build:
            rest = rest.replace(source_build, "", 1)
        if WORD in rest.lower():
            problems.append(f"line {number}: {line}")
    return problems


def base_problems(requirements, games):
    """The problems of the texts about the base of a profile. requirements: the requirements of the zip, which must
    name only the retail games RETAIL_BASES. games: the games list, which must have the sentence PLAY_TARGET_ONLY."""
    requirements, games = " ".join(requirements.split()), " ".join(games.split())
    problems = []
    if "retail game" not in requirements or RETAIL_BASES not in requirements:
        problems.append(f"the requirements do not ask for a retail game: {RETAIL_BASES}")
    if "source build" in requirements.lower():
        problems.append("the requirements name the source build")
    if PLAY_TARGET_ONLY not in games:
        problems.append(f"no sentence '{PLAY_TARGET_ONLY}'")
    return problems


def support_problems(games, requirements=None):
    """The problems of the texts about the language and the system of the supported games. games: the games list,
    which must have the sentences SUPPORT. requirements: the requirements, which must ask for an ENGLISH_COPY, or None
    for a page without requirements."""
    problems = []
    if SUPPORT not in " ".join(games.split()):
        problems.append(f"no sentences '{SUPPORT}'")
    if requirements is not None and ENGLISH_COPY not in " ".join(requirements.split()):
        problems.append(f"the requirements do not ask for an {ENGLISH_COPY}")
    return problems


def numbered_steps(text):
    """The text of each item of a numbered list, without its number."""
    return re.findall(r"^\d+\. +(.+)$", FENCE.sub("", text), re.M)


def actions(step):
    """The number of commands of a numbered step. A command is a sentence that starts with a verb of IMPERATIVES,
    also after "Or", "Then", "also" or a condition that ends with a comma, for example "If the editor crashed, attach ..."."""
    count = 0
    for sentence in re.split(r"(?<=[.!?])\s+", prose(step).replace("**", "")):
        words = re.sub(r"^(?:If|When|For|In|On|Before|After|Instead of)\b[^,]*, ", "", sentence).split()
        words = words[1:] if words[:1] in (["Or"], ["Then"], ["also"]) else words
        count += bool(words) and words[0].lower() in IMPERATIVES
    return count


def anchor(heading):
    """The anchor that GitHub gives a heading: lower case, without punctuation, and each space a hyphen."""
    return re.sub(r"[^\w\- ]", "", heading.strip().lower()).replace(" ", "-")


def anchors(text):
    """The anchors of the headings of a Markdown text. A second heading with the same anchor gets "-1", and so on."""
    seen, found = {}, set()
    for match in re.finditer(r"^#{1,6} +(.+?) *$", FENCE.sub("", text), re.M):
        base = anchor(match.group(1))
        count = seen.get(base, 0)
        seen[base] = count + 1
        found.add(base if count == 0 else f"{base}-{count}")
    return found


def link_problems(page, text=None):
    """The relative links of a page that name no file, or a heading that the file does not have.

    page: the path of the page in the repo, with forward slashes. text: the text of the page, or None to read it.
    """
    text = read(page) if text is None else text
    folder = os.path.dirname(page)
    problems = []
    for target in LINK.findall(FENCE.sub("", text)):
        if re.match(r"(?i)(?:https?|mailto):", target):
            continue
        path, _, fragment = target.partition("#")
        if not path:
            headings = anchors(text)
        else:
            name = os.path.normpath(os.path.join(folder, path))
            if not os.path.isfile(os.path.join(REPO, name)):
                problems.append(f"{target}: no file {name}")
                continue
            headings = anchors(read(name)) if fragment else set()
        if fragment and fragment not in headings:
            problems.append(f"{target}: no heading with the anchor '{fragment}'")
    return problems


def prose(text):
    """The text without code blocks and code spans."""
    return CODE_SPAN.sub("", FENCE.sub("", text))


def control_problems(text):
    """The control characters of a text, as "line <number>: U+<code>"."""
    return [f"line {number}: U+{ord(found.group()):04X}" for number, line in enumerate(text.split("\n"), 1)
            for found in CONTROL.finditer(line)]


def developer_problems(text):
    """The lines of a Markdown text that name start.bat or a bench option of the editor outside a section for
    developers. A section is for developers when its heading, or the heading of a section that holds it, contains the
    word "developers" in any letter case. A line in a code block is never a heading, but it can be a problem."""
    headings, problems, code = [], [], False
    for number, line in enumerate(text.split("\n"), 1):
        if line.startswith("```"):
            code = not code
        heading = None if code else HEADING.match(line)
        if heading:
            level = len(heading.group(1))
            headings = [(other, name) for other, name in headings if other < level] + [(level, heading.group(2))]
        if DEVELOPER_ONLY.search(line) and not any("developers" in name.lower() for _, name in headings):
            problems.append(f"line {number}: {line}")
    return problems


def new_mission_problems(text):
    """The problems of the section "Missions outside the story slots" of a Markdown text: no section, parts that are
    missing or in another order, start place words that the part "Play a new mission" does not have, plugin words that
    the part "Ship a new mission" does not have, limits that the part "Known limits of new missions" does not name, and
    links to the other parts that the section does not have."""
    found = section(text, NEW_MISSIONS)
    if found is None:
        return [f"no section {NEW_MISSIONS}"]
    problems = []
    parts = re.findall(r"^### +(.+?) *$", FENCE.sub("", found), re.M)
    if parts != list(NEW_MISSION_PARTS):
        problems.append(f"parts {parts}")
    play = section(found, "### Play a new mission") or ""
    problems += [f"Play a new mission: no {words}" for words in NEW_MISSION_PLAY if words not in play]
    ship = section(found, "### Ship a new mission") or ""
    problems += [f"Ship a new mission: no {words}" for words in NEW_MISSION_SHIP if words not in ship]
    limits = section(found, "### Known limits of new missions") or ""
    problems += [f"Known limits of new missions: no {words}" for words in NEW_MISSION_LIMITS if words not in limits]
    targets = LINK.findall(FENCE.sub("", found))
    problems += [f"no link {target}" for target in NEW_MISSION_LINKS if target not in targets]
    return problems


class HelpPageTests(unittest.TestCase):
    def test_each_page_exists_and_the_content_scan_allows_it(self):
        for page in PAGES:
            self.assertTrue(os.path.isfile(os.path.join(REPO, page)), page)
            self.assertIn(page, content_scan.MARKDOWN_FILES)

    def test_the_readme_table_has_the_four_games_and_the_play_column(self):
        """The reference of the pages and of README-FIRST.txt. The test finds a broken parse of the table."""
        header, rows = supported_games()
        self.assertEqual(GAME, header[0])
        self.assertIn(PLAY, header)
        games = [row[GAME] for row in rows]
        self.assertEqual(4, len(games), games)
        for start, game in zip(("Freelancer 1.1", "Freelancer: HD Edition 0.7.1", "Freelancer 1.0",
                                f"A source build of the {PROJECT} project"), games):
            self.assertTrue(game.startswith(start), game)
        self.assertIn("Play > Play in source build", rows[3][PLAY])
        self.assertIn(NO_CODE, read(README))

    def test_each_page_names_the_games_of_the_readme_with_their_play_support(self):
        header, rows = supported_games()
        for page in PAGES:
            self.assertEqual([], games_problems(read(page), header, rows), page)

    def test_each_games_table_of_a_page_must_be_the_same_as_the_readme(self):
        header, rows = supported_games()
        good = "\n".join(["| Game | Play the mod in the game (Ctrl+F5) |", "|---|---|"] +
                         [f"| {row[GAME]} | {row[PLAY]} |" for row in rows]) + "\n"
        self.assertEqual([], games_problems(good, header, rows))
        self.assertEqual([], games_problems(good + "\n| File | Content |\n|---|---|\n| a | b |\n", header, rows))
        second = good + "\n| Game | Play the mod in the game (Ctrl+F5) |\n|---|---|\n| Freelancer 1.0 (retail) | Yes |\n"
        self.assertEqual(1, len(games_problems(second, header, rows)), second)
        self.assertIn("table 2", games_problems(second, header, rows)[0])
        lines = good.split("\n")
        swapped = "\n".join(lines[:2] + [lines[3], lines[2]] + lines[4:])
        self.assertEqual(1, len(games_problems(swapped, header, rows)), swapped)
        changed = good.replace(rows[2][PLAY], "Yes")
        self.assertEqual(["table 1: Freelancer 1.0 (retail), Play the mod in the game (Ctrl+F5): 'Yes' is not "
                          f"'{rows[2][PLAY]}'"], games_problems(changed, header, rows))
        self.assertEqual([f"no table with the columns '{GAME}' and '{PLAY}'"], games_problems("No table.\n", header,
                                                                                               rows))

    def test_each_page_names_the_project_of_the_source_build_only_in_the_allowed_words(self):
        source_build = supported_games()[1][3][GAME]
        for page in PAGES:
            self.assertEqual([], project_problems(read(page), source_build), page)

    def test_the_project_of_the_source_build_outside_the_allowed_words_is_a_problem(self):
        source_build = supported_games()[1][3][GAME]
        allowed = f"| {source_build} | Yes |\n{NO_CODE}\n"
        self.assertEqual([], project_problems(allowed, source_build))
        for added in (f"A {WORD} build is a play target only.", f"Build the {PROJECT} project first.",
                      f"Open a {WORD}iled file.", f"| {source_build} | Yes, a {PROJECT} build |"):
            self.assertEqual([f"line 3: {added}"], project_problems(allowed + added + "\n", source_build), added)
        self.assertEqual([f"no sentence '{NO_CODE}'"], project_problems(f"| {source_build} | Yes |\n", source_build))

    def test_the_other_help_pages_and_the_game_texts_do_not_name_the_project_of_the_source_build(self):
        """The owner rule of 2026-11-14 allows the name only in the words of the README row and sentence, in the new
        pages and README-FIRST.txt. The other help pages and the texts of the Game link window send the user to the
        README table in its place."""
        for path in OTHER_PAGES + (GAME_TEXTS,):
            text = read(path)
            self.assertEqual([], [line for line in text.split("\n") if WORD in line.lower()], path)
        self.assertIn("README table Supported games", read(GAME_TEXTS))

    def test_the_help_pages_and_readme_first_have_no_control_characters(self):
        for path in (README,) + PAGES + OTHER_PAGES + (README_FIRST,):
            self.assertEqual([], control_problems(read(path)), path)

    def test_a_control_character_in_a_help_text_is_a_problem(self):
        self.assertEqual(["line 2: U+0007"], control_problems("Put the files in\nimport\x07udio.\tA tab\r\nis not one."))

    def test_the_link_steps_name_both_titles_of_the_card(self):
        """The first-run card shows "Game found, with warnings" when the game check gives a warning, for example for
        changed INI files. So the steps of the page and of README-FIRST.txt name both titles."""
        both = '"Game found" or "Game found, with warnings"'
        card = read("src/OpenLancer.Editor/Games/FirstRunCard.cs")
        self.assertIn('"Game found"', card)
        self.assertIn('"Game found, with warnings"', card)
        self.assertIn(both, section(read("docs/GETTING_STARTED.md"), "## Start the editor and link your game"))
        self.assertIn(both, " ".join(read("release/README-FIRST.txt").split()))

    def test_the_about_text_of_the_list_rules_names_headings_that_exist(self):
        """The about text of the rule file of the data lists sends the reader to sections of MOD_FORMAT.md."""
        about = json.loads(read("src/OpenLancer.Data/Editing/Lists/list-rules.json"))["// about"]
        names = re.findall(r"'([^']+)'", about.split("docs/MOD_FORMAT.md", 1)[1])
        headings = {match.group(2) for match in HEADING.finditer(read("docs/MOD_FORMAT.md"))}
        self.assertNotEqual([], names)
        self.assertEqual([], [name for name in names if name not in headings])

    def test_getting_started_asks_for_a_retail_game_as_the_base_of_the_profile(self):
        """The first-run card refuses a source build as the base of the profile, with the first sentence of
        PLAY_TARGET_ONLY."""
        text = read("docs/GETTING_STARTED.md")
        self.assertEqual([], base_problems(section(text, "## What you need"), section(text, "## Supported games")))
        self.assertIn(PLAY_TARGET_ONLY.split(". ")[0] + ".", read(GAME_TEXTS))

    def test_requirements_that_allow_a_source_build_as_the_base_are_a_problem(self):
        good = f"- An installed copy of a retail game of the list: {RETAIL_BASES}\n"
        self.assertEqual([], base_problems(good, f"The list.\n{PLAY_TARGET_ONLY}"))
        self.assertEqual([f"the requirements do not ask for a retail game: {RETAIL_BASES}",
                          f"no sentence '{PLAY_TARGET_ONLY}'"],
                         base_problems("- An installed copy of a game of the list SUPPORTED GAMES below.", "The list."))
        self.assertEqual(["the requirements name the source build"],
                         base_problems(good + "- Or a source build.", PLAY_TARGET_ONLY))

    def test_the_readme_and_the_pages_name_the_language_and_the_system_of_the_games(self):
        readme, getting_started = read(README), read("docs/GETTING_STARTED.md")
        self.assertEqual([], support_problems(section(readme, "## Supported games"), section(readme, "### Players")))
        self.assertEqual([], support_problems(section(getting_started, "## Supported games"),
                                              section(getting_started, "## What you need")))
        self.assertEqual([], support_problems(section(read("docs/TROUBLESHOOTING.md"), "## The game does not start")))

    def test_texts_without_the_language_or_the_system_are_a_problem(self):
        wrapped = SUPPORT.replace(" Windows 11.", "\nWindows 11.")
        self.assertEqual([], support_problems(f"The list.\n{wrapped}\n", f"- Your own {ENGLISH_COPY} of a game."))
        self.assertEqual([f"no sentences '{SUPPORT}'", f"the requirements do not ask for an {ENGLISH_COPY}"],
                         support_problems(SUPPORT.replace("English ", ""), "- Your own installed copy of a game."))
        self.assertEqual([f"no sentences '{SUPPORT}'"], support_problems(SUPPORT.replace(" or Linux", "")))

    def test_the_play_steps_give_the_play_support_of_freelancer_1_0(self):
        """The Play menu lists Freelancer 1.0, so these steps can start its program. They give the README cell."""
        cell = next(row[PLAY] for row in supported_games()[1] if row[GAME].startswith("Freelancer 1.0"))
        for page, heading in PLAY_STEPS:
            text = section(read(page), heading)
            self.assertIsNotNone(text, f"{page}: {heading}")
            self.assertIn(cell.lower(), " ".join(text.lower().split()), f"{page}: {heading}")

    def test_a_step_that_stops_the_game_goes_to_the_editor_window(self):
        """Shift+F5 and the Stop button are parts of the editor. The game window does not use the keys of the
        editor."""
        stops = [step for page in PAGES for step in numbered_steps(read(page)) if re.search(r"Shift\+F5|\bStop\b", step)]
        self.assertNotEqual([], stops)
        for step in stops:
            self.assertIn("editor window", step)

    def test_a_step_that_runs_oltool_works_in_cmd_and_in_powershell(self):
        """PowerShell runs a program of the current folder only with ".\\" before its name. cmd also accepts it."""
        commands = [step for page in PAGES for step in numbered_steps(read(page))
                    if re.match(r"(?:Type|Run)\b", step) and "oltool" in step]
        self.assertNotEqual([], commands)
        for step in commands:
            self.assertRegex(step, r"`\.\\oltool ")

    def test_each_numbered_step_has_one_command(self):
        for page in PAGES:
            self.assertEqual([], [step for step in numbered_steps(read(page)) if actions(step) != 1], page)

    def test_each_step_of_the_step_sections_has_one_command(self):
        for page, heading in STEP_SECTIONS:
            steps = numbered_steps(section(read(page), heading) or "")
            self.assertTrue(steps, f"{page}: no steps under {heading}")
            self.assertEqual([], [step for step in steps if actions(step) != 1], page)

    def test_the_limits_of_the_new_system_help_name_the_real_arguments_and_rules(self):
        """The export limit names the argument of export_mod as the tool table has it. The jump limit counts airlock
        gates too, as the save check does (MOD_FORMAT.md). The encounter limit tells that a faction needs ships for the
        encounter."""
        text = section(read("docs/MCP.md"), "## Make a new system with an agent") or ""
        tools = json.loads(read(AGENT_TOOLS))["tools"]
        arguments = TOOL_ARGUMENT.findall(text)
        self.assertIn(("export_mod", "formats"), arguments)
        self.assertEqual([], [(tool, name) for tool, name in arguments
                              if name not in (tools.get(tool) or {}).get("fields", {})])
        jump_limit = next((line for line in text.splitlines() if "at most 10" in line), "")
        self.assertIn("airlock gates", jump_limit)
        self.assertIn("airlock gates count too", read("docs/MOD_FORMAT.md").lower())
        self.assertIn("only when its faction has ships for the ship classes of the encounter", text)

    def test_the_commands_of_a_step_are_counted(self):
        for step, expected in (("Press Ctrl+F5.", 1),
                               ("Press Ctrl+F5. Or click the Play menu and the item of your game.", 2),
                               ("Attach `a.txt`. For a problem in Play, also attach `b.txt`.", 2),
                               ("In the editor, click **Help > Report a problem**. The editor copies a text.", 1),
                               ("If Windows shows \"Windows protected your PC\", do the steps of [it](#it).", 1),
                               ("Click **Select game folder...**. Then select the folder.", 2),
                               ("Ask the agent to run `check`. Read the problems that it gives.", 2),
                               ("Ask the agent: \"Save the mod.\" The agent calls `save`.", 1),
                               ("Double-click it in the panel. Or double-click its row in the table.", 2),
                               ("Wait until the editor loads the data. Then dock with the ring.", 2),
                               ("The editor shows a card.", 0)):
            self.assertEqual(expected, actions(step), step)

    def test_each_relative_link_names_a_file_and_a_heading_that_exist(self):
        for page in PAGES:
            self.assertEqual([], link_problems(page), page)

    def test_the_anchor_of_a_heading_is_the_anchor_of_github(self):
        for heading, expected in (("Play in the game (Ctrl+F5)", "play-in-the-game-ctrlf5"),
                                  ("Failed to create OpenGL context", "failed-to-create-opengl-context"),
                                  ("Save, export and Play", "save-export-and-play"), ("`oltool game`", "oltool-game"),
                                  ("The play_copy  folder", "the-play_copy--folder")):
            self.assertEqual(expected, anchor(heading))
        self.assertEqual({"notes", "notes-1", "keys"}, anchors("# Notes\n## Notes\n```\n# Code\n```\n### Keys\n"))

    def test_a_link_to_a_missing_file_or_heading_is_a_problem(self):
        """The links of this page go to the real files of the repo."""
        text = ("[a](PLAY.md#play-in-the-game) [b](../README.md) [c](#here) [d](https://example.com/NO.md)\n"
                "[e](NO.md) [f](PLAY.md#no-such-heading) [g](#there)\n```\n[h](IN_CODE.md)\n```\n## Here\n")
        self.assertEqual(["NO.md: no file " + os.path.normpath("docs/NO.md"),
                          "PLAY.md#no-such-heading: no heading with the anchor 'no-such-heading'",
                          "#there: no heading with the anchor 'there'"], link_problems("docs/NEW.md", text))

    def test_the_pages_name_no_internal_id(self):
        pattern = internal_ids(REPO)
        for page in STE_PAGES:
            lines = list(enumerate(read(page).split("\n"), 1))
            found = [(n, m.group(0)) for n, line in lines for ids in (pattern, PLAN_LABEL) for m in ids.finditer(line)]
            self.assertEqual([], found, page)

    def test_the_pattern_of_the_plan_labels_finds_only_the_labels(self):
        for label in ("G1", "G9", "ML07", "MQ13", "L07", "OQ6", "W4"):
            self.assertEqual(label, PLAN_LABEL.search(f"the rule ({label}) stops it").group(0), label)
        for text in ("Mission 1", "M02", "Li01_01_Base", "OL-0104", "SHA-256", "CC0", "Gate 7", "L0", "MLX07"):
            self.assertIsNone(PLAN_LABEL.search(text), text)

    def test_the_pages_have_no_semicolon_and_no_contraction(self):
        for page in STE_PAGES:
            text = prose(read(page))
            self.assertNotIn(";", text, page)
            self.assertEqual([], CONTRACTION.findall(text), page)

    def test_the_missions_page_tells_the_new_missions_with_the_plugin_line_and_the_limits(self):
        text = read(MISSIONS)
        self.assertEqual([], new_mission_problems(text))
        self.assertEqual([], link_problems(MISSIONS))
        limits = section(text, "# The mission studio").split("\n## ")[0]
        self.assertIn("](#known-limits-of-new-missions)", limits)

    def test_a_section_of_the_new_missions_without_its_parts_has_problems(self):
        self.assertEqual([f"no section {NEW_MISSIONS}"], new_mission_problems("# Page\n## Other\n"))
        text = "\n".join([
            "# Page",
            NEW_MISSIONS,
            "### Link a new mission",
            "### What a new mission is",
            "### Play a new mission",
            "- The start is docked at the base of the link, not at the Scene camera.",
            "### Ship a new mission",
            "[Drop-in zip](MOD_FORMAT.md#drop-in-zip)",
            "```ini",
            "DLL = olmissions.dll, olmissions, NORMAL",
            "### Not a part",
            "[In code](PLAY.md#new-missions)",
            "```",
            "### Known limits of new missions",
            "- The script path has at most 59 characters.",
            "## Next",
            "- Only in a story window.",
        ])
        problems = new_mission_problems(text)
        self.assertEqual("parts ['Link a new mission', 'What a new mission is', 'Play a new mission', "
                         "'Ship a new mission', 'Known limits of new missions']", problems[0])
        self.assertNotIn("Play a new mission: no docked at the base of the link, not at the Scene camera", problems)
        self.assertIn("Play a new mission: no success at a waypoint", problems)
        self.assertNotIn("Ship a new mission: no DLL = olmissions.dll, olmissions, NORMAL", problems)
        self.assertIn("Ship a new mission: no `[Initial SP DLLs]`", problems)
        self.assertNotIn("Known limits of new missions: no 59 characters", problems)
        for words in ("only in a story window", "cannot abort a random mission of the job board",
                      "(https://github.com/spool1/openlancer/issues/111)", "follows the fixed order of the story",
                      "story mission that the story does not know",
                      "refusal text always tells that the player has a mission"):
            self.assertIn(f"Known limits of new missions: no {words}", problems)
        self.assertNotIn("no link MOD_FORMAT.md#drop-in-zip", problems)
        self.assertIn("no link PLAY.md#new-missions", problems)

    def test_no_help_page_limits_play_and_the_export_to_the_story_slots(self):
        for page in PAGES + OTHER_PAGES + (README, README_FIRST, CONTRIBUTING):
            self.assertEqual([], OLD_MISSION_TEXTS.findall(prose(read(page))), page)
        for text in ("OpenLancer can start only the scripts of the 14 story slots.",
                     "Play from a trigger works only for the 14 story missions.",
                     "In this version, the export does not install the plugin.",
                     "A start in the linked game (Ctrl+F5) comes with a later version."):
            self.assertIsNotNone(OLD_MISSION_TEXTS.search(text), text)
        self.assertIsNone(OLD_MISSION_TEXTS.search("The 14 story missions come first, in the order of the game."))

    def test_no_help_page_marks_a_new_cutscene_as_not_checked_in_the_retail_games(self):
        """Both retail games play a new cutscene (#62). The editor shows no note about them, and the pages agree."""
        for page in PAGES + OTHER_PAGES + (README, README_FIRST):
            self.assertEqual([], OLD_CUTSCENE_NOTE.findall(" ".join(read(page).split())), page)
        for text in ('So the editor marks it "not checked in the retail games".',
                     "Nobody checked a new cutscene in the retail games yet.",
                     "You can make a new cutscene, but nobody checked yet that the retail games play it."):
            self.assertIsNotNone(OLD_CUTSCENE_NOTE.search(text), text)
        self.assertIsNone(OLD_CUTSCENE_NOTE.search("Nobody checked them in the retail games yet."))
        self.assertIn("It plays in OpenLancer and in both retail games.", read("docs/MOD_FORMAT.md"))

    def test_the_mod_format_page_states_the_format_2_promise_and_the_rules_of_the_new_content(self):
        """The promise of mod format 2 (#63). README-FIRST.txt states the same three items and links this section. Each
        rule of the new content names a section of the page that tells more."""
        page = read("docs/MOD_FORMAT.md")
        promise = section(page, "## The format 2 promise")
        self.assertIsNotNone(promise)
        words = " ".join(promise.split())
        readme_first = " ".join(release_check.readme_first(REPO, "1.0.0", "0" * 40)[0].split())
        for item in ("Each 1.x version of the editor opens and saves the mod with no loss.",
                     "A change of the format in a 1.x version only adds optional fields.",
                     "A format version 3 comes only with an automatic upgrade. The upgrade keeps a copy of the old "
                     "mod."):
            self.assertIn(f"- {item}", words)
            self.assertIn(f"- {item}", readme_first)
        self.assertIn("#the-format-2-promise", readme_first)
        self.assertIn("the-format-2-promise", anchors(page))
        for rule in ("below `DATA/MODS/<mod id>/`", "A mod holds no route tables.",
                     "A new `[Base]` goes before the first `[system]` of `universe.ini`",
                     "The `[Data]` lines `voices` and `sounds` of the patch of `freelancer.ini` register"):
            self.assertIn(rule, words)
        headings = {match.group(2) for match in HEADING.finditer(page)}
        named = re.findall(r'see "([^"]+)"', promise)
        self.assertEqual({"Voice banks", "Base scene files", "Route tables", "universe.ini", "freelancer.ini"},
                         set(named))
        self.assertLessEqual(set(named), headings)

    def test_the_readme_links_both_pages_for_players_and_in_the_help_menu(self):
        readme = read(README)
        for heading in ("### Players", "## Help menu"):
            text = section(readme, heading)
            self.assertIsNotNone(text, heading)
            for page in PAGES:
                self.assertIn(f"]({page})", text, heading)


class ReadmeFirstGamesTests(unittest.TestCase):
    """release/README-FIRST.txt of the release zip names the same supported games and the same Play support as the
    README table "Supported games" (the owner decided this on 2026-11-14)."""

    def readme_first(self):
        text, problems = release_check.readme_first(REPO, "1.0.0", "0" * 40)
        self.assertEqual([], problems)
        return text

    def test_readme_first_names_the_games_of_the_readme_with_their_play_support(self):
        header, rows = supported_games()
        self.assertEqual([], readme_first_problems(self.readme_first(), header, rows))

    def test_readme_first_names_the_project_of_the_source_build_only_in_the_allowed_words(self):
        self.assertEqual([], project_problems(self.readme_first(), supported_games()[1][3][GAME]))

    def test_each_game_of_readme_first_must_be_the_same_as_the_readme(self):
        header, rows = supported_games()
        blocks = [plain(row[GAME]) + "\n" + "\n".join(f"  {column}: {plain(row[column])}" for column in header[1:])
                  for row in rows]

        def text(parts):
            return "SUPPORTED GAMES\n---------------\nThe intro.\n\n" + "\n\n".join(parts) + "\n\nThe end.\n\n\n"

        self.assertEqual([], readme_first_problems(text(blocks), header, rows))
        play = [plain(row[GAME]) + f"\n  {PLAY}: {plain(row[PLAY])}" for row in rows]
        self.assertEqual([], readme_first_problems(text(play), header, rows))
        wrapped = text(blocks).replace("The 1.0 program", "The 1.0\n    program")
        self.assertEqual([], readme_first_problems(wrapped, header, rows))
        self.assertEqual(1, len(readme_first_problems(text([blocks[1], blocks[0]] + blocks[2:]), header, rows)))
        self.assertEqual([f"Freelancer 1.0 (retail), {PLAY}: 'Yes' is not '{plain(rows[2][PLAY])}'"],
                         readme_first_problems(text(blocks).replace(plain(rows[2][PLAY]), "Yes"), header, rows))
        no_play = [block.split(f"\n  {PLAY}")[0] for block in blocks]
        self.assertEqual(4, len(readme_first_problems(text(no_play), header, rows)))
        other = text(blocks).replace("  Edit and check mods:", "  Edit mods:", 1)
        self.assertEqual(["Freelancer 1.1 (retail): the README has no column 'Edit mods'"],
                         readme_first_problems(other, header, rows))
        self.assertEqual(["no section SUPPORTED GAMES"], readme_first_problems("No section.\n", header, rows))

    def test_readme_first_asks_for_a_retail_game_as_the_base_of_the_profile(self):
        text = self.readme_first()
        self.assertEqual([], base_problems(text_section(text, "SYSTEM REQUIREMENTS"),
                                           text_section(text, "SUPPORTED GAMES")))

    def test_readme_first_names_the_language_and_the_system_of_the_games(self):
        text = self.readme_first()
        self.assertEqual([], support_problems(text_section(text, "SUPPORTED GAMES"),
                                              text_section(text, "SYSTEM REQUIREMENTS")))

    def test_the_game_cell_of_the_source_build_can_be_a_whole_line(self):
        source_build = supported_games()[1][3][GAME]
        self.assertEqual([], project_problems(f"{source_build}\n  Play: Yes\n{NO_CODE}\n", source_build))
        self.assertEqual(["line 2:   Play: Yes, a Freelancer-Decomp build"],
                         project_problems(f"{source_build}\n  Play: Yes, a {PROJECT} build\n{NO_CODE}\n", source_build))
        self.assertEqual([f"line 1: The {source_build}"], project_problems(f"The {source_build}\n{NO_CODE}\n",
                                                                            source_build))


class ZipPageTests(unittest.TestCase):
    """The steps of the README, MISSIONS.md and CUTSCENES.md start from the release zip. The steps for developers are in
    their own sections."""

    def test_the_zip_pages_name_the_developer_steps_only_in_sections_for_developers(self):
        for page in ZIP_PAGES:
            self.assertEqual([], developer_problems(read(page)), page)

    def test_a_developer_step_outside_a_section_for_developers_is_a_problem(self):
        text = "\n".join([
            "# Page",
            "Run `start.bat`.",
            "## Set up",
            "### Developers",
            "Run `start.bat`.",
            "## Make a mod",
            "Use `--bench-mission`.",
            "### For developers: the command line",
            "Run `start.bat`.",
            "#### Build",
            "Run `start.bat` again.",
            "## Play from start.bat",
            "```",
            "# start.bat is not a heading here",
            "```",
            "## For Developers",
            "Use `--bench-cutscene`.",
        ])
        self.assertEqual(["line 2: Run `start.bat`.", "line 7: Use `--bench-mission`.", "line 12: ## Play from start.bat",
                          "line 14: # start.bat is not a heading here"], developer_problems(text))

    def test_the_first_step_of_a_page_starts_the_editor_of_the_release_zip(self):
        for page, heading in (("docs/MISSIONS.md", "## Open a mission"),
                              ("docs/CUTSCENES.md", "## Browse and preview the retail cutscenes")):
            first = numbered_steps(section(read(page), heading))[0]
            self.assertIn("`OpenLancer.Editor.exe`", first, page)
            self.assertIn("release zip", first, page)
            self.assertIn("](GETTING_STARTED.md#", first, page)

    def test_make_a_mod_starts_from_the_release_zip(self):
        """The steps save, play in OpenLancer, play in the game and export, in this order. A Stop step follows each
        Play step."""
        text = section(read(README), "## Make a mod")
        players = text.split("\n### ")[0]
        self.assertIn("](docs/GETTING_STARTED.md)", players)
        for part in ("release zip", "`my-mod`"):
            self.assertIn(part, players)
        steps = numbered_steps(players)

        def step(start):
            found = [number for number, text in enumerate(steps) if text.startswith(start)]
            self.assertEqual(1, len(found), f"{start} {steps}")
            return found[0]

        order = [step(start) for start in ("Press Ctrl+S.", "Press F5.", "Press Ctrl+F5.",
                                           "Click **Mod > Export mod...**.")]
        self.assertEqual(sorted(order), order, steps)
        for play in order[1:3]:
            self.assertIn("**Stop**", steps[play + 1])
        self.assertNotIn("oltool validate", players)
        self.assertIn("oltool deploy", section(text, "### For developers: the command line"))

    def test_the_links_of_the_zip_pages_name_files_and_headings_that_exist(self):
        for page in ZIP_PAGES:
            self.assertEqual([], link_problems(page), page)


if __name__ == "__main__":
    unittest.main()
