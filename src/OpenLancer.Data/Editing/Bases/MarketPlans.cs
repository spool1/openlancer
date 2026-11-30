using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using LibreLancer.Data.Ini;
using OpenLancer.Data.Editing.Commands;
using OpenLancer.Data.Editing.Scene;
using OpenLancer.Data.Export;
using OpenLancer.Data.IO;
using OpenLancer.Data.Missions.Editing;

namespace OpenLancer.Data.Editing.Bases;

/// <summary>A value of a market line that has its own field in the "Markets" section of a good.</summary>
/// <param name="Index">The place of the value in <see cref="MarketLine.Values"/>.</param>
/// <param name="Name">The name of the field.</param>
/// <param name="Whole">True when the engine reads the value as a whole number.</param>
/// <param name="Tip">What the value does in the game, for the tooltip of the field.</param>
public sealed record MarketValue(int Index, string Name, bool Whole, string Tip);

/// <summary>
/// One good of a market change (section E.2 of the bases design). A value that is null keeps the value of the line
/// that the base has for the good. A new line gets the value of a new line (see <see cref="MarketPlans.DefaultValues"/>).
/// </summary>
/// <param name="Good">The nickname of the good.</param>
public sealed record MarketRow(string Good)
{
    /// <summary>What the base does with the good. A buy-only row without stock values gets the stock 0 and 0, as the
    /// retail lines have.</summary>
    public MarketTransaction? Transaction { get; init; }

    /// <summary>The price of the good at the base is the price of the good times this value.</summary>
    public float? PriceMultiplier { get; init; }

    /// <summary>The smallest stock of the good at the base.</summary>
    public int? MinStock { get; init; }

    /// <summary>The largest stock of the good at the base.</summary>
    public int? MaxStock { get; init; }

    /// <summary>The rank that the player needs to buy the good at the base.</summary>
    public int? Rank { get; init; }

    /// <summary>The reputation with the faction of the base that the player needs, from -1 to 1.</summary>
    public float? Reputation { get; init; }
}

/// <summary>A factor for the price multiplier of the copied and named goods of a market change.</summary>
/// <param name="Factor">The factor, above 0.</param>
/// <param name="Category">The goods category that the factor applies to, for example <c>commodity</c>, or null for each
/// good.</param>
public sealed record MarketPriceScale(float Factor, string? Category = null);

/// <summary>
/// A line of the active mod that replaces the market line of a lower layer: the base data or a mod that loads before the
/// active mod. The games keep the last line of a good at a base.
/// </summary>
/// <param name="Line">The line of the active mod.</param>
/// <param name="Lower">The line of the lower layer that it replaces.</param>
/// <param name="Removed">True when the line is the buy-only form: the base stops the sale of the good and only buys
/// it. A line of a hull good is a price line, so it is never a remove.</param>
/// <param name="Text">The result in plain words, for example "Removed: the base only buys it". For a line of a hull
/// good, the text gives the price of the ship.</param>
/// <param name="Tip">The line that the save writes, and why it replaces the lower line.</param>
public sealed record MarketOverride(MarketLine Line, MarketLine Lower, bool Removed, string Text, string Tip);

/// <summary>The plan of a market change of one base (see <see cref="MarketPlans.Set"/>).</summary>
/// <remarks>A plan reads W when it is made. Its command runs only while W is as the plan read it, so make the plan and
/// run it at once.</remarks>
public sealed class MarketPlan : EditPlan
{
    internal MarketPlan(string label) : base(label)
    {
    }

    /// <summary>The part of the request that the refusal names, for example <c>goods[2].good</c>, or null.</summary>
    public string? RefusedPart { get; private set; }

    /// <summary>The commands of the plan in their order, without the test of <see cref="EditSession.Snapshot"/>. The plan
    /// of a new base runs them in its own edit.</summary>
    internal IReadOnlyList<EditCommand> Steps { get; set; } = [];

    /// <summary>Gives the plan a refusal, so it cannot run.</summary>
    internal MarketPlan Refuse(string path, string message, string? detail = null, string? part = null,
        SectionRef? target = null)
    {
        Command = null;
        Refusals = [Diagnostic.Error(path, message) with { Target = target, Rule = detail }];
        RefusedPart = part;
        return this;
    }
}

/// <summary>
/// The edits of the <c>marketgood</c> lines of the bases (section C.5 of the bases design). The agent tools, the base
/// plans and the "Markets" section of the Inspector use them.
/// </summary>
/// <remarks>
/// <para>Retail fact: the games keep the last line of a good at a base, in the order of the market files of
/// <c>[Data]</c>. The OpenLancer engine does the same (fork commit OL-0080). So the active mod changes a line of a lower
/// layer with a later line: a line in a <c>[BaseGood]</c> of the active mod in the market file of the lower line. The
/// merge puts the sections of the active mod after the sections of the lower layers. A remove of a lower line writes the
/// buy-only form: the minimum stock 0, the maximum stock 0 and the transaction type 1.</para>
/// <para>A line of the active mod changes in its place. A remove of a line of the active mod deletes it, and a section
/// without lines goes. When the line replaces a lower line, the remove writes the buy-only form instead.</para>
/// <para>A line of a hull good sets only the price of its ship at the base (fork commit OL-0080). No dealer sells a hull
/// good, so the line is a price line and not a sale. A remove of a lower line of a hull good writes the price
/// multiplier 1 in the form of a new hull line (see <see cref="DefaultValues"/>). A remove of a line that replaces a
/// lower line does the same. The ship then costs the price of the hull good in <c>goods.ini</c>, as without a line. The
/// transaction type 1 keeps that line out of the form that the games skip.</para>
/// <para>The games skip a line in which each value after the good has its default value (fork commit OL-0081, see
/// <see cref="BaseMarkets.IsSkipped"/>). The edits read such a line as no line, and they refuse to write one.</para>
/// </remarks>
public static class MarketPlans
{
    private const string MarketGood = "marketgood";
    private const string BaseGood = "BaseGood";

    /// <summary>The buy-only form in the words of the fields of the "Markets" section.</summary>
    public const string BuyOnlyText = "The buy-only form (no stock and \"Buys or sells\" set to \"Only buys\")";

