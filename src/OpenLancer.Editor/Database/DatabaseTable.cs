using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using LibreLancer.ImUI;
using OpenLancer.Editor.Agent;
using OpenLancer.Editor.Ui;

namespace OpenLancer.Editor.Database;

/// <summary>One column of a Database table.</summary>
/// <param name="Name">The header text.</param>
/// <param name="Text">The cell text.</param>
/// <param name="Width">The start width, in unscaled points.</param>
/// <param name="Value">
/// The number of a numeric column, or null for a text column. A numeric column is right-aligned, sorts by this number
/// and sorts from high to low on the first click. A text column sorts by its text. NaN is a missing number.
/// </param>
internal sealed record Column<T>(string Name, Func<T, string> Text, float Width, Func<T, double>? Value = null);

/// <summary>One more item of the context menu of a row, for example "Use for Play" of a ship package.</summary>
/// <param name="Applies">True for an item whose row has the menu item.</param>
internal sealed record RowAction<T>(char Icon, string Label, Func<T, bool> Applies, Action<T> Run);

/// <summary>A row under a row of a Database table, for example a comm line under its voice. It has a text for each
/// column.</summary>
/// <param name="Marked">True for a row with the dot of the table next to its glyph.</param>
internal sealed record DatabaseChild(object Item, ObjectKind Kind, string[] Texts, bool Marked = false);

/// <summary>One row of a Database table, with all its cell texts and numbers made once for each data load.</summary>
/// <param name="Index">The position of the row in the game data. Rows with the same sort keys keep this order.</param>
/// <param name="Marked">True for a row with a dot next to its glyph, for example a good that the active mod
/// changes.</param>
/// <param name="Children">The rows that show under the row when the user opens it. A child row has no
/// children.</param>
internal sealed record DatabaseRow(int Index, object Item, ObjectKind Kind, string[] Texts, double[] Values,
    bool Marked = false, IReadOnlyList<DatabaseRow>? Children = null)
{
    public string Nickname => Texts[0];
    public string Name => Texts[1];

    /// <summary>True for a row that opens into child rows.</summary>
    public bool HasChildren => Children is { Count: > 0 };
}

/// <summary>A sort key of a table: the index of a data column and the direction.</summary>
internal readonly record struct SortKey(int Column, bool Descending);

/// <summary>
/// A sortable table of game data items with a filter. The first column has the kind glyph. The second column is the
/// nickname, and the third is the name. The user can resize, move, hide and sort the columns, and ImGui keeps these
/// settings under the table id.
/// </summary>
/// <remarks>
/// <para>The rows are made once for each data load. The filter applies again only when the filter text or the kind
/// changes. The rows sort again only when the user changes the sort or the filter applies again.</para>
/// <para>A row can open into child rows, for example a voice into its comm lines. The child rows keep the order of
/// the items under their row.</para>
/// </remarks>
internal sealed class DatabaseTable
{
    // Sizes in unscaled points.
    private const float IconWidth = 20;
    private const float MarkRadius = 2.5f;
    private const float PulseThickness = 2;

    // The wave of a pulse ring grows from this factor of the radius of the ring to the ring.
    private const float WaveStart = 0.4f;

    private const ImGuiTableFlags Flags = ImGuiTableFlags.Resizable | ImGuiTableFlags.Reorderable |
                                          ImGuiTableFlags.Hideable | ImGuiTableFlags.Sortable |
                                          ImGuiTableFlags.SortMulti | ImGuiTableFlags.RowBg |
                                          ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollX |
                                          ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit |
                                          ImGuiTableFlags.ContextMenuInBody;

    private readonly string id;
    private readonly (string Name, float Width, bool Numeric)[] columns;
    private readonly DatabaseRow[] rows;
    private readonly Action<object>? open;
    private readonly string openLabel;
    private readonly RowAction<object>? action;
    private readonly Func<object, bool>? agentMarked;
    private readonly Func<object, TimeSpan?>? agentPulse;
    private readonly bool hasChildRows;
    private readonly List<DatabaseRow> shown = [];

    // The items of the rows that the user opened.
    private readonly HashSet<object> opened = [];

    // The shown rows with the child rows of each open row, in the order that the table draws them. Null when it must be
    // made again.
    private List<DatabaseRow>? drawn;
    private string filter = "";
    private ObjectKind? kind;
    private bool filtered;

