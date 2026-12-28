using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Tasks;

/// <summary>A project of the fake.</summary>
public sealed class FakeProject
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Team { get; init; }

    public bool IsArchived { get; set; }

    public bool IsDeleted { get; set; }
}

/// <summary>A task of the fake.</summary>
public sealed class FakeTask
{
    public required string Id { get; init; }

    public string? ClientId { get; init; }

    public string Content { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? DueDate { get; set; }

    public int Priority { get; set; } = 4;

    public string ProjectId { get; set; } = "1";

    /// <summary>Set by a person in MatDo: "complete" then moves the date and leaves it open.</summary>
    public string? Recurrence { get; set; }

    /// <summary>What was ticked off when, the newest last.</summary>
    public List<(DateTimeOffset At, string? DueDate, string? NextDue)> Completions { get; } = [];

    public int Ticks => Completions.Count;

    public bool IsCompleted { get; set; }

    public bool IsDeleted { get; set; }
}

/// <summary>
/// A MatDo in this process, field by field like the real one (its docs/APP-API.md, <c>Api/AppsApi.cs</c> and <c>Services/Apps</c>, state of origin/main): the sign-in of a
/// device, projects with unique names, tasks with their <c>clientId</c>. Nothing here ever leaves the machine.
/// </summary>
public sealed class FakeMatDo : IAsyncDisposable
{
    private readonly WebApplication _web;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string Device, string Account, string? Decision)> _codes = [];
    private readonly Dictionary<string, (string Device, string Account)> _keys = [];
    private long _next = 40;

    private FakeMatDo(WebApplication web) => _web = web;

    public string Address => _web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    /// <summary>Method, path, header and body of everything that was asked.</summary>
    public ConcurrentQueue<(string Request, string Authorization, string Body)> Asked { get; } = new();

    public List<FakeProject> Projects { get; } = [new() { Id = "1", Name = "Eingang" }];

    public List<FakeTask> Tasks { get; } = [];

    public IEnumerable<FakeTask> Live => Tasks.Where(t => !t.IsDeleted);

    /// <summary>The id of the account whoever confirms is signed in with.</summary>
    public string Account { get; set; } = "7";

    /// <summary>The time of MatDo; it may be a little off (<see cref="Drift"/>).</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    public TimeSpan Drift { get; set; }

    /// <summary>The keys that work.</summary>
    public IReadOnlyCollection<string> Keys => _keys.Keys;

    /// <summary>The names of the devices in "Verbundene Apps".</summary>
    public IReadOnlyList<string> Devices => [.. _keys.Values.Select(k => k.Device)];

    /// <summary>Answers instead, before anything is done; null for the usual answer.</summary>
    public Func<HttpContext, IResult?>? Answer { get; set; }

    /// <summary>Answers instead, after it was done: the answer that gets lost.</summary>
    public Func<HttpContext, IResult?>? After { get; set; }

    /// <summary>A MatDo that takes the call and says nothing before <paramref name="until"/> ends.</summary>
    public static IResult Silence(Task until) => new Silent(until);

    /// <summary>Waits until a call of this kind has arrived.</summary>
    public async Task ArrivedAsync(string start)
    {
        for (var i = 0; i < 400 && Calls(start).Count == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.NotEmpty(Calls(start));
    }

    public static async Task<FakeMatDo> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var web = builder.Build();
        var fake = new FakeMatDo(web);
        web.Run(async http => await (await fake.HandleAsync(http)).ExecuteAsync(http));
        await web.StartAsync();
        return fake;
    }

    /// <summary>"Erlauben" or "Ablehnen" for every code that waits.</summary>
    public void Decide(bool allow)
    {
        lock (_lock)
        {
            foreach (var code in _codes.Keys.ToList())
            {
                _codes[code] = _codes[code] with { Decision = allow ? "allowed" : "denied", Account = Account };
            }
        }
    }

    /// <summary>"Trennen" under "Verbundene Apps".</summary>
    public void Disconnect()
    {
        lock (_lock)
        {
            _keys.Clear();
        }
    }

    public FakeProject AddProject(string name, string? team = null)
    {
        lock (_lock)
        {
            var project = new FakeProject { Id = NextId(), Name = name, Team = team };
            Projects.Add(project);
            return project;
        }
    }

    /// <summary>The calls of a kind (<c>POST tasks</c>), the newest last.</summary>
    public List<string> Calls(string start) => [.. Asked.Where(a => a.Request.StartsWith(start, StringComparison.Ordinal)).Select(a => a.Request)];

    /// <summary>The bodies of a kind of call.</summary>
    public List<JsonNode> Bodies(string start) => [.. Asked.Where(a => a.Request.StartsWith(start, StringComparison.Ordinal)).Select(a => JsonNode.Parse(a.Body)!)];

