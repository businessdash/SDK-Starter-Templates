using System.Collections.ObjectModel;

namespace BdStarter;

/// <summary>What goes above a long list and scrolls with it.</summary>
public sealed record PageHead(Screen Screen);

/// <summary>What goes below it: "Show more".</summary>
public sealed record PageFoot(Screen Screen);

/// <summary>
/// A screen with a list that can get long, as one list: the head, the rows, the foot.
/// That way Windows only makes the rows in sight. A change replaces only the rows that
/// differ, so what's typed in the head, and the keyboard's place, stay.
/// </summary>
public sealed class PageItems : ObservableCollection<object>
{
    public PageItems(Screen screen) : base([new PageHead(screen), new PageFoot(screen)])
    {
    }

    public void Show(IReadOnlyList<object> rows)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            var at = index + 1;
            if (at == Count - 1) Insert(at, rows[index]);
            else if (!Equals(this[at], rows[index])) this[at] = rows[index];
        }

        while (Count > rows.Count + 2) RemoveAt(Count - 2);
    }
}
