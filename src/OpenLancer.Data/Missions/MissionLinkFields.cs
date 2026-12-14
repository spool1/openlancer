using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using LibreLancer.Data.Schema.MissionLists;

namespace OpenLancer.Data.Missions;

/// <summary>A line of a mission list: its key and its value text, as the engine reader reads them. The value goes to
/// the end of the line, so a ',' or a ';' in a value is part of the value.</summary>
/// <param name="Key">The key, for example <c>first_window</c>.</param>
/// <param name="Value">The value text without the spaces and tabs at its two ends. It can be empty.</param>
public sealed record MissionListLine(string Key, string Value)
{
    /// <summary>The line number in the file, from 1, or 0 for a line that no file holds yet.</summary>
    public int Line { get; init; }
}

/// <summary>
/// One <c>[OLMission]</c> section of a mission list: each line with a key, in file order. It also keeps the lines with
/// an unknown key, and a key can repeat. The engine reader ignores an unknown key, and for a repeated key the last line
/// counts. Only <c>after</c> repeats on purpose: one line for each mission.
/// </summary>
/// <param name="Lines">The lines of the section in file order.</param>
public sealed record MissionListSection(IReadOnlyList<MissionListLine> Lines)
{
    /// <summary>The section name of a link.</summary>
    public const string Type = "OLMission";

    /// <summary>The line number of the section header, from 1, or 0 for a section that no file holds yet.</summary>
    public int Line { get; init; }

    /// <summary>The value of the last line with the key, or null when no line has the key or the value is empty. The
    /// engine reader also takes an empty value as no value. Upper-case and lower-case letters are the same.</summary>
    public string? Value(string key) =>
        Lines.LastOrDefault(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value is { Length: > 0 } value
            ? value
            : null;

    /// <summary>The values of all lines with the key that are not empty, in file order.</summary>
    public IReadOnlyList<string> Values(string key) =>
        Lines.Where(l => l.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && l.Value.Length > 0)
            .Select(l => l.Value).ToList();

    /// <summary>The text of the section in a list file: the header, then one <c>key = value</c> line for each line.
    /// Each line ends with CR LF.</summary>
    public string Text =>
        string.Concat(Lines.Select(l => $"{l.Key} = {l.Value}\r\n").Prepend($"[{Type}]\r\n"));

    /// <summary>
    /// Reads the <c>[OLMission]</c> sections of a list file with the line rules of the engine reader. A UTF-8 byte
    /// order mark is not part of the first line. A line that is empty or starts with a ';' is not a line of a section.
    /// A line before the first section, a line of another section and a line without a '=' are ignored.
    /// </summary>
    /// <param name="bytes">The bytes of the list file, in UTF-8.</param>
    public static IReadOnlyList<MissionListSection> Parse(byte[] bytes)
    {
        var start = bytes.AsSpan().StartsWith("﻿"u8) ? 3 : 0;
        var lines = Encoding.UTF8.GetString(bytes, start, bytes.Length - start).Split('\n');
        var result = new List<MissionListSection>();
        List<MissionListLine>? current = null;
        var header = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = Trim(lines[i]);
            if (line.Length == 0 || line[0] == ';')
                continue;
            if (line[0] == '[')
            {
                Finish();
                var close = line.IndexOf(']');
                var name = Trim(close < 0 ? line[1..] : line[1..close]);
                if (name.Equals(Type, StringComparison.OrdinalIgnoreCase))
                    (current, header) = ([], i + 1);
                continue;
            }
            var equals = line.IndexOf('=');
            if (current == null || equals < 0)
                continue;
            current.Add(new MissionListLine(Trim(line[..equals]), Trim(line[(equals + 1)..])) { Line = i + 1 });
        }
        Finish();
        return result;

        void Finish()
        {
            if (current != null)
                result.Add(new MissionListSection(current) { Line = header });
            current = null;
        }
    }

