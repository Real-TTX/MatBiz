using System.Security.Cryptography;
using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Devices;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Host.Accounts;
using MatBiz.Host.Data;
using MatBiz.Host.Devices.Models;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Devices;

/// <summary>
/// The devices of the standalone MatBiz (<see cref="IDevices"/>, port of MatDo's <c>AppDeviceService</c>): a device asks for a code
/// (<see cref="StartAsync"/>), the person opens MatBiz in the browser (signed in as always), compares the code and allows the device for its own
/// account (<see cref="DecideAsync"/>); the device, polling with its secret device code (<see cref="PollAsync"/>), then gets its key once.
/// Only the SHA-256 of the device code and of the key are kept. A key works only in the client API, with the rights of its person.
/// </summary>
internal sealed class DeviceService(HostDbContext db, IBizHost host, DeviceCache cache, RequestDevice request, IAuditLog audit) : IDevices
{
    /// <summary>Seconds between two polls.</summary>
    public const int Interval = 3;

    /// <summary>Seconds a code is valid.</summary>
    public const int ExpiresInSeconds = 600;

    /// <summary>The beginning of every key of a device.</summary>
    public const string TokenPrefix = "mbz_";

    /// <summary>The record of a device in the audit log.</summary>
    public const string RecordType = "host.device";

    /// <summary>The path of the page that allows a code.</summary>
    public const string LinkPath = "/Account/Devices/Link";

    // no O, I, L: what a person reads off a screen and types
    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ";

