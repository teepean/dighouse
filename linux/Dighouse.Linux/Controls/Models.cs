using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Dighouse;

/// A scrolling, searchable list of models in the style of the ChatGPT picker.
public static class ModelPicker
{
    /// recent: models picked lately, shown first under "Recent".
    public static Control List(IReadOnlyList<ModelInfo> models, string? current, Action<ModelInfo> pick, IReadOnlyList<string>? recent = null)
    {
        var rows = new StackPanel { Spacing = 1 };
        var search = Pieces.Field("Search", 13);
        void Fill()
        {
            rows.Children.Clear();
            var query = search.Text.Trim();
            var shown = query.Length == 0 ? models : models.Where(m => m.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            var lately = query.Length == 0 ? (recent ?? []).Select(id => models.FirstOrDefault(m => m.Id == id)).OfType<ModelInfo>().ToList() : [];
            // The same row as every other menu, with what the model list says about the model on the right.
            Control Row(ModelInfo model) => Menus.Row(new MenuEntry { Title = model.Name, Note = !model.ReadsImages ? "text only" : ModelInfo.ViaClaudeCode(model.Id) ? "Claude Code" : ModelInfo.Direct(model.Id) ? model.Id.Split('/')[0] : "Codex", Checked = model.Id == current }, () => pick(model));
            if (lately.Count > 1)
            {
                rows.Children.Add(Section("Recent"));
                foreach (var model in lately) rows.Children.Add(Row(model));
                rows.Children.Add(Section("All models"));
            }
            foreach (var model in shown) rows.Children.Add(Row(model));
            if (shown.Count == 0) rows.Children.Add(Ui.Text("No model matches.", 13, color: Theme.Faint).Margin(12));
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var list = new ScrollViewer { Content = rows, MaxHeight = 340, Padding = new Thickness(6, 0, 6, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return Ui.V(6, Ui.Text("Select model", 13, color: Theme.Faint).Margin(12, 4, 12, 0), models.Count > 12 ? search.Margin(6, 0) : null, list).Size(width: 300).Margin(0, 8);
    }

    static Control Section(string title) => Ui.Text(title, 11.5, Ui.Medium, Theme.Faint).Margin(6, 6, 6, 2);

    /// A pill that opens the model list in a popover. Used outside the message box.
    public static Control Pill(string title, IReadOnlyList<ModelInfo> models, string? current, Action<ModelInfo> pick)
    {
        PlainButton? pill = null;
        var face = Ui.Box(Ui.H(4, Ui.Text(title, 12.5), Glyph.Make("chevron.down", 8.5 * Theme.Scale, medium: true)), null, 14, new Thickness(12, 0, 12, 0), Theme.Ink(0.16));
        face.Height = 28;
        pill = new PlainButton(face, () => Menus.Popover(pill!, close => List(models, current, m => { close(); pick(m); })));
        return pill.Named(title);
    }
}
