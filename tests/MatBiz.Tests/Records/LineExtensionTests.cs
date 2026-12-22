using System.Text.Json;
using MatBiz.Contracts.Extensions;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Records;

/// <summary>
/// Extra fields at the lines of documents (K-13): <c>findone.serial</c> on lines that move goods, <c>findtwo.remark</c> on invoices; which apply,
/// the errors by the name of the field, and the stricter check when a document is finalised.
/// </summary>
[Collection(RecordsCollection.Name)]
public sealed class LineExtensionTests(RecordsFactory app)
{
    private static readonly LineContext Line = new("sales.invoice", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 2m);

    [DatabaseFact]
    public async Task Extensions_apply_by_document_type_and_by_moving_goods()
    {
        var company = RecordsFactory.NewCompany();
        var admin = TestActors.Admin(company);

        Assert.Equal(["findone.serial"], await IdsAsync(admin, new LineScope("sales.delivery", MovesGoods: true)));
        Assert.Equal(["findtwo.remark"], await IdsAsync(admin, new LineScope("sales.invoice", MovesGoods: false)));
        Assert.Equal(["findone.serial", "findtwo.remark"], await IdsAsync(admin, new LineScope("sales.invoice", MovesGoods: true)));
        Assert.Empty(await IdsAsync(admin, new LineScope("sales.offer", MovesGoods: false)));

        // a module that is off brings none; without a company there are none
        await app.WhileOffAsync(company, FindOneModule.ModuleKey, async () =>
            Assert.Equal(["findtwo.remark"], await IdsAsync(admin, new LineScope("sales.invoice", MovesGoods: true))));
        Assert.Empty(await IdsAsync(TestActors.System(null), new LineScope("sales.invoice", MovesGoods: true)));

        // the fields and the printed line come from the extension
        await app.AsAsync(admin, async sp =>
        {
            var serial = sp.GetRequiredService<ILineExtensions>().For(new LineScope("sales.delivery", true)).Single();
            var data = JsonSerializer.SerializeToElement(new { serial = "A-17" });
            var field = Assert.Single(await serial.FieldsAsync(Line, data, CancellationToken.None));
            Assert.Equal(("serial", "A-17", true), (field.Key, field.Value, field.Required));
            Assert.Equal("SN A-17", await serial.PrintTextAsync(Line, data, CancellationToken.None));
        });
    }

    [DatabaseFact]
    public async Task Errors_come_back_by_field_name()
    {
        var admin = TestActors.Admin(RecordsFactory.NewCompany());
        var data = Data(("findtwo.remark", new { text = "viel zu lang hier" }), ("findone.serial", new { serial = "  B-2 " }));

        var result = await ValidateAsync(admin, new LineScope("sales.invoice", true), data, LineStage.Draft);
        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal("ext.findtwo.remark.text", error.Key);
        Assert.Equal(("findtwo.Error.TooLong", "10"), (error.Value.TextKey, Assert.Single(error.Value.Args)));

        // the other extension cleaned its data; data of an extension that does not apply stay as they came
        Assert.Equal("B-2", result.Data["findone.serial"].GetProperty("serial").GetString());
        var other = await ValidateAsync(admin, new LineScope("sales.delivery", true), data, LineStage.Draft);
        Assert.True(other.Succeeded);
        Assert.Equal("viel zu lang hier", other.Data["findtwo.remark"].GetProperty("text").GetString());
    }

    [DatabaseFact]
    public async Task An_extension_may_refuse_on_commit_what_it_lets_pass_in_a_draft()
    {
        var admin = TestActors.Admin(RecordsFactory.NewCompany());
        var scope = new LineScope("sales.delivery", true);

        var draft = await ValidateAsync(admin, scope, null, LineStage.Draft);
        Assert.True(draft.Succeeded);
        Assert.Empty(draft.Data);

        var commit = await ValidateAsync(admin, scope, null, LineStage.Commit);
        Assert.False(commit.Succeeded);
        Assert.Equal("findone.Error.SerialMissing", commit.Errors["ext.findone.serial.serial"].TextKey);

        var complete = await ValidateAsync(admin, scope, Data(("findone.serial", new { serial = "C-3" })), LineStage.Commit);
        Assert.True(complete.Succeeded);
        Assert.Equal("C-3", complete.Data["findone.serial"].GetProperty("serial").GetString());
    }

    private Task<IReadOnlyList<string>> IdsAsync(BizActor actor, LineScope scope) =>
        app.AsAsync(actor, sp => Task.FromResult<IReadOnlyList<string>>([.. sp.GetRequiredService<ILineExtensions>().For(scope).Select(e => e.Id)]));

    private Task<LineExtensionsResult> ValidateAsync(BizActor actor, LineScope scope, IReadOnlyDictionary<string, JsonElement>? data, LineStage stage) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<ILineExtensions>().ValidateAllAsync(scope, Line, data, stage));

    private static Dictionary<string, JsonElement> Data(params (string Id, object Value)[] parts) =>
        parts.ToDictionary(p => p.Id, p => JsonSerializer.SerializeToElement(p.Value), StringComparer.Ordinal);
}
