using System.Windows.Controls;

namespace ReTasked.Editor;

public sealed class TimelineList : ListBox
{
    public void SelectRows(IEnumerable<object> rows) => SetSelectedItems(rows);
}
