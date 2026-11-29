using System.Text;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>A product listed in Battle.net's agent <c>product.db</c>.</summary>
internal sealed record BattleNetInstalledProduct(string InternalId, string ProductId, string InstallPath);

/// <summary>
///     Reads installed Battle.net products from the agent's protobuf <c>product.db</c>.
///     Playnite uses this as a fallback because the Battle.net client does not create
///     uninstall registry keys for every game. The file has no public schema, so the
///     reader follows Playnite's <c>InstalledProductInfo</c> contract:
///     field 1 = internal id, field 2 = product id, field 3 = install data (field 1 = path).
/// </summary>
internal static class BattleNetProductDbReader
{
    /// <summary>Reads the products, returning an empty list when the file is absent or invalid.</summary>
    /// <param name="path">Path to the agent's <c>product.db</c>.</param>
    public static List<BattleNetInstalledProduct> Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return [];
            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Parses a <c>product.db</c> payload; exposed for tests.</summary>
    internal static List<BattleNetInstalledProduct> Parse(ReadOnlySpan<byte> data)
    {
        var products = new List<BattleNetInstalledProduct>();
        var offset = 0;
        while (TryReadTag(data, ref offset, out var field, out var wireType))
        {
            if (wireType == 2 && TryReadLengthDelimited(data, ref offset, out var payload))
            {
                var product = ParseProduct(payload);
                if (product != null) products.Add(product);
            }
            else if (!SkipField(data, ref offset, wireType))
            {
                break;
            }
        }

        return products;
    }

    private static BattleNetInstalledProduct? ParseProduct(ReadOnlySpan<byte> data)
    {
        string? internalId = null;
        string? productId = null;
        string? installPath = null;
        var offset = 0;

        while (TryReadTag(data, ref offset, out var field, out var wireType))
        {
            if (wireType == 2 && TryReadLengthDelimited(data, ref offset, out var payload))
            {
                switch (field)
                {
                    case 1:
                        internalId = Encoding.UTF8.GetString(payload);
                        break;
                    case 2:
                        productId = Encoding.UTF8.GetString(payload);
                        break;
                    case 3:
                        installPath = ParseInstallData(payload);
                        break;
                }
            }
            else if (!SkipField(data, ref offset, wireType))
            {
                break;
            }
        }

        return string.IsNullOrWhiteSpace(internalId)
            ? null
            : new BattleNetInstalledProduct(internalId, productId ?? string.Empty, installPath ?? string.Empty);
    }

    private static string? ParseInstallData(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        while (TryReadTag(data, ref offset, out var field, out var wireType))
        {
            if (wireType == 2 && TryReadLengthDelimited(data, ref offset, out var payload))
            {
                if (field == 1) return Encoding.UTF8.GetString(payload);
            }
            else if (!SkipField(data, ref offset, wireType))
            {
                break;
            }
        }

        return null;
    }

    private static bool TryReadTag(ReadOnlySpan<byte> data, ref int offset, out int field, out int wireType)
    {
        field = 0;
        wireType = 0;
        if (!TryReadVarint(data, ref offset, out var tag)) return false;

        field = (int)(tag >> 3);
        wireType = (int)(tag & 0x7);
        return field > 0;
    }

    private static bool TryReadLengthDelimited(ReadOnlySpan<byte> data, ref int offset, out ReadOnlySpan<byte> payload)
    {
        payload = default;
        if (!TryReadVarint(data, ref offset, out var length)) return false;
        if (length > int.MaxValue || offset + (int)length > data.Length) return false;

        payload = data.Slice(offset, (int)length);
        offset += (int)length;
        return true;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> data, ref int offset, out ulong value)
    {
        value = 0;
        var shift = 0;
        while (offset < data.Length && shift <= 63)
        {
            var current = data[offset++];
            value |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0) return true;
            shift += 7;
        }

        return false;
    }

    private static bool SkipField(ReadOnlySpan<byte> data, ref int offset, int wireType)
    {
        switch (wireType)
        {
            case 0:
                return TryReadVarint(data, ref offset, out _);
            case 1:
                offset += 8;
                return offset <= data.Length;
            case 2:
                return TryReadLengthDelimited(data, ref offset, out _);
            case 5:
                offset += 4;
                return offset <= data.Length;
            default:
                return false;
        }
    }
}
