using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using ImGuiNET;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.GameData.Items;
using LibreLancer.Data.GameData.World;
using LibreLancer.ImUI;
using OpenLancer.Data;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Editing.Assets;
using OpenLancer.Data.Missions;
using OpenLancer.Data.Missions.Editing;
using OpenLancer.Data.Thn;
using OpenLancer.Editor.Assets;
using OpenLancer.Editor.Cutscene;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Missions;
using OpenLancer.Editor.Scene;
using OpenLancer.Editor.Ui;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// Shows the selected item: a header block with its glyph, name and nickname, then the page for its type and the raw
/// fields. The rows of ships, equipment, goods and the other sections of the item files edit the active mod.
/// </summary>
internal sealed class InspectorPanel : IDisposable
{
    /// <summary>The id of the panel. The layout reports its focus by this id.</summary>
    public const string PanelId = "inspector";

    /// <summary>The empty state of the Inspector (#56).</summary>
    internal static readonly EmptyState NothingSelected =
        new("Nothing selected.", "Select an object in the Hierarchy, the Scene or the Database.");

    // Sizes in unscaled points.
    private const float HeaderHeight = 52;
    private const float HeaderPaddingX = 10;
    private const float GlyphSize = 22;
    private const float GlyphGap = 10;
    private const float TitleTop = 8;
    private const float LineGap = 3;
    private const float NicknameSize = 14;
    private const float ItemGap = 6;
    private const float ChipPaddingX = 6;
    private const float ChipHeight = 20;
    private const float ChipRounding = 3;
    private const float BannerPadding = 8;

    private readonly EditorWindow window;
    private readonly PropertyGrid grid;
    private readonly RawFields rawFields;
    private readonly SectionExtras rawBlock;
    private readonly SystemObjectPage systemObjectPage;
    private readonly ZonePage zonePage;
    private readonly FieldPage fieldPage;
    private readonly LightPage lightPage;
    private readonly ShipPage shipPage;
    private readonly EquipmentPage equipmentPage;
    private readonly StarSystemPage starSystemPage;
    private readonly SystemEntryPage systemEntryPage;
    private readonly SchemaPage schemaPage;
    private readonly BasePage basePage;
    private readonly BaseSectionPage baseSectionPage;
    private readonly ThnPage thnPage;
    private readonly AssetPage assetPage;
    private readonly MissionPage missionPage;
    private readonly PlayStartPage playStartPage;
    private readonly MissionLinkPage missionLinkPage;
    private readonly VoicePage voicePage;
    private readonly CommLinePage commLinePage;
    private readonly SoundPage soundPage;
    private readonly BaseScenePage baseScenePage;

    /// <summary>The dialog of a rename or a delete of the comm line page, the sound page and the base scene page. The
    /// panel draws it in each frame, so it stays open when the selection changes.</summary>
    private readonly PlanDialog planDialog = new();

    public InspectorPanel(EditorWindow window)
    {
        this.window = window;
        grid = new PropertyGrid(window);
        rawFields = new RawFields(grid);
        rawBlock = new SectionExtras(window, grid);
        systemObjectPage = new SystemObjectPage(window, grid);
        zonePage = new ZonePage(window, grid);
        fieldPage = new FieldPage(window, grid);
        lightPage = new LightPage(window, grid);
        shipPage = new ShipPage(window, grid);
        equipmentPage = new EquipmentPage(window, grid);
        starSystemPage = new StarSystemPage(window, grid);
        systemEntryPage = new SystemEntryPage(window, grid);
        schemaPage = new SchemaPage(window, grid);
        basePage = new BasePage(window, grid);
        baseSectionPage = new BaseSectionPage(window, grid);
        thnPage = new ThnPage(window, grid);
        assetPage = new AssetPage(window);
        missionPage = new MissionPage(window, grid);
        playStartPage = new PlayStartPage(window, grid);
        missionLinkPage = new MissionLinkPage(window, grid);
        voicePage = new VoicePage(window, grid);
        commLinePage = new CommLinePage(window, grid, planDialog);
        soundPage = new SoundPage(window, grid, planDialog);
        baseScenePage = new BaseScenePage(window, grid, planDialog);
    }

