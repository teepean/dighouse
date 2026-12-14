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

/// A bare field on top, a list under it and a foot with a hint: the frame Ctrl+K and Find a chat share.
static class Finder
{
    public static TextBox Field(string placeholder)
    {
        var box = Pieces.Field(placeholder, 16);
        box.BorderThickness = new Thickness(0);
        box.Background = Dighouse.Theme.Clear;
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" }) box.Resources[key] = Dighouse.Theme.Clear;
        box.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0);
        box.Loaded += (_, _) => box.Focus();
        return box;
    }

    public static (double width, double height) Size()
    {
        var window = (App.Window?.Bounds ?? new Rect(0, 0, 1380, 880));
        return (Math.Min(620, Math.Max(420, window.Width - 40)), Math.Min(440, Math.Max(300, window.Height - 40)));
    }

    public static Control Frame(TextBox field, Control? beside, Control list, Control foot)
    {
        var (width, height) = Size();
        var top = Ui.H(10, Glyph.Make("magnifyingglass", 14 * Dighouse.Theme.Scale, color: Dighouse.Theme.Faint), field.Fill(), beside).Margin(16, 0).Size(height: 52);
        return Ui.V(0, top, Pieces.Hairline(), list.Fill(), Pieces.Hairline(), foot).Size(width, height);
    }
}

/// Ctrl+K: jump to any project, chat, find, page or command by typing a few letters.
public sealed class CommandPalette : View
{
    static AppState State => App.State;

    public enum Kinds { Page, Project, Candidate, Chat, Command }

    static string Word(Kinds kind) => kind == Kinds.Page ? "Go to" : kind.ToString();

    public sealed record Item(string Id, Kinds Kind, string Title, string Detail, string Icon, Action Action, string? Blocked = null);

    /// A find as plain words, made in the background. Rows are made only for the few that match.
    sealed record Find(string Path, string Id, string Title, string Detail, string Hay);

    string term = "";
    int picked;
    List<Find> records = [];
    List<Item> rows = [];
    readonly StackPanel list = new() { Spacing = 1, Margin = new Thickness(6) };
    readonly List<Control> faces = [];

    public CommandPalette() => Loaded += async (_, _) =>
    {
        records = await Candidates(State.Store.Projects.ToList());
        if (term.Length > 0) Match();
    };

    static List<Item> Pages()
    {
        var store = State.Store;
        var pages = new List<Item>
        {
            new("home", Kinds.Page, "Home", "", "house", State.GoHome),
            new("newchat", Kinds.Page, "New chat", "Ctrl+N", "square.and.pencil", () => State.NewChat()),
            new("newproject", Kinds.Page, "New project", "Ctrl+Shift+N", "plus.square", () => State.StartProject()),
            new("toolbox", Kinds.Page, "Toolbox", "Ctrl+T", "wrench.and.screwdriver", () => State.Show(Route.Toolbox)),
            new("find", Kinds.Page, "Find a chat by its words", "Ctrl+Shift+F", "magnifyingglass", () => State.FindingChat = true),
            new("tutorial", Kinds.Page, "First project tutorial", "Six steps at Serpent Mound", "dig.trowel", State.StartTutorial),
        };
        pages.AddRange(SettingsSections.All.Select(section => new Item("settings-" + section, Kinds.Page, "Settings: " + section.Title(), "", "gearshape",
            () => { State.SettingsSection = section; State.Show(Route.Settings); })));
        if (store.Current is { } current)
        {
            pages.AddRange(Enum.GetValues<WorkTab>().Select(tab => new Item("tab-" + tab, Kinds.Page, $"{current.Name}: {tab}", "", "rectangle.split.2x1", () =>
            {
                State.Tab = tab;
                State.Route = Route.Chat;
                if (State.Layout == PaneLayout.Chat) State.Layout = PaneLayout.Split;
            })));
        }
        return pages;
    }

    static List<Item> Projects() => State.Store.Projects.Select(p => new Item("p-" + p.Path, Kinds.Project, p.Name, "", "folder", () => State.Open(p))).ToList();

    static List<Item> Chats() => State.Chat.AllChats.Select(c =>
    {
        var project = State.Store.Projects.FirstOrDefault(p => p.Path == c.folder);
        return new Item("c-" + c.thread.Id, Kinds.Chat, c.thread.Label, project?.Name ?? "General chat", "bubble.left", () => State.OpenChat(c.thread, project));
    }).ToList();

    static List<Item> Commands() => SlashCommands.All.Select(c => new Item("s-" + c.Id, Kinds.Command, c.Name, c.Summary, "chevron.right.2", () =>
    {
        if (c.Workflow is not null || c.Id is "review" or "status" or "help" or "goal") State.Route = Route.Chat;
        State.Perform(c, "");
    }, State.Unavailable(c))).ToList();

    static string Hay(string title, string detail, Kinds kind) => (title + " " + detail + " " + Word(kind)).ToLowerInvariant();

    /// The row for a find, made when it matches.
    static Item Row(Find find) => new($"r-{find.Path}-{find.Id}", Kinds.Candidate, find.Title, find.Detail, "mappin", () =>
    {
        if (State.Store.Projects.FirstOrDefault(p => p.Path == find.Path) is not { } project) return;
        if (State.Store.Current?.Path != project.Path) State.Open(project);
        State.ShowRecords(find.Id);
    });

