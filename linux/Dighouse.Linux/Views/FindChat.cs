using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
namespace Dighouse;

/// Search every Dighouse chat by its words, and bring back archived ones.
public sealed class FindChatSheet : View
{
    static AppState State => App.State;

    string term = "";
    List<ChatModel.Found> results = [], archive = [];
    bool searching, showArchive;
    int asked;
    readonly StackPanel list = new() { Spacing = 2, Margin = new Thickness(6) };
    readonly Border busy = new();
    TextBlock hint = new();
    SecondaryButton? flip;

    static HashSet<string> Folders => [.. State.Store.Projects.Select(p => p.Path), Paths.General];

    static void Close() => State.FindingChat = false;

    static string Place(ChatModel.Found row) => State.Store.Projects.FirstOrDefault(p => p.Path == row.Folder)?.Name ?? "General chat";

    void Fill()
    {
        list.Children.Clear();
        busy.Child = searching ? new DigIndicator() : null;
        hint.Text = showArchive ? "Archived chats, newest first" : "Chats in every project";
        var rows = showArchive ? archive : results;
        if (rows.Count == 0 && (!searching || term.Length == 0 || showArchive))
            list.Children.Add(Pieces.EmptyLine("dig.sieve", showArchive ? "No archived chats." : term.Length == 0 ? "Type to search chats in every project." : "No chat says that.").Margin(10, 0));
        foreach (var row in rows)
        {
            var words = Ui.V(4, Ui.H(6, Ui.Text(row.Thread.Label, 13.5, Ui.Medium, lines: 1), Ui.Text(Place(row), 12, color: Dighouse.Theme.Faint, lines: 1)).Left(),
                row.Snippet.Length > 0 ? Ui.Text(row.Snippet, 12.5, color: Dighouse.Theme.Dim, lines: 2) : null);
            Control face;
            if (showArchive)
            {
                var restore = new SecondaryButton("Restore", action: async () =>
                {
                    if (await State.Chat.Unarchive(row)) { archive = archive.Where(a => a.Id != row.Id).ToList(); Fill(); }
                });
                face = Ui.Box(Ui.H(10, words.Fill(), restore), Dighouse.Theme.Ink(0.03), 8, new Thickness(10, 8, 10, 8));
            }
            else
            {
                var open = new RowButton(words, action: () => { Close(); State.OpenChat(row.Thread, State.Store.Projects.FirstOrDefault(p => p.Path == row.Folder)); })
                    { Padding = new Thickness(10, 8, 10, 8), Background = Dighouse.Theme.Ink(0.03) };
                face = open.Named(row.Thread.Label);
            }
            list.Children.Add(face);
        }
    }

    async Task Search(string value)
    {
        var mine = ++asked;
        showArchive = false;
        await Task.Delay(300);
        if (mine != asked) return;
        searching = true;
        Fill();
        var found = await State.Chat.Search(value, Folders);
        if (mine != asked) return;
        results = found;
        searching = false;
        Fill();
    }

    protected override Control Build()
    {
        var field = Finder.Field("Find a chat by what was said in it");
        field.Text = term;
        field.TextChanged += (_, _) => { term = field.Text; _ = Search(term); };
        field.Preview((_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } });
        hint = Ui.Text("", 11.5, color: Dighouse.Theme.Faint);
        flip = new SecondaryButton("Archived chats", action: async () =>
        {
            showArchive = !showArchive;
            Later();
            if (showArchive) { archive = await State.Chat.Archived(Folders); Fill(); }
        });
        if (showArchive) flip = new SecondaryButton("Back to search", action: () => { showArchive = false; Later(); });
        Fill();
        var foot = Ui.H(8, hint, Ui.Spacer(), flip, new SecondaryButton("Close", action: Close)).Margin(14, 8);
        return Finder.Frame(field, busy, Ui.Scroll(list), foot);
    }
}
