using MatBiz.Contracts.Client;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Domain;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Items;

/// <summary>
/// The API of the module items under <c>/api/apps/v1/items</c> (V-02): the same services as the pages. Items, their further prices, pictures and
/// variants, the categories and the price of a document line. Changes carry the <c>revision</c> the client saw (<see cref="ApiRevision"/>).
/// </summary>
public sealed class ItemsApi : IModuleApi
{
    /// <summary>The largest body of a picture upload: the picture and the form around it.</summary>
    private const long UploadLimit = ItemImageService.MaxBytes + (64 * 1024);

    public string ModuleId => ModuleIds.Items;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        // ------------------------------------------------------------------------------------------------- categories (before {id})
        module.MapGet("/categories", (CategoryService categories, CancellationToken ct) => Ok(categories.TreeAsync(ct))).RequireRight(ItemsModule.Read);
        module.MapPost("/categories", (CategoryInput input, CategoryService categories, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => categories.GetAsync(id, ct), () => categories.SaveAsync(input, null, create: true, ct), c => $"items/categories/{c.Id}"))
            .RequireRight(ItemsModule.Write);
        module.MapPut("/categories/{id:guid}", (Guid id, CategoryInput input, CategoryService categories, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await categories.SaveAsync(input with { Id = id }, input.Revision, ct: ct)), () => categories.GetAsync(id, ct)))
            .RequireRight(ItemsModule.Write);
        module.MapDelete("/categories/{id:guid}", async (Guid id, CategoryService categories, CancellationToken ct) =>
        {
            await categories.DeleteAsync(id, ct);
            return Results.NoContent();
        }).RequireRight(ItemsModule.Delete);

        // ------------------------------------------------------------------------------------------------- items
        module.MapGet("/defaults", (ItemService items, CancellationToken ct) => Ok(items.DefaultsAsync(ct))).RequireRight(ItemsModule.Read);
        module.MapGet(string.Empty, async (HttpRequest request, ItemService items, CancellationToken ct) =>
        {
            var definition = await items.ListDefinitionAsync(ct);
            return Results.Ok(await items.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        }).RequireRight(ItemsModule.Read);
        module.MapPost(string.Empty, (ItemInput input, ItemService items, CancellationToken ct) =>
            ApiRevision.CreateAsync(input.Id, id => items.GetAsync(id, ct), () => items.CreateAsync(input, ct), i => $"items/{i.Id}"))
            .RequireRight(ItemsModule.Write);
        module.MapGet("/{id:guid}", async (Guid id, ItemService items, CancellationToken ct) =>
            await items.GetAsync(id, ct) is { } item ? Results.Ok(item) : NotFound()).RequireRight(ItemsModule.Read);
        module.MapPut("/{id:guid}", (Guid id, ItemInput input, ItemService items, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await items.UpdateAsync(id, input, input.Revision, ct)), () => items.GetAsync(id, ct)))
            .RequireRight(ItemsModule.Write);
        module.MapDelete("/{id:guid}", (Guid id, [FromBody] ItemRevisionInput? input, ItemService items, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await items.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => items.GetAsync(id, ct)))
            .RequireRight(ItemsModule.Delete);

        // ------------------------------------------------------------------------------------------------- further prices
        module.MapGet("/{id:guid}/prices", async (Guid id, ItemService items, ItemPriceService prices, CancellationToken ct) =>
            await items.GetAsync(id, ct) is null ? NotFound() : Results.Ok(await prices.ListAsync(id, ct))).RequireRight(ItemsModule.Read);
        module.MapPost("/{id:guid}/prices", (Guid id, ItemPriceInput input, ItemPriceService prices, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                async chosen => (await prices.ListAsync(id, ct)).FirstOrDefault(p => p.Id == chosen),
                () => prices.AddAsync(id, input, ct),
                p => $"items/{id}/prices/{p.Id}"))
            .RequireRight(ItemsModule.Write);
        module.MapDelete("/{id:guid}/prices/{priceId:guid}", async (Guid id, Guid priceId, ItemPriceService prices, CancellationToken ct) =>
        {
            if ((await prices.ListAsync(id, ct)).All(p => p.Id != priceId))
            {
                return NotFound();
            }

            await prices.RemoveAsync(priceId, ct);
            return Results.NoContent();
        }).RequireRight(ItemsModule.Write);

        // ------------------------------------------------------------------------------------------------- pictures
        module.MapGet("/{id:guid}/images", async (Guid id, ItemService items, ItemImageService images, CancellationToken ct) =>
            await items.GetAsync(id, ct) is null ? NotFound() : Results.Ok(await images.ListAsync(id, ct))).RequireRight(ItemsModule.Read);
        module.MapPost("/{id:guid}/images", async (Guid id, HttpRequest request, ItemImageService images, CancellationToken ct) =>
        {
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = UploadLimit;
            }

            IFormFile? file = null;
            string? alt = null;
            if (request.HasFormContentType)
            {
                var form = await request.ReadFormAsync(ct);
                file = form.Files.GetFile("file");
                alt = form["altText"].FirstOrDefault();
            }

            ItemImageDto added;
            if (file is null)
            {
                added = await images.AddAsync(id, new FileUpload(string.Empty, 0, Stream.Null), alt, ct);
            }
            else
            {
                await using var stream = file.OpenReadStream();
                added = await images.AddAsync(id, new FileUpload(file.FileName, file.Length, stream), alt, ct);
            }

            return Results.Created($"items/{id}/images/{added.Id}", added);
        }).WithMetadata(new BodyLimit(UploadLimit)).RequireRight(ItemsModule.Write);
        module.MapPut("/{id:guid}/images/order", async (Guid id, ItemImageOrderInput input, ItemImageService images, CancellationToken ct) =>
            Results.Ok(await images.ReorderAsync(id, input.Order ?? [], ct))).RequireRight(ItemsModule.Write);
        module.MapGet("/{id:guid}/images/{imageId:guid}/content", async (Guid id, Guid imageId, HttpContext context, ItemImageService images, CancellationToken ct) =>
        {
            if ((await images.ListAsync(id, ct)).All(i => i.Id != imageId) || await images.OpenAsync(imageId, ct) is not { } content)
            {
                return NotFound();
            }

            return FileDownload.Result(context, content);
        }).RequireRight(ItemsModule.Read);
        module.MapDelete("/{id:guid}/images/{imageId:guid}", async (Guid id, Guid imageId, ItemImageService images, CancellationToken ct) =>
        {
            if ((await images.ListAsync(id, ct)).All(i => i.Id != imageId))
            {
                return NotFound();
            }

            await images.RemoveAsync(imageId, ct);
            return Results.NoContent();
        }).RequireRight(ItemsModule.Write);

        // ------------------------------------------------------------------------------------------------- variants
        module.MapGet("/{id:guid}/variants", async (Guid id, ItemService items, VariantService variants, CancellationToken ct) =>
            await items.GetAsync(id, ct) is null ? NotFound() : Results.Ok(await variants.ListAsync(id, ct))).RequireRight(ItemsModule.Read);
        module.MapPut("/{id:guid}/variant-options", async (Guid id, VariantOptionsInput input, VariantService variants, CancellationToken ct) =>
            Results.Ok(await variants.SetOptionsAsync(id, input, ct))).RequireRight(ItemsModule.Write);
        module.MapPost("/{id:guid}/variants", async (Guid id, VariantService variants, CancellationToken ct) =>
            Results.Ok(await variants.GenerateAsync(id, ct))).RequireRight(ItemsModule.Write);

        // ------------------------------------------------------------------------------------------------- the price of a document line
        module.MapGet("/{id:guid}/line", async (Guid id, decimal? quantity, string? priceGroup, DateOnly? day, DateOnly? supplyDay, PriceMode? priceMode, IItemReader reader, ItemService items, CancellationToken ct) =>
        {
            var request = new ItemLineRequest(id, quantity ?? 1m, string.IsNullOrWhiteSpace(priceGroup) ? null : priceGroup.Trim(), day ?? await items.TodayAsync(ct), priceMode ?? PriceMode.Net) { SupplyDay = supplyDay };
            return await reader.LineAsync(request, ct) is { } line ? Results.Ok(line) : NotFound();
        }).RequireRight(ItemsModule.Read);
    }

    private static async Task<IResult> Ok<T>(Task<T> value) => Results.Ok(await value);

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("items.Error.NotFound"));
}