    /// <summary>True while a field edit or a drag of a curve point is open. The edit history waits for its end. A save
    /// ends it first.</summary>
    public bool IsEditing => grid.IsEditing || thnPage.IsDragging || missionPage.IsEditing;

    /// <summary>True while the rename popup or quick add of the Mission page is open. An agent call waits for it (section
    /// 5.5, item 3 of the MCP1 design).</summary>
    public bool InMissionGesture => missionPage.InGesture;

    /// <summary>Ends an open field edit and keeps its text, and an open drag of a curve point, for example when the
    /// window closes.</summary>
    public void EndEdit()
    {
        grid.EndEdit();
        thnPage.EndDrag();
        missionPage.EndEdit();
    }

    /// <summary>Forgets the items that the pages keep. Call it when the profile closes.</summary>
    public void Reset()
    {
        grid.Reset();
        rawFields.Reset();
        shipPage.Reset();
        equipmentPage.Reset();
        starSystemPage.Reset();
        fieldPage.Reset();
        missionPage.Reset();
        missionLinkPage.Reset();
        thnPage.Reset();
        voicePage.Reset();
        commLinePage.Reset();
        soundPage.Reset();
        baseScenePage.Reset();
    }

    /// <summary>Frees the native editors of the pages.</summary>
    public void Dispose()
    {
        missionPage.Dispose();
        playStartPage.Dispose();
        missionLinkPage.Dispose();
        thnPage.Dispose();
    }

    public void Draw(object? item)
    {
        grid.EndLostEdit();
        var frame = ImGui.GetFrameCount();
        voicePage.EndLostEdits(frame);
        commLinePage.EndLostEdits(frame);
        soundPage.EndLostEdits(frame);
        baseScenePage.EndLostEdits(frame);
        thnPage.Frame();
        planDialog.Draw();
        if (item == null)
        {
            PanelStates.Message(NothingSelected);
            return;
        }

        // A mission item has the page of the mission studio, with its own header line (section 10.1 of the M6a
        // design).
        // The play start of a mission has its own page (section 8.3 of the M6c design).
        if (item is MissionRef { Kind: MissionItemKind.PlayStart } playStart)
        {
            missionPage.EndEdit();
            playStartPage.Draw(playStart);
            return;
        }

        // The link of a mission to the story has its own page, as the play start has.
        if (item is MissionRef { Kind: MissionItemKind.Link } link)
        {
            missionPage.EndEdit();
            missionLinkPage.Draw(link);
            return;
        }

        if (item is MissionRef mission)
        {
            missionPage.Draw(mission);
            return;
        }

        // A mission prefab of the Assets panel shows its Prefab page (section 8.6 of the M6b design).
        if (item is AssetRef { Kind: AssetKind.MissionPrefab } prefab)
        {
            missionPage.Draw(MissionRef.Of(PrefabRef.ModOf(prefab.Id).Script));
            return;
        }

        // Another page ends an open edit of the INI block of a mission page.
        missionPage.EndEdit();

        Header(item, window.Cutscenes.KindOf(item) ?? window.Scene.KindOf(item) ?? ObjectKinds.Unknown);
        Banner();
        // An object, a zone, a light, a nebula or a field of the open system shows its section of W.
        var sceneSection = IsSceneItem(item) ? window.SectionOf(item) : null;
        if (sceneSection != null)
        {
            SceneProblems(sceneSection);
        }

        if (SectionOf(item) is { } itemSection)
        {
            SaveErrors(itemSection);
            CheckStrip(itemSection);
        }

        // The sections have no window padding, so their headers run from edge to edge.
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var visible = ImGui.BeginChild("##sections", Vector2.Zero);
        ImGui.PopStyleVar();
        if (visible)
        {
            // The other types show only the raw fields.
            switch (item)
            {
                case SystemObject obj:
                    systemObjectPage.Draw(obj, sceneSection);
                    break;
                case Zone zone:
                    zonePage.Draw(zone, sceneSection);
                    break;
                case Nebula or AsteroidField:
                    fieldPage.Draw(item, sceneSection);
                    break;
                case LightSource light:
                    lightPage.Draw(light, sceneSection);
                    break;
                case Ship ship:
                    shipPage.Draw(ship);
                    break;
                case Equipment equipment:
                    equipmentPage.Draw(equipment);
                    break;
                case StarSystem system:
                    starSystemPage.Draw(system);
                    break;
                // A [system] of universe.ini, for example of a new system that the mod has not saved.
                case SectionRef section when window.Session?.Edits.IsSystemSection(section) == true:
                    systemEntryPage.Draw(section);
                    break;
                // A base and its parts have the pages of the bases (section F of the bases design).
                case SectionRef section when window.Session?.Edits.IsBaseSection(section) == true:
                    basePage.Draw(section);
                    break;
                case SectionRef section when window.Session is { } owner && BaseSectionPage.Shows(owner.Edits, section):
                    baseSectionPage.Draw(section);
                    break;
                case BaseMarket market:
                    basePage.DrawMarket(market);
                    break;
                // A [Voice] of a voices file has the voice page (section F.1 of the dialogue design).
                case SectionRef section when window.Session is { } owner && VoicePage.Shows(owner.Edits, section):
                    voicePage.Draw(section);
                    break;
                // A [Sound] of a voices file has the comm line page, and a [Sound] of a sounds file has the sound page.
                case SectionRef section when window.Session is { } owner && CommLinePage.Shows(owner.Edits, section):
                    commLinePage.Draw(section);
                    break;
                case SectionRef section when window.Session is { } owner && SoundPage.Shows(owner.Edits, section):
                    soundPage.Draw(section);
                    break;
                // Each section of a base scene file has the base scene page. Only the [CharacterEncounter] shows all of it.
                case SectionRef section when window.Session is { } owner && BaseScenePage.Shows(owner.Edits, section):
                    baseScenePage.Draw(section);
                    break;
                // A section of a nebula file or an asteroid field file has the plain rows of the nebula page.
                case SectionRef section when window.Session is { } owner && FieldPage.ShowsSection(owner.Edits, section):
                    fieldPage.DrawSection(section);
                    break;
                case SectionRef section:
                    schemaPage.Draw(section);
                    break;
                case ThnRef or ThnEventSet or CutsceneRoot:
                    thnPage.Draw(item);
                    break;
                case AssetRef asset:
                    // A model file or a prop group of the Assets panel (section 6.3 of the M23 design).
                    assetPage.Draw(asset);
                    break;
            }

            if (item is not (SectionRef or ThnRef or ThnEventSet or CutsceneRoot or AssetRef or BaseMarket))
            {
                rawFields.Draw(item);
            }

            // The raw INI block is the last section of each page that edits sections (decision D115).
            var (rawKey, rawSections) = RawSections(item, sceneSection);
            rawBlock.Raw(rawSections, rawKey);
        }

        ImGui.EndChild();
    }