    /// <summary>An error as MatDo writes it.</summary>
    public static IResult Error(int status, string error, string message, string? field = null) => Results.Json(new { error, message, field }, statusCode: status);

    public async ValueTask DisposeAsync() => await _web.DisposeAsync();

    private async Task<IResult> HandleAsync(HttpContext http)
    {
        using var reader = new StreamReader(http.Request.Body);
        var text = await reader.ReadToEndAsync();
        var path = http.Request.Path.Value!;
        const string Root = "/api/apps/v1/";
        var short_ = path.StartsWith(Root, StringComparison.Ordinal) ? path[Root.Length..] : path;
        Asked.Enqueue((http.Request.Method + " " + short_, http.Request.Headers.Authorization.ToString(), text));
        if (Answer?.Invoke(http) is { } instead)
        {
            return instead;
        }

        IResult usual;
        lock (_lock)
        {
            usual = path.StartsWith(Root, StringComparison.Ordinal)
                ? Do(http, short_, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject())
                : Results.Text("<html>MatDo</html>", "text/html", statusCode: 404);
        }

        return After?.Invoke(http) ?? usual;
    }

    private IResult Do(HttpContext http, string path, JsonObject body)
    {
        var call = http.Request.Method + " " + path;
        if (call == "POST device/start")
        {
            var code = "dc_" + Guid.NewGuid().ToString("N");
            _codes[code] = (body["deviceName"]!.GetValue<string>(), Account, null);
            return Results.Json(new { deviceCode = code, userCode = "WXYZ-1234", verificationUrl = Address + "/Account/Apps/Link?code=WXYZ-1234", interval = 3, expiresIn = 600 });
        }

        if (call == "POST device/poll")
        {
            var code = body["deviceCode"]!.GetValue<string>();
            if (!_codes.TryGetValue(code, out var waiting))
            {
                return Error(400, "expired_token", "Der Code ist abgelaufen.");
            }

            if (waiting.Decision is null)
            {
                return Error(428, "authorization_pending", "Warte auf die Bestätigung.");
            }

            _codes.Remove(code);
            if (waiting.Decision == "denied")
            {
                return Error(400, "access_denied", "Abgelehnt.");
            }

            // the same person, client and name: the old device ends
            foreach (var old in _keys.Where(k => k.Value.Device == waiting.Device && k.Value.Account == waiting.Account).Select(k => k.Key).ToList())
            {
                _keys.Remove(old);
            }

            var token = "mdo_only-for-this-test-" + Guid.NewGuid().ToString("N");
            _keys[token] = (waiting.Device, waiting.Account);
            return Results.Json(new { token, accountName = "Anna" });
        }

        var bearer = http.Request.Headers.Authorization.ToString();
        if (!bearer.StartsWith("Bearer ", StringComparison.Ordinal) || !_keys.TryGetValue(bearer[7..], out var key))
        {
            return Error(401, "unauthorized", "Bitte neu anmelden.");
        }

        var parts = path.Split('/');
        return (http.Request.Method, parts[0], parts.Length) switch
        {
            ("GET", "me", 1) => Results.Json(new { id = key.Account, name = "Anna " + key.Account, email = "anna@example.test", timeZone = "Europe/Berlin", language = "de", today = "2026-06-15" }),
            ("GET", "changes", 1) => Results.Json(new
            {
                full = true,
                projects = Projects.Where(p => !p.IsDeleted).Select(p => new { id = p.Id, name = p.Name, isInbox = p.Id == "1", isArchived = p.IsArchived, teamId = p.Team is null ? null : "9", teamName = p.Team, sections = Array.Empty<object>() }),
                labels = Array.Empty<object>(),
                tasks = Live.Select(Json),
                deleted = Array.Empty<object>(),
                cursor = "1.a",
            }),
            ("GET", "projects", 3) => Project(parts[1]) is null ? NotFound() : Results.Json(Array.Empty<object>()),
            ("POST", "projects", 1) => MakeProject(body["name"]!.GetValue<string>()),
            ("POST", "tasks", 1) => MakeTask(body),
            ("PATCH", "tasks", 2) => WithTask(parts[1], t => Apply(t, body)),
            ("POST", "tasks", 3) when parts[2] == "complete" => WithTask(parts[1], t =>
            {
                if (t.IsCompleted)
                {
                    return null;
                }

                // a repeating one stays open and moves on, with every call anew
                var next = t.Recurrence is null ? null : DateOnly.Parse(t.DueDate!, CultureInfo.InvariantCulture).AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                t.Completions.Add((Clock.GetUtcNow() + Drift, t.DueDate, next));
                (t.IsCompleted, t.DueDate) = (next is null, next ?? t.DueDate);
                return null;
            }),
            ("POST", "tasks", 3) when parts[2] == "reopen" => WithTask(parts[1], t =>
            {
                if (t.IsCompleted)
                {
                    // a finished task keeps the date it has now
                    t.IsCompleted = false;
                    if (t.Completions.Count > 0 && t.Completions[^1].NextDue is null)
                    {
                        t.Completions.RemoveAt(t.Completions.Count - 1);
                    }

                    return null;
                }

                // an open one only while it stands on the date its newest tick moved it to: it goes back
                if (t.Completions.Count == 0 || t.Completions[^1].NextDue is null || t.Completions[^1].NextDue != t.DueDate)
                {
                    return Error(409, "cannot_reopen", "Das geht nicht.");
                }

                t.DueDate = t.Completions[^1].DueDate;
                t.Completions.RemoveAt(t.Completions.Count - 1);
                return null;
            }),
            ("DELETE", "tasks", 2) => WithTask(parts[1], t =>
            {
                t.IsDeleted = true;
                return Results.NoContent();
            }),
            _ => NotFound(),
        };
    }

