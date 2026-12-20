using Immutive.StructuralView.Editing;

#if WINFORMS
namespace Immutive.StructuralView.WinForms;
#else
namespace Immutive.StructuralView.Wpf;
#endif

public sealed partial class StructureGrid
{
    // The root owns the session subscription. A child has its own selection and clipboard rectangle.
    // 通知は最上位の表だけが購読する。選択範囲と貼り付け先は子表ごとに独立させる。
    private StructureGrid? containerGrid, child;
    private string? childAddress;
    private bool InCommit => committing || child?.InCommit == true;
    private bool Waiting => queued || containerGrid is { } owner && (owner.refreshing || owner.Waiting);

    private (int Row, int Col)? TablePosition()
    {
        if (childAddress == null) return null;
        for (int r = 0; r < data.Length; r++)
            for (int c = 0; c < data[r].Length; c++)
                if (At(r, c)?.Address == childAddress) return (r, c);
        return null;
    }

    private bool Activate()
    {
        if (refreshing || Waiting || editing >= 0) return false;
        var (row, col) = Position();
        if (At(row, col) is not { Table: not null, Access.Focusable: true } item)
            return OpenCurrentGroup() != null;

        var grid = OpenTable(row, col, item);
        for (int r = 0; r < grid.data.Length; r++)
            for (int c = 0; c < grid.data[r].Length; c++)
                if (grid.At(r, c)?.Access.Focusable == true)
                {
                    grid.ReturnFocus(r, c);
                    return true;
                }
        grid.Focus();
        return true;
    }

    private StructureGrid OpenTable(int row, int col, StructureEditor.Entry item)
    {
        if (child != null && childAddress == item.Address) return child;
        CloseTable();
        childAddress = item.Address;
        child = new StructureGrid { ui = ui, paste = paste, containerGrid = this, detach = () => { } };
        child.InstallMenu();
        child.Render(item.Table!);
        MountTable(row, col, child);
        return child;
    }

    private void CloseTable(bool focus = false)
    {
        if (child == null) return;
        var grid = child;
        var position = focus ? TablePosition() : null;
        child = null;
        childAddress = null;
        grid.queued = true; // Discard lost-focus callbacks during teardown. 破棄時のフォーカス移動では入力を確定しない。
        UnmountTable();
        grid.Dispose();
        if (position is { } pos && detach != null && !refreshing) ReturnFocus(pos.Row, pos.Col);
    }

    private string TableTitle(int row, int col) => $"{At(row, col)!.Label} · {ui.Row} {row + 1}";

    private Action? RestoreCurrent()
    {
        if (refreshing || Waiting || editing >= 0) return null;
        var (row, col) = Position();
        var entry = At(row, col);
        return entry?.Cell is { Access.CanEdit: true } cell && (cell.IsChanged || cell.IsInvalid)
            ? entry.Revert : null;
    }
}
