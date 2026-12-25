using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Assistant;

/// <summary>A question the fake got.</summary>
/// <param name="Request">Method and path.</param>
/// <param name="Authorization">The header.</param>
/// <param name="Body">The JSON as it came.</param>
public sealed record AiQuestion(string Request, string Authorization, string Body)
{
    public JsonElement Json { get; } = JsonDocument.Parse(Body).RootElement;

    public string Model => Json.GetProperty("model").GetString()!;

    /// <summary>What the person asked, without the instructions.</summary>
    public string User => Json.GetProperty("messages")[1].GetProperty("content") is { ValueKind: JsonValueKind.String } text ? text.GetString()! : string.Empty;

    public string System => Json.GetProperty("messages")[0].GetProperty("content").GetString()!;
}

/// <summary>A language model in this process that says what a test wants, with the API of OpenAI. Nothing here ever leaves the machine.</summary>
public sealed class FakeAi : IAsyncDisposable
{
    /// <summary>The key of the tests.</summary>
    public const string Key = "sk-only-for-this-test-4711";

    private readonly WebApplication _web;

    private FakeAi(WebApplication web) => _web = web;

    public string Address => _web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/v1";

    public ConcurrentQueue<AiQuestion> Asked { get; } = new();

    /// <summary>What the model says.</summary>
    public string Says { get; set; } = "Vielen Dank f\u00fcr Ihre Anfrage.";

    /// <summary>Answers instead; null for the usual answer.</summary>
    public Func<HttpContext, AiQuestion, IResult?>? Answer { get; set; }

    public static async Task<FakeAi> StartAsync(string? says = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var web = builder.Build();
        var ai = new FakeAi(web);
        ai.Says = says ?? ai.Says;
        web.Run(async http =>
        {
            using var reader = new StreamReader(http.Request.Body, Encoding.UTF8);
            var question = new AiQuestion(http.Request.Method + " " + http.Request.Path, http.Request.Headers.Authorization.ToString(), await reader.ReadToEndAsync());
            ai.Asked.Enqueue(question);
            await (ai.Answer?.Invoke(http, question) ?? Completion(ai.Says)).ExecuteAsync(http);
        });
        await web.StartAsync();
        return ai;
    }

    /// <summary>An answer of the API.</summary>
    public static IResult Completion(string text, string model = "test-model-7", string finish = "stop") => Results.Text(new JsonObject
    {
        ["model"] = model,
        ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text }, ["finish_reason"] = finish }),
        ["usage"] = new JsonObject { ["prompt_tokens"] = 120, ["completion_tokens"] = 30 },
    }.ToJsonString(), "application/json", Encoding.UTF8);

    public async ValueTask DisposeAsync() => await _web.DisposeAsync();
}

/// <summary>The test classes that share one app with the module assistant.</summary>
[CollectionDefinition(Name)]
public sealed class AssistantCollection : ICollectionFixture<PurchasingFactory>
{
    public const string Name = "assistant";
}

internal static class AssistantKit
{
    /// <summary>The API of the module.</summary>
    public const string Api = "/api/apps/v1/assistant/";

    /// <summary>A picture: a PNG that is one from beginning to end, with a comment in it that is nobody's business.</summary>
    public static byte[] Scan { get; } =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        .. Chunk("IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 0, 0, 0, 0]), .. Chunk("tEXt", Encoding.ASCII.GetBytes("Author\0Erika Geheim")), .. Chunk("IDAT", [0x78, 0x9C, 0x63, 0, 0, 0, 1, 0, 1]), .. Chunk("IEND", []),
    ];

    /// <summary>A company with the module on and an administrator of it.</summary>
    public static async Task<(TestCompany Company, BizActor Admin)> AssistedAsync(this PurchasingFactory app, string name = "Assistent")
    {
        var (company, admin) = await app.CompanyAsync(name);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Assistant, true));
        return (company, admin);
    }

    /// <summary>Connects the installation with <paramref name="address"/>, as an administrator does on the page.</summary>
    public static Task ConnectAsync(this PurchasingFactory app, string address, string? key = FakeAi.Key, string? model = null) => app.AsAsync(TestActors.Administrator(), async sp =>
    {
        var connection = sp.GetRequiredService<AiConnectionService>();
        await connection.SaveAsync(new AiConnectionInput(address, key, model, (await connection.GetAsync()).Revision));
    });

    public static Task DisconnectAsync(this PurchasingFactory app) => app.AsAsync(TestActors.Administrator(), sp => sp.GetRequiredService<AiConnectionService>().DisconnectAsync());

    /// <summary>Everything the app writes to its log from now on.</summary>
    public static CapturedLog Listen(this PurchasingFactory app)
    {
        var log = new CapturedLog();
        app.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        return log;
    }

    private static byte[] Chunk(string name, byte[] content) => [0, 0, 0, (byte)content.Length, .. Encoding.ASCII.GetBytes(name), .. content, 0, 0, 0, 0];
}