    /// <summary>
    /// Draws the header block: the kind glyph, the name and the nickname with a copy button at the left, and the
    /// read-only chip and the item menu at the right.
    /// </summary>
    private void Header(object item, ObjectKind kind)
    {
        var scale = ImGuiHelper.Scale;
        var min = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var max = min + new Vector2(width, MathF.Truncate(HeaderHeight * scale));
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, ImGui.GetColorU32(EditorTheme.Section));
        drawList.AddRectFilled(new Vector2(min.X, max.Y - 1), max, ImGui.GetColorU32(EditorTheme.SectionLine));

        var padding = MathF.Truncate(HeaderPaddingX * scale);
        var centerY = MathF.Truncate((min.Y + max.Y) / 2);
        var right = Buttons(item, new Vector2(max.X - padding, centerY));

        // The glyph is centered on its visible shape, in a square of its size.
        var font = ImGuiHelper.Roboto;
        var glyphSize = MathF.Round(GlyphSize * scale);
        var glyph = font.GetFontBaked(glyphSize).FindGlyph(kind.Icon);
        var glyphCenter = new Vector2(min.X + padding + glyphSize / 2, centerY);
        font.RenderChar(drawList, glyphSize,
            glyphCenter - new Vector2(glyph.X0 + glyph.X1, glyph.Y0 + glyph.Y1) / 2, kind.Abgr, kind.Icon);

