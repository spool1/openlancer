using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ImGuiNET;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Bases;
using OpenLancer.Data.Editing.Lists;
using OpenLancer.Editor.Editing;
using OpenLancer.Data.Editing.Fields;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The "Markets" section of a good: for each base that has a <c>marketgood</c> line of the good, the last line, which the
/// games keep. A row names the base by its name, with the nickname in brackets. The market of one base has the same rows
/// for each good of the base (see <see cref="DrawBase"/>). The line has a named field for each of its values (see <see cref="MarketPlans.Fields"/>) and a "Buys or
/// sells" dropdown for its transaction type. A value without an effect in the games is read-only, for example the price
/// multiplier of a ship package, or each value of a hull good except the price multiplier (see
/// <see cref="MarketPlans.NoEffectReason(EditSession, MarketLine, int)"/>). A line of a <c>[BaseGood]</c> that the
/// active mod adds changes or goes. An edit of a line of a lower layer writes a later line of the active mod, and a row
/// under the line shows that result in plain words (see <see cref="MarketPlans.Override"/>). "Add to base" makes one
/// more base sell the good. Its list leaves out each base that already buys or sells the good (see
/// <see cref="BasesToAdd"/>).
/// </summary>
internal sealed class MarketSection(EditorWindow window, PropertyGrid grid)
{
    /// <summary>The tooltip end of a field of a line of a lower layer.</summary>
    internal const string LowerLineTip =
        "This line comes from a lower layer. An edit writes a later line of the active mod in the same market file. " +
        "The games keep the last line of a good at a base.";

    /// <summary>The label of the row of a line that replaces a lower line.</summary>
    private const string OverrideLabel = "Change";

    internal const string OverrideNote =
        "The active mod replaces the market line of a lower layer with a later line. The games keep the last line of " +
        "a good at a base. Revert removes the line of the active mod, and the line of the lower layer counts again.";

    internal const string RevertTip =
        "Revert: remove the line of the active mod. Then the line of the lower layer counts again.";

    /// <summary>The hint of a field of a value that the line does not have.</summary>
    private const string NotSet = "Not set";

    /// <summary>The label of the dropdown of the transaction type.</summary>
    private const string TransactionLabel = "Buys or sells";

    private const string TransactionTip =
        "What the base does with the good. This is the transaction type, the sixth value of the marketgood line.\n\n" +
        "Buys and sells: the player can buy and sell the good at the base.\n" +
        "Only buys: the player can sell the good at the base, but cannot buy it there.\n" +
        "Only sells: the player can buy the good at the base, but cannot sell it there.";

    /// <summary>The transaction types in the order of the dropdown.</summary>
    private static readonly MarketTransaction[] Transactions = Enum.GetValues<MarketTransaction>();

    /// <summary>The labels of the value fields of a line, in the order of <see cref="MarketPlans.Fields"/>.</summary>
    private static readonly PropertyGrid.ComponentLabel[] Labels =
        MarketPlans.Fields.Select(f => new PropertyGrid.ComponentLabel(f.Name, EditorTheme.Label)).ToArray();

    /// <summary>The tooltip of "Add good" of the market of a base.</summary>
    internal const string AddGoodTip =
        "Adds a market line of a good to the base. The line goes into a [BaseGood] that the active mod adds. A line " +
        "of a hull good sets only the price of its ship.";

    /// <summary>The tooltip of the "Add to base" list of the Markets section of a good.</summary>
    internal const string AddToBaseTip =
        "Makes a base sell the good: a line in a [BaseGood] of the base that the active mod adds. The list does not " +
        "show a base that already buys or sells the good. To change the line of such a base, use its row above.";

    /// <summary>Why the "Add to base" list is not available when each base of the list buys or sells the good.</summary>
    internal const string NoBaseToAddTip =
        "Each base already buys or sells the good. To change the line of a base, use its row above.";

    private readonly BaseChoices baseChoices = new();
    private readonly ValuePicker goodPicker = new();
    private string? pendingGood;

