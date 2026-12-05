using OpenLancer.Data.Editing;

namespace OpenLancer.Editor.Editing;

/// <summary>
/// The open edit of one field of an Inspector page that the property grid does not bind, for example the Name field of
/// a comm line. The edit belongs to the section where it started. The field of another section does not show its value
/// and does not end it.
/// </summary>
/// <remarks>
/// <para>The page draws the field of each section with an ImGui id of its own, so that ImGui does not give the text of
/// one item to the field of another item. When the field of the section of the edit stops drawing while the edit is
/// open, for example because the selection moved, <see cref="TakeLost"/> gives the edit back. The page then sets it on
/// its own section, as <see cref="FieldEditRouter.EndLost"/> does for the bound fields of the grid, and as Unity does
/// when the selection changes during an edit.</para>
/// </remarks>
/// <typeparam name="T">The value of the field, for example its text.</typeparam>
internal sealed class PageFieldEdit<T>
{
    private SectionRef? section;
    private T start = default!;
    private T value = default!;
    private int lastFrame;

    /// <summary>The value for the field of <paramref name="of"/>: the value of the open edit when it edits that
    /// section, otherwise <paramref name="current"/>.</summary>
    public T ValueOr(SectionRef of, T current) => of.Equals(section) ? value : current;

    /// <summary>Keeps the value of the field of a section while the field is active. The first call starts the edit and
    /// keeps <paramref name="startValue"/>, the value of the item before the edit.</summary>
    public void Active(SectionRef of, T startValue, T current, int frame)
    {
        if (!of.Equals(section))
        {
            section = of;
            start = startValue;
        }

        value = current;
        lastFrame = frame;
    }

    /// <summary>Ends the open edit when it edits <paramref name="of"/>. Call it when the field of the section is not
    /// active.</summary>
    public void End(SectionRef of)
    {
        if (of.Equals(section))
        {
            Clear();
        }
    }

    /// <summary>Ends and gives the open edit when its field was not active in the last frame. Call it once each frame
    /// before the page draws.</summary>
    /// <returns>The section of the edit, the value of the item before the edit and the value of the field, or
    /// null.</returns>
    public (SectionRef Section, T Start, T Value)? TakeLost(int frame)
    {
        if (section is not { } lost || lastFrame >= frame - 1)
        {
            return null;
        }

        var edit = (lost, start, value);
        Clear();
        return edit;
    }

    /// <summary>Ends the open edit without a change.</summary>
    public void Clear()
    {
        section = null;
        start = default!;
        value = default!;
    }
}