        var cutscene = window.Cutscenes.Describe(item);
        var nickname = cutscene?.Identifier ?? Nickname(item) ?? "";
        var name = cutscene?.Title ?? item switch
        {
            AssetRef asset => assetPage.Title(asset),
            BaseMarket market => $"Market of {(window.Session?.ItemName(market.Entry) is { Length: > 0 } baseName ? baseName : market.Base)}",
            _ => window.Session?.ItemName(item),
        };
        var title = !string.IsNullOrEmpty(name) ? name : nickname.Length > 0 ? nickname : item.GetType().Name;
        // A long title or nickname ends with "..." before the chip.
        var x = min.X + padding + glyphSize + MathF.Truncate(GlyphGap * scale);
        var titleSize = MathF.Round(EditorTheme.TitleSize * scale);
        var titleY = min.Y + MathF.Truncate(TitleTop * scale);
        TextFit.AddText(drawList, font, titleSize, new Vector2(x, titleY), ImGui.GetColorU32(EditorTheme.TextBright),
            title, right - x);

        // The nickname is in the monospace font. That font has no icons, so the copy button uses Roboto. The nickname
        // leaves room for the button.
        if (nickname.Length > 0)
        {
            var mono = ImGuiHelper.SystemMonospace;
            var monoSize = MathF.Round(NicknameSize * scale);
            var lineY = titleY + titleSize + MathF.Truncate(LineGap * scale);
            var gap = MathF.Truncate(ItemGap * scale);
            var buttonSize = new Vector2(monoSize + 4 * scale, monoSize);
            var nicknameWidth = TextFit.AddText(drawList, mono, monoSize, new Vector2(x, lineY),
                ImGui.GetColorU32(EditorTheme.TextDim), nickname, right - x - gap - buttonSize.X);
            var buttonX = x + nicknameWidth + gap;
            if (nicknameWidth > 0 && buttonX + buttonSize.X <= right)
            {
                ImGui.SetCursorScreenPos(new Vector2(buttonX, lineY));
                if (FlatButton($"{EditorIcons.Copy}##copy-nickname", buttonSize, EditorTheme.CaptionSize))
                {
                    ImGui.SetClipboardText(nickname);
                }

                ImGui.SetItemTooltip("Copy the nickname");
            }
        }

