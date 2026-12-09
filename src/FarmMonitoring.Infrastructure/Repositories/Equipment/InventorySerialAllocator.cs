using System.Globalization;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class InventorySerialAllocator
{
    // All import paths take this before the firmware and SKU locks, including legacy Excel.
    internal static Task LockImportsAsync(AppDbContext db, CancellationToken ct)
    {
        RequireTransaction(db);
        return db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(47344, 1)", ct);
    }

    internal static Task<string> CanonicalBatchAsync(AppDbContext db, string batch, CancellationToken ct) =>
        db.Database.SqlQuery<string>($"""
            SELECT UPPER(BTRIM({batch})) AS "Value"
            """).SingleAsync(ct);

    internal static async Task<string[]> AllocateAsync(AppDbContext db, InventoryDeviceType product, string batch,
        int quantity, CancellationToken ct)
    {
        RequireTransaction(db);
        var prefix = product.Sku + "-" + batch + "-";
        if (batch.Length is 0 or > 120 || prefix.Length > 116)
            throw new ValidationException([new("batchCode", "SKU và mã lô quá dài để cấp serial tối đa 120 ký tự.")]);
        var counters = db.Set<InventorySerialCounter>();
        // A-B + C and A + B-C produce the same prefix. Legacy metadata remains authoritative.
        var ambiguous = await (from device in db.Set<InventoryDevice>()
                               join type in db.Set<InventoryDeviceType>() on device.ProductId equals type.Id
                               where type.Sku + "-" + EF.Property<string>(device, "BatchKey") + "-" == prefix &&
                                   (device.ProductId != product.Id || EF.Property<string>(device, "BatchKey") != batch)
                               select device.Id).AnyAsync(ct);
        if (ambiguous || await counters.AnyAsync(x => x.Prefix == prefix && (x.ProductId != product.Id || x.BatchKey != batch), ct))
            throw new ConflictException("Tiền tố serial trùng với một SKU/lô khác. Chọn mã lô không gây trùng tiền tố.");

        var counter = await counters.SingleOrDefaultAsync(x => x.ProductId == product.Id && x.BatchKey == batch, ct);
        if (counter is null)
        {
            counter = new() { ProductId = product.Id, BatchKey = batch, Prefix = prefix,
                LastSequence = await ExistingHighWaterAsync(db, prefix, ct) };
            counters.Add(counter);
        }
        if (counter.Prefix != prefix)
            throw new ConflictException("SKU của lô đã thay đổi. Cần kiểm tra lịch sử serial trước khi nhập tiếp.");
        var codes = NextCodes(counter, quantity);
        if (await db.Set<InventoryDevice>().AnyAsync(x => codes.Contains(x.DeviceCode), ct))
        {
            // Protect against legacy serials inserted outside the normal import paths.
            counter.LastSequence = Math.Max(counter.LastSequence, await ExistingHighWaterAsync(db, prefix, ct));
            codes = NextCodes(counter, quantity);
        }
        counter.LastSequence += quantity;
        return codes;
    }

    private static string[] NextCodes(InventorySerialCounter counter, int quantity)
    {
        if (counter.LastSequence > long.MaxValue - quantity)
            throw new ConflictException("Dãy serial của lô đã vượt giới hạn. Chọn mã lô mới.");
        var last = (counter.LastSequence + quantity).ToString("D4", CultureInfo.InvariantCulture);
        if (counter.Prefix.Length + last.Length > 120)
            throw new ValidationException([new("batchCode", "Serial tiếp theo vượt 120 ký tự. Chọn mã lô ngắn hơn.")]);
        return Enumerable.Range(1, quantity).Select(offset => counter.Prefix +
            (counter.LastSequence + offset).ToString("D4", CultureInfo.InvariantCulture)).ToArray();
    }

    private static Task<long> ExistingHighWaterAsync(AppDbContext db, string prefix, CancellationToken ct) =>
        db.Database.SqlQuery<long>($"""
            SELECT LEAST(COALESCE(MAX(CASE WHEN suffix ~ '^[0-9]+$' THEN suffix::numeric END), 0),
                9223372036854775807)::bigint AS "Value"
            FROM (SELECT substring("DeviceCode" FROM char_length({prefix}) + 1) AS suffix
                FROM inventory_devices WHERE starts_with("DeviceCode", {prefix})) existing
            """).SingleAsync(ct);

    internal static Task ObserveLegacyAsync(AppDbContext db, string[] serials, CancellationToken ct)
    {
        RequireTransaction(db);
        // Even a legacy serial with missing/wrong batch metadata occupies the global serial namespace.
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE inventory_serial_counters c SET last_sequence = GREATEST(c.last_sequence,
                (SELECT LEAST(COALESCE(MAX(CASE WHEN suffix ~ '^[0-9]+$' THEN suffix::numeric END), 0),
                    9223372036854775807)::bigint
                 FROM (SELECT substring(s.serial FROM char_length(c.prefix) + 1) AS suffix
                       FROM unnest({serials}) AS s(serial) WHERE starts_with(s.serial, c.prefix)) matches))
            WHERE EXISTS (SELECT 1 FROM unnest({serials}) AS s(serial) WHERE starts_with(s.serial, c.prefix))
            """, ct);
    }

    private static void RequireTransaction(AppDbContext db)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Serial allocation requires an import transaction.");
    }
}