    /// <param name="good">The nickname of the good.</param>
    /// <param name="key">The key of the open state of the section in the settings, "Type.Section".</param>
    public void Draw(string good, string key, string title = "Markets")
    {
        if (window.Session is not { } session || !grid.BeginSection(key, EditorIcons.Store, title))
        {
            return;
        }

        var lines = session.Edits.MarketLines(good);
        if (lines.Count == 0)
        {
            grid.Row("Bases", () => PropertyGrid.Field(null, hint: "No base sells it"));
        }

        Rows(session, BaseRows(session.Edits, session.SectionName, lines));
        grid.Row("Add to base", () => AddToBase(session, good, key, lines));
        grid.EndSection();
    }

    /// <summary>
    /// The market of one base (section F of the bases design). For each good of the market lines of the base, it shows
    /// the line that the games keep. The line has its named fields, its transaction type and the result of a change. "Add
    /// good" makes the base sell one more good. The rows use the same market plans as the Markets section of a good.
    /// </summary>
    /// <param name="baseNickname">The nickname of the base.</param>
    /// <param name="lines">The market lines of the base over all market files, in load order.</param>
    /// <param name="key">The key of the open state of the section in the settings, "Type.Section".</param>
    /// <param name="help">The text of the info icon of the section.</param>
    public void DrawBase(string baseNickname, IReadOnlyList<MarketLine> lines, string key, HelpText help)
    {
        if (window.Session is not { } session || !grid.BeginSection(key, EditorIcons.Store, "Market", true, help))
        {
            return;
        }

        if (lines.Count == 0)
        {
            grid.Row("Goods", () => PropertyGrid.Field(null, hint: "The base buys and sells no goods"));
        }

        Rows(session, GoodRows(session.Edits, session.SectionName, lines));
        grid.Row("Add good", () => AddGood(session, baseNickname, lines));
        grid.EndSection();
    }

    /// <summary>
    /// The rows of the kept lines. Each line has its label, its values and its transaction type. A line that replaces a
    /// lower line also has its result. A line of a hull good is a price line of its ship.
    /// </summary>
    private void Rows(EditorSession session, IReadOnlyList<(MarketLine Line, string Label)> rows)
    {
        foreach (var (line, label) in rows)
        {
            var reason = session.NoEditReason ?? MarketPlans.NoChangeReason(session.Edits, line);
            var lower = session.Edits.Get(line.Section) is not { IsNew: true };
            var change = MarketPlans.Override(session.Edits, line);
            var hull = BaseMarkets.Hull.Equals(MarketPlans.Category(session.Edits, Good(line)),
                StringComparison.OrdinalIgnoreCase);
            grid.Row(label, () => Values(line, reason, lower, change != null, hull));
            grid.SetNextNote(TransactionTip);
            grid.Row(TransactionLabel, () => Transaction(line, reason));
            if (change is { } replaced)
            {
                grid.SetNextNote(OverrideNote);
                grid.Row(OverrideLabel, () => Override(replaced, reason));
            }
        }
    }

    /// <summary>The good of a line.</summary>
    private static string Good(MarketLine line) => line.Values.Count > 0 ? line.Values[0].ToString().Trim() : "";

    /// <summary>The kept line of each good of the market lines of one base, in the order of the lines. The games keep
    /// the last line of a good at a base.</summary>
    internal static IReadOnlyList<MarketLine> GoodLines(IReadOnlyList<MarketLine> lines) =>
        BaseMarkets.KeptLines(lines, Good, l => l.Values);

    /// <summary>The rows of the Markets section of a good: the kept line of each base, with the label of the base (see
    /// <see cref="BaseLabel"/>).</summary>
    /// <param name="lines">The market lines of the good over all market files, in load order.</param>
    /// <param name="name">The name of a section of W.</param>
    internal static IReadOnlyList<(MarketLine Line, string Label)> BaseRows(EditSession edits,
        Func<SectionRef, string> name, IReadOnlyList<MarketLine> lines) =>
        MarketPlans.LastLines(lines).Select(l => (l, BaseLabel(edits, name, l.Base))).ToList();

    /// <summary>The rows of the market of one base: the kept line of each good, with the label of the good (see
    /// <see cref="GoodLabel"/>).</summary>
    /// <param name="lines">The market lines of the base over all market files, in load order.</param>
    /// <param name="name">The name of a section of W.</param>
    internal static IReadOnlyList<(MarketLine Line, string Label)> GoodRows(EditSession edits,
        Func<SectionRef, string> name, IReadOnlyList<MarketLine> lines) =>
        GoodLines(lines).Select(l => (l, GoodLabel(edits, name, Good(l)))).ToList();