    void Match()
    {
        var words = term.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) rows = Pages().Take(5).Concat(Projects().Take(6)).Concat(Chats().Take(6)).Take(20).ToList();
        else
        {
            int? Score(string title, string hay, Kinds kind, bool blocked)
            {
                if (!words.All(hay.Contains)) return null;
                var lower = title.ToLowerInvariant();
                var order = kind switch { Kinds.Project => 0, Kinds.Candidate => 1, Kinds.Chat => 3, _ => 2 };
                return (lower.StartsWith(words[0]) ? 0 : lower.Contains(words[0]) ? 1 : 2) * 100 + (blocked ? 50 : 0) + order;
            }
            // In the order pages, projects, finds, chats, commands, which breaks ties.
            var before = Pages().Concat(Projects()).ToList();
            var after = Chats().Concat(Commands()).ToList();
            var ranked = new List<(Item item, int score, int n)>();
            for (var n = 0; n < before.Count; n++)
                if (Score(before[n].Title, Hay(before[n].Title, before[n].Detail, before[n].Kind), before[n].Kind, before[n].Blocked is not null) is { } score) ranked.Add((before[n], score, n));
            var finds = records.Select((find, i) => (score: Score(find.Title, find.Hay, Kinds.Candidate, false), i)).Where(f => f.score is not null).OrderBy(f => f.score).ThenBy(f => f.i).Take(40);
            foreach (var (score, i) in finds) ranked.Add((Row(records[i]), score!.Value, before.Count + i));
            for (var n = 0; n < after.Count; n++)
                if (Score(after[n].Title, Hay(after[n].Title, after[n].Detail, after[n].Kind), after[n].Kind, after[n].Blocked is not null) is { } score)
                    ranked.Add((after[n], score, before.Count + records.Count + n));
            rows = ranked.OrderBy(r => r.score).ThenBy(r => r.n).Take(40).Select(r => r.item).ToList();
        }
        picked = Math.Clamp(picked, 0, Math.Max(rows.Count - 1, 0));
        Fill();
    }

    void Fill()
    {
        list.Children.Clear();
        faces.Clear();
        if (rows.Count == 0)
            list.Children.Add(Pieces.EmptyLine("dig.sieve", "Nothing matches. Try a project name, a find such as C-001, or a command such as look.").Margin(10, 0));
        for (var i = 0; i < rows.Count; i++)
        {
            var (item, index) = (rows[i], i);
            var face = new RowButton(Ui.H(10, Glyph.Make(item.Icon, 12.5 * Dighouse.Theme.Scale, color: Dighouse.Theme.Tan).Size(width: 20), Ui.Text(item.Title, 13.5, Ui.Medium, lines: 1),
                Ui.Text(item.Blocked ?? item.Detail, 12, color: item.Blocked is null ? Dighouse.Theme.Dim : Dighouse.Theme.Amber, lines: 1).Fill(), Ui.Text(Word(item.Kind), 11, color: Dighouse.Theme.Faint)),
                index == picked, () => { picked = index; Run(); }) { Height = 34, MinHeight = 34, Opacity = item.Blocked is null ? 1 : 0.6, IsTabStop = false };
            faces.Add(face.Named(item.Title));
            list.Children.Add(face);
        }
    }

    void Move(int by)
    {
        if (rows.Count == 0) return;
        picked = Math.Clamp(picked + by, 0, rows.Count - 1);
        Fill();
        faces[picked].BringIntoView();
    }

    static void Close() => State.Jumping = false;

    void Run()
    {
        if (picked >= rows.Count || rows[picked].Blocked is not null) return;
        var item = rows[picked];
        Close();
        item.Action();
    }

    protected override Control Build()
    {
        var field = Finder.Field("Jump to a project, chat, find, page or command");
        field.Text = term;
        field.TextChanged += (_, _) => { term = field.Text; picked = 0; Match(); };
        field.Preview((_, e) =>
        {
            switch (e.Key)
            {
                case Key.Down: Move(1); e.Handled = true; break;
                case Key.Up: Move(-1); e.Handled = true; break;
                case Key.Enter: Run(); e.Handled = true; break;
                case Key.Escape: Close(); e.Handled = true; break;
            }
        });
        Match();
        var foot = Ui.H(14, Ui.Text("↑↓ to move · Enter to open · Esc to close", 11.5, color: Dighouse.Theme.Faint), Ui.Spacer(), new SecondaryButton("Close", action: Close)).Margin(14, 8);
        return Finder.Frame(field, null, Ui.Scroll(list), foot);
    }

    /// Every candidate in every project, read from the records' front matter.
    static Task<List<Find>> Candidates(List<ProjectRef> projects) => Task.Run(() =>
    {
        var found = new List<Find>();
        foreach (var p in projects)
        {
            var dir = System.IO.Path.Combine(p.Path, "candidates");
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.GetFiles(dir, "*.md").Order(StringComparer.Ordinal))
            {
                string text;
                try { text = File.ReadAllText(file); } catch (IOException) { continue; }
                var head = text.Split("---\n").Skip(1).FirstOrDefault() ?? "";
                var meta = new Dictionary<string, string>();
                foreach (var line in head.Split('\n'))
                {
                    var split = line.IndexOf(": ", StringComparison.Ordinal);
                    if (split < 0 || line[..split] is not ("id" or "name" or "status")) continue;
                    var raw = line[(split + 2)..].Trim();
                    meta[line[..split]] = Json.Parse(raw).Str() ?? raw;
                }
                if (!meta.TryGetValue("id", out var id)) continue;
                var status = meta.GetValueOrDefault("status") ?? "";
                var (title, detail) = ($"{id} {meta.GetValueOrDefault("name") ?? ""}", $"{p.Name} · {Candidate.Labels.GetValueOrDefault(status) ?? status}");
                found.Add(new Find(p.Path, id, title, detail, Hay(title, detail, Kinds.Candidate)));
            }
        }
        return found;
    });
}