    // As the engine reader does: removes the spaces and tabs at the two ends of a line, and the CR of a CR LF line end.
    private static string Trim(string text)
    {
        var first = 0;
        while (first < text.Length && text[first] is ' ' or '\t')
            first++;
        var end = text.Length;
        while (end > first && text[end - 1] is ' ' or '\t' or '\r')
            end--;
        return text[first..end];
    }
}

/// <summary>What is wrong with a link of a mission list.</summary>
public enum MissionLinkProblemKind
{
    NoNickname,
    /// <summary>The nickname has more UTF-8 bytes than <see cref="MissionList.MaxNickname"/>.</summary>
    NicknameTooLong,
    /// <summary>The nickname has a ',' or a ';'. A save cannot keep it.</summary>
    NicknameMarks,
    NoScript,
    /// <summary>The script path has more UTF-8 bytes than <see cref="MissionList.MaxScriptPath"/>.</summary>
    ScriptTooLong,
    /// <summary>The script path has a ',' or a ';'. A save cannot keep it.</summary>
    ScriptMarks,
    ScriptNotFound,
    NoStart,
    UnknownStart,
    NoBase,
    NoFirstWindow,
    UnknownWindow,
    /// <summary>The last window comes before the first window.</summary>
    LastWindowFirst,
    NotANumber,
    NotAWholeNumber,
    /// <summary>An offer text is not a text id and not a text placeholder of the mod.</summary>
    NotAText,
    NotTrueOrFalse,
    /// <summary>A job-board link has no offer title, offer text or briefing.</summary>
    NoOfferText,
    /// <summary>A job-board link has no offer icon from 1 to 6.</summary>
    NoOfferIcon,
    /// <summary>A text is empty, has a line break, or has a space or a tab at its start or end. The list cannot keep it
    /// as it is. In the read of a section, a line break is a LF or a CR at the end of a text, as for the engine reader.
    /// In typed fields, each CR is a line break too, because the INI files of the editor end a line at a CR.</summary>
    TextNotKept,
    /// <summary>The delay is outside 0 to 60 seconds. The reader uses the nearest value in the range, so it keeps the
    /// link.</summary>
    DelayRange,
}

/// <summary>A problem of a link of a mission list.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Key">The key of the list line, for example <c>first_window</c>.</param>
/// <param name="Message">The problem in plain words.</param>
public sealed record MissionLinkProblem(MissionLinkProblemKind Kind, string Key, string Message)
{
    /// <summary>True when the game does not start the link that the fields give: the engine reader, the list runner of
    /// OpenLancer Play and the mission plugin skip the link, or the list cannot keep a text. A delay outside the range
    /// is the only problem that keeps the link.</summary>
    public bool Skips => Kind != MissionLinkProblemKind.DelayRange;
}

/// <summary>The read of one <c>[OLMission]</c> section: the section, its fields and its problems.</summary>
/// <param name="Section">The lines of the section.</param>
/// <param name="Fields">The fields of the link that the lines give.</param>
/// <param name="Problems">The problems in the order of the checks of the engine reader.</param>
public sealed record MissionLinkRead(MissionListSection Section, MissionLinkFields Fields,
    IReadOnlyList<MissionLinkProblem> Problems)
{
    /// <summary>True when the engine reader skips the link for a problem of this section. The reader also skips a
    /// later link with the nickname of an earlier good link. Only all the lists together show that problem.</summary>
    public bool Skipped => Problems.Any(p => p.Skips);
}

/// <summary>
/// The named fields of one link of a mission list: one <c>[OLMission]</c> section of
/// <c>DATA\MODS\&lt;mod folder&gt;\ol_missions.ini</c>. This type has the rules of the engine reader for one section. It
/// reads a section, writes a section and gives the problems of the fields. The commands of the links and the link checks
/// use it, so the editor never writes a link that the reader skips.
/// </summary>
public sealed record MissionLinkFields
{
    /// <summary>The longest delay in seconds. The reader uses 60 for a longer delay.</summary>
    public const double MaxDelay = 60;

    /// <summary>The number of the icons of the job board. An offer icon is a number from 1 to this number.</summary>
    public const uint OfferIcons = 6;

    /// <summary>The name of the link. Saves keep it.</summary>
    public string? Nickname { get; init; }