    // The sort of the shown rows. Null when the rows must sort again with the sort of the table.
    private SortKey[]? sortKeys;

    // The item of the row that the next draw scrolls to, or null.
    private object? revealed;

    private DatabaseTable(string id, string noun, (string, float, bool)[] columns, DatabaseRow[] rows,
        Action<object>? open, string openLabel, RowAction<object>? action, string? markTip, bool named,
        Func<object, bool>? agentMarked, Func<object, TimeSpan?>? agentPulse)
    {
        this.id = id;
        Noun = noun;
        this.columns = columns;
        this.rows = rows;
        this.open = open;
        this.openLabel = openLabel;
        this.action = action;
        this.agentMarked = agentMarked;
        this.agentPulse = agentPulse;
        hasChildRows = rows.Any(r => r.HasChildren);
        MarkTip = markTip;
        Named = named;
    }

    /// <summary>True when the second column is the name of the item. The filter then matches it too, and the row menu
    /// has "Copy name".</summary>
    public bool Named { get; }

    /// <summary>The word for the items in the count of the toolbar strip, for example "ships".</summary>
    public string Noun { get; }

    /// <summary>The tooltip of a row with the dot, or null for no tooltip.</summary>
    public string? MarkTip { get; }

    /// <summary>The number of rows of the kind that shows, before the filter.</summary>
    public int Total { get; private set; }

    /// <summary>The number of rows that the filter keeps.</summary>
    public int Shown => shown.Count;

    /// <summary>The number of rows of all kinds.</summary>
    public int RowCount => rows.Length;

    /// <summary>The rows of all kinds, in the order of the items.</summary>
    internal IReadOnlyList<DatabaseRow> Rows => rows;

    /// <summary>The number of rows of each kind.</summary>
    public IEnumerable<(ObjectKind Kind, int Count)> Kinds =>
        rows.CountBy(r => r.Kind).Select(c => (c.Key, c.Value));

    /// <summary>Makes a table of the items. The first column must be the nickname and the second the name.</summary>
    /// <param name="id">The ImGui id. ImGui keeps the column settings under it, so it must not change.</param>
    /// <param name="open">
    /// Opens an item, on a double-click and from the context menu. Null for items that do not open.
    /// </param>
    /// <param name="openLabel">The context menu text of <paramref name="open"/>.</param>
    /// <param name="marked">True for an item whose row has a dot next to its glyph, or null for no dots.</param>
    /// <param name="action">One more item of the context menu of the rows, or null.</param>
    /// <param name="markTip">The tooltip of a row with the dot, which tells what the dot means, or null.</param>
    /// <param name="children">The child rows of an item, or null for a table without child rows.</param>
    /// <param name="agentMarked">True for the item of a row that an agent edit changed after the last save, or null.
    /// The row then shows the robot glyph. The table asks again in each frame, so an undo or a save removes the
    /// glyph at once.</param>
    /// <param name="named">False when the second column is not a name (see <see cref="Named"/>).</param>
    /// <param name="agentPulse">The time since the start of the pulse of an agent edit of the item of a row, or null
    /// when no pulse runs (see <see cref="AgentMarks.PulseAge"/>). The row then shows the pulse ring around its glyph.
    /// The table asks again in each frame.</param>
    public static DatabaseTable Create<T>(string id, string noun, IEnumerable<T> items,
        IReadOnlyList<Column<T>> columns, Func<T, ObjectKind> kind, Action<T>? open = null, string openLabel = "Open",
        Func<T, bool>? marked = null, RowAction<T>? action = null, string? markTip = null,
        Func<T, IEnumerable<DatabaseChild>>? children = null, Func<object, bool>? agentMarked = null,
        bool named = true, Func<object, TimeSpan?>? agentPulse = null)
        where T : notnull
    {
        var rows = items.Select((item, index) => new DatabaseRow(index, item, kind(item),
                columns.Select(c => c.Text(item)).ToArray(),
                columns.Select(c => c.Value?.Invoke(item) ?? double.NaN).ToArray(),
                marked?.Invoke(item) ?? false,
                children?.Invoke(item).Select((child, at) => new DatabaseRow(at, child.Item, child.Kind, child.Texts,
                    child.Texts.Select(_ => double.NaN).ToArray(), child.Marked)).ToArray()))
            .ToArray();
        return new DatabaseTable(id, noun, columns.Select(c => (c.Name, c.Width, c.Value != null)).ToArray(), rows,
            open == null ? null : item => open((T)item), openLabel,
            action == null
                ? null
                : new RowAction<object>(action.Icon, action.Label, item => action.Applies((T)item),
                    item => action.Run((T)item)), markTip, named, agentMarked, agentPulse);
    }

