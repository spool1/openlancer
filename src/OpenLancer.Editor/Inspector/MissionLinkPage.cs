using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using LibreLancer.ImUI;
using OpenLancer.Data;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Ui;
using OpenLancer.Editor.Ui.Fields;
using Keys = OpenLancer.Data.Missions.MissionLinkFields.Keys;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The Mission link page of the Inspector: the link of a mission script to the story, as named typed fields (see
/// <see cref="MissionLinkPageModel"/>). The row menu of the Missions tab and the toolbar chip of the Mission tab show it
/// (see <see cref="MissionLinkWays"/>). Each change runs one command, so each change is one Undo step. A change that the
/// command refuses keeps its values in the fields, and the reason shows at its field. The section of the link shows last
/// as read-only raw INI with the marks of the link checks.
/// </summary>
internal sealed class MissionLinkPage(EditorWindow window, PropertyGrid grid) : IDisposable
{
    private const float HeaderPaddingX = 10;

    private readonly ValuePicker basePicker = new();
    private readonly RawIniEditor rawIni = new();

    // The text of a field while the user types in it, by its id.
    private readonly Dictionary<string, string> texts = [];

    // The last pick of the open base picker: the change runs when the picker closes.
    private string? pendingBase;

    private LinkRefusal? refusal;

    private (MissionRunResult Result, string Script, string? ReadOnly, LinkRefusal? Refusal, int Version,
        MissionLinkPageModel Model)? cache;

    public void Draw(MissionRef item)
    {
        if (window.Session is not { } session || window.Missions.Result is not { } result ||
            result.Of(item.Script) == null)
        {
            PanelStates.Message(MissionPage.NoScript);
            return;
        }

        var model = Model(session, result, item.Script);
        Header();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var visible = ImGui.BeginChild("##mission-link-page", Vector2.Zero);
        ImGui.PopStyleVar();
        if (visible)
        {
            Body(model);
        }

        ImGui.EndChild();
    }

    /// <summary>Frees the native editor of the raw INI.</summary>
    public void Dispose() => rawIni.Dispose();

    /// <summary>Forgets the refused change and the typed texts, for example when the profile closes.</summary>
    public void Reset()
    {
        refusal = null;
        texts.Clear();
        pendingBase = null;
        cache = null;
    }

    /// <summary>The model of the page, from the cache while its inputs stay the same.</summary>
    private MissionLinkPageModel Model(EditorSession session, MissionRunResult result, string script)
    {
        var readOnly = window.Missions.ReadOnlyNote ?? session.Edits.Missions.LinkReadOnlyReason(script, result.Links);
        if (cache is var (r, s, o, f, v, model) && ReferenceEquals(r, result) && s == script && o == readOnly &&
            ReferenceEquals(f, refusal) && v == session.Version)
        {
            return model;
        }

        model = MissionLinkPageModel.Of(script, new LinkPageContext(result)
        {
            ActiveMod = session.Edits.ActiveMod?.Id,
            ReadOnly = readOnly,
            Text = MissionLinkPageModel.TextsOf(session.Edits, session.Name, session.InfoText),
            BaseName = nickname => MissionsBrowser.BaseNameOf(session, nickname),
            Refusal = refusal,
            Revision = session.Edits.Revision,
        });
        // The model drops a refusal of another script and a stale refusal, for example after an Undo. The page forgets
        // it too, so the next change starts from the values of the link.
        refusal = model.Refusal;
        cache = (result, script, readOnly, refusal, session.Version, model);
        return model;
    }

    private static void Header()
    {
        var padding = MathF.Truncate(HeaderPaddingX * ImGuiHelper.Scale);
        var min = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight() * 2;
        ImGui.GetWindowDrawList().AddRectFilled(min, min + new Vector2(width, height), ImGui.GetColorU32(EditorTheme.Section));
        ImGui.SetCursorScreenPos(min + new Vector2(padding, MathF.Truncate(ImGui.GetFrameHeight() / 2)));
        ImGui.PushStyleColor(ImGuiCol.Text, EditorTheme.TextBright);
        ImGui.Text($"{EditorIcons.Link}  Mission link");
        ImGui.PopStyleColor();
        ImGui.SetCursorScreenPos(new Vector2(min.X + width - InfoIcon.Width - padding,
            min.Y + MathF.Truncate((height - ImGui.GetFrameHeight()) / 2)));
        InfoIcon.Draw("mission-link-help", MissionLinkPageModel.Help);
        ImGui.SetCursorScreenPos(min + new Vector2(0, height));
        ImGui.Dummy(new Vector2(width, 1));
    }

    private void Body(MissionLinkPageModel model)
    {
        if (model.ReadOnly is { } reason)
        {
            Note($"{EditorIcons.Lock}  {reason}", EditorTheme.TextDim);
        }
        else if (model.Refusal != null)
        {
            grid.FullRow(() =>
            {
                ImGui.PushTextWrapPos(0);
                ImGui.TextColored(EditorTheme.Warning, $"{EditorIcons.ExclamationTriangle}  {MissionLinkPageModel.RefusedText}");
                ImGui.PopTextWrapPos();
                if (ImGui.Button("Discard"))
                {
                    refusal = null;
                    texts.Clear();
                }

                ImGui.SetItemTooltip("Shows the values of the link again.");
            });
        }
        else if (!model.Linked)
        {
            Note(MissionLinkPageModel.NotLinkedText, EditorTheme.TextDim);
        }

        Problems(model, "");
        var values = model.Values;
        // A read-only page and a page with a missing row of "Missions done first" take no change of these fields.
        var locked = model.ReadOnly != null || model.Blocked != null;
        if (grid.BeginSection("MissionLink.Link", EditorIcons.Link, "Link", true, MissionLinkPageModel.Help))
        {
            grid.Help(MissionLinkPageModel.ScriptTip);
            grid.Text("Script", model.ScriptText);
            Problems(model, Keys.Script);
            if (model.Nickname is { } nickname)
            {
                grid.Help(MissionLinkPageModel.NicknameTip);
                grid.Text("Nickname", nickname);
                Problems(model, Keys.Nickname);
            }

            ImGui.BeginDisabled(locked);
            Field(model, Keys.FirstWindow, MissionLinkPageModel.FirstWindowTip, () => Combo("##first-window",
                model.FirstWindowText, MissionLinkPageModel.FirstWindowTip,
                MissionLinkPageModel.FirstWindows.Select(w => (w.Window.Name, w.Label)), values.FirstWindow,
                picked => Run(model, model.Set(Keys.FirstWindow, v => v with { FirstWindow = picked }))));
            Field(model, Keys.LastWindow, MissionLinkPageModel.LastWindowTip, () => Combo("##last-window",
                model.LastWindowText, MissionLinkPageModel.LastWindowTip,
                model.LastWindows.Select(w => (w.Window.Name, w.Label)), values.LastWindow ?? MissionWindowAfterStory,
                picked => Run(model, model.Set(Keys.LastWindow, v => v with { LastWindow = picked }))));
            Field(model, Keys.Start, MissionLinkPageModel.StartTip, () => Combo("##start", model.StartText,
                MissionLinkPageModel.StartTip, MissionLinkPageModel.Starts, values.Start,
                picked => Run(model, model.Set(Keys.Start, v => v with { Start = picked }))));
            Field(model, Keys.Base, MissionLinkPageModel.BaseTip, () => BaseField(model));
            if (model.ShowsDelay)
            {
                Field(model, Keys.Delay, MissionLinkPageModel.DelayTip, () => Typed("##delay", model.DelayText, "3",
                    MissionLinkPageModel.DelayTip, false, text =>
                    {
                        var (delay, problem) = MissionLinkPageModel.Number(Keys.Delay, text);
                        Typed(model, Keys.Delay, problem, v => v with { Delay = delay });
                    }));
            }

            Field(model, Keys.WorthMin, MissionLinkPageModel.WorthTip, () => Typed("##worth",
                MissionLinkPageModel.NumberText(values.WorthMin), "No rule", MissionLinkPageModel.WorthTip, false, text =>
                {
                    var (worth, problem) = MissionLinkPageModel.WholeNumber(Keys.WorthMin, text);
                    Typed(model, Keys.WorthMin, problem, v => v with { WorthMin = worth });
                }));
            ImGui.EndDisabled();
            grid.EndSection();
        }

        AfterSection(model, locked);
        if (model.ShowsOffer)
        {
            OfferSection(model, locked);
        }

        if (model.Linked)
        {
            grid.FullRow(() =>
            {
                ImGui.BeginDisabled(model.ReadOnly != null);
                if (ImGui.Button($"{EditorIcons.TrashAlt}  Remove link"))
                {
                    Run(model, model.Remove());
                }

                ImGui.EndDisabled();
                ImGui.SetItemTooltip(model.ReadOnly ?? MissionLinkPageModel.RemoveTip);
            });
        }

        if (model.Raw is { } raw && grid.BeginSection("MissionLink.Advanced", EditorIcons.Terminal, "Advanced", false, null))
        {
            ImGui.TextDisabled($"Raw INI of {model.List!.Path}");
            ImGui.SetItemTooltip(MissionLinkPageModel.RawTip);
            // Read-only raw INI with the marks of the link checks (UI rule 11). A hand edit of the list file stays
            // possible in a text editor.
            var height = (raw.Lines.Count + 2) * ImGui.GetTextLineHeightWithSpacing();
            rawIni.Draw("##link-ini", raw, model.RawMarks, new Vector2(ImGui.GetContentRegionAvail().X,
                Math.Min(height, 20 * ImGui.GetTextLineHeightWithSpacing())));
            grid.EndSection();
        }
    }

    /// <summary>The value of the last window after the story: the default of the field.</summary>
    private static string MissionWindowAfterStory => MissionListLinks.Windows[^1].Window.Name;

    /// <summary>The section "Missions done first": one row for each mission, each with a picker and a Remove button, and
    /// an Add button. The order has no effect, so the rows have no reorder (UI rule 4).</summary>
    private void AfterSection(MissionLinkPageModel model, bool locked)
    {
        var rows = model.AfterRows;
        if (!grid.BeginSection("MissionLink.After", EditorIcons.List, $"Missions done first ({rows.Count})", true, null))
        {
            return;
        }

        ImGui.PushTextWrapPos(0);
        ImGui.TextDisabled(MissionLinkPageModel.AfterTip);
        ImGui.PopTextWrapPos();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var index = i;
            grid.FullRow(() =>
            {
                ImGui.PushID(index);
                var width = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X;
                ImGui.BeginDisabled(locked);
                ImGui.SetNextItemWidth(Math.Max(1, width));
                ImGui.PushStyleColor(ImGuiCol.Text, row.Missing ? EditorTheme.Error : EditorTheme.Text);
                var open = ImGui.BeginCombo("##after", row.Text);
                ImGui.PopStyleColor();
                if (open)
                {
                    EditorTheme.PushMenuColors();
                    foreach (var choice in model.AfterChoices)
                    {
                        if (ImGui.Selectable(choice.Text))
                        {
                            Run(model, model.ChangeAfter(index, choice.Script));
                        }
                    }

                    EditorTheme.PopMenuColors();
                    ImGui.EndCombo();
                }

                ImGui.SetItemTooltip(MissionLinkPageModel.AfterRowTip);
                ImGui.EndDisabled();
                ImGui.SameLine();
                ImGui.BeginDisabled(model.ReadOnly != null);
                if (ImGui.Button($"{EditorIcons.TrashAlt}##remove"))
                {
                    Run(model, model.RemoveAfter(index));
                }

                ImGui.EndDisabled();
                ImGui.SetItemTooltip("Removes this mission from Missions done first.");
                ImGui.PopID();
            });
        }

        if (model.Blocked is { } blocked)
        {
            Note(blocked, EditorTheme.Warning);
        }

        Problems(model, Keys.After);
        grid.FullRow(() =>
        {
            ImGui.BeginDisabled(locked || model.AfterChoices.Count == 0);
            var open = ImGui.BeginCombo("##add-after", $"{EditorIcons.Plus}  Add", ImGuiComboFlags.NoArrowButton);
            if (open)
            {
                EditorTheme.PushMenuColors();
                foreach (var choice in model.AfterChoices)
                {
                    if (ImGui.Selectable(choice.Text))
                    {
                        Run(model, model.AddAfter(choice.Script));
                    }
                }

                EditorTheme.PopMenuColors();
                ImGui.EndCombo();
            }

            ImGui.EndDisabled();
            ImGui.SetItemTooltip(model.AfterChoices.Count == 0
                ? "No other new mission has a link. Link another script first."
                : MissionLinkPageModel.AddAfterTip);
        });
        grid.EndSection();
    }

    /// <summary>The section of the offer of a start on the job board.</summary>
    private void OfferSection(MissionLinkPageModel model, bool locked)
    {
        if (!grid.BeginSection("MissionLink.Offer", EditorIcons.Book, "Job board offer", true, null))
        {
            return;
        }

        var values = model.Values;
        ImGui.BeginDisabled(locked);
        Field(model, Keys.OfferTitle, MissionLinkPageModel.OfferTitleTip, () => Typed("##offer-title",
            values.OfferTitle ?? "", "", MissionLinkPageModel.OfferTitleTip, false,
            text => Run(model, model.Set(Keys.OfferTitle, v => v with { OfferTitle = MissionLinkPageModel.OfferValue(text) }))));
        Field(model, Keys.OfferText, MissionLinkPageModel.OfferTextTip, () => Typed("##offer-text",
            values.OfferText ?? "", "", MissionLinkPageModel.OfferTextTip, false,
            text => Run(model, model.Set(Keys.OfferText, v => v with { OfferText = MissionLinkPageModel.OfferValue(text) }))));
        Field(model, Keys.OfferBriefing, MissionLinkPageModel.BriefingTip, () => Typed("##offer-briefing",
            values.OfferBriefing ?? "", "", MissionLinkPageModel.BriefingTip, true,
            text => Run(model, model.Set(Keys.OfferBriefing,
                v => v with { OfferBriefing = MissionLinkPageModel.OfferValue(text) }))));
        Field(model, Keys.OfferIcon, MissionLinkPageModel.IconTip, () => Combo("##offer-icon", model.IconText,
            MissionLinkPageModel.IconTip,
            MissionLinkPageModel.Icons.Select((_, i) => ((i + 1).ToString(CultureInfo.InvariantCulture),
                MissionLinkPageModel.IconName(i + 1))),
            values.OfferIcon?.ToString(CultureInfo.InvariantCulture),
            picked => Run(model, model.Set(Keys.OfferIcon, v => v with { OfferIcon = uint.Parse(picked,
                CultureInfo.InvariantCulture) }))));
        Field(model, Keys.OfferReward, MissionLinkPageModel.RewardTip, () => Typed("##offer-reward",
            MissionLinkPageModel.NumberText(values.OfferReward), "0", MissionLinkPageModel.RewardTip, false, text =>
            {
                var (reward, problem) = MissionLinkPageModel.WholeNumber(Keys.OfferReward, text);
                Typed(model, Keys.OfferReward, problem, v => v with { OfferReward = reward });
            }));
        ImGui.EndDisabled();
        grid.EndSection();
    }

    /// <summary>A row of a field with its tooltip, then the problems of the field.</summary>
    private void Field(MissionLinkPageModel model, string key, string tip, Action value)
    {
        grid.Help(tip);
        grid.Row(MissionLinkPageModel.Label(key), value);
        Problems(model, key);
    }

    /// <summary>The problems of a field by its list key: errors in red and warnings in yellow.</summary>
    private void Problems(MissionLinkPageModel model, string key)
    {
        foreach (var problem in model.ProblemsOf(key))
        {
            grid.FullRow(() => PropertyGrid.ProblemText(problem,
                problem.Severity == DiagnosticSeverity.Error ? EditorTheme.Error : EditorTheme.Warning));
        }
    }

    private void Note(string text, Vector4 color) => grid.FullRow(() =>
    {
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(color, text);
        ImGui.PopTextWrapPos();
    });

    /// <summary>A dropdown with values and plain names. A pick of another value runs the change.</summary>
    private static void Combo(string id, string preview, string tip, IEnumerable<(string Value, string Label)> items,
        string? current, Action<string> pick)
    {
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo(id, preview))
        {
            ImGui.SetItemTooltip(tip);
            return;
        }

        EditorTheme.PushMenuColors();
        foreach (var (value, label) in items)
        {
            var selected = string.Equals(value, current, StringComparison.OrdinalIgnoreCase);
            if (ImGui.Selectable(label, selected) && !selected)
            {
                pick(value);
            }
        }

        EditorTheme.PopMenuColors();
        ImGui.EndCombo();
    }

    /// <summary>The picker of the base of the start, with the bases of the loaded data (UI rule 2). Each pick moves the
    /// selection, and the last pick runs the change when the picker closes. Esc changes nothing.</summary>
    private void BaseField(MissionLinkPageModel model)
    {
        var kind = ObjectKinds.OfList("base");
        var current = model.Values.Base;
        var missing = model.ProblemsOf(Keys.Base).Any(p => p.Rule == "L02");
        var open = grid.PickField(kind, current, model.BaseText, null, missing);
        ImGui.SetItemTooltip(MissionLinkPageModel.BaseTip);
        if (window.Session is not { } session)
        {
            return;
        }

        var picked = basePicker.Draw("##base-picker", open, current ?? "", () =>
            session.Edits.Lists.List("base")?.Entries.Select(e => (e, MissionsBrowser.Name(session, e))).ToList() ?? [],
            none: false, kind);
        if (picked != null)
        {
            pendingBase = picked;
        }

        if (!basePicker.IsOpen && pendingBase is { } last)
        {
            pendingBase = null;
            if (last.Length > 0 && !string.Equals(last, current, StringComparison.OrdinalIgnoreCase))
            {
                Run(model, model.Set(Keys.Base, v => v with { Base = last }));
            }
        }
    }

    /// <summary>A typed field. It keeps the typed text while it is active. When it ends with a change, the text goes to
    /// the commit.</summary>
    private void Typed(string id, string value, string hint, string tip, bool multiline, Action<string> commit)
    {
        var text = texts.TryGetValue(id, out var typed) ? typed : value;
        ImGui.SetNextItemWidth(-1);
        if (multiline)
        {
            var height = 4 * ImGui.GetTextLineHeight() + 2 * ImGui.GetStyle().FramePadding.Y;
            ImGui.InputTextMultiline(id, ref text, 4096, new Vector2(-1, height));
        }
        else
        {
            ImGui.InputTextWithHint(id, hint, ref text, 1024);
        }

        ImGui.SetItemTooltip(tip);
        if (ImGui.IsItemActive())
        {
            texts[id] = text;
            return;
        }

        texts.Remove(id);
        if (ImGui.IsItemDeactivatedAfterEdit() && text != value)
        {
            commit(text);
        }
    }

    /// <summary>The change of a typed number: the reason at the field when the text is not a number, else the
    /// change.</summary>
    private void Typed(MissionLinkPageModel model, string key, string? problem, Func<SetMissionLink, SetMissionLink> change)
    {
        if (problem != null)
        {
            refusal = model.TypedRefusal(key, problem);
            return;
        }

        Run(model, model.Set(key, change));
    }

    /// <summary>Runs the command of a change. A refusal keeps the values of the change for the next change.</summary>
    private void Run(MissionLinkPageModel model, MissionBatch? batch)
    {
        if (batch == null)
        {
            return;
        }

        refusal = LinkRefusal.After(model.Script, batch, window.Commands.Apply(batch));
    }
}
