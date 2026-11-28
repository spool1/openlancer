namespace OpenLancer.Data.Editing;

/// <summary>
/// The line of a text key in a section, for example the <c>ids_name</c> of an <c>[Object]</c>. A new text can go to
/// lines of different keys: the <c>strid_name</c> of a <c>[Base]</c> and the <c>ids_name</c> of its station keep one
/// placeholder (see <see cref="ItemEdits.SetText"/>).
/// </summary>
/// <param name="Section">The section of the line.</param>
/// <param name="Key">The text key of the line, for example <c>strid_name</c>.</param>
public readonly record struct TextLine(SectionRef Section, string Key);