    /// <summary>True for a row that an agent edit changed after the last save, so it shows the robot glyph.</summary>
    internal bool IsAgentMarked(DatabaseRow row) => agentMarked?.Invoke(row.Item) == true;

    /// <summary>True when the row of an item shows its child rows.</summary>
    public bool IsOpen(object item) => opened.Contains(item);

    /// <summary>Opens or closes the child rows of the row of an item.</summary>
    public void SetOpen(object item, bool open)
    {
        if (open ? opened.Add(item) : opened.Remove(item))
        {
            drawn = null;
        }
    }

    /// <summary>Keeps the open rows of the table that this table replaces, for example after an edit.</summary>
    public void KeepOpenRows(DatabaseTable previous)
    {
        opened.UnionWith(previous.opened);
        drawn = null;
    }

    /// <summary>
    /// Opens the row of the parent of an item, and makes the next draw scroll to the row of the item, for follow mode.
    /// Returns false when the shown rows do not have the item, for example when the filter hides it.
    /// </summary>
    /// <param name="parent">The item of the row that has the row of the item as a child row, or null for a row of the
    /// table.</param>
    public bool Reveal(object item, object? parent)
    {
        if (parent != null)
        {
            SetOpen(parent, true);
        }

        revealed = PositionOf(DrawnRows(), item) >= 0 ? item : null;
        return revealed != null;
    }

    /// <summary>
    /// Reveals the row of an item with the filter of the view (see <see cref="Reveal"/>). When the filter hides the row
    /// and the table has the row, the filter goes and the reveal runs again. A row that the table does not have keeps the
    /// filter.
    /// </summary>
    /// <returns>The filter after the reveal: <paramref name="filter"/>, or an empty filter.</returns>
    public string Reveal(object item, object? parent, string filter, ObjectKind? rowKind)
    {
        SetView(filter, rowKind);
        if (Reveal(item, parent) || filter.Length == 0 || !Rows.Any(r => Equals(r.Item, parent ?? item)))
        {
            return filter;
        }

        SetView("", rowKind);
        Reveal(item, parent);
        return "";
    }

    /// <summary>The position of the row that the next draw scrolls to in the drawn rows, or -1.</summary>
    internal int RevealPosition => revealed == null ? -1 : PositionOf(DrawnRows(), revealed);

    /// <summary>The time since the start of the pulse of the row, or null when no pulse runs.</summary>
    internal TimeSpan? PulseOf(DatabaseRow row) => agentPulse?.Invoke(row.Item);

    /// <summary>The shown rows with the child rows of each open row, in the order that the table draws them.</summary>
    internal IReadOnlyList<DatabaseRow> DrawnRows() =>
        drawn ??= shown.SelectMany(r => r.HasChildren && opened.Contains(r.Item) ? r.Children!.Prepend(r) : [r])
            .ToList();

    /// <summary>
    /// Sets the filter text and the kind of the rows that show. Null shows all kinds. The filter matches the nickname
    /// or the name, and case does not matter.
    /// </summary>
    public void SetView(string text, ObjectKind? rowKind)
    {
        if (filtered && text == filter && rowKind == kind)
        {
            return;
        }

        (filter, kind, filtered) = (text, rowKind, true);
        shown.Clear();
        shown.AddRange(Filter(rows, text, rowKind, Named));
        drawn = null;
        Total = rowKind == null ? rows.Length : rows.Count(r => r.Kind == rowKind);
        sortKeys = null;
    }