    /// <summary>
    /// The goods that "Add good" of the market of a base offers: each good of the list without a kept line at the base.
    /// A good with such a line is already in the market, and <see cref="MarketPlans.AddToBase"/> refuses it. So a pick
    /// never fails.
    /// </summary>
    /// <param name="goods">The list of the goods, or null.</param>
    /// <param name="lines">The market lines of the base over all market files, in load order.</param>
    internal static IReadOnlyList<ListEntry> GoodsToAdd(ListView? goods, IReadOnlyList<MarketLine> lines)
    {
        var sold = GoodLines(lines).Select(Good).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return goods?.Entries.Where(e => !sold.Contains(e.Value.Trim())).ToList() ?? [];
    }

    /// <summary>
    /// The bases that "Add to base" of the Markets section of a good offers. Each base of the list that does not buy or
    /// sell the good is in it (see <see cref="MarketPlans.BasesWithLine"/>). <see cref="MarketPlans.AddToBase"/> refuses
    /// the other bases with the same rule. So a pick never fails because the base already buys or sells the good. A base
    /// with only a line that the games skip stays in the list.
    /// </summary>
    /// <param name="bases">The list of the bases, or null.</param>
    /// <param name="lines">The market lines of the good over all market files, in load order.</param>
    internal static IReadOnlyList<ListEntry> BasesToAdd(ListView? bases, IReadOnlyList<MarketLine> lines)
    {
        var withLine = MarketPlans.BasesWithLine(lines);
        return bases?.Entries.Where(e => !withLine.Contains(e.Value.Trim())).ToList() ?? [];
    }

    /// <summary>
    /// The label of the row of a base: its name with the nickname in brackets, as the Play menu names a system. A base
    /// without a name gets only its nickname. The name comes from the <c>[Base]</c> of W, so a new base has its name
    /// before the save.
    /// </summary>
    /// <param name="name">The name of a section of W.</param>
    internal static string BaseLabel(EditSession edits, Func<SectionRef, string> name, string baseNickname) =>
        Label(edits, "base", name, baseNickname.Trim());

    /// <summary>The label of the row of a good in the market of a base: its name with the nickname in brackets. A good
    /// without a name gets only its nickname.</summary>
    internal static string GoodLabel(EditSession edits, Func<SectionRef, string> name, string good) =>
        Label(edits, "good", name, good);

    /// <summary>The label of an entry of a data list: its name with its nickname in brackets, or its nickname. The
    /// nickname takes the spelling of the entry.</summary>
    private static string Label(EditSession edits, string list, Func<SectionRef, string> name, string nickname)
    {
        var entry = edits.Lists.List(list)?.Find(nickname);
        var value = entry?.Value ?? nickname;
        return entry?.Section is { } section && name(section) is { Length: > 0 } text ? $"{text} ({value})" : value;
    }

    /// <summary>The tooltip of the remove button of a line. It tells only the result that the remove gives (see
    /// <see cref="MarketPlans.SetLine"/>).</summary>
    /// <param name="lower">True for a line of a lower layer.</param>
    /// <param name="replaces">True for a line of the active mod that replaces a line of a lower layer (see
    /// <see cref="MarketPlans.Override"/>).</param>
    /// <param name="hull">True for a line of a hull good. Such a line sets only the price of its ship, so a remove gives
    /// the ship the price of the hull good.</param>
    internal static string RemoveTip(MarketLine line, bool lower, bool replaces, bool hull) => (hull, lower, replaces) switch
    {
        (true, true, _) => $"Remove the line. The save writes a later line of the active mod with the price multiplier 1. " +
                           HullPrice(line),
        (true, _, true) => "Remove the line. The line replaces a line of a lower layer, so it changes to the price " +
                           $"multiplier 1. {HullPrice(line)}",
        (true, _, _) => $"Remove the line. Then the ship costs the price of the hull good in goods.ini at {line.Base}.",
        (_, true, _) => $"Remove the line. The save writes a later line of the active mod. {BuyOnly(line)}",
        (_, _, true) => $"Remove the line. The line replaces a line of a lower layer, so it changes. {BuyOnly(line)}",
        _ => $"Remove the line. Then {line.Base} does not buy or sell the good.",
    };

    /// <summary>The result of a remove that writes the buy-only form.</summary>
    private static string BuyOnly(MarketLine line) =>
        $"{MarketPlans.BuyOnlyText} stops the sale of the good. Then {line.Base} only buys the good.";