    /// <summary>The values of a line that have a field, in the order of the line. The transaction type has its
    /// dropdown (see <see cref="SetTransaction"/>), and the engine does not read the values after the price
    /// multiplier.</summary>
    public static readonly IReadOnlyList<MarketValue> Fields =
    [
        new(MarketLine.RankIndex, "Rank", true, "The rank that the player needs to buy the good at the base."),
        new(MarketLine.ReputationIndex, "Reputation", false,
            "The reputation with the faction of the base that the player needs to buy the good at the base, from -1 " +
            "to 1."),
        new(MarketLine.MinimumIndex, "Minimum stock", true,
            "The smallest stock of the good at the base. The engine sells a ship only when the minimum stock or the " +
            "maximum stock is not 0."),
        new(MarketLine.MaximumIndex, "Maximum stock", true,
            "The largest stock of the good at the base. The engine sells a ship only when the minimum stock or the " +
            "maximum stock is not 0. It sells another good only when the maximum stock is more than 0."),
        new(MarketLine.PriceIndex, "Price multiplier", false,
            "The price of the good at the base is the price of the good times this value. For example, 2 doubles " +
            "the price."),
    ];

    /// <summary>
    /// The values of a new line after the good: rank, reputation, minimum, maximum, transaction type and price
    /// multiplier. The base buys and sells the good. A ship package gets the form of the retail ship lines, which sell
    /// one ship. The engine sells a ship only when the minimum or the maximum is not 0. A hull good gets the stock 0
    /// and 0 and the type 1, because no dealer sells it. Its line sets only the price of its ship.
    /// </summary>
    public static string DefaultValues(string? category) =>
        Is(category, BaseMarkets.Ship) ? "0, -1, 1, 1, 0, 1, 1"
        : Is(category, BaseMarkets.Hull) ? "0, -1, 0, 0, 1, 1"
        : "0, -1, 10, 10, 0, 1";

    /// <summary>
    /// Why a value of a line has no effect in the games, or null when it has an effect (see
    /// <see cref="NoEffectReason(EditSession, MarketLine, int)"/>). The "Markets" section shows such a field
    /// read-only.
    /// </summary>
    public static string? NoEffectReason(EditSession session, MarketLine line, MarketValue field) =>
        NoEffectReason(session, line, field.Index);

    /// <summary>
    /// Why the value at a place of <see cref="MarketLine.Values"/> has no effect in the games, or null when it has an
    /// effect. The price multiplier of a line of a ship package has no effect, because the price of a ship at a base
    /// comes from the market line of its hull good (fork commit OL-0080). On a line of a hull good, only the price
    /// multiplier has an effect, because no dealer sells a hull good.
    /// </summary>
    public static string? NoEffectReason(EditSession session, MarketLine line, int index)
    {
        var category = Category(session, Good(line));
        if (Is(category, BaseMarkets.Ship))
            return index == MarketLine.PriceIndex ? ShipPriceText(session, Good(line)) : null;
        return Is(category, BaseMarkets.Hull) && index != MarketLine.PriceIndex ? HullValueText : null;
    }

    /// <summary>The text of the field of a value of a line, or an empty text when the line does not have the
    /// value.</summary>
    public static string FieldText(MarketLine line, MarketValue field) =>
        field.Index < line.Values.Count ? RetailText.Of(line.Values[field.Index]) : "";

    /// <summary>The category of a good, for example <c>equipment</c> or <c>ship</c>, or null. The base checks read the
    /// same category (see <see cref="BaseMarkets.CategoryOf(EditSession, string)"/>). The session keeps the category of
    /// each good for the current state of W, so a list of the goods of many bases reads each good one time.</summary>
    public static string? Category(EditSession session, string good) => session.BaseCheckState.Category(good.Trim());

    /// <summary>
    /// True when an edit can change a market line. A line of the active mod changes in its place. A line of a lower
    /// layer changes through a later line of the active mod in the same market file. Both need a session and a market
    /// file that take edits.
    /// </summary>
    public static bool CanChange(EditSession session, MarketLine line) => NoChangeReason(session, line) == null;

    /// <summary>Why an edit cannot change a market line, or null when it can (see <see cref="CanChange"/>).</summary>
    public static string? NoChangeReason(EditSession session, MarketLine line)
    {
        if (session.ReadOnlyReason is { } locked)
            return locked;
        if (session.Get(line.Section) is not { } view)
            return $"The data of the open profile has no market file with the line of {line.Base}.";
        if (view.IsNew)
            return view.ReadOnlyReason;
        return session.OpenDocument(line.Section.Path) is { ReadOnlyReason: { } reason }
            ? $"{SceneSections.FileName(line.Section.Path)}: {reason}"
            : null;
    }

    /// <summary>
    /// The line of the active mod that replaces a lower line of the same good at the base, with the result in plain
    /// words, or null. A line is such a line when it is the last line of its good at the base, the active mod adds its
    /// section, and a lower layer has a line of the good at the base. A line that the games skip does not count. The
    /// result of a line of a hull good is the price of its ship.
    /// </summary>
    public static MarketOverride? Override(EditSession session, MarketLine line)
    {
        var lines = session.Items.BaseMarketLines(line.Base)
            .Where(l => Is(Good(l), Good(line)) && !BaseMarkets.IsSkipped(l.Values)).ToList();
        if (lines.Count == 0 || !Same(lines[^1], line) || !Own(session, line) ||
            lines.LastOrDefault(l => !Own(session, l)) is not { } lower)
            return null;
        var (origin, mod) = session.Origin(lower.Section, MarketGood);
        var layer = origin == ValueOrigin.Base ? "the game" : $"the mod {mod}";
        var hull = IsHull(session, Good(line));
        var removed = !hull && BaseMarkets.IsBuyOnly(line.Values);
        var price = PriceOf(line.Values);
        var text = hull
            ? price == 1
                ? $"Changed: the ship costs the hull price here, not the price of the line of {layer}"
                : $"Changed: the ship costs {RetailText.Float(price)} times the hull price here, not the price of the " +
                  $"line of {layer}"
            : removed
                ? "Removed: the base only buys it"
                : $"Changed: the base uses this line, not the line of {layer}";
        var tip = $"The save writes the line 'marketgood = {Text(line.Values)}' in a [BaseGood] of {line.Base} in " +
                  $"{SceneSections.FileName(line.Section.Path)}. It replaces the line 'marketgood = {Text(lower.Values)}' " +
                  $"of {layer}. The games keep the last line of a good at a base." +
                  (removed ? $" {BuyOnlyText} stops the sale of the good." : "") +
                  (hull ? $" {HullPriceText(Good(line))}" : "") +
                  (hull && price == 1 ? $" {HullDefaultText}" : "");
        return new MarketOverride(line, lower, removed, text, tip);
    }