    /// <summary>The rows of the kind (null for all kinds) whose nickname or name contains the text. A row also matches
    /// when the nickname of a child row contains the text.</summary>
    /// <param name="named">False when the second column is not a name, so the filter does not read it.</param>
    internal static IEnumerable<DatabaseRow> Filter(IEnumerable<DatabaseRow> rows, string text, ObjectKind? kind,
        bool named = true) =>
        rows.Where(r => (kind == null || r.Kind == kind) &&
                        (text.Length == 0 || Matches(r, text, named) ||
                         r.Children?.Any(c => Matches(c, text, named: false)) == true));

    private static bool Matches(DatabaseRow row, string text, bool named) =>
        row.Nickname.Contains(text, StringComparison.OrdinalIgnoreCase) ||
        named && row.Name.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sorts the rows by the keys, the first key first. A numeric column sorts by its number and a text column by its
    /// text, without case. Rows with the same keys keep the order of the game data.
    /// </summary>
    /// <param name="numeric">True for each data column that is numeric.</param>
    internal static void Sort(List<DatabaseRow> rows, IReadOnlyList<SortKey> keys, IReadOnlyList<bool> numeric)
    {
        rows.Sort((a, b) =>
        {
            foreach (var (column, descending) in keys)
            {
                var order = numeric[column]
                    ? a.Values[column].CompareTo(b.Values[column])
                    : string.Compare(a.Texts[column], b.Texts[column], StringComparison.OrdinalIgnoreCase);
                if (order != 0)
                {
                    return descending ? -order : order;
                }
            }

            return a.Index.CompareTo(b.Index);
        });
    }

    /// <summary>Draws the table in the free space of the current window.</summary>
    /// <param name="focused">True when the panel has the focus. The selected row is then blue, and grey if not.</param>
    public void Draw(EditorWindow window, bool focused)
    {
        var scale = ImGuiHelper.Scale;
        if (!ImGui.BeginTable(id, columns.Length + 1, Flags, ImGui.GetContentRegionAvail()))
        {
            return;
        }

        // The glyph and the nickname stay in view while the user scrolls to the right.
        ImGui.TableSetupScrollFreeze(2, 1);
        ImGui.TableSetupColumn("##icon", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoResize |
                                         ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.NoSort |
                                         ImGuiTableColumnFlags.NoReorder | ImGuiTableColumnFlags.NoHeaderLabel,
            MathF.Truncate(IconWidth * scale));
        for (var c = 0; c < columns.Length; c++)
        {
            var (name, width, numeric) = columns[c];
            var flags = ImGuiTableColumnFlags.WidthFixed;
            if (c == 0)
            {
                flags |= ImGuiTableColumnFlags.NoHide | ImGuiTableColumnFlags.DefaultSort;
            }

            if (numeric)
            {
                flags |= ImGuiTableColumnFlags.PreferSortDescending;
            }

            // The user id of a data column is its index plus 1, so the sort keys can find the column.
            ImGui.TableSetupColumn(name, flags, MathF.Truncate(width * scale), (uint)(c + 1));
        }

        // ImGui draws the context menu of the header (column visibility, size to fit) when it makes the table layout.
        // A request for the sort specs makes the layout here, so the menu gets the menu colors. The header cells
        // draw after the pop and keep their own hover color.
        EditorTheme.PushMenuColors();
        ImGui.TableGetSortSpecs();
        EditorTheme.PopMenuColors();
        ImGui.TableHeadersRow();
        ApplySort();

        var list = DrawnRows();
        var reveal = RevealPosition;
        revealed = null;
        var clipper = new ImGuiListClipper();
        clipper.Begin(list.Count);
        if (reveal >= 0)
        {
            clipper.IncludeItemByIndex(reveal);
        }

        while (clipper.Step())
        {
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
            {
                Row(window, list[i], focused, i, i == reveal);
            }
        }

        clipper.End();
        ImGui.EndTable();
    }