    /// <summary>The path of the mission script below the DATA folder, for example <c>missions\mymod\rescue.ini</c>.</summary>
    public string? Script { get; init; }

    /// <summary>The first story window in which the mission can start.</summary>
    public MissionWindow? FirstWindow { get; init; }

    /// <summary>The last story window in which the mission can start. Null when the section has no line: the reader
    /// then uses the window after the story.</summary>
    public MissionWindow? LastWindow { get; init; }

    public MissionStart? Start { get; init; }

    /// <summary>The nickname of the base of the start.</summary>
    public string? Base { get; init; }

    /// <summary>For a launch start: the seconds from the launch to the start. Null when the section has no line: the
    /// reader then uses 3 seconds.</summary>
    public double? Delay { get; init; }

    /// <summary>The worth in credits that the player needs, or null for no rule.</summary>
    public uint? WorthMin { get; init; }

    /// <summary>The nicknames of the links whose missions must have a success first, one for each <c>after</c>
    /// line.</summary>
    public IReadOnlyList<string> After { get; init; } = [];

    /// <summary>The title of a job-board offer: a text id, or a text placeholder of the mod (<c>$str:</c>).</summary>
    public MissionText? OfferTitle { get; init; }

    /// <summary>The text of a job-board offer: a text id, or a text placeholder of the mod.</summary>
    public MissionText? OfferText { get; init; }

    /// <summary>The briefing of a job-board offer: a text id, or a text placeholder of the mod
    /// (<c>$ifc:</c>).</summary>
    public MissionText? OfferBriefing { get; init; }

    /// <summary>The icon of a job-board offer, 1 to <see cref="OfferIcons"/>.</summary>
    public uint? OfferIcon { get; init; }

    /// <summary>The reward in credits that a job-board offer shows. The script pays its own reward.</summary>
    public uint? OfferReward { get; init; }

    /// <summary>True for a test of one mission. Only Play writes this line. <see cref="Write"/> never writes
    /// it.</summary>
    public bool Test { get; init; }

