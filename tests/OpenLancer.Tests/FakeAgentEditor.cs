using System;
using OpenLancer.Data.Editing;
using OpenLancer.Data.Export;
using OpenLancer.Editor;
using OpenLancer.Editor.Agent;
using OpenLancer.Editor.Editing;
using OpenLancer.Editor.Logs;
using OpenLancer.Studio.Agent;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Tests;

/// <summary>The editor of the editor host of the agent tools for the tests: a session, the Console, the settings and the
/// state that each test sets.</summary>
internal sealed class FakeAgentEditor : IAgentEditor
{
    public FakeAgentEditor()
    {
        Follow = new AgentFollow(Settings, FollowView);
        FollowView.HasDatabaseRow = section => edits != null && VoiceViews.RowOf(edits, section) != null;
    }

    private EditSession? edits;

    /// <summary>The session of the test. Follow mode follows its changes, as the window makes it do in each
    /// frame.</summary>
    public EditSession? Edits
    {
        get => edits;
        set
        {
            edits = value;
            Follow.Track(value);
        }
    }

    public string? EditReason { get; set; }

    public string? RepoReason { get; set; }

    public string Name(int ids) => ids == 1 ? "Test Name" : "";

    public string InfoText(int ids) => "";

    public AgentSettings Settings { get; } = new();

    public ConsoleLog Log { get; } = new();

    public AgentView View => new("system:Li01", null, null);

    public IAgentViews Views { get; } = new FakeAgentViews();

    public IAgentPlay Play { get; } = new EditorAgentPlay(new AgentPlayToolTests.FakePlayEditor());

    /// <summary>The save of the test, or null for a save that does not start.</summary>
    public Func<SaveOutcome>? Saving { get; set; }

    public SaveOutcome Save() => Saving?.Invoke() ?? SaveOutcome.NotSaved;

    public ValidationState? Validation { get; set; }

    public event Action<ValidationState>? Validated;

    /// <summary>Ends a validation, as the runner of the editor does on the UI thread.</summary>
    public void Validate(ValidationState state)
    {
        Validation = state;
        Validated?.Invoke(state);
    }

    public int ValidatedHandlers => Validated?.GetInvocationList().Length ?? 0;

    /// <summary>The game links of the test.</summary>
    public AgentGames TestGames { get; set; } = new([], [], [], GameLinkWay.Editor);

    public AgentGames Games(OpenLancer.Data.Mods.ModManifest manifest) => TestGames;

    public string? ExportBlock { get; set; }

    public bool Paused { get; set; }

    /// <summary>The views of follow mode. They keep each request.</summary>
    public FakeFollowView FollowView { get; } = new();

    /// <summary>Follow mode over the settings and the views of the test. It follows the changes of
    /// <see cref="Edits"/>.</summary>
    public AgentFollow Follow { get; }
}

/// <summary>An item of the Scene of a test: the item of a section. The real Scene keeps the same item when its section
/// gets a new nickname.</summary>
internal sealed record FakeSceneItem(SectionRef Section);

/// <summary>An item of the Mission tab of a test: the item of a reference of a result. The Scene has no section for
/// it, as the real Scene has none for a mission item.</summary>
internal sealed record FakeMissionItem(string Reference);

/// <summary>The views of follow mode for the tests: the selection, and each request to show an item in the Scene, in the
/// Mission tab or in the Cutscene tab.</summary>
internal sealed class FakeFollowView : IFollowView
{
    public object? Selection { get; set; }

    /// <summary>Each request to show an item in the Scene: the section, the system and the selection flag.</summary>
    public System.Collections.Generic.List<(SectionRef Section, string System, bool Select)> Shown { get; } = [];

    /// <summary>False to act as a Scene that cannot show the system, for example while the game data loads.</summary>
    public bool CanShow { get; set; } = true;

    /// <summary>True to act as a Scene that throws when it shows an item.</summary>
    public bool Fails { get; set; }

    public SectionRef? SectionOf(object? item) => item switch
    {
        SectionRef section => section,
        FakeSceneItem scene => scene.Section,
        _ => null,
    };

    /// <summary>True to act as an editor in prefab mode.</summary>
    public bool InPrefabMode { get; set; }

    /// <summary>Each request to show a mission item: the script, the reference and the selection flag.</summary>
    public System.Collections.Generic.List<(string Script, string Reference, bool Select)> MissionShown { get; } = [];

    /// <summary>False to act as a Mission tab that cannot show the item, for example before the mission run reads the
    /// script.</summary>
    public bool CanShowMission { get; set; } = true;

    public bool ShowInMission(string script, string reference, bool select)
    {
        if (!CanShowMission)
            return false;
        MissionShown.Add((script, reference, select));
        if (select)
            Selection = new FakeMissionItem(reference);
        return true;
    }

    /// <summary>Each request to show a cutscene: the path, the selection and the selection flag.</summary>
    public System.Collections.Generic.List<(string Path, object? Selection, bool Select)> CutsceneShown { get; } = [];

    /// <summary>False to act as a Cutscene tab that cannot open the cutscene, for example while the game data
    /// loads.</summary>
    public bool CanShowCutscene { get; set; } = true;

    /// <summary>Makes the selection, or selects the cutscene, as the Cutscene tab does.</summary>
    public bool ShowInCutscene(string path, object? selection, bool select)
    {
        if (!CanShowCutscene)
            return false;
        CutsceneShown.Add((path, selection, select));
        if (select)
            Selection = selection ?? new OpenLancer.Editor.Cutscene.CutsceneRoot(path);
        return true;
    }

    /// <summary>The new systems that the loaded game data of the test does not have. The Scene shows their save card in
    /// place of an item.</summary>
    public System.Collections.Generic.HashSet<string> NewSystems { get; } = new(System.StringComparer.OrdinalIgnoreCase);

    /// <summary>Each request to show the save card of a new system.</summary>
    public System.Collections.Generic.List<string> SaveCards { get; } = [];

    public bool ShowNewSystem(string system)
    {
        if (!NewSystems.Contains(system))
            return false;
        SaveCards.Add(system);
        return true;
    }

    /// <summary>The sections that have a row in the Database of the test. The fake editor gives the rows of the
    /// category "Voices" of its session.</summary>
    public System.Func<SectionRef, bool> HasDatabaseRow { get; set; } = _ => false;

    /// <summary>False to act as a Database without the game data.</summary>
    public bool CanShowDatabase { get; set; } = true;

    /// <summary>Each request to show a row in the Database.</summary>
    public System.Collections.Generic.List<SectionRef> DatabaseShown { get; } = [];

    public bool ShowInDatabase(SectionRef section)
    {
        if (!CanShowDatabase || !HasDatabaseRow(section))
            return false;
        DatabaseShown.Add(section);
        return true;
    }

    public bool ShowInScene(SectionRef section, string system, bool select)
    {
        if (Fails)
            throw new System.InvalidOperationException("The test Scene fails.");
        if (!CanShow || NewSystems.Contains(system))
            return false;
        Shown.Add((section, system, select));
        if (select)
            Selection = new FakeSceneItem(section);
        return true;
    }
}