    private static IResult NotFound() => Error(404, "not_found", "Das gibt es nicht.");

    /// <summary>A project with the tasks that are in it now, as "Projekt löschen" does: one that was moved before lives on.</summary>
    public void Delete(FakeProject project)
    {
        lock (_lock)
        {
            project.IsDeleted = true;
            foreach (var task in Tasks.Where(t => t.ProjectId == project.Id))
            {
                task.IsDeleted = true;
            }
        }
    }

    private FakeProject? Project(string id) => Projects.FirstOrDefault(p => p.Id == id && !p.IsDeleted);

    private IResult MakeProject(string name)
    {
        if (Projects.Any(p => p.Id != "1" && !p.IsDeleted && p.Team is null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            return Error(422, "invalid", "Diesen Namen gibt es schon.", "name");
        }

        var project = new FakeProject { Id = NextId(), Name = name };
        Projects.Add(project);
        return Results.Json(new { id = project.Id, name }, statusCode: 201);
    }

    private IResult MakeTask(JsonObject body)
    {
        var clientId = body["clientId"]?.GetValue<string>();
        if (clientId is not null && Tasks.FirstOrDefault(t => t.ClientId == clientId) is { } known)
        {
            return known.IsDeleted ? NotFound() : Results.Json(Json(known), statusCode: 200);
        }

        var task = new FakeTask { Id = NextId(), ClientId = clientId };
        if (Apply(task, body) is { } refused)
        {
            return refused;
        }

        Tasks.Add(task);
        return Results.Json(Json(task), statusCode: 201);
    }

    private IResult WithTask(string id, Func<FakeTask, IResult?> change) =>
        Live.FirstOrDefault(t => t.Id == id) is { } task ? change(task) ?? Results.Json(Json(task)) : NotFound();

    private IResult? Apply(FakeTask task, JsonObject body)
    {
        // what is refused changes nothing
        if (body.ContainsKey("content") && string.IsNullOrWhiteSpace(body["content"]?.GetValue<string>()))
        {
            return Error(422, "invalid", "Der Titel fehlt.", "content");
        }

        if (body.ContainsKey("projectId"))
        {
            var id = body["projectId"]!.GetValue<string>();
            if (Project(id) is null)
            {
                return Error(422, "invalid", "Dieses Projekt gibt es nicht.", "projectId");
            }

            task.ProjectId = id;
        }

        if (body.ContainsKey("content"))
        {
            task.Content = Cut(body["content"]!.GetValue<string>().Trim(), 500);
        }

        if (body.ContainsKey("description"))
        {
            // the whole text is replaced: nothing of what stood there stays by itself
            task.Description = body["description"]?.GetValue<string>().Trim() is { Length: > 0 } text ? Cut(text, 10_000) : null;
        }

        if (body.ContainsKey("dueDate"))
        {
            task.DueDate = body["dueDate"]?.GetValue<string>();
            task.Recurrence = task.DueDate is null ? null : task.Recurrence;
        }

        if (body.ContainsKey("priority"))
        {
            task.Priority = body["priority"]!.GetValue<int>();
        }

        return null;
    }

    private static object Json(FakeTask t) => new
    {
        id = t.Id, projectId = t.ProjectId, content = t.Content, description = t.Description, priority = t.Priority, dueDate = t.DueDate, recurrence = t.Recurrence, isCompleted = t.IsCompleted, labels = Array.Empty<string>(),
        completions = Enumerable.Reverse(t.Completions).Select((c, i) => new { id = (t.Completions.Count - i).ToString(CultureInfo.InvariantCulture), at = c.At, by = "Anna", dueDate = c.DueDate, nextDue = c.NextDue }),
    };

    private static string Cut(string text, int length) => text.Length > length ? text[..length] : text;

    private string NextId() => (++_next).ToString(CultureInfo.InvariantCulture);

    private sealed class Silent(Task until) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            await Task.WhenAny(until, Task.Delay(Timeout.Infinite, httpContext.RequestAborted));
            httpContext.Response.StatusCode = 503;
        }
    }
}