    /// <summary>
    /// Reads one section with the rules of the engine reader. A field whose line has a value that the reader cannot
    /// read is null, and the problems tell the reason.
    /// </summary>
    /// <param name="section">The lines of the section.</param>
    /// <param name="scriptExists">True when the game data has a file at a script path of a list line. The engine
    /// reader looks for the path below the DATA folder.</param>
    public static MissionLinkRead Read(MissionListSection section, Func<string, bool> scriptExists)
    {
        var bad = new Dictionary<string, MissionLinkProblem>(StringComparer.OrdinalIgnoreCase);
        var fields = new MissionLinkFields
        {
            Nickname = section.Value(Keys.Nickname),
            Script = section.Value(Keys.Script),
            FirstWindow = Window(Keys.FirstWindow),
            LastWindow = Window(Keys.LastWindow),
            Start = ReadStart(),
            Base = section.Value(Keys.Base),
            Delay = Number(Keys.Delay),
            WorthMin = Whole(Keys.WorthMin),
            After = section.Values(Keys.After),
            OfferTitle = Text(Keys.OfferTitle),
            OfferText = Text(Keys.OfferText),
            OfferBriefing = Text(Keys.OfferBriefing),
            OfferIcon = Whole(Keys.OfferIcon),
            OfferReward = Whole(Keys.OfferReward),
            Test = ReadTest(),
        };
        return new MissionLinkRead(section, fields, fields.Check(scriptExists, bad, typed: false));

        MissionWindow? Window(string key)
        {
            if (section.Value(key) is not { } text)
                return null;
            if (MissionWindow.Find(text) is { } window)
                return window;
            bad[key] = new(MissionLinkProblemKind.UnknownWindow, key,
                $"{NameOf(key)} '{text}' is not a story window. Use one of {string.Join(", ", MissionWindow.All.Select(w => w.Name))}.");
            return null;
        }

        MissionStart? ReadStart()
        {
            if (section.Value(Keys.Start) is not { } text)
                return null;
            if (text.Equals(LaunchText, StringComparison.OrdinalIgnoreCase))
                return MissionStart.Launch;
            if (text.Equals(JobBoardText, StringComparison.OrdinalIgnoreCase))
                return MissionStart.JobBoard;
            bad[Keys.Start] = new(MissionLinkProblemKind.UnknownStart, Keys.Start,
                $"Start '{text}' is not '{LaunchText}' or '{JobBoardText}'.");
            return null;
        }

        double? Number(string key)
        {
            if (section.Value(key) is not { } text)
                return null;
            // A number with more digits than a double can hold is infinite for the engine reader, and the reader keeps
            // the link with the nearest delay in the range. The field keeps the largest finite number, so a write gives
            // digits that the reader reads again.
            if (ParseNumber(text, out var value))
                return Math.Clamp(value, double.MinValue, double.MaxValue);
            bad[key] = new(MissionLinkProblemKind.NotANumber, key, $"{NameOf(key)} '{text}' is not a number.");
            return null;
        }

        uint? Whole(string key)
        {
            if (section.Value(key) is not { } text)
                return null;
            if (ParseWhole(text, out var value))
                return value;
            bad[key] = new(MissionLinkProblemKind.NotAWholeNumber, key,
                $"{NameOf(key)} '{text}' is not a whole number from 0 to {uint.MaxValue}.");
            return null;
        }

        MissionText? Text(string key)
        {
            if (section.Value(key) is not { } text)
                return null;
            if (IsPlaceholder(text))
                return new MissionText(0, text);
            if (ParseWhole(text, out var ids))
                return new MissionText(ids);
            bad[key] = NotAText(key, text);
            return null;
        }

        bool ReadTest()
        {
            if (section.Value(Keys.Test) is not { } text || text.Equals("false", StringComparison.OrdinalIgnoreCase))
                return false;
            if (text.Equals("true", StringComparison.OrdinalIgnoreCase))
                return true;
            bad[Keys.Test] = new(MissionLinkProblemKind.NotTrueOrFalse, Keys.Test, $"test '{text}' is not true or false.");
            return false;
        }
    }

    /// <summary>The problems of the fields, in the order of the checks of the engine reader. A field set with a problem
    /// that skips the link gives a link that the reader skips.</summary>
    /// <param name="scriptExists">True when the game data has a file at a script path (see <see cref="Read"/>).</param>
    public IReadOnlyList<MissionLinkProblem> Problems(Func<string, bool> scriptExists) =>
        Check(scriptExists, new Dictionary<string, MissionLinkProblem>(), typed: true);

    /// <summary>
    /// Writes the fields as a section, in the key order of the lists: nickname, script, first_window, last_window,
    /// start, base, delay, worth_min, one <c>after</c> line for each mission, offer_title, offer_text, offer_briefing,
    /// offer_icon and offer_reward. A field that is null has no line. A value has no comment after it. The section
    /// never has the line <c>test</c>.
    /// </summary>
    public MissionListSection Write()
    {
        var lines = new List<MissionListLine>();
        Add(Keys.Nickname, Nickname);
        Add(Keys.Script, Script);
        Add(Keys.FirstWindow, FirstWindow?.Name);
        Add(Keys.LastWindow, LastWindow?.Name);
        Add(Keys.Start, Start is { } start ? StartValue(start) : null);
        Add(Keys.Base, Base);
        Add(Keys.Delay, Delay is { } delay ? NumberText(delay) : null);
        Add(Keys.WorthMin, WorthMin?.ToString(CultureInfo.InvariantCulture));
        foreach (var mission in After)
            Add(Keys.After, mission);
        Add(Keys.OfferTitle, TextOf(OfferTitle));
        Add(Keys.OfferText, TextOf(OfferText));
        Add(Keys.OfferBriefing, TextOf(OfferBriefing));
        Add(Keys.OfferIcon, OfferIcon?.ToString(CultureInfo.InvariantCulture));
        Add(Keys.OfferReward, OfferReward?.ToString(CultureInfo.InvariantCulture));
        return new MissionListSection(lines);

        void Add(string key, string? value)
        {
            if (value != null)
                lines.Add(new MissionListLine(key, value));
        }
    }

