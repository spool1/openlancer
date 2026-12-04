using System;
using System.Collections.Generic;
using OpenLancer.Data.Editing;
using OpenLancer.Data.IO;
using OpenLancer.Editor.Dialogs;
using OpenLancer.Editor.Editing;
using OpenLancer.Studio.Commands;

namespace OpenLancer.Editor.Inspector;

/// <summary>
/// The question before the first edit of a file that other items use, in one selection (owner decision O31, section F
/// of the fields design). Two or more nebulae or asteroid fields can use one file, as Unity renderers share a material.
/// An edit of such a file changes each of them. So the first edit of the file in the Inspector asks, with the text of
/// the agent confirmation. Yes runs the edit, and Cancel changes nothing. Later edits of the same file in the same
/// selection run at once. Another selection asks again.
/// </summary>
/// <remarks>The question holds the edit. An edit of a text field, a drag or a picker changes nothing until the field
/// ends and the user answers (see <see cref="Gesture"/> and <see cref="AskFirstGesture"/>). A checkbox, a choice, a
/// button and the raw INI block of each such section ask in the same way (see <see cref="Run"/>).</remarks>
/// <param name="selection">Gives the selection of the editor.</param>
/// <param name="sectionOf">Gives the section of a selection, or null. The question does not name a user of the file
/// that is the selection.</param>
/// <param name="show">Shows a question: the title, the message, the buttons and the cancel action (see
/// <see cref="ChoiceDialog.Show"/>).</param>
internal sealed class SharedFileQuestion(Func<object?> selection, Func<object?, SectionRef?> sectionOf,
    Action<string, string, IReadOnlyList<Choice>, Action?> show)
{
    /// <summary>The title of the question.</summary>
    internal const string Title = "Change a shared file";

    /// <summary>The last sentence of the question.</summary>
    internal const string Ask = "Change the shared file?";

    // The files that the user agreed to change in the selection confirmedIn.
    private readonly HashSet<string> confirmed = new(VfsPath.Comparer);
    private object? confirmedIn;

    /// <summary>
    /// The message of the question before an edit of a section, or null when the edit runs at once. An edit runs at once
    /// when the file of the section has one user or none. It also runs at once when the user agreed to change the file
    /// in this selection.
    /// </summary>
    public string? QuestionOf(EditSession edits, SectionRef section)
    {
        var selected = selection();
        if (!Equals(selected, confirmedIn))
        {
            confirmed.Clear();
            confirmedIn = selected;
        }

        if (confirmed.Contains(section.Path) ||
            VolumeCommands.SharedQuestion(edits, section.Path, sectionOf(selected)) is not { } text)
        {
            return null;
        }

        return $"{text}\n\n{Ask}";
    }

    /// <summary>
    /// The edit of a field of a bound key. The key can be in a file that other items use, and the user did not agree to
    /// change the file in this selection. Then it is an <see cref="AskFirstGesture"/>: the edit holds its text and asks
    /// when the field ends. Else it is the live edit, which shows each change at once.
    /// </summary>
    /// <param name="edits">The edit view, or null without an open profile.</param>
    /// <param name="startText">The text of the field at the start, as the live edit gives it.</param>
    /// <param name="live">Opens the live edit.</param>
    /// <param name="warn">Gets the message when the edit after the yes keeps nothing.</param>
    public FieldGesture Gesture(EditSession? edits, FieldBinding field, string startText, Func<FieldGesture> live,
        Action<string> warn) =>
        edits != null && QuestionOf(edits, field.Section) is { } question
            ? new AskFirstGesture(field.FieldKey, startText, live, apply => Show(field.Section, question, apply), warn)
            : live();

    /// <summary>
    /// Runs an edit of a section at once. When the section is in a file that other items use, it shows the question
    /// first (see <see cref="QuestionOf"/>). Yes then runs the edit.
    /// </summary>
    /// <param name="edits">The edit view, or null without an open profile.</param>
    /// <param name="interactive">False when the editor cannot ask a question, for example when the window closes. Then
    /// an edit that must ask keeps nothing.</param>
    /// <param name="apply">Runs the edit.</param>
    /// <returns>Why the edit keeps nothing, or null when it ran or asked.</returns>
    public string? Run(EditSession? edits, SectionRef section, bool interactive, Action apply)
    {
        if (edits == null || QuestionOf(edits, section) is not { } question)
        {
            apply();
            return null;
        }

        if (!interactive)
        {
            return AskFirstGesture.NoQuestion;
        }

        Show(section, question, apply);
        return null;
    }

    /// <summary>Shows the question of <see cref="QuestionOf"/>. Yes records the file for the selection and runs the
    /// edit. Cancel and Escape change nothing.</summary>
    /// <param name="question">The message that <see cref="QuestionOf"/> gave.</param>
    /// <param name="apply">Runs the edit.</param>
    public void Show(SectionRef section, string question, Action apply)
    {
        var selected = selection();
        show(Title, question,
        [
            new Choice("Yes", () =>
            {
                if (Equals(selected, confirmedIn))
                {
                    confirmed.Add(section.Path);
                }

                apply();
            }),
            new Choice("Cancel", () => { }),
        ], null);
    }
}
