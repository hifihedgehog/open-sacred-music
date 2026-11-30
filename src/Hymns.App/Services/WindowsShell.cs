using Hymns.Core.Text;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace Hymns.App.Services;

/// <summary>Windows features that need the window: share sheet, clipboard, file pickers.</summary>
public sealed class WindowsShell
{
    Window? window;
    Action<DataRequest>? pendingShare;
    nint hwnd;

    public void Attach(Window w)
    {
        window = w;
        hwnd = WindowNative.GetWindowHandle(w);
        var dtm = DataTransferManagerInterop.GetForWindow(hwnd);
        dtm.DataRequested += (_, e) =>
        {
            var deferral = e.Request.GetDeferral();
            try { pendingShare?.Invoke(e.Request); }
            finally { pendingShare = null; deferral.Complete(); }
        };
    }

    public nint Hwnd => hwnd;

    // ---------------- share ----------------
    public async Task ShareFileAsync(string fileName, byte[] bytes, string title, string? description = null, bool image = false)
    {
        var file = await TempFileAsync(fileName, bytes);
        pendingShare = req =>
        {
            req.Data.Properties.Title = title;
            if (description != null) req.Data.Properties.Description = description;
            req.Data.SetStorageItems([file]);
            if (image) req.Data.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
        };
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    public void ShareLink(string title, Uri url, string? text = null)
    {
        pendingShare = req =>
        {
            req.Data.Properties.Title = title;
            req.Data.SetWebLink(url);
            req.Data.SetText(text ?? $"{title} — {url}");
        };
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    public void ShareText(string title, string text)
    {
        pendingShare = req => { req.Data.Properties.Title = title; req.Data.SetText(text); };
        DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }

    // ---------------- clipboard ----------------
    public async Task CopyImageAsync(byte[] png)
    {
        var file = await TempFileAsync("hymn-picture.png", png);
        var dp = new DataPackage();
        dp.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
        Clipboard.SetContent(dp);
        Clipboard.Flush();
    }

    public static void CopyText(string text)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
        Clipboard.Flush();
    }

    // ---------------- pickers ----------------
    public async Task<string?> PickSaveFileAsync(string suggestedName, string description, string extension, PickerLocationId start = PickerLocationId.DocumentsLibrary)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = start, SuggestedFileName = CleanFileName(suggestedName) };
        picker.FileTypeChoices.Add(description, [extension]);
        InitializeWithWindow.Initialize(picker, hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync(IEnumerable<string> extensions, bool multiple = true)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, ViewMode = PickerViewMode.List };
        foreach (var e in extensions) picker.FileTypeFilter.Add(e);
        InitializeWithWindow.Initialize(picker, hwnd);
        if (multiple) return (await picker.PickMultipleFilesAsync())?.Select(f => f.Path).ToList() ?? [];
        var one = await picker.PickSingleFileAsync();
        return one == null ? [] : [one.Path];
    }

    public async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, hwnd);
        return (await picker.PickSingleFolderAsync())?.Path;
    }

    static async Task<StorageFile> TempFileAsync(string name, byte[] bytes)
    {
        var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetTempPath());
        var sub = await folder.CreateFolderAsync("Hymns", CreationCollisionOption.OpenIfExists);
        var f = await sub.CreateFileAsync(CleanFileName(name), CreationCollisionOption.ReplaceExisting);
        await FileIO.WriteBytesAsync(f, bytes);
        return f;
    }

    public static string CleanFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Replace('“', '\'').Replace('”', '\'').Trim();
        return string.IsNullOrWhiteSpace(name) ? L.T("Hymn") : name;
    }
}