    // The equality of a record compares the After list by its reference. Two field sets are equal when all values are
    // equal, so this equality compares the names in After. A new property must go here too.
    public bool Equals(MissionLinkFields? other) =>
        other is not null && Nickname == other.Nickname && Script == other.Script &&
        Equals(FirstWindow, other.FirstWindow) && Equals(LastWindow, other.LastWindow) && Start == other.Start &&
        Base == other.Base && Delay.Equals(other.Delay) && WorthMin == other.WorthMin && After.SequenceEqual(other.After) &&
        OfferTitle == other.OfferTitle && OfferText == other.OfferText && OfferBriefing == other.OfferBriefing &&
        OfferIcon == other.OfferIcon && OfferReward == other.OfferReward && Test == other.Test;

    public override int GetHashCode() => HashCode.Combine(Nickname, Script, Base, Start, After.Count);

    private const string LaunchText = "launch";
    private const string JobBoardText = "jobboard";

    /// <summary>The value of a start in a list: <c>launch</c> or <c>jobboard</c>.</summary>
    public static string StartValue(MissionStart start) => start == MissionStart.JobBoard ? JobBoardText : LaunchText;

    // The checks of the engine reader in its order. A line whose value the read could not read gives its problem of
    // the read in place of the checks of its field. Typed fields also get the problems of the values that the read of
    // a section cannot give, and a CR in a text is a line break for them.
    private List<MissionLinkProblem> Check(Func<string, bool> scriptExists, Dictionary<string, MissionLinkProblem> bad,
        bool typed)
    {
        var problems = new List<MissionLinkProblem>();

        // The reader takes an empty value as no value.
        if (string.IsNullOrEmpty(Nickname))
            Add(MissionLinkProblemKind.NoNickname, Keys.Nickname, "The link has no nickname.");
        else if (Kept(Keys.Nickname, Nickname))
        {
            if (Encoding.UTF8.GetByteCount(Nickname) > MissionList.MaxNickname)
                Add(MissionLinkProblemKind.NicknameTooLong, Keys.Nickname,
                    $"The nickname has more than {MissionList.MaxNickname} characters.");
            else if (Nickname.AsSpan().IndexOfAny(',', ';') >= 0)
                Add(MissionLinkProblemKind.NicknameMarks, Keys.Nickname,
                    $"The nickname '{Nickname}' has a ',' or a ';'. A save of the game cannot keep it.");
        }

        if (string.IsNullOrEmpty(Script))
            Add(MissionLinkProblemKind.NoScript, Keys.Script, "The link has no script.");
        else if (Kept(Keys.Script, Script))
        {
            var pathKind = ScriptPathKind(Script);
            if (pathKind == MissionLinkProblemKind.ScriptTooLong)
                Add(MissionLinkProblemKind.ScriptTooLong, Keys.Script,
                    $"The script path '{Script}' has more than {MissionList.MaxScriptPath} characters. The game " +
                    "cannot open a longer path.");
            else if (pathKind == MissionLinkProblemKind.ScriptMarks)
                Add(MissionLinkProblemKind.ScriptMarks, Keys.Script,
                    $"The script path '{Script}' has a ',' or a ';'. A save of the game cannot keep it.");
            else if (!scriptExists(Script))
                Add(MissionLinkProblemKind.ScriptNotFound, Keys.Script, $"The script '{Script}' does not exist.");
        }

        if (!Bad(Keys.Start) && Start == null)
            Add(MissionLinkProblemKind.NoStart, Keys.Start, "The link has no start.");

        if (string.IsNullOrEmpty(Base))
            Add(MissionLinkProblemKind.NoBase, Keys.Base, "The link has no base.");
        else
            Kept(Keys.Base, Base);

        if (!Bad(Keys.FirstWindow) && FirstWindow == null)
            Add(MissionLinkProblemKind.NoFirstWindow, Keys.FirstWindow, "The link has no first window.");
        Bad(Keys.LastWindow);
        if (FirstWindow != null && LastWindow != null && LastWindow.Index < FirstWindow.Index)
            Add(MissionLinkProblemKind.LastWindowFirst, Keys.LastWindow,
                $"The last window {LastWindow.Name} comes before the first window {FirstWindow.Name}.");

        if (!Bad(Keys.Delay) && Delay is { } delay && !double.IsFinite(delay))
            Add(MissionLinkProblemKind.NotANumber, Keys.Delay,
                $"Delay '{delay.ToString(CultureInfo.InvariantCulture)}' is not a number.");
        Bad(Keys.WorthMin);
        foreach (var (key, text) in OfferTexts())
        {
            if (Bad(key) || text?.Placeholder is not { } placeholder)
                continue;
            if (IsPlaceholder(placeholder))
                Kept(key, placeholder);
            else
                problems.Add(NotAText(key, placeholder));
        }
        Bad(Keys.OfferIcon);
        Bad(Keys.OfferReward);
        Bad(Keys.Test);
        foreach (var mission in After)
            Kept(Keys.After, mission);

        if (Start == MissionStart.JobBoard)
        {
            foreach (var (key, text) in OfferTexts())
            {
                if (text == null && !bad.ContainsKey(key))
                    Add(MissionLinkProblemKind.NoOfferText, key, key == Keys.OfferBriefing
                        ? "A link on the job board needs a briefing."
                        : $"A link on the job board needs an {NameOf(key).ToLowerInvariant()}.");
            }
            if (!bad.ContainsKey(Keys.OfferIcon) && OfferIcon is not (>= 1 and <= OfferIcons))
                Add(MissionLinkProblemKind.NoOfferIcon, Keys.OfferIcon,
                    $"A link on the job board needs an offer icon from 1 to {OfferIcons}.");
        }

        // The reader keeps a link with a delay outside the range and uses the nearest value in the range.
        if (Delay is { } seconds && double.IsFinite(seconds) && seconds is < 0 or > MaxDelay)
            Add(MissionLinkProblemKind.DelayRange, Keys.Delay,
                $"Delay {seconds.ToString(CultureInfo.InvariantCulture)} is outside 0 to {MaxDelay} seconds. The game " +
                $"uses {Math.Clamp(seconds, 0, MaxDelay).ToString(CultureInfo.InvariantCulture)}.");
        return problems;

        void Add(MissionLinkProblemKind kind, string key, string message) => problems.Add(new(kind, key, message));

        // Adds the problem of the read of a line, and returns true when the line has one.
        bool Bad(string key)
        {
            if (!bad.TryGetValue(key, out var problem))
                return false;
            problems.Add(problem);
            return true;
        }

        // Adds a problem when the list cannot keep a text as it is, and returns true when it can. The engine reader ends
        // a line at a LF. It removes the spaces and tabs at the two ends of a value, and the CR at its end.
        bool Kept(string key, string text)
        {
            if (text.Length > 0 && text.AsSpan().IndexOfAny(typed ? "\r\n" : "\n") < 0 && text[0] is not (' ' or '\t') &&
                text[^1] is not (' ' or '\t' or '\r'))
                return true;
            Add(MissionLinkProblemKind.TextNotKept, key,
                $"{NameOf(key)} '{text}' is empty, has a line break, or has a space at its start or end. The list " +
                "cannot keep it.");
            return false;
        }
    }