    /// <summary>Sorts the shown rows when the user changed the sort, or when the filter applied again.</summary>
    private unsafe void ApplySort()
    {
        if (ImGui.TableGetSortSpecs() is not { } specs)
        {
            return;
        }

        if (specs.SpecsDirty || sortKeys == null)
        {
            // With SortMulti, the table has one spec for each sort column. Shift-click adds a column.
            var keys = new SortKey[specs.SpecsCount];
            var spec = (ImGuiTableColumnSortSpecs*)specs.Specs.Handle;
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new SortKey((int)spec[i].ColumnUserID - 1,
                    spec[i].SortDirection == ImGuiSortDirection.Descending);
            }

            sortKeys = keys;
            specs.SpecsDirty = false;
            Sort(shown, keys, columns.Select(c => c.Numeric).ToArray());
            drawn = null;
        }
    }

    /// <param name="position">The position of the row in the drawn rows, for its id. A child row has the index of its
    /// place under its row, so the index of a row is not unique.</param>
    /// <param name="reveal">True to scroll the table so that the row is in the middle.</param>
    private void Row(EditorWindow window, DatabaseRow row, bool focused, int position, bool reveal)
    {
        var scale = ImGuiHelper.Scale;
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        ImGui.PushID(position);
        // A section reference is a value, so a row of a new goods table stays selected.
        var selected = Equals(window.Selection, row.Item);
        var cell = ImGui.GetCursorScreenPos();
        var cellWidth = ImGui.GetContentRegionAvail().X;

        // The selection keeps its color under the mouse, so the hover does not hide it.
        var selection = ListRow.SelectionColor(focused);
        ImGui.PushStyleColor(ImGuiCol.Header, selection);
        if (selected)
        {
            ImGui.PushStyleColor(ImGuiCol.HeaderHovered, selection);
        }

        // The arrow of a row with child rows draws over the row, so it takes its own clicks.
        ImGui.SetNextItemAllowOverlap();
        if (ImGui.Selectable("##row", selected,
                ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowDoubleClick))
        {
            window.Selection = row.Item;
            if (open != null && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                open(row.Item);
            }
        }

        ImGui.PopStyleColor(selected ? 2 : 1);
        if (reveal)
        {
            ImGui.SetScrollHereY(0.5f);
        }

        if (row.Marked && MarkTip != null)
        {
            ImGui.SetItemTooltip(MarkTip);
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            window.Selection = row.Item;
        }

        if (ImGui.BeginPopupContextItem("##row-menu"))
        {
            EditorTheme.PushMenuColors();
            ContextMenu(row);
            EditorTheme.PopMenuColors();
            ImGui.EndPopup();
        }

        // The glyph is centered in its column. A dot at its top right marks the row.
        var icon = row.Kind.Icon.ToString();
        var iconWidth = ImGui.CalcTextSize(icon).X;
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddText(new Vector2(cell.X + MathF.Truncate((cellWidth - iconWidth) / 2), cell.Y), row.Kind.Abgr, icon);
        if (row.Marked)
        {
            var radius = MarkRadius * scale;
            drawList.AddCircleFilled(new Vector2(cell.X + cellWidth - radius, cell.Y + radius), radius,
                ImGui.GetColorU32(EditorTheme.AccentText));
        }

        if (PulseOf(row) is { } age)
        {
            var lineHeight = ImGui.GetTextLineHeight();
            AgentPulse(drawList, new Vector2(cell.X + cellWidth / 2, cell.Y + lineHeight / 2), lineHeight / 2 + scale,
                age);
        }

        for (var c = 0; c < columns.Length; c++)
        {
            // A column that is hidden or out of view draws nothing.
            if (!ImGui.TableSetColumnIndex(c + 1))
            {
                continue;
            }

            var text = row.Texts[c];
            if (c == 0)
            {
                FirstCell(row);
                ImGui.PushFont(ImGuiHelper.SystemMonospace, 0);
                ImGui.Text(text);
                ImGui.PopFont();
            }
            else if (columns[c].Numeric)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() +
                                    Math.Max(0, ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(text).X));
                ImGui.Text(text);
            }
            else
            {
                ImGui.Text(text);
            }
        }

        ImGui.PopID();
    }

    /// <summary>
    /// The pulse ring of an agent edit around the glyph of a row, in the agent color, as the Scene draws it around an
    /// item. The ring fades over the time of the pulse. A wave grows from the glyph to the ring once in each second.
    /// </summary>
    private static void AgentPulse(ImDrawListPtr drawList, Vector2 center, float radius, TimeSpan age)
    {
        var (fade, wave) = AgentMarks.PulseAt(age);
        var thickness = PulseThickness * ImGuiHelper.Scale;
        drawList.AddCircle(center, radius, ImGui.GetColorU32(EditorTheme.Agent with { W = fade }), 0, thickness);
        drawList.AddCircle(center, radius * (WaveStart + (1 - WaveStart) * wave),
            ImGui.GetColorU32(EditorTheme.Agent with { W = fade * (1 - wave) }), 0, thickness);
    }

    /// <summary>The position of the row of an item in rows, or -1.</summary>
    private static int PositionOf(IReadOnlyList<DatabaseRow> rows, object item)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (Equals(rows[i].Item, item))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// The start of the first data cell. A row with child rows has an arrow that opens or closes them. In a table with
    /// child rows, another row has the indent of the arrow, and a child row has one more level. The robot glyph of an
    /// agent edit takes the right end of the cell.
    /// </summary>
    private void FirstCell(DatabaseRow row)
    {
        var indent = ImGui.GetStyle().IndentSpacing;
        var start = ImGui.GetCursorScreenPos();
        if (IsAgentMarked(row))
        {
            AgentMark(start, start.X + ImGui.GetContentRegionAvail().X);
        }

        if (row.HasChildren)
        {
            var open = opened.Contains(row.Item);
            if (ImGui.InvisibleButton("##open", new Vector2(indent, ImGui.GetTextLineHeight())))
            {
                SetOpen(row.Item, !open);
            }

            ImGui.SetItemTooltip(open ? "Hide the rows under this row." : "Show the rows under this row.");
            var glyph = (open ? EditorIcons.CaretDown : EditorIcons.CaretRight).ToString();
            ImGui.GetWindowDrawList().AddText(start + new Vector2(MathF.Truncate((indent - ImGui.CalcTextSize(glyph).X) / 2), 0),
                ImGui.GetColorU32(ImGuiCol.Text), glyph);
            ImGui.SameLine(0, 0);
        }
        else if (hasChildRows)
        {
            // A row without child rows starts its text where the rows with an arrow start theirs.
            ImGui.SetCursorScreenPos(start + new Vector2(IsTopRow(row) ? indent : 2 * indent, 0));
        }
    }

    /// <summary>True for a row of an item of the table, false for a child row.</summary>
    private bool IsTopRow(DatabaseRow row) => row.Index < rows.Length && ReferenceEquals(rows[row.Index], row);

    /// <summary>The robot glyph of a row that an agent edit changed after the last save, at the right end of the
    /// cell, with the tooltip of the Hierarchy.</summary>
    private static void AgentMark(Vector2 start, float right)
    {
        var text = EditorIcons.Robot.ToString();
        var size = ImGui.CalcTextSize(text);
        var min = new Vector2(right - size.X, start.Y);
        ImGui.GetWindowDrawList().AddText(min, ImGui.GetColorU32(EditorTheme.Agent), text);
        if (ImGui.IsMouseHoveringRect(min, min + size))
        {
            ImGui.SetTooltip(Hierarchy.HierarchyPanel.AgentMarkTip);
        }
    }

    private void ContextMenu(DatabaseRow row)
    {
        if (Theme.IconMenuItem(EditorIcons.Copy, "Copy nickname", true))
        {
            ImGui.SetClipboardText(row.Nickname);
        }

        if (Named && MenuItems.Item(EditorIcons.Copy, "Copy name", row.Name.Length == 0 ? MenuItems.NoName : null))
        {
            ImGui.SetClipboardText(row.Name);
        }

        if (Theme.IconMenuItem(EditorIcons.Table, "Copy row", true))
        {
            ImGui.SetClipboardText(string.Join('\t', row.Texts));
        }

        if (open != null)
        {
            ImGui.Separator();
            if (Theme.IconMenuItem(EditorIcons.Open, openLabel, true))
            {
                open(row.Item);
            }
        }

        if (action != null && action.Applies(row.Item))
        {
            ImGui.Separator();
            if (Theme.IconMenuItem(action.Icon, action.Label, true))
            {
                action.Run(row.Item);
            }
        }
    }

    /// <summary>A whole number with group separators, for example "12,345".</summary>
    public static string Count(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>A number with group separators and up to two decimals, for example "1,234.5".</summary>
    public static string Number(double value) =>
        double.IsNaN(value) ? "" : value.ToString("#,0.##", CultureInfo.InvariantCulture);
}
