using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace Dighouse;

/// What the Windows app asks of Windows for files and the clipboard, asked of the Linux desktop through Avalonia: files
/// dropped on a place, the file pickers, and the clipboard. One copy, so every screen does it the same way.
public static class Files
{
    /// Take files dropped on this control: hovering(true) while they are over it, then dropped with their paths.
    public static void AcceptDrops(Control target, Action<bool> hovering, Func<IReadOnlyList<string>, Task> dropped)
    {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (Paths(e).Count == 0) { e.DragEffects = DragDropEffects.None; return; }
            e.DragEffects = DragDropEffects.Copy;
            hovering(true);
        });
        target.AddHandler(DragDrop.DragLeaveEvent, (_, _) => hovering(false));
        target.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            hovering(false);
            if (Paths(e) is { Count: > 0 } paths) await dropped(paths);
        });
    }

    static List<string> Paths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];

    static List<FilePickerFileType>? Types(string[] extensions) => extensions.Length == 0 || extensions.Contains("*") ? null :
        [new FilePickerFileType(string.Join(", ", extensions)) { Patterns = extensions.Select(x => "*" + x).ToList() }];

    /// One file, of these kinds (".tif", ".laz"; none or "*" for any).
    public static async Task<string?> PickOne(params string[] extensions)
    {
        if (App.Window is not { } window) return null;
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = false, FileTypeFilter = Types(extensions) });
        return chosen.FirstOrDefault()?.TryGetLocalPath();
    }

    /// Any number of files, of any kind.
    public static async Task<IReadOnlyList<string>> PickMany()
    {
        if (App.Window is not { } window) return [];
        var chosen = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
        return chosen.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    /// Where to save a new file, suggested by name and kind (".zip").
    public static async Task<string?> SaveAs(string suggested, string kind, string extension)
    {
        if (App.Window is not { } window) return null;
        var file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggested, DefaultExtension = extension.TrimStart('.'),
            FileTypeChoices = [new FilePickerFileType(kind) { Patterns = ["*" + extension] }],
        });
        return file?.TryGetLocalPath();
    }
}

/// The clipboard.
public static class Clip
{
    public static void Copy(string text) => _ = App.Window?.Clipboard?.SetTextAsync(text);
}