    /// <summary>
    /// The problem of a script path that the game cannot use, or null. The rules of <c>MissionList.ScriptProblem</c> of
    /// the engine, in its order: at most <see cref="MissionList.MaxScriptPath"/> UTF-8 bytes, and no ',' or ';'.
    /// </summary>
    /// <param name="script">The path of the script below the DATA folder.</param>
    /// <returns><see cref="MissionLinkProblemKind.ScriptTooLong"/>, <see cref="MissionLinkProblemKind.ScriptMarks"/> or
    /// null.</returns>
    internal static MissionLinkProblemKind? ScriptPathKind(string script) =>
        Encoding.UTF8.GetByteCount(script) > MissionList.MaxScriptPath ? MissionLinkProblemKind.ScriptTooLong
        : script.AsSpan().IndexOfAny(',', ';') >= 0 ? MissionLinkProblemKind.ScriptMarks
        : null;

    /// <summary>The text of a number of a list line, as <see cref="Write"/> writes it: at most six digits after the
    /// point, and no exponent.</summary>
    public static string NumberText(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private IEnumerable<(string Key, MissionText? Text)> OfferTexts() =>
        [(Keys.OfferTitle, OfferTitle), (Keys.OfferText, OfferText), (Keys.OfferBriefing, OfferBriefing)];

    private static string? TextOf(MissionText? text) =>
        text is { } value ? value.Placeholder ?? value.Ids.ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>The plain name of the field of a key, as the Mission link page shows it, for example "Worth at least"
    /// for <c>worth_min</c>. An unknown key gives the key.</summary>
    public static string NameOf(string key) => key switch
    {
        Keys.Nickname => "Nickname",
        Keys.Script => "Script",
        Keys.FirstWindow => "First window",
        Keys.LastWindow => "Last window",
        Keys.Start => "Start",
        Keys.Base => "Base",
        Keys.Delay => "Delay",
        Keys.WorthMin => "Worth at least",
        Keys.After => "Missions done first",
        Keys.OfferTitle => "Offer title",
        Keys.OfferText => "Offer text",
        Keys.OfferBriefing => "Briefing",
        Keys.OfferIcon => "Offer icon",
        Keys.OfferReward => "Shown reward",
        _ => key,
    };

    private static MissionLinkProblem NotAText(string key, string text) =>
        new(MissionLinkProblemKind.NotAText, key,
            $"{NameOf(key)} '{text}' is not a text id and not a text of the mod ($str: or $ifc:).");

    private static bool IsPlaceholder(string text) =>
        text.Length > 5 && (text.StartsWith("$str:", StringComparison.Ordinal) ||
                            text.StartsWith("$ifc:", StringComparison.Ordinal));

    // As the engine reader does: decimal digits with no sign, at most 4294967295.
    private static bool ParseWhole(string text, out uint value)
    {
        value = 0;
        if (text.Length == 0)
            return false;
        ulong number = 0;
        foreach (var c in text)
        {
            if (!char.IsAsciiDigit(c))
                return false;
            number = number * 10 + (uint)(c - '0');
            if (number > uint.MaxValue)
                return false;
        }
        value = (uint)number;
        return true;
    }

    // As the engine reader does: a number with an optional sign and an optional fraction, for example 3, 2.5 or -1. No
    // exponent and no blanks.
    private static bool ParseNumber(string text, out double value)
    {
        value = 0;
        var i = 0;
        var negative = false;
        if (i < text.Length && text[i] is '-' or '+')
        {
            negative = text[i] == '-';
            i++;
        }
        double number = 0;
        var digits = 0;
        for (; i < text.Length && char.IsAsciiDigit(text[i]); i++, digits++)
            number = number * 10 + (text[i] - '0');
        if (i < text.Length && text[i] == '.')
        {
            var scale = 0.1;
            for (i++; i < text.Length && char.IsAsciiDigit(text[i]); i++, digits++, scale /= 10)
                number += (text[i] - '0') * scale;
        }
        if (digits == 0 || i != text.Length)
            return false;
        value = negative ? -number : number;
        return true;
    }

    /// <summary>The keys of the lines of a link.</summary>
    public static class Keys
    {
        public const string Nickname = "nickname";
        public const string Script = "script";
        public const string FirstWindow = "first_window";
        public const string LastWindow = "last_window";
        public const string Start = "start";
        public const string Base = "base";
        public const string Delay = "delay";
        public const string WorthMin = "worth_min";
        public const string After = "after";
        public const string OfferTitle = "offer_title";
        public const string OfferText = "offer_text";
        public const string OfferBriefing = "offer_briefing";
        public const string OfferIcon = "offer_icon";
        public const string OfferReward = "offer_reward";
        public const string Test = "test";
    }
}
