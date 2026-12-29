using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using Dockhaven.Models;
using Dockhaven.Services.Notifications;

namespace Dockhaven.Services.Mcp;

/// <summary>The running app's side: listens on the user's pipe only while MCP is on and at least one tool is on, answers through <see cref="McpServer"/>. Logs tool names only, never what was asked or answered.</summary>
internal sealed class McpHost : IMcpBackend, IDisposable
{
    private readonly ApplicationPreferences _preferences;
    private readonly McpServer _server;
    private CancellationTokenSource? _running;

    public McpHost(ApplicationPreferences preferences)
    {
        _preferences = preferences;
        _server = new McpServer(this, () => _preferences.Current.Mcp ?? new McpSettings());
        preferences.Changed += (_, _) => Sync();
        Sync();
    }

    private void Sync()
    {
        var clean = McpPermissions.Clean(_preferences.Current.Mcp);
        var on = clean.Enabled && clean.Tools is { Count: > 0 };
        if (on && _running is null)
        {
            _running = new CancellationTokenSource();
            var token = _running.Token;
            _ = Task.Run(() => ListenAsync(() => McpTransport.CreateServer(), ServeAsync, AppLog.Write, TimeSpan.FromSeconds(2), token));
            AppLog.Write("MCP server on");
        }
        else if (!on && _running is not null) { _running.Cancel(); _running = null; AppLog.Write("MCP server off"); }
    }

    /// <summary>Waits for one client after another, each on its own pipe. The pipe's name, the log and the pause are given, so a test needs none of the real ones.</summary>
    internal static async Task ListenAsync(Func<NamedPipeServerStream> create, Func<NamedPipeServerStream, CancellationToken, Task> serve,
        Action<string> log, TimeSpan retry, CancellationToken token)
    {
        var said = false; // the same failure comes back at every retry (all four pipes taken, say): say it once
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = create();
                said = false;
                await pipe.WaitForConnectionAsync(token);
                _ = Task.Run(() => serve(pipe, token), token);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                pipe?.Dispose();
                if (!said) log("MCP pipe: " + ex.Message);
                said = true;
                await Task.Delay(retry, token).ContinueWith(_ => { });
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken token)
    {
        using (pipe)
        {
            var reader = new StreamReader(pipe, new UTF8Encoding(false));
            var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            try
            {
                while (await McpTransport.ReadLineAsync(reader, McpServer.MaxMessageBytes * 2, token) is { } line)
                    if (await _server.HandleAsync(line, token) is { } reply) await writer.WriteLineAsync(reply);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    public async Task<bool> ConfirmAsync(string tool, string description, CancellationToken token)
    {
        AppLog.Write("MCP asks: " + tool);
        // The dialog counts its own 60 seconds and closes itself; no answer is a no.
        return await AskAsync(Application.Current.Dispatcher,
            () => McpPermissions.Decide(McpPermissions.Clean(_preferences.Current.Mcp), tool) == McpDecision.Off,
            over => GlassDialog.ConfirmWithin(UiText.Get("McpAskTitle"), _ => UiText.Format("McpAskText", description), 60, over,
                UiText.Get("McpAllow"), UiText.Get("McpDeny")),
            token);
    }

    /// <summary>
    /// Puts the question on the window thread, unless the call was cancelled before its turn. <paramref name="ask"/> shows it and
    /// is told when there is nothing left to ask: the call was cancelled, or <paramref name="over"/>.
    /// </summary>
    internal static async Task<bool> AskAsync(Dispatcher window, Func<bool> over, Func<Func<bool>, bool> ask, CancellationToken token) =>
        await window.InvokeAsync(() => ask(() => token.IsCancellationRequested || over()), DispatcherPriority.Normal, token).Task
        && !token.IsCancellationRequested;

    public async Task<string> RunAsync(string tool, JsonObject arguments, bool approved, CancellationToken token)
    {
        AppLog.Write("MCP runs: " + tool);
        var app = (App)Application.Current;
        return await OnWindowThread(app.Dispatcher, () => app.FeaturePreferences.Current.Mcp, tool, () => Execute(app, tool, arguments), token, approved);
    }

    /// <summary>
    /// Runs the call on the window thread. A call cancelled while it waited is taken out of the queue, and the tool is looked up
    /// again when its turn comes: since it was asked for it may have been switched off, or set to "ask" while no question was
    /// answered for this call (<paramref name="approved"/>).
    /// </summary>
    internal static Task<string> OnWindowThread(Dispatcher window, Func<McpSettings?> settings, string tool, Func<string> execute,
        CancellationToken token, bool approved = false) =>
        window.InvokeAsync(() => McpPermissions.Decide(McpPermissions.Clean(settings()), tool) switch
        {
            McpDecision.Off => throw new McpToolException(McpServer.SwitchedOff),
            McpDecision.Ask when !approved => throw new McpAskFirstException(),
            _ => execute()
        }, DispatcherPriority.Normal, token).Task;

    private static string Execute(App app, string tool, JsonObject arguments)
    {
        var dock = app.FeatureDock ?? throw new McpToolException("The dock is not ready.");
        var settings = app.FeaturePreferences.Current;
        string Arg(string name) => arguments[name]?.GetValue<string>() ?? "";
        switch (tool)
        {
            case "list_pinned_apps":
                return string.Join("\n", dock.PinnedPrograms().Select(p => $"{p.Name} | {p.Path}")) is { Length: > 0 } pins ? pins : "(none)";
            case "list_workspaces":
                return string.Join("\n", (settings.Workspaces ?? []).Select(w => $"{w.Id} | {w.Name}")) is { Length: > 0 } list ? list : "(none)";
            case "list_installed_apps":
                return string.Join("\n", (AppList.Cached ?? []).Take(300).Select(a => $"{a.Id} | {a.Name}")) is { Length: > 0 } apps ? apps : "(the app list is still loading, try again)";
            case "search_apps":
            {
                var query = Arg("query");
                var found = (AppList.Cached ?? []).Where(a => a.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(10).Select(a => $"{a.Id} | {a.Name}").ToList();
                return found.Count == 0 ? "(no match)" : string.Join("\n", found);
            }
            case "read_notifications":
                return string.Join("\n---\n", NotificationFeed.Shared.Items.OrderByDescending(n => n.Arrived).Take(20).Select(n => $"{n.Arrived:g} | {n.AppId} | {n.Title} | {n.Body}")) is { Length: > 0 } text ? text : "(no notifications)";
            case "pin_app":
            {
                var app2 = (AppList.Cached ?? []).FirstOrDefault(a => a.Id == Arg("id")) ?? throw new McpToolException("Unknown app id. Use list_installed_apps.");
                var target = app2.PinTarget;
                if (target is null || !ShortcutPolicy.Allowed(target)) throw new McpToolException("This app cannot be pinned.");
                dock.PinSearchResult(target, app2.Name);
                return "Pinned " + app2.Name;
            }
            case "open_workspace":
            {
                var workspace = Workspaces.Find(settings.Workspaces, Arg("id")) ?? throw new McpToolException("No such workspace. Use list_workspaces.");
                app.RunWorkspace(workspace.Id, openAgain: false);
                return "Opening " + workspace.Name;
            }
            case "open_quick_search":
                QuickSearchWindow.Toggle();
                return "Quick Search opened";
            default:
                throw new McpToolException("Unknown tool");
        }
    }

    public void Dispose() { _running?.Cancel(); _running = null; }
}