    /// <summary>The list of every device (C-10): the one used last first, a device that never called counts from its sign-in.</summary>
    private static readonly ListSpec<DeviceRow> DeviceList = new()
    {
        Id = "kernel.devices",
        Title = "connections.Devices.Title",
        Search = (devices, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return devices.Where(d =>
                EF.Functions.ILike(d.Device.DeviceName, pattern, SqlLike.Escape)
                || EF.Functions.ILike(d.PersonName, pattern, SqlLike.Escape)
                || EF.Functions.ILike(d.Email, pattern, SqlLike.Escape));
        },
        Sorts =
        [
            SortSpec<DeviceRow>.By("used", "host.Devices.Column.LastUsed", d => d.Device.LastUsedAt ?? d.Device.CreateDate),
            SortSpec<DeviceRow>.By("name", "host.Devices.Column.Device", d => d.Device.DeviceName),
            SortSpec<DeviceRow>.By("person", "connections.Devices.Person", d => d.Email),
            SortSpec<DeviceRow>.By("created", "host.Devices.Column.Created", d => d.Device.CreateDate),
        ],
        DefaultSort = "used",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("name", "host.Devices.Column.Device", Fixed: true),
            new ColumnSpec("client", "host.Devices.Column.Client"),
            new ColumnSpec("person", "connections.Devices.Person"),
            new ColumnSpec("created", "host.Devices.Column.Created"),
            new ColumnSpec("used", "host.Devices.Column.LastUsed"),
        ],
    };

    private DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>The SHA-256 of a secret, lower case hex.</summary>
    public static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>A code like <c>WXYZ-1234</c>: case, spaces and the dash do not matter when it is typed.</summary>
    public static string NormalizeUserCode(string? code)
    {
        var clean = new string([.. (code ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant)]);
        return clean.Length == 8 ? $"{clean[..4]}-{clean[4..]}" : clean;
    }

    public async Task<DeviceStartDto> StartAsync(string? client, string? deviceName, string? platform, string baseUrl, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        var now = Now;
        var old = now.AddDays(-1);
        await db.DeviceCode.Where(d => d.ExpiresAt < old).ExecuteDeleteAsync(ct);

        var deviceCode = Base64Url(RandomNumberGenerator.GetBytes(32));
        string userCode;
        do
        {
            var letters = new string([.. Enumerable.Range(0, 4).Select(_ => Letters[RandomNumberGenerator.GetInt32(Letters.Length)])]);
            userCode = $"{letters}-{RandomNumberGenerator.GetInt32(10000):D4}";
        }
        while (await db.DeviceCode.AnyAsync(d => d.UserCode == userCode && d.ExpiresAt > now, ct));

        db.DeviceCode.Add(new DeviceCode
        {
            DeviceCodeHash = Hash(deviceCode),
            UserCode = userCode,
            Client = Cut(client, Device.ClientLength) is { Length: > 0 } c ? c : "app",
            DeviceName = Cut(deviceName, Device.NameLength) is { Length: > 0 } d ? d : Text.T("host.Devices.UnknownDevice"),
            Platform = Cut(platform, Device.PlatformLength).ToLowerInvariant(),
            ExpiresAt = now.AddSeconds(ExpiresInSeconds),
        });
        await db.SaveChangesAsync(ct);
        var url = $"{baseUrl.TrimEnd('/')}{LinkPath}?code={Uri.EscapeDataString(userCode)}";
        return new DeviceStartDto(deviceCode, userCode, url, Interval, ExpiresInSeconds);
    }

    public async Task<DevicePollResult> PollAsync(string? deviceCode, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(deviceCode) || deviceCode.Length > 200)
        {
            return new DevicePollResult(DevicePollState.Expired);
        }

        var hash = Hash(deviceCode);
        var now = Now;
        var code = await db.DeviceCode.AsNoTracking().FirstOrDefaultAsync(d => d.DeviceCodeHash == hash, ct);
        if (code is null || code.FetchedAt is not null || code.ExpiresAt < now)
        {
            return new DevicePollResult(DevicePollState.Expired);
        }

        switch (code.State)
        {
            case DeviceCodeState.Pending:
                return new DevicePollResult(DevicePollState.Pending);
            case DeviceCodeState.Denied:
                return new DevicePollResult(DevicePollState.Denied);
        }

        var account = await db.Account.AsNoTracking().FirstOrDefaultAsync(a => a.Id == code.AccountId && a.IsActive, ct);
        if (account is null)
        {
            return new DevicePollResult(DevicePollState.Expired);
        }

        // given out once: a second poll that ran at the same time finds it fetched
        var claimed = await db.DeviceCode.Where(d => d.Id == code.Id && d.FetchedAt == null).ExecuteUpdateAsync(s => s.SetProperty(d => d.FetchedAt, now), ct);
        if (claimed == 0)
        {
            return new DevicePollResult(DevicePollState.Expired);
        }

        var token = TokenPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));
        using (host.RunAs(SignInService.PersonActor(account)))
        {
            // the same program on the same computer replaces its old device (and its key)
            var replaced = await db.Device.Where(d => d.AccountId == account.Id && d.Client == code.Client && d.DeviceName == code.DeviceName).ToListAsync(ct);
            db.Device.RemoveRange(replaced);
            if (replaced.Count > 0)
            {
                await db.SaveChangesAsync(ct);
            }

            db.Device.Add(new Device
            {
                AccountId = account.Id,
                Client = code.Client,
                DeviceName = code.DeviceName,
                Platform = code.Platform,
                TokenHash = Hash(token),
            });
            await db.SaveChangesAsync(ct);
        }

        cache.Invalidate();
        var name = string.IsNullOrEmpty(account.DisplayName) ? account.Email : account.DisplayName;
        return new DevicePollResult(DevicePollState.Token, new DeviceTokenDto(token, name));
    }

    public async Task<DeviceRequestDto?> FindAsync(string? userCode, CancellationToken ct = default)
    {
        var code = NormalizeUserCode(userCode);
        if (code.Length != DeviceCode.UserCodeLength)
        {
            return null;
        }

        var now = Now;
        var row = await db.DeviceCode.AsNoTracking()
            .Where(d => d.UserCode == code && d.State == DeviceCodeState.Pending && d.ExpiresAt > now)
            .OrderByDescending(d => d.Id)
            .FirstOrDefaultAsync(ct);
        return row is null ? null : ToRequest(row);
    }

    public async Task<DeviceRequestDto?> DecideAsync(string? userCode, bool allow, CancellationToken ct = default)
    {
        var personId = host.Actor.PersonId ?? throw Forbidden();
        var code = NormalizeUserCode(userCode);
        var now = Now;
        var row = await db.DeviceCode.AsNoTracking()
            .Where(d => d.UserCode == code && d.State == DeviceCodeState.Pending && d.ExpiresAt > now)
            .OrderByDescending(d => d.Id)
            .FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        var changed = await db.DeviceCode.Where(d => d.Id == row.Id && d.State == DeviceCodeState.Pending)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.State, allow ? DeviceCodeState.Allowed : DeviceCodeState.Denied)
                    .SetProperty(d => d.AccountId, personId)
                    .SetProperty(d => d.UpdateUserId, personId)
                    .SetProperty(d => d.UpdateDate, now)
                    .SetProperty(d => d.Revision, d => d.Revision + 1),
                ct);
        return changed == 0 ? null : ToRequest(row);
    }

    public async Task<IReadOnlyList<DeviceDto>> ListMineAsync(CancellationToken ct = default)
    {
        if (host.Actor.PersonId is not { } personId)
        {
            return [];
        }

        return await ListAsync(db.Device.Where(d => d.AccountId == personId), ct);
    }

    public async Task<IReadOnlyList<DeviceDto>> ListAllAsync(CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw Forbidden();
        }

        return await ListAsync(db.Device, ct);
    }

    public ListDefinitionDto ListDefinition() => DeviceList.Describe(host.Actor.Language);

    public async Task<PageResult<DeviceDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!host.Actor.IsAdmin)
        {
            throw Forbidden();
        }

        var rows = db.Device.AsNoTracking()
            .Join(db.Account, d => d.AccountId, a => a.Id, (d, a) => new DeviceRow { Id = d.Id, Device = d, PersonName = a.DisplayName, Email = a.Email });
        return await ListRunner.RunAsync(rows, request, DeviceList, r => ToDto(r.Device, string.IsNullOrEmpty(r.PersonName) ? r.Email : r.PersonName), ct);
    }

    public async Task<DeviceDto?> RevokeAsync(Guid deviceId, CancellationToken ct = default)
    {
        if (host.Actor.PersonId is not { } personId)
        {
            return null;
        }

        return await RemoveAsync(db.Device.Where(d => d.AppId == deviceId && d.AccountId == personId), ct);
    }

    public async Task<DeviceDto?> RevokeAnyAsync(Guid deviceId, CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw Forbidden();
        }

        var removed = await RemoveAsync(db.Device.Where(d => d.AppId == deviceId), ct);
        if (removed is not null)
        {
            await audit.WriteAsync(
                "connections.device.revoked",
                new RecordRef(RecordType, removed.Id),
                Text.T("host.Devices.RevokedAudit", removed.DeviceName, removed.PersonName),
                ct);
        }

        return removed;
    }

    public DeviceDto? Current => request.Device?.ToDto();

    /// <summary>The device of <paramref name="token"/> while it is connected and its account active (20 seconds cached); null otherwise.</summary>
    public async Task<DeviceSnapshot?> AuthenticateAsync(string token, string? ipAddress, CancellationToken ct = default)
    {
        if (!token.StartsWith(TokenPrefix, StringComparison.Ordinal) || token.Length > 200)
        {
            return null;
        }

        var hash = Hash(token);
        if (!cache.TryGet(hash, out var found))
        {
            var mark = cache.Mark();
            var row = await db.Device.AsNoTracking()
                .Where(d => d.TokenHash == hash)
                .Join(db.Account.Where(a => a.IsActive), d => d.AccountId, a => a.Id, (d, a) => new { Device = d, Account = a })
                .FirstOrDefaultAsync(ct);
            found = row is null ? null : new DeviceSnapshot(
                row.Device.Id,
                row.Device.AppId,
                row.Device.Client,
                row.Device.DeviceName,
                row.Device.Platform,
                DateTime.SpecifyKind(row.Device.CreateDate, DateTimeKind.Utc),
                row.Device.LastUsedAt,
                row.Account.Id,
                row.Account.AppId,
                row.Account.DisplayName,
                row.Account.Email,
                row.Account.Role == AccountRole.Admin,
                row.Account.Language,
                row.Account.TimeZone);
            cache.Set(hash, found, mark);
        }

        if (found is null)
        {
            return null;
        }

        // when it was last used, at most every five minutes (no revision: it is no change of the device)
        var now = Now;
        if (found.LastUsedAt is not { } last || now - last > TimeSpan.FromMinutes(5))
        {
            var ip = Cut(ipAddress, 64);
            await db.Device.Where(d => d.Id == found.Key)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.LastUsedAt, now).SetProperty(d => d.LastIpAddress, ip), ct);
            found = found with { LastUsedAt = now };
            cache.Touch(hash, found);
        }

        return found;
    }

    /// <summary>The device of the current call signs itself off; false when the call has none.</summary>
    public async Task<bool> DisconnectCurrentAsync(CancellationToken ct = default)
    {
        if (request.Device is not { } device)
        {
            return false;
        }

        await db.Device.Where(d => d.Id == device.Key).ExecuteDeleteAsync(ct);
        cache.Invalidate();
        return true;
    }

    private async Task<IReadOnlyList<DeviceDto>> ListAsync(IQueryable<Device> devices, CancellationToken ct)
    {
        var rows = await devices.AsNoTracking()
            .Join(db.Account, d => d.AccountId, a => a.Id, (d, a) => new { Device = d, a.DisplayName, a.Email })
            .OrderByDescending(x => x.Device.CreateDate)
            .ThenByDescending(x => x.Device.Id)
            .ToListAsync(ct);
        return [.. rows.Select(r => ToDto(r.Device, string.IsNullOrEmpty(r.DisplayName) ? r.Email : r.DisplayName))];
    }

    private async Task<DeviceDto?> RemoveAsync(IQueryable<Device> query, CancellationToken ct)
    {
        var row = await query
            .Join(db.Account, d => d.AccountId, a => a.Id, (d, a) => new { Device = d, a.DisplayName, a.Email })
            .FirstOrDefaultAsync(ct);
        if (row is null)
        {
            return null;
        }

        db.Device.Remove(row.Device);
        await db.SaveChangesAsync(ct);
        cache.Invalidate();
        return ToDto(row.Device, string.IsNullOrEmpty(row.DisplayName) ? row.Email : row.DisplayName);
    }

    private static DeviceDto ToDto(Device device, string personName) => new(
        device.AppId,
        device.Client,
        device.DeviceName,
        device.Platform,
        Utc(device.CreateDate),
        device.LastUsedAt is { } used ? Utc(used) : null,
        device.AccountId,
        personName);

    /// <summary>A row of the list of every device: the device and its person.</summary>
    private sealed class DeviceRow
    {
        /// <summary>The key of the device: the last key of every sort.</summary>
        public long Id { get; init; }

        public required Device Device { get; init; }

        public required string PersonName { get; init; }

        public required string Email { get; init; }
    }

    private static DeviceRequestDto ToRequest(DeviceCode row) => new(row.UserCode, row.Client, row.DeviceName, row.Platform, Utc(row.ExpiresAt));

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static BizException Forbidden() => new(BizActor.ForbiddenCode, "kernel.Error.Forbidden");

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Cut(string? text, int max)
    {
        var value = new string([.. (text ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        return value.Length > max ? value[..max] : value;
    }
}

/// <summary>What a request needs to know about its device: which one, and the person behind it.</summary>
/// <param name="Key">The device's key in the database.</param>
/// <param name="Id">The device's id.</param>
/// <param name="Client">The program.</param>
/// <param name="DeviceName">The name of the device.</param>
/// <param name="Platform">The system.</param>
/// <param name="CreatedAt">When it was allowed (UTC).</param>
/// <param name="LastUsedAt">When it was last used (UTC).</param>
/// <param name="PersonId">The person.</param>
/// <param name="AccountAppId">The account's id.</param>
/// <param name="Name">The person's name.</param>
/// <param name="Email">The person's address.</param>
/// <param name="IsAdmin">An administrator of the installation.</param>
/// <param name="Language">The language of the account.</param>
/// <param name="TimeZone">The time zone of the account.</param>
internal sealed record DeviceSnapshot(
    long Key,
    Guid Id,
    string Client,
    string DeviceName,
    string Platform,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    long PersonId,
    Guid AccountAppId,
    string Name,
    string Email,
    bool IsAdmin,
    string Language,
    string TimeZone)
{
    public DeviceDto ToDto() => new(
        Id,
        Client,
        DeviceName,
        Platform,
        new DateTimeOffset(CreatedAt, TimeSpan.Zero),
        LastUsedAt is { } used ? new DateTimeOffset(DateTime.SpecifyKind(used, DateTimeKind.Utc)) : null,
        PersonId,
        string.IsNullOrEmpty(Name) ? Email : Name);
}

/// <summary>The device or the key of another program of the current request (scoped), as the scheme <c>MatBizDevice</c> found it.</summary>
public sealed class RequestDevice
{
    /// <summary>The device of a key <c>mbz_…</c>; null otherwise.</summary>
    internal DeviceSnapshot? Device { get; set; }

    /// <summary>The key of another program (<c>mbk_…</c>, K-04); null otherwise.</summary>
    internal Kernel.Rights.ApiKeyIdentity? Key { get; set; }

    /// <summary>The request named a company (<c>X-MatBiz-Company</c>) the key may not work in.</summary>
    internal bool CompanyRefused { get; set; }
}
