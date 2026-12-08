using System.Text;
using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Battle.net <c>product.db</c> protobuf reader. The file has no public
///     schema, so the tests build the documented field layout by hand and exercise the
///     tolerant parser (missing ids, unknown wire types, truncation).
/// </summary>
public sealed class BattleNetProductDbReaderTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(),
        "sl-bnet-" + Guid.NewGuid().ToString("N"));

    public BattleNetProductDbReaderTests()
    {
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void Parse_EmptyPayload_ReturnsNoProducts()
    {
        Assert.Empty(BattleNetProductDbReader.Parse([]));
    }

    [Fact]
    public void Parse_SingleProduct_ReadsIdsAndInstallPath()
    {
        var data = ProductEntry("odin", "ODIN", "/games/Diablo IV");

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("odin", product.InternalId);
        Assert.Equal("ODIN", product.ProductId);
        Assert.Equal("/games/Diablo IV", product.InstallPath);
    }

    [Fact]
    public void Parse_ProductWithoutInstallData_HasEmptyInstallPath()
    {
        var data = ProductEntry("odin", "ODIN", null);

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("", product.InstallPath);
    }

    [Fact]
    public void Parse_ProductWithoutProductId_HasEmptyProductId()
    {
        var payload = Str(1, "odin");
        var data = Outer(Field(1, payload));

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("odin", product.InternalId);
        Assert.Equal("", product.ProductId);
    }

    [Fact]
    public void Parse_ProductWithoutInternalId_IsSkipped()
    {
        var payload = Str(2, "ODIN");
        var data = Outer(Field(1, payload));

        Assert.Empty(BattleNetProductDbReader.Parse(data));
    }

    [Fact]
    public void Parse_MultipleProducts_AreAllReturned()
    {
        var data = Outer(
            Field(1, Product("odin", "ODIN", "/games/d4")),
            Field(1, Product("wow", "WoW", "/games/wow")));

        var products = BattleNetProductDbReader.Parse(data);

        Assert.Equal(2, products.Count);
        Assert.Equal("odin", products[0].InternalId);
        Assert.Equal("wow", products[1].InternalId);
    }

    [Fact]
    public void Parse_UnknownWireTypes_AreSkipped()
    {
        var varintField = new byte[] { 0x48, 0x05 }; // field 9, wire type 0, value 5
        var fixed64Field = new byte[] { 0x51 }.Concat(new byte[8]).ToArray(); // field 10, wire 1
        var fixed32Field = new byte[] { 0x5D }.Concat(new byte[4]).ToArray(); // field 11, wire 5

        var data = varintField.Concat(fixed64Field).Concat(fixed32Field)
            .Concat(ProductEntry("odin", "ODIN", "/games/d4")).ToArray();

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("odin", product.InternalId);
    }

    [Fact]
    public void Parse_TruncatedLength_DoesNotThrow()
    {
        // field 1, wire type 2, declared length 100 with no payload.
        var data = new byte[] { 0x0A, 0x64 };

        var products = BattleNetProductDbReader.Parse(data);

        Assert.Empty(products);
    }

    [Fact]
    public void Parse_TruncatedVarint_DoesNotThrow()
    {
        // A single continuation byte can never terminate a varint.
        var products = BattleNetProductDbReader.Parse(new byte[] { 0x80 });

        Assert.Empty(products);
    }

    [Fact]
    public void Parse_ValidProductFollowedByTruncatedEntry_KeepsTheValidProduct()
    {
        var data = ProductEntry("odin", "ODIN", "/games/d4")
            .Concat(new byte[] { 0x0A, 0x64 })
            .ToArray();

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("odin", product.InternalId);
    }

    [Fact]
    public void Parse_InstallDataWithoutPath_ReturnsEmptyPath()
    {
        var payload = Str(1, "odin").Concat(Field(3, Str(2, "ignored"))).ToArray();

        var product = Assert.Single(BattleNetProductDbReader.Parse(Outer(Field(1, payload))));

        Assert.Equal("", product.InstallPath);
    }

    [Fact]
    public void Parse_Utf8IdentifiersAreDecoded()
    {
        var data = ProductEntry("jeu", "JEU", "/jeux/Été", "Diablo IV");

        var product = Assert.Single(BattleNetProductDbReader.Parse(data));

        Assert.Equal("jeu", product.InternalId);
        Assert.Equal("/jeux/Été", product.InstallPath);
    }

    [Fact]
    public void Read_MissingFile_ReturnsEmpty()
    {
        Assert.Empty(BattleNetProductDbReader.Read(Path.Combine(_tempRoot, "product.db")));
    }

    [Fact]
    public void Read_ValidFile_ReturnsTheProducts()
    {
        var path = Path.Combine(_tempRoot, "product.db");
        File.WriteAllBytes(path, ProductEntry("odin", "ODIN", "/games/d4"));

        var product = Assert.Single(BattleNetProductDbReader.Read(path));

        Assert.Equal("odin", product.InternalId);
    }

    private static byte[] ProductEntry(string internalId, string productId, string? installPath,
        string installName = "ignored")
    {
        return Outer(Field(1, Product(internalId, productId, installPath, installName)));
    }

    private static byte[] Product(string internalId, string productId, string? installPath,
        string installName = "ignored")
    {
        var parts = new List<byte>();
        parts.AddRange(Str(1, internalId));
        parts.AddRange(Str(2, productId));
        if (installPath is not null)
        {
            var installData = new List<byte>();
            installData.AddRange(Str(1, installPath));
            installData.AddRange(Str(2, installName));
            parts.AddRange(Field(3, installData.ToArray()));
        }

        return parts.ToArray();
    }

    private static byte[] Outer(params byte[][] products)
    {
        return products.SelectMany(static product => product).ToArray();
    }

    private static byte[] Field(int number, byte[] payload)
    {
        return Varint((ulong)((number << 3) | 2))
            .Concat(Varint((ulong)payload.Length))
            .Concat(payload)
            .ToArray();
    }

    private static byte[] Str(int number, string value)
    {
        return Field(number, Encoding.UTF8.GetBytes(value));
    }

    private static byte[] Varint(ulong value)
    {
        var bytes = new List<byte>();
        do
        {
            var current = (byte)(value & 0x7F);
            value >>= 7;
            if (value != 0) current |= 0x80;
            bytes.Add(current);
        } while (value != 0);

        return bytes.ToArray();
    }
}
