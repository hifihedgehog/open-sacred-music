using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Hymns.App.Services;

/// <summary>Drives one score viewer (a WebView2 showing Web\index.html). The app sends what to draw;
/// the page reports back. Pages are served from private host names mapped to local folders.</summary>
public sealed class ViewerHost
{
    public const string AppHost = "app.hymns", FilesHost = "files.hymns", SeedHost = "seed.hymns";

    readonly WebView2 view;
    readonly AppEnvironment env;
    readonly string mode;
    readonly TaskCompletionSource ready = new();
    readonly Dictionary<int, TaskCompletionSource<JsonObject>> pending = new();
    int nextId = 1;
    static CoreWebView2Environment? sharedEnv;
    static readonly SemaphoreSlim envLock = new(1, 1);

    public event Action<JsonObject>? Message;
    public Task Ready => ready.Task;
    public CoreWebView2? Core => view.CoreWebView2;

    public ViewerHost(WebView2 view, AppEnvironment env, string mode = "main")
    {
        this.view = view;
        this.env = env;
        this.mode = mode;
    }

    public async Task InitializeAsync()
    {
        await envLock.WaitAsync();
        try
        {
            sharedEnv ??= await CoreWebView2Environment.CreateWithOptionsAsync(null, env.WebViewDataFolder, new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required",
            });
        }
        finally { envLock.Release(); }
        await view.EnsureCoreWebView2Async(sharedEnv);
        var core = view.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(AppHost, env.WebFolder, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping(FilesHost, env.DataFolder, CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping(SeedHost, env.SeedFolder, CoreWebView2HostResourceAccessKind.Allow);
        var s = core.Settings;
        s.AreDefaultContextMenusEnabled = false;
        s.AreDevToolsEnabled = System.Diagnostics.Debugger.IsAttached;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.AreBrowserAcceleratorKeysEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        core.WebMessageReceived += OnMessage;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith($"https://{AppHost}/", StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
        };
        core.Navigate($"https://{AppHost}/index.html?mode={mode}");
        await ready.Task;
    }

    void OnMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        JsonObject? msg;
        try { msg = JsonNode.Parse(args.WebMessageAsJson) as JsonObject; } catch { return; }
        if (msg == null) return;
        string type = msg["type"]?.GetValue<string>() ?? "";
        if (type == "ready")
        {
            // The viewer's own words in the app's language, before anything else is sent.
            if (Hymns.Core.Text.L.Count > 0) sender.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "strings", table = Hymns.Core.Text.L.Table }));
            ready.TrySetResult();
            return;
        }
        if (type == "result" && msg["id"] is JsonNode idn && pending.Remove(idn.GetValue<int>(), out var tcs))
        {
            tcs.TrySetResult(msg);
            return;
        }
        Message?.Invoke(msg);
    }

    public void Send(object message)
    {
        if (view.CoreWebView2 == null) return;
        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message, JsonOptions));
    }

    public Task<JsonObject> RequestAsync(Dictionary<string, object?> message)
    {
        int id = nextId++;
        var tcs = new TaskCompletionSource<JsonObject>();
        pending[id] = tcs;
        message["id"] = id;
        Send(message);
        return tcs.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    /// <summary>A picture of the page (title, music, words, credits and pen marks) as PNG bytes.</summary>
    public async Task<byte[]> ExportPngAsync(double scale = 2)
    {
        var r = await RequestAsync(new() { ["type"] = "export", ["scale"] = scale });
        return Convert.FromBase64String(r["base64"]!.GetValue<string>());
    }

    public static string FileUrl(AppEnvironment env, string fullPath)
    {
        if (fullPath.StartsWith(env.SeedFolder, StringComparison.OrdinalIgnoreCase))
            return $"https://{SeedHost}/" + Escape(Path.GetRelativePath(env.SeedFolder, fullPath));
        return $"https://{FilesHost}/" + Escape(Path.GetRelativePath(env.DataFolder, fullPath));
    }

    static string Escape(string rel) => string.Join("/", rel.Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString));

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