        ImGui.SetCursorScreenPos(new Vector2(min.X, max.Y));
    }

    /// <summary>
    /// Draws the item menu button and the read-only chip from the right edge to the left, centered on
    /// <paramref name="anchor"/>. Returns the left edge of the chip, so the title stops before it.
    /// </summary>
    private float Buttons(object item, Vector2 anchor)
    {
        var scale = ImGuiHelper.Scale;
        var height = ImGui.GetFrameHeight();
        var menuWidth = ToolbarItems.IconWidth;
        var menuMin = new Vector2(anchor.X - menuWidth, anchor.Y - MathF.Truncate(height / 2));
        ImGui.SetCursorScreenPos(menuMin);
        if (FlatButton($"{EditorIcons.EllipsisV}##more", new Vector2(menuWidth, height), EditorTheme.BodySize))
        {
            ImGui.OpenPopup("##item-menu");
        }

        ImGui.SetItemTooltip("More");
        if (ImGui.BeginPopup("##item-menu"))
        {
            EditorTheme.PushMenuColors();
            ItemMenu(item);
            EditorTheme.PopMenuColors();
            ImGui.EndPopup();
        }

        // The chip: "Editing in <mod>" with a pen glyph, or a lock glyph and "Read-only", in the caption size.
        var drawList = ImGui.GetWindowDrawList();
        var font = ImGuiHelper.Roboto;
        var fontSize = MathF.Round(EditorTheme.CaptionSize * scale);
        var (text, tooltip, editing) = Chip(item);
        var textSize = font.CalcTextSizeA(fontSize, float.MaxValue, 0, text);
        var chipSize = new Vector2(MathF.Ceiling(textSize.X) + 2 * MathF.Truncate(ChipPaddingX * scale),
            MathF.Truncate(ChipHeight * scale));
        var chipMin = new Vector2(menuMin.X - MathF.Truncate(ItemGap * scale) - chipSize.X,
            anchor.Y - MathF.Truncate(chipSize.Y / 2));
        drawList.AddRectFilled(chipMin, chipMin + chipSize,
            ImGui.GetColorU32(editing ? EditorTheme.AccentStrong : EditorTheme.Strip), ChipRounding * scale);
        var textOffset = (chipSize - textSize) / 2;
        drawList.AddText(font, fontSize,
            chipMin + new Vector2(MathF.Truncate(textOffset.X), MathF.Truncate(textOffset.Y)),
            ImGui.GetColorU32(editing ? EditorTheme.TextBright : EditorTheme.Label), text);
        ImGui.SetCursorScreenPos(chipMin);
        ImGui.InvisibleButton("##chip", chipSize);
        ImGui.SetItemTooltip(tooltip);
        return chipMin.X - MathF.Truncate(ItemGap * scale);
    }

    /// <summary>
    /// The text and the tooltip of the chip: "Editing in &lt;mod&gt;" when the rows of the item can edit the active
    /// mod, or "Read-only" with the reason.
    /// </summary>
    private (string Text, string Tooltip, bool Editing) Chip(object item)
    {
        if (item is ThnRef or ThnEventSet or CutsceneRoot)
        {
            var cutscene = window.Session;
            var why = cutscene?.NoEditReason ?? item switch
            {
                ThnRef element => cutscene?.Edits.CutsceneReadOnlyReason(element),
                ThnEventSet set => cutscene?.Edits.CutsceneReadOnlyReason(set.Path),
                _ => cutscene?.Edits.CutsceneReadOnlyReason(((CutsceneRoot)item).Path),
            };
            if (why == null && cutscene?.Edits.ActiveMod is { } active)
            {
                return ($"{EditorIcons.Pen}  Editing in {active.Id}",
                    $"The edits go into the mod '{active.Id}' as a THN patch. A blue label marks a value that the " +
                    "mod changes.", true);
            }

            return ($"{EditorIcons.Lock}  Read-only", why ?? "No mod is active, so the profile is read-only.", false);
        }

        if (item is AssetRef)
        {
            return ($"{EditorIcons.Images}  Asset", "A model file or a prop group of the Assets panel. A prop group of the " +
                                                    "active mod has Rename and Delete on its page.", false);
        }

        var session = window.Session;
        var reason = session?.NoEditReason;
        var section = SectionOf(item);
        if (reason == null && section != null && session!.Edits.Get(section) is { } view)
        {
            reason = FieldBinding.SectionLockText(session.Edits, section, view);
        }

        if (session == null || section == null)
        {
            reason ??= IsSceneItem(item) || item is StarSystem
                ? "The edit view has no section for this item, so the editor cannot change it."
                : "The editor edits ships, equipment, goods, markets, and the objects, zones, lights, nebulae, " +
                  "asteroid fields and settings of star systems.";
        }
        else if (reason == null)
        {
            var mod = session.Edits.ActiveMod!.Id;
            return ($"{EditorIcons.Pen}  Editing in {mod}",
                $"The edits go into the mod '{mod}' as patches. A blue label marks a value that the mod sets.", true);
        }

        return ($"{EditorIcons.Lock}  Read-only", reason, false);
    }

    /// <summary>
    /// A note above the sections when the active mod waits for a decision: a mod in the OpenLancer repo needs one
    /// confirmation for each session (decision D5), and the unsaved edits of an earlier session wait for a restore or a
    /// discard.
    /// </summary>
    private void Banner()
    {
        if (window.Session is not { Edits.ActiveMod: { } mod } session)
        {
            return;
        }

        string message;
        string button;
        Action action;
        if (session.Edits.HasRecovery)
        {
            message = $"The mod '{mod.Id}' has unsaved edits of an earlier session.";
            button = "Restore or discard...";
            action = window.Edits.OfferRecovery;
        }
        else if (session.NeedsRepoConfirmation && session.Edits.CanEdit)
        {
            message = $"The mod '{mod.Id}' is part of the OpenLancer repo at {session.RepoRoot}. Its files are tracked " +
                      "files.";
            button = "Allow edits for this session";
            action = () => session.RepoEditsAllowed = true;
        }
        else
        {
            return;
        }

        Strip("##banner", () =>
        {
            ImGui.TextColored(EditorTheme.Warning, EditorIcons.ExclamationTriangle.ToString());
            ImGui.SameLine();
            ImGui.TextWrapped(message);
            if (ImGui.Button(button))
            {
                action();
            }
        });
    }

    /// <summary>
    /// The problems of the scene that are not about one key of the section of the item, above the sections. For
    /// example, the scene does not show a section that the system loaded without. A problem about one key shows below
    /// the row of the key.
    /// </summary>
    private void SceneProblems(SectionRef section)
    {
        var problems = window.Scene.Problems(section).Where(p => p.Key == null).ToList();
        if (problems.Count > 0)
        {
            Strip("##problems", () => problems.ForEach(PropertyGrid.ProblemText));
        }
    }

    /// <summary>The settings key and the sections of the raw block of the page of an item. No section for an item whose
    /// page edits no section.</summary>
    /// <param name="sceneSection">The section of an object, a zone, a light, a nebula or a field of the open system, or
    /// null.</param>
    private (string Key, IReadOnlyList<SectionRef> Sections) RawSections(object item, SectionRef? sceneSection) => item switch
    {
        SystemObject or Zone or LightSource => (item.GetType().Name, sceneSection == null ? [] : [sceneSection]),
        // The section of the item and the section of its zone (section 10.1 of the M22 design). Then the sections of its
        // file (section F of the fields design).
        Nebula or AsteroidField => (item.GetType().Name,
            new[] { sceneSection, SceneItems.ZoneOf(item) is { } zone ? window.SectionOf(zone) : null }
                .OfType<SectionRef>().Concat(fieldPage.FileSectionsOf(item, sceneSection)).ToList()),
        StarSystem system => (nameof(StarSystem), starSystemPage.RawSections(system)),
        Ship ship => (nameof(Ship), shipPage.RawSections(ship)),
        Equipment equipment => (nameof(Equipment), equipmentPage.RawSections(equipment)),
        // The page of a base scene shows each section of its file (section F.1 of the dialogue design).
        SectionRef section when window.Session is { } owner &&
                                BaseScenePage.RawSections(owner.Edits, section) is { } scene => (BaseScenePage.RawKey, scene),
        SectionRef section => ($"Section.{section.Id.Type}", [section]),
        BaseMarket market => ("BaseMarket", basePage.MarketSections(market)),
        _ => ("", []),
    };

    /// <summary>The section of an item for the chip and the checks of the page. It is the section of
    /// <see cref="EditorWindow.SectionOf"/>, or the <c>[Base]</c> of the market of a base. The market is no section of its
    /// own, so the menus do not revert or copy the <c>[Base]</c> for it.</summary>
    private SectionRef? SectionOf(object item) => item is BaseMarket market ? market.Entry : window.SectionOf(item);

    /// <summary>
    /// The number of errors of the section that block the save, above the sections (section 11.2 of the M21 design). The
    /// rows and the strips show each error.
    /// </summary>
    private void SaveErrors(SectionRef section)
    {
        if (window.Session is not { Edits.ActiveMod: not null } session || session.Edits.Get(section) is not { } view)
        {
            return;
        }

        var errors = SaveErrorCount(session.Edits, section, view);
        if (errors > 0)
        {
            Strip("##save-errors", () => ImGui.TextColored(EditorTheme.Error,
                $"{EditorIcons.ExclamationTriangle}  {(errors == 1 ? "1 error blocks" : $"{errors} errors block")} the save."));
        }
    }

    /// <summary>
    /// The number of errors of a section that block the save. Each section counts the errors of the data lists. A section
    /// that the active mod adds or changes also counts the errors of the field checks and of the component checks. The
    /// component checks give the errors of a zone nickname and of a <c>[system]</c> of <c>universe.ini</c>. An error
    /// that the base game has too does not count (the key rule, decision D508 of the console filter design).
    /// </summary>
    internal static int SaveErrorCount(EditSession edits, SectionRef section, SectionView view)
    {
        bool Blocks(Diagnostic problem) => problem.Severity == DiagnosticSeverity.Error && !edits.IsBaseGameProblem(problem);

        var errors = edits.CheckLists(section).Count(Blocks);
        if (view.IsChanged)
        {
            errors += edits.Check(section).Concat(Data.Editing.Scene.ObjectComponents.Checks(edits, section)).Count(Blocks);
        }

        return errors;
    }

    /// <summary>
    /// The component checks of a section without a components strip. Such a section is a <c>[Base]</c>, a
    /// <c>[system]</c>, a <c>[locked_gates]</c> section, a zone, or a section of a base file or of <c>mBases.ini</c>.
    /// The base checks tell, for example, that no object docks with a base, that a door leads to a room that the base
    /// does not have, or that a fixture names no character before it. The checks of the universe tell, for example,
    /// that no jump gate leads to a system, or that a system names no file. A gate lock warns when it names no jump
    /// gate or jump hole. A zone gives the error of a nickname that another zone has, and a lane zone warns when it
    /// does not cover its trade lane.
    /// </summary>
    private void CheckStrip(SectionRef section)
    {
        if (window.Session is not { } session ||
            !section.Id.Type.Equals("Base", StringComparison.OrdinalIgnoreCase) &&
            !section.Id.Type.Equals("system", StringComparison.OrdinalIgnoreCase) &&
            !section.Id.Type.Equals("locked_gates", StringComparison.OrdinalIgnoreCase) &&
            !section.Id.Type.Equals("zone", StringComparison.OrdinalIgnoreCase) &&
            !session.Edits.IsBaseFile(section.Path) && !session.Edits.IsMBasesFile(section.Path))
        {
            return;
        }

        var problems = Data.Editing.Scene.ObjectComponents.Checks(session.Edits, section);
        if (problems.Count > 0)
        {
            Strip("##section-checks", () =>
            {
                foreach (var problem in problems)
                {
                    PropertyGrid.ProblemText(problem);
                }
            });
        }
    }

    /// <summary>A strip with padding above the sections, for a note or a warning.</summary>
    private static void Strip(string id, Action content)
    {
        var padding = MathF.Truncate(BannerPadding * ImGuiHelper.Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleColor(ImGuiCol.ChildBg, EditorTheme.Strip);
        if (ImGui.BeginChild(id, Vector2.Zero, ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysUseWindowPadding))
        {
            content();
        }

        ImGui.EndChild();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    /// <summary>The nickname of an item, the zone nickname of a nebula or a field, or the key of a section, or
    /// null.</summary>
    private static string? Nickname(object item) => item switch
    {
        SectionRef section => section.Id.Key ?? section.Id.ToString(),
        AssetRef asset => asset.Id,
        BaseMarket market => market.Base,
        _ => SceneItems.Nickname(item),
    };

    /// <summary>True for an item of a system with a section in the system file. These are the objects, zones, lights,
    /// nebulae and asteroid fields.</summary>
    private static bool IsSceneItem(object item) =>
        item is SystemObject or Zone or LightSource or Nebula or AsteroidField;

    private void ItemMenu(object item)
    {
        var section = window.SectionOf(item);
        if (MenuItems.Item(EditorIcons.Clone, "New from template...", window.CopyReason(section), EditorWindow.CopyTip))
        {
            window.NewFromTemplate(section!);
        }

        if (MenuItems.Item(EditorIcons.Undo, "Revert", window.RevertReason(section), EditorWindow.RevertTip))
        {
            window.Revert(section!);
        }
        // Duplicate, Rename and Delete of an item of the open system (milestone M3). Rename starts the field of its
        // Hierarchy row.
        if (IsSceneItem(item))
        {
            window.SceneEdits.ItemMenu(item);
        }

        ImGui.Separator();
        var nickname = Nickname(item);
        if (MenuItems.Item(EditorIcons.Copy, "Copy nickname", nickname == null ? MenuItems.NoNickname : null))
        {
            ImGui.SetClipboardText(nickname!);
        }

        var name = window.Session?.ItemName(item) ?? "";
        if (MenuItems.Item(EditorIcons.Copy, "Copy name", name.Length == 0 ? MenuItems.NoName : null))
        {
            ImGui.SetClipboardText(name);
        }

        ImGui.Separator();
        if (MenuItems.Item(EditorIcons.CompressArrowsAlt, "Frame in Scene",
                window.Scene.Contains(item) ? null : "The Scene does not show this item. Open its system first."))
        {
            window.Scene.Focus(item);
        }
    }

    /// <summary>A button with no fill and no border until the mouse is over it.</summary>
    private static bool FlatButton(string label, Vector2 size, float fontSize)
    {
        EditorTheme.PushFlatButtonColors();
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
        ImGui.PushFont(null, fontSize);
        var clicked = ImGui.Button(label, size);
        ImGui.PopFont();
        ImGui.PopStyleVar(2);
        EditorTheme.PopFlatButtonColors();
        return clicked;
    }
}