    /// <summary>The result of a remove of a line of a hull good that writes the price multiplier 1.</summary>
    private static string HullPrice(MarketLine line) =>
        $"Then the ship costs the price of the hull good in goods.ini at {line.Base}, as without a line.";

    /// <summary>
    /// The values of a line that have a field: a named field for each value and a remove button, or read-only fields
    /// with a lock. Each field edits only its own value, so each value keeps its place in the line.
    /// </summary>
    /// <param name="reason">Why the line cannot change, or null when it can.</param>
    /// <param name="lower">True for a line of a lower layer. An edit then writes a later line of the active mod.</param>
    /// <param name="replaces">True for a line of the active mod that replaces a line of a lower layer.</param>
    /// <param name="hull">True for a line of a hull good.</param>
    private void Values(MarketLine line, string? reason, bool lower, bool replaces, bool hull)
    {
        var spacing = ImGui.GetStyle().ItemInnerSpacing.X;
        var texts = MarketPlans.Fields.Select(f => MarketPlans.FieldText(line, f)).ToArray();
        if (reason != null)
        {
            PropertyGrid.ComponentFields(texts, Labels, (index, text, width) =>
            {
                PropertyGrid.Field(text, width, NotSet);
                ImGui.SetItemTooltip(MarketPlans.Fields[index].Tip + "\n\n" + reason);
            }, ToolbarItems.IconWidth + spacing);
            Lock(spacing);
            return;
        }

        PropertyGrid.ComponentFields(texts, Labels, (index, text, width) =>
        {
            var field = MarketPlans.Fields[index];
            // A value without an effect in the games is read-only, and its tooltip tells why (UI rule 4).
            if (MarketPlans.NoEffectReason(window.Session!.Edits, line, field) is { } noEffect)
            {
                PropertyGrid.Field(text, width, NotSet);
                ImGui.SetItemTooltip(field.Tip + "\n\n" + noEffect);
                return;
            }

            var edited = text;
            ImGui.SetNextItemWidth(width);
            var changed = ImGui.InputTextWithHint("##value", NotSet, ref edited,
                (uint)Encoding.UTF8.GetByteCount(edited) + 256);
            // The edit runs when the field ends, also when the window closes, as the other text fields do.
            grid.CommitField(MarketCommands.LineKey(line), changed, text, edited, (value, _) =>
            {
                // The command runner writes a problem of the edit to the Console, so the commit returns no error.
                window.Commands.Run(edits => MarketCommands.SetValue(edits, line, field, value));
                return null;
            });
            ImGui.SetItemTooltip(lower ? field.Tip + "\n\n" + LowerLineTip : field.Tip);
        }, ToolbarItems.IconWidth + spacing);

        ImGui.SameLine(0, spacing);
        // A buy-only line with a lower line already has the result of a remove, as a hull line with the multiplier 1.
        var noRemove = MarketPlans.NoRemoveReason(window.Session!.Edits, line);
        if (ToolbarItems.Button("remove", EditorIcons.TrashAlt, noRemove ?? RemoveTip(line, lower, replaces, hull),
                noRemove == null))
        {
            window.Commands.Run(edits => MarketCommands.SetLine(edits, line, null));
        }
    }

    /// <summary>
    /// The result of a line that replaces a lower line, in plain words, with a revert button. The tooltip names the line
    /// that the save writes (AGENTS.md UI rules 9 and 10).
    /// </summary>
    /// <param name="reason">Why the line cannot change, or null when it can.</param>
    private void Override(MarketOverride change, string? reason)
    {
        var spacing = ImGui.GetStyle().ItemInnerSpacing.X;
        PropertyGrid.Field(change.Text, Math.Max(1, ImGui.GetContentRegionAvail().X - ToolbarItems.IconWidth - spacing));
        ImGui.SetItemTooltip(change.Tip);
        ImGui.SameLine(0, spacing);
        if (ToolbarItems.Button("revert", EditorIcons.Undo, reason ?? RevertTip, reason == null))
        {
            window.Commands.Run(edits => MarketCommands.Revert(edits, change.Line));
        }
    }

