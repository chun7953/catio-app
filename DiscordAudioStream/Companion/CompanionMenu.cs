using System.Windows.Forms;

namespace DiscordAudioStream;

/// <summary>List of programs to choose the mascot, for a menu.</summary>
internal static class CompanionMenu
{
    /// <param name="items">Where they are added.</param>
    /// <param name="programs">From CompanionList.</param>
    /// <param name="select">Called with null to select nothing.</param>
    public static void AddItems(ToolStripItemCollection items, IReadOnlyList<CompanionList.Program> programs, Action<CompanionList.Program?> select)
    {
        List<CompanionList.Program> likely = programs.Where(p => p.IsLikely || IsCurrent(p)).ToList();
        List<CompanionList.Program> others = programs.Except(likely).ToList();
        string header = likely.Count > 0
            ? Language.Pick("Select a mascot that follows the mouse:", "マウスについてくるマスコットを選ぶ:")
            : Language.Pick("Start the mascot first, then open this again", "先に、マスコットのアプリを起動してください");
        _ = items.Add(new ToolStripMenuItem(header) { Enabled = false });
        foreach (CompanionList.Program program in likely)
        {
            _ = items.Add(CreateItem(program, select));
        }
        if (others.Count > 0)
        {
            ToolStripMenuItem othersItem = new(Language.Pick("It's not in the list", "一覧にないとき"));
            ResidentMode.OpenOnHover(othersItem);
            foreach (CompanionList.Program program in others)
            {
                _ = othersItem.DropDownItems.Add(CreateItem(program, select));
            }
            _ = items.Add(new ToolStripSeparator());
            _ = items.Add(othersItem);
        }
        if (Companion.IsSelected)
        {
            ToolStripMenuItem nothingItem = new(Language.Pick("Don't show any mascot", "マスコットを重ねない"));
            nothingItem.Click += (sender, e) => select(null);
            _ = items.Add(new ToolStripSeparator());
            _ = items.Add(nothingItem);
        }
    }

    private static bool IsCurrent(CompanionList.Program program)
    {
        // An update may have moved it to another folder
        return program.File.Equals(Companion.File, StringComparison.OrdinalIgnoreCase)
            || (Companion.IsProgram(program.File) && !File.Exists(Companion.File));
    }

    private static ToolStripMenuItem CreateItem(CompanionList.Program program, Action<CompanionList.Program?> select)
    {
        ToolStripMenuItem item = new(ResidentMode.GetShortTitle(program.Name)) { ToolTipText = program.File, Checked = IsCurrent(program) };
        item.Click += (sender, e) => select(program);
        return item;
    }
}