    /// <summary>
    /// The edit that sets one value of a line from the text of its field. The other values stay in their places. A line
    /// of the active mod changes. A line of a lower layer gets a later line of the active mod with the new value.
    /// </summary>
    /// <exception cref="InvalidOperationException">The text is not a number of the kind that the engine reads for the
    /// value, or the line cannot change (see <see cref="NoChangeReason"/>).</exception>
    public static EditCommand SetValue(EditSession session, MarketLine line, MarketValue field, string text)
    {
        var value = text.Trim();
        var valid = field.Whole
            ? int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
            : float.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) && float.IsFinite(number);
        if (!valid)
            throw new InvalidOperationException(field.Whole
                ? $"{field.Name} must be a whole number, for example 3."
                : $"{field.Name} must be a number, for example 1.5.");
        return WithValue(session, line, field.Index, value, $"Set {field.Name}");
    }

    /// <summary>The edit that sets the transaction type of a line. The other values stay in their places (see
    /// <see cref="SetValue"/>).</summary>
    /// <exception cref="InvalidOperationException">The line cannot change.</exception>
    public static EditCommand SetTransaction(EditSession session, MarketLine line, MarketTransaction type) =>
        WithValue(session, line, MarketLine.TransactionIndex, ((int)type).ToString(CultureInfo.InvariantCulture),
            "Set transaction type");

    /// <summary>
    /// The edit that sets the values of a line after the good, or removes the line when <paramref name="values"/> is
    /// null. A line of the active mod changes or goes, and a section without lines goes. A line of a lower layer gets a
    /// later line of the active mod. A remove of a lower line, also of a line that replaces a lower line, writes the
    /// buy-only form with the old price multiplier. For a hull good, it writes the price multiplier 1 (see
    /// <see cref="MarketPlans"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The line cannot change.</exception>
    public static EditCommand SetLine(EditSession session, MarketLine line, string? values)
    {
        var draft = Draft.For(session, line);
        if (values == null)
            draft.Remove(line);
        else
            draft.Set(line, [.. Split(values)]);
        return draft.Command(values == null ? $"Remove {Good(line)} at {line.Base}" : $"Set {Good(line)} at {line.Base}");
    }

    /// <summary>
    /// Why a remove of a line changes nothing, or null when it changes the market. A remove of a line with a lower line
    /// writes the buy-only form (see <see cref="SetLine"/>). So a buy-only line with a lower line already has the result
    /// of a remove: a buy-only line of a lower layer, or a buy-only line of the active mod that replaces a lower line. A
    /// line of a hull good with a lower line and the price multiplier 1 already gives the price of a remove.
    /// </summary>
    public static string? NoRemoveReason(EditSession session, MarketLine line)
    {
        var hull = IsHull(session, Good(line));
        if (!(hull ? PriceOf(line.Values) == 1 : BaseMarkets.IsBuyOnly(line.Values)) ||
            !session.Items.BaseMarketLines(line.Base).Any(l =>
                Is(Good(l), Good(line)) && !Own(session, l) && !BaseMarkets.IsSkipped(l.Values)))
            return null;
        var text = hull
            ? $"The line already gives the ship the price of the hull good in goods.ini at {line.Base}. A remove does " +
              "not change the price."
            : $"The line already stops the sale of the good. {line.Base} only buys it.";
        return Own(session, line)
            ? text + " Revert removes the line of the active mod, and the line of the lower layer counts again."
            : text;
    }

    /// <summary>
    /// The edit that removes each line of the active mod of the good of a line at its base, so the line of the lower
    /// layer counts again (see <see cref="Override"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">The line does not replace a lower line, or it cannot
    /// change.</exception>
    public static EditCommand Revert(EditSession session, MarketLine line)
    {
        if (Override(session, line) is null)
            throw new InvalidOperationException(
                $"The line of {Good(line)} at {line.Base} does not replace a line of a lower layer.");
        var draft = Draft.For(session, line);
        draft.Revert(Good(line));
        return draft.Command($"Revert {Good(line)} at {line.Base}");
    }

    /// <summary>
    /// The edit that makes a base sell a good. The line goes into a <c>[BaseGood]</c> of that base that the active mod
    /// adds. Without one, a new section goes into the market file in which the base sells goods of the same category,
    /// else into the first market file of the base, else into the first market file.
    /// </summary>
    /// <param name="values">The values after the good (see <see cref="DefaultValues"/>).</param>
    /// <remarks>A line of the active mod that the games skip changes to the new line.</remarks>
    /// <exception cref="InvalidOperationException">The base already buys or sells the good (see
    /// <see cref="BasesWithLine"/>), the edit view has no market file, or the games skip the new line.</exception>
    public static EditCommand AddToBase(EditSession session, string good, string baseNickname, string values)
    {
        if (BasesWithLine(session.MarketLines(good)).Contains(baseNickname.Trim()))
            throw new InvalidOperationException($"The base {baseNickname.Trim()} already buys or sells {good}.");
        var draft = new Draft(session, baseNickname);
        draft.SetGood(good, [.. Split(values)], null);
        return draft.Command($"Sell {good} at {baseNickname}");
    }

    /// <summary>
    /// The last line of each base in the market lines of one good, in the order of the lines. The games keep the last
    /// line of a good at a base, so the "Markets" section of the good shows only that line. A line that the games skip
    /// does not count (see <see cref="BaseMarkets.IsSkipped"/>). The nicknames compare without letter case.
    /// </summary>
    /// <param name="lines">The market lines of one good over all market files, in load order (see
    /// <see cref="EditSession.MarketLines"/>).</param>
    public static IReadOnlyList<MarketLine> LastLines(IEnumerable<MarketLine> lines) =>
        BaseMarkets.KeptLines(lines, l => l.Base.Trim(), l => l.Values);

    /// <summary>
    /// The bases that buy or sell a good: the base of each last line (see <see cref="LastLines"/>). Each such base has a
    /// row in the "Markets" section of the good. <see cref="AddToBase"/> refuses these bases, and the "Add to base" list
    /// of that section leaves them out. Both use this rule. So a pick of the list never fails because the base already
    /// buys or sells the good. The nicknames compare without letter case.
    /// </summary>
    /// <param name="lines">The market lines of one good over all market files (see
    /// <see cref="EditSession.MarketLines"/>).</param>
    public static IReadOnlySet<string> BasesWithLine(IEnumerable<MarketLine> lines) =>
        LastLines(lines).Select(l => l.Base.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Plans a market change of a base as one entry of the edit history "Set market of &lt;base&gt;" (section C.5 of
    /// the bases design).
    /// </summary>
    /// <remarks>
    /// <list type="number">
    /// <item><paramref name="copyFrom"/> copies the last line of each good of that base first. A copied line goes into
    /// the market file of the line that it copies.</item>
    /// <item>Each row sets the line of its good. A row keeps the values that it does not give from the line of the base,
    /// or from the copied line.</item>
    /// <item><paramref name="replace"/> removes each good of the base that the copy and the rows do not give.</item>
    /// <item><paramref name="priceScale"/> multiplies the price multiplier of each copied and named good, but not of a
    /// ship package. A line of a ship package does not change the price of the ship (see
    /// <see cref="NoEffectReason"/>). A row that gives the price multiplier of a ship package gets a warning. A factor
    /// without a copy and without rows has no good to change, so the plan refuses it. A copy of the market of the base
    /// itself scales the prices of the base.</item>
    /// </list>
    /// </remarks>
    /// <param name="baseNickname">The base. It must be a base of W.</param>
    /// <param name="rows">The goods to set.</param>
    /// <param name="remove">The goods that the base stops selling.</param>
    /// <param name="copyFrom">The base whose market lines the base copies first, or null.</param>
    /// <param name="replace">True to remove each good that the copy and the rows do not give.</param>
    /// <param name="priceScale">The factor for the price multipliers, or null.</param>
    public static MarketPlan Set(EditSession session, string baseNickname, IReadOnlyList<MarketRow> rows,
        IReadOnlyList<string> remove, string? copyFrom = null, bool replace = false, MarketPriceScale? priceScale = null)
    {
        var name = baseNickname.Trim();
        var plan = new MarketPlan($"Set market of {name}");
        if (session.Base(name) is not { } view)
            return plan.Refuse("", $"No [Base] of universe.ini has the nickname {name}. Get the bases from list_bases.",
                MissionErrors.ItemNotFound, "base");
        return Plan(session, plan, view.Nickname, rows, remove, copyFrom, replace, priceScale);
    }

    /// <summary>
    /// Plans the market lines of a base for <see cref="Set"/> and the market copy of a new base.
    /// The base need not be in W yet: the plan of a new base runs the market commands in the same edit as the new
    /// <c>[Base]</c>.
    /// </summary>
    /// <returns>The plan. Its command is null when it refuses or when the market does not change.</returns>
    internal static MarketPlan Plan(EditSession session, MarketPlan plan, string baseNickname,
        IReadOnlyList<MarketRow> rows, IReadOnlyList<string> remove, string? copyFrom, bool replace,
        MarketPriceScale? priceScale)
    {
        if (session.ReadOnlyReason is { } locked)
            return plan.Refuse("", locked);
        if (priceScale is { Factor: <= 0 or float.NaN or float.PositiveInfinity })
            return plan.Refuse("", "The price factor must be a number above 0.", MissionErrors.FieldValue,
                "price_scale.factor");
        // The factor applies to the copied goods and the goods of the rows. Without them, it has no good to change.
        if (priceScale != null && copyFrom == null && rows.Count == 0)
            return plan.Refuse("", "The price factor changes only the copied goods and the goods of the rows. This " +
                                   $"request gives neither. To scale the prices of {baseNickname}, set copy_from to " +
                                   $"{baseNickname}.", MissionErrors.FieldValue, "price_scale");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rows.Count; i++)
        {
            var good = rows[i].Good.Trim();
            if (RowProblem(session, rows[i]) is { } problem)
                return plan.Refuse("", problem.Message, problem.Detail, $"goods[{i}].{problem.Part}");
            if (!seen.Add(good))
                return plan.Refuse("", $"The good {good} is in more than one row. Give each good one row.",
                    RepeatedGood, $"goods[{i}].good");
        }
        for (var i = 0; i < remove.Count; i++)
        {
            if (!seen.Add(remove[i].Trim()))
                return plan.Refuse("", $"The good {remove[i].Trim()} is in a row and in the goods to remove. Give it " +
                                       "only one place.", RepeatedGood, $"remove[{i}]");
        }

        var draft = new Draft(session, baseNickname);
        // A copied line goes into the market file of the line that it copies. A row of a copied good starts from the
        // copied values.
        var copies = new Dictionary<string, (string File, IReadOnlyList<string> Values)>(StringComparer.OrdinalIgnoreCase);
        if (copyFrom != null)
        {
            var source = copyFrom.Trim();
            if (session.Base(source) is not { } sourceView)
                return plan.Refuse("", $"No [Base] of universe.ini has the nickname {source}. Get the bases from " +
                                       "list_bases.", MissionErrors.ItemNotFound, "copy_from");
            var removed = remove.Select(g => g.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var row in BaseMarkets.KeptLines(sourceView.Market, r => r.Good, r => r.Line.Values)
                         .Where(r => !removed.Contains(r.Good)))
                copies[row.Good] = (row.Line.Section.Path, Texts(row.Line.Values));
        }
        var rowGoods = rows.Select(r => r.Good.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var named = copies.Where(c => !rowGoods.Contains(c.Key))
            .Select(c => (Row: new MarketRow(c.Key), File: (string?)c.Value.File, Values: (IReadOnlyList<string>?)c.Value.Values))
            .ToList();
        foreach (var row in rows.Select(r => r with { Good = r.Good.Trim() }))
            named.Add(copies.TryGetValue(row.Good, out var copy) ? (row, copy.File, copy.Values) : (row, null, null));
        var given = named.Select(n => n.Row.Good).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var places = rows.Select((r, i) => (Good: r.Good.Trim(), Index: i))
            .ToDictionary(r => r.Good, r => r.Index, StringComparer.OrdinalIgnoreCase);
        if (priceScale?.Category is { } scaled && Is(scaled.Trim(), BaseMarkets.Ship))
            plan.Warnings = [.. plan.Warnings, Diagnostic.Warning("", ShipFactorText)];
        try
        {
            foreach (var (row, file, copied) in named)
            {
                var category = Category(session, row.Good);
                var ship = Is(category, BaseMarkets.Ship);
                if (ship && row.PriceMultiplier != null)
                    plan.Warnings = [.. plan.Warnings, Diagnostic.Warning("", ShipPriceText(session, row.Good))];
                IReadOnlyList<string>? current = copied;
                if (current == null && draft.Last(row.Good) is { } line)
                    current = Texts(line.Values);
                var values = Values(row, current, category);
                if (priceScale != null && !ship && (priceScale.Category == null ||
                                                    Is(priceScale.Category.Trim(), category ?? "")))
                    values[MarketLine.PriceIndex - 1] = RetailText.Float(Number(values[MarketLine.PriceIndex - 1]) *
                                                                         priceScale.Factor);
                if (IsSkipped(row.Good, values))
                    return plan.Refuse("", SkippedText(baseNickname, row.Good, values), MissionErrors.FieldValue,
                        places.TryGetValue(row.Good, out var place) ? $"goods[{place}]" : "price_scale.factor");
                if ((row.Rank != null || row.Reputation != null) && IsBuyOnly(row.Good, values) &&
                    !Is(category, BaseMarkets.Hull))
                    plan.Warnings = [.. plan.Warnings, Diagnostic.Warning("", BuyOnlyRankText(baseNickname, row.Good))];
                draft.SetGood(row.Good, values, file);
            }
            foreach (var good in remove.Select(g => g.Trim()))
            {
                if (draft.Last(good) is null)
                    plan.Warnings = [.. plan.Warnings, Diagnostic.Warning("", $"{baseNickname} does not sell or buy {good}.")];
                else
                    draft.RemoveGood(good);
            }
            if (replace)
            {
                foreach (var good in draft.Goods().Where(g => !given.Contains(g)).ToList())
                    draft.RemoveGood(good);
            }
            // A market file that takes no edits refuses when the draft makes its commands.
            draft.Fill(plan);
        }
        catch (InvalidOperationException e)
        {
            return plan.Refuse("", e.Message);
        }
        return plan;
    }

    /// <summary>Why a row is not valid: the text, the detail code and the part of the row, or null.</summary>
    private static (string Message, string Detail, string Part)? RowProblem(EditSession session, MarketRow row)
    {
        var good = row.Good.Trim();
        if (good.Length == 0)
            return ("The row needs a good.", MissionErrors.FieldValue, "good");
        if (session.Find(ItemFileKind.Goods, good) is null)
            return ($"No [Good] of the goods files has the nickname {good}. Get the goods from list_values with the " +
                    "list good.", MissionErrors.ItemNotFound, "good");
        if (row.Reputation is { } rep && (!float.IsFinite(rep) || rep < -1 || rep > 1))
            return ("The reputation must be a number from -1 to 1.", MissionErrors.FieldValue, "reputation");
        if (row.PriceMultiplier is { } price && (!float.IsFinite(price) || price < 0))
            return ("The price multiplier must be a number of 0 or more.", MissionErrors.FieldValue, "price_multiplier");
        if (row.MinStock < 0 || row.MaxStock < 0)
            return ("A stock value must be 0 or more.", MissionErrors.FieldValue,
                row.MinStock < 0 ? "min_stock" : "max_stock");
        return null;
    }

    /// <summary>
    /// The values of a line after the good for a row: the values of the current line, else the values of a new line
    /// (see <see cref="DefaultValues"/>), with the values of the row. A buy-only row without stock values gets the
    /// stock 0 and 0. A sale row without stock values on a line in the buy-only form gets the stock of a new line, so
    /// the dealer has a stock to sell.
    /// </summary>
    private static List<string> Values(MarketRow row, IReadOnlyList<string>? current, string? category)
    {
        var defaults = Split(DefaultValues(row.Transaction == MarketTransaction.BuyOnly ? null : category));
        var values = current?.Skip(1).ToList() ?? [.. defaults];
        for (var place = values.Count; place < MarketLine.PriceIndex; place++)
            values.Add(defaults[place]);
        var wasBuyOnly = IsBuyOnly(row.Good, values);
        static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
        if (row.Rank is { } rank)
            values[MarketLine.RankIndex - 1] = Whole(rank);
        if (row.Reputation is { } rep)
            values[MarketLine.ReputationIndex - 1] = RetailText.Float(rep);
        if (row.MinStock is { } min)
            values[MarketLine.MinimumIndex - 1] = Whole(min);
        if (row.MaxStock is { } max)
            values[MarketLine.MaximumIndex - 1] = Whole(max);
        if (row.Transaction is { } type)
        {
            values[MarketLine.TransactionIndex - 1] = Whole((int)type);
            var noStock = row.MinStock == null && row.MaxStock == null;
            if (type == MarketTransaction.BuyOnly && noStock)
                values[MarketLine.MinimumIndex - 1] = values[MarketLine.MaximumIndex - 1] = "0";
            else if (type != MarketTransaction.BuyOnly && noStock && wasBuyOnly)
            {
                values[MarketLine.MinimumIndex - 1] = defaults[MarketLine.MinimumIndex - 1];
                values[MarketLine.MaximumIndex - 1] = defaults[MarketLine.MaximumIndex - 1];
            }
        }
        if (row.PriceMultiplier is { } price)
            values[MarketLine.PriceIndex - 1] = RetailText.Float(price);
        return values;
    }

    /// <summary>
    /// The edit that sets value <paramref name="index"/> of <see cref="MarketLine.Values"/>. The engine ignores a line
    /// without the price multiplier. So a line that ends before it also gets the values of a new line in the missing
    /// places (see <see cref="DefaultValues"/>), and each value keeps its place. For example, a price multiplier on a
    /// line without the transaction type also writes the type 0: the base buys and sells the good.
    /// </summary>
    private static EditCommand WithValue(EditSession session, MarketLine line, int index, string value, string label)
    {
        var draft = Draft.For(session, line);
        // A lower line that a later line of the active mod replaces changes through that later line, with its values.
        var current = Own(session, line) ? line : draft.Last(Good(line)) ?? line;
        var values = Texts(current.Values);
        var defaults = Split(DefaultValues(Category(session, values[0])));
        for (var place = values.Count; place <= MarketLine.PriceIndex; place++)
            values.Add(defaults[place - 1]);
        values[index] = value;
        draft.Set(line, values.Skip(1).ToList());
        return draft.Command(label);
    }

    /// <summary>The value texts of a line, the good first.</summary>
    private static List<string> Texts(IReadOnlyList<ValueBase> values) => values.Select(RetailText.Of).ToList();

    /// <summary>The text of a line after its key.</summary>
    private static string Text(IReadOnlyList<ValueBase> values) => string.Join(", ", values.Select(RetailText.Of));

    private static string[] Split(string values) =>
        values.Trim().Length == 0 ? [] : values.Split(',').Select(v => v.Trim()).ToArray();

    private static float Number(string text) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 1;

    private static string Good(MarketLine line) => line.Values[0].ToString().Trim();

    private static bool Own(EditSession session, MarketLine line) => session.Get(line.Section) is { IsNew: true };

    /// <summary>True when two market lines are the same line of the same section. The values do not count.</summary>
    private static bool Same(MarketLine a, MarketLine b) => a.Section.Equals(b.Section) && a.Line == b.Line;

    private static bool Is(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a hull good (see <see cref="BaseMarkets.Hull"/>).</summary>
    private static bool IsHull(EditSession session, string good) => Is(Category(session, good), BaseMarkets.Hull);

    /// <summary>The price multiplier of a line. A line without it, or with a value that is no number, has the default
    /// value 1.</summary>
    private static float PriceOf(IReadOnlyList<ValueBase> values) =>
        values.Count > MarketLine.PriceIndex && values[MarketLine.PriceIndex].TryToSingle(out var price) ? price : 1;

    /// <summary>The text of a line after its key, from the good and the values after it.</summary>
    private static string LineText(string good, IReadOnlyList<string> values) =>
        values.Count == 0 ? good : $"{good}, {string.Join(", ", values)}";

    /// <summary>The values of a line text, as the index reads them: the good as a string, numbers as numbers.</summary>
    private static List<ValueBase> ParseLine(string text) => Split(text).Select(ValueOf).ToList();

    private static ValueBase ValueOf(string text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole)
            ? new Int32Value(whole)
            : float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? new SingleValue(number, null)
                : new StringValue(text);

    /// <summary>True when the games skip the line of a good with the values after it (see
    /// <see cref="BaseMarkets.IsSkipped"/>).</summary>
    private static bool IsSkipped(string good, IReadOnlyList<string> values) =>
        BaseMarkets.IsSkipped(ParseLine(LineText(good, values)));

    /// <summary>True when the line of a good with the values after it is a buy-only line (see
    /// <see cref="BaseMarkets.IsBuyOnly"/>).</summary>
    private static bool IsBuyOnly(string good, IReadOnlyList<string> values) =>
        BaseMarkets.IsBuyOnly(ParseLine(LineText(good, values)));

    /// <summary>Why a value of a line of a hull good other than the price multiplier has no effect.</summary>
    private const string HullValueText =
        "A line of a hull good sets only the price of its ship at the base. The price is the price of the hull good " +
        "times the price multiplier. No dealer sells a hull good, so this value has no effect.";

    /// <summary>How a line of a hull good gives the price of its ship, for the tip of a change.</summary>
    private static string HullPriceText(string good) =>
        $"The hull price is the price of {good} in goods.ini. The ship costs the hull price times the price multiplier " +
        "of the line.";

    /// <summary>Why a line of a hull good with the price multiplier 1 replaces a lower line, for the tip of a
    /// change.</summary>
    private const string HullDefaultText =
        "The multiplier 1 gives the price without a line. The type 1 (\"Only buys\") keeps the line out of the form " +
        "that the games skip.";

    /// <summary>The warning of a price factor of the category of the ship packages.</summary>
    private const string ShipFactorText =
        "The price factor does not change the price of a ship. The price of a ship at a base comes from the market " +
        "line of its hull good.";

    /// <summary>Why the price multiplier of a line of a ship package has no effect, with the hull good that gives the
    /// price.</summary>
    private static string ShipPriceText(EditSession session, string package) =>
        "A line of a ship package does not change the price of the ship. " + (HullGood(session, package) is { } hull
            ? $"The price of the ship at a base comes from the market line of its hull good {hull}. To set that price, " +
              $"add a line of {hull} at the base."
            : "The price of the ship at a base comes from the market line of its hull good.");

    /// <summary>Why the rank and the reputation of a row have no effect on a line in the buy-only form.</summary>
    private static string BuyOnlyRankText(string baseNickname, string good) =>
        $"{baseNickname} only buys {good}, so the rank and the reputation of the row have no effect. To sell the good, " +
        "set the transaction to buy_and_sell.";

    /// <summary>The hull good that the <c>hull</c> line of a ship package names, or null.</summary>
    private static string? HullGood(EditSession session, string package) =>
        session.Find(ItemFileKind.Goods, package.Trim()) is { } section && session.Get(section) is { } view &&
        view.Lines("hull") is [{ Values: [var value, ..] }, ..]
            ? value.ToString()?.Trim()
            : null;

    /// <summary>Why an edit does not write a line that the games skip.</summary>
    private static string SkippedText(string baseNickname, string good, IReadOnlyList<string> values) =>
        $"The games skip the line 'marketgood = {LineText(good, values)}' of {baseNickname}. Each value after the " +
        $"good has its default value: {BaseMarkets.DefaultValuesText}. Change one more value, or remove the line to " +
        "stop the sale of the good.";

    /// <summary>
    /// The market lines of one base while a plan changes them. The draft knows the lines of each layer in load order,
    /// changes the lines of the active mod and adds new sections. Then it gives the commands.
    /// </summary>
    private sealed class Draft
    {
        private readonly EditSession session;
        private readonly string baseNickname;

        /// <summary>The market sections of the base in load order. A section of the active mod has a list of lines
        /// that the draft changes. A removed line is null.</summary>
        private readonly List<Part> parts = [];

        /// <summary>The market files in load order.</summary>
        private readonly List<string> files = [];

        public Draft(EditSession session, string baseNickname)
        {
            this.session = session;
            this.baseNickname = baseNickname;
            foreach (var market in session.Items.List(ItemFileKind.Markets))
            {
                if (!files.Contains(market.Path, VfsPath.Comparer))
                    files.Add(market.Path);
                if (session.Get(market) is not { } view || !Is(First(view, "base")?.Trim(), baseNickname))
                    continue;
                var lines = view.Lines(MarketGood).Select(l => (string?)Text(l.Values)).ToList();
                parts.Add(new Part(market.Path, market, view.IsNew, lines, view.IsNew ? view.ReadOnlyReason : null));
            }
        }

        /// <summary>The draft of the base of a line. The line must be able to change (see
        /// <see cref="NoChangeReason"/>).</summary>
        public static Draft For(EditSession session, MarketLine line)
        {
            if (NoChangeReason(session, line) is { } reason)
                throw new InvalidOperationException(reason);
            return new Draft(session, line.Base);
        }

        /// <summary>The goods of the base, in the order of their first line. A good whose lines the games all skip is
        /// not in the list.</summary>
        public IEnumerable<string> Goods() =>
            Lines().Where(l => !l.Skipped).Select(l => l.Good).Distinct(StringComparer.OrdinalIgnoreCase);

        /// <summary>The last line of a good at the base that the games do not skip, or null.</summary>
        public MarketLine? Last(string good) =>
            Lines().LastOrDefault(l => Is(l.Good, good) && !l.Skipped) is { } last ? Line(last) : null;

        /// <summary>Sets the values of a line. A line of the active mod changes in its place. A lower line gets a later
        /// line of the active mod in its market file.</summary>
        public void Set(MarketLine line, IReadOnlyList<string> values)
        {
            if (Own(session, line))
                Change(Find(line), Good(line), values);
            else if (LastOwn(Good(line)) is { } own)
                Change((own.Part, own.Index), Good(line), values);
            else if (!SameValues(line, values))
                Override(line.Section.Path, Good(line), values);
        }

        /// <summary>Removes a line. See <see cref="SetLine"/>. A line of a hull good with a lower line gets the price
        /// multiplier 1 in the form of a new hull line. A line that already has the multiplier 1 stays.</summary>
        public void Remove(MarketLine line)
        {
            var good = Good(line);
            if (!HasLower(good))
            {
                var part = Find(line);
                part.Part.Lines[part.Index] = null;
                return;
            }
            var hull = IsHull(session, good);
            if (hull && PriceOf(line.Values) == 1)
                return;
            List<string> values = hull ? [.. Split(DefaultValues(BaseMarkets.Hull))] : BuyOnly(line);
            if (Own(session, line))
                Change(Find(line), good, values);
            else if (LastOwn(good) is { } own)
                Change((own.Part, own.Index), good, values);
            else if (hull || !BaseMarkets.IsBuyOnly(line.Values))
                Override(line.Section.Path, good, values);
        }

        /// <summary>The last line of the active mod of a good when it comes after each lower line of the good, or
        /// null. It can be a line that the games skip. An edit of the good then changes it.</summary>
        private DraftLine? LastOwn(string good) =>
            Lines().LastOrDefault(l => Is(l.Good, good)) is { Part.Own: true } last ? last : null;

        /// <summary>True when a lower layer has a line of the good that the games do not skip.</summary>
        private bool HasLower(string good) => Lines().Any(l => Is(l.Good, good) && !l.Part.Own && !l.Skipped);

        /// <summary>Sets the line of a good. The last line of the good changes (see <see cref="Set"/>). A new good gets a
        /// line in <paramref name="file"/>, or by the file rule of <see cref="AddToBase"/>. A line of the active mod that
        /// the games skip changes to the new line.</summary>
        public void SetGood(string good, IReadOnlyList<string> values, string? file)
        {
            if (Last(good) is { } last)
            {
                if (!SameValues(last, values))
                    Set(last, values);
            }
            else if (LastOwn(good) is { } skipped)
            {
                Change((skipped.Part, skipped.Index), good, values);
            }
            else
            {
                Add(good, values, file);
            }
        }

        /// <summary>Removes the good: the last line goes (see <see cref="Remove"/>). Each other line of the active mod
        /// of the good goes too when no lower layer has the good.</summary>
        public void RemoveGood(string good)
        {
            if (Last(good) is not { } last)
                return;
            if (!HasLower(good))
            {
                Revert(good);
                return;
            }
            Remove(last);
        }

        /// <summary>Removes each line of the active mod of a good.</summary>
        public void Revert(string good)
        {
            foreach (var line in Lines().Where(l => Is(l.Good, good) && l.Part.Own).ToList())
                line.Part.Lines[line.Index] = null;
        }

        /// <summary>Adds the line of a good that the base does not list. It goes into <paramref name="file"/>, else into
        /// a section of the active mod of the base, else into a new section by the file rule of
        /// <see cref="AddToBase"/>.</summary>
        public void Add(string good, IReadOnlyList<string> values, string? file)
        {
            var path = file ?? parts.FirstOrDefault(p => p.Own)?.Path ?? MarketFile(good);
            Target(path).Lines.Add(Write(good, values));
        }

        /// <summary>The command of the draft.</summary>
        /// <exception cref="InvalidOperationException">The market does not change.</exception>
        public EditCommand Command(string label)
        {
            var (commands, _, _, _) = Commands();
            return commands.Count == 0
                ? throw new InvalidOperationException($"The market of {baseNickname} does not change.")
                : EditCommand.Group(label, commands);
        }

        /// <summary>Gives the plan the command and the changed, added and deleted sections. A draft without a change gives
        /// no command.</summary>
        public void Fill(MarketPlan plan)
        {
            var (commands, adds, changes, deletes) = Commands();
            plan.Adds = adds;
            plan.Changes = changes;
            plan.Deletes = deletes;
            plan.Steps = commands;
            plan.Command = commands.Count == 0 ? null : EditCommand.Group(plan.Label, commands, session.Snapshot());
            if (commands.Count == 0 && plan.Refusals.Count == 0)
                plan.Refusals = [Diagnostic.Error("", $"The market of {baseNickname} does not change.") with
                {
                    Rule = NoChange,
                }];
        }

        /// <summary>
        /// The commands of the draft, with the final references: a changed section gets its lines, a new section is
        /// added with its lines, and a section of the active mod without lines goes. The deletes run last, so the
        /// ordinals of the earlier commands stay valid.
        /// </summary>
        private (List<EditCommand> Commands, List<SectionRef> Adds, List<SectionRef> Changes, List<PlannedDelete> Deletes)
            Commands()
        {
            var commands = new List<EditCommand>();
            var adds = new List<SectionRef>();
            var changes = new List<SectionRef>();
            var gone = new List<SectionRef>();
            var added = new Dictionary<string, int>(VfsPath.Comparer);
            foreach (var part in parts.Where(p => p.Own || p.Section == null))
            {
                var lines = part.Lines.OfType<string>().ToList();
                if (part.Section is { } section)
                {
                    if (lines.SequenceEqual(part.Original.OfType<string>()))
                        continue;
                    if (part.ReadOnlyReason is { } reason)
                        throw new InvalidOperationException(reason);
                    if (lines.Count == 0)
                    {
                        gone.Add(section);
                        continue;
                    }
                    commands.Add(EditCommand.SetLinesFromText(section, MarketGood, lines));
                    changes.Add(section);
                    continue;
                }
                if (lines.Count == 0)
                    continue;
                if (session.OpenDocument(part.Path) is { ReadOnlyReason: { } fileReason })
                    throw new InvalidOperationException($"{SceneSections.FileName(part.Path)}: {fileReason}");
                var count = added.GetValueOrDefault(part.Path);
                added[part.Path] = count + 1;
                var ordinal = session.Sections(part.Path).Count(s => Is(s.Id.Type, BaseGood)) + count;
                var reference = new SectionRef(part.Path, new SectionIdentity(BaseGood, null, null, ordinal));
                commands.Add(EditCommand.AddSection(part.Path, BaseGood,
                    [new EntryView("base", [new StringValue(baseNickname)])]));
                commands.Add(EditCommand.SetLinesFromText(reference, MarketGood, lines));
                adds.Add(reference);
            }
            // A delete moves the ordinals of the later sections of its file, so the last section goes first.
            foreach (var section in gone.OrderByDescending(s => s.Id.Ordinal))
                commands.Add(EditCommand.DeleteSection(section));
            var deletes = gone.Select(s => new PlannedDelete(s, 0, DeleteReason.Target, null)).ToList();
            return (commands, adds.Select(a => Final(a, deletes)).ToList(), changes.Select(c => Final(c, deletes)).ToList(),
                deletes);
        }

        /// <summary>The reference of a section after the deletes of the draft.</summary>
        private static SectionRef Final(SectionRef section, IReadOnlyList<PlannedDelete> deletes)
        {
            var before = deletes.Count(d => VfsPath.Comparer.Equals(d.Section.Path, section.Path) &&
                                            Is(d.Section.Id.Type, section.Id.Type) &&
                                            d.Section.Id.Ordinal < section.Id.Ordinal);
            return before == 0 ? section : section with { Id = section.Id with { Ordinal = section.Id.Ordinal - before } };
        }

        /// <summary>Changes a line of the active mod in its place.</summary>
        private void Change((Part Part, int Index) at, string good, IReadOnlyList<string> values) =>
            at.Part.Lines[at.Index] = Write(good, values);

        /// <summary>Adds a line of the active mod after the lower lines of a market file: in a section of the active mod
        /// of the base in that file, else in a new section.</summary>
        private void Override(string path, string good, IReadOnlyList<string> values) =>
            Target(path).Lines.Add(Write(good, values));

        /// <summary>The text of a line that the draft writes.</summary>
        /// <exception cref="InvalidOperationException">The games skip the line.</exception>
        private string Write(string good, IReadOnlyList<string> values) =>
            IsSkipped(good, values)
                ? throw new InvalidOperationException(SkippedText(baseNickname, good, values))
                : LineText(good, values);

        /// <summary>The section of the active mod of the base in a market file that gets new lines: the first one, else
        /// a new section.</summary>
        private Part Target(string path)
        {
            if (parts.FirstOrDefault(p => p.Own && VfsPath.Comparer.Equals(p.Path, path)) is { } own)
                return own;
            var part = new Part(path, null, true, [], null);
            // The new section goes after the other sections of its file, so the lines of the file come in load order.
            var index = parts.FindLastIndex(p => VfsPath.Comparer.Equals(p.Path, path));
            if (index < 0)
                index = parts.FindLastIndex(p => FileIndex(p.Path) < FileIndex(path));
            parts.Insert(index + 1, part);
            return part;
        }

        private int FileIndex(string path) => files.FindIndex(f => VfsPath.Comparer.Equals(f, path));

        /// <summary>The place of a line of the active mod in the draft.</summary>
        private (Part Part, int Index) Find(MarketLine line) =>
            (parts.First(p => Equals(p.Section, line.Section)), line.Line);

        /// <summary>The lines of the base in load order, without the removed lines. A line without values, for example
        /// an empty <c>marketgood =</c> line, names no good, so it is not in the list. It keeps its place in its part,
        /// so the index of each later line stays the index of <see cref="MarketLine.Line"/>, and the commands write it
        /// again unchanged.</summary>
        private IEnumerable<DraftLine> Lines()
        {
            foreach (var part in parts)
            {
                for (var i = 0; i < part.Lines.Count; i++)
                {
                    if (part.Lines[i] is { } text && ParseLine(text) is [var good, ..])
                        yield return new DraftLine(part, i, text, good.ToString()!.Trim());
                }
            }
        }

        /// <summary>A market line of a line of the draft, for the rules that read the values.</summary>
        private MarketLine Line(DraftLine line) =>
            new(line.Part.Section ?? new SectionRef(line.Part.Path, new SectionIdentity(BaseGood, null)), baseNickname,
                line.Index, ParseLine(line.Text));

        /// <summary>The market file of a new good: the file in which the base sells goods of the same category, else
        /// the first file of the base, else the first market file.</summary>
        private string MarketFile(string good)
        {
            var category = Category(session, good);
            if (category != null && Lines().FirstOrDefault(l => Is(Category(session, l.Good), category)) is { } same)
                return same.Part.Path;
            return parts.FirstOrDefault()?.Path ?? files.FirstOrDefault() ??
                throw new InvalidOperationException("The data of the open profile has no market file.");
        }

        /// <summary>The buy-only form of a line, with its price multiplier.</summary>
        private List<string> BuyOnly(MarketLine line)
        {
            var values = Texts(line.Values).Skip(1).ToList();
            var defaults = Split(DefaultValues(Category(session, Good(line))));
            for (var place = values.Count; place < MarketLine.PriceIndex; place++)
                values.Add(defaults[place]);
            values[MarketLine.MinimumIndex - 1] = "0";
            values[MarketLine.MaximumIndex - 1] = "0";
            values[MarketLine.TransactionIndex - 1] = "1";
            return values;
        }

        private static bool SameValues(MarketLine line, IReadOnlyList<string> values) =>
            Texts(line.Values).Skip(1).SequenceEqual(values);

        private static string? First(SectionView view, string name) =>
            view.Lines(name) is [{ Values: [var value, ..] }, ..] ? value.ToString() : null;

        /// <summary>A market section of the base. <see cref="Section"/> is null for a new section of the draft.</summary>
        private sealed class Part(string path, SectionRef? section, bool own, List<string?> lines, string? readOnlyReason)
        {
            public string Path { get; } = path;
            public SectionRef? Section { get; } = section;
            public bool Own { get; } = own;
            public List<string?> Lines { get; } = lines;
            public IReadOnlyList<string?> Original { get; } = [.. lines];
            public string? ReadOnlyReason { get; } = readOnlyReason;
        }

        private sealed record DraftLine(Part Part, int Index, string Text, string Good)
        {
            /// <summary>True when the games skip the line (see <see cref="BaseMarkets.IsSkipped"/>).</summary>
            public bool Skipped => BaseMarkets.IsSkipped(ParseLine(Text));
        }
    }

    /// <summary>The detail code of a market change that changes no line.</summary>
    public const string NoChange = "NoChange";

    /// <summary>The detail code of a market change that names one good in two rows, or in a row and in the goods to
    /// remove.</summary>
    public const string RepeatedGood = "RepeatedGood";
}