    /// <summary>The transaction type of a line: a dropdown with the three types, or a read-only field.</summary>
    /// <param name="reason">Why the line cannot change, or null when it can.</param>
    private void Transaction(MarketLine line, string? reason)
    {
        var text = TransactionText(line);
        if (reason != null)
        {
            ReadOnly(text, TransactionTip, reason);
            return;
        }

        // A type without an effect in the games is read-only, and its tooltip tells why (UI rule 4).
        if (MarketPlans.NoEffectReason(window.Session!.Edits, line, MarketLine.TransactionIndex) is { } noEffect)
        {
            PropertyGrid.Field(text);
            ImGui.SetItemTooltip(TransactionTip + "\n\n" + noEffect);
            return;
        }

        ImGui.SetNextItemWidth(-1);
        EditorTheme.PushMenuColors();
        if (ImGui.BeginCombo("##transaction", text))
        {
            foreach (var type in Transactions)
            {
                var selected = type == line.Transaction;
                if (ImGui.Selectable(Name(type), selected) && !selected)
                {
                    window.Commands.Run(edits => MarketCommands.SetTransaction(edits, line, type));
                }
            }

            ImGui.EndCombo();
        }

        EditorTheme.PopMenuColors();
        ImGui.SetItemTooltip(TransactionTip);
    }

    /// <summary>A read-only field with a lock. The tooltip tells what the field holds and why it cannot change.</summary>
    private static void ReadOnly(string text, string tip, string reason)
    {
        var spacing = ImGui.GetStyle().ItemInnerSpacing.X;
        PropertyGrid.Field(text, Math.Max(1, ImGui.GetContentRegionAvail().X - ToolbarItems.IconWidth - spacing));
        ImGui.SetItemTooltip(tip + "\n\n" + reason);
        Lock(spacing);
    }

    /// <summary>The lock after a read-only field. Its tooltip tells why the field cannot change.</summary>
    private static void Lock(float spacing)
    {
        ImGui.SameLine(0, spacing);
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(EditorIcons.Lock.ToString());
    }

    /// <summary>The name of a transaction type in the dropdown.</summary>
    internal static string Name(MarketTransaction type) => type switch
    {
        MarketTransaction.BuyAndSell => "Buys and sells",
        MarketTransaction.BuyOnly => "Only buys",
        MarketTransaction.SellOnly => "Only sells",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>
    /// The text of the transaction type of a line: the name of its type, the value when the game does not know it, or
    /// "Not set" for a line without the value.
    /// </summary>
    internal static string TransactionText(MarketLine line) => line.Transaction is { } type
        ? Name(type)
        : line.Values.Count > MarketLine.TransactionIndex
            ? $"Unknown type {FieldEdit.FormatValue(line.Values[MarketLine.TransactionIndex])}"
            : NotSet;

    /// <summary>
    /// "Add good" of the market of a base: the list picker of the goods that the base does not buy or sell yet (see
    /// <see cref="GoodsToAdd"/>). The good of the last pick gets a line with the values of a new line of its category
    /// when the picker closes. Esc adds nothing.
    /// </summary>
    /// <param name="lines">The market lines of the base over all market files, in load order.</param>
    private void AddGood(EditorSession session, string baseNickname, IReadOnlyList<MarketLine> lines)
    {
        var list = session.Edits.Lists.List("good");
        ImGui.BeginDisabled(!session.CanEdit || list == null);
        var open = ImGui.Button($"{EditorIcons.Plus}  Add good##add-good");
        ImGui.EndDisabled();
        ImGui.SetItemTooltip(session.NoEditReason ?? AddGoodTip);
        var picked = goodPicker.Draw("##good-picker", open, "",
            () => GoodsToAdd(list, lines).Select(e => (e, GoodLabel(session.Edits, session.SectionName, e.Value))).ToList(),
            false, ObjectKinds.Good);
        if (picked != null)
        {
            pendingGood = picked;
        }

        if (!goodPicker.IsOpen && pendingGood is { Length: > 0 } good)
        {
            pendingGood = null;
            var values = MarketPlans.DefaultValues(MarketPlans.Category(session.Edits, good));
            window.Commands.Run(edits => MarketCommands.AddToBase(edits, good, baseNickname, values));
        }
    }

    /// <summary>
    /// "Add to base" of the Markets section of a good: a list of the bases of the data list (milestone M21). So a base
    /// that the active mod adds and did not save is in it. The list leaves out each base that already buys or sells the
    /// good (see <see cref="BasesToAdd"/>). The chosen base gets a line that sells the good. When each base buys or
    /// sells the good, the list is not available, and its tooltip tells why.
    /// </summary>
    /// <param name="key">The key of the section (see <see cref="Draw"/>).</param>
    /// <param name="lines">The market lines of the good over all market files, in load order.</param>
    private void AddToBase(EditorSession session, string good, string key, IReadOnlyList<MarketLine> lines)
    {
        var list = session.Edits.Lists.List("base");
        baseChoices.Update(key, list, good, lines,
            b => b.Section != null && session.SectionName(b.Section) is { Length: > 0 } name ? name : b.Value);
        var rows = baseChoices.Rows(key);
        var none = list is { Entries.Count: > 0 } && rows.Entries.Count == 0;

        ImGui.SetNextItemWidth(-1);
        ImGui.BeginDisabled(!session.CanEdit || list == null || none);
        EditorTheme.PushMenuColors();
        if (ImGui.BeginCombo("##add-base", "Choose a base...", ImGuiComboFlags.HeightLargest))
        {
            if (rows.Draw(_ => false) is { } chosen)
            {
                ImGui.CloseCurrentPopup();
                var values = MarketPlans.DefaultValues(MarketPlans.Category(session.Edits, good));
                window.Commands.Run(edits => MarketCommands.AddToBase(edits, good, chosen.Item, values));
            }

            ImGui.EndCombo();
        }

        EditorTheme.PopMenuColors();
        ImGui.EndDisabled();
        ImGui.SetItemTooltip(session.NoEditReason ?? (none ? NoBaseToAddTip : AddToBaseTip));
    }

    /// <summary>
    /// The rows of the "Add to base" lists of one page (see <see cref="BasesToAdd"/>), with one list for each Markets
    /// section. A ship page has a Markets section for each of its ship packages, so each section keeps its own rows. The
    /// rows of a section renew when the list of the bases or the good changes. They also renew when the bases that buy
    /// or sell the good change. So the list follows each new line and each removed line of the good, also after an undo
    /// or a redo.
    /// </summary>
    internal sealed class BaseChoices
    {
        private readonly Dictionary<string, Section> sections = new(StringComparer.Ordinal);

        /// <summary>The rows of the list of a section, sorted by name. A section without an update has no rows.</summary>
        /// <param name="key">The key of the section (see <see cref="Draw"/>).</param>
        public FilterList<string> Rows(string key) => Of(key).Rows;

        /// <summary>Renews the rows of a section when the list, the good or the bases that buy or sell the good
        /// changed.</summary>
        /// <param name="key">The key of the section (see <see cref="Draw"/>).</param>
        /// <param name="bases">The list of the bases, or null.</param>
        /// <param name="good">The nickname of the good.</param>
        /// <param name="lines">The market lines of the good over all market files, in load order.</param>
        /// <param name="name">The name of a base in its row: its name, or its nickname when it has no name.</param>
        /// <returns>True when the rows renewed.</returns>
        public bool Update(string key, ListView? bases, string good, IReadOnlyList<MarketLine> lines,
            Func<ListEntry, string> name)
        {
            var section = Of(key);
            var withLine = MarketPlans.BasesWithLine(lines);
            if (section.Good != null && ReferenceEquals(bases, section.List) &&
                string.Equals(good, section.Good, StringComparison.OrdinalIgnoreCase) &&
                withLine.SetEquals(section.WithLine))
            {
                return false;
            }

            (section.List, section.Good, section.WithLine) = (bases, good, withLine);
            section.Rows.Entries = FilterList<string>.Sorted(BasesToAdd(bases, lines)
                .Select(b => new FilterEntry<string>(b.Value, name(b), b.Value, EditorIcons.Building)));
            return true;
        }

        /// <summary>The rows of a section and the data that they come from. A new key gets a section without rows.</summary>
        private Section Of(string key)
        {
            if (!sections.TryGetValue(key, out var section))
            {
                sections[key] = section = new Section();
            }

            return section;
        }

        /// <summary>The rows of the list of one section, and the data that they come from.</summary>
        private sealed class Section
        {
            public ListView? List { get; set; }

            public string? Good { get; set; }

            public IReadOnlySet<string> WithLine { get; set; } = new HashSet<string>();

            public FilterList<string> Rows { get; } = new();
        }
    }
}
